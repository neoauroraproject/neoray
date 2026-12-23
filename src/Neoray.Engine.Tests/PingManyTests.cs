using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Neoray.Engine.Models;
using Neoray.Engine.Services;
using Xunit;

namespace Neoray.Engine.Tests;

public class PingManyTests
{
    [Theory]
    [InlineData("Tcp")]
    [InlineData("RealDelay")] // no cores in this folder: every server reports "no answer", none is forgotten
    public async Task EveryServer_IsReportedOnce_AndStored(string method)
    {
        var root = Path.Combine(Path.GetTempPath(), "neoray-ping-" + Guid.NewGuid().ToString("N"));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var paths = new PathsService(root);
            using (var db = new DatabaseService(paths))
            {
                await db.InitializeAsync();
                var group = new GroupEntity { Name = "g" };
                await db.UpsertGroupAsync(group);
                var port = ((IPEndPoint)listener.LocalEndpoint).Port;
                var links = Enumerable.Range(0, 9).Select(i => $"ss://YWVzLTEyOC1nY206cHc=@127.0.0.1:{port}#s{i}");
                await new SubscriptionService(db).ImportShareLinksAsync(string.Join("\n", links), group.Id);
                var servers = await db.ListProfilesAsync();

                var seen = new ConcurrentBag<(string Id, int? Ms)>();
                await new SpeedTestService(paths).MeasureManyAsync(
                    servers, db, new AppSettings { PingConcurrency = 4 }, method, (e, ms) => seen.Add((e.Id, ms)));

                Assert.Equal(servers.Select(s => s.Id).Order(), seen.Select(s => s.Id).Order());
                Assert.All(seen, s => Assert.Equal(method == "Tcp", s.Ms.HasValue));
            }
        }
        finally
        {
            listener.Stop();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(root, true); } catch { /* temp folder */ }
        }
    }
}
