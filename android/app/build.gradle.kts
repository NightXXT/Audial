plugins {
    alias(libs.plugins.android.application)
    alias(libs.plugins.kotlin.compose)
    alias(libs.plugins.kotlin.serialization)
}

// A chave do Audial nunca entra no repositório: o release só é assinado quando publicar-android.ps1 passa o
// caminho e a senha pelo ambiente (a senha é digitada pelo usuário e só vive durante o build).
val audialKeyStore: String? = System.getenv("AUDIAL_KEYSTORE")
    ?: "${System.getProperty("user.home")}/Documents/Audial-backups/assinatura/audial-android.keystore"
        .takeIf { file(it).exists() }
val audialKeyPass: String? = System.getenv("AUDIAL_KEY_PASS")

android {
    namespace = "br.com.audial"
    compileSdk {
        version = release(37) { minorApiLevel = 2 }
    }

    defaultConfig {
        // o mesmo id e a mesma chave do beta Uno: quem já usa recebe esta versão como atualização
        applicationId = "br.com.audial"
        minSdk = 29
        targetSdk = 36
        versionCode = 4
        versionName = "0.3.0"
    }

    signingConfigs {
        if (audialKeyStore != null && audialKeyPass != null) {
            create("audial") {
                storeFile = file(audialKeyStore)
                storePassword = audialKeyPass
                keyAlias = "audial"
                keyPassword = audialKeyPass
            }
        }
    }

    buildTypes {
        release {
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"), "proguard-rules.pro")
            signingConfig = signingConfigs.findByName("audial")
        }
        debug {
            applicationIdSuffix = ".debug"
        }
    }

    compileOptions {
        isCoreLibraryDesugaringEnabled = true
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    buildFeatures {
        compose = true
        buildConfig = true
    }

    packaging {
        resources.excludes += setOf("META-INF/{AL2.0,LGPL2.1}", "META-INF/DEPENDENCIES", "META-INF/*.kotlin_module")
    }
}

kotlin {
    compilerOptions {
        jvmTarget.set(org.jetbrains.kotlin.gradle.dsl.JvmTarget.JVM_17)
        optIn.addAll(
            "androidx.compose.material3.ExperimentalMaterial3Api",
            "androidx.compose.material3.ExperimentalMaterial3ExpressiveApi",
            "androidx.media3.common.util.UnstableApi",
        )
    }
}

dependencies {
    coreLibraryDesugaring(libs.desugar)

    implementation(libs.androidx.core.ktx)
    implementation(libs.androidx.splashscreen)
    implementation(libs.androidx.activity.compose)
    implementation(libs.androidx.lifecycle.runtime.compose)
    implementation(libs.androidx.lifecycle.viewmodel.compose)
    implementation(libs.androidx.lifecycle.process)
    implementation(libs.androidx.palette)
    implementation(libs.material.kolor)

    implementation(platform(libs.compose.bom))
    implementation(libs.compose.ui)
    implementation(libs.compose.material3)
    implementation(libs.compose.icons)
    implementation(libs.compose.ui.tooling.preview)
    debugImplementation(libs.compose.ui.tooling)

    implementation(libs.media3.exoplayer)
    implementation(libs.media3.session)
    implementation(libs.media3.okhttp)

    implementation(libs.okhttp)
    implementation(libs.coil.compose)
    implementation(libs.haze)
    implementation(libs.haze.glass)
    implementation(libs.coil.okhttp)
    implementation(libs.coroutines.android)
    implementation(libs.coroutines.guava)
    implementation(libs.serialization.json)
    implementation(libs.newpipe.extractor)
}
