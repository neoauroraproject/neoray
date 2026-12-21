package dev.neoproject.neoray.bridge;

/** The C# side: runs a named operation with JSON arguments and answers once through the reply. */
public interface BridgeHost {
    void call(String method, String argsJson, BridgeReply reply);
}
