using System.Text.Json;
using Dev.Neoproject.Neoray.Bridge;
using Neoray.Android.ViewModels;
using Neoray.Engine.Services;

namespace Neoray.Android.Host;

/// <summary>Answers the screens' calls (Bridge.call) with the view-model, on the main thread.</summary>
public sealed class CoreHost(MobileViewModel vm) : Java.Lang.Object, IBridgeHost
{
    public void Call(string? method, string? argsJson, IBridgeReply? reply)
    {
        Ui.Post(async () =>
        {
            try
            {
                using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson);
                var result = await vm.HandleAsync(method ?? "", doc.RootElement.Clone());
                reply?.Done(result, null);
            }
            catch (Exception ex)
            {
                var inner = ConnectivityService.Unwrap(ex);
                global::Android.Util.Log.Warn("Neoray", $"{method} failed: {inner}");
                reply?.Done(null, string.IsNullOrWhiteSpace(inner.Message) ? "Something went wrong." : inner.Message);
            }
        });
    }
}
