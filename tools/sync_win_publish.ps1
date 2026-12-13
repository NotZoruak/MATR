param([string]$PublishDir = '')
$ErrorActionPreference = 'Stop'
$Root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if ([string]::IsNullOrWhiteSpace($PublishDir)) {
    $PublishDir = Join-Path $Root '_src/bin/AnyCPU/Release/win-x64/publish'
}
$Source = (Resolve-Path $PublishDir).Path
if ($Source -eq $Root) { throw '同步来源不能是开发区根目录。' }
$Files = @('MATR.exe', 'MATR.dll', 'MATR.deps.json', 'MATR.runtimeconfig.json', 'libloader.dll')
foreach ($Name in $Files) {
    if (-not (Test-Path -LiteralPath (Join-Path $Source $Name) -PathType Leaf)) {
        throw "发布产物缺失：$Name"
    }
}
pwsh (Join-Path $PSScriptRoot 'check_suki_xaml.ps1') -PublishDir $Source
if ($LASTEXITCODE -ne 0) { throw '发布产物主题检查失败。' }
foreach ($Name in $Files) {
    Copy-Item -LiteralPath (Join-Path $Source $Name) -Destination (Join-Path $Root $Name) -Force
}
# 仅同步约定目录，保留其他平台与本地补丁缓存。
foreach ($Relative in @('runtimes/libs', 'runtimes/win-x64', 'plugins')) {
    $Directory = Join-Path $Source $Relative
    if (Test-Path -LiteralPath $Directory) {
        $Destination = Join-Path $Root $Relative
        New-Item -ItemType Directory -Path $Destination -Force | Out-Null
        Copy-Item -Path (Join-Path $Directory '*') -Destination $Destination -Recurse -Force
    }
}
Write-Host 'Windows 发布产物已按固定目录同步。'
