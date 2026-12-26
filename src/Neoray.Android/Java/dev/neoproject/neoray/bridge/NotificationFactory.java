package dev.neoproject.neoray.bridge;

/**
 * Draws the VPN's notification. The tunnel service shows it; the screens' side knows how it looks.
 * Plain Objects, because Gradle compiles this package without Android's classes (android/bridge).
 */
public interface NotificationFactory {
    /**
     * @param service     the android.content.Context of the service
     * @param tunnelState one of TunnelContract.STATE_*
     * @return an android.app.Notification
     */
    Object build(Object service, String channel, String title, int tunnelState);
}
