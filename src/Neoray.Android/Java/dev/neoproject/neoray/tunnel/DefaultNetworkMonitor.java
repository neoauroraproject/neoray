package dev.neoproject.neoray.tunnel;

import android.content.Context;
import android.net.ConnectivityManager;
import android.net.LinkProperties;
import android.net.Network;
import android.net.NetworkCapabilities;
import android.net.NetworkRequest;
import android.os.Build;
import android.os.Handler;
import android.os.HandlerThread;

import java.net.NetworkInterface;

import io.nekohasekai.libbox.InterfaceUpdateListener;

/**
 * Follows the phone's real default network (Wi-Fi, mobile data) and tells sing-box when it changes,
 * so its own connections move to the new network instead of breaking. The VPN itself is excluded:
 * since Android 9 the plain default-network callback would report the VPN.
 * Adapted from sing-box-for-android (GPL-3.0), DefaultNetworkMonitor/DefaultNetworkListener.
 */
final class DefaultNetworkMonitor {
    private static final Object lock = new Object();
    private static ConnectivityManager connectivity;
    private static Handler handler;
    private static volatile Network defaultNetwork;
    private static InterfaceUpdateListener listener;
    private static boolean registered;

    private static final ConnectivityManager.NetworkCallback callback = new ConnectivityManager.NetworkCallback() {
        @Override
        public void onAvailable(Network network) {
            defaultNetwork = network;
            notifyListener(network);
        }

        @Override
        public void onCapabilitiesChanged(Network network, NetworkCapabilities capabilities) {
            if (network.equals(defaultNetwork)) notifyListener(network);
        }

        @Override
        public void onLost(Network network) {
            if (network.equals(defaultNetwork)) {
                defaultNetwork = null;
                notifyListener(null);
            }
        }
    };

    private DefaultNetworkMonitor() {
    }

    static Network current() {
        return defaultNetwork;
    }

    static void start(Context context) {
        synchronized (lock) {
            if (registered) return;
            connectivity = (ConnectivityManager) context.getSystemService(Context.CONNECTIVITY_SERVICE);
            if (handler == null) {
                HandlerThread thread = new HandlerThread("neoray-network");
                thread.start();
                handler = new Handler(thread.getLooper());
            }
            NetworkRequest request = new NetworkRequest.Builder()
                    .addCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
                    .addCapability(NetworkCapabilities.NET_CAPABILITY_NOT_RESTRICTED)
                    .addCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN)
                    .build();
            if (Build.VERSION.SDK_INT >= 31) {
                connectivity.registerBestMatchingNetworkCallback(request, callback, handler);
            } else if (Build.VERSION.SDK_INT >= 28) {
                connectivity.requestNetwork(request, callback, handler);
            } else if (Build.VERSION.SDK_INT >= 26) {
                connectivity.registerDefaultNetworkCallback(callback, handler);
            } else {
                connectivity.registerDefaultNetworkCallback(callback);
            }
            registered = true;
            if (defaultNetwork == null) defaultNetwork = connectivity.getActiveNetwork();
        }
    }

    static void stop() {
        synchronized (lock) {
            if (!registered) return;
            try {
                connectivity.unregisterNetworkCallback(callback);
            } catch (RuntimeException ignored) {
            }
            registered = false;
            defaultNetwork = null;
        }
    }

    static void setListener(InterfaceUpdateListener newListener) {
        synchronized (lock) {
            listener = newListener;
        }
        notifyListener(defaultNetwork);
    }

    private static void notifyListener(Network network) {
        InterfaceUpdateListener target;
        synchronized (lock) {
            target = listener;
        }
        if (target == null) return;
        if (network == null) {
            target.updateDefaultInterface("", -1, false, false);
            return;
        }
        // Link properties can lag the callback by a moment; retry briefly.
        for (int i = 0; i < 10; i++) {
            LinkProperties link = connectivity.getLinkProperties(network);
            if (link != null && link.getInterfaceName() != null) {
                try {
                    NetworkInterface nic = NetworkInterface.getByName(link.getInterfaceName());
                    if (nic != null) {
                        target.updateDefaultInterface(link.getInterfaceName(), nic.getIndex(), false, false);
                        return;
                    }
                } catch (Exception ignored) {
                }
            }
            try {
                Thread.sleep(100);
            } catch (InterruptedException e) {
                return;
            }
        }
    }
}
