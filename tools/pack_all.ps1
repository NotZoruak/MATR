# 本地与 GitHub Actions 共用的 Windows 和 macOS 桌面打包入口
# 用法: pwsh tools/pack_all.ps1 -Version vX.Y.Z
# 产物: dist/ 下的 Windows 与 macOS 发布包。
param(
    [Parameter(Mandatory = $true)]
    [string]$Version
)

$ErrorActionPreference = 'Stop'

$Root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$Project = Join-Path $Root "_src\MFAAvalonia.Desktop\MFAAvalonia.Desktop.csproj"
$PublishBase = Join-Path $Root "_src\bin\AnyCPU\Release"

function Invoke-Dotnet {
    param([string[]]$Arguments)
    dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet 命令失败（退出码 $LASTEXITCODE）: dotnet $($Arguments -join ' ')" }
}

python (Join-Path $PSScriptRoot 'verify_release.py') $Version
if ($LASTEXITCODE -ne 0) { throw '发布版本或资源接口预检失败。' }

Write-Host "== Windows x64 发布 =="
Invoke-Dotnet @('build', (Join-Path $Root '_src\SukiUI\SukiUI.csproj'), '-c', 'Release', '-t:Rebuild')
Invoke-Dotnet @('publish', $Project, '-c', 'Release', '-p:Platform=AnyCPU', '-r', 'win-x64',
    "-p:PublishDir=$(Join-Path $PublishBase 'win-x64\publish')", '--self-contained', 'false')
pwsh (Join-Path $Root 'tools\check_suki_xaml.ps1') -PublishDir (Join-Path $PublishBase 'win-x64\publish')
if ($LASTEXITCODE -ne 0) { throw 'Windows 主题预编译检查失败。' }
pwsh (Join-Path $Root "tools\pack_win.ps1") -Version $Version -PublishDir (Join-Path $PublishBase 'win-x64\publish')
if ($LASTEXITCODE -ne 0) { throw "Windows 打包失败（退出码 $LASTEXITCODE），停止后续发布。" }

Write-Host "== macOS arm64 交叉发布 =="
Write-Host "提示：Windows 使用 MaaFW 5.16.0 四线程 CPU OCR 关闭自旋补丁；macOS 包使用 MaaFW 5.16.0 官方 dylib，尚未适配该补丁。"
if (Test-Path (Join-Path $PublishBase 'osx-arm64\publish')) {
    Remove-Item -LiteralPath (Join-Path $PublishBase 'osx-arm64\publish') -Recurse -Force
}
Invoke-Dotnet @('restore', $Project, '-p:Configuration=Release', '-p:Platform=AnyCPU', '-r', 'osx-arm64',
    '-p:MATR_TARGET_RID=osx-arm64', '--disable-parallel')
Invoke-Dotnet @('publish', $Project, '-c', 'Release', '-p:Platform=AnyCPU', '-r', 'osx-arm64',
    '-p:MATR_TARGET_RID=osx-arm64',
    "-p:PublishDir=$(Join-Path $PublishBase 'osx-arm64\publish')",
    '--self-contained', 'true', '--no-restore')
pwsh (Join-Path $Root 'tools\check_suki_xaml.ps1') -PublishDir (Join-Path $PublishBase 'osx-arm64\publish')
if ($LASTEXITCODE -ne 0) { throw 'macOS 主题预编译检查失败。' }
pwsh (Join-Path $Root "tools\pack_mac.ps1") -Version $Version -PublishDir (Join-Path $PublishBase 'osx-arm64\publish')
if ($LASTEXITCODE -ne 0) { throw "macOS 打包失败（退出码 $LASTEXITCODE）。" }

Write-Host "全部完成:"
Write-Host "  $(Join-Path $Root "dist/MATR-$Version-win-x64.zip")"
Write-Host "  $(Join-Path $Root "dist/MATR-$Version-macos-arm64.zip")"
