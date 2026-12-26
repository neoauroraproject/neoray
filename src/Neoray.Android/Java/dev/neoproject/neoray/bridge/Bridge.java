package dev.neoproject.neoray.bridge;

/**
 * Where the screens (Kotlin, Jetpack Compose) meet Neoray's core (C#, Neoray.Core). The C# side
 * registers a {@link BridgeHost} when the process starts and pushes a full state snapshot whenever
 * something changes; the screens register a {@link BridgeListener} and call operations by name.
 * Everything crossing is a JSON string, so neither side needs the other's types.
 */
public final class Bridge {
    private static volatile BridgeHost host;
    private static volatile BridgeListener listener;
    private static volatile String lastState;
    private static volatile GlanceListener glanceListener;
    private static volatile String lastGlance;
    private static volatile NotificationFactory notificationFactory;
    private static volatile Runnable notificationRefresher;

    private Bridge() {
    }

    public static void setHost(BridgeHost value) {
        host = value;
    }

    public static BridgeHost getHost() {
        return host;
    }

    /** Registers the screens; they get the latest state at once. Null unregisters. */
    public static void setListener(BridgeListener value) {
        listener = value;
        String state = lastState;
        if (value != null && state != null) {
            value.onState(state);
        }
    }

    public static void pushState(String stateJson) {
        lastState = stateJson;
        BridgeListener l = listener;
        if (l != null) {
            l.onState(stateJson);
        }
    }

    public static void pushEvent(String name, String dataJson) {
        BridgeListener l = listener;
        if (l != null) {
            l.onEvent(name, dataJson);
        }
    }

    /** Calls the C# side; answers with an error when it is not there (should not happen). */
    public static void call(String method, String argsJson, BridgeReply reply) {
        BridgeHost h = host;
        if (h == null) {
            reply.done(null, "Neoray is still starting.");
            return;
        }
        h.call(method, argsJson == null ? "{}" : argsJson, reply);
    }

    /** Registers the widgets' side (when the process starts, before the core); it gets the latest state at once. */
    public static void setGlanceListener(GlanceListener value) {
        glanceListener = value;
        String glance = lastGlance;
        if (value != null && glance != null) {
            value.onGlance(glance);
        }
    }

    /** The core's small state for widgets, tile and notification; null-free, sent once the core has loaded. */
    public static void pushGlance(String glanceJson) {
        lastGlance = glanceJson;
        GlanceListener l = glanceListener;
        if (l != null) {
            l.onGlance(glanceJson);
        }
    }

    public static void setNotificationFactory(NotificationFactory value) {
        notificationFactory = value;
    }

    public static NotificationFactory getNotificationFactory() {
        return notificationFactory;
    }

    /** Set by the tunnel service while it lives. */
    public static void setNotificationRefresher(Runnable value) {
        notificationRefresher = value;
    }

    /** Draws the notification again, if the VPN is showing one. */
    public static void refreshNotification() {
        Runnable r = notificationRefresher;
        if (r != null) {
            r.run();
        }
    }
}
