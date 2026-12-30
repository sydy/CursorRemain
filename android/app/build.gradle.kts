import java.util.Properties

plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
    id("org.jetbrains.kotlin.plugin.compose")
}

val keystoreProps = Properties().apply {
    val f = rootProject.file("keystore.properties")
    if (f.exists()) f.inputStream().use { load(it) }
}
fun ksProp(name: String): String = keystoreProps.getProperty(name)?.trim().orEmpty()
val releaseStoreFile = ksProp("storeFile").takeIf { it.isNotBlank() }?.let { rootProject.file(it) }
val releaseSigningReady = releaseStoreFile?.isFile == true &&
    ksProp("storePassword").isNotBlank() &&
    ksProp("keyAlias").isNotBlank() &&
    ksProp("keyPassword").isNotBlank()

val versionProps = Properties().apply {
    val f = rootProject.file("version.properties")
    if (!f.isFile) throw GradleException("缺少版本文件：${f.absolutePath}")
    f.inputStream().use { load(it) }
}
val appVersionCode = versionProps.getProperty("VERSION_CODE")?.trim()?.toIntOrNull()
    ?: throw GradleException("version.properties 缺少有效的 VERSION_CODE")
val appVersionName = versionProps.getProperty("VERSION_NAME")?.trim().orEmpty()

android {
    namespace = "cn.harker.remain"
    compileSdk = 35
    defaultConfig {
        applicationId = "cn.harker.remain"
        minSdk = 26
        targetSdk = 35
        versionCode = appVersionCode
        versionName = appVersionName
        val apiBaseUrl = (project.findProperty("apiBaseUrl") as String?) ?: "https://remain.harker.cn"
        val syncBaseUrl = (project.findProperty("syncBaseUrl") as String?) ?: "https://sync.harker.cn"
        buildConfigField("String", "API_BASE_URL", "\"$apiBaseUrl\"")
        buildConfigField("String", "SYNC_BASE_URL", "\"$syncBaseUrl\"")
        testInstrumentationRunner = "androidx.test.runner.AndroidJUnitRunner"
    }
    signingConfigs {
        if (releaseSigningReady) {
            create("release") {
                storeFile = releaseStoreFile!!
                storePassword = ksProp("storePassword")
                keyAlias = ksProp("keyAlias")
                keyPassword = ksProp("keyPassword")
                enableV1Signing = true
                enableV2Signing = true
                enableV3Signing = true
            }
        }
    }
    buildTypes {
        release {
            isMinifyEnabled = false
            isShrinkResources = false
            if (releaseSigningReady) {
                signingConfig = signingConfigs.getByName("release")
            }
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"), "proguard-rules.pro")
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
        buildConfig = true
        compose = true
    }
}

dependencies {
    implementation("androidx.core:core-ktx:1.15.0")
    implementation("androidx.activity:activity-compose:1.9.3")
    implementation("androidx.lifecycle:lifecycle-runtime-ktx:2.8.7")
    implementation("androidx.lifecycle:lifecycle-runtime-compose:2.8.7")
    implementation("androidx.lifecycle:lifecycle-viewmodel-compose:2.8.7")
    implementation(platform("androidx.compose:compose-bom:2024.10.01"))
    implementation("androidx.compose.ui:ui")
    implementation("androidx.compose.ui:ui-graphics")
    implementation("androidx.compose.foundation:foundation")
    implementation("androidx.compose.material3:material3")

    testImplementation("junit:junit:4.13.2")
    testImplementation("org.json:json:20240303")
}
