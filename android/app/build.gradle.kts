plugins {
    alias(libs.plugins.android.application)
}

android {
    namespace = "io.github.rel4xi0n.mbb"
    compileSdk = 36

    defaultConfig {
        applicationId = "io.github.rel4xi0n.mbb"
        minSdk = 30
        targetSdk = 36
        versionCode = 1
        versionName = "0.1.0"
    }

    buildTypes {
        release {
            // The input server is started by class name via app_process, so it must not be renamed or stripped.
            isMinifyEnabled = false
        }
    }

    buildFeatures {
        // IOnPrimaryClipChangedListener: a hidden framework interface the clipboard listener implements.
        aidl = true
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
}

dependencies {
    testImplementation(libs.junit)
}
