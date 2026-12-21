// Neoray for Android: the screens. Jetpack Compose (Kotlin) built into ui.aar, which the .NET app
// (src/Neoray.Android) packages next to libbox.aar. The core (servers, configs, leak checks) stays in
// C#; the two meet through the small Java bridge in src/Neoray.Android/Java/.../bridge.
pluginManagement {
    repositories {
        google()
        mavenCentral()
        gradlePluginPortal()
    }
}

dependencyResolutionManagement {
    repositoriesMode.set(RepositoriesMode.FAIL_ON_PROJECT_REPOS)
    repositories {
        google()
        mavenCentral()
    }
}

rootProject.name = "neoray-android"
include(":bridge", ":ui")
