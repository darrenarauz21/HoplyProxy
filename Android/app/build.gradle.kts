plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
    id("org.jetbrains.kotlin.plugin.compose")
}

// La versión la marca project.yml (MARKETING_VERSION), igual que el iPhone y el escritorio.
val marketingVersion: String = rootProject.file("../project.yml").readLines()
    .firstNotNullOfOrNull { Regex("""^\s*MARKETING_VERSION:\s*"([0-9.]+)"""").find(it)?.groupValues?.get(1) }
    ?: "0.0.0"
val versionParts = marketingVersion.split('.').map { it.toIntOrNull() ?: 0 } + listOf(0, 0, 0)

android {
    namespace = "io.relaynest.hoply"
    compileSdk = 35

    defaultConfig {
        applicationId = "io.relaynest.hoply"
        minSdk = 29
        targetSdk = 35
        versionName = marketingVersion
        versionCode = versionParts[0] * 10000 + versionParts[1] * 100 + versionParts[2]
    }

    // Firma de las releases: con las variables HOPLY_KEYSTORE_* (secretos de GitHub) se usa la clave propia, así las
    // actualizaciones se instalan encima. Sin ellas se firma con la clave de depuración, válida para probar.
    val keystore = System.getenv("HOPLY_KEYSTORE_FILE")?.takeIf { it.isNotEmpty() && file(it).exists() }
    if (keystore != null) {
        signingConfigs {
            create("release") {
                storeFile = file(keystore)
                storePassword = System.getenv("HOPLY_KEYSTORE_PASSWORD")
                keyAlias = System.getenv("HOPLY_KEY_ALIAS")
                keyPassword = System.getenv("HOPLY_KEY_PASSWORD")
            }
        }
    }

    buildTypes {
        release {
            isMinifyEnabled = false
            signingConfig = signingConfigs.getByName(if (keystore != null) "release" else "debug")
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    kotlinOptions {
        jvmTarget = "17"
    }

    buildFeatures {
        compose = true
    }

    testOptions {
        unitTests.isReturnDefaultValues = true
    }
}

dependencies {
    val composeBom = platform("androidx.compose:compose-bom:2024.12.01")
    implementation(composeBom)
    implementation("androidx.core:core-ktx:1.15.0")
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.9.0")
    implementation("androidx.activity:activity-compose:1.9.3")
    implementation("androidx.lifecycle:lifecycle-runtime-compose:2.8.7")
    implementation("androidx.compose.ui:ui")
    implementation("androidx.compose.material3:material3")
    implementation("com.google.zxing:core:3.5.3")

    testImplementation("junit:junit:4.13.2")
}
