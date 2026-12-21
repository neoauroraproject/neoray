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
}
