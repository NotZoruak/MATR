import org.gradle.api.artifacts.Configuration
import org.gradle.api.file.FileCollection
import org.gradle.process.CommandLineArgumentProvider

plugins {
    id("maafw.android.application")
    id("maafw.android.compose")
    id("maafw.pi.assets")
    id("maafw.agent.runtime")
    alias(libs.plugins.kotlin.serialization)
    alias(libs.plugins.ksp)
    alias(libs.plugins.androidx.baselineprofile)
}

/** 单测 JVM 的 -javaagent：ByteBuddy agent 原始 jar，版本跟单测类路径上 MockK 带进来的那份走 */
val mockkAgent: Configuration by configurations.creating {
    isTransitive = false
}
configurations.matching { it.name == "debugUnitTestRuntimeClasspath" }.configureEach {
    mockkAgent.shouldResolveConsistentlyWith(this)
}

android {
    namespace = "com.aliothmoon.maafw"

    defaultConfig {
        externalNativeBuild {
            cmake {
                arguments += "-DANDROID_STL=c++_shared"
            }
        }
    }

    externalNativeBuild {
        cmake {
            path = file("src/main/native/CMakeLists.txt")
            version = "3.22.1"
        }
    }

    buildFeatures {
        buildConfig = true
        aidl = true
    }

    androidResources {
        noCompress += "zip"
    }

    testOptions {
        unitTests.all {
            it.maxHeapSize = "1536m"
            // 每个 fork 都要付一次 MockK agent 冷启动（约 5-10 秒），开多了反而慢
            it.maxParallelForks = (Runtime.getRuntime().availableProcessors() / 4).coerceIn(1, 4)
            // MockK 运行时 attach ByteBuddy agent 在 Windows 上要 10 秒以上，启动时直接挂上
            // 测试类路径上的那份被 AGP 转换过、丢了 manifest，挂不上，单独取原始 jar
            // 只捕获局部的 FileCollection，捕获脚本对象存不进配置缓存
            val agent: FileCollection = mockkAgent
            it.jvmArgumentProviders.add(CommandLineArgumentProvider {
                listOf("-javaagent:${agent.singleFile.absolutePath}")
            })
        }
    }
}

baselineProfile {
    // 落进 src/main 而不是 src/release：测量用的 benchmark 是另一个 build type，
    // 吃不到 src/release 的源集，不合并的话量出来会是「profile 毫无效果」
    mergeIntoMain = true
}

dependencies {
    compileOnly(project(":hidden-api"))
    // 特权进程代码的单测要 mock 隐藏接口
    testImplementation(project(":hidden-api"))

    implementation(project(":annotation-api"))
    ksp(project(":ksp-processor"))
    implementation(project(":semi-icons"))
    // Baseline Profile 的生产者；采集用例在那个模块里
    baselineProfile(project(":macrobenchmark"))

    // MIUI 上系统权限页的跳转差异大，自己拼 Intent 覆盖不全
    implementation(libs.xx.permissions)

    implementation(libs.shizuku.api)
    implementation(libs.shizuku.provider)
    implementation(libs.libsu)
    // aar 里带 libjnidispatch.so，用 jar 会在设备上找不到 native 分发库
    implementation(libs.jna) { artifact { type = "aar" } }

    implementation(libs.androidx.core.ktx)
    implementation(libs.androidx.core.splashscreen)
    implementation(libs.androidx.lifecycle.runtime.ktx)
    implementation(libs.androidx.lifecycle.runtime.compose)
    implementation(libs.androidx.lifecycle.viewmodel.compose)
    implementation(libs.androidx.lifecycle.process)
    implementation(libs.androidx.activity.compose)
    implementation(libs.androidx.appcompat)
    implementation(libs.androidx.webkit)
    implementation(libs.androidx.ui.tooling.preview)
    implementation(libs.androidx.material3)
    implementation(libs.androidx.material.icons.core)
    implementation(libs.androidx.material.icons.extended)
    implementation(libs.androidx.navigation.compose)
    implementation(libs.androidx.datastore)
    implementation(libs.androidx.datastore.preferences)
    implementation(libs.androidx.window)
    // 自定义背景选图时按 EXIF 方向摆正
    implementation(libs.androidx.exifinterface)
    // 运行通知走小米超级岛时拼焦点通知模板
    implementation(libs.xzakota.focus.api)
    // 解包与项目加载各圈一段，Perfetto / macrobenchmark 里才归得了因
    implementation(libs.androidx.tracing.ktx)
    // Baseline Profile 在 API 33 以下靠它在启动时装入
    implementation(libs.androidx.profileinstaller)

    implementation(libs.koin.android)
    implementation(libs.koin.androidx.compose)

    implementation(libs.timber)
    implementation(libs.reorderable)
    implementation(libs.kotlinx.serialization.json)

    implementation(libs.markwon.core)
    implementation(libs.markwon.ext.tables)
    implementation(libs.markwon.html)
    implementation(libs.markwon.image)
    implementation(libs.markwon.linkify)
    implementation(libs.markwon.strikethrough)
    implementation(libs.okhttp)
    implementation(libs.semver)
    implementation(libs.sentry.android.core)
    // Android 没有自带的 mail 实现，三个一起才跑得起 Transport.send
    implementation(libs.angus.mail)
    implementation(libs.angus.activation)
    implementation(libs.jakarta.activation.api)
    // 前台模式控制层：拖拽/吸边/多屏/返回键拦截都在库里，自己写这几样是纯坑区
    implementation(libs.floatingx)

    testImplementation(libs.junit)
    testImplementation(libs.mockk)
    mockkAgent(libs.bytebuddy.agent)
    testImplementation(libs.kotlinx.coroutines.test)
    androidTestImplementation(libs.androidx.junit)
    androidTestImplementation(libs.androidx.espresso.core)
    androidTestImplementation(libs.androidx.ui.test.junit4)
    debugImplementation(libs.androidx.ui.tooling)
    debugImplementation(libs.androidx.ui.test.manifest)
    // Perfetto 里把 slice 命名到 composable；只进 debug，release 不带
    // 不加 tracing-perfetto-binary：它的 libtracing_perfetto.so 与系统库同名，agent 的 LD_LIBRARY_PATH
    // 指着 APK 库目录，新版 Android 上系统库会误载到它，agent 起不来
    debugImplementation(libs.androidx.compose.runtime.tracing)
}
