package dev.neoproject.neoray.bridge;

/** The home screen widgets, the quick settings tile and the notification: a small state as JSON. */
public interface GlanceListener {
    void onGlance(String glanceJson);
}
