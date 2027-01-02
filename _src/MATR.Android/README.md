# MATR 安卓端

安卓宿主在 [MaaFwApp](../MaaFwApp/) 中维护。安卓业务资源位于 assets/resource/android/，本目录维护 C# NativeAOT Agent、宿主基线及构建配方。

## 版本来源

- MATR 资源版本取自 `assets/interface.json` 的 `version`。打包时写入安卓资源入口和「关于」的 MATR 版本，安卓模板无需单独维护版本号。
- 「关于」中的 MaaFwApp 版本使用 `upstream.json` 中的 `maafwapp_version`。升级固定提交时，在带完整标签历史的上游仓库运行 `git describe --tags --always <提交号>`，按上游 `GitVersion.kt` 计算并同步该字段。当前提交对应 `v0.4.2`。
- Android 包的 `versionName` 与 MATR 资源版本保持一致。日常构建使用源码 `assets/interface.json` 中的版本；正式发布通过 `-Version` 传入 tag，资源版本和 `versionName` 都写为该 tag。
- MaaFramework 版本由上游读取实际运行库版本。发布包的 `versionCode` 以构建时间为基准并严格递增，用于覆盖安装和资源重新解包。
- 安卓端与桌面端共用 `MATR` RID。`assets/resource/android/interface.json` 写入 `mirrorchyan_rid` 和 GitHub 仓库地址，生成 profile 时再把该 rid 固定写入 `update.mirrorchyanRid`，避免资源接口尚未加载时无法检查更新。

## 任务与设置

常驻作战、活动综合和刷花回气在完成一圈时由 MATR Agent 通过 Focus 日志显示当前轮次，例如「[百鬼迎击] 完成一圈（1/99）」。轮次取当前任务的命中次数，总数取对应的 max_hit。无法读取时保留原提示。其他仅写文件的提示不在界面显示。

维护入口为 `assets/resource/android/interface.json`，任务片段放在同目录的 `tasks/`，安卓专属流程放在 `pipeline/`。构建时仅复制入口导入的任务片段，再与共享资源、桌面任务选项组装。日课和自定编队均作为独立任务进入安卓包。

- 一键日课按运行配置保存进度，北京时间 05:00 重置。启用合成、刀解或锻刀前请核对许可名单和公式。
- 自定编队在任务内添加、编辑、勾选和排序预设。每个预设可选目标部队、游戏记录位、召回和卸装，可搜索配置六个位置的刀剑、刀装、马匹和宝物。按勾选顺序从上到下执行，预设随任务项保存。常驻作战与活动综合也可在「选择部队」上方开启「首次出阵前执行自定编队」，默认关闭。开启后在该作战任务内编辑并勾选预设，首次到达选队页且处理完后勤后按顺序执行。确认最后一份完成后返回原任务选队，后续周回跳过。中断时重新执行未完成的整组。
- 唤醒本丸读取任务设置中的客户端类型，默认官服。
- 常驻作战默认重复 3 次，可开启同步后勤。出阵部队应设为休息。
- 活动综合先设置「重复次数」（默认 1），再手动选择七种活动之一。正常完成一轮后继续，触发提前停止条件时直接结束。
- 刀解清仓与桌面端一致，默认关闭「仅刀解许可名单内刀剑」。关闭时会按刀种全选，运行前请锁定要保留的刀剑。
- 习合搓糖可开启「仅习合许可名单内刀剑」，读取刀解/合成/习合许可名单。默认关闭，名单外上锁刀剑需另行开启对应选项。
- 刷花回气复用桌面筛选、排序与选刀动作。重复次数按恢复至 100 并卸装的刃数计算，默认 1 次。
- 本丸后勤读取「任务设置 → 后勤配置」下的远征、修刀、内番，并在任务自身提供“进入后勤倒计时等待后熄屏”开关。长期远征需提前将临时记录槽更名为「远征」。内番不联动本丸刀帐。
- 后勤倒计时开始与结束均输出到实时日志。等待成功后统一先记录 `[后勤计时] 倒计时结束`，再执行后续跳转；低耗等待随后另记 `[后勤计时] 已到归队时间，准备启动游戏`，即使后续 next 改写失败也不会丢失结束日志。
- 内番报告沿用公共 `IsInternalReport`，安卓端在同一次回调内完成模板复核、OCR、金色背景判断、聚合记录和一次关闭点击。增长、增长后满值、已满分别显示为 `+N`、`+N（MAX）`、`MAX`；读取失败显示“未识别”，不会记成无增长。
- 自动内番在安卓端不读取本丸刀帐，优先目标固定为空：筛选步骤保留全部刀种，选刀步骤跳过灰色不可用行并选择首位可用刀剑。内番服立绘识别日志在开始与结束动作之间按运行会话保存。

各运行配置共用任务设置。许可名单与掉落播报按刀种独立多选，名单从共享名册生成。掉落播报默认不勾选任何刀剑，选中后通过 MaaFramework 的界面日志显示。

「任务设置 → 运行设置」折叠时隐藏参数摘要，展开后允许自定义 `pre_delay`、`post_delay` 与 `rate_limit`，范围均为 0 至 60000 毫秒，默认值为 100、100、500。设置保存在应用配置中，重启 App 时会在 MaaFramework 加载资源前写入解包目录的 `resource/base/default_pipeline.json`；运行中保存不会立即生效。node 自己显式声明的字段仍保持最高优先级。

## 品牌图标

配方省略 `app.icon`，沿用 MaaFwApp 默认清单、普通和圆形自适应图标 XML 及启动画面。Gradle 从 `assets/resource/android/branding` 叠加纯白背景色和五档 WebP。各档保留上游普通和圆形图标的透明轮廓，独立前景按狐狸原比例居中，最高密度使用 432×432 画布，主体高度约 229 像素。通知小图标和进度游标沿用上游资源。APK 图标测试需要 Pillow。

## 构建 ARM64 安装包

固定签名默认使用 `config/android/matr-debug.keystore`。文件名保留历史命名，证书由 debug 与 release 构建类型共用，早期 debug 构建的正式包同样由它签名。将密钥库和密钥共用的密码以单行 UTF-8 无 BOM 文本保存在 `config/android/matr-debug.password`。两个文件均由本机保管，禁止提交。即使通过 `-SigningKeyStorePath` 指定其他密钥库，密码文件位置仍保持不变。

需要 .NET 10 NativeAOT Android 工具链、JDK 17、SDK、NDK 和固定签名。默认使用仓内宿主，构建前验证已登记定制。通知频道 run_focus_popup 已固化，只有外部对照源码仍使用旧的补丁流程。构建时按 upstream.json 部署并检查双架构原生库。

发布包使用 release 构建类型并启用 R8，由 `build-profile.init.gradle` 注入同一把固定密钥签名，applicationId 为 `com.aliothmoon.maafw.matrandroid`（release 不带 `.dev` 后缀）。早期 debug 构建的正式包用户可直接覆盖安装并保留配置；本地手动构建的 debug 包沿用上游 `.dev` 后缀，与发布包并存。R8 保留规则见上游 `app/proguard-rules.pro`，`assembleRelease` 结束时会自动运行 `verifyReleaseR8Keeps`。

```powershell
pwsh _src/MATR.Android/build.ps1 -AllowMaaFwAppSourceChanges -SigningKeyStorePath config/android/matr-debug.keystore -JavaHome <JDK目录>
```

默认 APK 输出到仓库的 `dist/MATR-Android-<构建号>-arm64-release.apk`；使用 `-OutputPath` 可显式指定位置。正式版本用 `-Version vX.Y.Z` 把目标版本同时写入资源接口和 Android `versionName`。未传入 `-VersionCode` 时，构建脚本会综合本地版本记录、`dist/` 中已有 APK 和当前 UTC 时间戳，自动生成严格递增的版本号，并在构建成功后写入 `config/android/matr-android-version-code.txt`。中间资源、Agent 发布文件和构建配方留在 `temp/android-build/<构建标识>/`。完整目录约定见 [贡献指南](../../docs/CONTRIBUTING.md#项目文件放置规范)。

源码检出须位于固定提交；源码归档需在根目录放置 `.matr-upstream-commit`，内容为 `upstream.json` 中的提交号。构建时会把共享 `assets/resource/base` 复制到忽略的 `temp/android-build/`，本目录不维护共享资源副本。自定义 C# Agent 以 `linux-bionic-arm64` NativeAOT 编译，并由 MaaFwApp 配方放进 ARM64 APK。

构建脚本会让临时 `local.properties` 同时带上 `build.debugAbi=arm64-v8a` 与 `build.releaseAbi=arm64-v8a`，构建后恢复原文件；配方显式指定 `inference: onnx`，与仓库内 OCR 模型一致。APK 因此只包含 ARM64 原生库，包内 `MAFW_PACKAGE_ABI` 为 `arm64-v8a`；Mirror酱检查更新时携带 `arch=arm64`，GitHub 更新源按 `arm64` 资产标记选择 APK。应用启动器名称固定为 `MATR`。

仅检查资源组装时可传入 `-ResourcesOnly`，返回临时 PI 目录。完整打包后执行 `python _src/MATR.Android/Tests/test_android_bundle.py <APK路径> [预期版本]` 检查包内任务、更新元数据、配置和名单。正式发布工作流以固定签名构建 APK，并独立执行 `aapt dump badging`、`apksigner verify --print-certs` 和上述包内容检查；输出附件名为 `MATR-vX.Y.Z-android-arm64.apk`。运行 `python _src/MATR.Android/Tests/test_sortie_repeat.py` 可在 Windows 使用调试控制器验证常驻作战和刷花计数，不需要连接游戏。

GitHub 自动构建需要仓库 Actions secret `ANDROID_SIGNING_KEYSTORE_BASE64` 和 `ANDROID_SIGNING_PASSWORD`，分别保存现有固定密钥库的 Base64 内容和密码。工作流会还原为 `config/android/matr-debug.keystore` 与密码文件，缺失时直接失败，不生成新密钥。

## 公共任务与安卓差异

以 assets/interface.json 的任务选项顺序和定义为准。generate_tasks.py 按安卓入口的 import 生成构建目录内的任务片段，build.ps1 再补齐嵌套选项和运行参数，最后检查重复定义和缺失引用。只组装资源时使用 -ResourcesOnly。不要直接打包源片段。

刀解、习合、刷花、常驻作战和活动综合的顶层选项由公共入口生成。安卓片段保留显示名称、入口、运行覆盖和专用控件。次数、同步远征、活动选择的替换及暂不支持的选项见 RULES。后勤设置顺序来自 Expedition，刷新间隔放在远征开关下。客户端类型、包名和顶号结束开关继承公共默认值。日课使用共享选项和进度服务，编队从桌面编辑器提取候选项、识别词和目标参数。

运行 python -B _src/MATR.Android/Tests/test_generate_tasks.py 检查改序、默认值和引用错误。新增平台能力时还需核对实际回调和打包结果。

## 安卓选项控件

普通单选在主界面使用底部选择面板，在悬浮窗内就地展开。短选项使用分段按钮。远征目的地、马匹和刀装固定为普通列表。编队只给刀剑开启搜索，长按预设左侧手柄可拖动排序。其它单选需要搜索时在公共选项声明 is_searchable。

许可名单、掉落播报和战术强化目标刀剑分开保存。名单可按刀种、名称或已选状态筛选，全选和清空只影响当前结果，确认后写回。战术强化沿用原 swords 数组字符串，catalog 仅提供候选。地下城可直接输入层数，固定位置默认关闭，开启后显示九宫格，关闭后保留坐标，换队顺序按九位编码逐位编辑。日期使用 yyyy-MM-dd。

一键日课的日常、月常、主线与活动奖励在界面层合并为一组 `MaaChoiceChip` 多选按钮，外观与首页更新源、更新渠道按钮一致：选中为浅蓝底与主色描边，未选中为透明底与灰色描边，点击即可独立切换并写回原有字段。领取邮件的六种邮件类别使用同款多选按钮，主界面与悬浮窗保持同一组件。

## 宿主定制清单

上游版本和提交见 upstream.json，保留仓内宿主的 LICENSE 和声明。升级时从新固定提交重新导出原始文件，单独更新 host-baseline.json，再逐项复核以下定制。发布时一并核对对应源码及构建说明。

- MatrOptions.kt、OptionEditor.kt、InputFieldKeyboard.kt 和 OverlayOptionEditor.kt 共用紧凑选项布局与数字输入；日课奖励在显示层合并为 `MaaChoiceChip` 多选按钮，邮件类别使用同款按钮。PiParser.kt、ProjectDefinition.kt、ConfigurationResolver.kt、Resolved.kt 传递单选搜索标识。升级时核对嵌套选项、奖励分组、名单分组、锁定态和取消操作。
- PiInstallCoordinator.kt 与 RuntimeTimingDefaults.kt 在进程启动、PI 就绪后把“运行设置”写入私有资源副本的 `default_pipeline.json`；ProjectModule.kt 注入用户配置存储，并与上游的 `PiUnpackDiagnostics` 并存。升级时核对启动顺序、原子写入和重启生效语义。
- OverlayOptionEditor.kt 引导用户在主界面编辑预设，避免悬浮窗直接显示内部数据。
- OptionEditor.kt、FormationEditor.kt、FormationPreset.kt 和 RunPlanBuilder.kt 负责独立编队的预设编辑、校验和顺序展开。首次编队由 FormationPreset.kt 生成作战快照，TaskActions.cs 根据选队页确认推进。RunPlanBuilder.kt 同时注入日课运行配置标识，MaaFrameworkRunnerPort.kt 提供持久化目录。核对重启、切换配置和多预设排序。
- RunForegroundService.kt 使用高重要性通知频道。覆盖安装后确认项目消息能弹出。
- DriverClass.java、AppWatchdog.kt 在等待期间允许手动游玩，自动化重启游戏后恢复虚拟屏监控。检查等待期间不抢回主屏。
- MaaFwApp.kt、RunnerModule.kt、ScheduleModule.kt、MaaFrameworkRunnerPort.kt、WakeUnlockEngine.kt、WakeUnlockAgentBridge.kt 连接 Agent/WakeUnlockBridge.cs。检查息屏、唤醒、停止清理以及解锁失败时不继续输入。
- FocusMessage.kt、RunLog.kt、RunLogComposer.kt 和 RunLogRecorder.kt 支持回调焦点条目的可选 `file_content`：实时日志、提示和通知显示 `content`，会话文件只在同一条记录中写入 `file_content`。内番结果因此实时显示 `[内番结果]`，落盘保留 `[后勤] 内番结果`，不会重复生成业务记录。显式 file 渠道不参与界面去重；上游 0.4.2 新增的允许重复 focus 前缀仍然保留。
- SmtpProvider.kt 的 `logStyle` 把 `SpecialFocus` 与 `Focus` 一样映射为 `log-focus` 邮件日志配色，匹配 `RunLogKind` 的定制枚举项。
- MaaFrameworkRunnerPortTest.kt 在构造运行器时注入 relaxed 的 `WakeUnlockAgentBridge`，与新增的构造参数保持一致。升级时如果上游调整测试辅助函数，需要保留这行注入。
- 发布包使用 release 构建类型（开启 R8）。`build-profile.init.gradle` 将固定密钥同时注入 release 与 debug，`build.ps1` 调用 `assembleRelease` 并用 aapt 核对包名为 `com.aliothmoon.maafw.matrandroid`。新增自定义类仍在 `app/proguard-rules.pro` 的 `com.aliothmoon.maafw.**` 通配保留规则内，升级时核对序列化、枚举与 native 入口的保留规则。

从仓库根目录运行 python _src/MATR.Android/verify_host.py _src/MaaFwApp。host-baseline.json 只记录固定提交原始文件的 SHA256。日常修改先核对差异，将确认过的相对路径与小写 SHA256 写入 host-changes.json，新增同理，删除用 null，恢复上游时移除对应条目。摘要按原始字节计算，仓内宿主关闭 Git 换行转换。不要把密钥、本机配置或缓存登记为定制。使用外部 Git 对照源码时显式指定 -MaaFwAppPath，仍需固定提交。

### 安卓选项与主题

主界面和悬浮窗统一使用 16 sp 顶层标签、14 sp 下级标签。说明问号紧跟标题，当前值和箭头共用圆角底框。全局设置单项直接显示，多项保留折叠。客户端选用官服或其他客户端，后者展开包名输入框。悬浮面板和悬浮球跟随应用的主题模式，默认深色主题采用浅蓝底和深色选中文字。

全局设置中无独立卡片的选项使用纵向容器包裹主控件与下级选项，避免搜索定位容器将两者叠放。

编队编辑器使用统一开关，六个位置分卡显示，展开位置以主题色标记。新增编队预设按钮占整行。单字段输入保留一处标题，多字段保留字段名。掉落播报开启后在同一行选择名单。

编队列表只显示预设名称。需要记录位时紧跟目标部队显示。每个位置先选择刀剑，再并排选择马匹和宝物，最后一行配置三个刀装。

### 运行日志

安卓在消息替换完成后去掉开头的 `special:`，将特殊消息以 `SpecialFocus` 类型写入会话记录，在实时和历史日志中使用主题色。显式 `file` 渠道写入会话文件，未同时指定 `log` 时不进入实时日志、屏保和进度状态。混合渠道共用一条会话记录，独立的提示和通知仍按配置投递。周回完成消息继续由 Agent 汇报实际轮次。

`file_content` 只替换该条会话记录的正文，不改变界面文本、屏保状态或通知内容。未提供该字段时仍按原行为把界面正文写入会话文件。

### 本丸页面

仓库趋势图默认显示最近一次有效记录。点选后在图下并排显示时间和数值，再点另一处按时间顺序比较两次记录，显示间隔、变化和平均速率。满一天按天计算，否则按小时计算。第三次点选重新选择起点。

HonmaruScreen 使用仓库和工作记录分段切换。工作记录按周一至周日等宽排列，有记录的日期下方显示圆点。点击日期进入日报，顶部单行显示年月、翻月箭头、今天、日和月。两种模式均按月翻页，目标月份没有同一天时选择月末。月报按年展示十二个月，点击月份查看对应月报。活跃天数只在月报汇总显示。RunSessionLog 在任务结果或会话结束标记落盘后通知工作记录自动刷新。
分段选中项、选中日期和记录圆点跟随主题色。「今天」按北京时间 05:00 日切，直接打开当前游戏日的日报。
工作记录的日报和月报按已结束任务汇总内番结果。侦察、生存、打击、防御、机动、冲力按正增长标记次数统计，增长后达到上限也计入。有结果但没有正增长时显示「内番结果：无增长」，没有结果时隐藏。

工作记录仅展示已结束任务的日报和月报汇总。手动停止时以会话结束时间结算最后一个任务，仅按完成标记计圈。任务分类按名称合并次数、时长和圈数，资源按任务来源合计，刀剑按刀种和名称汇总，后勤展示远征地图、修刀和内番增长。资源点读取沿用已有识别区域，未选中播报的刀剑只写会话日志，历史缺失的收获不补算。仓库草稿和正式数据使用 NativeAOT 源生成序列化。

仓库页由 WarehouseScreen.kt 展示七项核心资源和折线图。四种材料只显示图标和数量，图标不可用时回退到名称。委托符、加速符和小判各自使用独立数轴。时间范围以最近一次记录为终点，点击图表查看最近采样值，并可在详情行末尾删除已选记录点。仅有一次记录时显示数据点，不推算趋势。其他物品仍由更新数据任务保存。安卓本丸仓库图表支持七种资源独立删除历史点。按原始位置、记录时间和数值核对后只移除选中资源，快照为空时才移除该快照，保留当前库存。四种资材仅在每组首行显示彩色名称，第二行时间与首行对齐。委托符、加速符和小判仅在图表标题显示名称，双点按资源分组显示变化量与平均速率。
