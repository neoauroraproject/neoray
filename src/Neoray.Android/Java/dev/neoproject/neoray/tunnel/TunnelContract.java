package dev.neoproject.neoray.tunnel;

/** Intents between the C# app (Platform/TunnelClient.cs) and the tunnel service. Keep both in step. */
public final class TunnelContract {
    public static final String ACTION_START = "dev.neoproject.neoray.tunnel.START";
    public static final String ACTION_STOP = "dev.neoproject.neoray.tunnel.STOP";
    public static final String ACTION_STATUS = "dev.neoproject.neoray.tunnel.STATUS";
    public static final String EXTRA_CONFIG_PATH = "config_path";
    public static final String EXTRA_TITLE = "title";
    public static final String EXTRA_STATE = "state";
    public static final String EXTRA_ERROR = "error";

    public static final int STATE_STOPPED = 0;
    public static final int STATE_STARTING = 1;
    public static final int STATE_STARTED = 2;
    public static final int STATE_STOPPING = 3;

    private TunnelContract() {
    }
}
