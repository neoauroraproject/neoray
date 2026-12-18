using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using static Neoray.Engine.Safeguard.WfpNative;

namespace Neoray.Engine.Safeguard;

/// <summary>
/// TUN kill switch built on a *dynamic* WFP session. While engaged, an outbound connection is
/// allowed only if it is made by the core itself, goes through the tunnel adapter, is loopback,
/// or stays on the local network. Everything else is blocked, so when the core dies the
/// physical NIC does not quietly take over with the user's real IP.
///
/// Dynamic means Windows deletes the filters the moment this process closes the engine handle
/// or dies. A crashed Neoray can therefore never leave the machine without internet.
/// </summary>
public sealed class KillSwitch : IDisposable
{
    private static readonly Guid SubLayerKey = new("5b1f7b8e-3a54-4d4a-9a39-6e0f1c2d9a11");

    private IntPtr _engine;
    private readonly object _lock = new();

    public bool IsActive
    {
        get { lock (_lock) return _engine != IntPtr.Zero; }
    }

    public string? LastError { get; private set; }

    /// <summary>
    /// Installs (or re-installs) the filters. The new set is committed before the old engine
    /// handle is closed, so re-engaging never opens a gap.
    /// </summary>
    public bool Engage(string coreExePath, string tunInterfaceName, bool allowLan) =>
        Engage([coreExePath], tunInterfaceName, allowLan);

    /// <summary>Same, with every core process that must reach the server allowed (TUN chain: sing-box + Xray).</summary>
    public bool Engage(IReadOnlyList<string> coreExePaths, string tunInterfaceName, bool allowLan,
        IReadOnlyList<string>? allowedServers = null)
    {
        if (!OperatingSystem.IsWindows())
        {
            LastError = "Kill switch requires Windows.";
            return false;
        }

        IntPtr next = IntPtr.Zero;
        try
        {
            var tunLuid = ResolveLuid(tunInterfaceName)
                          ?? throw new InvalidOperationException($"Tunnel adapter '{tunInterfaceName}' not found.");

            next = OpenDynamicEngine();
            Check(FwpmTransactionBegin0(next, 0), "TransactionBegin");
            try
            {
                AddSubLayer(next);
                AddFilters(next, coreExePaths, tunLuid, allowLan, allowedServers ?? []);
                Check(FwpmTransactionCommit0(next), "TransactionCommit");
            }
            catch
            {
                FwpmTransactionAbort0(next);
                throw;
            }

            lock (_lock)
            {
                var old = _engine;
                _engine = next;
                next = IntPtr.Zero;
                if (old != IntPtr.Zero)
                    FwpmEngineClose0(old);
            }

            LastError = null;
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return false;
        }
        finally
        {
            if (next != IntPtr.Zero)
                FwpmEngineClose0(next);
        }
    }

    public void Release()
    {
        lock (_lock)
        {
            if (_engine == IntPtr.Zero)
                return;
            FwpmEngineClose0(_engine);
            _engine = IntPtr.Zero;
        }
    }

    public void Dispose() => Release();

    private static IntPtr OpenDynamicEngine()
    {
        var name = Marshal.StringToHGlobalUni("Neoray Safeguard");
        try
        {
            var session = new FWPM_SESSION0
            {
                displayData = new FWPM_DISPLAY_DATA0 { name = name },
                flags = FWPM_SESSION_FLAG_DYNAMIC,
                txnWaitTimeoutInMSec = 5000,
            };
            Check(FwpmEngineOpen0(null, RPC_C_AUTHN_WINNT, IntPtr.Zero, ref session, out var engine), "EngineOpen");
            return engine;
        }
        finally
        {
            Marshal.FreeHGlobal(name);
        }
    }

    private static void AddSubLayer(IntPtr engine)
    {
        var name = Marshal.StringToHGlobalUni("Neoray Safeguard");
        try
        {
            var sub = new FWPM_SUBLAYER0
            {
                subLayerKey = SubLayerKey,
                displayData = new FWPM_DISPLAY_DATA0 { name = name },
                weight = 0xFFFF, // evaluate before other sublayers' permits can win
            };
            Check(FwpmSubLayerAdd0(engine, ref sub, IntPtr.Zero), "SubLayerAdd");
        }
        finally
        {
            Marshal.FreeHGlobal(name);
        }
    }

    private static void AddFilters(IntPtr engine, IReadOnlyList<string> coreExePaths, ulong tunLuid, bool allowLan,
        IReadOnlyList<string> allowedServers)
    {
        var appIds = new List<IntPtr>();
        try
        {
            foreach (var exe in coreExePaths.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                Check(FwpmGetAppIdFromFileName0(exe, out var id), "GetAppId(core)");
                appIds.Add(id);
            }

            foreach (var layer in new[] { LayerAleAuthConnectV4, LayerAleAuthConnectV6 })
            {
                var v6 = layer == LayerAleAuthConnectV6;
                using var b = new FilterBuilder(engine, layer);

                // Weights: higher is evaluated first; the first terminating match wins.
                for (var i = 0; i < appIds.Count; i++)
                {
                    var appId = appIds[i];
                    b.Add(i == 0 ? "core" : $"core{i}", 15, FWP_ACTION_PERMIT, c => c.Blob(ConditionAleAppId, appId));
                }
                b.Add("tunnel", 14, FWP_ACTION_PERMIT, c => c.UInt64(ConditionIpLocalInterface, tunLuid));

                // A Windows VPN (L2TP, IKEv2…) is dialled by the system, not by a process we can name:
                // allow its server by address.
                for (var i = 0; i < allowedServers.Count; i++)
                {
                    var ip = allowedServers[i];
                    if (!System.Net.IPAddress.TryParse(ip, out var parsed)) continue;
                    var isV6 = parsed.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6;
                    if (isV6 != v6) continue;
                    if (v6) b.Add($"server{i}", 15, FWP_ACTION_PERMIT, c => c.V6(ConditionIpRemoteAddress, ip, 128));
                    else b.Add($"server{i}", 15, FWP_ACTION_PERMIT, c => c.V4(ConditionIpRemoteAddress, ip, 32));
                }
                b.Add("loopback", 13, FWP_ACTION_PERMIT, c => c.FlagsAllSet(ConditionFlags, FWP_CONDITION_FLAG_IS_LOOPBACK));

                // DNS outside the tunnel is the classic leak (Windows asks every adapter's resolver).
                // Blocked before the LAN permit so a router at 192.168.x.1 cannot answer either.
                b.Add("dns", 12, FWP_ACTION_BLOCK, c => c.UInt16(ConditionIpRemotePort, 53));

                // Link-local, multicast and DHCP never leave the local segment but keep the NIC alive.
                if (v6)
                {
                    b.Add("ll6", 11, FWP_ACTION_PERMIT, c => c.V6(ConditionIpRemoteAddress, "fe80::", 10));
                    b.Add("mc6", 11, FWP_ACTION_PERMIT, c => c.V6(ConditionIpRemoteAddress, "ff00::", 8));
                    b.Add("dhcp6", 11, FWP_ACTION_PERMIT, c => c.UInt16(ConditionIpRemotePort, 547));
                    if (allowLan)
                        b.Add("ula", 10, FWP_ACTION_PERMIT, c => c.V6(ConditionIpRemoteAddress, "fc00::", 7));
                }
                else
                {
                    b.Add("ll4", 11, FWP_ACTION_PERMIT, c => c.V4(ConditionIpRemoteAddress, "169.254.0.0", 16));
                    b.Add("mc4", 11, FWP_ACTION_PERMIT, c => c.V4(ConditionIpRemoteAddress, "224.0.0.0", 4));
                    b.Add("bcast", 11, FWP_ACTION_PERMIT, c => c.V4(ConditionIpRemoteAddress, "255.255.255.255", 32));
                    b.Add("dhcp4", 11, FWP_ACTION_PERMIT, c => c.UInt16(ConditionIpRemotePort, 67));
                    if (allowLan)
                    {
                        b.Add("lan10", 10, FWP_ACTION_PERMIT, c => c.V4(ConditionIpRemoteAddress, "10.0.0.0", 8));
                        b.Add("lan172", 10, FWP_ACTION_PERMIT, c => c.V4(ConditionIpRemoteAddress, "172.16.0.0", 12));
                        b.Add("lan192", 10, FWP_ACTION_PERMIT, c => c.V4(ConditionIpRemoteAddress, "192.168.0.0", 16));
                    }
                }

                b.Add("block-all", 0, FWP_ACTION_BLOCK, _ => { });
            }
        }
        finally
        {
            for (var i = 0; i < appIds.Count; i++)
            {
                var id = appIds[i];
                FwpmFreeMemory0(ref id);
            }
        }
    }

    private static ulong? ResolveLuid(string interfaceName)
    {
        var nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n =>
            n.Name.Equals(interfaceName, StringComparison.OrdinalIgnoreCase) ||
            n.Description.Equals(interfaceName, StringComparison.OrdinalIgnoreCase));
        if (nic is null)
            return null;

        var props = nic.GetIPProperties();
        int index;
        try { index = props.GetIPv4Properties().Index; }
        catch { index = props.GetIPv6Properties().Index; }

        return ConvertInterfaceIndexToLuid((uint)index, out var luid) == 0 ? luid : null;
    }

    private static void Check(uint result, string what)
    {
        if (result != 0)
            throw new InvalidOperationException($"WFP {what} failed: 0x{result:X8}");
    }

    /// <summary>Owns the unmanaged memory for one layer's conditions until the filters are added.</summary>
    private sealed class FilterBuilder : IDisposable
    {
        private readonly IntPtr _engine;
        private readonly Guid _layer;
        private readonly List<IntPtr> _allocations = [];

        public FilterBuilder(IntPtr engine, Guid layer)
        {
            _engine = engine;
            _layer = layer;
        }

        public void Add(string name, byte weight, uint action, Action<Conditions> build)
        {
            var conditions = new Conditions(this);
            build(conditions);

            var size = Marshal.SizeOf<FWPM_FILTER_CONDITION0>();
            var array = IntPtr.Zero;
            if (conditions.Items.Count > 0)
            {
                array = Alloc(size * conditions.Items.Count);
                for (var i = 0; i < conditions.Items.Count; i++)
                    Marshal.StructureToPtr(conditions.Items[i], array + i * size, false);
            }

            var display = Marshal.StringToHGlobalUni($"Neoray Safeguard: {name}");
            _allocations.Add(display);

            var filter = new FWPM_FILTER0
            {
                filterKey = Guid.NewGuid(),
                displayData = new FWPM_DISPLAY_DATA0 { name = display },
                layerKey = _layer,
                subLayerKey = SubLayerKey,
                weight = new FWP_VALUE0 { type = FWP_UINT8, value = weight },
                numFilterConditions = (uint)conditions.Items.Count,
                filterCondition = array,
                action = new FWPM_ACTION0 { type = action },
            };

            Check(FwpmFilterAdd0(_engine, ref filter, IntPtr.Zero, out _), $"FilterAdd({name})");
        }

        public IntPtr Alloc(int bytes)
        {
            var p = Marshal.AllocHGlobal(bytes);
            _allocations.Add(p);
            return p;
        }

        public void Dispose()
        {
            foreach (var p in _allocations)
                Marshal.FreeHGlobal(p);
            _allocations.Clear();
        }
    }

    private sealed class Conditions
    {
        private readonly FilterBuilder _owner;

        public Conditions(FilterBuilder owner) => _owner = owner;

        public List<FWPM_FILTER_CONDITION0> Items { get; } = [];

        public void Blob(Guid field, IntPtr blob) =>
            Items.Add(Make(field, FWP_MATCH_EQUAL, FWP_BYTE_BLOB_TYPE, blob));

        public void UInt64(Guid field, ulong value)
        {
            var p = _owner.Alloc(sizeof(ulong));
            Marshal.WriteInt64(p, unchecked((long)value));
            Items.Add(Make(field, FWP_MATCH_EQUAL, FWP_UINT64, p));
        }

        public void UInt16(Guid field, ushort value) =>
            Items.Add(Make(field, FWP_MATCH_EQUAL, FWP_UINT16, value));

        public void FlagsAllSet(Guid field, uint flags) =>
            Items.Add(Make(field, FWP_MATCH_FLAGS_ALL_SET, FWP_UINT32, (IntPtr)flags));

        public void V4(Guid field, string address, int prefix)
        {
            var bytes = IPAddress.Parse(address).GetAddressBytes();
            var addr = (uint)(bytes[0] << 24 | bytes[1] << 16 | bytes[2] << 8 | bytes[3]);
            var mask = prefix == 0 ? 0u : uint.MaxValue << (32 - prefix);
            var p = _owner.Alloc(Marshal.SizeOf<FWP_V4_ADDR_AND_MASK>());
            Marshal.StructureToPtr(new FWP_V4_ADDR_AND_MASK { addr = addr & mask, mask = mask }, p, false);
            Items.Add(Make(field, FWP_MATCH_EQUAL, FWP_V4_ADDR_MASK, p));
        }

        public void V6(Guid field, string address, int prefix)
        {
            var ip = IPAddress.Parse(address);
            if (ip.AddressFamily != AddressFamily.InterNetworkV6)
                throw new ArgumentException("IPv6 address expected", nameof(address));
            var p = _owner.Alloc(FWP_V6_ADDR_AND_MASK_SIZE);
            Marshal.Copy(ip.GetAddressBytes(), 0, p, 16);
            Marshal.WriteByte(p, 16, (byte)prefix);
            Items.Add(Make(field, FWP_MATCH_EQUAL, FWP_V6_ADDR_MASK, p));
        }

        private static FWPM_FILTER_CONDITION0 Make(Guid field, uint match, uint type, IntPtr value) => new()
        {
            fieldKey = field,
            matchType = match,
            conditionValue = new FWP_VALUE0 { type = type, value = value },
        };
    }
}
