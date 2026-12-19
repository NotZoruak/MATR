param(
    [Parameter(Mandatory = $true)]
    [string]$Version,
    [string]$PublishDir = ""
)

$ErrorActionPreference = 'Stop'

$Root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$TempBase = Join-Path $Root 'temp/pack/windows'
$TempDir = "$TempBase\MATR"
$Platform = "win-x64"
$DistDir = Join-Path $Root 'dist'
New-Item -ItemType Directory -Force -Path $DistDir | Out-Null
$ZipFile = Join-Path $DistDir "MATR-$Version-$Platform.zip"
$SourceDir = if ([string]::IsNullOrWhiteSpace($PublishDir)) {
    (Resolve-Path (Join-Path $Root '_src/bin/AnyCPU/Release/win-x64/publish')).Path
} else {
    (Resolve-Path $PublishDir).Path
}
& (Join-Path $PSScriptRoot 'restore_patch_runtime.ps1')
$CpuPatchRuntime = Join-Path $Root 'runtimes/patches/win-x64/native'
$PatchHash = (Get-Content (Join-Path $CpuPatchRuntime 'cpu-nospin.json') -Raw | ConvertFrom-Json).sha256
$Expected = (Get-Content (Join-Path $PSScriptRoot 'maafw-runtime.json') -Raw | ConvertFrom-Json -AsHashtable)['win-x64']
$SourceFramework = Join-Path $SourceDir 'runtimes/win-x64/native/MaaFramework.dll'
if ((Get-FileHash $SourceFramework -Algorithm SHA256).Hash -notin @($Expected['MaaFramework.dll'], $PatchHash)) {
    throw '发布目录中的 MaaFramework.dll 与当前版本不匹配。'
}

# 核心程序集必须由宿主依赖清单绑定到依赖目录，禁止打出仍会探测根目录的旧宿主包。
$CoreLibraryRelativePath = 'runtimes/libs/MFAAvalonia.Core.dll'
if (-not (Test-Path -LiteralPath (Join-Path $SourceDir $CoreLibraryRelativePath) -PathType Leaf)) {
    throw "发布目录缺少 $CoreLibraryRelativePath，请重新发布。"
}
$SourceDependencies = Get-Content -LiteralPath (Join-Path $SourceDir 'MATR.deps.json') -Raw | ConvertFrom-Json -AsHashtable
$CoreEntryCount = 0
foreach ($target in $SourceDependencies['targets'].Values) {
    foreach ($library in $target.Values) {
        $runtime = $library['runtime']
        if ($runtime -and $runtime.ContainsKey('MFAAvalonia.Core.dll')) {
            if ($runtime['MFAAvalonia.Core.dll']['localPath'] -ne $CoreLibraryRelativePath) {
                throw '发布产物尚未固定核心程序集加载路径，请从当前源码重新发布。'
            }
            $CoreEntryCount++
        }
    }
}
if ($CoreEntryCount -eq 0) { throw '发布依赖清单缺少核心程序集，请重新发布。' }
# 原生库保留标准运行时目录，必须由宿主清单绑定，不能依赖根目录副本。
$SkiaEntryCount = 0
foreach ($target in $SourceDependencies['targets'].Values) {
    foreach ($library in $target.Values) {
        if (-not $library['native']) { continue }
        foreach ($entry in $library['native'].GetEnumerator()) {
            $relativePath = $entry.Key
            if ($entry.Value['localPath'] -ne $relativePath -or
                -not (Test-Path -LiteralPath (Join-Path $SourceDir $relativePath) -PathType Leaf)) {
                throw "原生库路径未绑定或文件缺失：$relativePath，请从当前源码重新发布。"
            }
            if ($relativePath -eq 'runtimes/win-x64/native/libSkiaSharp.dll') { $SkiaEntryCount++ }
        }
    }
}
if ($SkiaEntryCount -eq 0) { throw '发布依赖清单缺少 SkiaSharp 原生库，请重新发布。' }
$SourceRuntimeConfig = Get-Content -LiteralPath (Join-Path $SourceDir 'MATR.runtimeconfig.json') -Raw | ConvertFrom-Json -AsHashtable
if ($SourceRuntimeConfig['runtimeOptions']['configProperties']['NetBeautyLibsDir'] -ne 'runtimes/libs') {
    throw '发布加载器仍有旧的依赖搜索配置，请从当前源码重新发布。'
}

# 清理旧暂存目录
if (Test-Path $TempBase) { Remove-Item -Recurse -Force $TempBase }

# Create temp dirs
New-Item -ItemType Directory -Force -Path "$TempDir\assets" | Out-Null

# 发布产物缺失时直接失败，避免打出缺少程序本体的残废包
foreach ($name in @("MATR.exe", "MATR.dll", "libloader.dll")) {
    if (-not (Test-Path "$SourceDir\$name")) {
        throw "发布产物缺失: $SourceDir\$name（请先执行 dotnet publish）"
    }
}

# Copy files
Copy-Item "$SourceDir\MATR.exe" $TempDir
Copy-Item "$SourceDir\MATR.dll" $TempDir
Copy-Item "$SourceDir\MATR.deps.json" $TempDir
Copy-Item "$SourceDir\MATR.runtimeconfig.json" $TempDir
Copy-Item "$SourceDir\libloader.dll" $TempDir
Copy-Item "$Root\DependencySetup_*.bat" $TempDir
Copy-Item "$Root\README.md" $TempDir
Copy-Item "$Root\LICENSE" $TempDir
python (Join-Path $PSScriptRoot 'release_version.py') $Version (Join-Path $TempDir 'assets/interface.json')
if ($LASTEXITCODE -ne 0) { throw 'Windows 资源接口生成失败。' }
Copy-Item "$SourceDir\runtimes" -Recurse -Destination "$TempDir\runtimes"
$PackageNative = Join-Path $TempDir 'runtimes/win-x64/native'
Copy-Item (Join-Path $CpuPatchRuntime 'MaaFramework.dll') -Destination $PackageNative -Force
$KeepDirs = @("libs", "plugins", $Platform)
Get-ChildItem "$TempDir\runtimes" -Directory | ForEach-Object {
    if ($KeepDirs -notcontains $_.Name) { Remove-Item -Recurse -Force $_.FullName }
}

# 某些根级同步产物会把 win-x64 运行时重复嵌套到 runtimes\win-x64\win-x64；
# 包内只保留标准的 runtimes\win-x64\native 布局，避免重复分发原生库。
$NestedPlatform = Join-Path "$TempDir\runtimes\$Platform" $Platform
if (Test-Path -LiteralPath $NestedPlatform) {
    Remove-Item -LiteralPath $NestedPlatform -Recurse -Force
}

# 发布目录中的根级 libs 是兼容输入；发布包统一使用 runtimes/libs 布局。
if (Test-Path "$SourceDir\libs") {
    New-Item -ItemType Directory -Force -Path "$TempDir\runtimes\libs" | Out-Null
    Get-ChildItem -LiteralPath "$SourceDir\libs" -Force | ForEach-Object {
        $Destination = Join-Path "$TempDir\runtimes\libs" $_.Name
        if ($_.PSIsContainer -and (Test-Path $Destination)) {
            Copy-Item (Join-Path $_.FullName '*') -Recurse -Destination $Destination -Force
        }
        else {
            Copy-Item $_.FullName -Recurse -Destination $Destination -Force
        }
    }
}

# 发布目录 runtimes/libs 由本次构建生成，优先级高于兼容输入的根级 libs。
# 否则兼容输入 libs 中残留的旧 MFAAvalonia.Core.dll 会覆盖刚构建的程序集。
if (Test-Path "$SourceDir\runtimes\libs") {
    Copy-Item "$SourceDir\runtimes\libs\*" -Recurse -Destination "$TempDir\runtimes\libs" -Force
}

# 保留 MaaAgentBinary，其中包含 maatouch、minitouch 与 minicap 等设备代理。
if (Test-Path "$SourceDir\plugins") {
    Copy-Item "$SourceDir\plugins" -Recurse -Destination "$TempDir\plugins"
}
# 游戏日志读取器由用户单独安装，不随 MATR Windows 安装包分发。
$GameLogReader = Join-Path $TempDir 'plugins\win-x64\MATR.GameLogReader.dll'
if (Test-Path -LiteralPath $GameLogReader -PathType Leaf) {
    Remove-Item -LiteralPath $GameLogReader -Force
}

# 移除 libs 中与 win-x64/native 重复的原生库（如 libSkiaSharp.dll）。
Get-ChildItem "$TempDir\runtimes\libs" -File | ForEach-Object {
    if (Test-Path "$TempDir\runtimes\$Platform\native\$($_.Name)") {
        Remove-Item -Force $_.FullName
    }
}

# 发布工具可能在依赖目录内残留第二份原生库，仅移除与标准路径摘要一致的副本。
$NestedNative = Join-Path $TempDir 'runtimes/libs/runtimes/win-x64/native'
if (Test-Path -LiteralPath $NestedNative) {
    Get-ChildItem -LiteralPath $NestedNative -File | ForEach-Object {
        $CanonicalPath = Join-Path $PackageNative $_.Name
        if (Test-Path -LiteralPath $CanonicalPath -PathType Leaf) {
            if ((Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash -ne
                (Get-FileHash -LiteralPath $CanonicalPath -Algorithm SHA256).Hash) {
                throw "重复原生库摘要不一致：$($_.Name)，拒绝移除。"
            }
            Remove-Item -LiteralPath $_.FullName -Force
        }
    }
}

New-Item -ItemType Directory -Force -Path "$TempDir\assets\resource" | Out-Null
Get-ChildItem -LiteralPath "$Root\assets\resource" -Force | Where-Object Name -ne 'android' |
    Copy-Item -Recurse -Destination "$TempDir\assets\resource" -Force
# 白山修刀随完整资源原样发布，不再替换为普通修刀流程。

# 发布包不包含运行时配置和刀帐个人数据；这些文件只存在于开发区的 config/ 中。
if (Test-Path "$TempDir\config") { Remove-Item -Recurse -Force "$TempDir\config" }
if (Test-Path "$TempDir\assets\config") { Remove-Item -Recurse -Force "$TempDir\assets\config" }
if (Test-Path "$TempDir\assets\resource\config") { Remove-Item -Recurse -Force "$TempDir\assets\resource\config" }
if (Test-Path "$TempDir\assets\resource\temp") { Remove-Item -Recurse -Force "$TempDir\assets\resource\temp" }
if (Test-Path "$TempDir\assets\resource\backup") { Remove-Item -Recurse -Force "$TempDir\assets\resource\backup" }
if (Test-Path "$TempDir\assets\resource\base\image\unused") { Remove-Item -Recurse -Force "$TempDir\assets\resource\base\image\unused" }

# 版本更新公告由发布页提供，安装包只保留长期公告。
$AnnouncementDir = Join-Path $TempDir 'assets\resource\announcement'
if (Test-Path -LiteralPath $AnnouncementDir) {
    Get-ChildItem -LiteralPath $AnnouncementDir -File |
        Where-Object { $_.Name -match '^\d+-v.+ 更新公告\.md$' } |
        Remove-Item -Force
}

# Package (compress temp dir contents directly, no wrapper folder)
Compress-Archive -Path "$TempDir\*" -DestinationPath $ZipFile -Force
python (Join-Path $PSScriptRoot 'verify_release.py') $Version --platform $Platform
if ($LASTEXITCODE -ne 0) { throw 'Windows 成品校验失败。' }

# Cleanup
Remove-Item -LiteralPath $TempBase -Recurse -Force

Write-Host "打包完成: $ZipFile"
