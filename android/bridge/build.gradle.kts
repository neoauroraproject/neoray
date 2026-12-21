// The bridge's Java types, compiled only so Kotlin can see them. The .NET build compiles the same
// files into the app (and binds them for C#), so ui.aar must not contain them: ui uses compileOnly.
plugins {
    `java-library`
}

java {
    sourceCompatibility = JavaVersion.VERSION_17
    targetCompatibility = JavaVersion.VERSION_17
}

sourceSets {
    main {
        java {
            setSrcDirs(listOf("../../src/Neoray.Android/Java"))
            include("dev/neoproject/neoray/bridge/**")
        }
    }
}
