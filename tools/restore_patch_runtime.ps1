param(
    [string]$Destination = (Join-Path $PSScriptRoot '../runtimes/patches/win-x64/native'),
    [uri]$Proxy
)

$ErrorActionPreference = 'Stop'
$manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'patches/win-x64.json') -Raw | ConvertFrom-Json -AsHashtable
if ($manifest.files.Count -ne 4) { throw '补丁清单必须包含四个运行库。' }

function Test-PatchRuntime([string]$Directory) {
    foreach ($name in $manifest.files.Keys) {
        $path = Join-Path $Directory $name
        if (!(Test-Path -LiteralPath $path -PathType Leaf) -or
            (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $manifest.files[$name]) {
            return $false
        }
    }
    return $true
}

if (Test-PatchRuntime $Destination) {
    Write-Host '已验证缓存中的四个补丁运行库。'
    return
}

$version = $manifest.version
$url = "https://github.com/NotZoruak/MATR/releases/download/$version/MATR-$version-win-x64.zip"
$scratch = [System.IO.Directory]::CreateTempSubdirectory('matr-patches-')
try {
    $archive = Join-Path $scratch.FullName 'release.zip'
    $options = @{}
    if ($Proxy) { $options.Proxy = $Proxy }
    Invoke-WebRequest -Uri $url -OutFile $archive @options
    if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $manifest.archiveSha256) {
        throw "补丁来源包 $version 的 SHA-256 校验失败。"
    }
    $zip = [System.IO.Compression.ZipFile]::OpenRead($archive)
    try {
        foreach ($name in $manifest.files.Keys) {
            $entry = $zip.GetEntry("runtimes/win-x64/native/$name")
            if (!$entry) { throw "补丁来源包缺少 $name" }
            [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $scratch.FullName $name))
        }
    } finally {
        $zip.Dispose()
    }
    # 全部验证通过后再写入缓存，防止无效依赖覆盖本地文件。
    if (!(Test-PatchRuntime $scratch.FullName)) { throw '提取出的补丁运行库摘要与清单不一致。' }
    New-Item -ItemType Directory -Path $Destination -Force | Out-Null
    foreach ($name in $manifest.files.Keys) {
        Copy-Item -LiteralPath (Join-Path $scratch.FullName $name) -Destination $Destination -Force
    }
    Write-Host "已从 $version 恢复并校验四个补丁运行库。"
} finally {
    $scratch.Delete($true)
}
