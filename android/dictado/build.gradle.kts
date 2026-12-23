// Prototipo del dictado (docs/spec-dictado.md §12). No forma parte de MyMouse: se instala al lado y se borra después.
plugins {
    alias(libs.plugins.android.application)
    alias(libs.plugins.kotlin.android)
}

android {
    namespace = "dev.mymouse.dictado"
    compileSdk = 36

    defaultConfig {
        applicationId = "dev.mymouse.dictado"
        minSdk = 26
        targetSdk = 34
        versionCode = (System.getenv("GITHUB_RUN_NUMBER") ?: "1").toInt()
        versionName = "prueba-$versionCode"
    }

    signingConfigs {
        create("dev") {
            storeFile = rootProject.file("app/mymouse-dev.keystore")
            storePassword = "mymouse"
            keyAlias = "mymouse"
            keyPassword = "mymouse"
        }
    }
    buildTypes { debug { signingConfig = signingConfigs.getByName("dev") } }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions { jvmTarget = "17" }
    lint { abortOnError = false }
    testOptions { unitTests.isIncludeAndroidResources = true }
}

dependencies {
    testImplementation(libs.junit)
    testImplementation("org.robolectric:robolectric:4.14.1")
}
