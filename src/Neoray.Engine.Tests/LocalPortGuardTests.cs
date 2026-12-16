using System.Net;
using System.Net.Sockets;
using Neoray.Engine.Models;
using Neoray.Engine.Services;
using Xunit;

namespace Neoray.Engine.Tests;

public sealed class LocalPortGuardTests
{
    [Fact]
    public void BusyPort_IsMoved_WhenNoCoreOfOursHoldsIt_AndKeptWhenOneDoes()
    {
        var holder = new TcpListener(IPAddress.Loopback, 0);
        holder.Start();
        try
        {
            var busy = ((IPEndPoint)holder.LocalEndpoint).Port;

            var keep = new AppSettings { MixedPort = busy, HttpPort = 0, SocksPort = 0, ClashApiPort = 0 };
            Assert.Empty(LocalPortGuard.EnsureBindable(keep, ownCoreRunning: true));
            Assert.Equal(busy, keep.MixedPort);

            var move = new AppSettings { MixedPort = busy, HttpPort = 0, SocksPort = 0, ClashApiPort = 0 };
            var moved = LocalPortGuard.EnsureBindable(move, ownCoreRunning: false);
            Assert.Single(moved);
            Assert.NotEqual(busy, move.MixedPort);
        }
        finally
        {
            holder.Stop();
        }
    }

    [Fact]
    public void DuplicatePorts_AreSplit()
    {
        var s = new AppSettings { MixedPort = 0, ClashApiPort = 0 };
        var free = new TcpListener(IPAddress.Loopback, 0);
        free.Start();
        var port = ((IPEndPoint)free.LocalEndpoint).Port;
        free.Stop();

        s.MixedPort = port;
        s.HttpPort = port;
        s.SocksPort = 0;
        LocalPortGuard.EnsureBindable(s, ownCoreRunning: false);
        Assert.NotEqual(s.MixedPort, s.HttpPort);
    }
}
