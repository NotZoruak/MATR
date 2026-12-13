param([Parameter(Mandatory = $true)][string]$PublishDir)

$ErrorActionPreference = 'Stop'
$DependencyDir = Join-Path (Resolve-Path $PublishDir).Path 'runtimes/libs'
[System.Runtime.Loader.AssemblyLoadContext]::Default.add_Resolving({
    param($Context, $Name)
    $Dependency = Join-Path $DependencyDir ($Name.Name + '.dll')
    if (Test-Path -LiteralPath $Dependency) {
        return $Context.LoadFromAssemblyPath($Dependency)
    }
})
$Assembly = [Reflection.Assembly]::LoadFrom((Join-Path $DependencyDir 'SukiUI.dll'))
$Theme = $Assembly.GetType('SukiUI.SukiTheme', $true)
$Flags = [Reflection.BindingFlags]'Public,NonPublic,Static,Instance,DeclaredOnly'
if (-not $Theme.GetMethod('!XamlIlPopulate', $Flags)) {
    throw 'SukiUI 缺少主题预编译 XAML，请强制重新构建后再发布。'
}
Write-Host 'SukiUI 主题预编译 XAML 检查通过。'
