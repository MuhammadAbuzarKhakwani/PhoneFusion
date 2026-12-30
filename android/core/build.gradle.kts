plugins {
    id("org.jetbrains.kotlin.jvm")
    id("com.google.protobuf")
}

java {
    sourceCompatibility = JavaVersion.VERSION_17
    targetCompatibility = JavaVersion.VERSION_17
}

kotlin {
    jvmToolchain(21)
    compilerOptions { jvmTarget.set(org.jetbrains.kotlin.gradle.dsl.JvmTarget.JVM_17) }
}

// The schema is shared with the Windows side: one source of truth in /proto.
sourceSets["main"].proto.srcDir("../../proto")

dependencies {
    api("com.google.protobuf:protobuf-javalite:4.37.1")
    testImplementation("junit:junit:4.13.2")
}

protobuf {
    protoc { artifact = "com.google.protobuf:protoc:4.37.1" }
    generateProtoTasks {
        all().forEach { task ->
            // The plugin already registers the Java generator for a JVM project; only switch it to the lite runtime.
            task.builtins { named("java") { option("lite") } }
        }
    }
}
