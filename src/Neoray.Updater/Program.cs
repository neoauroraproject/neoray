using System.IO.Compression;

namespace Neoray.Updater;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        string? package = null;
        string? target = null;
        var waitPid = 0;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--package" when i + 1 < args.Length:
                    package = args[++i].Trim('"');
                    break;
                case "--target" when i + 1 < args.Length:
                    target = args[++i].Trim('"');
                    break;
                case "--wait-pid" when i + 1 < args.Length:
                    _ = int.TryParse(args[++i], out waitPid);
                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(package) || string.IsNullOrWhiteSpace(target))
        {
            Console.Error.WriteLine("Usage: Neoray.Updater --package <zip> --target <Neoray.exe> [--wait-pid <pid>]");
            return 1;
        }

        if (waitPid > 0)
        {
            try
            {
                var proc = System.Diagnostics.Process.GetProcessById(waitPid);
                proc.WaitForExit(120_000);
            }
            catch
            {
                // already exited
            }

            await Task.Delay(800);
        }

        var targetDir = Path.GetDirectoryName(Path.GetFullPath(target))!;
        var stagingExtract = Path.Combine(Path.GetTempPath(), "neoray-update-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stagingExtract);

        try
        {
            if (package.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                ZipFile.ExtractToDirectory(package, stagingExtract, overwriteFiles: true);
            else
                File.Copy(package, Path.Combine(stagingExtract, Path.GetFileName(package)), true);

            foreach (var file in Directory.EnumerateFiles(stagingExtract, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(stagingExtract, file);
                var dest = Path.Combine(targetDir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                // retry replace
                for (var attempt = 0; attempt < 10; attempt++)
                {
                    try
                    {
                        File.Copy(file, dest, overwrite: true);
                        break;
                    }
                    catch when (attempt < 9)
                    {
                        await Task.Delay(400);
                    }
                }
            }

            var relaunch = File.Exists(target) ? target : Path.Combine(targetDir, "Neoray.exe");
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = relaunch,
                UseShellExecute = true,
                WorkingDirectory = targetDir
            });
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 2;
        }
        finally
        {
            try { Directory.Delete(stagingExtract, true); } catch { /* ignore */ }
        }
    }
}
