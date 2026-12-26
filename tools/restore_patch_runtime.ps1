param(
    [string]$Destination = (Join-Path $PSScriptRoot '../runtimes/patches/win-x64/native'),
    [uri]$Proxy
)

$ErrorActionPreference = 'Stop'
$manifest = Get-Content (Join-Path $PSScriptRoot 'patches/win-x64.json') -Raw | ConvertFrom-Json
$version = $manifest.version
$patch = Join-Path $PSScriptRoot "patches/MaaFramework-$version-cpu-ocr-no-spin.patch"
$patchText = (Get-Content -LiteralPath $patch -Raw).Replace("`r`n", "`n")
$patchHash = [Convert]::ToHexString(
    [Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($patchText))
).ToLowerInvariant()
$library = Join-Path $Destination 'MaaFramework.dll'
$receipt = Join-Path $Destination 'cpu-nospin.json'

# 编译器及调试路径会改变 DLL 摘要，缓存同时绑定源码、补丁与本次编译产物。
if ((Test-Path $receipt) -and (Test-Path $library)) {
    $cached = Get-Content $receipt -Raw | ConvertFrom-Json
    if ($cached.commit -eq $manifest.commit -and $cached.patch -eq $patchHash -and
        $cached.sha256 -eq (Get-FileHash $library -Algorithm SHA256).Hash) {
        Write-Host "已验证 MaaFramework $version 关闭自旋补丁。"
        return
    }
}

function Invoke-BuildStep([string]$Command, [string[]]$Arguments) {
    & $Command @Arguments
    if ($LASTEXITCODE) { throw "$Command 失败，退出码 $LASTEXITCODE" }
}

$source = Join-Path $PSScriptRoot "../temp/maafw-build-$([guid]::NewGuid().ToString('N'))"
$previousProxy = $env:HTTPS_PROXY
if ($Proxy) { $env:HTTPS_PROXY = $Proxy.AbsoluteUri }
try {
    Invoke-BuildStep git @('-c','core.autocrlf=false','clone','--branch',"v$version",'--depth=1','https://github.com/MaaXYZ/MaaFramework.git',$source)
    if ((git -C $source rev-parse HEAD) -ne $manifest.commit) { throw 'MaaFramework 源码版本不符。' }
    Push-Location $source
    try {
        Invoke-BuildStep git @('submodule','update','--init','--depth=1','--jobs=4','--','3rdparty','source/MaaUtils')
        Invoke-BuildStep git @('apply','--ignore-space-change',$patch)
        Invoke-BuildStep python @('tools/maadeps-download.py','x64-windows')
        Invoke-BuildStep cmake @('-S','.','-B','build','-A','x64','-DMAADEPS_TRIPLET=maa-x64-windows',"-DMAA_HASH_VERSION=v$version+cpu-nospin")
        Invoke-BuildStep cmake @('--build','build','--config','RelWithDebInfo','--target','MaaFramework','--parallel','4')
        $built = @(Get-ChildItem build/bin -Filter 'MaaFramework.dll' -File -Recurse)
        if ($built.Count -ne 1) { throw '未找到唯一的 MaaFramework.dll。' }
        $hash = (Get-FileHash $built[0].FullName -Algorithm SHA256).Hash
        New-Item -ItemType Directory -Force -Path $Destination | Out-Null
        Copy-Item -LiteralPath $built[0].FullName -Destination $library -Force
        @{ commit = $manifest.commit; patch = $patchHash; sha256 = $hash } |
            ConvertTo-Json | Set-Content $receipt -Encoding utf8NoBOM
    } finally {
        Pop-Location
    }
} finally {
    $env:HTTPS_PROXY = $previousProxy
}
