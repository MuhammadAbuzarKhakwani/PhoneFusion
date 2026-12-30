plugins {
    id("com.android.application")
}

// The statistics agent is not an app the user sees. It is packaged as an APK only because an APK is a
// convenient container for dex code: the laptop pushes it to /data/local/tmp and starts it with
//   CLASSPATH=/data/local/tmp/pf-agent.apk app_process / com.phonefusion.agent.Main
// which runs it as the shell user, the same way the mirroring engine starts its own server.
android {
    namespace = "com.phonefusion.agent"
    compileSdk = 36

    defaultConfig {
        applicationId = "com.phonefusion.agent"
        minSdk = 26
        targetSdk = 36
        versionCode = 1
        versionName = "0.1"
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
}

dependencies {
    implementation(project(":core"))
}
