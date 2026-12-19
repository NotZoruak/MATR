# MATR 安卓端

安卓端沿用 MaaFwApp 上游界面和运行器，安卓业务资源在 `assets/resource/android/`，本目录维护 C# NativeAOT Agent 和构建配方。MaaFwApp 源码保持独立，打包时使用固定上游提交。

## 版本来源

- MATR 资源版本取自 `assets/interface.json` 的 `version`。打包时写入安卓资源入口和「关于」的 MATR 版本，安卓模板无需单独维护版本号。
- 应用版本和「关于」的 MaaFwApp 版本使用 `upstream.json` 中的 `maafwapp_version`。升级固定提交时，在带完整标签历史的上游仓库运行 `git describe --tags --always <提交号>`，按上游 `GitVersion.kt` 计算并同步该字段。当前提交对应 `v0.2.2-113-g1736e50`，换算为 `0.2.3-alpha.113`。
- MaaFramework 版本由上游读取实际运行库版本。测试包的 `versionCode` 仍按构建时间递增，用于覆盖安装和资源重新解包。

## 任务与设置

常驻作战、活动综合和刷花回气在完成一圈时由 MATR Agent 通过 Focus 日志显示当前轮次，例如「[百鬼迎击] 完成一圈（1/99）」。轮次取当前任务的命中次数，总数取对应的 max_hit。无法读取时保留原提示。其他仅写文件的提示不在界面显示。

维护入口为 `assets/resource/android/interface.json`，任务片段放在同目录的 `tasks/`，安卓专属流程放在 `pipeline/`。构建时仅复制入口导入的任务片段，再与共享资源、桌面任务选项组装。日课片段保留在源码目录，不进入安装包。

- 唤醒本丸读取任务设置中的客户端类型，默认官服。
- 常驻作战默认重复 3 次，可开启同步后勤。出阵部队应设为休息。
- 活动综合先设置「重复次数」（默认 1），再手动选择七种活动之一。正常完成一轮后继续，触发提前停止条件时直接结束。
- 刀解清仓与桌面端一致，默认关闭「仅刀解许可名单内刀剑」。关闭时会按刀种全选，运行前请锁定要保留的刀剑。
- 习合搓糖沿用桌面规则，不使用刀解/合成许可名单。
- 刷花回气复用桌面筛选、排序与选刀动作。重复次数按恢复至 100 并卸装的刃数计算，默认 1 次。
- 本丸后勤读取「任务设置 → 后勤配置」下的远征、修刀、内番，无独立选项。长期远征需提前将临时记录槽更名为「远征」。内番不联动本丸刀帐。

各运行配置共用任务设置。许可名单与掉落播报按刀种独立多选，名单从共享名册生成。掉落播报默认不勾选任何刀剑，选中后通过 MaaFramework 的界面日志显示。

## 品牌图标

图标源为 `assets/resource/logo/MATR.png`。按 [MaaFwApp 接入说明](https://github.com/Aliothmoon/MaaFwApp/blob/1736e50deef562dc7bc0addf7c232a64897b55ac/INTEGRATION.md) 在构建配方设置 `app.icon`。上游生成 `ic_profile_launcher` 和启动画面资源，普通与圆形图标保留原图透明背景。白色通知小图标单独使用 `assets/resource/android/branding/ic_notification.xml` 中的 24dp 透明矢量图。

`build-profile.init.gradle` 将构建目录中的品牌资源叠加到原生资源。覆盖各密度的启动器回退图标、`ic_notification` 和 `ic_progress_tracker`。普通通知小图标按系统规则使用单色轮廓。实时通知和设置预览默认使用项目 PNG，用户选择自定义图标时仍尊重该选择。无需修改 MaaFwApp 仓库。

## 构建 ARM64 测试包

需要 .NET 10 NativeAOT Android 工具链，以及已配置 MaaFramework 原生库的 MaaFwApp 上游源码目录。上游版本固定在 `upstream.json` 中。

```powershell
pwsh _src/MATR.Android/build.ps1 -MaaFwAppPath <MaaFwApp源码目录> -JavaHome <JDK目录>
```

默认 APK 输出到仓库的 `dist/`，文件名包含构建号；使用 `-OutputPath` 可显式指定位置。中间资源、Agent 发布文件和品牌资源留在 `temp/android-build/<构建标识>/`。完整目录约定见 [贡献指南](../../docs/CONTRIBUTING.md#项目文件放置规范)。

源码检出须位于固定提交；源码归档需在根目录放置 `.matr-upstream-commit`，内容为 `upstream.json` 中的提交号。构建时会把共享 `assets/resource/base` 复制到忽略的 `temp/android-build/`，本目录不维护共享资源副本。自定义 C# Agent 以 `linux-bionic-arm64` NativeAOT 编译，并由 MaaFwApp 配方放进 ARM64 APK。

仅检查资源组装时可传入 `-ResourcesOnly`，返回临时 PI 目录。完整打包后执行 `python _src/MATR.Android/Tests/test_android_bundle.py <APK路径>` 检查包内任务、配置和名单。运行 `python _src/MATR.Android/Tests/test_sortie_repeat.py` 可在 Windows 使用调试控制器验证常驻作战和刷花计数，不需要连接游戏。
