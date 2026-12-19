# MiniLrcMusicPlayer

一个用 **C# / .NET 10 + WPF + WPF-UI（Fluent Design）** 编写的本地音频播放器：
自带逐行 / 逐字歌词、翻译、罗马音与振假名（Ruby）注音，接入 **Windows SMTC** 与硬件媒体键，支持 **ClassLink（ClassIsland 插件）** 桌面歌词推送，以及可自定义封面的播放列表与置顶小窗。

![正在播放](docs/images/now-playing.png)

| 音乐库 | 桌面小窗 | 设置 |
| --- | --- | --- |
| ![音乐库](docs/images/library.png) | ![小窗](docs/images/mini-window.png) | ![设置](docs/images/settings.png) |

## 功能特性

- **本地音乐库**：添加文件 / 文件夹（递归扫描），读取标题、歌手、专辑、时长、封面与内嵌歌词；支持搜索过滤。
- **FluentUI 界面**：WPF-UI 4（Mica / Acrylic 背景、圆角、Fluent 控件、深色 / 浅色 / 跟随系统主题）。
- **Noto Sans 字体**：随应用分发 Noto Sans SC 与 Noto Sans JP（OTF 作为程序集资源嵌入，文件夹版与单文件版同样可用），无需在系统安装。歌词每一行自动判定语言——**日文行（含假名或带注音）使用 Noto Sans JP，其余使用 Noto Sans SC**。
- **歌词获取优先级**：`音频文件内嵌标签` → `同名 LRC / QRC / KRC 文件` → `在线获取（带本地缓存）`；都获取不到时**不显示歌词**。可在「正在播放」页点「选择歌词」为当前曲目**手动选择歌词**：自动 / 内嵌标签 / 同名文件 / 本地歌词文件（`.lrc/.qrc/.krc`）/ 按来源分组的在线候选（最多 5 条 / 来源）；选择按曲目记住（`LyricSelection`），所选来源不可用时自动回落。
- **多格式歌词解析**
  - LRC：多种时间戳写法、`[offset]`、一行多时间戳、增强型 LRC 行内逐字标签 `<mm:ss.xx>`；GB18030 回落解码。
  - QRC（QQ 音乐）：逐字同步 + 翻译 + 罗马音 + `[kana:...]` 振假名（Ruby）。
  - KRC（酷狗）：逐字同步 + `[language:...]` 翻译 / 罗马音 + `[kana:...]` 振假名。
- **Ruby 注音**：按「基字符覆盖数校验和」对齐整首 `[kana]` 载荷（汉字各算一个、连续数字串整体算一个，容错两种口径），无法对齐时宁可不显示也不错位；注音绘制在基字符正上方。
- **在线歌词**：QQ 音乐（优先 QRC，失败回退 LRC）、酷狗音乐（KRC）、网易云音乐（LRC + 翻译）。多候选打分（标题 / 歌手 / 专辑 / 时长 / 版本词），过滤「纯音乐，请欣赏」占位歌词，结果缓存到本地供离线复用。设置中可**启用 / 停用来源并上移、下移调整在线获取的优先顺序**（从上到下依次尝试），调整后立即重新解析当前曲目。
- **Windows SMTC**：系统媒体浮层显示封面、曲名、歌手、专辑与时间轴进度；通过 `MediaPlaybackCommandManager` 响应硬件媒体键（播放 / 暂停 / 上一首 / 下一首），窗口在前台时媒体键另有兜底处理。
- **ClassLink 上报**：作为客户端向本机 ClassIsland 的 ClassLink 插件推送曲目、封面、歌词（逐字 / 翻译 / 罗马音 / Ruby）与播放进度，按协议实现 `/v1/state`、`/v1/anchor`、`/v1/cover`、`/v1/heartbeat` 与单调递增的修订号。
- **小窗模式**：置顶（可切换）、无边框可拖动 / 缩放，显示封面、曲名、歌手、当前歌词与翻译、时间轴；`Ctrl+M` 或播放栏按钮切换，双击小窗或关闭返回主窗口。
- **播放模式**：
  - 顺序播放：按列表顺序播放，播完最后一首停止；
  - 列表循环：播完最后一首回到第一首；
  - 单曲循环：重复当前曲目；
  - 随机播放（伪随机）：每轮 Fisher–Yates 洗牌，一轮内不重复，跨轮避免与上一首重复；
  - 权重随机（权重伪真随机）：每轮按权重无放回抽样（A-Res 指数竞赛键 `ln(u)/w`），每播放一次权重衰减、提前切歌额外衰减，全部走低时整体放大，越常听 / 刚听过的曲目越不容易被抽中。
- **播放列表**：新建、重命名、删除，添加 / 移除 / 上下移动曲目；**自定义封面**——选择本地图片，或选用列表内某一首曲目的封面，也可以恢复默认渐变占位封面。
- **批量操作**：音乐库与播放列表页的「批量管理」模式——每行显示复选框（点击行或复选框切换勾选），支持全选 / 取消全选，操作栏显示「已选 N / M 首」。音乐库可批量**添加到播放列表…**（已有列表或新建列表并添加）与批量**从音乐库移除**（同时清理所有播放列表中的引用，不删除本地音频文件）；播放列表可批量**上移 / 下移**（连续选中的曲目作为整体移动，移动后保持选中以便连续调整）、批量**加入其他列表…** 与批量**移出播放列表**。
- **自动更新**：启动时自动（可在设置中关闭）或手动检测 GitHub Latest Release，按 SemVer 比较版本号；发现新版本时**按当前打包方式更新**——单文件版下载 `-win-x64-single.exe` 并替换自身，文件夹版（zip）下载 `-win-x64.zip` 后覆盖解压目录。下载后按 `SHA256SUMS.txt` 校验 SHA-256，确认后由后台脚本在应用退出后完成替换并重新启动；本地数据位于 `%LocalAppData%\MiniLrcMusicPlayer`，更新不影响曲库、播放列表与设置。

## 快速开始

环境要求：Windows 10 1809+（x64）、[.NET 10 SDK](https://dotnet.microsoft.com/)（含 Windows SDK 投影，构建 WPF 项目时会自动还原 NuGet 包）。

```powershell
# 还原、构建
dotnet build MiniLrcMusicPlayer.slnx -c Release

# 运行界面
dotnet run --project src/MiniLrcMusicPlayer/MiniLrcMusicPlayer.csproj -c Release

# 运行单元测试（97 个）
dotnet test tests/MiniLrcMusicPlayer.Tests/MiniLrcMusicPlayer.Tests.csproj
```

首次启动后进入「音乐库」→「添加文件」或「添加文件夹」导入本地音频（MP3 / FLAC / WAV / M4A / AAC / WMA / OGG / OPUS / AIFF）。

### 打包与发版（GitHub Actions）

仓库自带手动触发的打包工作流 [`.github/workflows/package.yml`](.github/workflows/package.yml)：进入 **Actions → 手动打包 / 发版 → Run workflow**，按需填写输入项：

| 输入 | 说明 |
| --- | --- |
| `version` | 版本号（如 `v1.1.0` 或 `1.1.0`）；**勾选发版时必填**，仅打包可留空（默认 `1.0.0`） |
| `release` | 是否创建 GitHub Release 并上传产物（默认关闭，只做打包） |
| `prerelease` | 标记为 Pre-release（仅发版时生效） |
| `draft` | 存为草稿，不立即公开（仅发版时生效） |

工作流流程（`windows-latest`）：

1. 安装 .NET 10 SDK（带 NuGet 缓存）并拉取完整提交历史与标签；
2. 校验版本号格式；勾选发版时还会校验对应标签是否已存在（已存在直接失败，避免覆盖已发布版本）；
3. `dotnet restore` + 单元测试；
4. `dotnet publish` 生成两种 win-x64 自包含产物（版本号注入程序集，设置页显示的应用版本即该版本号）：
   - **文件夹版**：普通自包含发布，输出目录连同 `README.md`、`LICENSE`、`THIRD_PARTY_NOTICES.md`、`docs/WORKLOG.md` 与自动生成的 `release-notes.md` 打包为 `MiniLrcMusicPlayer-<版本>-win-x64.zip`；
   - **单文件版**：`PublishSingleFile=true` + `IncludeNativeLibrariesForSelfExtract=true` + `EnableCompressionInSingleFile=true`，只输出一个 `MiniLrcMusicPlayer.exe`（构建时会校验发布目录确实只有这一个文件），重命名为 `MiniLrcMusicPlayer-<版本>-win-x64-single.exe`；
5. 生成 `SHA256SUMS.txt`（两行，分别对应压缩包与单文件 exe）；
6. 上传两种产物与校验值到 Actions Artifact（保留 30 天）；
7. **勾选 `release` 时**：以本次运行的提交为 target 创建版本标签与 GitHub Release，上传 zip、单文件 exe 与校验值（应用内自动更新据此按打包方式选择下载）。Release 说明会附带**该次发版之前的提交记录**：
   - 已有上一版本标签时，列出 `上一个标签..本次` 的全部提交（如 `v1.0.0..v1.1.0`）；
   - 首次发版时，列出仓库全部提交；
   - 标签指向该次运行的提交，该次发版之前的全部提交历史都包含在标签内；同一份提交清单也会写入包内 `release-notes.md` 并展示在 Actions 运行摘要中。

仅打包（不勾选 `release`）时产物名为 `MiniLrcMusicPlayer-<版本>-dev.<短提交>-win-x64.zip` 与 `MiniLrcMusicPlayer-<版本>-dev.<短提交>-win-x64-single.exe`，不会创建标签或 Release。

本地等价命令：

```powershell
dotnet test tests/MiniLrcMusicPlayer.Tests/MiniLrcMusicPlayer.Tests.csproj -c Release

# 文件夹版
dotnet publish src/MiniLrcMusicPlayer/MiniLrcMusicPlayer.csproj -c Release -r win-x64 --self-contained true `
  -p:Version=1.1.0 -p:InformationalVersion=1.1.0 -o publish

# 单文件版（输出目录仅一个 MiniLrcMusicPlayer.exe）
dotnet publish src/MiniLrcMusicPlayer/MiniLrcMusicPlayer.csproj -c Release -r win-x64 --self-contained true `
  -p:Version=1.1.0 -p:InformationalVersion=1.1.0 -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
  -p:DebugType=none -p:DebugSymbols=false -o publish-single
```

## 使用说明

### 快捷键

| 按键 | 功能 |
| --- | --- |
| `空格` | 播放 / 暂停 |
| `Ctrl + ←` / `Ctrl + →` | 上一首 / 下一首 |
| `Ctrl + M` | 切换小窗模式 |
| 硬件媒体键 | 播放 / 暂停、上一首、下一首（通过 SMTC；窗口在前台时也有按键兜底） |
| 小窗内双击 | 返回主窗口 |

### 歌词是怎么来的

自动模式下的获取顺序：

1. **音频内嵌标签**：ID3v2 `SYLT`（优先）/ `USLT`、FLAC / OGG 的 Vorbis Comment `LYRICS`、MP4 `©lyr` 等（由 TagLib# 统一读取）。
2. **同名歌词文件**：与音频同目录、同名的 `.lrc`（优先）→ `.qrc` → `.krc`；支持 BOM / UTF-8 / GB18030，QRC 的 hex 密文或 XML 包裹、KRC 的 Base64 密文会先解密。
3. **在线获取**（可在设置中关闭或按来源开关）：按设置中的**在线来源与获取顺序**从上到下依次尝试（默认 `QQ 音乐 → 酷狗音乐 → 网易云音乐`，可调整先后与启用开关），成功后缓存到 `%LocalAppData%\MiniLrcMusicPlayer\lyrics-cache\`。本地缓存只在它对应的来源仍是当前顺序中的命中来源（或在线来源都未命中 / 在线关闭）时使用，因此调整顺序后会优先尝试新顺序里更靠前的来源。
4. 以上都没有 → 主界面与小窗都不显示歌词（显示「这首歌暂时没有歌词」提示）。

歌词与翻译的渲染：主界面与桌面小窗共用 `Controls/LyricsLineView` 控件，逐字 / 整行文本、Ruby 注音、翻译（中文）、罗马音均按可用宽度自动换行；当前行高亮加粗并平滑滚动到视图中央。

#### 选择歌词（手动指定来源）

在「正在播放」页歌词来源标签右侧点 **选择歌词**（无歌词时面板中间也有「选择歌词来源…」按钮），打开选择对话框：

- **自动选择**：按上述默认优先级；
- **本地来源**：音频内嵌标签（若有）、同名歌词文件（若有，显示文件名与描述）；
- **本地歌词文件…**：自选任意 `.lrc` / `.qrc` / `.krc`（支持 GB18030 回落解码），显示为一项可选来源；
- **在线候选**：按「设置 → 歌词」的来源顺序并行搜索各已启用来源，每个来源最多 5 条，按匹配分排序；每条显示来源、歌名 / 歌手、专辑、时长、格式（KRC 逐字 / LRC 逐行 / QRC）、行数、翻译 / 罗马音 / Ruby 等标签。点「使用所选」后立即生效并记住选择；右上角可刷新候选。

选择保存在 `library.json` 的曲目字段 `LyricSelection` 中（`embedded` / `file` / `file:<路径>` / `online:<providerId>`；`null` 为自动），下次播放继续生效；选中的在线候选载荷写入该曲目的本地歌词缓存，离线仍可显示。重新打开对话框会默认选中当前使用的那一项；选择「自动选择」会清除该曲目的在线缓存并按当前设置重新获取；所选来源不可用（文件被删、内嵌歌词损坏等）时自动回落到默认优先级，并在底部提示实际来源。

#### 调整在线来源的优先顺序

「设置 → 歌词 → 在线来源与获取顺序」列出三个在线来源，每行有「启用」复选框以及 **上移 / 下移** 按钮：从上到下即尝试顺序，取消勾选的来源会被跳过。调整后立即保存到 `settings.json` 并重新解析当前曲目歌词（手动选择歌词的曲目仍优先使用手选来源，不受顺序影响）。

### 批量操作

**音乐库**（工具栏最右「批量管理」）：

1. 点击「批量管理」进入批量选择模式：工具栏按钮变为「完成批量」，列表每行左侧出现复选框（序号临时隐藏）；点击行任意位置或复选框切换勾选，操作栏的 **全选 / 取消全选** 作用于当前列表（搜索结果）中的全部曲目，并实时显示「已选 N / M 首」。
2. **添加到播放列表…**：弹出菜单列出现有播放列表（带曲目数）及「新建播放列表并添加」；执行后清空选择并提示添加数量。
3. **从音乐库移除**：确认「确定要从音乐库移除所选的 N 首曲目吗？」后，一次性从音乐库移除并清理它们在所有播放列表中的引用（不会删除本地音频文件）。
4. 批量模式下不会因双击触发播放；切换页面自动退出批量模式并清空选择；修改搜索条件会清空当前勾选。

**播放列表**（头部「批量管理」）：

1. 进入方式同上，每行显示复选框，操作栏含 **上移 ↑ / 下移 ↓**、**加入其他列表…**、**移出播放列表**、**完成**（批量模式按钮位于头部按钮行末尾）。
2. **上移 / 下移**：把所选曲目各移动一格——连续选中的曲目作为整体移动，到达边界的选中项不动而其余选中项继续移动；移动后仍保持所选，可连续点击调整位置。
3. **加入其他列表…**：把所选曲目同时添加到其他播放列表（菜单排除当前列表，可选择已有列表或「新建播放列表并添加」；已存在的曲目会自动跳过）。
4. **移出播放列表**：确认「确定要从「列表名」移除所选的 N 首曲目吗？」后批量移出（不删除音乐库曲目；若封面引用被移出的曲目则恢复默认封面）。
5. 切换或打开另一个播放列表时自动退出批量模式（删除当前播放列表同样退出）；行右键菜单的单曲操作保持可用。

### 软件更新（自动更新）

「设置 → 软件更新」卡片显示当前版本与打包方式（单文件版 / 文件夹版 zip），并可：

- **启动时自动检查更新**（默认开启，可关闭）：启动后在后台静默请求 GitHub `releases/latest`，发现新版本时在主窗口顶部轻提示「发现新版本 vX.Y.Z，可在『设置 → 软件更新』中下载安装」；
- **检查更新**：手动检测并显示状态——已是最新、发现新版本（附更新说明与「查看 Release 页面」按钮），或失败原因；
- **下载并安装更新**：确认后按当前打包方式执行：
  - **单文件版**：下载 `MiniLrcMusicPlayer-<tag>-win-x64-single.exe`，退出后由后台 PowerShell 脚本替换当前 exe 并重新启动；
  - **文件夹版（zip）**：下载 `MiniLrcMusicPlayer-<tag>-win-x64.zip` 解压到暂存目录，退出后由后台脚本把新文件覆盖到当前安装目录并重新启动（保留曲库等本地数据，它们不在安装目录内）；
- 下载过程显示进度与已下载 / 总大小，并按 Release 中的 `SHA256SUMS.txt` 校验文件完整性；安装目录不可写或校验失败时会中止并在状态行提示，不会破坏现有文件；
- 自动更新只检测 GitHub 最新正式版（Latest Release，不含草稿与预发布）；若最新版本缺少与当前打包方式匹配的附件（例如旧版本只发布了 zip），会提示前往 Release 页面手动下载。

### 播放列表封面

- 点击播放列表封面（或曲目右键菜单「用此曲目封面作为播放列表封面」）：
  - **选择图片…**：复制到 `%LocalAppData%\MiniLrcMusicPlayer\playlist-covers\` 并立即生效；
  - **使用列表内曲目的封面…**：从列表曲目中挑选一首（弹出带封面的选择对话框），封面随该曲目封面变化；
  - **恢复默认封面**：回到渐变占位图。

### ClassLink（ClassIsland）集成

1. 在 ClassIsland 2.x 中安装并启用 [ClassLink 插件](https://github.com/laoshuikaixue/ClassLink-ClassIsland)（默认监听 `127.0.0.1:38973`），在插件设置页生成连接令牌。
2. 打开本应用「设置 → ClassLink」，粘贴令牌并启用上报（主机默认 `127.0.0.1`，端口默认 `38973`）。
3. 状态栏会显示「已连接 · 127.0.0.1:38973」或具体失败原因；ClassIsland 主界面的「ClassLink 歌词」「ClassLink 正在播放」组件即可显示本播放器推送的内容。

推送内容遵循 ClassLink v1 协议：

| 端点 | 说明 |
| --- | --- |
| `POST /v1/state` | 曲目（标题、歌手、专辑、时长）、歌词（`none` / `loading` / `ready`，行内 `words[]` 逐字时间、`translatedLyric`、`romanLyric`、`word.ruby[]` 注音）、播放状态、封面元数据（revision / sha256 / mimeType） |
| `POST /v1/cover?...` | 服务端响应 `coverRequired=true` 时上传封面二进制（jpeg / png / webp），query 带 `protocolVersion / startedAtUnixMs / revision / instanceId / trackKey / hash` |
| `POST /v1/anchor` | 播放中每秒一次的时间锚点（`sequence` 单调递增，`positionMs / state / speed / lyricOffsetMs / sentAtUnixMs`）；拖动进度、暂停 / 继续时立即发送 |
| `POST /v1/heartbeat` | 每 5 秒一次心跳（插件 22 秒无消息即判定断开） |

所有请求带 `Authorization: Bearer <令牌>`；`stateRevision`、`trackRevision`、每段歌词的 `revision` 与封面 `revision` 均单调递增。LRC 行级歌词会以「整行作为单个 word」上报（ClassLink 端据此做整行扫光），QRC / KRC 逐字歌词则上报逐字时间与分配给对应 word 的 Ruby 注音。

### 小窗

- 播放栏右侧按钮或 `Ctrl+M` 进入小窗：主窗口隐藏，小窗显示封面、曲名、歌手、当前歌词（含 Ruby）与翻译、进度条与时间；按钮可上一首 / 播放暂停 / 下一首 / 切换置顶 / 返回主窗口。
- 小窗可拖动、右下角可缩放，位置、大小与置顶状态会保存；再次启动时恢复。

## 项目结构

```text
MiniLrcMusicPlayer.slnx
├─ src/
│  ├─ MiniLrcMusicPlayer.Core/            # 平台无关核心库（net10.0，可单独测试）
│  │  ├─ Models/                          # Track、Playlist、Lyrics（行/字/Ruby/文档）、设置、播放模式、统计
│  │  └─ Services/
│  │     ├─ LibraryService / PlaylistService / SettingsService / MetadataService
│  │     ├─ Lyrics/                       # 解析器（LRC/QRC/KRC、[kana] Ruby）、加解密、打分、缓存、调度
│  │     │  ├─ Providers/                 # QQ 音乐、酷狗、网易云
│  │     │  ├─ Parsers/                   # LrcParser、QrcParser、KrcParser、KanaRubyParser、SecondaryLyricsMerger
│  │     │  └─ Crypto/                    # QqDes、QrcDecrypter、KrcDecrypter、ZlibText
│  │     ├─ Playback/                     # PlaybackQueue（5 种模式）、PlaybackStatsService（权重）
│  │     ├─ Updates/                      # SemVer 比较、GitHub Latest Release 客户端、附件选择、SHA256 校验
│  │     └─ ClassLink/                    # 协议 DTO、载荷构建、ClassLinkReporter（状态/锚点/心跳/封面上报）
│  └─ MiniLrcMusicPlayer/                 # WPF 应用（net10.0-windows10.0.19041.0）
│     ├─ Assets/Fonts/                    # Noto Sans SC / JP（OTF 以 Resource 嵌入程序集）
│     ├─ Controls/                        # LyricsLineView（Ruby/翻译/换行/字体切换）、LyricsView（高亮滚动）
│     ├─ Services/                        # AudioPlayerService（WinRT MediaPlayer + SMTC）、PlaybackService、UpdateService、字体/封面加载
│     ├─ ViewModels/                      # MainViewModel、SettingsViewModel、行/播放列表条目
│     └─ Views/                           # MainWindow、MiniWindow、四个页面、选择/输入对话框
├─ tests/MiniLrcMusicPlayer.Tests/        # xUnit：歌词解析/加解密/优先级/队列与权重随机/ClassLink/更新
├─ .github/workflows/package.yml          # 手动打包 / 发版（zip 文件夹版 + 单文件 exe）
└─ docs/
   ├─ WORKLOG.md                          # 开发工作笔记（调研、决策、问题与验证记录）
   └─ images/                             # README 截图
```

## 设计要点

- **Core 与 UI 分离**：歌词解析、加解密、在线来源、队列与权重随机、ClassLink 协议全部位于 `MiniLrcMusicPlayer.Core`，不依赖 WPF，方便单元测试。
- **播放引擎**：使用 WinRT `Windows.Media.Playback.MediaPlayer`（通过 `net10.0-windows10.0.19041.0` 的 CsWinRT 投影直接调用），同时天然接入 SMTC；`PlaybackService` 用 50ms UI 定时器同步位置、歌词高亮与 SMTC 时间轴。
- **歌词调度**：`LyricsService.ResolveAsync` 严格按优先级取第一份可解析出非空行的歌词；在线部分每个来源 8 秒超时，失败自动尝试下一个来源。
- **歌词解析**：解析器输出原始行 → 按时间戳合并翻译 / 罗马音时间轴（±200ms 容差）→ 规范化（排序、补全行 / 字结束时间、丢弃空行、最后一行兜底时长）。
- **ClassLink 上报器**：后台循环 + 信号唤醒；只有状态被接受后才发送锚点 / 心跳，任何一步失败自动回到「重发完整状态」的重连流程。

## 已知限制

- 在线歌词来源为第三方平台的非官方 Web 接口，可能因平台调整而失效或被限流；可在设置中切换来源或关闭在线搜索。当前未实现 TTML / AMLL 歌词源与对唱 / 背景人声标记（`IsBG` / `IsDuet` 恒为 false）。
- 音频解码能力取决于 Windows 媒体基础（Media Foundation）与本机已安装的解码器。
- 自动更新需要能访问 GitHub API 与 Releases 下载（`api.github.com`、`github.com`、`objects.githubusercontent.com`）；网络不可达时自动检查会静默失败，可到 Release 页面手动下载。自动更新会重启应用；安装目录需对当前用户可写，放在只读位置（如 `Program Files`）时需管理员权限或改用手动下载。
- LRC 行级歌词不包含逐字时间，主界面按行高亮；逐字扫光效果只对 QRC / KRC / 增强型 LRC 生效（ClassLink 端 LRC 会以整行扫光呈现）。

## 许可

本项目代码基于 [MIT License](LICENSE)。第三方组件、字体与协议参考见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
