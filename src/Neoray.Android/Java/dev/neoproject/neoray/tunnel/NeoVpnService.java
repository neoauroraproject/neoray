package dev.neoproject.neoray.tunnel;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.content.pm.ServiceInfo;
import android.net.ConnectivityManager;
import android.net.IpPrefix;
import android.net.LinkProperties;
import android.net.Network;
import android.net.NetworkCapabilities;
import android.net.RouteInfo;
import android.net.VpnService;
import android.os.Build;
import android.os.ParcelFileDescriptor;
import android.os.Process;
import android.system.OsConstants;
import android.util.Log;

import org.json.JSONException;
import org.json.JSONObject;

import java.io.File;
import java.io.IOException;
import java.net.Inet6Address;
import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.net.InterfaceAddress;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.util.ArrayList;
import java.util.Collections;
import java.util.Iterator;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.RejectedExecutionException;

import dev.neoproject.neoray.bridge.Bridge;
import dev.neoproject.neoray.bridge.BridgeReply;
import dev.neoproject.neoray.bridge.NotificationFactory;
import io.nekohasekai.libbox.BridgeOptions;
import io.nekohasekai.libbox.BridgeSession;
import io.nekohasekai.libbox.CommandServer;
import io.nekohasekai.libbox.CommandServerHandler;
import io.nekohasekai.libbox.ConnectionOwner;
import io.nekohasekai.libbox.InterfaceUpdateListener;
import io.nekohasekai.libbox.Libbox;
import io.nekohasekai.libbox.LocalDNSTransport;
import io.nekohasekai.libbox.NeighborUpdateListener;
import io.nekohasekai.libbox.NetworkInterfaceIterator;
import io.nekohasekai.libbox.OverrideOptions;
import io.nekohasekai.libbox.PlatformInterface;
import io.nekohasekai.libbox.PlatformUser;
import io.nekohasekai.libbox.RoutePrefix;
import io.nekohasekai.libbox.RoutePrefixIterator;
import io.nekohasekai.libbox.SetupOptions;
import io.nekohasekai.libbox.ShellSession;
import io.nekohasekai.libbox.StringIterator;
import io.nekohasekai.libbox.SystemProxyStatus;
import io.nekohasekai.libbox.TunOptions;
import io.nekohasekai.libbox.WIFIState;
import io.nekohasekai.xraycore.SocketProtector;
import io.nekohasekai.xraycore.Xraycore;

/**
 * Neoray's VPN: runs sing-box (libbox) in this process and hands it the tunnel. A server sing-box can't
 * speak to is reached through Xray (android/xraycore), on a loopback port behind it. Started and stopped
 * by the C# app with intents (see TunnelContract); reports its state back as a broadcast.
 * The platform glue follows sing-box-for-android (GPL-3.0), VPNService/BoxService/PlatformInterfaceWrapper.
 */
public final class NeoVpnService extends VpnService implements PlatformInterface, CommandServerHandler {
    private static final String TAG = "NeorayTunnel";
    private static final String CHANNEL = "tunnel";
    private static final int NOTIFICATION_ID = 1;
    private static volatile int state = TunnelContract.STATE_STOPPED;
    private static boolean libboxReady;

    private final Object gate = new Object();
    private CommandServer commandServer;
    private ParcelFileDescriptor tun;
    private String title = "Neoray";

    private final Object noticeLock = new Object();
    /** Guarded by noticeLock: a refresh must not post the notification again once it was removed. */
    private boolean noticeShown;
    private final Runnable noticeRefresher = new Runnable() {
        @Override
        public void run() {
            refreshNotification();
        }
    };

    /**
     * Starts and stops, one at a time and in the order they were asked for. On threads of their own a
     * late stop could end a newer start.
     */
    private final ExecutorService work = Executors.newSingleThreadExecutor();
    private volatile int lastStartId;
    private volatile boolean destroyed;

    private void stopInBackground() {
        final int startId = lastStartId;
        try {
            work.execute(new Runnable() {
                @Override
                public void run() {
                    stopTunnel(startId);
                }
            });
        } catch (RejectedExecutionException ignored) {
            // destroyed: onDestroy stopped the tunnel
        }
    }

    /** Read by the C# app through reflection when it opens while the VPN is already running. */
    public static int currentState() {
        return state;
    }

    @Override
    public int onStartCommand(Intent intent, int flags, final int startId) {
        lastStartId = startId;
        String action = intent == null ? null : intent.getAction();
        if (TunnelContract.ACTION_STOP.equals(action)) {
            stopInBackground();
            return START_NOT_STICKY;
        }
        if (TunnelContract.ACTION_USER_STOP.equals(action)) {
            userStop();
            return START_NOT_STICKY;
        }
        if (TunnelContract.ACTION_HOLD.equals(action)) {
            if (state != TunnelContract.STATE_STARTED) showForeground("Connecting…");
            return START_NOT_STICKY;
        }
        if (TunnelContract.ACTION_START.equals(action)) {
            String path = intent.getStringExtra(TunnelContract.EXTRA_CONFIG_PATH);
            String name = intent.getStringExtra(TunnelContract.EXTRA_TITLE);
            if (name != null && !name.isEmpty()) title = name;
            // Must be foreground within seconds of startForegroundService, before the slow start.
            showForeground("Connecting…");
            final String configPath = path;
            final String xrayPath = intent.getStringExtra(TunnelContract.EXTRA_XRAY_PATH);
            work.execute(new Runnable() {
                @Override
                public void run() {
                    startTunnel(configPath, xrayPath, startId);
                }
            });
            // If Android kills the service (memory, battery savers), it starts it again with this
            // same intent, so the VPN comes back by itself instead of staying off.
            return START_REDELIVER_INTENT;
        }
        // Started by the system (always-on VPN) without our extras: nothing to run yet.
        if (state == TunnelContract.STATE_STOPPED) stopSelf();
        return START_NOT_STICKY;
    }

    @Override
    public void onCreate() {
        super.onCreate();
        Bridge.setNotificationRefresher(noticeRefresher);
    }

    @Override
    public void onRevoke() {
        // Another app took the VPN, or the user turned it off in Settings.
        userStop();
    }

    /** The person ended the VPN outside the app: the core hears it first, or it would reconnect. */
    private void userStop() {
        if (Bridge.getHost() != null) {
            Bridge.call("disconnect", "{}", new BridgeReply() {
                @Override
                public void done(String resultJson, String error) {
                    stopInBackground();
                }
            });
        } else {
            stopInBackground();
        }
    }

    @Override
    public void onDestroy() {
        Bridge.setNotificationRefresher(null);
        destroyed = true;
        work.shutdown();
        stopTunnel(lastStartId);
        super.onDestroy();
    }

    // ── start / stop ────────────────────────────────────────────────────────

    private void startTunnel(String configPath, String xrayPath, int startId) {
        synchronized (gate) {
            if (destroyed) return;
            setState(TunnelContract.STATE_STARTING, null);
            try {
                if (configPath == null) throw new IllegalArgumentException("no config");
                String config = readText(configPath);
                setupLibbox(this);
                DefaultNetworkMonitor.start(this);
                if (commandServer == null) {
                    commandServer = new CommandServer(this, this);
                    commandServer.start();
                }
                // Before sing-box, which sends to it from the first packet on.
                Xraycore.stop();
                if (xrayPath != null) Xraycore.start(readText(xrayPath), xrayProtector);
                commandServer.startOrReloadService(config, new OverrideOptions());
                showForeground("Connected");
                setState(TunnelContract.STATE_STARTED, null);
            } catch (Exception e) {
                Log.e(TAG, "start failed", e);
                closeAll();
                leaveForeground(startId);
                stopSelf(startId);
                setState(TunnelContract.STATE_STOPPED, cleanMessage(e));
            }
        }
    }

    /** @param startId ends the service only if nothing was asked of it since. */
    private void stopTunnel(int startId) {
        synchronized (gate) {
            if (state == TunnelContract.STATE_STOPPED && commandServer == null) {
                // Nothing runs, but the notification may be up (ACTION_HOLD).
                leaveForeground(startId);
                stopSelf(startId);
                return;
            }
            setState(TunnelContract.STATE_STOPPING, null);
            closeAll();
            // Before the state goes out: whoever waits for "stopped" may start the service again at once.
            leaveForeground(startId);
            stopSelf(startId);
            setState(TunnelContract.STATE_STOPPED, null);
        }
    }

    private void closeAll() {
        ParcelFileDescriptor fd = tun;
        tun = null;
        if (fd != null) {
            try {
                fd.close();
            } catch (Exception ignored) {
            }
        }
        CommandServer server = commandServer;
        commandServer = null;
        if (server != null) {
            try {
                server.closeService();
            } catch (Exception e) {
                Log.w(TAG, "close service", e);
            }
            server.close();
        }
        Xraycore.stop();
        DefaultNetworkMonitor.stop();
    }

    /** Xray's own sockets must skip the tunnel too. */
    private final SocketProtector xrayProtector = new SocketProtector() {
        @Override
        public boolean protect(int fd) {
            return NeoVpnService.this.protect(fd);
        }
    };

    private static String readText(String path) throws IOException {
        return new String(Files.readAllBytes(new File(path).toPath()), StandardCharsets.UTF_8);
    }

    private static synchronized void setupLibbox(Context context) throws Exception {
        if (libboxReady) return;
        SetupOptions options = new SetupOptions();
        options.setBasePath(context.getFilesDir().getPath());
        File working = new File(context.getFilesDir(), "libbox");
        working.mkdirs();
        options.setWorkingPath(working.getPath());
        options.setTempPath(context.getCacheDir().getPath());
        options.setLogMaxLines(3000);
        options.setCrashReportSource("Neoray");
        Libbox.setup(options);
        libboxReady = true;
    }

    private void setState(int newState, String error) {
        state = newState;
        // Straight to the core: Android holds broadcasts back from an app whose last service just
        // ended, so "stopped" could arrive seconds late, even after a newer start.
        if (Bridge.getHost() != null) {
            try {
                JSONObject args = new JSONObject().put("state", newState);
                if (error != null) args.put("error", error);
                Bridge.call("tunnelState", args.toString(), new BridgeReply() {
                    @Override
                    public void done(String resultJson, String failure) {
                    }
                });
                return;
            } catch (JSONException e) {
                Log.w(TAG, "state", e);
            }
        }
        Intent intent = new Intent(TunnelContract.ACTION_STATUS).setPackage(getPackageName());
        intent.putExtra(TunnelContract.EXTRA_STATE, newState);
        if (error != null) intent.putExtra(TunnelContract.EXTRA_ERROR, error);
        sendBroadcast(intent);
    }

    private static String cleanMessage(Exception e) {
        String message = e.getMessage();
        return message == null || message.isEmpty() ? e.getClass().getSimpleName() : message;
    }

    // ── notification ────────────────────────────────────────────────────────

    /** The notification's few texts in the language chosen in the app (saved by the UI's Lang). */
    private String translated(String english) {
        String lang = getSharedPreferences("neoray_ui", Context.MODE_PRIVATE).getString("lang", "en");
        String[] t;
        if ("fa".equals(lang)) t = new String[] { "در حال اتصال…", "متصل", "قطع اتصال" };
        else if ("ru".equals(lang)) t = new String[] { "Подключение…", "Подключено", "Отключить" };
        else if ("zh".equals(lang)) t = new String[] { "正在连接…", "已连接", "断开" };
        else return english;
        return english.startsWith("Connecting") ? t[0] : english.equals("Connected") ? t[1] : english.equals("Disconnect") ? t[2] : english;
    }

    private void showForeground(String status) {
        if (Build.VERSION.SDK_INT >= 26) {
            NotificationManager manager = (NotificationManager) getSystemService(Context.NOTIFICATION_SERVICE);
            NotificationChannel channel = new NotificationChannel(CHANNEL, "VPN", NotificationManager.IMPORTANCE_LOW);
            channel.setShowBadge(false);
            manager.createNotificationChannel(channel);
        }
        Notification notification = buildNotification(status,
                status.equals("Connected") ? TunnelContract.STATE_STARTED : TunnelContract.STATE_STARTING);
        synchronized (noticeLock) {
            if (Build.VERSION.SDK_INT >= 34) {
                startForeground(NOTIFICATION_ID, notification, ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE);
            } else {
                startForeground(NOTIFICATION_ID, notification);
            }
            noticeShown = true;
        }
    }

    private void refreshNotification() {
        int now = state;
        if (now == TunnelContract.STATE_STOPPING) return;
        Notification notification = buildNotification(now == TunnelContract.STATE_STARTED ? "Connected" : "Connecting…", now);
        synchronized (noticeLock) {
            if (!noticeShown) return;
            ((NotificationManager) getSystemService(Context.NOTIFICATION_SERVICE)).notify(NOTIFICATION_ID, notification);
        }
    }

    /** The full notification comes from the screens' side (ui/widget/Notice.kt); this plain one is the fallback. */
    private Notification buildNotification(String status, int tunnelState) {
        NotificationFactory factory = Bridge.getNotificationFactory();
        if (factory != null) {
            try {
                return (Notification) factory.build(this, CHANNEL, title, tunnelState);
            } catch (RuntimeException e) {
                Log.w(TAG, "notification", e);
            }
        }
        int flags = PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE;
        Intent open = getPackageManager().getLaunchIntentForPackage(getPackageName());
        PendingIntent stopIntent = PendingIntent.getService(this, 1,
                new Intent(TunnelContract.ACTION_USER_STOP).setClass(this, NeoVpnService.class), flags);
        Notification.Builder builder = Build.VERSION.SDK_INT >= 26
                ? new Notification.Builder(this, CHANNEL)
                : new Notification.Builder(this);
        builder.setSmallIcon(getApplicationInfo().icon)
                .setContentTitle(title)
                .setContentText(translated(status))
                .setOngoing(true)
                .setShowWhen(false)
                .setOnlyAlertOnce(true)
                .addAction(new Notification.Action.Builder(0, translated("Disconnect"), stopIntent).build());
        if (open != null) builder.setContentIntent(PendingIntent.getActivity(this, 0, open, flags));
        return builder.build();
    }

    /** Not when something newer was asked for: its notification is already up and has to stay. */
    private void leaveForeground(int startId) {
        if (startId != lastStartId && !destroyed) return;
        synchronized (noticeLock) {
            noticeShown = false;
            stopForeground(STOP_FOREGROUND_REMOVE);
        }
    }

    // ── PlatformInterface: the tunnel ───────────────────────────────────────

    @Override
    public int openTun(TunOptions options) throws Exception {
        if (prepare(this) != null) throw new IllegalStateException("android: missing VPN permission");
        Builder builder = new Builder().setSession(title).setMtu(options.getMTU());
        if (Build.VERSION.SDK_INT >= 29) builder.setMetered(false);

        RoutePrefixIterator v4 = options.getInet4Address();
        boolean hasV4 = false;
        while (v4.hasNext()) {
            RoutePrefix p = v4.next();
            builder.addAddress(p.address(), p.prefix());
            hasV4 = true;
        }
        RoutePrefixIterator v6 = options.getInet6Address();
        boolean hasV6 = false;
        while (v6.hasNext()) {
            RoutePrefix p = v6.next();
            builder.addAddress(p.address(), p.prefix());
            hasV6 = true;
        }

        if (options.getAutoRoute()) {
            try {
                StringIterator dns = options.getDNSServerAddress();
                while (dns.hasNext()) builder.addDnsServer(dns.next());
            } catch (Exception e) {
                Log.w(TAG, "no tunnel DNS", e);
            }

            if (Build.VERSION.SDK_INT >= 33) {
                RoutePrefixIterator r4 = options.getInet4RouteAddress();
                if (r4.hasNext()) {
                    while (r4.hasNext()) builder.addRoute(toIpPrefix(r4.next()));
                } else if (hasV4) {
                    builder.addRoute("0.0.0.0", 0);
                }
                RoutePrefixIterator r6 = options.getInet6RouteAddress();
                if (r6.hasNext()) {
                    while (r6.hasNext()) builder.addRoute(toIpPrefix(r6.next()));
                } else if (hasV6) {
                    builder.addRoute("::", 0);
                }
                RoutePrefixIterator x4 = options.getInet4RouteExcludeAddress();
                while (x4.hasNext()) builder.excludeRoute(toIpPrefix(x4.next()));
                RoutePrefixIterator x6 = options.getInet6RouteExcludeAddress();
                while (x6.hasNext()) builder.excludeRoute(toIpPrefix(x6.next()));
            } else {
                RoutePrefixIterator r4 = options.getInet4RouteRange();
                while (r4.hasNext()) {
                    RoutePrefix p = r4.next();
                    builder.addRoute(p.address(), p.prefix());
                }
                RoutePrefixIterator r6 = options.getInet6RouteRange();
                while (r6.hasNext()) {
                    RoutePrefix p = r6.next();
                    builder.addRoute(p.address(), p.prefix());
                }
            }

            StringIterator include = options.getIncludePackage();
            while (include.hasNext()) {
                try {
                    builder.addAllowedApplication(include.next());
                } catch (PackageManager.NameNotFoundException ignored) {
                }
            }
            StringIterator exclude = options.getExcludePackage();
            while (exclude.hasNext()) {
                try {
                    builder.addDisallowedApplication(exclude.next());
                } catch (PackageManager.NameNotFoundException ignored) {
                }
            }
        }

        ParcelFileDescriptor fd = builder.establish();
        if (fd == null) throw new IllegalStateException("android: VPN permission was revoked");
        tun = fd;
        return fd.getFd();
    }

    private static IpPrefix toIpPrefix(RoutePrefix p) throws Exception {
        return new IpPrefix(InetAddress.getByName(p.address()), (int) p.prefix());
    }

    @Override
    public boolean usePlatformAutoDetectInterfaceControl() {
        return true;
    }

    @Override
    public void autoDetectInterfaceControl(int fd) {
        // sing-box's own sockets must skip the tunnel, or they would loop back into it.
        protect(fd);
    }

    @Override
    public LocalDNSTransport localDNSTransport() {
        return LocalResolver.INSTANCE;
    }

    @Override
    public void startDefaultInterfaceMonitor(InterfaceUpdateListener listener) {
        DefaultNetworkMonitor.setListener(listener);
    }

    @Override
    public void closeDefaultInterfaceMonitor(InterfaceUpdateListener listener) {
        DefaultNetworkMonitor.setListener(null);
    }

    @Override
    public NetworkInterfaceIterator getInterfaces() throws Exception {
        ConnectivityManager cm = (ConnectivityManager) getSystemService(Context.CONNECTIVITY_SERVICE);
        List<java.net.NetworkInterface> nics = Collections.list(java.net.NetworkInterface.getNetworkInterfaces());
        List<io.nekohasekai.libbox.NetworkInterface> result = new ArrayList<>();
        for (Network network : cm.getAllNetworks()) {
            LinkProperties link = cm.getLinkProperties(network);
            NetworkCapabilities caps = cm.getNetworkCapabilities(network);
            if (link == null || caps == null || link.getInterfaceName() == null) continue;
            java.net.NetworkInterface nic = null;
            for (java.net.NetworkInterface candidate : nics) {
                if (candidate.getName().equals(link.getInterfaceName())) {
                    nic = candidate;
                    break;
                }
            }
            if (nic == null) continue;

            io.nekohasekai.libbox.NetworkInterface box = new io.nekohasekai.libbox.NetworkInterface();
            box.setName(link.getInterfaceName());
            box.setIndex(nic.getIndex());
            try {
                box.setMTU(nic.getMTU());
            } catch (Exception ignored) {
            }
            List<String> dns = new ArrayList<>();
            for (InetAddress a : link.getDnsServers()) if (a.getHostAddress() != null) dns.add(a.getHostAddress());
            box.setDNSServer(new StringArray(dns));
            List<String> gateways = new ArrayList<>();
            for (RouteInfo route : link.getRoutes()) {
                if (route.getDestination().getPrefixLength() == 0 && route.getGateway() != null
                        && !route.getGateway().isAnyLocalAddress() && route.getGateway().getHostAddress() != null) {
                    gateways.add(route.getGateway().getHostAddress());
                }
            }
            box.setGateway(new StringArray(gateways));
            if (caps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI)) box.setType(Libbox.InterfaceTypeWIFI);
            else if (caps.hasTransport(NetworkCapabilities.TRANSPORT_CELLULAR)) box.setType(Libbox.InterfaceTypeCellular);
            else if (caps.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET)) box.setType(Libbox.InterfaceTypeEthernet);
            else box.setType(Libbox.InterfaceTypeOther);
            List<String> addresses = new ArrayList<>();
            for (InterfaceAddress a : nic.getInterfaceAddresses()) {
                InetAddress ip = a.getAddress();
                String host = ip instanceof Inet6Address
                        ? Inet6Address.getByAddress(ip.getAddress()).getHostAddress()
                        : ip.getHostAddress();
                addresses.add(host + "/" + a.getNetworkPrefixLength());
            }
            box.setAddresses(new StringArray(addresses));
            int flags = 0;
            if (caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)) flags = OsConstants.IFF_UP | OsConstants.IFF_RUNNING;
            if (nic.isLoopback()) flags |= OsConstants.IFF_LOOPBACK;
            if (nic.isPointToPoint()) flags |= OsConstants.IFF_POINTOPOINT;
            if (nic.supportsMulticast()) flags |= OsConstants.IFF_MULTICAST;
            box.setFlags(flags);
            box.setMetered(!caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_NOT_METERED));
            result.add(box);
        }
        return new InterfaceArray(result.iterator());
    }

    @Override
    public ConnectionOwner findConnectionOwner(int ipProtocol, String sourceAddress, int sourcePort,
                                               String destinationAddress, int destinationPort) throws Exception {
        ConnectionOwner owner;
        if (Build.VERSION.SDK_INT >= 29) {
            ConnectivityManager cm = (ConnectivityManager) getSystemService(Context.CONNECTIVITY_SERVICE);
            int uid = cm.getConnectionOwnerUid(ipProtocol,
                    new InetSocketAddress(sourceAddress, sourcePort),
                    new InetSocketAddress(destinationAddress, destinationPort));
            if (uid == Process.INVALID_UID) throw new IllegalStateException("android: connection owner not found");
            owner = new ConnectionOwner();
            owner.setUserId(uid);
        } else {
            owner = Libbox.findConnectionOwner(ipProtocol, sourceAddress, sourcePort, destinationAddress, destinationPort);
        }
        String[] packages = getPackageManager().getPackagesForUid(owner.getUserId());
        List<String> names = new ArrayList<>();
        if (packages != null) Collections.addAll(names, packages);
        owner.setUserName(names.isEmpty() ? "" : names.get(0));
        owner.setAndroidPackageNames(new StringArray(names));
        return owner;
    }

    @Override
    public boolean underNetworkExtension() {
        return false;
    }

    @Override
    public boolean underAppStore() {
        return false;
    }

    @Override
    public boolean includeAllNetworks() {
        return false;
    }

    @Override
    public WIFIState readWIFIState() {
        return null; // needs location permission; nothing in Neoray's configs uses Wi-Fi rules yet
    }

    @Override
    public void clearDNSCache() {
    }

    @Override
    public void sendNotification(io.nekohasekai.libbox.Notification notification) {
    }

    @Override
    public void cancelNotification(String identifier, int typeID) {
    }

    @Override
    public void startNeighborMonitor(NeighborUpdateListener listener) {
    }

    @Override
    public void closeNeighborMonitor(NeighborUpdateListener listener) {
    }

    @Override
    public void registerMyInterface(String name) {
    }

    @Override
    public boolean usePlatformShell() {
        return false;
    }

    @Override
    public void checkPlatformShell() throws Exception {
        throw new UnsupportedOperationException("not supported");
    }

    @Override
    public ShellSession openShellSession(PlatformUser user, String command, StringIterator environ, String term,
                                         int rows, int cols) throws Exception {
        throw new UnsupportedOperationException("not supported");
    }

    @Override
    public PlatformUser lookupUser(String username) throws Exception {
        throw new UnsupportedOperationException("not supported");
    }

    @Override
    public String lookupSFTPServer() throws Exception {
        throw new UnsupportedOperationException("not supported");
    }

    @Override
    public String readSystemSSHHostKey() throws Exception {
        throw new UnsupportedOperationException("not supported");
    }

    @Override
    public String tailscaleHostname() {
        return Build.MANUFACTURER + " " + Build.MODEL;
    }

    @Override
    public boolean usePlatformBridge() {
        return false;
    }

    @Override
    public BridgeSession createBridge(BridgeOptions options) throws Exception {
        throw new UnsupportedOperationException("not supported");
    }

    // ── CommandServerHandler ────────────────────────────────────────────────

    @Override
    public void serviceStop() {
        stopInBackground();
    }

    @Override
    public void serviceReload() {
    }

    @Override
    public SystemProxyStatus getSystemProxyStatus() {
        return new SystemProxyStatus();
    }

    @Override
    public void setSystemProxyEnabled(boolean enabled) {
    }

    @Override
    public void triggerNativeCrash() {
    }

    @Override
    public void writeDebugMessage(String message) {
        Log.d("sing-box", message);
    }

    @Override
    public int connectSSHAgent() {
        return -1;
    }

    // ── iterators handed to Go ──────────────────────────────────────────────

    static final class StringArray implements StringIterator {
        private final List<String> items;
        private int index;

        StringArray(List<String> items) {
            this.items = items;
        }

        @Override
        public int len() {
            return items.size();
        }

        @Override
        public boolean hasNext() {
            return index < items.size();
        }

        @Override
        public String next() {
            return items.get(index++);
        }
    }

    private static final class InterfaceArray implements NetworkInterfaceIterator {
        private final Iterator<io.nekohasekai.libbox.NetworkInterface> iterator;

        InterfaceArray(Iterator<io.nekohasekai.libbox.NetworkInterface> iterator) {
            this.iterator = iterator;
        }

        @Override
        public boolean hasNext() {
            return iterator.hasNext();
        }

        @Override
        public io.nekohasekai.libbox.NetworkInterface next() {
            return iterator.next();
        }
    }
}
