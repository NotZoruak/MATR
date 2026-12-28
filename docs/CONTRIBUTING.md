# 贡献指南

本文件说明参与 MATR 开发需要遵守的规则，适用于提交 Issue、Pull Request 以及维护 fork 的开发者。只想知道怎么使用，请查看 [README](../README.md) 和 [用户手册](用户手册.md)。

## 反馈问题与提出建议

- 提交前先搜索已有 Issue，避免重复。
- 报 Bug 请给出复现步骤、预期结果和实际结果，并附上导出的日志压缩包；任务页面的「日志」卡片右上角可以一键导出。
- 提功能建议请说明使用场景和期望行为，不要只写一句想要什么。

Issue 表单会自动添加 `bug`、`enhancement` 或 `question`。维护者可使用 `needs-info`（等待补充日志或环境信息）、`needs-repro`（等待可重复的复现步骤）、`confirmed`（已复现确认）以及 GitHub 自带的重复、无效、暂不处理和适合新手等标签跟进。Issue 标签不参与版本公告分类。

Issue 可选填客户端和任务，创建或编辑时自动补充对应的 `client:` 和 `task:` 标签。更正选项后请由维护者移除旧标签。PR 也可以手动添加这些辅助标签，不影响公告分类。没有标签权限的贡献者可在 PR 正文注明建议分类。

## 开发环境

MATR 只维护一份共享代码，同时支持 Windows 和 macOS，不维护两套分支。

| 命令 | 用途 |
|---|---|
| `dotnet build _src/MFAAvalonia.sln` | 构建整个解决方案 |
| `dotnet build _src/MFAAvalonia.Desktop` | 只构建桌面端，日常改动的最低验证要求 |
| `dotnet publish _src/MFAAvalonia.Desktop` | 发布桌面端 |
| `pwsh tools/clean_build.ps1` | 清理构建产物 |
| `pwsh tools/pack_all.ps1 -Version vX.Y.Z` | 打包 Windows x64 与 macOS Apple Silicon 发布包 |

技术栈为 .NET 10.0、C# 14、Avalonia 与 MaaFramework。

## 项目文件放置规范

| 目录 | 放置内容 |
|---|---|
| `_src/` | 桌面应用源码、项目文件及其 `bin/`、`obj/` 构建输出 |
| `assets/` | 共享任务、pipeline、图像、模型与公告；不放测试日志或发布压缩包 |
| `_src/MATR.Android/` | 安卓 Agent、测试和构建配方，安卓资源在 `assets/resource/android/`，共享资源在 `assets/resource/base/` |
| `tools/` | 可重复使用的开发、校验、同步与打包脚本 |
| `docs/images/` | README、使用说明所引用的项目截图；问题现场截图随对应诊断资料保存 |
| `dist/` | 最终可交付的 Windows/macOS ZIP 和安卓 APK，保留带版本或构建号的完整文件名 |
| `temp/` | 构建暂存、解包日志、实验脚本及本地验证输出；按任务分目录，不向根目录散放 |
| `docs/` | 可追踪的用户手册、贡献指南和发布流程，以及本地设计、排查记录和工作笔记 |
| `_reference/` | 只读参考仓库，不作为项目源码或构建产物目录 |
| `runtimes/` | 本地部署依赖与原生运行库，保留现有加载布局 |
| `config/`、`backup/`、`debug/`、`plugins/` | 程序运行数据，按现有程序约定生成，不混入源码目录 |

- 根目录仅保留仓库说明与开发配置，不部署桌面运行环境。桌面构建直接发布到 `_src/bin/AnyCPU/Release/win-x64/publish/` 后打包，最终 ZIP 位于 `dist/`。
- 三平台最终发布包默认输出到 `dist/`；Android 的显式 `-OutputPath` 仍可指定其它交付位置。默认交付包统一保存在约定的输出目录。
- Windows/macOS 打包暂存分别位于 `temp/pack/windows/`、`temp/pack/macos/`；安卓每次构建暂存位于 `temp/android-build/<构建标识>/`。
- 新的诊断资料建议放在 `temp/diagnostics/<日期>-<问题>/`，一次性验证放在 `temp/experiments/<主题>/`，工作记录放在 `docs/worklogs/`。可复用脚本整理到 `tools/` 或对应平台的测试目录后再提交。
- 任务计划、发现记录、进度日志统一放在 `docs/worklogs/<日期>-<主题>/`，同一任务的 `task_plan.md`、`findings.md`、`progress.md` 放在同一目录，根目录不新增这些临时文档。根目录保留 `README.md` 和 `AGENTS.md`，贡献指南与用户手册位于 `docs/`。
- `temp/` 中现有工具链、NuGet/Gradle 缓存及固定路径的上游检出仍被构建脚本使用，清理或迁移前须先检查引用；不能把整个目录视为可随意删除的缓存。
- `dist/`、`temp/` 和运行数据不提交 Git；也不复制进发布包。目录迁移须同步修改构建脚本、说明文档及已知调用方。

## 桌面发布（维护者）

1. 将待发布改动通过发布 PR 合入 `main`，确认发布同步工作流已将远端 `develop` 快进到同一提交。无需提前修改资源版本号、窗口标题或创建版本公告。
2. 在该提交上创建并推送 `vX.Y.Z` 或 `vX.Y.Z-beta.N`。只有向官方仓库推送版本 tag 才会启动 [发布工作流](../.github/workflows/release-build.yml)。分支推送、PR 和手动运行均不触发打包。
3. 工作流以 tag 为统一发布版本，并行生成公告、桌面 ZIP 和 Android ARM64 APK。桌面打包只在暂存目录写入 `assets/interface.json` 的 `version` 和 `custom_title`，保留标题后缀，不回写分支。工作流重新读取两个 ZIP 的实际资源版本，并在目标系统上解压运行 `--identify`；Android 作业按同一 tag 写入资源版本和 `versionName`，以 release 构建类型（开启 R8）和现有固定签名构建，再独立执行 `aapt`、`apksigner` 与包内容校验。
4. 验证通过后会生成普通 Release 草稿，Windows ZIP、macOS ZIP 和 Android APK 作为同一版本的附件，共用同一份公告。公告由 GitHub 按合并 PR 自动生成，每个 PR 只对应一条变更；核对附件、版本范围、贡献者和正文，删除内部细节并按需补充说明。最后手动点击「Publish release」，测试版也不勾选预发布。发布后由 Mirror酱上传工作流把三个包上传到同一个 `MATR` RID，Android 使用 `android / arm64`，确认工作流成功且频道与 tag 一致。

Android 自动构建使用仓库 Actions secret `ANDROID_SIGNING_KEYSTORE_BASE64` 和 `ANDROID_SIGNING_PASSWORD`。前者是现有固定签名密钥文件的 Base64 内容，后者是同一密钥库的密码；工作流只负责还原文件，缺失或校验失败时停止，禁止自动生成新密钥。已有安卓发布包（包括早期 debug 构建类型版本）覆盖安装必须继续使用这套固定签名。

正式版汇总上一正式版以来的改动。测试版只包含上一版本以来的增量，首个测试版从上一正式版开始。日期取生成草稿当天的北京时间。自动生成的正文使用合并 PR 的标题，并按 PR 标签分类；发布前可在草稿中直接修改。PR 标题必须是面向用户的中文公告标题，同一个 PR 的多次提交不会拆成多条公告。

如需在打 tag 前离线预览，安装 `git-cliff==2.14.2` 后，在仓库根目录执行以下示例。预览读取起始 tag 到当前 `HEAD` 的提交，不查询贡献者账号，也不会创建 tag 或发布版本。

```powershell
python tools/generate_release_notes.py v1.1.0-beta.9 --preview-from v1.1.0-beta.8
```

本地复现需要 PowerShell 7、仓库指定的 .NET SDK 和 Python 3.12。首次编译 Windows OCR 补丁还需安装含 C++ 桌面开发组件的 Visual Studio 2022 或更高版本和 CMake 3.28 或更高版本。首次打包先执行 `pwsh tools/restore_patch_runtime.ps1` 恢复[固定版本的补丁](../tools/patches/README.md)，再执行 `pwsh tools/pack_all.ps1 -Version vX.Y.Z`。本地打包以显式传入的 `-Version` 代替 tag，两个平台打包结束后都会自动校验 ZIP。可以用 `python tools/verify_release.py vX.Y.Z --platform win-x64` 重新检查成品，macOS 包使用 `macos-arm64`。在对应系统上追加 `--smoke` 可验证启动。

## 分支与 Pull Request

完整的分支模型、命令和常见误区见 [分支流程.md](分支流程.md)。贡献者需要知道的是：

- 默认分支是 `develop`，日常改动和外部贡献都向它提交 PR。从最新的 `develop` 创建 `feat/*`、`fix/*`、`refactor/*`、`chore/*` 或 `docs/*` 分支，普通 PR 使用 Squash 合并。
- `main` 只接受本仓库的 `develop` 发布 PR 和 `hotfix/*` 紧急修复 PR，使用 Merge commit。发布和分叉同步 PR 使用 `skip-changelog`。
- 两条长期分支均禁止直接推送、强推和删除。合并前须解决所有审查对话并通过 `PR Policy` 和 `CI Passed`。当前不要求批准人数。旧 PR 若缺少检查，请同步目标分支并重新验证。
- `PR Policy` 检查来源、公告分类及中文标题。`CI Passed` 汇总工作流、资源、JSON 排版、Python、Android 任务生成、Windows 构建和更新测试。涉及桌面代码、打包脚本或向 main 发布时还会执行 macOS 构建。
- GitHub Actions 依赖由 Dependabot 每周检查，更新 PR 以 `develop` 为目标并自动使用 `dependencies` 标签。Dependabot 的英文版本标题可以保留，但仍必须只有一个 `dependencies` 公告分类，其他 PR 继续使用面向用户的中文标题。
- PR 描述要写清楚关联的 Issue、改了哪些内容、实际执行过什么验证。不要只写"已测试"。
- 涉及界面、资源识别或流程失败的内容，请附截图或日志。

新增工作流文件使用小写英文和连字符，按用途选择 `ci-`、`automation-`、`release-` 或 `mirrorchyan-` 前缀。显示名使用「分类 · 功能描述」。改名时同步核对调用路径、触发过滤和文档，保留分支规则依赖的检查名。

## 提交信息规范

遵循 [Conventional Commits](https://www.conventionalcommits.org/zh-hans/) v1.0.0。

| 类型 | 用途 |
|---|---|
| `feat` | 新功能、新任务、新识别逻辑 |
| `fix` | 缺陷修复 |
| `perf` | 性能优化 |
| `refactor` | 不改变行为的重构 |
| `docs` | 仅文档修改 |
| `style` | 格式与空白调整 |
| `chore` | 依赖、构建脚本与维护性改动 |

标题格式：

```text
[可选表情] <type>(<scope>): <中文摘要>
```

- `scope` 通常写受影响的任务 pipeline 文件名或 `.cs` 文件名，没有对应文件时才可省略。公告中的依赖更新和可见重构使用下文约定的专用 scope。
- 标题使用中文，说明用户能感知到的变化，建议控制在 72 个字符以内。
- 一个提交只包含一个逻辑变化，不要把无关的格式化、重命名或临时调试混进来。
- 修复 Issue 时在标题或正文末尾注明 `fix #123`，并说明问题是什么。
- 不要添加 `Co-authored-by` 行。

### PR 如何进入版本公告

[自动公告配置](../.github/release.yml) 按合并 PR 生成条目，PR 标题会直接显示在 Release 正文中。请用用户能理解的中文描述结果，避免把文件名或调试细节写入标题。

- 每个用户可见 PR 必须只添加一个主类型标签：`enhancement` 进入「新增」，`bug` 进入「修复」，`performance` 进入「优化」，`dependencies` 进入「依赖更新」，`documentation` 进入「文档」。未分类的 PR 会检查失败。维护者应在合并前确认检查通过，分支规则要求检查通过。
- 不应出现在公告中的 PR 使用 `internal`、`release` 或 `skip-changelog`。将 `develop` 合入 `main` 的发布 PR 必须添加 `skip-changelog`，因为它只负责分支集成，不是用户可见变更。公告排除以 PR 标签为准，不再依赖提交 scope 或提交次数。
- 标签名称、颜色和描述统一维护在 [.github/labels.json](../.github/labels.json)，合并到 `develop` 后由标签工作流同步。PR 作者直接选择现有标签，不要使用 `feat`、`fix`、`perf`、`docs` 等别名。
- 提交仍须遵守 Conventional Commits，但提交标题不再决定最终公告条目。示例 PR 标题为「修复后台截图时偶发卡死的问题」，而不是内部类名或调试步骤。

## 代码风格

### C#

- 使用文件级命名空间声明，例如 `namespace MFAAvalonia.Helper;`。
- 4 空格缩进；公开成员使用 PascalCase，私有字段使用 `_camelCase`。
- 日志统一走 `LoggerHelper`，不要使用 `Console.WriteLine`。

### Pipeline 与资源 JSON

- 4 空格缩进，资源路径使用正斜杠 `/`。
- 禁止使用 `target_offset`，所有坐标偏移直接写在 `target` 数组里。
- 每个 node 都必须设置 `on_error`。
- 坐标、ROI 与模板图片统一基于 1280×720 基准分辨率。
- `next` 列表要覆盖所有可能的后续界面，保证第一次识别就能命中正确的 node。
- 层级关系一律使用英文 `parent node`、`child node`、`sibling node`，不要使用中文亲属称谓。

### 自定义 action

放在 `assets/resource/base/custom/`，一个类一个文件，文件名与类名一致。

### 文件编码

- `.ps1`：UTF-8 with BOM。
- 其他源文件（`.cs`、`.json`、`.md` 等）：UTF-8 without BOM。

## 跨平台要求

- 平台判断统一使用 `OperatingSystem.IsWindows()`、`OperatingSystem.IsMacOS()` 与 `OperatingSystem.IsLinux()`。
- 路径统一使用 `Path.Combine`，不要写死 Windows 盘符、反斜杠路径或只适用于 Windows 的目录布局。
- 涉及文件路径、外部程序启动、ADB、Shell、原生库、Windows API、图标、字体、权限和发布脚本的改动，必须同时检查 Windows 与 macOS 行为。
- 只涉及共享业务逻辑的改动，完成 Windows 构建验证即可；没有 macOS 设备时使用 GitHub Actions 的 macOS 运行器验证构建。

## 提交前自查清单

- [ ] JSON 字段符合 MaaFW 协议，没有拼写错误或不受支持的属性。
- [ ] 没有使用 `target_offset`，坐标都写在 `target` 数组里。
- [ ] 每个 node 都设置了 `on_error`。
- [ ] `next` 列表覆盖了所有可能的后续界面。
- [ ] 坐标、ROI 与模板图片都基于 1280×720 基准。
- [ ] 新增自定义 action 放在 `assets/resource/base/custom/`，文件名与类名一致。
- [ ] pipeline、`assets/interface.json` 与资源文件保持一致。
- [ ] 异常中断（弹窗、意外对话框）有对应的处理路径。
- [ ] 已运行 `dotnet build _src/MFAAvalonia.Desktop` 并确认通过。
- [ ] 平台相关改动已在 PR 描述中说明 Windows 与 macOS 的验证情况。

## 不要自行改动的内容

- 桌面发布版本取自 tag，版本公告由工作流生成。普通 PR 不修改 `assets/interface.json` 的 `version`、`custom_title` 和 `assets/resource/announcement/` 下的长期公告。
- `docs/` 中的用户手册、贡献指南和分支流程属于可追踪的项目文档；设计记录、排查记录和工作日志仍按 `.gitignore` 规则保留为本地资料，不随仓库分发。
