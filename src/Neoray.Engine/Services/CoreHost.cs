using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace Neoray.Engine.Services;

/// <summary>
/// Hosts an external core process (sing-box.exe or xray.exe).
/// </summary>
public sealed class CoreHost : IAsyncDisposable, IDisposable
{
    private readonly object _sync = new();
    private Process? _process;
    private bool _disposed;

    public bool IsRunning
    {
        get
        {
            lock (_sync)
            {
                try
                {
                    return _process is { HasExited: false };
                }
                catch
                {
                    return false;
                }
            }
        }
    }

    public int? ProcessId
    {
        get
        {
            lock (_sync)
            {
                try
                {
                    return _process is { HasExited: false } ? _process.Id : null;
                }
                catch
                {
                    return null;
                }
            }
        }
    }

    public event EventHandler<string>? Output;

    /// <summary>Lets a helper process (the chained Xray) write into this core's log stream.</summary>
    internal void RaiseOutput(string line) => Output?.Invoke(this, line);

    public event EventHandler<int?>? Exited;

    /// <summary>
    /// Starts the core binary with a config file.
    /// Optionally waits until <paramref name="readyPort"/> is accepting TCP connections.
    /// </summary>
    public async Task StartAsync(
        string executablePath,
        string configPath,
        string? workingDirectory = null,
        int? readyPort = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!File.Exists(executablePath))
            throw new FileNotFoundException("Core executable not found.", executablePath);
        if (!File.Exists(configPath))
            throw new FileNotFoundException("Core config not found.", configPath);

        await StopAsync(cancellationToken).ConfigureAwait(false);

        var psi = new ProcessStartInfo
        {
            FileName = executablePath,
            Arguments = $"run -c \"{configPath}\"",
            WorkingDirectory = workingDirectory ?? Path.GetDirectoryName(executablePath) ?? Environment.CurrentDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) =>
        {
            if (!string.IsNullOrEmpty(e.Data))
                Output?.Invoke(this, e.Data);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrEmpty(e.Data))
                Output?.Invoke(this, e.Data);
        };
        process.Exited += (_, _) =>
        {
            int? code = null;
            try { code = process.ExitCode; } catch { /* ignore */ }
            Exited?.Invoke(this, code);
        };

        if (!process.Start())
            throw new InvalidOperationException("Failed to start core process.");

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        lock (_sync)
        {
            _process = process;
        }

        if (readyPort is int port)
        {
            if (!await WaitForPortAsync(port, TimeSpan.FromSeconds(8), cancellationToken).ConfigureAwait(false))
            {
                if (!IsRunning)
                {
                    int? code = null;
                    try { code = process.ExitCode; } catch { /* ignore */ }
                    throw new InvalidOperationException($"Core process exited before port {port} was ready (code={code}).");
                }
                throw new InvalidOperationException($"Core started but mixed port {port} did not become ready.");
            }
        }
        else
        {
            await Task.Delay(150, cancellationToken).ConfigureAwait(false);
            if (!IsRunning)
            {
                int? code = null;
                try { code = process.ExitCode; } catch { /* ignore */ }
                throw new InvalidOperationException($"Core process exited immediately (code={code}).");
            }
        }
    }

    private static async Task<bool> WaitForPortAsync(int port, TimeSpan timeout, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var c = new TcpClient();
                await c.ConnectAsync(IPAddress.Loopback, port, ct).ConfigureAwait(false);
                return true;
            }
            catch
            {
                await Task.Delay(120, ct).ConfigureAwait(false);
            }
        }
        return false;
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        Process? process;
        lock (_sync)
        {
            process = _process;
            _process = null;
        }

        if (process is null)
            return;

        try
        {
            if (!process.HasExited)
            {
                // sing-box removes its WinTun adapter and routes only on a clean shutdown. A killed
                // core leaves 'neoray-tun' behind and the next core hangs opening an adapter of the
                // same name, so ask it to quit first and kill only if it does not.
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                    && await TryCtrlCAsync(process, TimeSpan.FromSeconds(3), cancellationToken).ConfigureAwait(false))
                {
                    return;
                }

                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                {
                    process.Kill(entireProcessTree: true);
                }
                else
                {
                    process.Kill();
                }

                using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                cts.CancelAfter(TimeSpan.FromSeconds(5));
                try
                {
                    await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // best effort
                }
            }
        }
        catch (InvalidOperationException)
        {
            // already exited
        }
        finally
        {
            process.Dispose();
        }
    }

    private static readonly SemaphoreSlim ConsoleGate = new(1, 1);

    /// <summary>
    /// Sends CTRL+C to a core started with CreateNoWindow (it owns a hidden console). The GUI has
    /// no console of its own, so attaching to the child's one for a moment is harmless.
    /// </summary>
    private static async Task<bool> TryCtrlCAsync(Process process, TimeSpan wait, CancellationToken ct)
    {
        await ConsoleGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            bool sent;
            try
            {
                FreeConsole();
                if (!AttachConsole((uint)process.Id))
                    return false;
                SetConsoleCtrlHandler(IntPtr.Zero, true);
                sent = GenerateConsoleCtrlEvent(0 /* CTRL_C_EVENT */, 0);
            }
            catch
            {
                return false;
            }

            var exited = false;
            if (sent)
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(wait);
                try
                {
                    await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
                    exited = true;
                }
                catch (OperationCanceledException) { }
            }

            try
            {
                FreeConsole();
                SetConsoleCtrlHandler(IntPtr.Zero, false);
            }
            catch { /* ignore */ }

            return exited;
        }
        finally
        {
            ConsoleGate.Release();
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FreeConsole();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetConsoleCtrlHandler(IntPtr handlerRoutine, bool add);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GenerateConsoleCtrlEvent(uint dwCtrlEvent, uint dwProcessGroupId);

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        try
        {
            StopAsync().GetAwaiter().GetResult();
        }
        catch
        {
            // ignore on dispose
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;
        _disposed = true;
        try
        {
            await StopAsync().ConfigureAwait(false);
        }
        catch
        {
            // ignore
        }
    }
}
