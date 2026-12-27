param(
    [string]$MaaFwAppPath = (Join-Path $PSScriptRoot '../MaaFwApp'),
    [string]$NuGetPackagesPath,
    [string]$JavaHome,
    [string]$SigningKeyStorePath,
    [string]$GradleUserHome,
    [string]$GradleExecutable,
    [switch]$GradleOffline,
    [switch]$ResourcesOnly,
    [string]$OutputPath,
    [long]$VersionCode,
    [string]$VersionCodeStatePath,
    [string]$Version,
    [switch]$AllowMaaFwAppSourceChanges
)

$ErrorActionPreference = 'Stop'

function Assert-MatrVersion {
    param([Parameter(Mandatory)][string]$Value)

    if ($Value -cnotmatch '^v(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)(?:-beta\.(?:0|[1-9][0-9]*))?$') {
        throw "MATR 版本格式错误：$Value"
    }
}

function Get-AndroidApkVersionCodes {
    param(
        [Parameter(Mandatory)][string]$AaptPath,
        [Parameter(Mandatory)][string]$DistPath
    )

    if (!(Test-Path -LiteralPath $DistPath -PathType Container)) {
        return
    }

    foreach ($apkPath in Get-ChildItem -LiteralPath $DistPath -Filter 'MATR-Android-*.apk' -File) {
        $packageLine = (& $AaptPath dump badging $apkPath.FullName 2>$null |
            Select-String '^package:' | Select-Object -First 1)
        $match = [regex]::Match([string]$packageLine, "versionCode='([0-9]+)'")
        if (!$match.Success) {
            Write-Warning "无法读取 APK 的 versionCode，已跳过：$($apkPath.FullName)"
            continue
        }

        $versionCode = 0L
        if ([long]::TryParse($match.Groups[1].Value, [ref]$versionCode) -and $versionCode -gt 0) {
            $versionCode
        }
    }
}

function Read-AndroidVersionCodeState {
    param([Parameter(Mandatory)][string]$StatePath)

    if (!(Test-Path -LiteralPath $StatePath -PathType Leaf)) {
        return 0L
    }

    $stateText = (Get-Content -Raw -LiteralPath $StatePath).Trim()
    $versionCode = 0L
    if ([string]::IsNullOrWhiteSpace($stateText) -or
        ![long]::TryParse($stateText, [ref]$versionCode) -or
        $versionCode -le 0 -or
        $versionCode -gt [int32]::MaxValue) {
        throw "安卓版本号记录文件格式错误：$StatePath"
    }
    return $versionCode
}

function Resolve-AndroidBuildVersionCode {
    param(
        [Parameter(Mandatory)][long]$RequestedVersionCode,
        [Parameter(Mandatory)][string]$AaptPath,
        [Parameter(Mandatory)][string]$DistPath,
        [Parameter(Mandatory)][string]$StatePath
    )

    $highestVersionCode = Read-AndroidVersionCodeState $StatePath
    foreach ($versionCode in Get-AndroidApkVersionCodes $AaptPath $DistPath) {
        if ($versionCode -gt $highestVersionCode) { $highestVersionCode = $versionCode }
    }

    if ($RequestedVersionCode -gt 0) {
        if ($RequestedVersionCode -gt [int32]::MaxValue) {
            throw "Android versionCode 超出上限：$RequestedVersionCode"
        }
        if ($RequestedVersionCode -le $highestVersionCode) {
            throw "指定的 Android versionCode $RequestedVersionCode 不高于已有最高值 $highestVersionCode。"
        }
        return $RequestedVersionCode
    }

    if ($highestVersionCode -ge [int32]::MaxValue) {
        throw 'Android versionCode 已达到上限，无法自动生成下一个版本号。'
    }

    $timestampVersionCode = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    if ($timestampVersionCode -gt [int32]::MaxValue) {
        throw "当前时间戳超出 Android versionCode 上限：$timestampVersionCode"
    }
    return [Math]::Max($timestampVersionCode, $highestVersionCode + 1)
}

function Save-AndroidVersionCodeState {
    param(
        [Parameter(Mandatory)][string]$StatePath,
        [Parameter(Mandatory)][long]$VersionCode
    )

    $stateDirectory = Split-Path -Parent $StatePath
    New-Item -ItemType Directory -Force -Path $stateDirectory | Out-Null
    [IO.File]::WriteAllText(
        $StatePath,
        "$VersionCode`n",
        [Text.UTF8Encoding]::new($false)
    )
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$pinned = Get-Content -Raw (Join-Path $PSScriptRoot 'upstream.json') | ConvertFrom-Json
$upstreamPath = (Resolve-Path -LiteralPath $MaaFwAppPath).Path
$isBundledHost = [IO.Path]::TrimEndingDirectorySeparator($upstreamPath) -eq [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../MaaFwApp'))
if ($isBundledHost) {
    if (!$AllowMaaFwAppSourceChanges) { throw '仓内宿主包含已登记定制，请传入 -AllowMaaFwAppSourceChanges。' }
    & python -X utf8 (Join-Path $PSScriptRoot 'verify_host.py') $upstreamPath
    if ($LASTEXITCODE -ne 0) { throw '仓内 MaaFwApp 源码校验失败。' }
}
$gradleWrapper = Join-Path $upstreamPath 'gradlew.bat'
$gradleCommand = if ($GradleExecutable) {
    (Resolve-Path -LiteralPath $GradleExecutable).Path
} else {
    $gradleWrapper
}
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

# Android 项目消息必须使用新的高重要性频道，否则已有的普通频道无法被系统提升为弹窗频道。
$runForegroundServicePath = Join-Path $upstreamPath 'app/src/main/java/com/aliothmoon/maafw/service/RunForegroundService.kt'
if (!(Test-Path -LiteralPath $runForegroundServicePath -PathType Leaf)) {
    throw "MaaFwApp 缺少运行通知服务源码：$runForegroundServicePath"
}
$runForegroundServiceSource = [IO.File]::ReadAllText($runForegroundServicePath)
$focusChannelNeedsPatch = $runForegroundServiceSource.Contains('private const val FOCUS_CHANNEL_ID = "run_focus"')
if ($isBundledHost -and $focusChannelNeedsPatch) { throw '仓内宿主缺少通知频道定制。' }
if ($focusChannelNeedsPatch -and !$AllowMaaFwAppSourceChanges) {
    throw 'MaaFwApp 需要应用 MATR 的项目消息弹窗补丁，请传入 -AllowMaaFwAppSourceChanges。'
}
if ($AllowMaaFwAppSourceChanges -and $focusChannelNeedsPatch) {
    $patchedSource = $runForegroundServiceSource.Replace(
        'NotificationManager.IMPORTANCE_DEFAULT,',
        'NotificationManager.IMPORTANCE_HIGH,'
    ).Replace(
        'private const val FOCUS_CHANNEL_ID = "run_focus"',
        'private const val FOCUS_CHANNEL_ID = "run_focus_popup"'
    )
    if ($patchedSource -eq $runForegroundServiceSource -or
        !$patchedSource.Contains('NotificationManager.IMPORTANCE_HIGH,') -or
        !$patchedSource.Contains('private const val FOCUS_CHANNEL_ID = "run_focus_popup"')) {
        throw 'MaaFwApp 项目消息弹窗补丁应用失败。'
    }
    [IO.File]::WriteAllText($runForegroundServicePath, $patchedSource, [Text.UTF8Encoding]::new($false))
    Write-Output '已应用 MaaFwApp 项目消息弹窗补丁。'
}

# 构建前确保 MaaFramework 原生库已铺设，避免生成可以安装但无法运行任务的空壳 APK。
$requiredMaaLibraries = @(
    'libMaaFramework.so',
    'libMaaUtils.so',
    'libMaaControlUnit.so',
    'libncnn.so',
    'libMaaAndroidNativeControlUnit.so'
)
$maaLibraryRoot = Join-Path $upstreamPath 'app/src/main/jniLibs'
$missingMaaLibraries = @(
    foreach ($abi in 'arm64-v8a', 'x86_64') {
        $abiPath = Join-Path $maaLibraryRoot $abi
        foreach ($library in $requiredMaaLibraries) {
            if (!(Test-Path -LiteralPath (Join-Path $abiPath $library))) {
                "$abi/$library"
            }
        }
    }
)
if ($missingMaaLibraries.Count -gt 0) {
    $maaSetupScript = Join-Path $upstreamPath 'scripts/setup_maa_framework.py'
    if (!(Test-Path -LiteralPath $maaSetupScript)) {
        throw "MaaFwApp 缺少 MaaFramework 部署脚本：$maaSetupScript"
    }
    if ([string]::IsNullOrWhiteSpace($pinned.maafw_version)) {
        throw 'upstream.json 缺少 MaaFramework 版本。'
    }
    Write-Output "MaaFramework 原生库不完整，开始铺设 $($pinned.maafw_version)。"
    & python $maaSetupScript --tag $pinned.maafw_version
    if ($LASTEXITCODE -ne 0) {
        throw "MaaFramework $($pinned.maafw_version) 原生库铺设失败。"
    }
    $missingMaaLibraries = @(
        foreach ($abi in 'arm64-v8a', 'x86_64') {
            $abiPath = Join-Path $maaLibraryRoot $abi
            foreach ($library in $requiredMaaLibraries) {
                if (!(Test-Path -LiteralPath (Join-Path $abiPath $library))) {
                    "$abi/$library"
                }
            }
        }
    )
    if ($missingMaaLibraries.Count -gt 0) {
        throw "MaaFramework 原生库铺设后仍缺少：$($missingMaaLibraries -join ', ')"
    }
}

# 外壳默认保持固定上游源码；本地验证宿主修复时必须显式允许源码补丁。
if (Test-Path -LiteralPath $gitDirectory) {
    $sourceChanges = @(git -C $upstreamPath diff --name-only HEAD -- app/src build-logic)
    if ($LASTEXITCODE -ne 0) { throw '无法检查 MaaFwApp 上游源码。' }
    $sourceAdditions = @(git -C $upstreamPath ls-files --others --exclude-standard -- app/src build-logic)
    if ($LASTEXITCODE -ne 0) { throw '无法检查 MaaFwApp 新增源码。' }
    if (!$AllowMaaFwAppSourceChanges -and ($sourceChanges.Count -gt 0 -or $sourceAdditions.Count -gt 0)) {
        throw 'MaaFwApp 外壳源码必须保持上游原样；请先处理 app/src 或 build-logic 下的改动。'
    }
    if ($AllowMaaFwAppSourceChanges -and ($sourceChanges.Count -gt 0 -or $sourceAdditions.Count -gt 0)) {
        Write-Warning "已显式允许 MaaFwApp 本地源码补丁：$($sourceChanges + $sourceAdditions -join ', ')"
    }
}

$buildRoot = Join-Path $repoRoot (Join-Path 'temp/android-build' ([guid]::NewGuid().ToString('N')))
$piRoot = Join-Path $buildRoot 'pi'
$agentOutput = Join-Path $buildRoot 'agent/arm64-v8a/jniLibs'
$agentIntermediate = Join-Path $buildRoot 'agent-obj'
$agentBuildOutput = Join-Path $buildRoot 'agent-bin'
New-Item -ItemType Directory -Force -Path $piRoot, $agentOutput, $agentIntermediate, $agentBuildOutput | Out-Null

$androidResources = Join-Path $repoRoot 'assets/resource/android'
$desktopInterface = Get-Content -Raw -LiteralPath (Join-Path $repoRoot 'assets/interface.json') | ConvertFrom-Json -AsHashtable
$tasksPath = New-Item -ItemType Directory -Path (Join-Path $piRoot 'tasks')
$interface = Get-Content -Raw (Join-Path $androidResources 'interface.json') | ConvertFrom-Json -AsHashtable
# 正式构建显式传入发布 tag；日常构建沿用源码资源版本。
# 安卓包版本与资源版本保持一致，外壳版本仍由 maafwapp_version 单独记录。
$targetVersion = if ([string]::IsNullOrWhiteSpace($Version)) { $desktopInterface.version } else { $Version }
if ([string]::IsNullOrWhiteSpace($targetVersion)) { throw '缺少 MATR 资源版本。' }
Assert-MatrVersion $targetVersion
$interface.version = $targetVersion
$packageVersion = $targetVersion
if (!$pinned.maafwapp_version) {
    throw '缺少 MaaFwApp 外壳版本。'
}
$mirrorChyanRid = [string]$interface.mirrorchyan_rid
if ([string]::IsNullOrWhiteSpace($mirrorChyanRid) -or $mirrorChyanRid -ne $mirrorChyanRid.Trim()) {
    throw '安卓资源接口缺少有效的 mirrorchyan_rid。'
}
if ($mirrorChyanRid.Contains('"') -or $mirrorChyanRid.Contains('\') -or $mirrorChyanRid -match '[\x00-\x1f]') {
    throw "mirrorchyan_rid 含有不可写入 profile 的字符：$mirrorChyanRid"
}
if ([string]::IsNullOrWhiteSpace([string]$interface.github)) {
    throw '安卓资源接口缺少 GitHub 仓库地址。'
}
$interface | ConvertTo-Json -Depth 80 | Set-Content -LiteralPath (Join-Path $piRoot 'interface.json') -Encoding utf8NoBOM
& python -X utf8 (Join-Path $PSScriptRoot 'generate_tasks.py') (Join-Path $repoRoot 'assets') $tasksPath.FullName
if ($LASTEXITCODE -ne 0) { throw '安卓任务生成失败。' }
$sharedResourcePath = Join-Path $piRoot 'resource/base'
New-Item -ItemType Directory -Force -Path $sharedResourcePath | Out-Null
Copy-Item -Path (Join-Path $repoRoot 'assets/resource/base/*') -Exclude pipeline -Destination $sharedResourcePath -Recurse -Force
$pipelineDirectory = New-Item -ItemType Directory -Force -Path (Join-Path $sharedResourcePath 'pipeline')
Copy-Item -Path (Join-Path $repoRoot 'assets/resource/base/pipeline/*.json') -Destination $pipelineDirectory.FullName

Copy-Item -Path (Join-Path $androidResources 'pipeline/*.json') -Destination (Join-Path $sharedResourcePath 'pipeline')

# 仅处理安卓副本。收集超时重启入口，保留规避检非等业务主动重启。
$timeoutRestarts = [Collections.Generic.List[string]]::new()
foreach ($pipelinePath in Get-ChildItem -LiteralPath (Join-Path $sharedResourcePath 'pipeline') -Filter '*.json') {
    $pipeline = Get-Content -Raw -LiteralPath $pipelinePath.FullName | ConvertFrom-Json -AsHashtable
    if ($pipelinePath.Name -eq 'Interruption.json') {
        # 安卓由控制器按包名启动游戏，保留共享引用但跳过全屏图标匹配。
        $pipeline.IsGameIcon.enabled = $false
    }
    if ($pipelinePath.Name -eq 'Hyakki.json') {
        # 即刻出阵的小块纯色区域无法稳定比较，直接识别后续画面。
        $pipeline.HK_IsPreSortieConfirm.Remove('post_wait_freezes')
    }
    if ($pipelinePath.Name -eq 'Expedition.json') {
        # 所有任务共用同一批次游标。只有确认派遣后回到目的地页，才消费当前队伍。
        $pipeline.E_BatchMarkTeam.Remove('action')
        $pipeline.E_LogDispatch.action = [ordered]@{
            type = 'Custom'
            custom_action = 'ExpeditionBatchAction'
            custom_action_param = @{ stage = 'complete' }
        }
        $pipeline.E_LogDispatch.post_delay = 0
        # 目的地标题在转场期间仍可见，点击后只等待部队选择页。
        $pipeline.E_BatchConfirmDispatch.next = @('E_BatchSelectTeam')
    }
    foreach ($entry in $pipeline.GetEnumerator()) {
        if ($entry.Value -isnot [System.Collections.IDictionary]) { continue }
        # 保留文件日志，仅将周回完成事件交给动态计数动作。
        $focus = $entry.Value.focus
        if ($focus -is [System.Collections.IDictionary]) {
            foreach ($eventName in @($focus.Keys)) {
                $message = $focus[$eventName]
                if ($message -isnot [System.Collections.IDictionary]) { continue }
                $channels = @($message.display)
                if ($channels -notcontains 'file') { continue }
                # 完成时由 Agent 读取本任务实际轮次，避免静态提示与动态日志重复。
                if ($message.content -like '*完成一圈*' -and $eventName -eq 'Node.Action.Succeeded') {
                    if ($entry.Value.action) { throw "不能覆盖已有动作：$($entry.Key)" }
                    $counter = if ($pipelinePath.Name -eq 'Sortie.json') { 'MatrAndroidSortieRunRound' } else { 'MatrAndroidActivityRound' }
                    $entry.Value.action = @{
                        type = 'Custom'
                        custom_action = 'MatrReportRound'
                        custom_action_param = @{ counter = $counter; message = $message.content }
                    }
                    $focus.Remove($eventName)
                }
            }
            if (!$focus.Count) { $entry.Value.Remove('focus') }
        }
        $action = $entry.Value.action
        if ($action -isnot [System.Collections.IDictionary]) { continue }
        if ($entry.Key -like '*_RestartGame' -and $action.custom_action -in 'RestartGameAction', 'MatrRestartGame') {
            $timeoutRestarts.Add($entry.Key)
        }
        switch ($action.custom_action) {
            'CompleteCurrentTaskAction' {
                $entry.Value.action = @{ type = 'StopTask' }
                $entry.Value.focus ??= @{ 'Node.Recognition.Succeeded' = $action.custom_action_param.reason }
            }
            'ResourcePointLogAction' {
                # 安卓回调接收对象，沿用资源中已配置的多行识别区域。
                if ($action.custom_action_param -is [string]) {
                    $action.custom_action_param = $action.custom_action_param | ConvertFrom-Json -AsHashtable
                }
            }
        }
    }
    $pipeline | ConvertTo-Json -Depth 80 | Set-Content -LiteralPath $pipelinePath.FullName -Encoding utf8NoBOM
}

$globalSettingsPath = Join-Path $piRoot 'tasks/global-settings.json'
$globalSettings = Get-Content -Raw $globalSettingsPath | ConvertFrom-Json -AsHashtable
foreach ($case in $globalSettings.option['无响应时自动重启'].cases) {
    foreach ($nodeName in $timeoutRestarts) {
        $case.pipeline_override[$nodeName] = @{ enabled = ($case.name -eq 'Yes') }
    }
}
$catalog = Get-Content -Raw (Join-Path $sharedResourcePath 'SwordBookCatalog.json') | ConvertFrom-Json
$swordTypes = @('短刀', '胁差', '打刀', '太刀', '大太刀', '枪', '薙刀', '剑')
$seenNames = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$swordsByType = [ordered]@{}
foreach ($type in $swordTypes) { $swordsByType[$type] = [Collections.Generic.List[string]]::new() }
foreach ($sword in $catalog) {
    if ($sword.typeOnly -or !$seenNames.Add($sword.name)) { continue }
    if (!$swordsByType.Contains($sword.type)) { throw "刀剑名册包含未分组的刀种：$($sword.type)" }
    $swordsByType[$sword.type].Add($sword.name)
}

$defaultAllowList = @(Get-Content -Raw (Join-Path $sharedResourcePath 'SwordAllowListDefaults.json') | ConvertFrom-Json)
if ($defaultAllowList.Count -eq 0 -or @($defaultAllowList | Where-Object { !$seenNames.Contains($_) }).Count -gt 0) {
    throw '默认刀剑许可名单为空或含有刀剑名册中不存在的刀名。'
}
$dropOption = $globalSettings.option['刀剑掉落播报'].cases | Where-Object name -eq 'Yes'
$allowSection = $globalSettings.setting | Where-Object name -eq 'matr_allow'
foreach ($type in $swordTypes) {
    $names = $swordsByType[$type]
    if (!$names.Count) { throw "刀种缺少候选刀剑：$type" }
    foreach ($prefix in 'allow_sword', 'drop_sword') {
        $isAllow = $prefix -eq 'allow_sword'
        $key = if ($isAllow) { "许可名单：$type" } else { "掉落播报：$type" }
        if ($isAllow) { $allowSection.option += $key } else { $dropOption.option += $key }
        $globalSettings.option[$key] = [ordered]@{
            type = 'checkbox'
            label = $type
            default_case = @($names | Where-Object { $isAllow -and $_ -in $defaultAllowList })
            cases = @(
                foreach ($name in $names) {
                    @{ name = $name; pipeline_override = @{
                        MatrAndroidSettings = @{ attach = @{ "${prefix}:$name" = $true } }
                    } }
                }
            )
        }
    }
}
$globalSettings.global_option = @($globalSettings.setting | ForEach-Object { $_.option })

# 复用桌面任务声明中的选项与覆盖数据，由安卓任务片段决定开放哪些选项。

function Convert-AndroidOptionDefinition([System.Collections.IDictionary]$definition, [bool]$convertNamedSingleCase = $false) {
    if ($definition.type -eq 'input' -and @($definition.inputs).Count -eq 1 -and
        $definition.inputs[0].label -eq $definition.label) {
        $definition.inputs[0].label = ''
    }
    if ($definition.type -ne 'checkbox' -or @($definition.cases).Count -ne 1) { return $definition }
    $case = $definition.cases[0]
    if (!$convertNamedSingleCase -and $case.name -notin @('', 'Yes')) { return $definition }

    $definition.type = 'switch'
    $definition.default_case = 'No'
    $definition.Remove('default_cases')
    $yesCase = [ordered]@{
        name = 'Yes'
        label = '开启'
        pipeline_override = $case.pipeline_override
    }
    if ($null -ne $case.option -and @($case.option).Count -gt 0) {
        $yesCase.option = @($case.option)
    }
    $definition.cases = @(
        $yesCase
        [ordered]@{
            name = 'No'
            label = '关闭'
        }
    )
    return $definition
}

function Connect-AndroidActivityOptions([System.Collections.IDictionary]$fragment) {
    $inputFields = @{
        '目标总PT' = 'total_goal'; '活动持续天数' = 'duration_days'
        '计划开始日期' = 'start_date'; '计划截至日期' = 'end_date'; '目标刀剑' = 'target_swords'
    }
    foreach ($name in @($fragment.option.Keys)) {
        $definition = $fragment.option[$name]
        $suffix = $name -replace '^[^_]+_', ''
        if ($name -eq 'A_同步后勤') {
            $enabled = $definition.cases | Where-Object name -eq 'Yes'
            if (!$enabled) { throw '活动综合缺少开启状态：A_同步后勤' }
            if (!$enabled.pipeline_override) { $enabled.pipeline_override = @{} }
            $patch = $enabled.pipeline_override
            $patch.AC_SyncLogistics = @{
                enabled = $true
                next = @('MatrAndroidBattleExpeditionStart')
            }
            $patch.E_TimerStart = @{ next = @('MatrAndroidBattleCloseExpedition') }
        }
        if ($name -notlike 'A_*' -and $suffix -in '同步后勤', '同步远征') {
            $prefix = $name.Split('_')[0]
            $enabled = $definition.cases | Where-Object name -eq 'Yes'
            $patch = $enabled.pipeline_override
            $homeNode = "${prefix}_IsHome"
            if (!$patch.Contains($homeNode) -or !$patch.E_TimerStart.next) {
                throw "活动同步后勤缺少本丸入口或返回目标：$name"
            }
            # 沿用各活动的计时触发条件，进入后勤时应用安卓计划，计时后关面板返回原活动。
            $patch[$homeNode].next = @('MatrAndroidBattleExpeditionStart')
            $patch.MatrAndroidBattleCloseExpedition = @{
                anchor = @{ Hub = "${prefix}_DetectWhereAmI" }
                next = @($patch.E_TimerStart.next)
            }
            $patch.E_TimerStart.next = @('MatrAndroidBattleCloseExpedition')
        }
        if ($inputFields.ContainsKey($suffix)) {
            $fieldInput = $definition.inputs[0]
            $fieldInput.pipeline_type = if ($suffix -in @('目标总PT', '活动持续天数')) { 'int' } else { 'string' }
            if ($name -eq 'TT_目标刀剑') {
                # 只为编辑器提供分组候选，运行时继续传递原有的刀名数组。
                $definition.inputs += [ordered]@{
                    name = 'catalog'
                    pipeline_type = 'string'
                    default = ($swordsByType | ConvertTo-Json -Depth 5 -Compress)
                }
            }
            if ($suffix -eq '目标总PT') {
                $fieldInput.verify = '[1-9][0-9]*'
                $fieldInput.pattern_msg = '请输入正整数目标 PT。'
            }
            if (!$definition.pipeline_override) { $definition.pipeline_override = @{} }
            $definition.pipeline_override.MatrAndroidActivitySettings = @{
                attach = @{ $inputFields[$suffix] = "{$($fieldInput.name)}" }
            }
        }
        $field = switch ($suffix) {
            '目标PT' { 'goal_enabled' }
            '日期计划' { 'date_plan' }
            '筛选目标刀剑' { 'target_filter' }
            '时间设置' { 'time_mode' }
        }
        if (!$field) { continue }
        foreach ($case in $definition.cases) {
            if (!$case.pipeline_override) { $case.pipeline_override = @{} }
            $value = if ($field -eq 'time_mode') { $case.name } else { $case.name -eq 'Yes' }
            $case.pipeline_override.MatrAndroidActivitySettings = @{ attach = @{ $field = $value } }
        }
    }
}

$logisticsPath = Join-Path $piRoot 'tasks/logistics.json'
$logistics = Get-Content -Raw -LiteralPath $logisticsPath | ConvertFrom-Json -AsHashtable
$logisticsTask = $logistics.task[0]
$desktopLogistics = $desktopInterface.task | Where-Object entry -eq 'Expedition'
$syncLogisticsOverrides = [ordered]@{}
foreach ($nodeName in $logisticsTask.pipeline_override.Keys) {
    if ($nodeName -ne 'Expedition') {
        $syncLogisticsOverrides[$nodeName] = $logisticsTask.pipeline_override[$nodeName]
    }
}
foreach ($nodeName in $desktopLogistics.pipeline_override.Keys) {
    $logisticsTask.pipeline_override[$nodeName] = $desktopLogistics.pipeline_override[$nodeName]
}
$globalExpeditionOptionNames = @('部队一', '部队二', '部队三', '部队四', '部队五', 'RefreshInterval', '长期远征计划')
$logistics | ConvertTo-Json -Depth 80 | Set-Content -LiteralPath $logisticsPath -Encoding utf8NoBOM
$expeditionOptions = $globalExpeditionOptionNames
$expedition = $desktopInterface.option['远征']
($expedition.cases | Where-Object name -eq 'Yes').option = $expeditionOptions
$expedition.description = '为各部队设置远征目的地和长期远征计划。'
foreach ($case in $expedition.cases) {
    $case.pipeline_override ??= @{}
    $case.pipeline_override.MatrAndroidExpeditionPlan = @{ attach = @{ expedition_enabled = ($case.name -eq 'Yes') } }
}
$globalSettings.option['远征'] = $expedition
$naiban = $desktopInterface.option['内番']
($naiban.cases | Where-Object name -eq 'Yes').option = @('自动使用堆肥', '耕作加成满值时跳过内番')
foreach ($case in $naiban.cases) {
    $case.pipeline_override ??= @{}
    $case.pipeline_override.MatrAndroidExpeditionPlan = @{ attach = @{ naiban_enabled = ($case.name -eq 'Yes') } }
}
$naiban.description = '在内番空闲时自动安排，可设置堆肥和耕作跳过条件。'
for ($team = 1; $team -le 5; $team++) {
    $name = $expeditionOptions[$team - 1]
    $definition = $desktopInterface.option[$name]
    if (!$definition.cases) { throw "桌面远征缺少部队地图选项：$name" }
    $eraTargets = @(
        @(276, 188, 37, 39),
        @(469, 178, 50, 40),
        @(661, 183, 50, 35),
        @(891, 190, 50, 36),
        @(1078, 191, 45, 34)
    )
    $regionTargets = @(
        @(173, 365, 97, 96),
        @(487, 373, 84, 113),
        @(767, 370, 81, 115),
        @(1098, 368, 67, 79)
    )
    $globalSettings.option[$name] = @{
        type = 'select'
        label = $definition.label
        default_case = '休息'
        cases = @(
            foreach ($case in $definition.cases) {
                $map = $case.pipeline_override
                $destination = $null
                if ($null -ne $map -and $map.Contains("E_CheckTeam$team") -and $map["E_CheckTeam$team"].enabled) {
                    $era = $map["E_SelectMap$team"].target
                    $region = $map["E_ClickSmallMap$team"].target
                    if ($era.Count -ne 4 -or $region.Count -ne 4) {
                        throw "远征地图缺少点击范围：$name / $($case.name)"
                    }
                    $destination = @{ era = $era; region = $region }
                }
                elseif ($case.name -match '^(\d+)-(\d+)$') {
                    $eraIndex = [int]$Matches[1]
                    $regionIndex = [int]$Matches[2]
                    if ($eraIndex -lt 1 -or $eraIndex -gt $eraTargets.Count -or
                        $regionIndex -lt 1 -or $regionIndex -gt $regionTargets.Count) {
                        throw "远征地图编号超出安卓点击范围：$name / $($case.name)"
                    }
                    $destination = @{
                        era = $eraTargets[$eraIndex - 1]
                        region = $regionTargets[$regionIndex - 1]
                    }
                }
                @{ name = $case.name; label = ($case.label ?? $case.name); pipeline_override = @{
                    MatrAndroidExpeditionPlan = @{ attach = @{ "team$team" = $destination } }
                } }
            }
        )
    }
}
$refresh = $desktopInterface.option['RefreshInterval'].inputs[0]
$refresh.label = ''
$refresh.verify = '[1-9][0-9]{0,4}'
$refresh.pattern_msg = '请输入 1 至 99999 秒。'
$globalSettings.option['RefreshInterval'] = @{
    type = 'input'
    label = '同步后勤刷新间隔（秒）'
    description = '仅同步后勤使用此间隔。本丸后勤读到有效倒计时后直接等到最早归队时间。'
    inputs = @($refresh)
    pipeline_override = @{ MatrAndroidExpeditionPlan = @{ attach = @{ interval = '{seconds}' } } }
}
$pendingOptions = [Collections.Generic.Queue[string]]::new()
foreach ($root in '长期远征计划', '修刀', '内番') { $pendingOptions.Enqueue($root) }
while ($pendingOptions.Count -gt 0) {
    $optionName = $pendingOptions.Dequeue()
    if ($globalSettings.option.Contains($optionName)) { continue }
    $definition = $desktopInterface.option[$optionName]
    if (!$definition) { throw "桌面远征设置缺少选项：$optionName" }
    $definition = Convert-AndroidOptionDefinition $definition
    $globalSettings.option[$optionName] = $definition
    foreach ($case in @($definition.cases)) {
        if ($case.option) {
            foreach ($nestedOption in $case.option) { $pendingOptions.Enqueue($nestedOption) }
        }
    }
}
$fatigueThresholdOption = $globalSettings.option['疲劳阈值']
if (!$fatigueThresholdOption) { throw '桌面长期远征计划缺少疲劳阈值选项。' }
$fatigueThresholdOption.inputs[0].verify = '^(100|[1-9][0-9]?)$'
$fatigueThresholdOption.inputs[0].pattern_msg = '请输入 1 至 100 之间的整数。'
$fatigueThresholdOption.pipeline_override = @{
    E_CheckDispatchFatigue = @{
        recognition = @{
            type = 'Custom'
            param = @{
                custom_recognition = 'FatigueCheckRecognition'
                custom_recognition_param = @{ threshold = '{threshold}' }
            }
        }
    }
}

$globalSettings | ConvertTo-Json -Depth 80 | Set-Content -LiteralPath $globalSettingsPath -Encoding utf8NoBOM

# 作战与活动保留各自的出阵参数，只在本丸或一轮战斗结束后检查远征计时。
foreach ($battle in @(
    @{ file = 'sortie'; prefix = 'S'; route = 'S_NavigateToSortie'; sync = '安卓作战同步远征' },
    @{ file = 'activity'; prefix = 'U'; route = 'U_NavigateToActivity'; sync = $null },
    @{ file = 'daily-task'; prefix = 'DT' },
    @{ file = 'formation'; prefix = 'FC' },
    @{ file = 'new-mix'; prefix = 'NM' },
    @{ file = 'flower-brush'; prefix = 'FB' }
    @{ file = 'disassemble'; prefix = 'D' }
)) {
    $path = Join-Path $piRoot "tasks/$($battle.file).json"
    $fragment = Get-Content -Raw -LiteralPath $path | ConvertFrom-Json -AsHashtable
    $task = $fragment.task[0]

    if ($battle.file -eq 'activity') {
        $desktopSortie = $desktopInterface.task | Where-Object entry -eq 'Sortie' | Select-Object -First 1
        $sortieOptionNames = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        $sortiePendingOptions = [Collections.Generic.Queue[string]]::new()
        foreach ($name in @($desktopSortie.option)) { $sortiePendingOptions.Enqueue($name) }
        while ($sortiePendingOptions.Count -gt 0) {
            $name = $sortiePendingOptions.Dequeue()
            if (!$sortieOptionNames.Add($name)) { continue }
            $definition = $desktopInterface.option[$name]
            if (!$definition) { continue }
            foreach ($case in @($definition.cases)) {
                if ($case.option) {
                    foreach ($nestedOption in $case.option) { $sortiePendingOptions.Enqueue($nestedOption) }
                }
            }
        }
        $activityTaskNames = [ordered]@{
            '沉眠于地下的千两箱' = '地下城'
            '海陆联队' = '海陆联队'
            '秘宝之里' = '秘宝之里'
            '百鬼强化' = '百鬼强化'
            '百鬼迎击' = '百鬼迎击'
            '江户潜入' = '江户潜入'
            '战术强化' = '战术强化'
        }
        $activityCaseNames = [ordered]@{
            '沉眠于地下的千两箱' = '沉眠于地下的千两箱'
            '海陆联队' = '联队战'
            '秘宝之里' = '秘宝之里'
            '百鬼强化' = '对大规模作战强化计划'
            '百鬼迎击' = '对百鬼夜行迎击作战'
            '江户潜入' = '江户城潜入调查'
            '战术强化' = '战术强化训练'
        }
        $activityCases = $fragment.option['安卓选择活动'].cases
        foreach ($activityCase in $activityCases) {
            $desktopTaskName = $activityTaskNames[$activityCase.name]
            $desktopTask = $desktopInterface.task | Where-Object name -eq $desktopTaskName | Select-Object -First 1
            if (!$desktopTask) { throw "桌面端缺少活动任务：$($activityCase.name)" }
            $desktopCaseName = $activityCaseNames[$activityCase.name]
            $desktopActivityCase = $desktopInterface.option['选择活动'].cases |
                Where-Object name -eq $desktopCaseName | Select-Object -First 1
            if (!$desktopActivityCase) { throw "桌面端缺少活动综合配置：$($activityCase.name)" }

            # 活动综合已经在上级任务提供通用选项；这里只保留桌面端选择活动中的专属选项，避免重复显示。
            $activityCase.option = @($desktopActivityCase.option)
            $activityCase.pipeline_override = [ordered]@{
                Activity = @{ next = @($desktopTask.entry) }
            }
            $activityPrefix = switch ($desktopTask.entry) {
                'Underground' { 'U_' }
                'RegimentBattle' { 'RB_' }
                'Hanapai' { 'HP_' }
                'HyakkiEnhance' { 'HE_' }
                'Hyakki' { 'HK_' }
                'EdoCastle' { 'EC_' }
                'TacticalTraining' { 'TT_' }
                default { throw "无法确定安卓活动前缀：$($activityCase.name)" }
            }
            $activityCase.pipeline_override.MatrAndroidActivitySettings = @{
                attach = @{ prefix = $activityPrefix }
            }
            foreach ($name in $desktopTask.pipeline_override.Keys) {
                $activityCase.pipeline_override[$name] = $desktopTask.pipeline_override[$name]
            }
            # 桌面端选择活动案例还包含返回活动页、倒计时刷新和活动专属流程覆盖，安卓端必须完整保留。
            foreach ($name in $desktopActivityCase.pipeline_override.Keys) {
                $activityCase.pipeline_override[$name] = $desktopActivityCase.pipeline_override[$name]
            }

            $pendingOptions = [Collections.Generic.Queue[string]]::new()
            foreach ($name in $desktopTask.option) { $pendingOptions.Enqueue($name) }
            while ($pendingOptions.Count -gt 0) {
                $optionName = $pendingOptions.Dequeue()
                if ($fragment.option.Contains($optionName)) { continue }
                if ($sortieOptionNames.Contains($optionName)) { continue }
                $definition = $desktopInterface.option[$optionName]
                if (!$definition) { throw "桌面活动缺少选项：$optionName" }
                $definition = Convert-AndroidOptionDefinition $definition
                $definition.type ??= 'select'
                $fragment.option[$optionName] = $definition
                foreach ($case in @($definition.cases)) {
                    if ($case.option) {
                        foreach ($nestedOption in $case.option) { $pendingOptions.Enqueue($nestedOption) }
                    }
                }
            }
        }
    }

    $pendingOptions = [Collections.Generic.Queue[string]]::new()
    foreach ($name in $task.option) { $pendingOptions.Enqueue($name) }
    while ($pendingOptions.Count -gt 0) {
        $optionName = $pendingOptions.Dequeue()
        if ($fragment.option.Contains($optionName)) {
            $existingDefinition = $fragment.option[$optionName]
            foreach ($case in @($existingDefinition.cases)) {
                if ($case.option) {
                    foreach ($nestedOption in $case.option) {
                        if ($battle.file -eq 'activity' -and $sortieOptionNames.Contains($nestedOption)) { continue }
                        $pendingOptions.Enqueue($nestedOption)
                    }
                }
            }
            continue
        }
        if ($battle.file -eq 'activity' -and $sortieOptionNames.Contains($optionName)) { continue }
        # 编队编辑器统一由独立编队片段提供，作战只引用它。
        if ($optionName -eq 'FC_选择预设' -and $battle.file -in 'sortie', 'activity') { continue }
        if ($globalSettings.option.Contains($optionName)) { continue }
        $definition = $desktopInterface.option[$optionName]
        if (!$definition) { throw "桌面任务缺少作战选项：$optionName" }
        if ($battle.file -ne 'daily-task' -or $task.option -contains $optionName) {
            $definition = Convert-AndroidOptionDefinition $definition ($battle.file -eq 'daily-task')
        }
        $fragment.option[$optionName] = $definition
        foreach ($case in @($definition.cases)) {
            if ($case.option) {
                foreach ($nestedOption in $case.option) { $pendingOptions.Enqueue($nestedOption) }
            }
        }
    }

    $task.pipeline_override.IsServerMaintenance = $syncLogisticsOverrides.IsServerMaintenance
    if ($battle.file -eq 'daily-task') {
        # 同步后勤沿用日课的单次返回路径，避免派遣后进入独立后勤的长等待。
        $sync = $fragment.option['安卓日课同步远征'].cases | Where-Object name -eq 'Yes'
        foreach ($name in $syncLogisticsOverrides.Keys) { $sync.pipeline_override[$name] = $syncLogisticsOverrides[$name] }
        $sync.pipeline_override.E_ClickBackToHome = @{ next = @('Expedition') }
        $dailyBase = Get-Content -Raw (Join-Path $sharedResourcePath 'pipeline/DailyTask.json') | ConvertFrom-Json -AsHashtable
        foreach ($anchor in $dailyBase.DailyTask.anchor.Keys) {
            $task.pipeline_override.DailyTask.anchor[$anchor] = $dailyBase.DailyTask.anchor[$anchor]
        }
    }
    if (!$battle.sync) {
        if ($battle.file -eq 'activity') {
            Connect-AndroidActivityOptions $fragment
            # 保留原坐标键，关闭时不编译坐标覆盖，再开启时仍能恢复上次选择。
            $position = $fragment.option['TT_固定位置']
            $coordinates = @($position.cases | Where-Object name -ne '不启用')
            if ($coordinates.Count -ne 9) { throw '战术强化固定位置应有九个坐标。' }
            $fragment.option['TT_启用固定位置'] = @{
                type = 'switch'
                label = $position.label
                description = $position.description
                default_case = 'No'
                cases = @(
                    @{ name = 'Yes'; label = '开启'; option = @('TT_固定位置') }
                    @{ name = 'No'; label = '关闭' }
                )
            }
            $position.label = '选择坐标'
            $position.Remove('description')
            $position.cases = $coordinates
            $position.default_case = $coordinates[0].name
            $training = $fragment.option['安卓选择活动'].cases | Where-Object name -eq '战术强化'
            $training.option = @($training.option | ForEach-Object {
                if ($_ -eq 'TT_固定位置') { 'TT_启用固定位置' } else { $_ }
            })
        }
        $fragment | ConvertTo-Json -Depth 80 | Set-Content -LiteralPath $path -Encoding utf8NoBOM
        continue
    }
    $battleHub = "$($battle.prefix)_DetectWhereAmI"
    $task.pipeline_override.E_AllTeamsBusy = @{ next = @($battleHub) }
    $enabled = $fragment.option[$battle.sync].cases | Where-Object name -eq 'Yes'
    $existingSyncOverrides = $enabled.pipeline_override
    $enabled.pipeline_override = [ordered]@{}
    if ($null -ne $existingSyncOverrides) {
        foreach ($nodeName in $existingSyncOverrides.Keys) {
            $enabled.pipeline_override[$nodeName] = $existingSyncOverrides[$nodeName]
        }
    }
    foreach ($name in $syncLogisticsOverrides.Keys) { $enabled.pipeline_override[$name] = $syncLogisticsOverrides[$name] }
    $patch = $enabled.pipeline_override
    $patch["$($battle.prefix)_IsHome"] = @{ next = @('MatrAndroidBattleExpeditionDue', $battle.route) }
    $patch.MatrAndroidBattleExpeditionDue = @{ enabled = $true }
    # 选队页也可能是任务起点，先加载后勤计划，再进入远征流程。
    $patch.E_CheckTimerExpired = @{ enabled = $true; next = @('MatrAndroidBattleExpeditionStart') }
    $patch.E_AllTeamsBusy = @{ action = @{ type = 'DoNothing' }; next = @('E_TimerStart') }
    $patch.E_TimerStart = @{ next = @('MatrAndroidBattleCloseExpedition') }
    $patch.MatrAndroidBattleCloseExpedition = @{ anchor = @{ Hub = $battleHub }; next = @($battle.route) }
    $patch.E_ClickBackToHome = @{ next = @('Expedition') }

    $fragment | ConvertTo-Json -Depth 80 | Set-Content -LiteralPath $path -Encoding utf8NoBOM
}

& python -X utf8 (Join-Path $PSScriptRoot 'generate_tasks.py') --validate $tasksPath.FullName
if ($LASTEXITCODE -ne 0) { throw '安卓任务选项引用检查失败。' }
if ($ResourcesOnly) {
    Write-Output $piRoot
    return
}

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

# 发布包固定使用本机密钥，密钥位于被忽略的配置目录，不进入仓库版本控制。
$signingPasswordPath = Join-Path $repoRoot 'config/android/matr-debug.password'
if (!(Test-Path -LiteralPath $signingPasswordPath -PathType Leaf)) {
    throw '缺少 config/android/matr-debug.password，请恢复固定签名对应的密码文件。'
}
$androidSigningKeyAlias = 'matr-debug'
if ([string]::IsNullOrWhiteSpace($SigningKeyStorePath)) {
    $SigningKeyStorePath = Join-Path $repoRoot 'config/android/matr-debug.keystore'
}
$SigningKeyStorePath = [IO.Path]::GetFullPath($SigningKeyStorePath)
if (!(Test-Path -LiteralPath $SigningKeyStorePath)) {
    throw "固定 Android 签名密钥不存在：$SigningKeyStorePath。为避免更新时签名改变，请先恢复原固定密钥。"
}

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
$sdkPath = if ([string]::IsNullOrWhiteSpace($sdkPath)) { $null } else { (Resolve-Path -LiteralPath $sdkPath).Path }
if ([string]::IsNullOrWhiteSpace($sdkPath)) {
    throw '请设置 ANDROID_SDK_ROOT，或在 MaaFwApp local.properties 中配置 sdk.dir。'
}
$aaptPath = $null
$buildToolsRoot = Join-Path $sdkPath 'build-tools'
if (Test-Path -LiteralPath $buildToolsRoot -PathType Container) {
    foreach ($buildToolsPath in Get-ChildItem -LiteralPath $buildToolsRoot -Directory | Sort-Object Name -Descending) {
        $candidateAaptPath = Join-Path $buildToolsPath.FullName 'aapt.exe'
        if (Test-Path -LiteralPath $candidateAaptPath -PathType Leaf) {
            $aaptPath = $candidateAaptPath
            break
        }
    }
}
if ($null -eq $aaptPath) {
    throw "Android SDK 缺少 aapt.exe：$buildToolsRoot"
}
$resolvedVersionCodeStatePath = if ([string]::IsNullOrWhiteSpace($VersionCodeStatePath)) {
    Join-Path $repoRoot 'config/android/matr-android-version-code.txt'
} elseif ([IO.Path]::IsPathRooted($VersionCodeStatePath)) {
    $VersionCodeStatePath
} else {
    Join-Path $repoRoot $VersionCodeStatePath
}
$resolvedVersionCodeStatePath = [IO.Path]::GetFullPath($resolvedVersionCodeStatePath)
$androidBuildVersionCode = Resolve-AndroidBuildVersionCode `
    -RequestedVersionCode $VersionCode `
    -AaptPath $aaptPath `
    -DistPath (Join-Path $repoRoot 'dist') `
    -StatePath $resolvedVersionCodeStatePath
Write-Output "Android versionCode：$androidBuildVersionCode"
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
    # .NET 10 需要在还原阶段进入发布上下文，才能解析 NativeAOT 运行时包。
    # Windows 构建机使用随包提供的宿主 ILCompiler 和 Android NDK 交叉生成目标文件；
    # 新版 SDK 默认关闭这条路径，因此显式启用，仍由下面的 runtime 参数约束目标平台。
    dotnet restore (Join-Path $PSScriptRoot 'Agent/Agent.csproj') `
        --runtime linux-bionic-arm64 `
        --configfile (Join-Path $PSScriptRoot 'NuGet.Config') `
        -p:NuGetAudit=false `
        -p:PublishAot=true `
        -p:PublishAotUsingRuntimePack=true `
        -p:_IsPublishing=true `
        -p:DisableUnsupportedError=true `
        "-p:BaseIntermediateOutputPath=$agentIntermediate/" `
        "-p:BaseOutputPath=$agentBuildOutput/"
    if ($LASTEXITCODE -ne 0) { throw 'C# Android NativeAOT 依赖还原失败。' }

    dotnet publish (Join-Path $PSScriptRoot 'Agent/Agent.csproj') `
        --configuration Release `
        --runtime linux-bionic-arm64 `
        --self-contained true `
        --output (Join-Path $buildRoot 'agent-publish') `
        -p:PublishAot=true `
        -p:PublishAotUsingRuntimePack=true `
        -p:DisableUnsupportedError=true `
        "-p:BaseIntermediateOutputPath=$agentIntermediate/" `
        "-p:BaseOutputPath=$agentBuildOutput/" `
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
inference: onnx
app:
  id: matrandroid
  label: MATR
update:
  mirrorchyanRid: "$mirrorChyanRid"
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
$originalAndroidUserHome = $env:ANDROID_USER_HOME
$env:ANDROID_USER_HOME = Join-Path $buildRoot 'android-user-home'
New-Item -ItemType Directory -Force -Path $env:ANDROID_USER_HOME | Out-Null
$gradleUserHomePath = $GradleUserHome
if ([string]::IsNullOrWhiteSpace($gradleUserHomePath)) {
    $bundledGradleHome = Join-Path $repoRoot 'temp/android-csharp-probe/toolchain/gradle-home'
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
$localPropertiesPath = Join-Path $upstreamPath 'local.properties'
$localPropertiesOriginal = $null
if (Test-Path -LiteralPath $localPropertiesPath) {
    $localPropertiesOriginal = Get-Content -Raw -LiteralPath $localPropertiesPath
}
$localPropertiesForBuild = if ($null -eq $localPropertiesOriginal) { '' } else { $localPropertiesOriginal }
$localPropertiesForBuild = [regex]::Replace($localPropertiesForBuild, '(?m)^pi\.profile=.*(?:\r?\n|$)', '')
$localPropertiesForBuild = [regex]::Replace(
    $localPropertiesForBuild,
    '(?m)^build\.(?:debugAbi|releaseAbi)=.*(?:\r?\n|$)',
    ''
)
# MATR 只提供 ARM64 Agent 与原生库，发布包必须是单 ABI，
# 否则客户端会把自己识别为 universal，更新时无法匹配 android/arm64 渠道。
if ($localPropertiesForBuild.Length -gt 0 -and !$localPropertiesForBuild.EndsWith("`n")) {
    $localPropertiesForBuild += "`n"
}
$localPropertiesForBuild += "build.debugAbi=arm64-v8a`n"
$localPropertiesForBuild += "build.releaseAbi=arm64-v8a`n"
[IO.File]::WriteAllText($localPropertiesPath, $localPropertiesForBuild, [Text.UTF8Encoding]::new($false))
Push-Location $upstreamPath
try {
    $gradleArguments = @(
        '--no-daemon', '--init-script', (Join-Path $PSScriptRoot 'build-profile.init.gradle'),
        '-Pkotlin.compiler.execution.strategy=in-process',
        "-Pmatr.appVersion=$($pinned.maafwapp_version)",
        "-Pmatr.packageVersion=$packageVersion",
        "-Pmatr.resourceVersion=$($interface.version)",
        "-Pmatr.iconRes=$(Join-Path $androidResources 'branding')",
        "-Pmatr.versionCode=$androidBuildVersionCode",
        "-Pmatr.signingStoreFile=$($SigningKeyStorePath.Replace('\', '/'))",
        "-Pmatr.signingPasswordFile=$signingPasswordPath",
        "-Pmatr.signingKeyAlias=$androidSigningKeyAlias",
        "-Ppi.profile=$profilePath",
        ':app:assembleRelease'
    )
    if ($GradleOffline) { $gradleArguments += '--offline' }
    & $gradleCommand @gradleArguments
    if ($LASTEXITCODE -ne 0) { throw 'MaaFwApp ARM64 APK 构建失败。' }
} finally {
    Pop-Location
    Remove-Item Env:PI_PROFILE -ErrorAction SilentlyContinue
    $env:JAVA_HOME = $originalJavaHome
    $env:ANDROID_USER_HOME = $originalAndroidUserHome
    $env:GRADLE_USER_HOME = $originalGradleUserHome
    if ($null -ne $localPropertiesOriginal) {
        [IO.File]::WriteAllText($localPropertiesPath, $localPropertiesOriginal, [Text.UTF8Encoding]::new($false))
    } else {
        Remove-Item -LiteralPath $localPropertiesPath -ErrorAction SilentlyContinue
    }
}

$builtApk = Join-Path $upstreamPath 'app/build/outputs/apk/release/app-release.apk'
if (!(Test-Path -LiteralPath $builtApk)) { throw 'MaaFwApp 未生成 release APK。' }

# MATR 发布包必须保持旧 applicationId，否则已安装用户无法覆盖升级；
# 用 aapt 独立核对，避免只依赖 init 脚本。
$packageBadgingLines = @(& $aaptPath dump badging $builtApk 2>$null)
if ($LASTEXITCODE -ne 0) { throw 'aapt 无法读取生成的 APK 信息。' }
$packageBadging = $packageBadgingLines | Where-Object { $_ -match '^package:' } | Select-Object -First 1
if ([string]$packageBadging -notmatch "name='com\.aliothmoon\.maafw\.matrandroid'") {
    throw "MATR APK 包名错误，必须为 com.aliothmoon.maafw.matrandroid：$packageBadging"
}

# 构建后再次检查 Agent 描述文件，防止旧版 YAML 解析把 {nativeLibs} 变成空字符串。
Add-Type -AssemblyName System.IO.Compression
$apkArchive = [IO.Compression.ZipFile]::OpenRead($builtApk)
try {
    $nativeAbis = @(
        $apkArchive.Entries |
            Where-Object FullName -Match '^lib/[^/]+/' |
            ForEach-Object { ($_.FullName -split '/')[1] } |
            Sort-Object -Unique
    )
    if ($nativeAbis.Count -ne 1 -or $nativeAbis[0] -ne 'arm64-v8a') {
        throw "MATR APK 必须只包含 arm64-v8a 原生库，实际为：$($nativeAbis -join ', ')"
    }
    $descriptorEntry = $apkArchive.GetEntry('assets/agent/agent-runtime.json')
    if ($null -eq $descriptorEntry) {
        throw 'APK 缺少 Agent 运行时描述文件。'
    }
    $descriptorReader = [IO.StreamReader]::new($descriptorEntry.Open())
    try {
        $descriptor = $descriptorReader.ReadToEnd() | ConvertFrom-Json
    } finally {
        $descriptorReader.Dispose()
    }
    $runtime = @($descriptor.runtimes) | Where-Object { $_.name -eq 'MATR C#' } | Select-Object -First 1
    if ($null -eq $runtime -or $runtime.env.LD_LIBRARY_PATH -ne '{nativeLibs}') {
        throw 'APK 的 Agent LD_LIBRARY_PATH 配置错误，必须为 {nativeLibs}。'
    }
} finally {
    $apkArchive.Dispose()
}

if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path $repoRoot "dist/MATR-Android-$androidBuildVersionCode-arm64-release.apk"
}
if ($isBundledHost) {
    & python -X utf8 (Join-Path $PSScriptRoot 'verify_host.py') $upstreamPath
    if ($LASTEXITCODE -ne 0) { throw '构建后仓内 MaaFwApp 源码校验失败。' }
}
$resolvedOutput = [IO.Path]::GetFullPath($OutputPath)
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $resolvedOutput) | Out-Null
Copy-Item -LiteralPath $builtApk -Destination $resolvedOutput -Force
Save-AndroidVersionCodeState -StatePath $resolvedVersionCodeStatePath -VersionCode $androidBuildVersionCode

"APK：$resolvedOutput"
Get-FileHash -LiteralPath $resolvedOutput -Algorithm SHA256

