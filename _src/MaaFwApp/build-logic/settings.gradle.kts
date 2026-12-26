// kotlin-dsl 插件自己的依赖走这里解析；不写就只有插件门户，而门户会把请求转去 Maven Central
pluginManagement {
    repositories {
        // CI 上直连 Maven Central 常被限流（429），先走 Google 的镜像；本地不加，国内直连不稳
        if (System.getenv("CI") != null) {
            maven("https://maven-central.storage-download.googleapis.com/maven2/")
        }
        gradlePluginPortal()
    }
}
// build-logic 是独立构建（settings.gradle.kts 里 includeBuild），
// 主构建的版本目录不会自动带过来，这里显式指同一份 libs.versions.toml
dependencyResolutionManagement {
    repositories {
        mavenLocal()
        google {
            content {
                includeGroupByRegex("com\\.android.*")
                includeGroupByRegex("com\\.google.*")
                includeGroupByRegex("androidx.*")
            }
        }
        if (System.getenv("CI") != null) {
            maven("https://maven-central.storage-download.googleapis.com/maven2/")
        }
        mavenCentral()
        gradlePluginPortal()
    }
    versionCatalogs {
        create("libs") {
            from(files("../gradle/libs.versions.toml"))
        }
    }
}

rootProject.name = "build-logic"
include(":convention")
