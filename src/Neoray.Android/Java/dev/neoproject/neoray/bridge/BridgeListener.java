package dev.neoproject.neoray.bridge;

/** The Compose side: receives the whole app state as JSON, and one-off events (messages for the user). */
public interface BridgeListener {
    void onState(String stateJson);
    void onEvent(String name, String dataJson);
}
