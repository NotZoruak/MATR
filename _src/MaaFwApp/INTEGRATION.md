# 资源接入

MaaFwApp 本身不包含业务资源。资源开发者写好 Project Interface 之后，用一份打包配方告诉本仓库「资源在哪、包名叫什么、agent 怎么拉起」，再出 APK。

资源在**构建期**打进 APK。换资源就要重新出包，不能在设备上换一份 `interface.json` 接着用。

开发资源前请先读 [Project Interface V2 协议](https://github.com/MaaXYZ/MaaFramework/blob/main/docs/zh_cn/3.3-ProjectInterfaceV2%E5%8D%8F%E8%AE%AE.md)。本应用面向发布后的配置与运行；写 Pipeline、对识别请用 MaaFramework 提供的调试工具。

配方字段的完整注释见 [`pi-profile.sample.yaml`](pi-profile.sample.yaml)。

## 环境

- JDK 17、Android SDK
- Python 3（下载 MaaFramework 产物、组装 Python agent）
- 一份 `interface_version` 为 `2` 的资源项目

MaaFramework 的 `.so` 不在本仓库里，需要先铺：

```bash
python scripts/setup_maa_framework.py              # latest
python scripts/setup_maa_framework.py --tag v6.x.x
python scripts/setup_maa_framework.py --abi arm64-v8a
```

只铺一个 ABI 时，`local.properties` 也要写 `build.debugAbi=arm64-v8a` 与 `build.releaseAbi=arm64-v8a`，否则默认按双 ABI 出包，release 会被 `.so` 数量检查拦下。

## 打包配方

把 `pi-profile.sample.yaml` 拷到仓库外改好，然后：

```properties
# local.properties（不进 git）
pi.profile=D:/path/to/your-profile.yaml
```

或设环境变量 `PI_PROFILE`。相对路径相对**配方文件自己所在的目录**。字符串里可以用 `${VAR}` / `${VAR:-默认值}`；没有回落又没设变量时构建会失败，避免打出包名残缺的包。

最小例子：

```yaml
assets: D:/path/to/your-pi

app:
  id: yourpi          # 拼成 com.aliothmoon.maafw.yourpi（debug 包再加 .dev），只收小写包段
  label: Your PI
  icon: logo.png      # 只收 png / webp
```

`app` 整段可省略，此时包名是 `com.aliothmoon.maafw`，图标用仓库自带的。

debug 包的包名末尾多一段 `.dev`，与 release 包并存，配置互不相通。以前装过不带 `.dev` 的 debug 包，新包装上后它还在，里面启用的定时照常会跑，不用了就先导出配置再卸载。

`include` 缺省为 `interface.json`、`tasks/**`、`resource/**`、`resource_*/**`、`data/**`、`locales/**`、`CONTACT`、`LICENSE`。写了 `include` 就完全以配方为准。`exclude` 叠在上面，用来挖掉大而不用的文件。`.git` / `node_modules` / `.venv` / `__pycache__` 构建期一定会去掉。

图标文件必须落在白名单里，否则进不了包，界面上不会显示。agent 脚本如果放在资源仓库的 `agent/` 下，把 `agent/**` 加进 `include`。

`display` 管运行在哪块屏上：`presets` 是后台模式虚拟屏的分辨率档位，缺省为内置的 720P@240dpi、1080P@280dpi；`foreground: false` 只留后台模式（Android 10 以下用不了），缺省为 `true`。

`inference` 在构建期二选一指定 MaaFramework 的推理后端：`onnx`（默认，ONNX Runtime CPU）或 `ncnn`（NCNN CPU）。选哪个就只用哪个，不会回落到另一个。

资源目录的 `model/ocr`、`model/classify`、`model/detect` 里，每个模型都要在同一目录下备齐所选后端的文件，缺了出包失败：

- `onnx`：`<名称>.onnx`
- `ncnn`：`<名称>.ncnn.param`、`<名称>.ncnn.bin`；分类与检测模型另要 `<名称>.ncnn.json`，OCR 目录另要 `keys.txt` 与 `rec`。OCR 只有 `rec` 没有 `det` 也能出包，但 NCNN 不像 ONNX 那样沿用前面资源目录里的 `det`，这样的目录只能给 `only_rec` 的节点用。`.ncnn.json` 的写法见 MaaFramework 的集成接口文档

两套模型都有时会一起进包，想减小体积就在 `exclude` 里去掉用不上的那套，例如 `resource/model/ocr/*.onnx`。其他目录的模型（例如 agent 自己加载的）不检查，别一起排除掉。

## 资源约定

按桌面端习惯写即可，下面几条是 Android 上会对不上的地方：

| 桌面端 | 在 MaaFwApp 里                                                      |
|:---|:------------------------------------------------------------------|
| 把 GUI 放到资源目录旁 | 构建期打进 APK，换资源重新出包                                                 |
| `controller` 写 Adb / Win32 / PlayCover… | 只取 `type: Adb` 的一项，设备上由 native controller 实现，**不必为 Android 另写一条** |
| `child_exec` / `child_args` 决定怎么起 agent | 这两项不参与实际命令行；可执行体和参数写在配方的 `agent.runtimes`                         |
| 应用名、图标来自 PI 顶层 `label` / `icon` | 由配方的 `app.*` 决定 |
| Mirror酱 | 只用来检查、下载新版 APK，见[应用内更新](#应用内更新) |
| 热更新资源 | 资源随 APK 绑定，换资源重新出包 |
| 调试期改完资源刷新即可 | 重装或清数据。版本号在独立 checkout 时跟本仓库提交走、作为 submodule 时跟最外层主仓库走；版本号未变时设备可能继续用旧解包 |

`welcome`、`description`、`contact`、`license`、`github`、`telemetry` 会进首启弹窗和设置页「关于」。正文支持 `$i18n`、相对文件、URL 或直接文本。PI v2.10.2 起 `welcome` 还支持非空字符串数组，多条公告会按声明顺序展示。

本地正文路径支持中文、空格和长路径，例如 `announcement/1.简介.md`。单行文本带路径前缀、分隔符、文档扩展名或使用 `LICENSE` 这样的名称时，会尝试读取项目内文件；成功则展示文件内容（包括空文件），否则保留原文。候选未命中不记警告；显式 `./`、`../`（也支持反斜杠）路径未命中，或实际发生文件访问错误时记警告。绝对路径和越出项目目录的路径不允许读取。

> [!NOTE]
> 后台模式需要将应用启动在虚拟屏上，所以至少要有一个包含了 `StartApp` 的 task ，否则将无法启动目标应用！

## 网页动作

`MaaFwAppWebView` 是 MaaFwApp 注册的 Custom Action。可以从 Pipeline 直接执行，也可以让 Agent 通过 `MaaContextRunAction` 调用同一个节点。执行时要让 MaaFwApp 保持在前台，不能在小窗中启动。应用不会从后台强行弹出网页。

例如，项目有一个供用户选颜色的 HTTPS 页面。把示例地址换成项目自己的页面：

```json
{
    "ChooseColor": {
        "action": {
            "type": "Custom",
            "param": {
                "custom_action": "MaaFwAppWebView",
                "custom_action_param": {
                    "url": "https://example.org/choose",
                    "script": "resource_android/data/web/choose-color.js",
                    "output": "color.json",
                    "timeout_ms": 180000
                }
            }
        }
    }
}
```

- `url`：起始 HTTPS 地址。允许跳转到其他 HTTPS 站点登录，只有回到原来源（协议、域名、端口相同）的主页面才能提交。系统 WebView 需要支持文档起始脚本和网页消息。
- `script`：相对 PI 根目录（`interface.json` 所在目录）的 UTF-8 脚本路径。默认打包范围已包含 `resource_*/**`；自定义 `include` 时，记得包含脚本，例如加一行 `- resource_android/**`。
- `output`：单个文件名，不能带目录。结果写到 PI 根目录下的 `webview/`，例如 Agent 以默认工作目录读取 `webview/color.json`。`webview/` 是运行时保留目录，不要把同名根目录打进资源包，否则更新时可能被整体替换。
- `timeout_ms`：从发出请求到保存结果的时限，默认 180000 毫秒，范围 1 到 540000 毫秒，给 Agent 通信留出返回时间。

`MaaFwAppWebView` 这个名字由应用占用，Agent 再注册同名的 Custom Action 会连接失败，整轮任务无法启动。桌面端也要用同一个节点时，让 Agent 只在环境变量 `PI_CLIENT_NAME` 不是 `MaaFwApp` 时注册自己的实现。

项目脚本在原来源主页面的脚本之前执行。脚本包在主页面判断的代码块中，顶层 `let`、`const` 和 `class` 只在块内可见。需要让页面调用的函数请显式挂到 `window` 上。假设颜色按钮带有 `data-color="blue"` 等属性，可以直接监听点击：

```js
document.addEventListener("click", event => {
    const color = event.target.closest("[data-color]")?.dataset.color;
    if (color) MaaWeb.postMessage("submit", JSON.stringify({ color }));
});
```

`MaaWeb.postMessage(method, data)` 目前只支持 `"submit"`。`data` 必须是字符串，若要保存 JSON，请先用 `JSON.stringify` 转成文本。首次有效提交会关闭网页，应用只将 `data` 按 UTF-8 原样保存，不解析业务内容。网页也能访问 `MaaWeb`，请只打开可信站点；调用方自行校验业务数据，不要提交 Cookie、令牌等登录信息。

系统返回键优先后退到上一页，没有可后退的页面时才关闭。右上角关闭按钮始终直接关闭网页。

**只在动作成功后读文件。** `MaaContextRunAction` 返回的是动作 ID，要用 `MaaTaskerGetActionDetail` 查询 `success`。用户关闭网页、超时或写入失败时动作失败，停止整轮任务也会关闭页面。上次成功的文件可能仍在，不要用文件是否存在判断本次成功。长期保存和用后清理由项目负责。

## Agent

资源的 `interface.json` 里声明了 `agent` 才需要这一节。没声明就把配方里的 `agent:` 整段删掉。

声明了却没带运行时，开始任务时会明确失败，不会默默跳过。

出包前会按 `agent.runtimes` 逐条检查 `agent.abi` 的每一项：`bundle` 条目要在 `agent.sourceDir` 下匹配到 `<abi>/bundle/**` 文件，`nativeLibs` 条目要匹配到 `<abi>/jniLibs/**`；匹配到的每个 ABI 下还得有这一条的 `executable`（`<abi>/bundle/<executable>` 或 `<abi>/jniLibs/<executable>`）。缺一样构建就失败，编译和单测不受影响。检查只看 `agent.abi` 写了什么，不看 APK 实际打哪些 ABI；`agent.abi` 缺省的 `*` 只要求至少一个 ABI 有内容，要逐个把关就显式列出。

载荷（`agent/main.py` 等）跟资源走，靠 `include` 进包。解释器或编译好的 ELF 走配方的 `agent.sourceDir`。怎么启动写在 `agent.runtimes`，条数必须和 PI 的 `agent[]` 相同、按顺序一一对应。

```text
<sourceDir>/
└── <abi>/                 arm64-v8a 或 x86_64
    ├── jniLibs/           单文件 ELF，文件名必须是 lib*.so
    └── bundle/            解释器目录树
```

```yaml
agent:
  sourceDir: D:/path/to/agent-dist
  abi: [arm64-v8a]
  runtimes:
    - location: bundle
      executable: bin/python3
      name: py-agent
      args: [-u, agent/main.py]
      env:
        PYTHONHOME: "{bundle}/prefix"
        PYTHONPATH: "{bundle}/site-packages/pure.zip:{bundle}/site-packages"
        LD_LIBRARY_PATH: "{bundle}/prefix/lib:{nativeLibs}"
        MAAFW_BINARY_PATH: "{nativeLibs}"
```

进程实际收到的命令是：

```text
<executable>  args...  <identifier>
```

identifier 一定在最后一位，工作目录是资源解包根。`{bundle}` 和 `{nativeLibs}` 是仅有的两个占位符。

`name` 可选，只用于运行日志里「agent 已连接」那行的显示；不写就显示可执行体的文件名。

agent 侧：读最后一个参数当 identifier，注册自定义识别 / 动作，然后 `MaaAgentServerStartUp` → `MaaAgentServerJoin`。多个 agent 同时在线时回调名不要重复。

agent 自己的日志按 MaaFramework 的习惯写在工作目录的 `debug/` 下即可：用户在 App 里导出日志时，会把资源解包根下匹配配方 `logs.include` 的文件一起打进包（zip 里在 `pi/` 前缀下），只收近 7 天。匹配到的文件被就地压成 `.gz`（MaaFramework v6 的 `maafw.bak.*.log.gz`）也随原名一起收。缺省 `[debug/**/*.log]`，写到别处的在配方里改，写 `[]` 不收：

```yaml
logs:
  include:            # 相对资源解包根，与 include 同一套 glob
    - debug/**/*.log
```

agent 写在工作目录下的文件跨 App 更新保留，前提是它不落在包带来的根级条目里：更新只整体替换新包根目录下有的条目（`resource/`、`tasks/`、`agent/` 这些），其余不动。所以记录、缓存放 `debug/`、`config/` 这类包里没有的目录，别写进 `agent/`。匹配 `logs.include` 的日志在更新时会清掉 7 天前的；用户在设置里手动「重新解压资源」则连同这些文件一起清空。

### Python

用仓库脚本组运行时，不要自己拼一套 CPython。内核从 [MaaAgentCoreAndroid](https://github.com/Aliothmoon/MaaAgentCoreAndroid) 下载，本地只叠资源项目的依赖，不需要 NDK：

```bash
python scripts/build_agent_bundle.py \
    --out <配方里的 agent.sourceDir> \
    --requirements <资源项目>/requirements.txt
```

`requirements.txt` 若是 lock（`uv export` / `pip freeze`），加上 `--no-deps`。用了 Pillow 等带原生库的包时，Android 轮子在 Chaquopy 索引上，版本往往比桌面旧：

```bash
python scripts/build_agent_bundle.py \
    --out <agent.sourceDir> \
    --requirements <资源项目>/requirements.txt \
    --exclude pillow --require pillow==11.0.0 \
    --extra-index-url https://chaquo.com/pypi-13.1/
```

脚本如果提示存在 Chaquopy native 库，把 `{bundle}/site-packages/chaquopy/lib` 加进 `LD_LIBRARY_PATH`。

### 编译型（C++ / Go / Rust）

编成单文件 ELF，命名为 `lib*.so`，放到 `<sourceDir>/<abi>/jniLibs/`。`location` 用 `nativeLibs`，`LD_LIBRARY_PATH` 设为 `{nativeLibs}`。头文件从 `.maa-cache` 里那份 MaaFramework 解，版本要和铺进去的 `.so` 一致。

## 出包

```bash
./gradlew :app:installDebug        # 已连接设备；Windows 用 .\gradlew.bat
./gradlew :app:assembleRelease
```

默认的 debug 和 release 包都包含 `arm64-v8a` 与 `x86_64`。可以在 `local.properties` 里按构建类型裁剪：

```properties
build.debugAbi=arm64-v8a
build.releaseAbi=arm64-v8a
```

值为逗号分隔的 `arm64-v8a`、`x86_64`，未配置时仍默认包含两者。release 的 ABI 必须与铺入 `app/src/main/jniLibs` 的 MaaFramework，以及配方 `agent.abi` 声明并实际提供的 agent runtime 一致；否则 APK 会宣称支持一个缺少运行时的架构。

改完配方或上游资源后，也可以只跑同步：

```bash
./gradlew :app:syncPiAssets
./gradlew :app:syncAgentAssets :app:syncAgentJniLibs
```

## 应用内更新

装好的 APK 可以在设置页「更新」里检查、下载并安装新版本。更新源有 Mirror酱 和 GitHub 两个，由用户切换。默认是 Mirror酱，不随包里实际配了哪个源变。资源没配的那个源用不了：启动时的自动检查静默跳过，手动检查才提示「更新源缺少配置」。所以只配了 GitHub 的包，用户不去设置里切到 GitHub，就一直收不到更新提示。

| 更新源 | 从哪取 |
|:---|:---|
| GitHub | PI 顶层 `github`，要写成 `https://github.com/<owner>/<repo>`，后面多带路径或 `.git` 也认；这一项不查 `$i18n` |
| Mirror酱 | 配方的 `update.mirrorchyanRid`，没写就用 PI 顶层 `mirrorchyan_rid` |

PI 里的这两项要等 PI 加载完才读得到。更新后首次启动正在重新解包，或者 PI 加载失败时，手动检查会报「更新源缺少配置」；启动自检要等 PI 加载成功才跑。配方的 `update.mirrorchyanRid` 出包时就写进了 APK，不受这个限制，PI 加载失败时也能在设置里手动检查、下载。接了 Mirror酱 的，rid 建议写在配方里。

### 版本号

已安装的版本就是 APK 的 versionName，出包时这样定：

- `local.properties` 里写了 `build.versionName`（或设了环境变量 `BUILD_VERSION_NAME`）就用它。
- 否则按 `git describe --tags` 算，独立 checkout 看本仓库，作为 submodule 时看最外层主仓库。HEAD 正好在 tag 上就是 tag 本身（`v1.2.3` → `1.2.3`，预发布后缀照留）；正式版 tag 之后的提交是 `1.2.4-alpha.<距离>`，预发布 tag（如 `v1.2.3-beta.1`）之后是 `1.2.3-beta.1.<距离>`。

tag 要写全，写成 `vX.Y.Z` 或 `vX.Y.Z-<预发布>`（`v` 可省，预发布段只用字母、数字和 `.`），上面的推算只认这种形式。认不出时，versionName 就是 `git describe --tags --always` 的原样输出（去掉开头的 `v`），后果看具体内容：

| 情况 | versionName | 更新检查 |
|:---|:---|:---|
| 最近的 tag 没写全，如 `v1.2`，HEAD 在它之后 | `1.2-3-gabc1234` | 被当成 1.2.0 的预发布版本，比 1.2.0 低，正式版渠道会把 `v1.2` 那个旧 release 当新版推送 |
| 拿不到 tag，短哈希里有字母或以 0 开头 | `abc1234` | 报「版本号无法解析」 |
| 拿不到 tag，短哈希全是数字 | `3141592` | 被当成 3141592.0.0，一直显示已是最新 |

CI 出包要拉完整历史并带上 tag（`actions/checkout` 设 `fetch-depth: 0`），只带 tag 的浅克隆不够。versionCode 是 `git rev-list --count HEAD` 数出的提交数（同样看最外层主仓库），浅克隆只数得到克隆深度；HEAD 不在 tag 上时，`git describe` 也找不到 tag。versionCode 必须随发版递增：比已装的小，系统按降级拒装；没变，装上后不会重新解包 PI，资源停在旧版。

比较新旧版本按 SemVer 2.0。GitHub release 的 tag 和 Mirror酱 的版本号带不带 `v`、省略 minor / patch 都认；出包用的 git tag 不在此列，要按上面写全。

### GitHub

匿名调 GitHub API 读最近 300 个 release，在 tag 能按 SemVer 解析、符合渠道、又有本机能装的 APK 的 release 里取版本最高的一个。「正式版」渠道不收带预发布后缀的版本，也不收标成 Pre-release 的 release；「公测版」渠道都收。

资产名以 `.apk` 结尾才算安装包。挑哪一个看出包时的 ABI：`build.releaseAbi`（debug 包看 `build.debugAbi`）只写了一个 ABI 的是单 ABI 包，否则是 universal 包。

| 已安装的包 | 挑哪个资产 |
|:---|:---|
| arm64-v8a | 文件名带 `arm64-v8a`、`arm64`、`aarch64` 的，依次优先；都没有再退回 universal |
| x86_64 | 文件名带 `x86_64`、`x64`、`amd64` 的，依次优先；都没有再退回 universal |
| universal | 不带任何 ABI 标记的那一个 |

退回 universal 和 universal 包挑资产时，不带 ABI 标记的 APK 都必须恰好一个，不止一个就算找不到。

标记两侧须是文件名首尾或 `-`、`_`、`.`、空格，所以 `arm` 不会撞上 `arm64`、`armeabi-v7a`。universal 包的文件名里不要出现任何 ABI 标记（连同 `armeabi-v7a`、`arm`、`x86`），否则会被当成单 ABI 包。反过来，单 ABI 包的文件名必须带上对应标记：AGP 默认产物叫 `app-release.apk`，原样上传会被当成 universal 包，别的架构的设备挑中它就装不上。可以参考这样命名：`YourPI-android-universal-v1.2.3.apk`、`YourPI-android-arm64-v8a-v1.2.3.apk`。

下载完按 GitHub 给资产算的 SHA-256（API 里的 `digest`）校验，没有这个值的资产会报「安装包缺少校验值」。release 正文就是应用里显示的更新说明；正文中用 `<!-- downloads:start -->` 和 `<!-- downloads:end -->` 包起来的一段（比如只给网页看的下载表格）不显示。

同时配了 Mirror酱 时，GitHub 源先不带 CDK 问一次 Mirror酱 的最新版本号并以它为准，更新说明也换成 Mirror酱 那边的，只去 GitHub 下载这个版本的 tag：GitHub 上没有这个 tag 或挑不出包，下载时报「没有匹配的安装包」，不会退回别的版本。问不到 Mirror酱 时才按上面的规则自己挑。

检查和下载时各问一次 Mirror酱。检查时问到了、下载时没问到（超时、限流），下载的就是按上面规则自己挑的那个：它不一定是检查时提示的版本，下载时也不再和已装版本比较。两边的发版保持同步，就不会出现这种错位。

### Mirror酱

检查版本不用 CDK，下载要用户在设置里填 CDK。请求带 `os=android` 和渠道；单 ABI 包另带 `arch`（arm64-v8a 是 `arm64`，x86_64 是 `amd64`），universal 包不带。服务端按 os / arch 精确匹配，这个架构没有包时会再不带 `arch` 问一次，退到 universal 包。所以上传到 Mirror酱 时，单 ABI 包的 os 标 `android`、arch 标对应的值，universal 包只标 os、不标 arch。

Mirror酱 上的版本号同样要能按 SemVer 解析，下载完按它给的 sha256 校验。

## 装上之后

1. 授予通知、电池白名单（保活前台服务要用）。
2. 选择 Shizuku 或 root，授权并等到服务连上。
3. 第一次打开会解包资源；有 bundle 型 agent 时，运行时解到可执行目录。
4. 选服务器、核对任务、开始。

## 常见问题

| 现象 | 原因 |
|:---|:---|
| 能安装，一点开始就加载 native 失败 | 没跑 `setup_maa_framework.py`，或 ABI 不对 |
| 构建直接报 `agent.sourceDir` / `runtimes` | 两个必须一起写；没有 agent 就把整段删掉 |
| `runtimes` 条数对不上 | 必须和 PI 的 `agent[]` 按序一一对应 |
| 构建直接报 `executable of a nativeLibs entry must be a lib*.so file name` | `nativeLibs` 条目的入口必须叫 `lib*.so` 且不带目录：Android 装机只解压这种名字，别的到设备上就不存在 |
| 开始任务提示「Agent 启动失败: <名字>」 | 具体原因在特权进程日志里 `MaaRunner: prepare failed: agent[n]:` 那行：设置里导出日志，看 `debug/logcat/remote/`；或 `adb logcat -s MaaFw`。agent 自己打的输出要先打开调试模式再重试。最常见的是 PI 声明了 agent、配方没配 |
| 出包时报 `the agent runtimes in the profile do not match …` | 下面逐条列出缺的东西：`no <abi>/<bundle 或 jniLibs>/** files` 是 dist 没出全或 `agent.abi` 多写了一项，`… is missing` 是 `executable` 写错或那个 ABI 漏了入口文件。`runtimes[n]` 从 0 数 |
| 出 release 包时报 `x86_64 .so count … is smaller than arm64-v8a` | 双 ABI 包里 x86_64 的 `.so` 比 arm64 少，MuMu 等模拟器会误选 arm64。补齐 x86_64 的产物（agent 只出了 arm64 的，配方 `agent.abi` 加上 x86_64 并出一份），或在 `local.properties` 写 `build.releaseAbi=arm64-v8a` 只出 arm64。debug 包只告警，对应 `build.debugAbi` |
| 图标不显示 | 文件没进 `include`，或不是 png / webp |
| 换了资源重装，设备还是旧内容 | 只换资源、没改本仓库时版本号不变，清应用数据或再交一次提交 |
| 虚拟屏内容为空 | 请检查是否运行过包含了 `StartApp` 的 task 并且没有在前台抢占目标应用 |
| 检查更新提示「版本号无法解析」 | 已安装包的版本号不是 SemVer，多半是出包时没拿到 tag、退化成了短哈希，见[版本号](#版本号)；用 Mirror酱 源时也可能是那边的版本号不规范 |
| 发了新版，检查更新一直显示已是最新 | 已安装包的 versionName 是全数字的短哈希，被当成了极大的版本号，见[版本号](#版本号) |
| 提示的「新版本」其实比已装的旧 | 最近的 tag 没写全（如 `v1.2`），已装包被算成了更低的预发布版本，见[版本号](#版本号) |
| 启动时从不提示新版本 | 用户选的更新源没配，启动自检静默跳过：默认源是 Mirror酱，只配了 GitHub 的包要用户去设置里切源。PI 加载失败时启动自检也不跑 |
| 检查或下载更新提示「没有匹配的安装包」 | GitHub release 里没有本机能装的 APK：核对资产名里的 ABI 标记，universal 包不带标记、也只能有一个；同时配了 Mirror酱 时，GitHub 上还得有 Mirror酱 那个版本的 tag。用 Mirror酱 源下载时，是服务端没返回下载地址 |
| 下载更新提示「安装包缺少校验值」 | GitHub 资产没有 `digest`，或 Mirror酱 没给 sha256 |

查看运行日志：

```bash
adb logcat -s MaaFw
```
