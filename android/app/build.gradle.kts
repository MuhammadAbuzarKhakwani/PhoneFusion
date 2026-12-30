plugins {
    id("com.android.application")
}

android {
    namespace = "com.phonefusion.companion"
    compileSdk = 36

    defaultConfig {
        applicationId = "com.phonefusion.companion"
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
