import org.jetbrains.intellij.platform.gradle.IntelliJPlatformType

plugins {
    kotlin("jvm") version "2.4.20"
    id("org.jetbrains.intellij.platform") version "2.20.1"
}

val rider = "2026.3.2.1"
val framework = "263.9005.135"

repositories {
    mavenCentral()
    intellijPlatform { defaultRepositories() }
}

dependencies {
    intellijPlatform {
        create(IntelliJPlatformType.Rider, rider) { useInstaller = false }
        jetbrainsRuntime()
        // The plugin as a user installs it, built before by "gradle buildPlugin" in the directory above.
        localPlugin(file("../build/distributions/selvage-rider-1.8.0.zip"))
        bundledLibrary("lib/testFramework.jar")
    }
    for (part in listOf("rider-test-framework", "rider-test-framework-core", "rider-test-framework-junit")) {
        testImplementation("com.jetbrains.intellij.rider:$part:$framework") { isTransitive = false }
    }
    testImplementation(platform("org.junit:junit-bom:6.1.3"))
    testImplementation("org.junit.jupiter:junit-jupiter")
    // The listeners of the platform are written with it.
    testRuntimeOnly("junit:junit:4.13.2")
    testRuntimeOnly("org.jetbrains.kotlin:kotlin-test:2.4.20") { isTransitive = false }
    testRuntimeOnly("org.junit.platform:junit-platform-launcher")
}

kotlin { jvmToolchain(25) }

intellijPlatform {
    buildSearchableOptions = false
    // The test framework of Rider looks for the project above a directory with the name build.
    sandboxContainer = layout.buildDirectory.dir("sandbox")
}

tasks.test {
    useJUnitPlatform()
    // The tool and the project it runs on are not known to Gradle.
    outputs.upToDateWhen { false }
    // Not below the global.json of this repository: Rider starts its own .NET from the working directory.
    workingDir = File(System.getProperty("java.io.tmpdir"))
}
