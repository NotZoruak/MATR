# MFAAvalonia 定制层总览

2027-01-01 任务详情缓存与截图缓冲区释放。桌面队列在整轮等待和最终状态复核结束后，仅由当前闲置执行器清理最后一次提交的历史详情。不得在回调中、停止中或有后续提交时清理。保留每轮内的查询能力。文字日志仅在解析后含 {image} 时读取截图，命中预览不复制绘制图列表。局部图像、编码流和不再转交的识别详情按作用域释放。内存采样增加 GC 已提交量及 Windows 进程句柄数，不改变 GC 触发频率。安卓 Agent 的 MaaRecognitionDetail 仅持有托管字符串，原生缓冲区已在回调返回前释放，使用空 Dispose 兼容桌面共享动作。未命中时返回 null，共享代码须先判空再调用 IsHit。

2026-12-31 安卓本丸仓库图表支持七种资源独立删除历史点。按原始位置、记录时间和数值核对后只移除选中资源，快照为空时才移除该快照，保留当前库存。四种资材仅在每组首行显示彩色名称，第二行时间与首行对齐。委托符、加速符和小判仅在图表标题显示名称，双点按资源分组显示变化量与平均速率。

2026-12-31 常驻作战和活动综合的任务右键菜单提供「本圈完成后结束任务」。使用与运行菜单项同规格的 16 号常规线框停止图标。仅当前实例里被右键点击且正在运行的同一队列项可接受一次请求。当前圈成功后正常记入圈数，随后按停止任务的流程结束整个队列，跳过尚未执行的队列项。定时交接继续使用其原有的轮末停止队列逻辑。

2026-12-30 桌面 Maa.Framework 托管绑定使用 6.0.0，原生运行库继续使用 6.1.0-rc.1，沿用 Windows 四线程 CPU OCR 关闭自旋补丁。MuMu ADB 保留现有设备发现、截图降级及输入方式选择。Win32 旧配置中的 PostThreadMessage 名称和数值 16 按 PostMessage 读取，实例配置的缺省输入方式为 SendMessage。


2026-12-27 桌面自定编队的移除框外「刀剑」标签，刀剑选择框放在左列，与下方刀装框左对齐且等宽，右列留空，未选时显示「刀剑名」。五个装备框在选中「无」时以淡色显示部位和默认值，选中具体装备后显示原名。保留选刀搜索、两列三行布局、下拉选项与预设存储格式。刀名搜索弹窗使用主窗口覆盖层，避免中文输入法候选栏定位到窗口左上角。

工作记录日历工具栏与星期行之间复用报表的 1 DIP 主题分隔线。

2026-12-26 工作记录使用一键日课的北京时间 05:00 日切，按开始时间归属游戏日。日报和月报只汇总已结束的原始记录。保留列表多选、右键归档和原有详情。日报派遣按地图同行汇总，特殊情况只列任务失败。MFATask 在任务失败结束行之前通过同实例调度队列写入 [WorkFailure]，解析时按任务名匹配，保留无业务数据的失败任务。异常消息或框架状态及最近失败的 node 随存档及合并分段保存，旧记录缺失原因时显示未记录原因。

2026-12-26 日报和月报只汇总远征总次数和各地图次数，资源收获为空时保留空卡片。月报不汇总或展示特殊情况和任务失败原因，日报仍只列任务失败。月报标题后按日历活跃日期去重显示活跃天数。工作记录沿用北京时间五点日切，按原始启动时间统计运行次数，圈数按片段累加，兼容旧快照凌晨连续分段。旧快照的整段和逐圈片段均无启动时间时，按实例、任务名和入口分组，同起点且片段连续、总圈数一致、终点吻合时只汇总整段。手动停止允许最后一圈早于停止时间。仅在读取报表时去重，保留原始快照。日报和月报在资源收获与后勤记录之间显示与单条工作记录一致的刀剑掉落标题、刀种分组和刀名数量，复用已去重的结束记录和已有快照，无掉落时隐藏。

2026-12-26 仅选择 GitHub 下载源时显示并使用 HTTPS 中转。输入框位于 Token 下方，与 Token 同宽，仅支持手填，留空直连。中转不发送令牌，保留平台筛选和代理设置，要求有效的 SHA256。中转可同时修改文件和校验值，仅使用可信服务。

2026-12-26 仓库名称识别由 GameItemNames 提供内嵌词库，WarehouseScanDraftService 和 WarehouseScanItemsAction 在普通识别归一化后未命中时按需调用 only_rec。两路结果不同且均至少两字时，仅接受与两者编辑距离均不超过一的唯一标准名称。保留新道具原文，避免历史误识别干扰。

2026-12-20 刀装不足时自动制作与补充方式并列，默认关闭。两条实际使用一键装备的路径通过 EquipSupply 调用 EquipCraft。MaaProcessor 注册 EquipCraftAction，按所属实例定位当前 MFATask。EquipCraftRun 在每次运行开始重置，跨轮保留成功批次和待确认库存，活动转换保留各项设置。Maa.Framework.Runtimes 升至 6.1.0-rc.1，Windows 调试宿主使用已验证的本地 CPU OCR 关闭自旋补丁，发布由打包脚本注入并校验。

2026-12-16 活动综合将「首次出阵前执行自定编队」固定在「选择部队」正上方，切换活动时保持该顺序，不改变配置存储。

2026-12-15 常驻作战和活动综合在选队页检查后勤后通过 SP_InitialFormation 就地执行预设。自动活动先解析具体配置。编队不展开为作战前置任务，预设、进度和装备数据按任务项与实例隔离。编队路径固定在资源中，运行时用 enabled 切换分支，整组完成后回原作战核对出阵部队。独立自定编队和首次编队的日志优先显示预设备注，空备注使用编号。首次编队每份预设确认完成后记录一次，最后一份需先成功关闭入口。

2026-12-15 原有自定编队任务从部队选择页启动时直接进入 FC_ClickTeam，和部队编成页共用预设与反向验证。MaaProcessor 在不保存记录时同时提供 FC_FinishAtTeamSelect 和 FC_BackToHome 两个出口。选队页完成后停留原页，编成页保留返回动作。

2026-12-15 常驻作战、刷收获物、活动综合与七个独立活动通过 SP_DragCaptain 调用 DragCaptainRecognition 与 DragCaptainAction。MaaProcessor 注册识别并将同一份跳过位置和全队排序配置分别注入识别与动作。任务中刷花在移除队员前复用 SP_DragCaptain；战术强化训练在确认可出阵后才检查队长。安卓 Agent 同步注册识别，沿用安卓原有的首位比较逻辑。

2026-12-11 发布目录原生库去重：`CoreLibraryLayout.targets` 恢复依赖清单声明的原生库路径后，仅移除内容一致的根目录副本；通过发布任务的显式参数启用，普通构建保留原有行为。开发区使用 `tools/sync_win_publish.ps1` 同步固定程序清单与运行时目录，避免整目录复制带入原生库副本和根级 `MaaAgentBinary`。

常驻作战显示为「不进王点」，内部键继续使用 `S_王点前撤退` 以兼容既有配置。该选项使用单项 `checkbox`，仅保留 `Yes` 分支，默认不勾选；`CheckboxOptionMigration` 同时兼容旧名称、旧开关索引及 `Yes`/`No`/空选择格式，并统一迁移为当前复选框状态。

任务开关统一时必须修改资源真实类型：42 个 `switch` 已转为单项 `checkbox`，不在渲染层偷换控件。`CheckboxOptionMigration` 保留旧开关索引的开启含义，资源默认选项不预置旧索引；预设导入支持旧完整对象。关闭覆盖只在未勾选时合并，远征与卡死监控读取兼容勾选状态。规范见 `选项控件使用规范.md`。

## 活动综合任务与公共出阵流程（2026-12-02）

新增 `Activity` 综合入口，七类原活动通过公共 `AC_` node 处理队长、疲劳、重伤、刀装、委托设置、普通门票和 PT 检查；归属、识别参数与返回路径由任务入口锚点及 `interface.json` 覆盖声明。保留各活动玩法和结算。

应用侧保留 `ActivityTaskResolver` 的当前活动解析、嵌套 PT 与目标刀剑读取、公共队长参数注入、后勤返回及实际活动工作记录。整项完成／失败日志用于切分同名综合队列项，单项多轮仍聚合。

活动综合的内联难度下拉按实际标签宽度排列，保留输入框最小宽度；仅在两者确实放不下时上下排列，避免通用标签 180 最小宽度造成提前换行。修改位于 `TaskOptionGenerator.CreateComboBoxControl`。

`ActivityOptionMigration` 与 `TaskLoader` 将旧活动逐项迁移，保存前备份，批量保存失败回滚；旧定义只用于兼容，不在新增列表自动补回。`InstanceConfiguration.SetValues` 必须保留失败回滚行为。自动行军的界面偏好在战术强化中保留但禁用交互。

涉及文件与升级验证范围同步登记在 `upstream-customizations.json` 的 `task.activity-suite`。游戏实机与跨活动周期验证尚未完成。

本文件是 `upstream-customizations.json` 的人读说明。升级时先以目标上游版本建立桌面 GUI 基线，再按条目重放 MATR 行为；不能通过整文件覆盖旧源码来伪装升级。

## 维护规则

- 每次上游升级前，导出当前工作区补丁与来源清单。
- 每个与上游不同的源码文件，必须能关联一个台账 ID 或一条明确的桌面排除记录。
- `drop` 只表示已有证据表明上游实现等价吸收；它不表示未经审查地删除 MATR 功能。
- 每次升级结束后，将保留项的 `last_verified_upstream` 更新为实际验证版本，并写入升级报告。

## 定制项

### `task.default-queue-and-add-dialog-order`

新实例仅初始化本丸后勤、唤醒本丸、一键日课、常驻作战、活动综合、刀解清仓、习合搓糖七项，按该顺序排列且全部未勾选；各任务选项沿用 `interface.json` 默认值。初始化只在实例没有 `TaskItems` 和 `CurrentTasks` 时执行，已有实例配置保持原样。

“增加任务”窗口将这七项及刷收获物排在常规分组前部。未配置显式分组的任务归入“常规”；其余独立活动通过 `interface.json` 的 `group` 配置归入“其他活动”。特殊任务按钮维持单独区域。

### `logs.focus-scroll-preservation`

同步 [MaaXYZ/MFAAvalonia PR #272](https://github.com/MaaXYZ/MFAAvalonia/pull/272)，合并提交 `7fd5ad673ba7d4e02ad8d2d4398c6d10d58b60fa`。日志失焦期间自动跟随后，旧 Markdown 折叠标题重新获得焦点时，内部 ScrollViewer 的定位请求会冒泡并导致外层跳回旧位置；仅关闭外层 `BringIntoViewOnFocusChange` 不足以解决。

`TaskQueueView.axaml` 关闭日志外层焦点自动定位，并在该日志区域内加载 `LogScrollStyles.axaml`，同时关闭内部滚动容器的焦点定位。保持手动滚动、底部自动跟随和 Markdown 折叠操作。独立无界面测试项目 `MFAAvalonia.LogScroll.Tests` 直接链接生产滚动扩展和样式，覆盖旧行为复现及修复后的交互。后续上游升级若已包含等价实现，直接沿用上游即可。未进行操作系统级窗口切换验证。

MATR 补充页面返回行为：自动滚动容器每次 Loaded 后，在加载调度阶段定位到底部并恢复跟随。从本丸仓库等页面返回任务页时显示最新日志，即使离开前停在历史日志位置也恢复到底部。页面内普通焦点切换仍保持查看位置。回归测试覆盖离开期间有无新增日志及返回后新增日志继续跟随；未进行实际桌面页面切换验证。

### `dependencies.security-patches`

保留 MailKit 4.16.0、SharpCompress 0.49.0、System.Security.Cryptography.Pkcs 10.0.13，以及桌面项目的 Tmds.DBus.Protocol 0.21.3 安全修复版本下限。MailKit 经 MimeKit 引入 Pkcs，Avalonia.FreeDesktop 引入 Tmds.DBus.Protocol；后两者使用显式包引用覆盖有漏洞的间接依赖，不通过关闭 NuGet 审计消除警告。

SharpCompress 0.49.0 将打开入口改名：`ArchiveFactory.OpenArchive`、`TarArchive.OpenArchive`、`ReaderFactory.OpenReader`。`UniversalExtractor` 与 `VersionChecker` 必须同步适配。异步 TGZ 解压复用双遍流式读取：首遍统计进度，次遍从独立文件流写入内容，避免压缩 TAR 的重复随机访问导致内容异常。0.49.0 同时补齐 PAX 扩展头支持。上游升级时核对依赖安全性、ZIP/TAR/TGZ 与流式备选解压、目录越界拦截、Windows 和 macOS 发布依赖解析；回归测试见 `UniversalExtractorTests`。

### `resource.expedition-settings`

本丸后勤的远征目的地和长期远征计划由任务内“远征”开关承载；长期计划默认开启，并以内联参数展示疲劳阈值与临时部队记录槽。首次加载新资源时，`TaskLoader` 将旧全局长期计划开关及阈值迁入本丸后勤任务，之后以任务内值为准并清理旧全局长期计划值；内番耕作加成跳过条件从单层选择改为开关加嵌套条件时，`ExpeditionOptionMigration` 会把旧选择迁移为等价的新配置。后勤统一使用智能调度。旧全局选项 `远征智能调度` 的保存值不再加载，刷新间隔继续作为等待上限。

### `task-fatigue-threshold.sortie-recognition`

疲劳处理的刷花选项以内联输入提供疲劳阈值，并将其传给 `FatigueCheckRecognition`。只有首位疲劳值低于阈值时识别命中，命中后通过该识别项的 `next` 进入刷花；达到阈值或未识别时不命中，继续任务原本的出阵确认流程。识别项的 `on_error` 指回对应任务主枢纽，避免用自定义动作失败表示正常的刷花条件。常驻作战、收获和大阪挖地的行军中疲劳撤退分支默认关闭，仅在“疲劳处理 → 刷花”时启用；三者共用 `TaskFlowerBrush.json` 的 `TF_FatigueBrushClickRetreat` 与 `TF_FatigueBrushConfirmRetreat`，点击返回识别失败经 `[Anchor]Hub` 回调用任务主枢纽，确认 node 先自循环等待弹窗消失，再统一经 `TF_StartFlowerBrushLog` 输出开始刷花日志并进入 `TF_Hub`，刷花结束日志仍由 `TF_CheckFatigue` 输出。

### `task-flower-brush.locked-sword-selection`

刷花任务使用 `FlowerBrushSwordSelectionAction` 完成筛选与选刀：先清空筛选，再按任务选项应用刀种与状态条件，固定切换为樱吹雪升序，扫描锁标记颜色并检查同一行右侧按钮，跳过灰色不可选的上锁刀剑，点击列表中最上方可选上锁刀剑的选择位置。无刀种条件表示全刀种；连续滑动上限由用户配置，默认五次，初始画面也参与检查。达到上限仍无可选上锁刀剑时，通过自定义识别分支结束当前刷花尝试，不出阵。出阵后挂接地下城使用的公共重伤修刀链；加速符修刀为默认，无加速符时使用地下城的确认槽位后停止逻辑，另提供停止选项。刀装不足弹窗沿用常驻作战识别区域与模板，点击「整备刀装」后暂时结束当前刷花尝试；整备页面后的专属补充流程尚待后续设计。

### settings.responsive-form-layout

GPU 推理设置提供“自动 / 强制开启 / 不使用”三种选择。Windows 下“强制开启”显式指定 DirectML 执行提供程序和 GPU 0，绕过 MaaFramework 自动提供程序按设备内存筛选 GPU 的逻辑；关闭仍指定 CPU，自动继续使用框架自动选择。MaaProcessor 必须先创建空 MaaResource 并设置推理设备，再通过 AppendBundle 加载资源；哈希校验复用该资源对象，不能另外创建默认设备的 MaaResource 提前加载。升级时需保留设置页选项、索引配置和运行时设备映射。

默认 900×675 窗口下，设置分类改用顶部导航，不能显示会挤占 220 像素内容宽度的纵向分类栏。顶部导航使用 18 号文字并隐藏横向滚动条；分类项溢出时，用户可在导航文字区或同一高度的留白区按住左键横向拖动，横向移动不足 4 个逻辑像素时仍按点击处理，拖拽结束后松开不得误触发分类跳转。页面内容滚动到新的分类时，当前导航项必须自动滚入可视区域。界面与性能设置的选择控件采用弹性双列：控件宽度在 160 至 215 个逻辑像素间缩放，优先保留左侧标题和说明的可读宽度；所有说明文字不保留上游的 70 像素右边距。外部通知的成功与失败自定义内容必须分为独立多行输入框，支持自动换行和回车换行。上游升级时需在默认窗口宽度及更宽窗口分别检查导航切换、导航拖拽、说明换行和输入框显示。

### `task-loader.global-options-hidden`

全局选项不应显示为普通任务项，但仍必须能在设置界面配置。升级时需适配上游模板和预设模型。

设置区固定为“常规 / 全局”两页，不保留上游“高级”页。全局页需要保留 `global_option`，以及刀解/合成许可名单和刀剑掉落播报入口；客户端类型必须置于首位，许可名单入口紧随其后，名单编辑在设置区子页打开。任务勾选框必须绑定 `IsCheckBoxEnabled`，不能让资源设置项或运行中的实例参与勾选。

全局页的改动必须落盘到实例配置的 `GlobalOptionItems`，重启后保持用户选择。保存逻辑不得再依赖任务列表中的 `__GlobalOption__` 合成项：该项已按本定制从任务列表移除，取不到时应直接保存内存中的 `GlobalSelectOptions`，否则开关状态只在本次运行内生效。

任务列表顶部的全选与取消全选必须合并为一个 `ToggleSelectAllCommand` 按钮：存在未选任务时点击全选；所有可选任务均已选中时再次点击全不选。不得恢复为上游的两个独立按钮。

任务选项的下级选项有两种明确模式：默认模式显示小齿轮，点击后在设置区子页编辑；资源定义设置 `inline_sub_options: true` 时，则直接在母选项下展开。`MaaInterfaceOption` 必须保留该 JSON 字段及合并规则，`TaskOptionGenerator` 必须据此选择呈现方式。齿轮子页里的分组标题与选项标题共用 14 号常规文字和主题的 `SukiLowText`。input 字段可设置 `inline_label: true`，强制标签与输入框同行；未设置时仍按可用宽度自适应换行。checkbox 类型必须保持方框加文字，而不是上游的 ToggleButton 卡片样式。

下拉框搜索必须由资源中的 `is_searchable` 单项控制：`MaaInterfaceOption` 保留该 JSON 字段，`TaskOptionGenerator` 将其传给 ComboBox 搜索行为。不得把所有下拉框强制设置为可搜索。

### `task-team-selection.verification`

普通选队在点击后的 next 首位放置任务内颜色检查，命中未选中颜色时返回当前选队入口。验证的 next 需要识别时，on_error 返回所属枢纽；next 为 DirectHit 时省略。interface.json 的五支部队选项必须同时覆盖点击位置与验证 ROI，公共刷花及白山修刀也随调用方选项更新。自定编队使用独立颜色范围 `[201,106,0]` 至 `[221,126,18]`；MaaProcessor 按预设注入 FC_ConfirmTeam 的 ROI，BuildClickTeamNext 在所有动态出口中保留首位验证，之后再判断远征状态与执行编队业务。SelectFlowerTeamAction 在普通选队模式通过 OverrideNext 绑定当前目标部队的 E_FlowerConfirmTeam1～5，避免沿用上次目标；装备解除模式保持不变。颜色验证继续由纯 pipeline 完成，不新增自定义识别。TeamSwitchCheckAction 的战斗中换队按用户要求不加验证。升级时需同时保留 pipeline、选队选项与这两处运行时路由，不能只迁移静态 JSON。

### `task-formation-config.normal-task`

“自定编队”必须作为 `assets/interface.json` 中的普通任务注册，入口为 `FormationConfig`，通过任务专属的 `FC_选择预设` 设置选择编队预设；不得重新加入上游的特殊任务列表。

预设列表的加载与保存必须使用设置面板所属的 `viewModel.Processor.InstanceConfiguration`，与任务选项保存及重编号保持同一实例归属；不得使用 `ConfigurationManager.CurrentInstance`，避免激活实例改变后将方案写入其他实例。同编号方案在不同实例中可对应不同部队，读取与保存均须隔离。

预设选择页支持新增、编辑、复制、粘贴、删除和勾选预设，自定编队任务可勾选多个预设并按设置页从上到下的顺序依次编成。多选编号保存在任务选项数据的 `preset_ids` 中；`MaaProcessor` 在任务装配阶段按预设逐个展开为多次编队任务，再把单个预设转换为 `FormationConfigAction` 参数与编队 pipeline 覆盖。每个预设独立保存目标部队与部队记录槽；编成后保存、仅使用记录和仅保存当前编队都使用所选记录槽。旧预设缺少记录槽时沿用目标部队编号，复制和粘贴按解析后的记录槽保留选择。一键日课不再内置“开始前启用预设部队”，需要先编队时由用户启用默认排在日课之前的自定编队任务。升级时不得仅保留 `FormationConfig.json`，否则任务虽有 pipeline 却无法选择预设或注入参数。

桌面端“编辑预设”子页面使用“编队方式”下拉框分流：部队记录槽始终显示；调用游戏记录和仅保存当前编队时隐藏成员号位；调用游戏记录显示召回与卸装；仅保存当前编队隐藏召回、卸装和编后保存；自定成员显示召回、卸装、编后保存和成员号位。编队方式与执行选项直接放在页面中，不使用卡片外框。编队方式、目标部队和部队记录槽沿用普通任务选项的 `5*:6*` 列布局、原生 `ComboBox`、`LimitWidth`、`MinWidth=120` 和相同外边距；标签使用与“选择部队”等普通选项一致的 14 号常规字重和 `SukiLowText`。成员号位改为单展开卡片，不显示“成员编成”标题；折叠行显示号位、队长标记、刀剑与装备实际值摘要，预览不显示“马匹、宝物、刀装”类别词，未选刀剑时提示“选择刀剑后配置装备”。展开后“刀剑”标签与刀剑下拉框同一行；其余字段不显示标签，并固定为两列三行：第一列依次为刀装一、刀装二、刀装三，第二列依次为马匹、空位、宝物。未选刀剑的号位不显示这五个字段。展开卡片仅在边框显示主题色，标题与号位文字始终使用 `SukiText`，选中态不得改为白色文字。该分流只改变界面显示，保存时仍写回原有的 `UseGameFormationRecordOnly`、`SaveGameFormationRecordOnly` 和 `SaveGameFormationRecordAfterFormation` 字段；调用记录与仅保存模式下不得保留已隐藏的编后保存值。

常驻作战和活动任务分别提供“首次出阵前执行自定编队”选项，选项配置与活动配置分离：常驻作战保存于自身任务选项，活动保存于各活动的独立设置快照。启用后，常驻作战在任务装配阶段把选中的预设按顺序插入首次出阵前的流程；自动选择活动时则在活动识别完成后按当前活动快照执行一次，再进入活动流程。首次编队的预设全部成功后才继续出阵，后续周回不重复执行。新增活动选项时，`ActivityTaskResolver` 只向旧活动快照补入默认关闭值，不复制当前活动的选择，避免活动之间互相污染。升级时需同时保留 `assets/interface.json`、`MaaProcessor.cs`、`ActivityTaskResolver.cs` 及对应测试。

首次编队选项中的 `FC_选择预设` 必须继续使用 `TaskOptionGenerator` 的专用预设列表控件，即使它作为 switch 的下级选项渲染，也要显示带勾选框、名称、编辑入口和顺序调整的预设列表；不得退回通用 input 控件，否则会显示 `preset_id` 与 `preset_ids` 两个原始输入框。

“仅使用部队记录”时，运行时必须忽略预设刀剑、刀装、马匹与宝物，并禁用普通编成的槽位选择和解散 node；否则预设中已填写的刀剑可能使任务进入普通编成流程。与“编成前卸下现有装备”同时开启时仍允许检查空队伍并执行卸装备，完成后直接进入使用记录流程。

装备马匹与宝物时，点击槽位并确认对应列表展开后，均需检查同一筛选标记是否处于未勾选状态；若标记区域为全白 `[255,255,252]`，点击 `[1020,97,24,24]` 并等待后再次检查，确保仅显示未装备物品后再扫描选择。两种列表共用该状态检查与点击位置。

装备页打开刀装、马匹或宝物列表时，持续点击对应槽位并立即 OCR 确认列表是否展开；不设置尝试次数上限。确认展开后等待 500 毫秒再检查筛选状态或扫描目标。重复点击通过 `TaskRecoveryMonitor` 的循环检测上报，以便卡死重启选项处理持续无法展开的情况。刀装选择前，在 `[290,154,24,25]`、`[290,252,24,25]`、`[290,351,24,25]` 分别 OCR“兵”，据此判断第 1 至第 3 个刀装槽是否存在；不存在时停止检查后续刀装槽。马匹与宝物槽位始终视为存在。

自定编队选择刀装、马匹或宝物时，OCR 命中目标后立即点击，不等待；若未识别到右侧“确定”按钮，继续点击目标。识别到“确定”后反复点击该按钮并立即 OCR 检查，直到按钮消失，不使用双击或固定等待。上述重复点击需接入卡死循环监控。

宝物名称扫描 ROI 为 `[950,172,131,447]`；右侧“确定”按钮 OCR 区域保持 `ListOcrScan.ConfirmRoi` 的 `[1027,130,54,561]`。

装备空位复核触发重配时，使用 Info 级调试日志并称为“第 N 位刀剑男士”，避免未分类 Warning 被工作记录收录。

每位刀剑男士配置完成所有指定装备后统一等待 500 毫秒；只配置刀装时也只在刀装流程完成后等待一次，不按装备类型分别追加等待。不存在刀装槽位的提示使用 Info 级别。

刀装与刀剑名称匹配由 `FormationNameMatcher` 统一处理。刀装中存在铳、弓、枪、盾这类单字目标，必须先在归一化后的文本上做包含判断，再做单字长度判断，否则单字目标拿不到形近字容错。归一字形需保留銃/铳、统/铳、槍/枪，避免 OCR 把“铳兵”识别成“统兵”后扫到列表底部仍判定未找到。

`SwordNameMatcher` 必须忽略刀名中的空白，并保留模型字典缺失的刀名字形容错：樋、笹、蛉、髭、麿，以及实测会整字漏识的薙、杵、喰。缺字后至少保留两个字才可匹配；仅“笹贯”“髭切”在去字后分别唯一剩下“贯”“切”，但只接受整条 OCR 文本恰好等于该单字，不能按包含关系匹配。“一期一振”的实测 OCR 结果为“期一振”时，必须通过确认别名完整匹配，不得扩展为通用丢字容错。不得直接修改 `keys.txt`：现有 `rec.onnx` 的输出类别与该字典一一对应，追加字符会造成类别错位。

马匹名称必须走精确匹配：`SwordNameMatcher.IsHorseMatch` 先按字形归一表统一字形，再去除 OCR 文本中的数量标记（行号前缀与数量后缀，含 ASCII 字母数字、全角等 Unicode 数字与常见乘号星号，如“03松风”“小云雀x5”“小云雀×5”“小云雀＊5”“小云雀５”）与名称连接符（各类中点写法，使“汗血・新春”与“汗血新春”等价），之后要求与目标全等，既不做包含判断，也不做编辑距离容错。祝一号/祝十号/祝十一号、白毛/鹿毛/青毛、超光/超影都只差一个字，任何近似容错都会让它们互相命中，并选中列表中最靠上的错误马匹；不得把马匹改回 `IsLegacyFuzzyMatch` 一类编辑距离容错。仅“高楯黑”允许 OCR 整字漏识“楯”，接受“高黑”命中；该字只出现在这条马匹名中，刀帐、刀装与宝物名均不含。

刀剑列表扫描的得分阈值与静止判定同属实现约束。`ListOcrScan.MinScore` 不得高于 0.8：2026-09-14 实机中“祢祢切丸”被识别成“称称切丸”时得分 0.843，高于 0.8 的判定才能正常命中，低于阈值会被当作列表里没有而触发无谓的上滑。上滑后必须等连续两帧 OCR 结果一致（列表静止）再判定命中，命中与点击坐标一律取自同一静止帧，否则会用到回弹过程中的 y 点到相邻行。`ListOcrScan.ScrollUp` 必须保持一次按下与一次抬手：竖直段完成后，收尾向右横移 200 像素，使抬手前的采样不再包含竖直速度。“自定编队”的 `FC_FindSword1~6` 必须带选刀页识别（OCR“刀剑男士选择”）并在 `next` 末尾自引用重试；`FC_ConfirmFilterApply1~6` 的 `next` 末尾各自保留 `FC_ConfirmFilter1~6` 作为筛选未生效时的回退，且确认按钮不得设置 `max_hit`，以允许后续筛选再次确认。选刀 OCR 命中后还必须检查 `[18, 命中框 y]` 是否为锁定标记颜色 `[212,173,31]`，颜色不匹配时按未命中处理并继续扫描；锁定标记通过后，点击行右侧按钮前检查 `[1191, 命中框 y]` 是否为不可选灰色 `[190,190,190]`，命中时向任务监控输出警告日志，并通过清空当前 node 的 next 结束本次编队 pipeline；已选中的后续预设继续执行。

### `task-captain.skip-positions`

任务运行前，`MaaProcessor.CreateNodeAndParam` 必须读取当前任务的换队长下级选项，通过 `CaptainSettingsHelper` 和 `CaptainSettingsDecision` 将 `skip_positions` 注入对应拖拽 action。合战场、刷收获物、地下城、联队战和江户城分别使用各自的配置；未勾选位置或关闭换队长时显式传入空数组，战术强化同样传入空数组。

注入只覆盖 action 参数，保留疲劳处理选项设置的 `next` 和 `enabled`。升级上游时不能仅保留设置界面与拖拽动作而漏掉运行参数注入。验证任务参数包含已选位置，取消勾选后为空数组，并确认疲劳撤退与刷花组合下仍保留该参数。

同一拖拽 action 支持“按疲劳值升序重排全队”开关。开启时只对未跳过且识别到疲劳上限 `100` 的位置排序，疲劳值无法解析时按 0 处理；空位和跳过位置不参与排序。通过最少次数的两两连续触摸手势交换完成升序重排，并重新识别疲劳值确认结果；确认失败时按当前队伍状态重新计算并最多重试一次，仍失败则停止继续出阵。关闭时保持原换队长行为。

2026-12-11 拖动衔接修复：长按后通过连续移动到达目标，抬手后使用 MaaFW `WaitFreezes` 等待队伍区域稳定才开始下一次交换；中途停止或异常时释放触点。队伍区域 [312,107,636,604] 最长等待 20 秒，失败返回 false 由 on_error 按截图设置留图，出阵沿 JumpBack 重查队伍，远征刷花回到战斗枢纽，不停止队列。实机稳定性仍需在安装版验证。

### `ui.matr-tools-and-layout`

保留 MATR 的业务工具入口、中文界面布局及任务区宽度。 侧边栏工具页名称为「工具」，多实例实时画面页名称为「实时」（繁体为「即時」）；沿用既有 ToolsView、MonitorView 与 Monitor 本地化键。桌面 UI 以新上游根窗口为基础；`Views/Mobile/RootViewContent` 是桌面和移动端共用的根级导航壳，必须随桌面端迁入。仅独立的移动端宿主与页面不在本次范围。

任务页卡片最大化与还原由 `DashboardCardGrid` 的矩形动画和已有视觉遮罩控制，不得改写其他卡片的 `IsVisible`。实时视图关闭时其卡片必须持续隐藏；最大化临时遮挡不能触发普通可见性变化的布局重排，否则还原时会强制显示实时视图并把日志卡片压缩到最小尺寸。回归覆盖实时视图开启与关闭状态下连续三次最大化、还原后的显示状态及日志位置、跨度和实际尺寸。

桌面图标使用 MATR 的 `Assets/logo.ico`，不可被上游默认图标替换。

任务运行态采用两行布局：第一行只显示任务名称和设置齿轮；第二行显示运行耗时与状态图标。状态图标必须与设置齿轮共用同一列，并使用相同的 24×24 布局边界；Suki 图标几何的视觉中心存在偏移，状态图标组需向右平移 3 个逻辑像素，使其视觉中轴与齿轮重合。不得将耗时或状态图标重新放回名称所在行，否则窄窗口会优先截断中文任务名称。

主窗口默认尺寸为 900×675（宽×高），由 `RootView.axaml` 的 `Width` 与 `Height` 指定，`MinWidth` 700 与 `MinHeight` 360 保持不变。该默认值只在没有保存过窗口大小时生效（用户调整过的窗口大小由 `MainWindowWidth`/`MainWindowHeight` 恢复），升级时不得恢复上游默认尺寸。

### `services.update-data-scheduling`

更新数据任务的触发间隔按任务分别记录成功时间：优先用任务备注与显示名称，未写备注时按「识别内容」区分（实例配置键 `UpdateData.LastSucceededAt.<任务:备注 | 范围:识别内容>`，默认识别范围兼容旧版的单键记录），因此同一队列里的两个更新数据任务可以设置不同频率而不会互相顶掉。间隔判断由自定义识别 `UpdateDataIntervalRecognition` 在入口 node `UD_IsIntervalDue` 完成，未到间隔时识别失败，由 `UD_IntervalSkipped` 结束本次任务，不操作游戏；成功时间由 `UpdateDataMarkSuccessAction` 在任务末尾按同一调度键写入。

「识别内容」与「触发间隔」是两个独立选项，如果分别生成同一个 node 的 `pipeline_override`，MaaFramework 只保留最后一层。因此 `MaaProcessor.ApplyUpdateDataScheduleParams` 在合并完任务选项后，把调度键与触发间隔合成一次注入，并写明 `UD_IsIntervalDue.recognition` 与 `UD_MarkSuccess.action` 的完整结构。升级时必须保留该注入：删掉它会让间隔退化为 pipeline 里的默认值（每天 + 范围:仓库+刀帐），成功时间也会全部记到默认调度键上。

### `ui.data-last-updated`

仓库与刀帐页面使用同一段主题灰色说明文本显示自动识别提示与最后更新时间，说明句号后直接接“最后更新”；窄窗口需要换行时仍作为同一段自然换行，不得将最后更新时间单独排成一行。两类时间分别持久化：手动保存仓库或刀帐，以及更新数据任务成功写入对应正式数据后，分别更新各自的时间；更新其中一类不得覆盖另一类。旧配置没有时间时显示“最后更新：暂无”。升级时保留 `DataLastUpdatedService` 的 ISO 8601 存储与读取，以及更新数据持久化完成事件触发后的页面刷新。

### `storage.honmaru-data-directory`

默认 `config.json` 中的 `WarehouseData`、`WarehouseLastUpdatedAt`、`SwordBookEntries` 与 `SwordBookLastUpdatedAt` 会在应用初始化时一次性迁入 `config/honmaru/default/warehouse.json` 和 `swordbook.json`。迁移必须先备份整个配置文件到 `backup/config-时间戳.json`，原子写入目标并读回校验，最后提交 `config/honmaru/manifest.json` 后才清理旧字段；迁移前置步骤失败时必须保留旧字段并继续沿用旧配置。迁移完成后，默认 `config.json` 的四个键经 `MFAConfiguration` 透明转向本丸数据目录。界面不增加本丸名称、切换或管理入口，工作记录继续使用全局 `config/saved_work_records.json`。升级时不得把四个字段写回 `config.json`，也不得把固定 `default` 目录误改为用户可见的多本丸功能。

### `ui.warehouse-chart-all-history`

仓库核心资源变化的 24 小时、7 天与 30 天按钮均可再次点击取消选择。三个按钮都未选中时，显示全部历史记录，并以最早到最新记录生成横轴；再次选择任一按钮后恢复相应时间范围。首次打开页面仍默认选择 7 天，避免改变既有显示范围。

### `daily-task.per-game-day-completion`

一键日课的登录奖励、暖心礼包、合成、刀解和锻刀使用 MATR 自定义的游戏日完成台账。完成日期按每日 5:00 切换；状态写入 `debug/logs/daily-task-completion.log`。开启刀解时，首次刀解至少一把；若收取完成锻刀所需刀位不足，则按缺口刀解腾位。两种刀解均写入同一当天完成记录：已经完成当天刀解后，仍会在收刀缺位时继续按缺口刀解。每页选择许可名单中的刀剑前，必须读取当前已选数量，并且只选择剩余所需数量，不能因同页存在多把许可刀剑而超选。当天锻刀完成记录只阻止新建锻刀，仍必须进入锻刀状况页收取已完成刀剑。无合成素材、刀解素材不足或未完成 3 次锻刀均不得标记为完成；其中无合成素材走「本次运行跳过」，只写运行期状态，台账与设置页保持不变，下一次运行仍会重新尝试。

完成台账由 `DailyTaskCompletionService` 保管，并通过自定义 action 接入 pipeline。本次运行跳过不再使用内存集合：日课入口 node 每次开始时初始化六个项目路由 `anchor`，跳过出口清空对应锚点，`DT_ProjectRouter` 因此略过该项目。`DailyTaskStepRecognition` 只判断游戏日完成次数。升级时需同时保留日志文件格式、完成检查/写入 action 的注册、日课入口锚点初始化，以及各项目的成功路径和跳过路径。

日课任务的选项与子选项统一使用 `DT_` 前缀，项目开关只覆盖对应 `DT_Step<项目>.enabled`，旧 `D_` 前缀选项已全部删除。锻刀公式、刀解路径重接线、演练子选项、领取奖励子选项与邮件类别的覆盖，以及 `卡死重启` 中对应主枢纽的条目，随各自流程重写补齐（`卡死等待时间` 选项已于 2026-09-19 移除，超时统一写死 120000）。

### `work-records.name-dialog-registration`

工作记录的保存、另存与重命名均通过 `WorkRecordNameDialogViewModel` 输入名称。该 ViewModel 必须在 `App.ConfigureViews` 注册为 `WorkRecordNameDialogView`；上游升级时即使两个源文件仍存在，也不得遗漏这条映射，否则保存会提示找不到对应视图。

### `queue.resume-and-continue-on-error`

保留失败继续、用户停止、断点续跑、轮次统计和结束后操作边界。必须基于新上游 `RunResult`/取消模型重放，并覆盖关键队列路径。

任务队列的外层异步执行必须等待 `ExecuteTasks` 完整返回后再进入停止流程。调用 `TaskManager.RunTaskAsync` 时应使用 `Func<Task>` 重载，不能把异步 lambda 绑定到 `Action` 重载，否则会在第一个 `await` 后提前执行停止逻辑，并将正常完成的任务记录为“手动停止”。

MAA 任务等待结果与任务执行器记录的最终状态不一致时，只有在 `GetTaskDetail` 明确确认该 task ID 已成功后才按成功处理；不得因定时交接或停止队列请求本身推断任务失败。

任务队列需要在普通任务之间自动插入 `GoHome`，确保下一个游戏任务从本丸开始；最后一个任务后不插入。MFAA 提供的特殊任务通过 `Entry` 标识（如 `CountdownAction`、`WebhookAction`）识别，特殊任务前不得插入回本丸。特殊任务集合由任务队列策略与任务添加界面共用，升级时不得恢复为无条件插入。

有限重复的 MAAFW 任务在每轮成功后必须向 GUI 日志输出“任务完成：任务名 进度 X/Y”。该行为位于 `MFATask.Run` 的循环内，`MaaAction` 返回成功后触发；无限重复与单次任务不输出。升级时不得因将 action 改为返回 `MaaJobStatus` 而遗漏该输出。

资源侧 `CompleteCurrentTaskAction` 默认用于提前结束当前队列项，不可由 action 直接调用全局 `Stop`、清空队列或取消运行令牌。`MaaProcessor` 必须在执行每个队列项时登记该项，action 通过其所属 `MaaTasker` 定位处理器并请求跳过当前项的剩余重复次数。请求在当前 MaaFW 流程成功返回后消费：该轮不增加完成轮数，当前项以成功状态结束，随后保留自动插入的回本丸项和队列后续项。请求必须是队列项私有的一次性状态，不能因同名任务或多实例泄漏。

传入 `stop_queue=true` 时，action 使用同一队列项私有的一次性提前结束请求标记停止整个任务队列；`ExecuteTasks` 在当前项返回后将队列结果标记为 `STOPPED`，再由现有停止流程清理剩余任务。顶号检测全局选项通过此模式处理 `Interruption.json` 中的 `IsOtherDeviceLogin`。升级时必须保留该标记的清理时机和队列结果流转，确保当前项结束后不再执行队列中的后续任务。

提前结束时，`MFATask` 必须经由 `TaskQueueViewModel` 以 Warning 记录级别写出 `[任务名] 任务结束 原因：原因` 词表行。`WorkRecordBuilder` 将其解析为工作记录的特殊情况；不可仅输出普通 GUI 日志，否则结束原因不会进入工作记录。

任务失败时除保留界面内提示与外部通知外，还必须调用 `ToastNotification.Show` 发送系统通知，使失败、成功的任务结束反馈保持一致。升级时检查失败分支，避免只剩界面内日志而用户错过失败结果。

已同步 MFAAvalonia `19a8416`：任务失败时同样执行“任务结束后操作”。例如“结束进程”关闭模拟器导致连接断开、队列失败后，用户配置的关闭 MATR 仍须执行；用户手动停止的分支保持不触发结束后操作。

已回移 MFAAvalonia 的更新资产筛选与下载完整性修复（`#291`、`#299`、`e5239a7`、`357a230`）：`GitHubAssetPriority` 按完整标签识别系统和架构，拒绝错误平台、错误架构、校验文件、签名文件及平台不匹配的安装包；MATR 发布包优先于未标注宿主名的通用包，`MFAAvalonia` 与 `MXU` 标签排在通用包之后。`DownloadStreamCopier` 仅限制连续无数据的空闲时间并核对响应长度，零字节、截断文件与空闲超时均不得作为成功下载；失败后删除残包再重试。MATR 发布资产名称为 `MATR-版本-平台.zip` 或安卓 APK，升级时不得恢复旧实现的小写文件名后匹配大写 `MFA`、把优先级为零的资产也选入，或省略下载长度核对。

合战场任务的轮数与其它任务完全一致：`repeatable` 为 `true`，次数取自任务级 `repeat_count`，「过去」与「异去」共用同一份设置。`MaaProcessor.CreateNodeAndParam` 直接使用 `InterfaceItem.RepeatCount`，不得恢复历史上「从 `过去/异去` 下级选项 `异去_重复次数` 读取轮数」或「给过去写死三轮」的定制逻辑（该逻辑曾两次被上游升级覆盖）。

「异去」每圈流程自身停在 `S_IsIsekaiRegionEnd`（无 `next`）即一圈结束，无需额外定制。「过去」每圈打完回到本丸后同样要把控制权交回队列：`Sortie` 入口先清空 `S_RoundDone` anchor，`S_SortieSuccess` 确认出阵后把它指向 `S_CompleteRound`；“过去”选项让 `S_CheckHomeBrightness` 优先尝试 `[Anchor]S_RoundDone`，该完成 node 记录「[常驻作战] 完成一圈」、清空 anchor 且无 `next`，从而正常结束本轮。未曾成功出阵时 anchor 候选会被跳过，仍按 `S_IsHome` 导航出阵。不得改用动作返回 false 走 `on_error`：MaaFW 的 `SaveOnError` 全局选项会在 on_error 触发时写入 `debug/on_error/` 截图，按圈数刷屏。

刷花链（`SF_ClickSortieNow` / `SF_IsHome`）不写 `S_RoundDone`，回到主链后继续。

### `live-view.pipelined-screencap-recovery`

实时画面截图链路连续失败、但主控制器仍在线时，会重建独立截图执行器。已同步 MFAAvalonia `8367707`：重建请求发出后必须立即结束当前定时刷新轮次，不得继续读取已替换的旧截图执行器。下一轮定时刷新会在新执行器准备后正常继续。

实时画面还必须能自行从「静默卡住」中恢复，三道机制缺一不可。其一，截图任务记录提交时刻，提交后超过 3 秒仍未返回就判定卡住（正常截图是几十毫秒量级），放弃该任务、输出「实时画面截图任务超过 3 秒未返回，重建截图任务执行器。」并重建截图执行器；旧逻辑把这类任务一直当作「仍在执行」复用，既不成功也不失败，会表现为卡死恢复后实时视图永久空白且没有任何日志。其二，实时画面超过 5 秒没有新帧才重建截图通道，带 10 秒冷却避免重建风暴；但该判断必须先排除连接建立后的 15 秒宽限期和卡死恢复期，不能在刚重连、首帧尚未出现时回收刚建立的截图执行器。其三，连接建立时记录时刻并复位帧状态，之后 15 秒内不把空帧判为异常，避免把「刚重连、画面尚未出来」报成截图故障。

卡死恢复期间截图通道超时属于预期：此时不再输出橙色「截图超时，已断开连接」，改为信息行「卡死恢复中：截图通道超时，连接状态已重置」，恢复流程自己的 `[重启模拟器]` / `[重启游戏]` 词条才是这段时间的准确叙述。

截图超时曾将界面的 `IsConnected` 置为 `false`，而主任务控制器恢复后仍可继续操控模拟器，却没有同步恢复该界面状态；实时画面定时刷新因 `EnableLiveView && IsConnected` 条件一直不成立而持续显示「暂无截图」。定时刷新时若任务仍在运行、卡死恢复已经结束且主任务控制器确认在线，就调用 `SetConnected(true)` 重新启用实时画面。不得仅凭任务运行状态推断控制器已连接，也不得在卡死恢复期间提前恢复界面状态。

### `gui-log.dispatch-order`

GUI 日志必须按调用顺序进入界面线程的调度队列。`MaaProcessor.AddLogByKey` 与 `AddMarkdown` 直接调用 `DispatcherHelper.PostOnMainThread`，不得在外面再套一层 `Task.Run`：套壳后每条日志各自经线程池投递，相邻两条的到达顺序不再受调用顺序保证。普通 `AddLog` 与 `LogRestartEvent` 一直是直接投递，按 key 输出的这两条路径必须与它们保持一致。

有限重复任务在每轮收尾时会连续输出两条日志：「任务完成：任务名 进度 X/Y」（刚结束的一轮）与「开始任务：任务名」（下一轮），两者仅相隔数毫秒。顺序颠倒时，日志面板上会出现连续两条「开始任务」，而上一轮的「任务完成」被挤到后面，视觉上无法按轮次一一对应；战斗过程日志由 `LogAction` 只写文件、不写 GUI，所以面板里这两条本来就是相邻显示的，任何一次乱序都会直接暴露。

该修复在 2026-08-16 已做过一次（提交 `7b30e339`，当时只改了 `AddLogByKey`），2026-09-04 的 MFAAvalonia v2.16.1 升级（提交 `b65c54ec`）把上游的 `Task.Run(() => DispatcherHelper.PostOnMainThread(...))` 写法带了回来，问题随之复发。升级时以本条目为准，不要恢复双层投递；日志创建、集合写入与裁剪仍全部在界面线程执行，不引入跨线程集合访问。

### `focus.display-channels`

`focus` 的分发渠道与内容前缀属于 MATR 扩展，升级时不能按上游实现直接覆盖。`FocusHandler.DispatchToChannels` 在官方 `log` / `toast` / `notification` / `dialog` / `modal` 之外必须保留 `file` 与 `external_notification` 分支。`file` 调用 `MaaProcessor.AddMarkdownToFile`，只走 `LoggerHelper.Info` 写实例日志文件，不写实时面板，也不发布平台日志；用于「出阵」「点击行军」「完成一圈」这类每轮重复、只给工作记录解析的打点。`external_notification` 将 focus 内容即时发送到已启用的外部通知渠道，并附加本地时分秒。`log` 渠道仍同时写实时面板与文件。

`special:` 是 MATR 约定的内容前缀，不是 MaaFramework 的字段。`FocusHandler.TryExtractSpecialContent` 在实时展示前剥离它，`AddMarkdown` 以 `recordAsSpecial: true` 把词条写成 `[Record][Special]`，`WorkRecordBuilder` 再把它归入工作记录的「特殊情况」而不占用 Warning 级别。升级 focus 相关代码后，验证「打点只进文件」「特殊情况仍归入工作记录」「external_notification 向已启用渠道实时推送」三种行为。

### `task.sync-expedition-reuse`

同步后勤是 MATR 对 MFAAvalonia 远征流程的定制扩展。合战场、地下城、陆联、战术强化、江户潜入与一键日课启用“同步后勤”时，`MaaProcessor.CreateNodeAndParam` 必须从当前实例的“后勤”任务读取“部队一”至“部队五”的选项。

远征派遣采用批次队列。`E_BatchScan` 通过 `ExpeditionBatchRecognition` 的 `scan` 模式只截一次队伍状况面板，读取五队现有状态区域，保留“包含机或队员”的空闲语义，并通过 `GetLogisticsTeamMapIndex` 排除休息队伍。候选队伍以部队一至部队五的顺序保存到 `LogisticsRuntimeState.Batch`。

远征入口继续由 Pipeline 的 `E_BatchOpenExpedition` 完成，保持 `Common/本丸远征.png`、ROI `[374,42,39,108]`、阈值 `0.97`、绿色掩码、点击及画面验证行为。进入目的地选择后，`ExpeditionBatchAction` 按当前队伍配置点击时代和地域；随后 `ExpeditionBatchRecognition` 的 `map` 模式使用 `only_rec` 读取时代 `[808,87,30,31]` 与地域 `[1022,87,30,31]`，两者都与目标地图匹配后才继续确认派遣。`team` 模式按当前队伍读取既有按钮颜色区域，确保部队按钮已确认。

每次派遣确认后，`E_LogDispatch` 输出该队日志并推进队列；`E_BatchHasPending` 判断是否继续当前远征页面。队列为空时才执行 `E_GoHome`，回到本丸后重新打开队伍状况并扫描，直到没有新的待派队伍。

“修刀”的“筛选条件”是 checkbox 多选项。多个刀种或伤势的 `pipeline_override` 必须先递归合并到同一个 `E_FindRepairableSword` 覆盖对象；不能按 case 分别生成同名 node 的多层覆盖，否则 MaaFramework 只会使用最后一层，表现为只点击最后一个筛选条件。

该逻辑还负责同步修刀、内番和远征刷新间隔；升级时必须保留实例配置重新读取兜底，避免配置缓存为空或被惰性枚举污染时丢失队伍设置。2026-09-05 的 MFAAvalonia v2.16.1 升级曾移除整段同步配置复用逻辑，导致已配置的第二至第五队不再检查；后续修复不得只在 `interface.json` 的同步选项中补充固定启用开关。

一键日课启用「同步后勤」后执行一次后勤检查。队伍全忙时，任务选项覆盖 `E_AllTeamsBusy`，点击关闭队伍状态面板两次，再经 `DT_SyncLogisticsSkipCurrentRun` 继续日课。回到本丸后走 `DT_WaitRefresh`，日课路由跳过后勤倒计时与剩余时间 OCR。

历史版本曾为五支队伍分别维护 `E_CheckTeamN`、`E_SkipTeamN`、`E_SelectMapN` 等重复链。2026-07-22、2026-08-15、2026-09-12 三次回归都表现为休息部队进入选图并反复回本丸；2026-12-10 已将这些重复链合并为批次扫描和单一派遣链。休息过滤必须在扫描阶段依据同一实例的 `LogisticsTeamMapIndex` 完成，`[同步后勤]` 诊断日志不得删除。

出阵任务的「同步后勤」选项按任务启用 `E_CheckTimerExpired`。手动选择和自动识别活动时，活动分支决定到期回本丸的去向。倒计时识别到期后沿 `next` 进入该路径，未到期时由固定挂点尝试后续候选。应用层只负责实例配置复用，无需全局覆盖。

智能调度未识别到有效远征或内番完成时间时，`ExpeditionTimerAction` 与 `SmartWaitAction` 都等待 10 秒后复查。同步后勤的 `ExpeditionTimerAction` 遇到 OCR 执行异常时沿用配置间隔。

### `task.sync-logistics-instance-source`

同步后勤涉及的选图、派遣打点与日志都必须取「执行任务那个实例」的配置。`MaaProcessor.ResolveByTasker` 通过 `context.Tasker` 定位所属处理器，`MaaProcessor.GetLogisticsTeamMapIndex` 读取该实例「后勤」任务的部队设置，两者与管线合并使用同一份数据源；`ActionParamHelper.ResolveOwnerProcessor` 供各动作取日志归属，只有在无法定位所属实例时才退回 `MaaProcessorManager.Instance.Current`。

批次选图、地图校验、成员名单与派遣日志都通过 `MaaProcessor.ResolveByTasker` 定位执行实例；`ExpeditionBatchRecognition`、`ExpeditionBatchAction` 与 `DispatchLogAction` 使用该实例的 `LogisticsRuntimeState.Batch` 和后勤配置。“当前激活实例”是界面选中项，不保证等于执行任务的实例，按它读取会拿到别的实例的后勤设置。

### `task-items.materialized-cache-write`

所有写入 `ConfigurationKeys.TaskItems` 的调用点必须 `.ToList()` 物化后再存入实例配置：任务列表保存、删除、改名、重置，以及切换实例前的保存。惰性 `IEnumerable` 存入后 `GetValue<List<MaaInterfaceTask>>` 会类型转换失败并返回空列表，同步后勤因此丢失部队设置并把休息部队派出去。

2026-08-15 曾修复过该问题（提交 `d4cc21f7`），2026-09-04 升级 MFAAvalonia v2.16.1 时被上游写法覆盖，只剩 `MaaProcessor` 的 `ReloadFromDisk` 兜底；升级后必须逐处核对物化调用点，源码回归断言已覆盖该检查。

### `recovery.game-and-emulator-restart`

MFAAvalonia 2.16.1 升级曾丢失 `93e62c16` 引入的动作循环与无回调检测接入。必须保留 `TaskRecoveryMonitor`、任务回调记录和 `TryRunTasksAsync` 中独立于底层 `Wait` 的检查循环。检测只在 ADB 普通任务且开启「卡死重启」时启用，静默阈值固定 180 秒（原「卡死等待时间」选项已于 2026-09-19 移除，不再读取保存值），排除智能等待、人工弹窗及已经开始的游戏恢复。停止和完成任务时撤销检测。

`RestartRecoveryBudget` 必须在当前队列项内跨 MaaFW `task_id` 累计连续自动恢复，默认上限为 3。Pipeline 的 `RestartGameAction`（`log_auto_recovery` 不为 `false`）和应用层卡死恢复共用该预算；新的 `task_id`、`SetTasker()` 和重连不得清零。任务取得有效推进或开始新的队列项时清零，第 4 次恢复请求必须停止任务队列并保留明确日志。避战检非、速刷与唤醒等 `log_auto_recovery: false` 的业务重启不计入。

服务器维护页面由公共 `IsServerMaintenance` 识别，只匹配「服务器开始维护」，不得绑定 `code:97`。命中后直接结束当前任务项并使用 `stop_queue: true` 停止整个队列，不执行游戏重启；所有现有公共中断链都必须在 `IsConnectionInterrupted` 后挂载该终止 node。

日课的画面检测枢纽、各业务枢纽与各阶段 Gate 在 `DailyTask.json` 中写死 `timeout: 120000`（共 49 个 node）；2026-09-19 起所有任务的枢纽超时统一写死 `120000`，「卡死等待时间」选项已移除；该开关对日课只切换 `on_error` 指向的恢复枢纽（`DT_RestartGame` 与 `DT_RestartGameReturn*`）。

恢复时先异步请求底层停止，再执行外部游戏与模拟器恢复，不能先等待挂起的底层停止；底层退出确认有 30 秒上限。恢复后重连并重新执行当前中断任务，保留外层队列及已完成轮次；恢复失败必须停止队列，不能继续向未退出的执行器追加任务。恢复动作应显式接收所属处理器和取消令牌，避免切换实例后操作错误设备，手动停止后不得继续启动任务。MuMu 的 Windows 命令不得在其他平台执行。

连接失败时，开启「尝试启动模拟器」「重启 ADB Server」「关闭并重启 ADB 进程」中的任意一项，并填写有效游戏路径，均应允许沿用启动设置启动模拟器；首次连接没有设备地址时也必须进入此路径。必须保留已保存 ADB 目标的严格匹配，不能误连其他实例。

保留 MATR 对 MFAAvalonia 卡死恢复动作的二次开发。游戏客户端由全局设置首位的“客户端类型”统一配置：选择“官服”时固定使用 `com.youzu.djlw`，选择“其它”时在同页展开带问号说明的包名输入。`RestartGameAction` 必须读取此项；旧版“卡死重启”中的“目标应用”包名须在加载时迁移为新配置。优先通过 `cmd package resolve-activity` 解析实际启动 Activity，再使用 `am start -n` 启动，不能依赖部分模拟器缺失的 `monkey` 命令。

恢复流程必须区分模拟器重启失败与游戏启动失败：两者都记录明确错误并停止队列；模拟器已恢复但游戏启动失败时，不得重连并继续中断任务，否则会反复触发同一恢复链。升级 MFAAvalonia 的自定义动作注册、ADB 配置读取或任务错误处理时，必须保留该行为。

所有恢复事件必须同时写入 GUI 和文件日志，并按阶段使用 `[重启游戏]` 或 `[重启模拟器]` 词表。卡死监控的首条 Warning 固定为“检测到游戏疑似卡死：<原因>”，其中循环原因统一简化为“动作循环”，但保留触发 node 与动作；游戏重启失败后必须输出“游戏重启失败，重启模拟器”，模拟器重启失败输出“模拟器重启失败，停止任务”。成功阶段使用 Info，不显示在工作记录的特殊情况中。

合战场过去模式的“避战检非”通过两个检非识别 node 写入 Warning 词条 `[重启游戏] 遭遇检非` 后调用 `RestartGameAction`。该重启必须传入 `log_auto_recovery: false`，不能误记为卡死恢复；`GuiLogAction` 写入 Warning 时必须同时在 GUI 与文件日志记录同一条词表，工作记录须将其显示为“遭遇检非违使，重启游戏”。

模拟器重启必须按类型分派：MuMu 走 `mumu-cli.exe control --vmindex n restart`（判定无响应时不做温和重启，直接强杀设备进程与虚拟机进程后再 `control launch`），雷电走 `ldconsole.exe quit --index n` 与 `launch --index n`，夜神走 `NoxConsole.exe quit -index:n` 与 `launch -index:n`，逍遥走 `memuc.exe stop -i n` 与 `start -i n`，蓝叠没有按实例控制的控制台、只做进程级重启并在日志中说明影响范围。MuMuManager 入口的 `restart` 子命令未经验证，不得使用，只能作为 `launch` 入口。识别不到类型时日志必须写明实际设备名，不得再输出「未找到 MuMu 主程序」这类误导提示。

模拟器环境来源优先级为「启动设置 → 连接配置 → 自动探测」：安装目录与主程序先取启动设置的软件路径（支持 exe 与快捷方式，快捷方式允许直接交给 ShellExecute 启动），实例序号先解析启动设置的启动参数（`-v`、`--vmindex`、`--index`、`-index:`、`-i`、`--instance`），其次取 `extras.mumu.index`，最后按 ADB 端口反推；端口规则按类型区分（MuMu 16384 + 32n 与 5555 + 2n、雷电 5555 + 2n、夜神 62001 与 62024 + n、逍遥 21503 + 10n，`emulator-5554` 形式按控制台端口加一换算）。任一步解析失败都要回退下一来源，不能让整条重启链路空转。温和重启提交后，必须先观察到旧 ADB 连接不可用，再确认新的 `adb shell echo ready` 成功；只要未观察到断开，就不得把命令退出或单次 ADB 成功写成模拟器重启完成，而应升级强制重启。强杀后需确认进程退出再提交启动命令。`EmulatorEnvironmentHelper` 的类型识别、进程名表、控制台与主程序候选、实例序号规则和命令模板必须随该行为一并保留。

恢复力度必须按触发原因与实际 ADB 状态共同判断，`TaskRecoveryMonitor.IsEmulatorUnresponsiveReason` 提供首个判据。原因以「模拟器无响应」开头的应用层恢复（连续 120 秒无回调，模拟器整机挂起）直接强制重启；动作循环与画面冻结先尝试只重启游戏，但任一停止、解析或启动游戏的 ADB 命令超时，就说明实例无法处理 ADB，必须升级强制重启。pipeline 的 `*_RestartGame` 路径同样适用该 ADB 超时升级规则。不能仅按动作循环就认定模拟器仍正常，也不能把所有仅游戏卡死一律升级为整机重启。

### `adb.mumu-emulator-extras-input`

ADB 输入方式设为“自动”时，`MaaProcessor` 必须为名称包含 `MuMu` 的设备补充 `EmulatorExtras`，并保留 MaaFramework 已发现的全部输入方式。MaaFramework 某些 MuMu 版本会返回缺少该位的掩码，导致连续触控退回至不支持拖动的 `AdbShell`，使习合素材列表无法翻页。

用户显式选择的输入方式不得被覆盖。验证自动模式下 MuMu 的输入掩码包含 `EmulatorExtras`，并通过多页习合素材列表确认连续上滑可用。

### `adb.remember-last-device-on-empty`

ADB 自动检测结果为空时，`TaskQueueViewModel.UpdateDeviceList` 必须先调用 `TryRestoreLastDeviceOnEmpty` 兜底显示上次使用的设备（标记未连接、不触发连接），再由 `StartDeviceWaitRetry` 每 10 秒后台重试；模拟器就绪后按指纹选中设备，并按「刷新设备列表后自动连接」设置连接。对于 TapTap 等外部启动方式，即使 `MaaToolkit.AdbDevice.Find()` 仍返回空，也必须在自动连接开启时使用已保存的 `AdbPath + AdbSerial` 直接尝试连接，例如 `127.0.0.1:16416`。空结果分支不得直接调用 `SetEmptyDeviceState`，否则会连带执行 `ClearActiveAdbDeviceConfig`，把已记住的 ADB 路径与序列号清空。

行为受「记住连接」开关控制，关闭时保持上游原状；「连接失败时自动重新搜寻可用设备」控制后台等待，「刷新设备列表后自动连接」控制发现设备后的自动连接与历史地址直连。后台恢复不得因为每轮尝试而触发 ADB Server 或 ADB 进程重启，也不得重复弹出 Toast。用户手动刷新、重连、切换控制器、其余进入自动检测的刷新路径，以及释放页面时，都必须取消后台重试。

2026-08-14 首次实现（提交 `a844982b`），2026-09-04 升级 MFAAvalonia v2.16.1 时随 `TaskQueueViewModel.cs` 被上游整体覆盖删除，2026-09-14 按原设计恢复；2026-09-21 增加历史 ADB 地址直连兜底，并接入自动重新搜寻与刷新后自动连接开关。

### `adb.screencap-emulator-extras-fallback`

ADB 控制器使用 `EmulatorExtras` 初始化或连接失败时，`MaaProcessor` 必须仅针对该截图方式改用 `Default` 重建控制器；其它截图方式保持原有行为。启动任务前的截图测试也必须检查实际返回状态：若 MuMu 专用截图在运行期间失败，同样切换到 `Default`、重建主任务执行器并验证回退后的截图结果。回退成功后更新当前控制器配置，并输出包含原截图方式、回退方式和失败状态或异常原因的 Warning 日志。

该定制用于处理 MuMu 的 ADB transport 已返回 `device`、但 `external_renderer_ipc.dll` 的专用截图失败的情况。此时 MaaFramework 可能报告 `No available screencap method`，也可能在任务运行时反复返回 `display_id=-1` 和 `Failed to capture display`。不能把问题误判为 ADB 地址不可用，也不能让失败的截图测试被记录为耗时 0ms 的成功。

### `runtime.resource-path-and-packaging`

保留资源大小写兼容、桌面发布结构、图标与 `libloader` 启动钩子；不恢复 Python agent。验证完整包资源加载、Windows/macOS 发布及 agent 排除。

2026-11-25 核心程序集加载规则：`MFAAvalonia.Core.dll` 唯一部署位置为 `runtimes/libs/MFAAvalonia.Core.dll`，根目录不维护副本。`MFAAvalonia.Desktop` 导入 `CoreLibraryLayout.targets`，在构建、发布及发布工具处理结束后将依赖清单中所有核心程序集条目的 `localPath` 固定到此路径，并把本次构建引用的核心库同步至该位置。即使根目录残留旧版或无效文件也不得加载它；固定目录文件缺失时启动失败，不回退。Debug 构建与 Release 发布均适用；开发区同步时删除历史根目录核心副本。下文历史记录中更新根目录副本的做法由本条取代。回归检查脚本为 `tools/check_core_library_layout.py`。

Windows 发布目录可能同时在 `runtimes/libs` 与根级 `libs` 放置托管依赖。发布包统一使用 `runtimes/libs`，并且 `MATR.runtimeconfig.json` 的 `NetBeautyLibsDir` 与 `SubdirectoriesToProbe` 必须都指向该目录；打包脚本仅在输入目录存在根级 `libs` 时合并其内容，但必须随后以 `runtimes/libs` 的本次发布产物覆盖同名文件，防止残留的旧核心程序集进入压缩包。

ADB 控制器的 `MaaAgentBinary` 路径优先使用 `runtimes/libs/MaaAgentBinary`，并兼容程序根目录与旧版 `libs/MaaAgentBinary` 布局；不能把 agent 路径固定到旧版 `libs`，否则当前 Windows 发布目录中的触控代理不会被找到。

唤醒本丸的「游戏已运行时不重启」选项先检查 `pidof`，再用 `ps -A` 核验；两种方式都无法确认进程状态时跳过重启，避免把检测失败当作游戏未运行。

桌面项目的 `AssemblyName` 与 `OutputName` 必须保持为 `MATR`。上游默认的 `MFAAvalonia` 输出名会使 `pack_win.ps1` 误用开发根目录残留的旧 `MATR.exe`，从而将旧核心程序集打入测试包；Windows 打包必须先 `dotnet publish`，优先显式指定本次发布目录作为 `pack_win.ps1 -PublishDir` 输入。仅在同步开发区后制作测试包时才以开发区根目录为输入；打包前校验依赖清单的固定核心加载路径及加载器探测目录，拒绝使用旧宿主配置。

MATR 的资源包固定在 `assets/`：`AppPaths.InterfaceJsonPath`、`AppPaths.InterfaceJsoncPath` 和 `AppPaths.ResourceDirectory` 必须分别解析到 `assets/interface.json`、`assets/interface.jsonc` 与 `assets/resource`。上游若改回程序根目录布局，会触发默认资源兜底并显示空任务列表。

`VersionChecker` 必须兼容完整程序包和仅资源包的更新结构：完整程序包中的 `assets/interface.json` 与 `assets/resource` 需要保留 `assets` 路径并识别程序文件；仅资源包根目录中的 `interface.json` 与 `resource` 则必须映射到 `assets/interface.json` 与 `assets/resource`。增量更新的资源文件、目录删除和目录创建，以及更新结束时的版本元数据回写，都必须使用同一套路径映射，避免更新后程序从错误的根目录读取资源、在根目录创建 `interface.json` 或提示资源加载失败。

`MaaProcessor.ProjectDir` 必须解析为 `interface.json` 所在目录（MATR 即 `assets/`），并且所有 resource 路径均以它替换 `{PROJECT_DIR}`。`MaaProcessor.CheckInterface` 的默认资源路径必须为 `{PROJECT_DIR}/resource/base`；两项必须配套，最终解析到 `assets/resource/base`，不得在程序根目录创建不需要的 `resource/base/pipeline/sample.json`。

### `resource.sword-drop-recognition`

MATR 使用 `SwordDropLogAction` 记录合战场、地下城、联队战、战术强化、秘宝之里和日课中的刀剑掉落，并支持播报与结果画面留档。初掉落不使用动画文字 OCR，而是检查 1280×720 基准画面的 `[180,397,8,30]` 区域；区域内所有像素都必须命中 RGB `[195,13,24] ±1`，命中后才进入初掉落截图与刀名识别流程。

极化归来画面与刀剑掉落画面共用同一套对话框色条（`[598,543,66,1]`、`[88,48,2]` 至 `[96,56,10]`），而动画 ROI 的 OCR 读不到「极」，因此改用模板 `Common/极化归来.png` 在 `[60,368,121,100]` 做 TemplateMatch（阈值 0.9）。命中后与初掉落一样保存完整画面到 `debug/sword_drop/`，文件名后缀为「极化归来」，但不写掉落日志、不播报。该判定必须排在纯色校验之前：否则极化归来画面会先被当作「非刀剑掉落画面」直接跳过，截图随之丢失。

特化仍由动画 ROI 的 OCR 识别，内番完成对话由 `[53,257,54,32]` 的纯色校验排除。升级资源或自定义动作时，必须保留 6 个 pipeline 文件中的 8 个挂载点、颜色匹配规则、极化归来模板图与 `debug/sword_drop/` 截图行为。

### `resource.naiban-outfit-swordbook-link`

内番可联动本丸刀帐：识别到内番服时，基于已保存的刀帐状态同步拥有与内番服标记；同名条目优先更新已拥有条目中序号最大的记录，没有已拥有条目时更新最小序号记录并同时登记拥有。自动刷取内番服开启后，入口先确认今日内番表、移除现有安排，再优先选择已拥有且缺少内番服的两把刀剑；不足的位置选择任意可用刀剑。

升级时必须保留运行期目标固化、同名序号选择规则、开关对入口 `next` 的覆盖，以及资源 `custom` 目录中三项内番选刀 action 的动态编译。关闭自动刷取时必须保留原有直接开始内番流程。

有显式得分过滤的刀名 OCR 统一使用 `ListOcrScan.SwordNameMinScore = 0.7`，覆盖内番目标及补位、自定编队选刀、远征补员、刀解和合成选材，兼容“笹贯”被识别成“链贯”时约 0.739 的得分。`ListOcrScan.ScanAndClick` 通过可选参数 `minScore` 接收刀名门槛；刀装、马匹、宝物、按钮和容量数字继续使用通用门槛 0.8。直接读取文本且没有额外得分过滤的刀名识别保持原行为。资源动作与支持该参数及常量的应用核心必须配套加载。

### `runtime.custom-action-loading-isolation`

MATR 的资源包包含运行时动态编译的自定义动作。`MFAExtensions.ToBitmap` 必须接受 MFAFramework 返回的 `IMaaImageBuffer` 接口，否则使用 `IMaaContext.GetImage()` 的动作会在编译阶段失败，随后在 pipeline 中表现为 `Action is null`。

自定义动作加载器必须按资源目录隔离缓存和文件监听器；资源切换或脚本变更后只能复用同一目录的缓存。`MaaProcessor` 只允许从当前资源声明的路径加载 `custom` 目录，并需对绝对路径去重，不能额外扫描安装目录中的旧资源，避免不同资源版本的动作混合注册。

升级时必须验证 `SwordDropLogAction`、`MixGreedySelectionAction` 和 `NewMixTargetSelectionAction` 能够动态编译并注册；同时确认资源切换后不会继续使用上一套自定义动作。

### `runtime.single-instance-pipe-access`

第二次启动时，若既有实例的命名管道因权限级别不同而拒绝访问，`AppRuntime.TryForwardLaunchCommand` 必须将该情况视为既有实例已接管，并让新进程安静退出。不得把 `UnauthorizedAccessException` 冒泡到 `Program.Main` 后显示“程序启动失败”弹窗；既有实例继续运行，计划任务的并行启动也不会因此产生误报。

### `runtime.debug-log-maintenance`

保留 MATR 的磁盘日志维护。应用启动时必须调用 `AppPaths.CleanupOldDebugLogs`：轮转现有 `debug/maafw.log`，清理超过三天的备份日志和截图；当 `debug` 总大小超过 500 MiB 时，最多保留最新 10 个备份日志和 `on_error` 中最新 50 张 PNG 截图。

日志导出也必须复用相同的过期及容量清理：保存位置确认后，在后台完成清理再收集待导出文件；取消保存不触发清理。导出调用指定目录的重载并设置 `rotateMainLog: false`，不得移动、截断或删除正在写入的 `maafw.log`。容量阈值仍是严格大于 500 MiB 才触发数量限制，规则不保证清理后一定低于 500 MiB；单个旧文件清理失败只记警告并继续。

`MaaLogRotator` 必须在应用启动时启动，并在退出时停止；运行期间每 30 秒检查一次，在单个 MaaFramework 日志超过 20 MiB 时切分为备份。升级应用生命周期、日志目录或 MaaFramework 日志初始化时，验证该维护流程仍被调用，避免 `debug/` 无限增长。

### `runtime.log-export-package`

导出日志包必须带上清理后仍在保留范围内的排查日志。命名 Maa 日志按「以 `maa` 开头且以 `.log` 结尾」匹配，`maafw.log`、`maa.log` 与保留下来的 `maafw.bak.*.log`、`maa.bak.*.log` 等轮转文件都要进包；只有完全没有命名 Maa 日志时才回退到「收集全部 `.log`」。轮转文件往往正是崩溃或卡死现场的那一份，曾出现被整体忽略的回归。GUI 日志必须同时从 `AppPaths.LogsDirectory`（安装目录的 `debug/logs`）与历史根目录 `logs` 两处收集，勾选 GUI 日志却导不出文件属于回归。

导出对话框与「关于」页两个入口共用同一套选择规则：不传选项时按默认选项导出，不再保留「扫 `debug` 下全部日志」的旧分支，避免两条入口导出结果不同。导出快照必须保留源文件的最后写入时间，包内时间戳要能反映事件发生的真实时刻；写入仍以共享读方式打开源文件，正在写入的日志也要能导出。

选择规则集中在 `LogExportSelection`：命名 Maa 日志、GUI 日志目录、自定义日志、图片分类与 `vision` 排除各一个入口。`FileLogExporter` 只负责编排、计数与压缩分卷，不得再复制一份选择逻辑；升级时不得把轮转日志或 GUI 日志重新排除。

### `privacy.telemetry-disabled`

MATR 的 `TelemetryService` 是不采集、不保存、不发送信息的兼容入口。关于页面不得显示上游“帮助改进软件”开关；它会默认显示开启，却没有实际效果并误导用户。升级时保留服务兼容入口以避免上游调用点失效，但移除该无效 UI。

导出日志成功提示仍应提供人工反馈入口：`FileLogExporter` 调用 `ToastHelper.SuccessWithSurvey`，由用户自行点击“去反馈bug”打开问卷链接。该入口不采集或发送任何遥测数据。

### `external-notification.qmsg-v3`

QMsg 酱已升级至 v3 推送接口。`ExternalNotificationHelper.QMsg.SendAsync` 必须向 `{serverUrl}/v3/send/{apiKey}` 提交表单参数 `qq` 与 `msg`；不得恢复旧版的 `/send/{apiKey}` 路径，否则外部通知设置中的 QMsg 发送测试会失败。

升级时保留该接口路径，并通过测试项目的源码回归断言确认。用户填写的服务器地址为 `https://qmsg.zendee.cn`，机器人 QQ 字段可留空。

### `timer.windows-scheduled-wakeup`

MATR 在 Windows 上把应用内定时器同步为系统计划任务，补足「MATR 与模拟器都未运行」时的定时启动场景。`TimerModel` 在定时时间、重复规则、动作、实例与强制定时执行开关变化后调用 `PlatformTimerScheduler.RequestReschedule()`，`WindowsScheduledTaskSyncService.Initialize()` 在启动时接管该回调并按 1.5 秒去抖同步。不要把系统任务逻辑合并进 `TimerModel`，也不要让上游定时器重构丢掉这个接管点，否则界面上的定时器变化不会再同步到系统计划任务。

系统计划任务由 `schtasks.exe` 与任务 XML 创建，统一放在 `MATR` 任务文件夹下，命名为 `MATR.Timer.<安装目录归属令牌>.<定时器序号>`。归属令牌取当前 `MATR.exe` 完整路径的哈希前八位，使开发目录与运行目录的计划任务互不覆盖。任务说明写入配置指纹，指纹覆盖任务模板、命令行参数、程序路径、工作目录与重复规则，但不包含开始边界日期，因此同一个定时器不会每天被重建。

计划任务以当前登录用户身份运行、不要求管理员权限、开启「错过计划后尽快运行」，并且不限制运行时长，避免长时间运行的任务被系统终止。动作固定为 `--autostart --instance <实例 ID>`，开启强制定时执行时追加 `--forceStart`，启动后复用既有的单实例互斥锁、命名管道转发与 `StartCommandLineAutoRun`。新进程冷启动时必须先按 `--instance` 解析、加载并切换至目标实例，再启动任务；指定实例无法解析时必须记录警告并中止，不能回退为当前活动实例，否则会把定时任务错误执行成默认实例的空队列。定时器动作为「停止任务」、未选择重复日期、被禁用或所选实例失效时不创建计划任务，并清理本安装目录归属的旧任务；实例列表尚未加载时跳过同步，避免误删。非 Windows 平台不创建计划任务，设置界面只显示状态提示。

计划任务独立于 MATR 进程的运行状态，这是功能的既定语义：关闭 MATR 不会删除计划任务，只有禁用定时器、把动作改成「停止任务」、删除定时器或实例失效时才会删除。退出程序前会补跑尚未执行的同步请求，并在日志中记录仍保留的计划任务数量；同步执行期间到达的改动请求会在本轮结束后补跑，不得改回"进行中直接丢弃"。设置界面的说明文案必须保留「关闭程序不会取消定时」这一提示，否则用户会误以为关闭程序即取消定时。

计划任务的并行实例策略必须是 `Parallel`，不得改回 `IgnoreNew`。MATR 被系统计划任务拉起后会一直运行，`IgnoreNew` 会让任务实例长期停留在「正在运行」，系统随即忽略后续每天的触发：2026-09-11 实测任务处于运行状态时再次触发返回 `-2147020576`（任务已在运行），且没有拉起任何新进程。`Parallel` 下每次触发都会启动一个 MATR.exe，已有实例在运行时该进程转发命令后立即退出，未运行时则成为程序本体，因此既不会重复开窗，也不会漏掉触发。

安装目录整体移动后，旧位置留下的计划任务必须自动清理：`appsettings.json` 记录上一次同步的归属令牌与可执行文件路径，同步时若归属令牌变化且记录的旧路径已不存在，就删除旧令牌下的任务并更新记录。旧路径仍存在（复制出第二份安装）时不清理；同步有失败项时不更新记录，留待下次重试。目录被整体删除的情况无法自动清理（记录随目录消失，本机也不再有 MATR 进程），改为在更新公告中提示用户删除前先关闭定时开关，遗漏时在任务计划程序的 `MATR` 文件夹手动删除。

外部触发与应用内计时器必须共用同一份触发标记：系统计划任务转发（命名管道）与命令行 `--autostart` 的冷启动都要调用 `TimerModel.MarkScheduledStartHandled`，把命中的定时器在 `LastTriggered` 上标记为本分钟已触发。判定由 `Helper/ValueType/TimerExternalStartMatch.cs` 负责：只覆盖启用中、动作为「开始任务」、设定时间与本次启动同分钟、重复规则当天命中且目标实例一致的定时器；跟随当前实例的定时器没有固定目标，外部启动已经把该实例切为当前实例，因此按覆盖处理。不得只在 `TriggerTimer` 内部记录触发时间，也不得让外部启动跳过回写：2026-09-13 15:30 实测缺少回写时，系统计划任务在 15:30:00 启动任务后，应用内 1 分钟计时器在 15:30:51 又把同一个定时器触发一次，配合强制定时执行把刚启动的任务停掉重启，唤醒本丸因此在同一分钟内重启了两次游戏。

### `timer.instance-handoff`

应用内定时器与 Windows 计划任务转发、命令行 `--autostart` 冷启动必须共用 `ScheduledTaskHandoffService`。A→A 始终视为冲突，不依赖设备标识；A→B 仅当两个实例配置指向同一控制目标时协调，不同设备并行。设备标识使用现有控制器目标数据，不可用时不把两个不同实例误判为同设备。

未开启强制定时执行时，冲突普通任务自然结束后启动定时目标，最多等待 10 分钟；超时或冲突任务属于特殊任务时取消本次定时启动，保留原队列。开启强制定时执行后，关闭平滑切换则立即停止冲突队列；开启平滑切换则只对 `MFATask.IsOrdinaryTask` 为真的活动任务请求完成当前一圈后停止整个队列，等待无上限；特殊任务立即停止。不得按任务显示名称维护普通任务名单。

任务队列清空不等于处理器已经结束。`TaskQueueViewModel.IsRunning` 与实例列表状态必须持续反映活动处理器，直到取消和清理真正完成；否则任务页显示开始按钮而实例列表仍显示运行状态。升级时保留这一运行态与定时交接的一致性。

交接服务按目标实例与控制设备串行执行，避免同一设备的多个定时触发同时放行。强制定时执行等待期间持续检查新出现的同设备冲突并按当前规则停止；只有处理器的任务队列与 MaaTasker 停止清理都完成后，才启动目标任务。

### `ui.about-tutorial-replay`

桌面端「关于我们 → 使用教程」必须真正重播现成的多步引导，不能只弹一句「桌面版暂不提供移动端教程。」。`AboutUserControl.StartTutorial_Click` 通过视觉树定位到共用根壳 `RootViewContent`（`Views/Windows/RootView.axaml` 承载）并调用其 `TryStartTutorial()`；取不到根壳时记录警告并提示回到任务页重试。

教程本身由共享根壳里的 `TeachingTipOverlay` 实现，桌面与移动同样可用；首次自动播放的条件保持不变（正常启动且配置 `UI.HasCompletedFirstUseTutorial` 为 `false`，完成后该键写为 `true`）。上游 v2.16.1 的桌面 `AboutUserControl` 只在点击时弹提示，属于未接入口的占位，升级时不得按上游原样覆盖。

### `ui.about-clear-cache-scope`

关于页「清理缓存」的既定范围是 `AppPaths.DataRoot/debug` 与 `AppPaths.LogsDirectory`。`AboutUserControl.ClearCache_Click` 先确保所有实例的 Tasker 已释放，再清空这两个目录并重建。清理包含 `debug` 下的全部日志与截图，其中 `debug/logs/log-*.log` 是工作记录页的历史来源、`debug/logs/daily-task-completion.log` 是日课台账，清空它们属于该按钮的既定行为，不因此缩小清理范围。

Windows 上正在写入的 `debug/logs/log-*.log` 被日志器占用（`shared: true` 只共享读写、不含删除），删除失败只记录警告并跳过该项，其余条目照常清理；被占用文件所在的目录因非空而保留，留待下次清理。2026-09-15 实测确认 `Directory.Delete(path, true)` 在目录内存在被占用文件时同样会删除其余条目、只保留被占用项与其所在目录，因此不能把「整目录递归」当作批量残留的原因。

### `ui.tutorial-highlight-targets`

教学引导的高亮框必须对准 MATR 当前的控件。任务列表顶部按钮的步骤要按 MATR 合并后的顺序取目标：`0` = 全选/全不选（`ToggleSelectAllCommand` 已合并为一个按钮）、`1` = 添加任务、`2` = 重置、`3` = 开始/停止；需要同时高亮多个控件时用 `TutorialStep.FindTargets` 返回多个控件并取矩形并集，不得再用 `CutoutPadding` 的写死像素去补相邻按钮（上游是「index 0 右扩 50 覆盖全不选、index 2 右扩 50 覆盖重置」，在 MATR 会圈到相邻按钮）。「全选」步骤的说明文案要写成「一个按钮在全选与全不选之间切换」，四个语言资源同步。

`TeachingTipOverlay` 的定位约定：目标解析失败或尺寸为 0 时清掉高亮洞口（`ClearCutout`），不能保留上一次的框；只在目标与遮罩「完全不相交」才滚动是错误做法，目标未完整可见就要 `BringIntoView`；切换步骤时复位缓存的矩形与日志标记，跟踪定时器间隔取 100ms。诊断日志 `[教学提示] 步骤#N` 记录目标控件、目标矩形、高亮矩形与遮罩尺寸，用于核对高亮位置：2026-09-12 实机核对稳定后已降为 **Debug** 级别，排查时把日志级别调到 Debug 即可，不得删除。

### `resource.sword-drop-notification-gui-log`

当刀剑掉落命中播报名单时，系统通知与实时 GUI 日志使用同一条「获得 类型『名称』」文本。GUI 日志只能进入执行任务所属实例的实时面板，必须通过不写文件日志的路径投递，不能新增 `[Record]` 文件日志行；原有的 `[任务] 刀剑掉落 类型 名称` 词条保持不变，避免影响工作记录的刀剑掉落统计。

设置页相关步骤的目标要按观感对齐：「设置页概览」高亮整个设置页（`SettingsLayout`）；「启动前与结束后操作」「软件路径」两步分别用包含对应下拉框与输入框的那张 `GlassCard`。上游原有一步「启动设置」分类总览已删除：它与设置页概览高亮同一块区域，而且在窄布局下设置页是整页滚动容器，容易停在别的分类上（用户从「关于我们」进入教程时，内容会停在关于页），保留反而更差；删除后不要恢复该步骤。设置页在窄布局下是带动画的整页滚动容器，滚动位置会停在用户上次看的那一项，因此进入这些步骤时必须依靠 `BringIntoView` 反复请求滚动直到目标完整可见（`WaitForTarget` 读不到位置时继续等待，不能直接放行）。

### `forge-calculator.aux-recognition-tasker`

限锻资源计算器的「识别屏幕」是界面侧的一次性识别，不能再投递给主 tasker 排队。主 tasker 正在执行流水线时，`AppendRecognition` 提交的识别要等整轮运行结束才会被执行，界面直接等待就会卡死（2026-09-22 实测记录到 AppHang）。`MaaProcessor.AcquireAuxRecognitionTasker` 提供的独立执行器必须保留：它与主 tasker 共享 `Resource`、自带控制器，只在主 tasker 处于运行或停止中时启用；主 tasker 空闲时仍直接使用主 tasker，不额外建立设备连接。执行器在实例关闭、主连接切换与主 tasker 变更时通过 `DisposeAuxRecognitionTasker` 回收，停止等待上限 3 秒，避免残留设备连接。界面侧的异步执行同样不能回退：`ForgeCalculatorViewModel.RecognizeScreen` 的截图与 OCR 全部在 `Task.Run` 中完成，等待用带超时的轮询代替无上限的 `WaitFor`（单次识别 5 秒、回退到运行中的主 tasker 时 3 秒、截图 10 秒），超时按当前状态给出提示而不是让界面停住。

### `warehouse.ocr-item-name-corrections`

仓库所持道具 OCR 名称必须在 `WarehouseScanDraftService.NormalizeOtherItemName` 统一修正：`套纸笔` 还原为 `一套纸笔`，`狮子螺钾鞍` 还原为 `狮子螺钿鞍`，`口团子` 还原为 `一口团子`。该入口同时覆盖实时扫描、历史草稿归一化和已保存名称匹配，不能只在界面显示层处理，否则旧草稿与重新扫描的结果会产生重复物品。

### `external-notification.run-summary`

外部通知的正常完成消息必须由 `ExternalNotificationRunSummary` 和 `ExternalNotificationReportFormatter` 生成，固定包含总用时和实际启动任务的聚合重复次数及耗时。设置页提供“任务收获”“后勤动态”“特殊情况”“刀剑掉落播报”“内番结果”五项默认关闭的拓展开关，不得恢复旧的成功或失败自定义文案输入。刀剑掉落始终进入结束收获汇总；即时外部播报则额外受“刀剑掉落播报”拓展开关控制，关闭时仍保留原本的弹窗和 GUI 日志。内番结果的即时外部推送独立受“内番结果”开关控制。

### `naiban-report.ocr-work-record`

通用 `IsInternalReport` node 必须由 `NaibanReportLogAction` 处理，不得退回只点击的普通动作。动作在一次截图中 OCR 三个内番分组、最多六振刀剑及增长标记，并把结果作为 `[后勤] 内番结果` 词表写入工作记录。内番结果显示在“安排内番”上方，并同步保存、合并和旧存档兼容。

增长判定使用 OCR 与颜色双信号：下方无标记且数值区为白色为未增长；`+1` 且白色为普通增长；`+1` 且金色为增长后达到最大；显示“最大”且金色为原本已满但没有实际数值提升。金色识别必须使用数值格顶部避开数字的空白带、覆盖渐变的宽色域及允许部分数字或边框污染的最低比例，不得只匹配单一 RGB。升级上游时保留本地通知、重复报告过滤和独立实时推送开关。

实例切换时，`SwitchInstanceAction` 必须在停止源实例前交接已收集的运行会话；只有目标实例空闲并正常完成时发送一条按实例分段的合并报告。目标实例忙碌、任一分段失败或手动停止时不得伪造成功报告。升级上游时需同时核对 `MaaProcessor` 的任务生命周期、`FocusHandler` 的业务文本归类与资源侧的掉落、资源打点入口。

### `ui.task-settings-subpage-navigation`

任务设置中的下级设置页在切换到另一任务的设置或全局设置时必须自动关闭，避免新设置页被旧的下级设置页遮挡。`TaskQueueViewModel` 在 `IsCommon` 切换到全局页时关闭下级页；`TaskQueueView.SetOption` 在打开另一项设置前关闭下级页。升级上游时需保留这两个导航入口的状态清理。

### `activity-goal-pt.custom-recognition`

2026-12-10：百鬼迎击不提供自动识别活动结束时间。百鬼迎击在 `HK_IsEventPage2` 读取累计 PT，该难度选择页不显示结束时间；活动标题页与 PT 页分离，不能沿用其它活动在同一张截图中读取 PT 和结束时间的实现。`HK_日期计划` 仅保留手动起止日期，不再生成 `HK_时间设置` 与 `HK_活动持续天数`。单独任务和活动综合共用同一 `HK_` 选项；加载时会把历史 `HK_时间设置` 自动配置迁回手动日期，运行时也会拒绝按自动模式读取结束时间。其它活动的自动日期计划保持不变。

2026-12-03：五类活动日期计划增加时间设置下拉。新配置默认自动识别结束时间，持续天数默认14天；自动模式不显示手填日期。手动模式保留起止日期。`TaskLoader` 在默认值展开前迁移旧日期选项到手动分支，即使目标开关关闭也保留原值；运行识别兼容旧结构。自动模式在累计PT同一截图中筛选唯一完整时间戳，解析失败或歧义时不命中，不使用重试。结束时间减持续天数得开始，结束前一瞬的05:00计划日为截至；日志记录结束时间、区间及今日累计目标。战术强化结束时间ROI依据用户截图为 `[832,94,202,29]`；其他活动使用整张1280×720截图按完整时间戳筛选，不猜测专用坐标，实际识别效果待实机核对。纯pipeline不能解析日期与计算数值，因此扩展已有自定义识别，不新增动作。

秘宝之里、海陆联队和战术强化共用 `GoalPtCheckRecognition`，在已确认的活动页先检查累计 PT；命中时同一个 `*_CheckGoalPt` 执行 `CompleteCurrentTaskAction`，结束当前队列项剩余次数并继续队列，不使用 `next` 或 `on_error`，不再保留独立目标 PT 结束 node。未达标、数字缺失、多个数字混杂、溢出或识别异常时均不命中，继续活动页的后续候选。

应用必须按当前 `MaaTasker` 定位活动任务，以选项名称后缀解析各任务的开关、目标总 PT 和日期计划。保留本地时间 05:00 的计划日边界。注册应改为自定义识别，不得恢复旧 `GoalPtCheckAction` 的动作失败分支。

纯 pipeline 无法直接完成 OCR 数值解析、按用户输入作数值比较及日期计划计算，因此复用一份应用侧自定义识别；任务路由与提前结束仍由 pipeline 表达。战术强化默认关闭目标 PT，目标总 PT 暂沿用秘宝之里的 300000，可选日期计划；累计值 ROI 使用用户提供的 `[845,183,108,34]`。其它任务保留各自原有 ROI。

### `tactical-training.target-sword-filter`

战术强化新增默认关闭的“筛选目标刀剑”滑块与齿轮，齿轮进入复用掉落播报搜索和标签样式的任务名单页面。搜索支持名称和刀种，增删即时保存到当前任务的 `TT_目标刀剑.data.swords`；不使用全局掉落播报配置或单例设置页模型。默认24把刀剑由 `TacticalTargetSwordSettings` 定义，并与资源输入缺省值同步。用户主动清空后保持空名单。

`TacticalTargetSwordRecognition` 通过当前 `MaaTasker` 定位活动任务，在自己的模板缓存上调用 `SilhouetteService.RecognizeSwords`；不依赖打开剪影工具页面，也不从其它已连接模拟器截图。自动排名先按刀剑编号合并上下半身、取最高分，再比较不同刀剑；第一名达到90%且领先第二名至少1个百分点，或第一名达到85%但低于90%且领先第二名至少5个百分点时确认。可靠识别后无论是否目标，都向当前实例的界面日志与文件日志输出刀剑名、可信度及继续出阵或准备刷新的结论。模板不足、不可靠结果、空名单、读取异常均不命中并继续原流程。服务保留原 `Recognize` 的候选过滤与工具显示规则，自动筛选则保留低分第二名，避免截掉第二名导致差距计算失真。

`TT_CheckNonTargetSword` 位于 `TT_VerifyEventPage.next` 第二位，命中后由 pipeline 点击，再进入专属的弹窗确认与更新按钮识别链，不修改第一位的 `TT_CheckSilhouette`。独立刷新按钮使用用户提供的 `[1103,251,109,27]`；仍仅在可靠识别为非目标刀剑时点击，不可靠结果继续出阵。

纯 pipeline 无法直接复用剪影分格相似度、按编号合并候选并计算排名差距，因此使用自定义识别；点击和分流仍由 pipeline 表达，没有新增自定义输入动作。

非目标刷新后按顺序尝试 `TT_VerifyNonTargetSilhouettePopup`、`TT_ClickNonTargetSilhouetteRefresh`：前者仅复用 `TT_IsSilhouettePopup` 的 OCR 识别，不含动作、`next` 或 `on_error`，确认已打开弹窗即自然结束本轮。后者在 `[1098,249,121,31]` OCR“剪影更新”并点击识别位置，再按同一顺序尝试上述两个 node；用户明确指定该 node 的 `on_error` 返回 `TT_DetectWhereAmI`。不在这一轮确认或消耗更新令牌，弹窗留给后续正常任务流程处理。

### `work-records.skipped-silhouettes`

工作记录的“任务收获”在“刀剑掉落”后显示独立的“跳过剪影”类别，展示总数和按刀名合并的次数。仅可靠识别为非目标刀剑、输出刷新结论的剪影进入此列表，保留目标及不可靠结果不计入。当前文案为“非目标刀剑，刷新剪影”，日志采集仅识别当前“刷新剪影”文案，不兼容旧文案；同一刀名的短时重复沿用工作记录三秒过滤窗口，不受可信度显示波动影响。

`WorkRecord`、`SavedWorkRecord`、`SavedWorkRecordSegment` 和保存合并服务均保留 `SkippedSilhouettes`；旧结构缺少字段时初始化为空。只有跳过剪影而没有资源或刀剑掉落时，工作记录仍具有运行痕迹，任务收获卡片仍显示。该类别与真正的刀剑掉落明细相互独立，不改写历史日志或保存文件。

战术强化选择难度后优先尝试 `TT_ClickChocolateKunaiTraining`：在用户提供的 `[705,235,339,343]` 匹配 `Activity/巧克力_苦无战斗训练.png`，命中后按现有双击约定执行两次点击，后继为 `TT_EnterEvent`、`TT_DetectWhereAmI`。不命中时仍按原候选继续活动页检查。

`TT_CheckNonTargetSword` 配置 `max_hit: 1`，每轮最多成功命中一次；按用户要求不增加日志去重状态。可靠性保留当前90%及1个百分点门槛，并增加85%至90%以下且领先至少5个百分点的分档。

### `silhouette.adaptive-threshold`

`SilhouetteService` 的匹配二值化改为 Otsu 最大类间方差：模板按整图统计直方图，截图仅汇总已露出的格，并为这些格计算同一个阈值。分割点本身归入暗像素，空样本或单一灰度无法分割时使用原有阈值 80。日志记录每次截图采用的匹配阈值。

保持现有整格露出判断：灰度低于 35 的暗像素比例超过 4% 才判为露出。灰度公式、相似度加权、候选过滤、目标名单与刷新门槛沿用当前实现，不引入外部程序的逐像素颜色排除或多特征融合。工具页面与任务内识别共同使用动态二值化。

新增真实图像服务测试覆盖模板分割边界、灰色轮廓和没有露出格的情况；另运行目标刀剑筛选回归与桌面构建。此处验证覆盖处理逻辑，不代表已验证真实截图集上的准确率提升。

### `silhouette.black-white-agreement`

`SilhouetteService` 的每格评分改为“黑黑一致像素数与白白一致像素数之和，除以格内总像素数”，黑白不一致的像素不计分。仍只比较已露出格，格与格之间按截图暗像素数加权。模板在某个露出格中全白时也参与比较，避免原算法因模板没有黑像素而跳过差异。

整格露出判断、动态二值化、同刀剑编号合并、工具候选过滤与任务筛选门槛沿用现有逻辑。工具和任务内识别共享新得分；该分数表示像素一致比例，并非经过校准的身份概率。测试覆盖黑白一致共同计分、纯白模板差异及既有动态阈值与筛选行为。

### `silhouette.grid-alignment`

实际截图中剪影内容从约 `[706,238]` 开始，旧区域 `[708,233,337,337]` 向上偏移，使上排约四行黑色头发泄漏到中心涂层格。中心格暗像素比达到 4.04%，被错误判为露出；动态二值化后涂层格贡献大量错误匹配像素，黑白一致评分使姬鹤一文字排到大和守安定之前。

将区域校正为 `[706,238,337,337]`，保留现有整格露出门槛、动态阈值和评分方式。加入实际截图的剪影面板夹具，回归验证仅露出上排时大和守安定排名第一。此修复验证了该误判样本，不代表所有截图识别准确率均已验证。

### `silhouette.ambiguous-result-status`

`SilhouetteViewModel` 在不同刀剑与首项的显示得分相同时，将状态提示改为“多个候选并列，需继续揭露剪影”，避免纯黑单格导致多个满分候选时把排序首项展示为已确认身份。使用页面相同的显示精度判断并列，同一刀剑的上下半身模板并列不视为身份歧义。候选列表、模板预览、得分算法和任务内自动筛选门槛保持原样。

### `task-options.record-slot-decoupling`

七类常驻任务的操作部队与恢复编队部队记录槽是独立选项。旧任务加载到新版界面时，如果缺少新增的记录选项，就按同任务已保存的操作部队索引继承记录槽编号；已经存在的新记录选项始终保留用户选择，不因改选部队或重复加载而变化。

记录选项只覆盖 `SelectRecordSlot`、`TF_UseRecord_Step2` 与 `THR_UseRecord_Step2` 的点击目标。部队 case 不再写入这些记录 node，避免补充刀装、任务刷花恢复和白山修刀恢复重新回到部队编号对应的记录槽。独立刷花、长期远征的临时记录槽以及战术强化出阵条件多记录流程各保留原用途。

### `silhouette.client-extracted-library`

2026-11-14 从本机国服客户端提取 321 张剪影，覆盖 214 个编号。APK 提供 304 张，热更新提供 17 张；同编号同部位以热更新覆盖。旧图库 214 张的编号及部位全部被新库覆盖，旧 `assets/resource/silhouette` 已删除，运行时不再回退旧目录。

独立工具与战术强化统一使用 `SilhouetteService.TemplateDirectory` 指向 `base/image/silhouette`。截图在服务内部统一换算到 1280×720，任务端移除重复换算，工具因此兼容不同分辨率截图。模板按文件名稳定加载，保留动态二值化、黑白一致评分与既有任务可信度门槛。

提取工具 `tools/extract_silhouettes.py` 使用 Python 与 Pillow，通过 ADB 只读安装包及私有热更新文件；支持传入已有 APK，支持 Windows 和 macOS 的 ADB 路径。先连接设备并执行 `adb root`；不自动更改模拟器设置。UF 文件头将 PNG 高度移到前缀，工具还原后解码，按 alpha > 127 生成 300×300 白底黑影。只按名册精确编号映射名称，不推测相邻编号；未知编号中止并要求核实。清单记录原始文件 SHA256 与来源，方便后续复核。运行时仅使用 PNG，不需要 Python 或 root。

剪影服务九项测试通过，覆盖原有大和守误判样本、实际日本号画面、全部模板可加载、目标保留与非目标刷新以及不同截图尺寸。桌面构建通过。扩大运行战术测试时，另有六项既有断言与现行代码不符：五项仍期待旧的85%/90%门槛，一项期待不含 `TT_CheckTargetSword` 的旧分支；本次不修改对应业务逻辑或旧断言。未操作游戏刷新或消耗道具。

2026-11-14 后续验证：已按用户要求修正旧断言，覆盖95%门槛、99%分界以及严格大于3%/1.5%的分差边界，并核对目标与非目标识别模式、目标分支顺序。相关37项测试全部通过。Windows x64 Release发布成功，254个发布文件及根目录核心程序集已同步并逐个校验哈希；保留开发区现有四个原生运行库。可从工作区根目录启动 MATR.exe 实测。

2026-11-14 按用户确认的活动规则排除极化：移除85张极化剪影，保留236张、129个编号。提取工具沿用应用名册的同名最后编号为极化规则，不按奇偶判断，并保留髭切、膝丸的普通形态中间编号。后续提取跳过极化并清除输出目录中残留的极化图片，清单同步排除；运行时共用图库因此不再将极化作为候选。新增提取规则测试，图库回归测试核对无极化候选。

2026-11-14 按用户进一步要求移除髭切108/109/110、膝丸113/114的五张中间形态头部素材，保留髭切107、膝丸112的头部与腿部。图库现为231张、124个编号；提取规则调整为每个同名刀剑仅保留最初编号，清单和回归断言同步更新。

2026-11-14 开发区发布同步更正：此前仅保留四个既有原生库，未核验是否补丁版，导致开发区和Release发布目录的MaaFramework.dll仍为官方5.16.0。现按tools/pack_win.ps1的四个固定SHA256校验补丁缓存，并覆盖到开发区与发布目录；两处全部匹配预期，直接加载开发区DLL调用MaaVersion返回v5.16.0+cpu-nospin。后续本地发布同步必须从校验通过的补丁缓存注入，不能只保留既有DLL。

### 2026-11-14 工具箱入口合并

侧边栏工具与资料库合并为“工具箱”，平铺限锻计算、剪影识别、经验表（极）、远征收益四个页签。经验表和远征收益拆为独立视图，复用 DataLookupViewModel；移除旧资料库容器及切换页签清空输入的逻辑，保留计算和查询功能。上游同步时保留该入口与页面组织。

### 2026-11-14 经验表滚轮边界传递

经验表使用 ChainedScrollDataGrid，在纵向滚动条达到顶部或底部时按 0.001 像素容差判断边界，允许后续滚轮事件传递给外层 ScrollViewer，避免表格内部偏移的浮点尾差继续吞掉事件。横向滚动、Shift 滚动及已经由单元格处理的事件保持原行为。

### 2026-12-09 经验表改为极化前累计经验

经验表（极）的输入与表格统一按普通形态累计经验展示，不再直接显示极后原始经验门槛。各刀种先计入极化时扣除的修行经验，再用剩余经验对应极后等级；计算结果显示当前经验对应的极后等级及目标等级差额。剑极按当前已验证数据复用大太刀经验曲线。

### 2026-11-18 远征收益表对齐

远征收益表局部覆盖 SukiUI 的数据行和文字边距，让表头与数据共用列中心。排序图标独立靠右。

### 2026-11-14 远征收益横向滚动条常驻

远征收益移除表格外层的 ScrollViewer，由 Auto、* 两行 Grid 将说明区和表格限制在页面可视高度内。表格自身承担纵向滚动，横向滚动条设为 Visible 并关闭自动隐藏，始终位于表格可视区域底部，无需先纵向滚到底。

工具箱共享模型注册约束：经验表通过 AddView 注册 DataLookupViewModel，远征收益通过 AddOnlyView 复用该模型，不得再次通过 AddView 创建重复模型映射。ToolboxRegistrationTests 执行完整 ConfigureViews 注册，覆盖启动重复键回归。

经验表自定义表格必须通过 StyleKeyOverride 返回 typeof(DataGrid)，复用标准表格模板；否则表头和数据行均不显示。ToolboxRegistrationTests 增加样式键回归测试。

工具箱侧边栏入口使用 Fluent Toolbox Regular 图标，与工具箱名称一致，替换原 Wrench 图标。

### 2026-11-15 外部通知扩展文案统一

外部通知设置标题由“推送内容拓展”改为“推送内容扩展”，仅统一界面用词，不改变通知选项或发送行为。对应文件：`_src/MFAAvalonia/Views/UserControls/Settings/ExternalNotificationSettingsUserControl.axaml`。

### 2026-11-17 本丸扩展入口与数据总览前端

本丸顶部在仓库之前增加扩展标签，Windows 启动时按安装目录扩展内容检测显示，保留仓库为默认页。新增 ExtensionContentService、ExtensionOverviewView，修改 HonmaruView 与 HonmaruViewModel。扩展内左侧固定同步区域及三个功能入口；右侧提供账号、资源、部队摘要与内番工房空状态。采集和仓库同步未接入，相应控件禁用。桌面构建通过，尚未验证 macOS 构建与实际窗口布局。

### 2026-11-17 扩展设置与入口统一隐藏

SettingsView 仅在 ExtensionContentService 检测到扩展内容时插入扩展设置，避免设置目录残留标题。本丸标签与设置共用本次启动的检测快照，重启生效。新增 ExtensionSettingsUserControl 与 ExtensionSettingsViewModel，将同步设置从总览左侧移到设置页；两个开关和秒数间隔独立保存到全局配置，默认关闭，当前仅保存偏好。设置页分组标题使用“本丸数据”。桌面构建及差异格式检查通过；未进行实际窗口与 macOS 构建验证。

仓库自动同步间隔使用小时显示和输入，最小 0.5 小时、按 0.5 小时递增，默认 1 小时；全局配置继续以秒保存。旧配置自动限制到 0.5 至 24 小时，并归整到半小时间隔；游戏日志读取间隔仍以秒设置。

自动读取游戏日志期间复用 MATR 申请的 ADB root，期间手动同步也复用该权限。关闭自动读取、切换设备或退出时恢复权限；自动读取关闭时，单次同步结束即恢复。扩展遇到缺少运行时方法时记录方法签名，便于定位核心库与扩展包版本错配。

部队状况沿用所持刀剑页的单元格区外边距修正，五张卡片均显示边框。正常出阵成功后标记出阵中，前进更新点位，战斗明确结束或返回本丸时更新状态。远征到期后，部队卡片显示远征已归来。

游戏日志自动读取继续更新状态总览和部队状况。所持刀剑页在启动时可恢复已保存的快照，运行期间只在手动同步后刷新；切换账号或设备时清除旧列表。

### 2026-11-17 扩展显示条件修正与本地发布

按用户最新约定，只检测安装根目录名为 extension 的普通文件（无后缀），同名目录或 matrext 包不触发入口显示；旧目录检测方案由此条取代。Windows Release 发布成功，主程序及 runtimes/libs 托管依赖已同步开发区根目录。

### 2026-11-17 扩展包检测最终约定

按用户最新要求，仅检测安装根目录 extension/ 直接包含的 .matrext 文件，扩展名不区分大小写，不递归下级目录。空目录、其他文件及安装根目录的包不触发显示。本丸扩展标签和设置扩展分组共用检测结果，重启生效。此前普通 extension 文件及其他目录的检测规则由此条取代。

### 2026-11-17 开发区依赖同步修正

开发区根目录残留旧版 MFAAvalonia.Core.dll，之前仅同步 runtimes/libs，导致根目录优先加载旧版。已将发布目录 runtimes/libs 中在根目录存在同名副本的文件一并更新，防止旧副本覆盖新版。

### 2026-11-17 扩展功能导航样式

ExtensionOverviewView 左侧功能入口改为整行主题色高亮、文字强调和左侧短竖条，移除单选圆圈，保留单选与键盘操作语义。

### 2026-11-17 扩展设置界面统一

设置分组更名为扩展设置，复用现有 GlassCard 卡片、左侧半粗标题、右侧开关与215宽度数值输入框布局，删除扩展设置全部说明文字；配置保存行为保持既有实现。

### 2026-11-17 总览布局与可折叠导航

按最新要求，左侧功能导航可收起为图标栏，保留高亮、悬停提示和键盘操作。右侧移除重复的数据总览标题及副标题；账号资料用三列摘要，资源用四加三布局，窄窗口四资源改两列；部队与工房在宽窗口并排、窄窗口上下排列。保持真实未读取状态。

### 2026-11-17 总览分区排列调整

按最新要求，部队摘要与内番工房固定上下排列，不再随窗口宽度并排；去除内番、锻刀和修刀行前图标。

### 2026-11-17 数据总览日志读取接入

新增 GameOverviewReader 与 GameOverviewLogParser，总览手动同步及自动读取接入当前选择的 ADB 设备；仅在本丸页面首次构造且存在扩展包后启动调度。首次按需 adb root，设备会话期间维持，关闭自动读取、切换设备及正常退出时恢复本服务申请的权限。后续传输新增字节，UTF-8按累计字节解码，检测缩短、头部和旧边界指纹变化后重建；最多32MB内存。只接受 HTTP200 且业务 status0 的响应，账号切换重建，数据时间悬停可见，读取失败保留并标明旧结果。

展示账号、近侍名册映射、六类确认资源、部队原始状态、内番及工房结束时间；加速符未确认映射，不猜数值。仓库写入、通知、扩展包代码加载与独立部队刀剑页面仍待实现。解析测试4项通过；真实模拟器连续两次读取各获得17字段且账号一致，验证后恢复普通权限。

### 2026-11-17 加速符与后勤完成显示

参考 https://github.com/qymd-NOT-official/maamaru-engine/blob/main/touken/youzu_log.py 的国服道具映射，加速符使用 consumable_id=8 的 num，兼容 assist_item_id=8 的 assist_item_num；真实模拟器读取1,040，与用户实机一致。工房按槽位分行，内番及工房结束时间以UTC+8解析，与当前时刻比较；完成只将完成二字标绿，进行中的结束时间使用 MM-dd HH:mm:ss，不显示年。空闲显示未使用，非法时间显示状态未知。每秒更新显示，不增加日志读取频率。10项解析与状态测试通过。

### 2026-11-17 扩展数据保存位置

扩展读取成功后将已解析快照保存到 config/honmaru/extension/<设备哈希>/<账号哈希>.json，设备和账号隔离。快照保留各字段数据时间以及采集时间，通过同目录临时文件原子替换；不保存原始日志与登录凭据。保存失败提示读取成功但保存失败；不将本地缓存当作本次游戏读取结果。

### 2026-11-17 扩展快照仅按账号隔离

按最新要求，保存路径简化为 config/honmaru/extension/<账号哈希>.json，同一账号从不同设备读取时写入同一文件。不读取、迁移或兼容旧设备分层格式。

### 2026-11-17 部队中文状态与远征地图

去掉同步成功提示，保留读取中和失败信息。参照本地下载的 maamaru-engine/touken/youzu_log.py：0未知、1待命、2远征中、3出阵中，未知值保留编号；这些标签仅用于展示，不作为自动化判断依据。远征目的地使用/conquest.summary.field_id连续编号，1至20按每章4张映射为几-几；成功派遣响应关联对应请求补充地图。禁止使用conquest子对象中的粘性field_id。当前国服日志核对5对应2-1、6对应2-2、14对应4-2；状态补丁不丢失已知结束时间。解析与格式测试11项通过。

### 2026-11-17 工房横排与内番成员

锻刀、修刀槽位按数值编号升序横向排列，窄窗口允许换行。依据国服日志repair_slot_max或repair_slot、forge_slot_max或forge_slot补齐已开启工坊；即使响应未包含槽位数组，也按已读取容量生成空闲槽。未读取容量时显示“暂无已开启工坊信息”，不留空白卡片。内番增加饲马、耕作、切磋三项，各显示两位成员；优先使用horse/field/bout_sword_id，再通过全量或增量持有刀剑记录映射horse/field/bout_id个体编号，空成员显示未指派，无法识别保留未知提示。13项解析与状态测试通过。

### 日志读取器使用实例客户端包名

读取器接口 v2 接收全局选项解析出的客户端包名，并据此定位 `/data/data/<包名>/files/userdata/HttpRequestCollect`。客户端包名切换时重置该设备的增量读取缓存；包名仅允许 Android 应用标识字符，避免拼入 ADB shell 命令时产生注入风险。

### 2026-11-17 远征状态更新延迟修复

实测/conquest/start成功响应已经包含party与summary，但先前仅/conquest更新summary，导致地图需等重新打开远征页后更新；另漏掉/conquest/cancel的party状态。现已统一从/conquest、/conquest/start、/conquest/complete及/conquest/cancel的成功响应消费summary，并接入召回状态。不增加重试或固定延迟。15项解析与状态测试通过。游戏日志实际写盘延迟尚未测量，不能将用户观察全部归因于游戏端。

### 2026-11-17 工房分区与字号整理

内番、锻刀、修刀各自浅底分区；槽位改为UniformGrid按数量均分宽度，保留编号升序，移除固定170宽度造成的第三槽换行。内番两位成员分行，两位均为空时只显示一次未指派。部队状态和主要后勤内容字号16，标签14。部队摘要格式改为远征中，2-1，MM-dd HH:mm:ss。真实日志field_id16对应部队5地图4-4，回归测试已覆盖；总计16项解析与状态测试通过。

### 2026-11-17 部队卡片与文字层级

部队摘要每支部队单独放入较深主题底色及细边框卡片。区块标题20、内番锻刀修刀标题18、具体状态成员14、辅助标签13；正文用SukiText，辅助文字用SukiLowText，移除状态文字的透明度弱化，完成状态保留绿色。

### 2026-11-17 卡片边框与锻冶所标签

部队和内番工房统一复用overview-inset底色、细边框和圆角样式；饲马、耕作、切磋及锻冶所和工坊编号标签改为16号半粗字体，具体内容仍为14号。锻刀原槽位标签改为锻冶所，保留数字升序。

### 2026-11-17 启动恢复最新快照

每账号只保留一份最新快照，成功同步覆盖写入。启动时从config/honmaru/extension/当前账号格式文件中按CollectedAt选最近一份恢复展示，保留原同步时间和字段观察时间，账号区标注上次保存的数据。自动读取仍遵循开关，恢复缓存不触发ADB操作。不递归扫描旧设备目录。覆盖保存与恢复字段、工坊、内番成员的回读测试通过。

### 2026-11-17 远征到时归来显示

快照保留各部队原始状态及归来时间。原始状态为2且有效归来时间早于或等于当前时刻时，显示绿色远征已归来，地图和时间保留；不修改日志原始状态。每秒更新显示，关闭自动读取或从保存快照恢复时也可运行；缺失或非法期限不猜归来。22项解析与状态测试通过。

### 2026-11-17 随主题变化的语义配色

标题、资源数值与进行中状态动态引用SukiPrimaryColor，正文使用SukiText略微弱化，辅助标签SukiLowText，卡片使用既有主题底色与边框。完成状态绿色在Light/Dark分别使用深绿与浅绿。用户切换主题色或浅深模式时动态更新，不使用固定蓝色。

### 2026-11-17 降低文字主题色饱和度

用户反馈原始主题色文字过亮，标题改为浅深模式对应中性色混入12%主题色，资源和进行中状态混入23%，保留主题倾向但降低饱和度；主题改变随界面计时刷新，基础模式改变即时刷新。原有导航高亮与完成绿色保持语义。

### 2026-11-17 审神者与属国

账号资料新增审神者名称和属国，国服登录响应分别使用name与server_name，无需猜测ID映射。宽窗口五列、窄窗口三列自动换行，保持原数据时间记录及快照保存。

### 2026-11-17 简化账号资料展示

按最新要求移除本丸名称和近侍展示，账号资料只保留审神者、属国、审神者等级三列。

### 2026-11-17 资源摘要顺序

资源摘要第二排顺序调整为委托符、加速符、小判。

### 2026-11-17 区块标题字号

账号资料、资源摘要、部队摘要、内番与工房等区块标题字号由20调整为19。

### 2026-11-17 后勤独立卡片与统一标签

内番、锻刀、修刀拆为三个独立区块卡片，去掉内番与工房共用外层和标题，保留各自的内容底色及边框。区块标题统一18；部队名称、饲马、耕作、切磋、锻冶所和工坊编号标签统一14。

### 2026-11-17 与既有页面统一字号

对照仓库、工作记录及设置页面，将扩展区块标题统一16、正文和数值14、辅助说明12。移除账号和资源16至17号的局部覆盖、导航按钮上的零散字号和未使用的标题样式；动态工坊内容同样继承正文样式。保留已有低饱和语义配色与布局。

### 2026-11-17 总览名称

按最新要求，扩展导航中的数据总览更名为状态总览，同步悬停提示与无障碍名称。

### 2026-11-17 卡片折叠与仓库资源同步

状态总览六张区块卡片加入与工作记录一致的标题栏上下箭头，可独立折叠；资源摘要手动同步按钮接通。自动仓库同步按已有独立开关及间隔使用当前快照，无需开启自动读取。资源摘要显示仓库最后更新时间。

GameOverviewWarehouseSync在HonmaruDataStore既有保存锁内合并并原子保存到仓库文件。除校验七项核心资源的独立观察时间外，也从`/home`完整道具库存读取消耗品余额，按客户端类型1编号名称同步到其他道具；加速符仍写入核心资源，避免重复。保留未覆盖道具，全部事实早于仓库最新记录或更新时间时拒绝，部分旧字段跳过；核心资源变更合并为一个完整快照折线点，包含该次同步的全部新鲜核心资源，时间取快照中最新成功游戏响应的日志时间，不使用字段最近观察时间、日志文件读取完成时间或点击同步时间；仓库更新时间与历史点使用同一快照时间。重复值与相同来源指纹不反复追加历史。保存成功沿用WarehouseDataSaved通知刷新仓库页面，已有未保存编辑仍由仓库自身保留。旧数据以Toast非阻塞提醒，相同自动拒绝去重。

### 2026-11-17 标题分隔线及仓库时间隐藏

六张状态总览卡片展开时标题下方增加与工作记录相同的1像素主题边框色分隔线，收起时随内容隐藏。移除扩展页面的仓库最后更新时间展示。

### 2026-11-17 侧栏标题与箭头统一

功能导航标题统一为其他资源的15号半粗及#7B8798；其他资源折叠箭头改为与功能导航相同的ChevronLeft Size20，收起时旋转180度。

### 2026-11-17 导航折叠箭头位置

功能导航标题栏改为文字在左、折叠箭头在最右侧，保留原有展开收起行为。

## 扩展所持刀剑表（2026-11-17）

- 在扩展导航中启用所持刀剑页，沿用账号快照和手动/自动读取通道。完整刀剑池作为基线，局部响应只补充更新；不保存原始响应或凭据。
- 默认显示保护、刀帐、刀名、等级、乱舞、当前生存、疲劳及八项属性；其余列通过表头右键菜单选择。支持排序、类别筛选、列拖动与宽度保存、底部常驻横向滚动条。
- 等级单元格悬停显示等级、升级还需及累计经验，双击切换整列展示；刀名悬停显示刀帐号及唯一 ID。
- 仅生存和侦察以小号斜体分数展示内番已提升/总量；属性当前值直接取游戏字段，剩余强化为零时标金色。静态资料提取脚本为 tools/extract_game_sword_catalog.py。
- 涉及文件及验证记录见 JSON 中 honmaru.held-swords-table。

功能导航标题按钮改用可拉伸内容模板，修复通用按钮横向布局使箭头紧贴文字的问题，箭头随侧栏宽度固定在最右侧。

等级列排序统一使用累计经验，默认累计经验降序；双击仅切换显示内容，不改变排序依据，不先比较等级。

所持刀剑保护列设置120最小宽度并应用到已保存布局；上锁及喜爱分别使用金色实心锁和星星，无锁留空，悬停保留文字状态。搜索框继续保留。

修复所持刀剑表头连续点击堆叠多个菜单：列设置和筛选统一管理活动菜单，新开先关闭旧菜单，页面隐藏或卸载时关闭菜单。

保护列收紧至82，并减小本表表头横向内边距和排序图标留白，使标题完整且布局紧凑；旧版120以内保护列宽自动收紧。

### 2026-12-09 等级悬停显示极化映射

所持刀剑和部队状况的等级单元格共用极化经验换算。未极化刀只要有足够修行累计经验，就同时显示游戏当前等级和扣除修行经验后的极化后等级；未实装极化形态时按普通形态刀种推导极后曲线。已极化刀剑直接显示按累计经验换算后的 199 上限等级，不再并列当前游戏等级。两者在未达到 Lv.199 时显示距离下一级所需经验，达到上限后明确显示已达上限。单元格仍显示游戏当前等级，排序继续使用累计经验。

## 2026-11-18 独立扩展工作区与更新保护

每个工作区由根目录extension下的有效matrext清单、程序集及资源控制。UI和展示模型移到MATR.DefaultExtensions，MATR.ExtensionSdk为独立公共接口。默认三包只在构建发布时生成，启动不补回；主程序和资源更新跳过整个根extension，待删处理同样保留。详细契约、限制与操作见独立扩展开发.md，文件清单见JSON的honmaru.package-workspaces。

刀剑页面使用统一大卡片，数字列收紧；专用表头模板解决截断，满值背景用直接动态资源绑定；列菜单监听勾选状态变化，兼容主题内复选框直接双向绑定。

### 2026-11-18 收获记录扩展

新增第四个默认包“收获记录”，包含刀剑和资源两个视图、组合搜索、时间筛选、数据汇总及清除确认。成功响应中的明确奖励列表只要包含可解析的物品数量就记录；参考 maamaru-engine 的校准映射，奖励类型4映射小判、类型5的编号1至5映射基础资源、类型1编号8映射加速符，其他物品保留类型和编号并标为未知。解析顶层 reward/item/season_reward 与 result.reward，战斗奖励合计计入 bonus 和月卡加成。来源按接口解析，无法判断时显示未知；余额快照不生成流水。记录按账号持久化并去重；出阵掉落和资源奖励尽可能关联地图及最近点位。刀剑名称和刀种取自随包静态名册，名册无稀有度字段时显示未知。

## 百鬼迎击任务集成

`Hyakki` 使用 `HK_` 前缀，接入 CaptainSettingsDecision、CaptainSettingsHelper 的独立换队长配置、MaaProcessor 的同步后勤参数与返回活动页路由，以及 WorkRecordBuilder 的任务入口映射。升级上游时需保留这些映射。

### 百鬼强化任务集成

新增 HyakkiEnhance 任务的独立换队长设置与动作映射、同步后勤参数合并和 HE_NavigateToActivity 返回入口，以及工作记录名称映射。相关文件：CaptainSettingsDecision.cs、CaptainSettingsHelper.cs、MaaProcessor.cs、WorkRecordBuilder.cs。

### 2026-11-23 状态总览时间和内番进度

独立扩展的远征、内番、锻刀和修刀同时显示结束时间与剩余时长，剩余时长位于末尾。内番三项工作独立成卡，每振刀剑单独分组，两项属性上下排列，使用随容器缩放的细进度条及绿色 MAX；缺少个体属性时标为未读取。解析快照新增 DutyMemberSerials，保留每个内番槽位的唯一编号，并在快照复制时保留，避免同名刀剑对应错误。发布与本地同步需同时更新根目录 MFAAvalonia.Core.dll 和 extension 中默认 matrext 包；仅构建桌面项目不会构建独立扩展。

### 2026-11-26 状态总览修行进度

修行卡片位于部队摘要之后、内番之前。只读取 `/home` 当前响应中的 `evolution.back` 刀剑序号和结束时间，不依据历史送出记录；通过持有刀剑快照匹配名称。刀剑名称、结束时间和倒计时单行显示在标题行；空状态显示“当前没有修行中的刀剑”，字号与正文统一。运行中按结束时间每秒刷新倒计时，超过24小时显示为天数和时分秒。修行数据随本丸快照保存，应用重启后恢复上次读取状态。

### 2026-11-23 部队装备后机动与总览三列

部队状况的机动列改为本体、三个刀装槽、马匹与宝物机动之和，悬停显示分项。刀装及马匹通过 equip_master 的 mobile 静态表取值；宝物读取响应中已强化后的 mobile，解析器在 EquipmentKinds 的 mobile:artifact:唯一编号中保留此值，未取得已装备物品属性时不把缺失加成当成零。所持刀剑的本体属性不受此计算影响。内番固定三列展示；完成的远征仅显示归来状态和地图，内番、锻刀及修刀仅显示已完成，不附结束时间。

内番属性的剩余可提升量统一显示为“还差N”（如“还差17”），已满继续显示绿色 MAX。

内番属性按国服对应关系显示：饲马为防御和机动，耕作为生存和侦察，切磋为打击和冲力；某项工作全部未安排时仅显示一次“未指派”。

内番总览进一步调整：隐藏整项未指派的工作及空成员槽位，已指派工作均分可用宽度；单振刀剑的两项属性在实际可用宽度达到320时同排展示，较窄时上下展示，窗口缩放时自动更新。

内番两项属性并排展示的可用宽度门槛由320调为260，使默认窗口中的双工作卡片即可同排显示属性。

内番属性数值仅展示当前值/上限，取消“还差N”的剩余量文字；已满仍显示绿色 MAX。工作标题沿用左对齐。

### 2026-11-23 活动出阵状态识别

GameOverviewLogParser 支持 /sally/eventsally 请求的 event_id、field_id、party_no，在成功响应后标记活动出阵；支持 /sally/eventforward 更新点位。活动出阵期间保留活动上下文，避免 party/list 中原始待命状态覆盖；单场战斗 is_finish=true 且 is_event_finish=false 不视为活动结束，收到返回本丸或活动完成响应后解除出阵状态。失败的出阵响应不标记出阵。日志只读确认活动18505使用该接口。

### 2026-11-23 部队状况远征倒计时

部队状况卡片在远征结束时间下方显示“剩余：时:分:秒”，复用工作区每秒 Tick 更新文本，不每秒重建卡片；到期后切换归来状态，隐藏结束时间与剩余时长。

部队卡片默认展开部队一；归来时间和剩余时间共用同一文字样式（字号11、常规字重、灰色）。移除空地图行，缩小卡片内边距、行距及最小高度，减少顶部留白。

### 2026-11-23 内番结算双列

内番结算结果改为两个独立列，按工作类型展示两项属性。不变用属性名加减号、增长用属性名加上箭头，数值仅显示已提升值/可提升总量；满值底色按单项判定。客户端DutyService的up_type顺序经只读核对为机动、防御、侦察、生存、打击、冲力，类型4应映射生存；汇总及搜索同步使用此映射，存量记录无需改写即可按新格式展示。

内番结算的提升比例加中文括号，例如“防御-（2/17）”“生存↑（3/23）”。

内番结算增长项改为绿色显示“属性+实际增长量（已提升/可提升）”，例如“生存+1（3/23）”，不再使用箭头；绿色复用明暗主题的成功色。

### 2026-11-23 活动关卡字段修正

真实战术强化eventsally请求使用event_field_id而非field_id，且位于Data:[表单]末尾。请求解析同时保留两种字段，并优先读取event_field_id；测试使用带URL、中文日志边界及方括号表单的真实格式，覆盖后续party/list与sally待命补丁。此前只支持field_id会忽略活动出阵。

部队状况与状态总览的远征完成文案统一为“远征归来”，减少状态行宽度。

### 2026-11-23 全量活动名称对照

从客户端event_master和event_field_master生成GameEventCatalog.json，当前包含249个活动编号和929个关卡，保留来源SHA256。使用tools/extract_game_event_catalog.py --cfg-dir <已解码表目录>刷新；脚本拒绝重复键、空名称及无效活动引用。GameEventNames只在默认扩展展示时转换“活动 编号-关卡”，部队状况、状态总览和收获记录共用映射，旧记录无需迁移。未知活动保留编号，已知活动缺失关卡名称时保留关卡编号。部队卡片悬停显示原始编号。完整对照不代表所有活动机制或流程已适配。

部队卡片长活动名称按按钮实际可用宽度自动换行并居中；内容最大宽度跟随按钮尺寸减去内边距与边框，避免长文字撑宽后被裁切。标题、状态和时间同样使用卡片可用宽度，去掉固定174宽度上限。

部队卡片内容容器统一水平居中，避免按钮模板横向容器在拉伸模式下将短内容靠左排列；选中、未选中及长名称换行均保持卡片中心对齐。

内番总览属性进度改用已提升值/可提升总量：静态刀剑表的属性_up为总量，个体属性_up为剩余量，两者相减得到已提升值。进度条按同一比例绘制，剩余为零保留绿色MAX，零总量显示0/0及满进度；缺失或异常数据不回退到面板数值。

### 物品获取名称静态对照

物品获取记录按客户端ItemConst及ItemData.getRewardName的类型分发，嵌入2541条类型与编号名称映射，覆盖消耗品、刀剑、装备、景趣、特殊语音、点击特效及资源，货币类型4/50分别为小判/甲州金。工具extract_game_item_catalog.py保留来源哈希；未知编号保留原文。旧未知物品按类型和ID重新展示名称，记录去重纳入类型以防跨类别碰撞。

### 收获记录筛选布局

收获记录顶部刀剑、物品、内番合并为下拉选择，默认物品，选择后同步表格、搜索提示及内番内容；全部时间按钮移至第二行日期筛选最左侧。收获物任务测试的日志预期同步现有方括号后空格格式。

收获筛选区统一38逻辑像素高度，操作按钮统一100宽；移除类别下拉框模板外层额外内边距，使可见边框与搜索及日期输入框同高。

类别下拉框宽度同时统一为100，与操作按钮同为100×38逻辑像素。

### 锻刀获取记录及公式

收获类别下拉框与按钮统一15号字体、主题半粗字重、1.2边框及主题配色。新增成功锻刀领取与快速锻刀、十连领取记录，按账号与工坊关联成功开始请求的木炭/玉钢/冷却材/砥石配比，来源展示公式；未观察到对应开始时标注公式未读取，不借用其他工坊或全局最后公式。个体编号稳定去重，已保存公式不被缺失公式的重读覆盖。

按用户最新要求，锻刀获取及公式统一采样/record响应的history个人履历，忽略world与like；按账号及record_no去重，时间使用履历created_at转北京时间，材料顺序为木炭/玉钢/冷却材/砥石。移除开始请求公式关联及领取响应单独建记录，缺失材料标注公式未读取。游戏打开个人锻刀履历后产生响应才能采样；已用2026-11-24真实响应核对98条个人履历及重复读取去重；created_at为履历时间，宗三为11-23 12:38:28，与23:49:24领取时间不同。

按用户最新要求，锻刀收获仅从成功领取、加速领取或即时完成响应中明确返回的刀剑ID及个体编号生成，按账号和个体编号去重，时间使用响应时间。停止履历导入与公式存储展示，旧履历导入记录在加载时过滤；本地已撤回98条履历导入并保留实际成功领取的宗三左文字。

### 2026-11-24 内置本丸页面设置与业务数据分开保存

部队与刀剑列宽、列顺序、显示项由MATR内置UI管理，保存在config/honmaru/ui；内番和收获记录保存在config/honmaru/default/harvest，账号快照保存在default/snapshots。本次仅手动迁移本机数据，不增加自动迁移、旧目录回退或兼容逻辑。

### 2026-11-24 收获类别文字按整个选择框居中

局部调整收获类别下拉框主题模板，选中文字横跨内容列和箭头列并移除左偏移，按整个框居中，箭头保持靠右。

### 2026-11-24 本丸功能导航拖动排序

四个功能入口改用可排序列表，复用主页任务拖动的插入位置指示和移动动画；展开和收起导航均可拖动，同步数据按钮固定。顺序保存至config/honmaru/ui/navigation-order.json，加载时忽略未知与重复入口并补齐新增入口。拖动仅允许在来源列表内部排序，避免任务与导航交叉接收索引；排序期间保留选中入口及页面实例。 导航内容呈现器保留PART_ContentPresenter模板名称以命中主题的透明选中背景规则，避免深蓝默认选中底色叠加。

### 2026-11-24 收获记录移除横向滚动条

收获记录的刀剑和物品表禁用横向滚动，来源列继续按剩余宽度自适应；内番表原已禁用横向滚动，竖向滚动保持自动显示。

### 2026-11-26 收获记录日期与时间筛选

收获记录起止范围显示单个日期时间筛选框；选择日期后自动打开对应的24小时制时间滚轮，应用后在同一框内显示日期和时分。再次打开筛选框的日期面板可重新选择时间。未选时间时，开始日期从当日零时起、结束日期包含整日；清除日期时同时清除对应时间，全部时间会清除日期和时间。物品、刀剑及内番筛选和数据汇总共用精确时间边界。

### 2026-11-24 本丸功能入口右键停用同步

导航入口右键可停用或启用，停用入口变灰但仍可点击查看与拖动。手动及自动读取完成后跳过停用页面，保留独立深拷贝快照，重启或设备切换后仍显示停用前的数据。停用状态保存在config/honmaru/ui/paused-pages.json，快照保存在config/honmaru/default/snapshots/paused-pages。停用收获页仅加载原有记录文件，不从快照重新导入已清除记录；启用后使用当前快照恢复更新。停用不影响其他启用页面的同步。

### 2026-11-24 本丸界面偏好合并为单个配置文件

本丸界面偏好统一保存在config/honmaru/ui.json，分为NavigationOrder、PausedPages、TeamColumns、SwordColumns。读改写使用共享锁和临时文件原子替换，更新一个分区时保留其他分区。移除旧目录及刀剑旧列格式的读取；仅手动迁移本机设置，旧ui目录归档到backup。业务记录与停用快照仍按原路径管理。

### 2026-11-24 任务奖励来源识别

游戏日志确认任务领取使用/mission/reward，成功响应item数组含四种资源各300；解析器同时识别/mission/reward与/mission/rewards为任务奖励。收获页重新读取已确认来源时，按同一响应标识和时间替换原未知记录，避免来源修正后重复新增；不将其他未知记录统一改名。

### 2026-11-25 刀解清仓许可名单选刀

刀解清仓新增默认关闭的许可名单开关，switch 的两个 case 仅覆盖 D_SelectAllowedSwords.enabled 与 D_ClickDisassembleSelectAll.enabled。所有选刀回路经过 D_SelectSwordsHub。现有 ForgeDisassembleSelectAction 增加 mode=clearance，未传入时保留日课缺口选刀逻辑；不新增 custom action。清仓先按刀种筛选，清理遗留选择并隐藏保护刀剑，从顶部逐行选择名单内刀剑，每次点击后核对计数和行状态。多页沿用日课底部颜色，短列表补充连续空白识别。选中不足30把仍提交；零选中时先读取容量，有空位才领取邮箱，无空位或名单为空正常结束。截图或识别异常不得作为正常清仓完成。

识别依据来自用户提供的三张1280×720截图；回归测试保存其列表边框色带，不依赖临时截图路径。纯 pipeline 需重复实现刀名字形归一、逐行状态与结果数量校验，因此扩展已有 custom action。

验证：18项定向测试覆盖用户截图色带、残行排除、容量分流和开关路由；统一入口须识别刀解标题，避免遮蔽未关闭的筛选弹窗。清仓翻页保留超过一整行重叠，日课参数不变。桌面构建通过。原完整测试工程存在既有 GameItemNames 类型歧义，定向测试通过临时离线项目执行；未连接游戏实机运行。

### 2026-11-25 刀解选中闪光导致清仓失败

实机日志19:40:22选中小夜左文字，19:40:24因整块列表未能达到像素完全一致而失败；失败截图已是1/30，差异集中在右侧资源闪光区域，并短暂遮挡相邻行右边框。按用户要求删除稳定等待，直接截图确认目标行选中状态和数量。行定位改用左侧外边框及绿色标记，既有日课模式不变。新增失败截图色带回归，确认第二把同名刀剑仍被识别为独立未选行。19项定向测试通过。

### 2026-11-25 刀解清仓领取邮箱后回顶确认

19:51实机在刀解后成功领取邮箱，返回列表时回顶手势结束后的首帧滑块偏移仍为10，立即判失败；随后截图偏移为2。回顶改为单次手势后的结果确认，识别到顶部立即继续，不比较连续帧，不重复拖动。真正未到顶时有限观察后报错并记录偏移。新增过渡帧和直接到顶的回归测试。

### 2026-11-25 移除刀解清仓回顶结果检查

按用户要求保留单次回顶手势，随后直接进入选刀；删除回顶后额外截图、轮询和失败判定及对应测试。仍保留点击后的选中标记与数量确认。


### 2026-11-29 许可名单迁移与日课失败出口

许可名单统一由 SwordAllowListService 维护。启动时将旧全局或 instances/default.json 的非空名单复制到缺少该键的已有实例；实例已有选择保留。复制前备份目标实例文件，临时文件写入、读回校验后原子替换；来源保留，失败下次启动重试，重复执行不覆盖实例。普通全局配置迁移不得删除旧 AllowListSwords。实例配置保存采用临时文件校验后替换，失败向调用方报告，SetValue 恢复内存旧值。

合成、日课刀解及刀解清仓通过任务所属处理器读取实例名单。名单缺失、null 或空列表统一初始化为原设置页的 16 把默认刀剑，并写入实例配置；设置页使用相同服务，不依赖用户先打开设置页。上锁刀剑排除规则继续由各任务原有流程执行。

日课刀解入口改用 DT_RouteDisassemble；DT_ForgeSkipCurrentRun 同时清空刀解和锻刀路由，只跳过本轮，不写今日完成台账。防止选刀失败回本丸后被未完成的刀解入口再次派回。入口每轮重设路由。

### `logistics.instance-runtime-state`

后勤检查倒计时、最早完成时间及合法等待窗口由每个 MaaProcessor 独立持有。新运行开始、运行结束、取消及释放时替换状态对象，同一队列切换任务与执行器重连保留状态。动作捕获状态引用，迟到写入和 finally 清理仅影响旧对象。恢复监控只读取本实例等待窗口，掉落与资源日志动作同步按执行器严格解析归属。保留 ResolveOwnerProcessor 的既有行为；状态解析失败记录警告，计时识别允许检查，不向当前选中实例写入。pipeline 与配置格式不变。

验证：LogisticsIsolationTests 覆盖独立倒计时、完成时间、窗口、旧状态迟到操作和并行更新；真实双实例游戏流程尚未验证。

本次验证：后勤隔离、时间计算及两个资源动作动态编译共 26 项测试通过，桌面构建通过。全量测试记录 517 项通过、134 项失败，随后因持续未结束被终止；失败涉及路由资源断言与 SukiUI 初始化等，详见本地 temp/logistics-full-tests.log。该全量结果不能视为通过。

## 旧活动页面与内联布局边界（2026-12-02）

取消旧活动自动迁移为综合入口，保留旧活动新增入口与原选项列表。已有自动转换项依据本实例的迁移前备份恢复，并保留当前通用设置；新建综合任务继续独立使用。非内联下拉框恢复原宽度与换行规则，仅内联下级固定同排；本丸后勤三开关恢复实际 switch，排列在刷新间隔之前。此前相关布局和自动迁移描述由本节取代。

内联下级的连续复选框也复用 `AddOptionsWithCheckboxGrid`，随容器宽度调整列数；普通选项、滑动开关和复选框的内联分支均接入。非复选框仍走原有内联布局，不重排配置或改变执行参数。

后勤子页面的例外：远征的派遣前校验编队、长期远征计划，以及内番的自动使用堆肥、联动本丸刀帐、自动刷取内番服、耕作加成满值时跳过内番均声明为 switch，复用原生滑动开关；迁移保留当前状态与下级配置。

当前控件规则以 `选项控件使用规范.md` 为准：按显示名称四字以内 checkbox、超过四字 switch，真正多选及已指定的后勤例外保持；此前全量转换为 checkbox 的说明由本条取代。所有关闭覆盖回归真实 No case，不依靠 checkbox 的关闭覆盖扩展。

连续复选框按各项自然宽度流式排列，空间不足时自动换行，避免最长项迫使整组退为单列。内联下拉框使用统一比例标签列与输入列，保留间距并保持同排；非内联下拉及远征、锻刀专用布局维持既有规则。

普通内联文本输入框与内联下拉使用相同的比例列及标签间距，输入左边缘统一；远征专用布局及非内联输入维持原规则。全局“卡死重启”保留配置键，显示为“无响应时自动重启”，资源类型恢复 switch，兼容已保存的复选框状态。

活动综合选择器显示名称改为“选择活动”，配置键同步改为 A_选择活动。尚未正式发布，不保留旧键兼容。

“选择活动”中的七个显示名称统一使用用户指定的官方活动名称，case 的内部入口标识及独立任务简称保持不变。

选择器配置键最终统一为“选择活动”，七个 case 的 name 使用官方活动名称，移除选择器及 case 的重复 label；运行解析将活动名称映射到现有 pipeline 入口。之前 A_选择活动 及英文 case 标识的描述由此取代，不保留旧键兼容。

活动选项与解析名称“对大规模战强化训练”统一更名为“对大规模战强化计划”。

## 当前活动自动识别（2026-12-02）

活动综合的选择活动新增“当前活动”，继续保留各活动内联配置及已保存值。`ActivityDetect.json` 使用既有六活动 IsEventPage 参数和公共导航、中断处理，识别阶段不执行专属玩法。百鬼迎击暂不自动识别。队列在执行前识别成功后克隆快照、补齐对应活动默认值，再调用 `MaaProcessor.CreateNodeAndParam` 合并配置；不修改 UI 选择与存档。重复运行沿用该队列项首次识别结果，新启动重新识别。识别失败提示手动选择。

`MaaProcessor.GetActiveTaskDefinition` 在执行期间返回已解析的快照，供目标 PT 和目标刀剑识别读取；结束及取消时清理。工作记录处理“当前活动识别”运行时归属行，仅更新当前同名记录，不向等待队列追加重复活动定义。

验证：六活动配置快照隔离、默认值补齐、百鬼迎击排除、同名队列项工作记录归属及识别参数与现有资源一致；游戏内实际识别和导航待实机验证。

当前活动识别结果读取修正：Node.PipelineNode.Succeeded 顶层 name 是来源枢纽，必须使用 node_details.name 获取实际命中的活动。22:09 实机日志确认百鬼强化模板命中且框架任务成功，旧字段读取导致应用误判未识别。

活动名称按用户更正统一为“对大规模作战强化计划”，同步选择活动、运行解析及游戏活动目录。

## 复选框自适应列数（2026-12-03）

连续复选框采用等宽自适应列：普通项每列门槛120 DIP、内联项100 DIP；列数上限为当前组选项数量，宽度足够时可超过两列，保持竖向对齐。



连续复选项按标签字数估算列宽，每字14 DIP，加上复选框、附属图标和间距；同组取最大宽度并按实际可用宽度计算列数，不设两列上限。

## 发布原生库固定加载路径（2026-12-03）

`CoreLibraryLayout.targets` 将 NetBeauty 搬迁的原生库恢复到清单声明的运行时目录，并为依赖清单 `native` 中实际存在的库写入 `localPath`，保留 Windows 和 macOS 的标准运行时目录，避免宿主只在根目录寻找 SkiaSharp 等原生库。普通构建中不存在的资源不修改；`runtimeTargets` 沿用宿主按 RID 选择的规则。Windows 打包检查所有 `native` 路径与文件，并要求存在 SkiaSharp。保持启动检测顺序及重复原生库清理逻辑。

验证：桌面项目构建、Windows Release 发布及 macOS arm64 自包含交叉发布成功；Windows 按打包规则删除重复原生库后，SkiaSharp 静态初始化成功，宿主跟踪确认搜索标准 native 目录。当前安装目录依赖清单备份后补齐 native localPath，初始化验证成功。macOS 未进行设备启动验证。

内联复选框容器不再额外增加左右各10 DIP外边距，沿用已有内联边框留白；按标签字数计算列宽时基础占用缩为36 DIP，减少重复留白导致的单列。

分组任务重排：`AddTaskItemGroupViewModel.ResetItems` 先把传入序列保存为列表，再清空原集合，防止排序的延迟查询读取到已清空的集合，导致常规任务消失。

多选组（如刷花回气的刀剑筛选）同样按标签宽度估算自适应列数，避免单列拉伸后的控件测量值造成列数锁定；直接使用布局内部宽度，不重复扣除外边距。

多选组外层宽度修正：仅单 case 复选项参与连续复选框分列，多 case 组选项独占整行并拉伸，避免外层靠左收缩使内部列数一直为一。增加真实 Avalonia 布局回归，覆盖宽窄切换与同排位置。

多选组列宽改为实际自然宽度：各复选项靠左排列并测量主题与字体所需宽度，代替按字数附加固定预留空间。完整16项在300 DIP宽度下至少三列，100 DIP时一列，恢复宽度后重新分列。

## 工作记录多实例打点隔离（2026-12-04）

所有内置与资源自定义动作、识别器通过实例上下文包装器注册，在框架回调线程内绑定真实执行实例的日志标识；退出或异常时恢复原上下文。资源扩展的缓存对象仅作为类型原型，每个执行器注册独立对象，避免修刀捕获信息等成员字段跨实例共享。内置扩展保留原有构造参数与对象。

远征派遣的待记录部队改为对象成员，移除按当前页签读取地图或写日志的回退；修刀前缀仅从执行器所属处理器的活动任务读取。工作记录仍统一展示与保存，按实例标识聚合；只有配置在输入日志中唯一对应一个实例时才补全旧日志的实例标识，多实例来源不明的记录不猜测归属。

验证包括同配置同名任务交错、状态独立收尾、旧日志兼容、回调上下文并发隔离与异常恢复，以及资源动作动态编译。游戏内双实例并行验证仍需进行。

## 多本丸数据隔离与实例绑定（2026-12-04）

本丸页面左上选择器仅决定查看对象；管理入口支持新建、改名以及将当前实例绑定到所选本丸。仓库与刀帐未保存时提供保存、放弃、取消。工作记录页可切换本丸。运行日志记录实例启动时绑定的本丸标识，改绑不迁移已标记的历史。未标记的旧日志和快照按当前实例绑定解析，未绑定或缺少来源的记录归默认本丸。运行列表、活跃日期、日报和月报按本丸筛选。旧版跨本丸归档按原始片段拆分，保存时固定归属，清空仅影响当前本丸。窄窗口选择器独立成行。

`config/honmaru/default` 原地保留，其他本丸使用固定编号目录。`profiles.json` 保存名称、可选游戏 UID、实例绑定和显示选择，不替代既有迁移清单。所有资源配置的本丸数据键统一进入 HonmaruDataStoreService；每轮任务及原生自定义回调均固定实例绑定的数据上下文，页面刷新显式使用显示档案。草稿按本丸和实例分离，同本丸同类采集互斥。识别完成时若查看其他本丸，保留成功草稿以便返回后手动保存；未保存编辑不承诺跨进程恢复。

更新数据保存动作显式从执行器实例解析绑定本丸，并在写入正式仓库或刀帐数据前重新建立本丸作用域。MaaFW 原生自定义动作回调可能不继承任务链的 AsyncLocal 上下文；若直接通过全局配置入口写入，数据存储会落到当前显示本丸（常见为默认本丸）。

插件读取固定采集设备与本丸，首次关联 UID 需手动确认，冲突拒绝保存；无插件仍可管理、识别仓库与刀帐。插件读取期间禁止改绑，快照、收获与暂停页面缓存均在所属本丸目录。首次未关联时自动读取仅提示手动确认，不循环弹窗。

验证包括档案和 UID 隔离、绑定锁定、并发上下文、数据迁移兼容、快照目录、草稿路径及资源动作动态编译。未升级依赖或资源版本；双实例游戏采集及私有插件实机行为仍需验证。

### 多本丸管理外观与本丸视角（2026-12-04）

本丸页头改为独立 HonmaruHeaderView：选择框和管理按钮与页签处于同一布局行，内容页签使用 NoTabs，不再按固定窗口宽度拆成两行。管理、新建、改名、未保存提示与账号确认统一使用 SukiMessageBoxHost 与 SukiMessageBox 窗口，沿用现有清空仓库弹窗风格。管理内容以所选本丸为主体列出所有绑定实例，并从实例列表选择要绑定的对象，不依赖顶部当前实例页签。

本丸页头选择框收紧为 130×32 DIP，管理按钮同为 32 DIP 高；四页签恢复显式 TextBlock 20 DIP 字号，避免字符串 Header 受到主题字号覆盖。管理弹窗在档案已关联 UID 时显示可复制的游戏账号。

本丸下拉恢复主题标准高度（最小45 DIP），保留130 DIP宽度和紧凑管理按钮；管理弹窗的本丸名称与游戏账号使用同一行，绑定提示与实例选择同一行。

管理交互增加页头加号新建本丸；管理弹窗支持改名、关闭和经确认删除非默认本丸及其数据目录。实例绑定改为编辑模式，可增加绑定或单独解绑，运行实例不能解绑或删除所属本丸。游戏账号关联可在管理页解除；插件页面发现已保存快照账号与关联账号不匹配时提供同一解绑入口，解绑只清除 UID 关联并保留现有本丸数据。

新建入口移入本丸下拉列表末项；实例绑定增删结果与运行限制原因显示在管理弹窗内。管理弹窗解除账号关联后立即移除账号行，避免必须关闭后重开才能看到更新。

管理列表仅展示索引中显式绑定的实例。默认本丸的隐式回落实例不作为显式绑定展示，并提示未绑定实例仍使用默认本丸，避免解绑后因默认路由而看似仍绑定。

加减按钮的文字内容显式设置水平、垂直居中并清除内边距。页签相对整个本丸页面标题区居中；窄窗口时移到选择控件下方并仍保持居中，防止与左侧控件重叠。

本丸页卡片统一使用与主页相同的 GlassCard，响应主题与玻璃透明度设置；工作记录移除固定深灰正文与标题色，使用 SukiText 保证深色主题可读性。

工作记录使用局部主题画刷：亮色正文保留 #475467、资源文字保留 #527A68；暗色分别使用 #CBD5E1 与 #9AC7AE，通过动态资源随主题切换。

明暗切换保留当前预设或自定义主题色，不再重新使用启动默认蓝色；界面设置的主题色回调只更新选中状态，避免重入与反复替换选择列表。涉及 SukiUI/Theme/Index.axaml.cs 与 GuiSettingsUserControlModel.cs。

### 工具页玻璃卡片（2026-12-04）

锻刀计算、剪影识别和经验查询页面的内容卡片统一使用 `GlassCard` 与 `SukiGlassCardBackground`，跟随主页透明玻璃主题；输入控件及表格内部样式保持原样。

### 内番刀帐联动按实例绑定读取（2026-12-04）

自动选择待刷内番服刀剑与内番服识别结果回写刀帐时，均通过执行任务器定位实例，并显式使用该实例绑定的本丸数据，避免依赖界面选择或隐式当前本丸上下文。

### 本丸数据读取与同步设置按实例保存（2026-12-04）

自动读取开关、读取间隔、自动同步仓库开关和同步间隔保存到当前实例配置；切换实例时设置页刷新，并显示当前实例。后台轮询读取当前实例设置，自动仓库同步从该实例绑定本丸读取最新快照。不兼容旧 `appsettings.json` 全局设置；已清除开发与安装目录中的旧键，用户需按实例重新设置。

任务启动初始化异常时清理预先排入的连接检测队列并恢复空闲状态，记录真实初始化异常和提示，避免保存实例配置失败后永久显示运行中。

### 收获记录起止时间显示（2026-12-05）

`HarvestRecordsView.axaml` 的开始和结束时间框显式设置 `Padding="0"`，避免 GlassCard 默认上下各 20 像素内边距挤占 38 像素高度，使选中的日期与时间正常显示。

### 收获记录按类别清除（2026-12-05）

`HarvestRecordsView.axaml.cs` 的清除操作只删除当前类别的全部记录：刀剑页删除刀剑记录，物品页删除物品记录，并将其他类别的记录保留到原存储文件。确认提示明确显示类别；内番继续独立清除，搜索与时间筛选不缩小清除范围。

### 部队状况增量数据来源（2026-12-05）

独立读取器 `GameOverviewLogParser.cs` 补充编队更换、解散与活动续战的成员表解析，战斗结算从己方 `result.player.party.slot` 合并持久状态，演练不写入临时损伤。继续使用原日志文件与实例读取调度，无需返回本丸才刷新。

### 运行中调试文件维护（2026-12-05）

新增 `DebugLogMaintenance`，启动后和每五分钟后台清理一次，框架日志切块后合并触发检查。框架根目录备份与根目录、on_error、vision、sword_drop 中的截图保留三天，debug 总量超过 200 MiB 时按文件修改时间从旧到新清至 150 MiB；活动日志、过渡日志、应用日志与业务文件不作为删除候选，目录链接不遍历。无法回落时报告剩余体积；文件失败记录原因并继续。后台维护、切块和导出文件收集共用互斥锁，退出取消并等待维护结束。应用日志原有轮转规则保持不变。

### 活动结束时间 OCR 空格兼容（2026-12-05）

`ActivityGoalPtSettings` 接受完整日期与时间之间省略空格的 OCR 文本，按日期和时间捕获组标准化后解析。实际日志中的 `2026-12-1005:00:00` 可正确解析；完整字段、真实日期与唯一时间要求保持不变。

### 齿轮子页面复选框自适应多列（2026-12-05）

TaskOptionGenerator.AppendGearIcon 将连续、无独立说明且无下级选项的单项复选框交给现有自适应网格，使日课四类奖励随页面宽度自动排列。保持原选项顺序与存档，刀种筛选专用布局沿用原实现。


### MuMu 多实例恢复与 ADB 重连（2026-12-05）

`RestartGameAction.cs` 的 MuMu 恢复改为按实例索引调用 shutdown，通过 info 明确确认目标进程退出后才启动，不再按名称批量结束 MuMu 进程。缺少控制入口、索引或退出确认时停止恢复，避免干扰其他实例。网络 ADB 检查失败后主动 connect，再验证 shell 响应；保留失败详情，并在任务日志中区分实例未退出和 ADB 未恢复。新增隔离状态和重连顺序回归测试。原生 MaaFW 截图重连内部的共享 kill-server 行为尚未修改；本次不涉及原生库升级。


### 多实例 ADB 服务隔离与恢复状态确认（2026-12-06）

同一处理器的 Pipeline 与监控在消耗恢复次数前互斥。恢复期间跳过截图探测，结束后重置监控并丢弃过期探测。Windows 上 MuMu 按实例关闭超时且 ADB 仍不可用时，只有关闭前后实例编号、本机 ADB 地址、PID 一致，且启动时间和同一安装目录的 MuMuNxDevice.exe 路径核实后，才结束该单一进程。仍须确认控制台报告退出才重新启动。

依据 MaaFW 5.16.0 源码提交 11ea6b57fdd50322a462a3d39d77f110a8326335 的 Connection::parse、UnitBase::parse_command，所有控制器通过 command.KillServer 将共享服务重启改为目标设备断连；USB 使用目标 reconnect。保留既有 extras 与其他命令。应用连接回退同样避免重启其他实例使用的服务。offline 恢复先清除目标传输连接再 connect，并验证 shell；无回调先检查连接，避免误判整机卡死。模拟器 restart 命令成功提交后，ADB 未恢复不再触发 shutdown；保留模拟器并明确报告 ADB 失败。就绪窗口90秒，目标进程退出观察45秒，记录 MuMu info 的退出码、输出与未知状态并兼容 BOM。此条替代12月5日关于共享 kill-server 尚未处理的当前状态说明。

源码依据：source/MaaAdbControlUnit/General/Connection.cpp、Base/UnitBase.cpp、Manager/AdbControlUnitMgr.cpp。新增 offline、配置覆盖保留及异常状态回归验证。尚需双模拟器实机验证，未操作测试运行区。

验证记录：110项定向测试通过；Windows 桌面构建、win-x64 Release 与 osx-arm64 交叉发布通过。使用模拟 ADB 可执行文件和当前 MaaFramework.dll 创建两个原生控制器，连接与截图均成功；让目标监控连接退出后，捕获到的恢复命令只含该设备 disconnect/connect，无 kill-server，也未触及另一个模拟设备。测试未连接或操作真实模拟器。Windows 发布同步271个文件并恢复既有四线程 OCR 补丁。


## 内联输入框自然宽度（2026-12-13）

`TaskOptionGenerator.CreateStringInputControl` 中，疲劳处理等 `InlineLabel` 文本输入框使用右对齐并保留 120 DIP 最小宽度，按内容适配而不拉伸占满剩余空间；远征专用输入框布局保持原样。


疲劳阈值输入框最终改为与普通下拉框一致的 5:6 比例列，在右侧控件列内显示并随面板自适应，不再按短数字内容决定默认宽度。

### 活动选择顺序

活动综合的下拉框按活动类型排序，保留资源索引和联队战内部名称，显示联队战 / 联队战 海边之阵。

### 自动选择活动与独立配置（2026-12-15）

新建活动综合任务默认开启「自动选择活动」，「选择活动」始终可编辑具体活动。旧版「当前活动」迁移为开启，固定活动迁移为关闭。TaskLoader 在索引校正前迁移旧选择，八项原共有选项及齿轮设置首次按活动深复制。当前编辑活动使用任务顶层选项，其余六套由 MaaInterfaceTask.inactive_activity_options 按入口保存。TaskOptionGenerator 切换时刷新控件，ActivityTaskResolver 在运行副本中使用同一切换方法，MaaProcessor 识别失败时提示关闭自动选择后手选。保留原有活动专属选项、重复运行识别结果和任务流程。支持目标 PT 的活动将「达到目标PT后跳过任务」及其齿轮紧接在「选择活动」下方，其余设置在同一面板按下拉框、开关、复选框的顺序平铺，组内保持原顺序，复选框共用底部自适应网格。仅移除选择活动的外层缩进和边框，保留各项自己的齿轮、内联设置和原存储结构。「自动选择活动」的编辑提示仅在开关旁的问号中显示。活动综合的秘宝之里固定勾选自动行军，旧配置在拆分后单独修正。战术强化训练允许编辑并保存该选项，不改变实际出阵。

## 安卓江户路线状态

安卓 Agent 直接编译 `EdoActionSelectAction.cs`。仅在 `MATR_ANDROID_AGENT` 条件下使用会话内状态，进程退出后重建路线。桌面沿用原有文件存储。升级时保留两种状态存储与共享路线判断。

## 刀装补充方式与旧配置迁移

`assets/interface.json` 在「补充刀装」齿轮内提供「补充方式」，默认使用部队记录。两种方式只覆盖 `enabled`，在固定的 `next` 中互斥启用 `EnterTroopRecord` 或 `EnterDirectAutoEquip`。直接装备关闭 `StopOnRemainingShortage`，两条路径共用 `VerifyEquipmentShortageTeamSelect`。刷收获物启用补充时关闭优先识别同一弹窗的 `HV_StopOnEquipmentPopup`，保留白山修刀和掉落确认分支。两种方式分别保存远程刀装开关，记录方式仅在开启一键装备时显示该开关。

`_src/MFAAvalonia/Extensions/MaaFW/TaskLoader.cs` 在补默认值前将原开关及其远程刀装设置移到记录分支，保留未勾选任务和活动综合未选中的配置。升级时保留 `_src/MFAAvalonia/Extensions/MaaFW/ActivityOptionMigration.cs` 中的名称转换和开关索引映射，地下城与活动综合的开关顺序相反。

## 本丸收获历史随游戏快照保存

桌面启动时在读取器可用时初始化本丸单例。手动和自动采集按绑定本丸及账号合并物品、刀剑和内番历史，遵守各本丸的停用设置，页面仅展示历史及处理手动清除。

涉及文件为 `_src/MFAAvalonia/App.axaml.cs`、`_src/MFAAvalonia/Services/GameOverviewDataStore.cs`、`_src/MFAAvalonia/Services/HarvestHistoryStore.cs`、`_src/MFAAvalonia/Views/Pages/ExtensionOverviewView.axaml.cs`、`_src/MFAAvalonia/Views/Pages/ExtensionOverviewView.PageState.cs`、`_src/MFAAvalonia/Views/Pages/HarvestRecordsView.axaml.cs`、`_src/MFAAvalonia/Views/Pages/DutyRecordsView.axaml.cs`。

## 桌面性能设置共享识别与操作时间

从 assets/resource/base/default_pipeline.json 的 Default 读取默认时间，仅在全局配置保存用户修改的字段。各实例加载资源时对未显式指定时间的 node 应用覆盖，空闲执行器在配置变化后重新初始化。恢复默认清除覆盖，不改写资源包。

涉及文件为 `_src/MFAAvalonia/Configuration/ConfigurationKeys.cs`、`_src/MFAAvalonia/Configuration/PipelineTiming.cs`、`_src/MFAAvalonia/Extensions/MaaFW/MaaProcessor.cs`、`_src/MFAAvalonia/ViewModels/UsersControls/Settings/PerformanceUserControlModel.cs`、`_src/MFAAvalonia/Views/UserControls/Settings/PerformanceUserControl.axaml`。

## Windows x64 全局 CPU OCR 推理线程数

性能设置允许所有实例共用 1～8 个 CPU OCR 推理线程，默认 4。启动时设置进程环境变量 MATR_OCR_THREADS，Windows x64 原生补丁在检测和识别会话创建时读取，保留关闭自旋。变更后重启应用生效，GPU 和 macOS 不受影响。

涉及文件为 `_src/MFAAvalonia/Configuration/ConfigurationKeys.cs`、`_src/MFAAvalonia/Configuration/CpuOcrSettings.cs`、`_src/MFAAvalonia/App.axaml.cs`、`_src/MFAAvalonia/ViewModels/UsersControls/Settings/PerformanceUserControlModel.cs`、`_src/MFAAvalonia/Views/UserControls/Settings/PerformanceUserControl.axaml`、`tools/patches/MaaFramework-6.1.0-rc.1-cpu-ocr-no-spin.patch`、`tools/verify_release.py`。

## 安卓共享日课和自定编队动作

安卓条件编译适配许可名单、按任务器保存的编队上下文、嵌入刀帐和识别接口。桌面仍使用原实例配置及点击记录。安卓与桌面共用日课进度服务。涉及文件见同名 JSON 的 android.daily-formation 条目。

安卓首次编队复用 SP_InitialFormation，按作战上下文保留进度。FormationContext 和 FormationFindSwordAction 区分独立预设与首次编队的不可选提示。

## 更新公告短链接

在更新提示与公告窗口中隐藏开头的 GitHub 默认标题，并将 GitHub 自动生成的 PR 署名显示为作者和可点击的编号，保留原文与下载交互。

- _src/MFAAvalonia/Helper/ReleaseNoteFormatter.cs
- _src/MFAAvalonia/Helper/VersionChecker.cs
- _src/MFAAvalonia/ViewModels/Windows/ChangelogViewModel.cs
- _src/MFAAvalonia.Update.Tests/ReleaseNoteFormatterTests.cs

### 刀帐形态筛选

刀帐的刀名列支持全部、普、极筛选，沿用刀名标记规则，与其他列组合筛选并显示已实装计数。刀种筛选保留 ToggleButton 和 Popup 多选交互，使用与其余列相同的 SukiUI ComboBox 外观，各列宽度独立。

刀帐行右键菜单可切换实装状态。未实装行按正常筛选条件显示，整行置灰锁定，不参与筛选计数、批量清空或扫描更新。按本丸单独保存未实装编号，默认全部实装，普和极可独立设置。自动扫描和清空立绘保留实装状态，内番服选刀与回写跳过未实装条目。

### 本丸刀剑名称补全

本丸数据、持有刀剑、总览、内番与收获记录共用 HeldSwordTableData.DisplayName。游戏资料缺名时按刀帐编号补名，181、183、185、187、191、193、195、197 标记为极，不推算缺失属性。
