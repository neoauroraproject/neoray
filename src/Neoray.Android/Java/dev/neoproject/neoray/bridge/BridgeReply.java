package dev.neoproject.neoray.bridge;

/** One answer to a {@link BridgeHost#call}: a JSON result, or an error message for the user. */
public interface BridgeReply {
    void done(String resultJson, String error);
}
