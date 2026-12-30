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

rootProject.name = "PhoneFusionAndroid"

// core   pure JVM: protocol framing, generated protobuf classes, kernel-statistics parsers. Unit-tested without a device.
// agent  the statistics agent (OS2): started as the shell user with app_process.
// app    the PhoneFusion Companion app.
include(":core", ":agent", ":app")
