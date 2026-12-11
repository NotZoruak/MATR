param(
    [Parameter(Mandatory)][string]$MaaFwAppPath,
    [string]$NuGetPackagesPath,
    [string]$JavaHome,
    [string]$GradleUserHome,
    [string]$OutputPath
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$pinned = Get-Content -Raw (Join-Path $PSScriptRoot 'upstream.json') | ConvertFrom-Json
$upstreamPath = (Resolve-Path -LiteralPath $MaaFwAppPath).Path
$gradleWrapper = Join-Path $upstreamPath 'gradlew.bat'
$profileSample = Join-Path $upstreamPath 'pi-profile.sample.yaml'
if (!(Test-Path -LiteralPath $gradleWrapper) -or !(Test-Path -LiteralPath $profileSample)) {
    throw 'MaaFwAppPath 不是 MaaFwApp 上游源码目录。'
}

$gitDirectory = Join-Path $upstreamPath '.git'
if (Test-Path -LiteralPath $gitDirectory) {
    $actualCommit = (& git -C $upstreamPath rev-parse HEAD).Trim()
    if ($LASTEXITCODE -ne 0 -or $actualCommit -ne $pinned.commit) {
        throw "MaaFwApp 上游版本不匹配，要求 $($pinned.commit)，实际为 $actualCommit。"
    }
} else {
    $commitMarker = Join-Path $upstreamPath '.matr-upstream-commit'
    if (!(Test-Path -LiteralPath $commitMarker) -or
        (Get-Content -Raw $commitMarker).Trim() -ne $pinned.commit) {
        throw "源码归档必须包含 .matr-upstream-commit，内容为 $($pinned.commit)。"
    }
}

$buildRoot = Join-Path $repoRoot (Join-Path 'temp/android-build' ([guid]::NewGuid().ToString('N')))
$piRoot = Join-Path $buildRoot 'pi'
$agentOutput = Join-Path $buildRoot 'agent/arm64-v8a/jniLibs'
New-Item -ItemType Directory -Force -Path $piRoot, $agentOutput | Out-Null

Copy-Item -Path (Join-Path $PSScriptRoot 'resources/*') -Destination $piRoot -Recurse -Force
$sharedResourcePath = Join-Path $piRoot 'resource/base'
New-Item -ItemType Directory -Force -Path $sharedResourcePath | Out-Null
Copy-Item -Path (Join-Path $repoRoot 'assets/resource/base/*') -Destination $sharedResourcePath -Recurse -Force
Copy-Item -Path (Join-Path $PSScriptRoot 'resources/resource/base/pipeline/MatrAndroidWakeHome.json') `
    -Destination (Join-Path $sharedResourcePath 'pipeline/MatrAndroidWakeHome.json') -Force

$agentDll = Join-Path $agentOutput 'libmatr-android.so'
$javaHomePath = $JavaHome
if ([string]::IsNullOrWhiteSpace($javaHomePath)) { $javaHomePath = $env:JAVA_HOME }
if ([string]::IsNullOrWhiteSpace($javaHomePath)) {
    $bundledJdkRoot = Join-Path $repoRoot 'temp/android-csharp-probe/toolchain/microsoft-java'
    if (Test-Path -LiteralPath $bundledJdkRoot) {
        $bundledJdk = Get-ChildItem -LiteralPath $bundledJdkRoot -Directory | Select-Object -First 1
        if ($bundledJdk) { $javaHomePath = $bundledJdk.FullName }
    }
}
if ([string]::IsNullOrWhiteSpace($javaHomePath) -or !(Test-Path -LiteralPath (Join-Path $javaHomePath 'bin/java.exe'))) {
    throw '请设置 JAVA_HOME，或通过 -JavaHome 指定 JDK 目录。'
}
$javaHomePath = (Resolve-Path -LiteralPath $javaHomePath).Path

$localPropertiesPath = Join-Path $upstreamPath 'local.properties'
$sdkPath = $env:ANDROID_SDK_ROOT
$ndkPath = $env:ANDROID_NDK_HOME
if (Test-Path -LiteralPath $localPropertiesPath) {
    $localProperties = Get-Content $localPropertiesPath
    if ([string]::IsNullOrWhiteSpace($sdkPath)) {
        $sdkValue = $localProperties | Where-Object { $_ -match '^sdk\.dir=' } | Select-Object -First 1
        if ($sdkValue) { $sdkPath = $sdkValue.Substring('sdk.dir='.Length).Replace('/', '\') }
    }
    if ([string]::IsNullOrWhiteSpace($ndkPath)) {
        $ndkVersionValue = $localProperties | Where-Object { $_ -match '^build\.ndkVersion=' } | Select-Object -First 1
        if ($ndkVersionValue -and $sdkPath) {
            $ndkVersion = $ndkVersionValue.Substring('build.ndkVersion='.Length)
            $ndkPath = Join-Path $sdkPath "ndk/$ndkVersion"
        }
    }
}
if ([string]::IsNullOrWhiteSpace($ndkPath) -or !(Test-Path -LiteralPath $ndkPath)) {
    throw '请在 MaaFwApp local.properties 中配置 build.ndkVersion，或设置 ANDROID_NDK_HOME。'
}
$ndkBin = Join-Path $ndkPath 'toolchains/llvm/prebuilt/windows-x86_64/bin'
if (!(Test-Path -LiteralPath (Join-Path $ndkBin 'clang.exe'))) {
    throw "NDK 缺少 clang.exe：$ndkBin"
}

$originalAppData = $env:APPDATA
$originalNuGetPackages = $env:NUGET_PACKAGES
$originalPath = $env:PATH
$env:APPDATA = Join-Path $buildRoot 'appdata'
New-Item -ItemType Directory -Force -Path (Join-Path $env:APPDATA 'NuGet') | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'NuGet.Config') `
    -Destination (Join-Path $env:APPDATA 'NuGet/NuGet.Config') -Force
if (![string]::IsNullOrWhiteSpace($NuGetPackagesPath)) {
    $env:NUGET_PACKAGES = (Resolve-Path -LiteralPath $NuGetPackagesPath).Path
}
$env:PATH = $ndkBin + ';' + $env:PATH

try {
    dotnet restore (Join-Path $PSScriptRoot 'Agent/Agent.csproj') `
        --runtime linux-bionic-arm64 `
        --configfile (Join-Path $PSScriptRoot 'NuGet.Config') `
        -p:NuGetAudit=false `
        -p:PublishAot=true `
        -p:PublishAotUsingRuntimePack=true
    if ($LASTEXITCODE -ne 0) { throw 'C# Android NativeAOT 依赖还原失败。' }

    dotnet publish (Join-Path $PSScriptRoot 'Agent/Agent.csproj') `
        --configuration Release `
        --runtime linux-bionic-arm64 `
        --self-contained true `
        --output (Join-Path $buildRoot 'agent-publish') `
        -p:PublishAot=true `
        -p:PublishAotUsingRuntimePack=true `
        --no-restore
    if ($LASTEXITCODE -ne 0) { throw 'C# Android NativeAOT Agent 构建失败。' }
    Copy-Item -LiteralPath (Join-Path $buildRoot 'agent-publish/libmatr-android.so') -Destination $agentDll
} finally {
    $env:APPDATA = $originalAppData
    $env:NUGET_PACKAGES = $originalNuGetPackages
    $env:PATH = $originalPath
}

$assetsPath = $piRoot.Replace('\', '/')
$agentPath = (Join-Path $buildRoot 'agent').Replace('\', '/')
$profilePath = Join-Path $buildRoot 'profile.yaml'
$profile = @"
assets: "$assetsPath"
app:
  id: matrandroid
  label: MATR 安卓测试
display:
  foreground: true
  presets:
    - label: 720P
      width: 1280
      height: 720
      dpi: 240
agent:
  sourceDir: "$agentPath"
  abi: [arm64-v8a]
  runtimes:
    - name: MATR C#
      location: nativeLibs
      executable: libmatr-android.so
      env:
        LD_LIBRARY_PATH: "{nativeLibs}"
"@
[IO.File]::WriteAllText($profilePath, $profile, [Text.UTF8Encoding]::new($false))

$env:PI_PROFILE = $profilePath
$originalJavaHome = $env:JAVA_HOME
$gradleUserHomePath = $GradleUserHome
if ([string]::IsNullOrWhiteSpace($gradleUserHomePath)) {
    $bundledGradleHome = Join-Path $repoRoot 'temp/android-csharp-probe/toolchain/gradle'
    if (Test-Path -LiteralPath $bundledGradleHome) {
        $gradleUserHomePath = $bundledGradleHome
    } else {
        $gradleUserHomePath = Join-Path $repoRoot 'temp/android-build/gradle-home'
    }
}
$gradleUserHomePath = [IO.Path]::GetFullPath($gradleUserHomePath)
$originalGradleUserHome = $env:GRADLE_USER_HOME
$env:JAVA_HOME = $javaHomePath
$env:GRADLE_USER_HOME = $gradleUserHomePath
Push-Location $upstreamPath
try {
    & $gradleWrapper --no-daemon :app:assembleDebug
    if ($LASTEXITCODE -ne 0) { throw 'MaaFwApp ARM64 APK 构建失败。' }
} finally {
    Pop-Location
    Remove-Item Env:PI_PROFILE -ErrorAction SilentlyContinue
    $env:JAVA_HOME = $originalJavaHome
    $env:GRADLE_USER_HOME = $originalGradleUserHome
}

$builtApk = Join-Path $upstreamPath 'app/build/outputs/apk/debug/app-debug.apk'
if (!(Test-Path -LiteralPath $builtApk)) { throw 'MaaFwApp 未生成 debug APK。' }
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path $buildRoot 'dist/MATR-Android-arm64-debug.apk'
}
$resolvedOutput = [IO.Path]::GetFullPath($OutputPath)
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $resolvedOutput) | Out-Null
Copy-Item -LiteralPath $builtApk -Destination $resolvedOutput -Force

"APK：$resolvedOutput"
Get-FileHash -LiteralPath $resolvedOutput -Algorithm SHA256

