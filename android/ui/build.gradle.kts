plugins {
    id("com.android.library")
    id("org.jetbrains.kotlin.android")
    id("org.jetbrains.kotlin.plugin.compose")
}

android {
    namespace = "dev.neoproject.neoray.ui"
    compileSdk = 36

    defaultConfig {
        minSdk = 24
        consumerProguardFiles("consumer-rules.pro")
    }

    buildTypes {
        release {
            isMinifyEnabled = false
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    buildFeatures {
        compose = true
    }

    sourceSets {
        getByName("main") {
            // Same flags and fonts as the Windows app, read from its folder (nothing copied).
            assets.srcDirs("src/main/assets", "../../src/Neoray.App/Assets")
        }
    }

    // Only the flags are used from the Windows assets.
    androidResources {
        ignoreAssetsPattern = "!app.ico:!logo.png:!Fonts:!.*"
    }
}

kotlin {
    jvmToolchain(17)
}

dependencies {
    compileOnly(project(":bridge"))

    val compose = platform("androidx.compose:compose-bom:2024.12.01")
    implementation(compose)
    implementation("androidx.compose.ui:ui")
    implementation("androidx.compose.foundation:foundation")
    implementation("androidx.compose.animation:animation")
    implementation("androidx.compose.material3:material3")
    implementation("androidx.activity:activity-compose:1.9.3")
    implementation("androidx.lifecycle:lifecycle-runtime-compose:2.8.7")

    // QR codes: the camera (CameraX) and the decoder (ML Kit, model inside the app: no Play download).
    implementation("androidx.camera:camera-camera2:1.4.2")
    implementation("androidx.camera:camera-lifecycle:1.4.2")
    implementation("androidx.camera:camera-view:1.4.2")
    implementation("com.google.mlkit:barcode-scanning:17.3.0")
}

// Everything ui.aar needs at run time, as the original .aar/.jar files, for the .NET app to package.
val artifactType = Attribute.of("artifactType", String::class.java)
fun runtimeFiles(type: String) = configurations.named("releaseRuntimeClasspath").map { c ->
    c.incoming.artifactView {
        lenient(true)
        attributes { attribute(artifactType, type) }
    }.files
}
// ui.aar itself goes there too, renamed: Compose's own library is also called ui-release.aar, and
// .NET extracts libraries by file name.
val exportDependencies by tasks.registering(Sync::class) {
    from(tasks.named("bundleReleaseAar")) { rename { "neoray-ui.aar" } }
    from(runtimeFiles("aar"))
    from(runtimeFiles("jar")) { exclude("classes.jar", "repackaged.jar") }
    into(layout.buildDirectory.dir("deps"))
}

tasks.matching { it.name == "assembleRelease" }.configureEach { finalizedBy(exportDependencies) }
