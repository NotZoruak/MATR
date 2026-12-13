param(
    [Parameter(Mandatory)][string]$MaaFwAppPath,
    [string]$NuGetPackagesPath,
    [string]$JavaHome,
    [string]$GradleUserHome,
    [string]$GradleExecutable,
    [switch]$GradleOffline,
    [string]$OutputPath
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$pinned = Get-Content -Raw (Join-Path $PSScriptRoot 'upstream.json') | ConvertFrom-Json
$upstreamPath = (Resolve-Path -LiteralPath $MaaFwAppPath).Path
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

# 外壳保持固定上游源码，构建配方不得向其注入源码补丁。
if (Test-Path -LiteralPath $gitDirectory) {
    $sourceChanges = @(git -C $upstreamPath diff --name-only HEAD -- app/src build-logic)
    if ($LASTEXITCODE -ne 0) { throw '无法检查 MaaFwApp 上游源码。' }
    $sourceAdditions = @(git -C $upstreamPath ls-files --others --exclude-standard -- app/src build-logic)
    if ($LASTEXITCODE -ne 0) { throw '无法检查 MaaFwApp 新增源码。' }
    if ($sourceChanges.Count -gt 0 -or $sourceAdditions.Count -gt 0) {
        throw 'MaaFwApp 外壳源码必须保持上游原样；请先处理 app/src 或 build-logic 下的改动。'
    }
}

# 每次测试包使用独立版本，确保覆盖安装时重新解包资源，也便于从日志核对安装结果。
$androidBuildVersionCode = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
$buildRoot = Join-Path $repoRoot (Join-Path 'temp/android-build' ([guid]::NewGuid().ToString('N')))
$piRoot = Join-Path $buildRoot 'pi'
$agentOutput = Join-Path $buildRoot 'agent/arm64-v8a/jniLibs'
New-Item -ItemType Directory -Force -Path $piRoot, $agentOutput | Out-Null

Copy-Item -Path (Join-Path $PSScriptRoot 'resources/*') -Destination $piRoot -Recurse -Force
$sharedResourcePath = Join-Path $piRoot 'resource/base'
New-Item -ItemType Directory -Force -Path $sharedResourcePath | Out-Null
Copy-Item -Path (Join-Path $repoRoot 'assets/resource/base/*') -Destination $sharedResourcePath -Recurse -Force

# 安卓 Agent 不依赖桌面端日志回调；把日志和任务结束动作转换为 MaaFW 原生动作，避免运行到日课、刀解等公共流程时寻找桌面回调。
foreach ($pipelinePath in Get-ChildItem -LiteralPath (Join-Path $sharedResourcePath 'pipeline') -Filter '*.json') {
    $pipeline = Get-Content -Raw -LiteralPath $pipelinePath.FullName | ConvertFrom-Json -AsHashtable
    if ($pipelinePath.Name -eq 'Sortie.json') {
        foreach ($quietNode in @('S_SortieSuccess', 'S_IsMarchingGone')) {
            $pipeline[$quietNode].Remove('focus')
        }
    }
    if ($pipelinePath.Name -eq 'Expedition.json') {
        $pipeline.E_IsTeamStatusPanel.Remove('focus')
    }
    foreach ($entry in $pipeline.GetEnumerator()) {
        if ($entry.Value -isnot [System.Collections.IDictionary]) { continue }
        $action = $entry.Value.action
        if ($action -isnot [System.Collections.IDictionary]) { continue }
        switch ($action.custom_action) {
            'CompleteCurrentTaskAction' {
                $entry.Value.action = @{ type = 'StopTask' }
                $entry.Value.focus = @{ 'Node.Recognition.Succeeded' = $action.custom_action_param.reason }
            }
            'ResourcePointLogAction' {
                $entry.Value.action = @{ type = 'DoNothing' }
            }
            'SwordDropLogAction' {
                $entry.Value.action = @{ type = 'Click'; param = @{ target = $action.custom_action_param.click } }
            }
        }
    }
    $pipeline | ConvertTo-Json -Depth 80 | Set-Content -LiteralPath $pipelinePath.FullName -Encoding utf8NoBOM
}

$globalSettingsPath = Join-Path $piRoot 'tasks/global-settings.json'
$globalSettings = Get-Content -Raw $globalSettingsPath | ConvertFrom-Json -AsHashtable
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

$dropOption = $globalSettings.option['刀剑掉落播报'].cases | Where-Object name -eq 'Yes'
foreach ($type in $swordTypes) {
    if ($swordsByType[$type].Count -eq 0) { continue }
    $optionName = "掉落播报：$type"
    $dropOption.option += $optionName
    $globalSettings.option[$optionName] = [ordered]@{
        type = 'checkbox'
        label = $type
        cases = @(
            foreach ($name in $swordsByType[$type]) {
                [ordered]@{
                    name = $name
                    pipeline_override = @{
                        MatrAndroidSettings = @{ attach = @{ "drop_sword:$name" = $true } }
                    }
                }
            }
        )
    }
}

$defaultAllowList = @(Get-Content -Raw (Join-Path $sharedResourcePath 'SwordAllowListDefaults.json') | ConvertFrom-Json)
if ($defaultAllowList.Count -eq 0 -or @($defaultAllowList | Where-Object { !$seenNames.Contains($_) }).Count -gt 0) {
    throw '默认刀剑许可名单为空或含有刀剑名册中不存在的刀名。'
}
$wakePipelinePath = Join-Path $sharedResourcePath 'pipeline/MatrAndroidWakeHome.json'
$wakePipeline = Get-Content -Raw (Join-Path $PSScriptRoot 'resources/resource/base/pipeline/MatrAndroidWakeHome.json') |
    ConvertFrom-Json -AsHashtable
$wakePipeline.MatrAndroidSettings.attach = @{ allowed_swords = $defaultAllowList }
$wakePipeline | ConvertTo-Json -Depth 30 | Set-Content -LiteralPath $wakePipelinePath -Encoding utf8NoBOM

# 复用桌面任务声明中的选项与覆盖数据，由安卓任务片段决定开放哪些选项。
$desktopInterface = Get-Content -Raw -LiteralPath (Join-Path $repoRoot 'assets/interface.json') | ConvertFrom-Json -AsHashtable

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
        if ($inputFields.ContainsKey($suffix)) {
            $fieldInput = $definition.inputs[0]
            $fieldInput.pipeline_type = if ($suffix -in @('目标总PT', '活动持续天数')) { 'int' } else { 'string' }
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

$dailyTaskPath = Join-Path $piRoot 'tasks/daily-task.json'
$dailyTasks = Get-Content -Raw -LiteralPath $dailyTaskPath | ConvertFrom-Json -AsHashtable
$pendingOptions = [Collections.Generic.Queue[string]]::new()
foreach ($name in $dailyTasks.task[0].option) { $pendingOptions.Enqueue($name) }
while ($pendingOptions.Count -gt 0) {
    $optionName = $pendingOptions.Dequeue()
    if ($dailyTasks.option.Contains($optionName)) { continue }
    $definition = $desktopInterface.option[$optionName]
    if (!$definition) { throw "桌面任务缺少选项：$optionName" }
    $definition = Convert-AndroidOptionDefinition $definition $true
    $dailyTasks.option[$optionName] = $definition
    foreach ($case in @($definition.cases)) {
        if ($case.option) {
            foreach ($nestedOption in $case.option) { $pendingOptions.Enqueue($nestedOption) }
        }
    }
}
$dailyTasks.option['DT_收取奖励'].default_case = @('领取奖励')
$dailyTasks.option['DT_邮件类别'].min_count = 1
# 远征识别与派遣流程共用，独立任务额外进入智能等待。
$logisticsPath = Join-Path $piRoot 'tasks/logistics.json'
$logistics = Get-Content -Raw -LiteralPath $logisticsPath | ConvertFrom-Json -AsHashtable
$logisticsTask = $logistics.task[0]
$desktopLogistics = $desktopInterface.task | Where-Object entry -eq 'Expedition'
$syncLogisticsOverrides = [ordered]@{}
$syncEnabled = $dailyTasks.option['安卓日课同步远征'].cases | Where-Object name -eq 'Yes'
foreach ($nodeName in $logisticsTask.pipeline_override.Keys) {
    if ($nodeName -ne 'Expedition') {
        $syncLogisticsOverrides[$nodeName] = $logisticsTask.pipeline_override[$nodeName]
        if (!$dailyTasks.task[0].pipeline_override.Contains($nodeName)) {
            $syncEnabled.pipeline_override[$nodeName] = $syncLogisticsOverrides[$nodeName]
        }
    }
}
$syncLogisticsOverrides.E_LogDispatch = @{
    action = @{
        type = 'Custom'
        custom_action = 'ExpeditionBatchAction'
        custom_action_param = @{ stage = 'complete' }
    }
}
$syncEnabled.pipeline_override.E_LogDispatch = $syncLogisticsOverrides.E_LogDispatch
$dailyTasks | ConvertTo-Json -Depth 80 | Set-Content -LiteralPath $dailyTaskPath -Encoding utf8NoBOM
foreach ($nodeName in $desktopLogistics.pipeline_override.Keys) {
    $logisticsTask.pipeline_override[$nodeName] = $desktopLogistics.pipeline_override[$nodeName]
}
$logistics.option = [ordered]@{}
$globalExpeditionOptionNames = @('部队一', '部队二', '部队三', '部队四', '部队五', 'RefreshInterval', '长期远征计划')
$pendingOptions = [Collections.Generic.Queue[string]]::new()
foreach ($name in $logisticsTask.option) { $pendingOptions.Enqueue($name) }
while ($pendingOptions.Count -gt 0) {
    $optionName = $pendingOptions.Dequeue()
    if ($logistics.option.Contains($optionName)) { continue }
    if ($optionName -in $globalExpeditionOptionNames) { continue }
    $definition = $desktopInterface.option[$optionName]
    if (!$definition) { throw "桌面后勤缺少选项：$optionName" }
    $definition = Convert-AndroidOptionDefinition $definition
    $logistics.option[$optionName] = $definition
    foreach ($case in @($definition.cases)) {
        if ($case.option) {
            foreach ($nestedOption in $case.option) { $pendingOptions.Enqueue($nestedOption) }
        }
    }
}
$logistics | ConvertTo-Json -Depth 80 | Set-Content -LiteralPath $logisticsPath -Encoding utf8NoBOM
$logisticsOptionNames = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($name in $logistics.option.Keys) { $logisticsOptionNames.Add($name) | Out-Null }

# 只把计划数据写入全局配置，派遣入口才会把数据应用到本次任务的 node。
$expeditionOptions = @($globalExpeditionOptionNames | Select-Object -Unique)
$globalSettings.global_option = @($globalSettings.global_option + $expeditionOptions | Select-Object -Unique)
$globalSettings.setting += @{
    name = 'matr_expedition_settings'
    label = '后勤设置'
    description = '本丸后勤和开启同步远征的任务共用。所有运行配置使用同一份后勤设置。'
    option = @($expeditionOptions | Select-Object -Unique)
}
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
                @{ name = $case.name; pipeline_override = @{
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
    label = '刷新间隔（秒）'
    inputs = @($refresh)
    pipeline_override = @{ MatrAndroidExpeditionPlan = @{ attach = @{ interval = '{seconds}' } } }
}
$pendingOptions = [Collections.Generic.Queue[string]]::new()
$pendingOptions.Enqueue('长期远征计划')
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
$globalSettings.setting[-1].option += @('内番')
$globalSettings.global_option = @($globalSettings.global_option + '内番' | Select-Object -Unique)
$naibanDefinition = $desktopInterface.option['内番']
if (!$naibanDefinition) { throw '桌面后勤缺少选项：内番' }
$naibanDefinition = Convert-AndroidOptionDefinition $naibanDefinition
$naibanYes = @($naibanDefinition.cases) | Where-Object name -eq 'Yes' | Select-Object -First 1
if (!$naibanYes) { throw '桌面后勤选项“内番”缺少开启分支。' }
$naibanYes.option = @('自动使用堆肥')
$globalSettings.option['内番'] = $naibanDefinition
$compostDefinition = $desktopInterface.option['自动使用堆肥']
if (!$compostDefinition) { throw '桌面后勤缺少选项：自动使用堆肥' }
$globalSettings.option['自动使用堆肥'] = Convert-AndroidOptionDefinition $compostDefinition
$globalSettings | ConvertTo-Json -Depth 80 | Set-Content -LiteralPath $globalSettingsPath -Encoding utf8NoBOM

# 作战与活动保留各自的出阵参数，只在本丸或一轮战斗结束后检查远征计时。
foreach ($battle in @(
    @{ file = 'sortie'; prefix = 'S'; route = 'S_NavigateToSortie'; sync = '安卓作战同步远征'; sources = @('Sortie') },
    @{ file = 'activity'; prefix = 'U'; route = 'U_NavigateToActivity'; sync = $null; sources = @('ActivityCommon', 'Underground', 'RegimentBattle', 'Hanapai', 'HyakkiEnhance', 'Hyakki', 'EdoCastle', 'TacticalTraining') },
    @{ file = 'new-mix'; prefix = 'NM'; sources = @('NewMix') },
    @{ file = 'flower-brush'; prefix = 'FB'; sources = @('FlowerBrush') }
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
        $activityCases = $fragment.option['安卓选择活动'].cases
        foreach ($activityCase in $activityCases) {
            $desktopTaskName = $activityTaskNames[$activityCase.name]
            $desktopTask = $desktopInterface.task | Where-Object name -eq $desktopTaskName | Select-Object -First 1
            if (!$desktopTask) { throw "桌面端缺少活动任务：$($activityCase.name)" }

            $activityCase.option = @($desktopTask.option)
            $activityCase.pipeline_override = [ordered]@{
                Activity = @{ next = @($desktopTask.entry) }
            }
            $goalOptionName = @($desktopTask.option | Where-Object { $_ -match '_目标PT$' }) | Select-Object -First 1
            if ($goalOptionName) {
                $activityCase.pipeline_override.MatrAndroidActivitySettings = @{
                    attach = @{ prefix = $goalOptionName -replace '目标PT$', '' }
                }
            }
            foreach ($name in $desktopTask.pipeline_override.Keys) {
                $activityCase.pipeline_override[$name] = $desktopTask.pipeline_override[$name]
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
        if ($battle.file -ne 'logistics' -and
            ($logisticsOptionNames.Contains($optionName) -or $optionName -in $globalExpeditionOptionNames)) { continue }
        $definition = $desktopInterface.option[$optionName]
        if (!$definition) { throw "桌面任务缺少作战选项：$optionName" }
        $definition = Convert-AndroidOptionDefinition $definition
        $fragment.option[$optionName] = $definition
        foreach ($case in @($definition.cases)) {
            if ($case.option) {
                foreach ($nestedOption in $case.option) { $pendingOptions.Enqueue($nestedOption) }
            }
        }
    }

    foreach ($source in $battle.sources) {
        $nodes = Get-Content -Raw -LiteralPath (Join-Path $sharedResourcePath "pipeline/$source.json") | ConvertFrom-Json -AsHashtable
        foreach ($entry in $nodes.GetEnumerator()) {
            $action = $entry.Value.action
            if ($action -isnot [System.Collections.IDictionary]) { continue }
            switch ($action.custom_action) {
                'CompleteCurrentTaskAction' {
                    $task.pipeline_override[$entry.Key] = @{
                        action = @{ type = 'StopTask' }
                        focus = @{ 'Node.Recognition.Succeeded' = $action.custom_action_param.reason }
                    }
                }
                'ResourcePointLogAction' {
                    $task.pipeline_override[$entry.Key] = @{ action = @{ type = 'DoNothing' } }
                }
                'SwordDropLogAction' {
                    $task.pipeline_override[$entry.Key] = @{ action = @{ type = 'Click'; param = @{ target = $action.custom_action_param.click } } }
                }
            }
        }
    }
    $task.pipeline_override.IsInternalReport = $syncLogisticsOverrides.IsInternalReport
    $task.pipeline_override.IsServerMaintenance = $syncLogisticsOverrides.IsServerMaintenance
    if ($battle.file -in @('activity', 'new-mix')) {
        if ($battle.file -eq 'activity') { Connect-AndroidActivityOptions $fragment }
        $fragment | ConvertTo-Json -Depth 80 | Set-Content -LiteralPath $path -Encoding utf8NoBOM
        continue
    }
    $battleHub = "$($battle.prefix)_DetectWhereAmI"
    $task.pipeline_override.E_AllTeamsBusy = @{ next = @($battleHub) }
    if (!$battle.sync) {
        $fragment | ConvertTo-Json -Depth 80 | Set-Content -LiteralPath $path -Encoding utf8NoBOM
        continue
    }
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
    $patch.E_AllTeamsBusy = @{ action = @{ type = 'DoNothing' }; next = @('E_TimerStart') }
    $patch.E_TimerStart = @{ next = @('MatrAndroidBattleCloseExpedition') }
    $patch.MatrAndroidBattleCloseExpedition = @{ anchor = @{ Hub = $battleHub }; next = @($battle.route) }
    $patch.E_ClickBackToHome = @{ next = @('Expedition') }

    if ($battle.prefix -eq 'U') {
        $sourceNodes = Get-Content -Raw -LiteralPath (Join-Path $sharedResourcePath 'pipeline/Underground.json') | ConvertFrom-Json -AsHashtable
        $return = $sourceNodes['U_ConfirmReturnHome']
        $return.next = @('U_CheckHomeBrightness')
        $patch.MatrAndroidActivityConfirmSyncReturn = $return
        $patch.E_CheckTimerExpired = @{ enabled = $true; next = @('U_GoHomeAfterRound') }
        $patch.U_GoHomeAfterRound = @{ enabled = $true; next = @('MatrAndroidActivityConfirmSyncReturn', 'U_GoHomeAfterRound') }
        foreach ($case in $fragment.option['U_层数选择'].cases) {
            $floor = $case.pipeline_override['U_SelectFloor']
            if (!$floor) { continue }
            $floor.action = @{
                type = 'Custom'
                custom_action = 'DungeonFloorSelectAction'
                custom_action_param = $floor.custom_action_param
            }
            $floor.Remove('custom_action_param')
            $floor.on_error = @('MatrAndroidActivityStopOnUnconfirmedFloor')
        }
        $task.pipeline_override.MatrAndroidActivityStopOnUnconfirmedFloor = @{
            action = @{ type = 'StopTask' }
            focus = @{ 'Node.Recognition.Succeeded' = '未确认地下城层数，停止出阵。' }
        }
    }
    $fragment | ConvertTo-Json -Depth 80 | Set-Content -LiteralPath $path -Encoding utf8NoBOM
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
$iconPath = (Resolve-Path (Join-Path $repoRoot 'assets/resource/logo/MATR.png')).Path.Replace('\', '/')
$brandingResPath = Join-Path $buildRoot 'branding-res'
# 通知使用独立资源编号；同时覆盖旧启动图标的全部限定版本，避免品牌包仍携带上游角色图。
$launcherXml = @'
<?xml version="1.0" encoding="utf-8"?>
<bitmap xmlns:android="http://schemas.android.com/apk/res/android"
    android:src="@mipmap/ic_profile_launcher"
    android:gravity="fill"
    android:filter="true" />
'@
foreach ($density in @('anydpi', 'mdpi', 'hdpi', 'xhdpi', 'xxhdpi', 'xxxhdpi')) {
    $directory = Join-Path $brandingResPath "mipmap-$density"
    New-Item -ItemType Directory -Force -Path $directory | Out-Null
    foreach ($name in @('ic_launcher', 'ic_launcher_round', 'ic_launcher_foreground')) {
        [IO.File]::WriteAllText((Join-Path $directory "$name.xml"), $launcherXml, [Text.UTF8Encoding]::new($false))
    }
}
$notificationDirectory = Join-Path $brandingResPath 'drawable'
New-Item -ItemType Directory -Force -Path $notificationDirectory | Out-Null
# 系统按透明度绘制通知小图标，用白色着色保留 MATR 图标的轮廓。
$notificationXml = @'
<?xml version="1.0" encoding="utf-8"?>
<bitmap xmlns:android="http://schemas.android.com/apk/res/android"
    android:src="@mipmap/ic_profile_launcher"
    android:tint="#FFFFFFFF"
    android:filter="true" />
'@
[IO.File]::WriteAllText((Join-Path $notificationDirectory 'ic_notification.xml'), $notificationXml, [Text.UTF8Encoding]::new($false))
$profilePath = Join-Path $buildRoot 'profile.yaml'
$profile = @"
assets: "$assetsPath"
app:
  id: matrandroid
  label: MATR 安卓测试
  icon: "$iconPath"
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
    $localPropertiesForBuild = [regex]::Replace($localPropertiesOriginal, '(?m)^pi\.profile=.*(?:\r?\n|$)', '')
    [IO.File]::WriteAllText($localPropertiesPath, $localPropertiesForBuild, [Text.UTF8Encoding]::new($false))
}
Push-Location $upstreamPath
try {
    $gradleArguments = @('--no-daemon', '--init-script', (Join-Path $PSScriptRoot 'build-profile.init.gradle'), '-Pkotlin.compiler.execution.strategy=in-process', "-Pmatr.versionCode=$androidBuildVersionCode", "-Pmatr.brandingRes=$brandingResPath", "-Ppi.profile=$profilePath", ':app:assembleDebug')
    if ($GradleOffline) { $gradleArguments += '--offline' }
    & $gradleCommand @gradleArguments
    if ($LASTEXITCODE -ne 0) { throw 'MaaFwApp ARM64 APK 构建失败。' }
} finally {
    Pop-Location
    Remove-Item Env:PI_PROFILE -ErrorAction SilentlyContinue
    $env:JAVA_HOME = $originalJavaHome
    $env:GRADLE_USER_HOME = $originalGradleUserHome
    if ($null -ne $localPropertiesOriginal) {
        [IO.File]::WriteAllText($localPropertiesPath, $localPropertiesOriginal, [Text.UTF8Encoding]::new($false))
    }
}

$builtApk = Join-Path $upstreamPath 'app/build/outputs/apk/debug/app-debug.apk'
if (!(Test-Path -LiteralPath $builtApk)) { throw 'MaaFwApp 未生成 debug APK。' }
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path $repoRoot "dist/MATR-Android-$androidBuildVersionCode-arm64-debug.apk"
}
$resolvedOutput = [IO.Path]::GetFullPath($OutputPath)
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $resolvedOutput) | Out-Null
Copy-Item -LiteralPath $builtApk -Destination $resolvedOutput -Force

"APK：$resolvedOutput"
Get-FileHash -LiteralPath $resolvedOutput -Algorithm SHA256

