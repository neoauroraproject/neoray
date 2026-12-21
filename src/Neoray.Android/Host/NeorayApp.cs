using Android.App;
using Android.Runtime;
using Dev.Neoproject.Neoray.Bridge;
using Neoray.Android.Platform;
using Neoray.Android.ViewModels;
using Neoray.Engine.Locking;

namespace Neoray.Android.Host;

/// <summary>
/// The process. The screens are Kotlin (android/ui, dev.neoproject.neoray.ui.MainActivity); this
/// starts the C# core before any of them and registers it with the bridge.
/// </summary>
[Application(Label = "Neoray", Icon = "@mipmap/appicon", AllowBackup = false, SupportsRtl = true,
    NetworkSecurityConfig = "@xml/network_security_config")]
public sealed class NeorayApp(IntPtr handle, JniHandleOwnership transfer) : Application(handle, transfer)
{
    public static MobileViewModel? Core { get; private set; }

    public override void OnCreate()
    {
        base.OnCreate();
        // Async continuations come back to the main thread, as they did under Avalonia.
        if (SynchronizationContext.Current is null)
            SynchronizationContext.SetSynchronizationContext(new LooperContext());

        // Locked configs, server secrets in the database and the lock clock guard are sealed with a
        // key that never leaves this phone's Keystore (DPAPI's job on Windows).
        LocalSecret.Store ??= new KeystoreSecretStore();

        var vm = Core = new MobileViewModel(this);
        StateWriter.Attach(vm);
        Bridge.Host = new CoreHost(vm);
        _ = vm.InitializeAsync();
    }

    private sealed class LooperContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => Ui.Post(() => d(state));

        public override void Send(SendOrPostCallback d, object? state)
        {
            if (Ui.IsMain) d(state);
            else base.Send(d, state);
        }

        public override SynchronizationContext CreateCopy() => this;
    }
}
