# MATR 安卓端

安卓端沿用 MaaFwApp 上游界面和运行器，业务资源与 C# NativeAOT Agent 由本目录维护。MaaFwApp 源码保持独立，打包时使用固定上游提交。

## 首个切片

当前只接入「唤醒本丸」。设置页中的「全局设置」由 MaaFwApp 原生 PI 页面呈现，选项对本应用的所有运行配置共用。唤醒任务先由 C# Agent 从 `MatrAndroidSettings` 的运行期 node 数据读取 `client_package`，再通过 MaaFramework 控制器的 StartApp 启动游戏；游戏画面识别继续复用 `assets/resource/base` 中现有的 `WakeHome.json` 与关联资源。发生原有重启分支时，安卓专用 C# 动作调用 StopApp 后再 StartApp。

## 构建 ARM64 测试包

需要 .NET 10 NativeAOT Android 工具链，以及已配置 MaaFramework 原生库的 MaaFwApp 上游源码目录。上游版本固定在 `upstream.json` 中。

```powershell
pwsh Android/build.ps1 -MaaFwAppPath <MaaFwApp源码目录> -JavaHome <JDK目录>
```

源码检出须位于固定提交；源码归档需在根目录放置 `.matr-upstream-commit`，内容为 `upstream.json` 中的提交号。构建时会把共享 `assets/resource/base` 复制到忽略的 `temp/android-build/`，本目录不维护共享资源副本。自定义 C# Agent 以 `linux-bionic-arm64` NativeAOT 编译，并由 MaaFwApp 配方放进 ARM64 APK。

首包目标为独立安装的官服客户端。真实手机上的游戏启动、C# 回调、识别结果与停止恢复尚待验证。
