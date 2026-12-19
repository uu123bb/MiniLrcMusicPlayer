# 开发工作笔记 · 2026-12-19

> 项目：MiniLrcMusicPlayer（本地音频播放器 · C# / .NET 10 · WPF + WPF-UI · Noto Sans SC/JP · SMTC · ClassLink）
> 目标：按需求从零实现播放器、歌词管线（含 Ruby 注音与字体切换）、SMTC 与媒体键、ClassLink 上报、小窗、播放模式、播放列表与自定义封面；初始化本地 git 仓库并创建 GitHub 远程仓库同步本笔记。

## 1. 需求拆解

| 模块 | 要点 | 落地 |
| --- | --- | --- |
| 技术栈 | C# .NET、FluentUI、Noto Sans SC / JP、Fluent Design | .NET 10 + WPF + WPF-UI 4.3.0；Noto Sans 四个 OTF 随应用分发 |
| SMTC | 封面、歌手、曲名、时间 + 媒体键 | WinRT `MediaPlayer` + `SystemMediaTransportControls` + `MediaPlaybackCommandManager`，每秒更新 `TimelineProperties` |
| ClassLink | 兼容 laoshuikaixue/ClassLink-ClassIsland | 自实现 v1 客户端：state / anchor / cover / heartbeat |
| 小窗 | 封面、曲名、歌词与翻译、时间轴 | `MiniWindow`：无边框置顶可拖动缩放，复用 `LyricsLineView` |
| 歌词优先级 | 内嵌标签 > 同名 LRC > 在线（参考 MediaIsland）；拿不到不显示 | `LyricsService` 严格按序；在线 QQ（QRC→LRC）/酷狗（KRC）/网易云（LRC）+ 本地缓存 |
| Ruby 与字体 | 日文行 Noto Sans JP、其余 Noto Sans SC；支持 [kana] 振假名 | `KanaRubyParser` 校验和对齐 → `LyricRubySpan` → `LyricsLineView` 绘制在基字符上方 |
| 播放模式 | 顺序、循环、随机（伪随机 + 权重伪真随机） | `PlaybackQueue` 5 模式；权重用 A-Res 无放回抽样 + `PlaybackStatsService` 衰减 |
| 播放列表 | 创建、自定义封面（图片或列表内曲目封面） | `PlaylistService` + `PlaylistPage` + 封面 ContextMenu / 选择对话框 |
| 仓库 | 本地 init + 远程 `uu123bb/MiniLrcMusicPlayer` + 同步笔记 | git + gh；本文件随仓库推送 |

## 2. 调研记录

### 2.1 ClassLink v1 协议（laoshuikaixue/ClassLink-ClassIsland）

阅读插件源码（`Protocol/ClassLinkMessages.cs`、`Services/ClassLinkServer.cs`、`Services/ClassLinkStateService.cs`、`Controls/ClassLinkPresenter.cs`、`Controls/WordLyricsText.cs`）后确认：**播放器是 HTTP 客户端，ClassIsland 插件是服务端**，默认 `http://127.0.0.1:38973`。

- 鉴权：`Authorization: Bearer <token>`，token 由插件设置页生成（64 位 hex），错误返回 401 `invalid_token`。
- `POST /v1/state`（JSON，≤4MB）：`protocolVersion=1`、`instanceId`、`startedAtUnixMs`、`appId/appName/connectorName/connectorVersion/appVersion`、`stateRevision`、`trackRevision`、`trackKey`、`track{id,source,title,artists[{name}],album{name},duration}`、`lyrics{status,revision,source,format,platform,lines[]}`、`playback{positionMs,state,speed,lyricOffsetMs,sentAtUnixMs}`、`cover{revision,hash,mimeType}`。
  - `stateRevision` 必须非递减；等于上次值时服务端只当心跳刷新（不更新内容）→ 客户端每次重发都必须递增。
  - `trackKey` 变化时插件清空封面，并在响应里返回 `coverRequired=true`。
  - 响应：`200 {"message":"ok","coverRequired":bool}`；冲突 `409 stale_or_invalid`。
- `POST /v1/anchor`：`sequence` 单调递增（跨曲目不重置），`trackKey` 必须等于当前曲目；插件用它 + 客户端上报的 `positionMs` + 本机 tick 做进度外推。
- `POST /v1/heartbeat`：每 5s；插件 22s 无消息判离线。
- `POST /v1/cover?protocolVersion=1&startedAtUnixMs=&revision=&instanceId=&trackKey=&hash=`：Content-Type 仅接受 `image/jpeg` / `image/png` / `image/webp`，≤2MB，hash 必须与 state 中一致。
- 歌词行结构（`LyricLineMessage`）：`words[{startTime,endTime,word,romanWord?,ruby?[{startTime,endTime,word}]}]`、`translatedLyric`、`romanLyric`、`startTime`、`endTime`、`isBG`、`isDuet`；时间单位均为毫秒。`status` 为 `none` / `loading` / `ready`；`format` 小写（`lrc` / `qrc` / `krc` / `ttml`）。`LyricsLineSelector` 用「行开始 ≤ 位置 < 行结束」判断当前行，未开始时显示「♪」，因此每行 `endTime` 必须大于 `startTime`。
- 多实例：插件以 `startedAtUnixMs` 最新且未过期的实例为活动源；重连需要等旧实例 22s 超时或时间戳更新。

### 2.2 MediaIsland 歌词实现（bywhite0/MediaIsland，AGPL-3.0）

只参考思路与第三方接口调用方式，代码全部独立编写：

- 来源顺序：AMLL TTML（默认关）、QQ 音乐（逐字优先）、酷狗、网易云；每个来源搜索候选 → 打分 → 依次尝试最佳候选，校验解析出非空行且不是「纯音乐，请欣赏」占位歌词。
- 候选打分（`LyricsCandidateScorer`）：标题精确 +80 / 包含 +45 / 不匹配 -70；歌手匹配 +35 或 +22；专辑 +20 / +12；时长差 ≤2s +45、≤5s +35、≤10s +25、≤20s +10、≤45s -10、更远 -35；Live/Remix 等版本词不一致 -25；合格线：有时长 80、无时长 60。
- 查询词：`标题 - 歌手`、`标题 歌手`、`歌手 - 标题 专辑`、`标题 专辑`、`标题`，依次尝试直到出现合格候选。
- 在线接口：
  - 网易云：`/api/search/get/web?s=&type=1&limit=10` → `/api/song/lyric?id=&lv=-1&kv=-1&tv=-1`（`lrc.lyric` + `tlyric.lyric`）。
  - QQ：搜索（`musicu.fcg` / 兼容接口）→ `lyric_download.fcg`（`version=15&miniversion=82&lrctype=4&musicid=`，XML 里 `content/contentts/contentroma` 为 hex 密文/明文）→ QRC 解密；回退 `fcg_query_lyric_new.fcg?songmid=`（LRC + trans）。
  - 酷狗：`songsearch.kugou.com/song_search_v2` → `lyrics.kugou.com/search` → `lyrics.kugou.com/download?...&fmt=krc`（Base64 密文 KRC）。
- QRC：`[行开始ms,行时长ms]字(开始ms,时长ms)...`，`[kana:...]` 整首注音流；KRC：`[行开始ms,行时长ms]<相对偏移ms,时长ms,0>字...`，`[language:base64]` 为 JSON（type=1 翻译、type=0 罗马音），`[kana:...]` 同上。
- 翻译 / 罗马音作为第二条时间轴，按时间戳（±200ms）合并到主歌词行，而不是按行号。
- `[kana]` 载荷：每个 token 为一个数字覆盖数（0-9）+ 读音（其中的 `(开始,时长)` 片段剔除）；需要按「基字符覆盖总数 == 全文基字符数」判定生成端口径（汉字各 1；连续数字串整体算 1 或逐字算 1；々〆 算或不算，共 4 种候选），全部不吻合则放弃注音避免错位。

### 2.3 技术选型验证

- 环境：.NET SDK 10.0.403 / 9.0.321、git 2.56、gh 2.103.3（已登录 `uu123bb`，repo 权限），NuGet 走 `nuget.azure.cn` 镜像。
- WPF-UI 4.3.0 包内同时有 `net10.0-windows7.0` 程序集（依赖 `WPF-UI.Abstractions`），可用。
- 原型（`/tmp/proto`）：`net10.0-windows10.0.19041.0` + `UseWPF`，`new MediaPlayer()` → `CommandManager.IsEnabled = true` → `player.SystemMediaTransportControls` 可直接拿到并可设置 `DisplayUpdater`；播放 WAV、暂停、跳转、`PlaybackSession.Position` 精度均正常 → 选定 **WinRT MediaPlayer** 作为播放引擎（SMTC/媒体键天然一体），不再引入 NAudio。
- 字体：下载 `notofonts/noto-cjk` 的 `Sans/SubsetOTF/{SC,JP}` Regular + Bold 四个 OTF（约 26MB），以 Content 复制到输出目录，运行时 `new FontFamily(baseUri, "./#Noto Sans SC")`；启动日志确认 `SC=True JP=True Loaded=True`。
- `TagLibSharp 2.3.0`：`Tag.Lyrics` 可覆盖 USLT / Vorbis LYRICS / MP4 ©lyr；ID3v2 `Tag.GetFrames<SynchronisedLyricsFrame>()` 读取 SYLT（`SynchedText.Time` 毫秒 + `Text`）；`Tag.Pictures` 读封面。

## 3. 实现过程

1. **Core 类库**（`src/MiniLrcMusicPlayer.Core`，net10.0）：模型、TagLib 元数据、本地 / 同名文件读取、LRC/QRC/KRC 解析、`KanaRubyParser`、`QqDes`+`QrcDecrypter`、`KrcDecrypter`、`LyricsNormalizer`、`LyricsDocumentBuilder`、候选打分与三个在线来源、缓存、`LyricsService`、`PlaybackQueue`、`PlaybackStatsService`、ClassLink DTO / 载荷构建 / `ClassLinkReporter`、`LibraryService`、`PlaylistService`、`SettingsService`。
2. **测试工程**（xUnit，40 个用例）：LRC 时间戳 / offset / 增强 LRC；QRC 逐字 + kana Ruby（含 `(start,dur)` 剥离、校验和不符放弃、数字串算一个基字符）；KRC 逐字 + language 块 + 解密回环；XML `LyricContent` 提取；规范化补全结束时间；翻译按时间戳合并；日文判定；歌词优先级（内嵌 > 同名 > 缓存 > 在线，GBK/QRC/KRC 本地文件，来源顺序与开关）；播放队列（顺序 / 循环 / 单曲 / 洗牌每轮不重不漏与跨轮边界、历史回退、权重首曲分布 4000 次抽样落在 0.56–0.64、模式切换保持当前曲）；统计衰减 / 阈值放大 / 持久化；ClassLink 载荷（LRC 整行 word、QRC Ruby 分配到字、播放状态与偏移）；ClassLinkReporter 用本地 `HttpListener` 模拟插件完成 state → cover → anchor → heartbeat 全链路与令牌纠错恢复。
3. **WPF 应用**（`src/MiniLrcMusicPlayer`）：`AppServices` 组合根、`AudioPlayerService`、`PlaybackService`、`FontCatalog`、`CoverLoader`、`Converters`、`LyricsLineView`（FormattedText 布局：ruby 行 + 基字符行、自动换行、翻译 / 罗马音换行居中 / 左对齐、活动行加粗）、`LyricsView`（虚拟化无关 ~100 行、双阈值高亮、DP + DoubleAnimation 平滑滚动）、`MainWindow`（TitleBar + 侧边栏 + 四页切换 + 底部播放栏 + Toast）、`NowPlayingPage`（模糊封面背景、封面卡、来源徽标、歌词 / 加载 / 无歌词 / 空状态）、`LibraryPage` / `PlaylistPage`（自定义行模板、右键菜单、双击播放、添加 / 移除 / 上下移、封面向导）、`SettingsPage`、`TrackPickerDialog`、`TextInputDialog`、`MiniWindow`。
4. **图标**：用 Python 生成 256×256 渐变 + 音符的 PNG-in-ICO（`Assets/App.ico`）作为应用图标。

## 4. 遇到的问题与解决

| 问题 | 原因 | 解决 |
| --- | --- | --- |
| QQ 歌词一直回退到 LRC | ① `musicu.fcg` 的 `DoSearchForQQMusicDesktop` 返回 `code 2001` 空列表，`search_for_qq_cp` 返回 HTTP 500；② QRC 解密结果全为 null | ① 改用 `c.y.qq.com/soso/fcgi-bin/client_search_cp?format=json&w=&n=10&p=1&cr=1&new_json=1`（返回完整 id/mid/interval/singer/album），`musicu.fcg` 仅作备用；② 见下一行 |
| QRC 解密失败（DES 输出非 zlib） | `BuildSchedule` 生成轮密钥时把 `BitR`（从 uint 高位取位）误写成 `BitL`，导致 uint 截断成 byte 后全为 0，轮密钥全 0 | 改为 `BitR`；与参考实现逐块对比首个 8 字节输出一致（`789C4D9A5BAF56D7`），真实响应解密成功（UUID 内容为 `<?xml ...><QrcInfos>...`） |
| 网易云搜到「纯音乐，请欣赏」误当有效歌词 | 纯音乐占位歌词通过了打分（90 分） | `LyricsService` 增加占位词过滤（纯音乐请欣赏 / 没有填词的纯音乐 / 请您欣赏等），命中后继续尝试下一来源或下一候选 |
| 在线探针结果确认 | — | QQ「夜に駆ける」QRC：69 行 / 724 字 / 197 个 Ruby 片段 / 66 行翻译与罗马音；KRC、网易云均正常 |
| 列表双击不触发播放 | 自定义 `ListBoxItem` 模板下 `ListBox.MouseDoubleClick` 未触发（子元素处理了首次按下） | 两个列表页改为 `PreviewMouseLeftButtonDown` 判断 `e.ClickCount == 2`，沿视觉树找 `TrackRowViewModel` 后播放 |
| 点击侧边栏播放列表项不切换页面、列表项无法选中 | 自定义 `ListBoxItem` 样式里设置了 `Focusable="False"`，WPF 的 `ListBoxItem` 在 `Focus()` 失败时不执行鼠标选中（点击事件被标记 Handled 但 `SelectedIndex` 仍为 -1，且 `SelectionChanged` 不触发） | 两个列表项样式去掉 `Focusable="False"`，改为 `FocusVisualStyle="{x:Null}"` 隐藏焦点框；侧边栏选中、列表选中与右键菜单恢复正常 |
| 空状态封面下方出现小圆点 | `LyricsBadge` 文本为空时仍保留 padding 渲染成小胶囊 | 文本为空时折叠徽标 |
| `ToggleSwitch` / `MessageBox` 编译错误 | XAML 需 `ui:` 前缀；`using Wpf.Ui.Controls` 与 `System.Windows.MessageBox` 冲突 | 加前缀；改用别名 `WindowBackdropType`，主题枚举 `SystemTheme.Light` 映射到 `ApplicationTheme` |
| SMTC 封面为空（GSMTC 探测 `Thumbnail=False`） | `DisplayUpdater.Thumbnail` 用 `file://` URI 的 `RandomAccessStreamReference.CreateFromUri` 未被接受 | 改从内存流创建：`InMemoryRandomAccessStream` + `DataWriter` 写入封面字节 → `CreateFromStream`；探测确认 `thumb=True` |
| 合成媒体键 `keybd_event(0xB3)` 未驱动播放 | 注入的按键不走外壳的 SMTC 路由，无法模拟真实硬件媒体键 | 保留 SMTC `CommandManager` 标准通路；另外在 `MainWindow` / `MiniWindow` 的 `PreviewKeyDown` 处理 `Key.MediaPlayPause / MediaNextTrack / MediaPreviousTrack / MediaStop` 作为前台兜底 |
| 首次启动偶发直接显示设置页 | 后续日志未复现（疑为旧构建产物残留）；清理调试日志后多次启动均为「正在播放」 | 持续观察 |

## 5. 验证记录

- `dotnet test`：**40 / 40 通过**（约 6–10 秒，含 ClassLinkReporter 的 HTTP 集成测试约 5 秒心跳等待）。
- 在线探针（真实网络）：
  - QQ `夜に駆ける`：score 125，QRC，69 行 / 197 Ruby / 66 翻译 / 66 罗马音；`晴天`：QRC 63 行；`アイドル`、`Lemon`、`群青` 同样 QRC + Ruby。
  - 酷狗：`夜に駆ける` KRC 69 行 / 65 翻译 / 69 罗马音；`Lemon`、`群青` 正常。
  - 网易云：LRC + 翻译正常。
- 界面实测（Win32 模拟鼠标键盘 + 截屏检查）：
  - 深色 / 浅色主题下「正在播放」「音乐库」「设置」渲染正常；Noto Sans SC / JP 字体生效，Noto Sans JP 行带 Ruby 注音（如 沈→しず、溶→と、寂→さび、目→め）。
  - 双击列表行播放；主界面歌词随进度高亮并居中滚动；暂停 / 播放按钮、进度条、音量条正常。
  - 小窗（`Ctrl+M`）：封面、曲名、歌手、Ruby 歌词 + 翻译、进度 00:59/04:21；点击「下一首」切到下一曲；双击小窗返回主窗口并恢复主窗口。
  - 新建播放列表：侧边栏出现「新建播放列表」并自动打开空列表页；「添加曲目」对话框勾选 3 首后添加成功（Toast「已添加 3 首曲目到播放列表」，列表显示序号 / 封面缩略图 / 当前曲目指示）；
  - 播放列表封面：点击封面弹出「选择图片… / 使用列表内曲目的封面… / 恢复默认封面」；通过封面曲目选择对话框选中「晴天」后，页头与侧边栏的播放列表封面同步变为该曲目的橙色封面，Toast 提示成功；`playlists.json` 中 `Cover = { Mode: "Track", TrackId: 3ff22542… }`、`TrackIds` 三项持久化正确；`stats.json` 记录播放次数与权重衰减（1.0 → 0.55 → 0.3025 → 0.166）。
- ClassLink 端到端（Python 模拟服务端，`127.0.0.1:38999`，Bearer `testtoken`）：
  - 收到 `/v1/state` 5 次（初始空状态 → 加载中/就绪切换、切曲），`stateRevision` 1→5，`trackRevision` 1→3；
  - 歌词就绪状态：`夜に駆ける` → `ready/qrc/qqmusic`，69 行、197 个带 Ruby 的 word、66 行翻译；`晴天` → 63 行；
  - `/v1/cover` 3 次（track 切换后按 `coverRequired=true` 重传），查询参数完整（revision、trackKey、hash、instanceId、startedAtUnixMs、protocolVersion=1），Content-Type `image/png`；
  - `/v1/anchor` 19 次，`sequence` 1→19 连续；`/v1/heartbeat` 3 次；全部请求 `Authorization: Bearer testtoken` 通过校验。
  - 示例 Ruby：`沈` → `しず`、`溶` → `と`；示例翻译：「像是沉溺溶化一般」。
- SMTC（外部 `Windows.Media.Control` GSMTC 探针读取本机会话）：
  - 会话列表出现 `MiniLrcMusicPlayer.exe`：`title=夜に駆ける`、`artist=YOASOBI`、`album=THE BOOK`、`end=00:04:21.067`、`thumb=True`；播放后 `status=Playing` 且 `pos` 持续推进（00:07.3 → 00:14.3）。

## 6. 设计取舍与约定

- 播放引擎选 WinRT `MediaPlayer` 而非 NAudio：SMTC 与媒体键开箱即用，解码交给系统媒体基础；代价是未公开逐帧位置回调，用 50ms UI 轮询 `PlaybackSession.Position` 足够歌词高亮。
- 随机模式区分「洗牌（伪随机）」与「权重（伪真随机）」：后者用加权无放回抽样（每轮不放回，轮内不重复）+ 权重衰减（×0.55，下限 0.05；提前切歌 ×0.7；全员低于 0.10 时 ×4 放大，上限 1.0），既保证每首都会轮到，又让常听 / 刚听过的曲目后出现。
- 播放模式增加「单曲循环」；顺序播放到末尾后停止并提示，列表循环回到第一首。
- `上一首`：播放超过 3 秒先回到本曲开头；否则按模式取上一首（随机模式按历史栈回退）。
- 主窗口隐藏进入小窗，小窗关闭 / 双击 / Alt+F4 均拦截为「返回主窗口」；应用仅在主窗口真正关闭时退出并落盘窗口位置。
- 在线歌词只接受「能解析出非空行且非纯音乐占位」的结果；本地标签 / 同名文件解析失败也会继续向下一级回落。
- Ruby 是「行文本上的 UTF-16 锚点（BaseStart/BaseLength/Reading）」，与解析器解耦；界面按行语言选择字体，ClassLink 上报时再分配回逐字 word。

## 7. 后续可做

- AMLL / TTML 歌词源与解析（逐字 + 背景人声 + 对唱），以及制作人员 / 版权行清理开关（参考 MediaIsland 的清理规则）。
- 歌词候选手工切换与「固定歌词」；歌词右键「重新搜索」。
- 播放队列面板、跨曲目搜索、拖放文件到窗口添加到音乐库、托盘图标。
- 播放列表拖拽排序、批量选择曲目。
- 设置中的来源顺序可视化上移 / 下移。
- 安装包（MSIX / Inno Setup）与开机自启；SMTC 缩略图使用当前曲目封面缓存的彩色主色做强调色。

## 8. 迭代记录：GitHub Actions 手动打包与可选发版（2026-12-19）

### 需求与设计

- 新增 `.github/workflows/package.yml`：只通过 `workflow_dispatch` 手动触发（不随 push 自动运行），输入项为 `version`、`release`、`prerelease`、`draft`。
- 流程：`actions/checkout@v7`（`fetch-depth: 0` + `fetch-tags: true`，拉全历史与标签）→ `actions/setup-dotnet@6` 安装 .NET 10 SDK 并启用内置 NuGet 缓存 → 版本解析与校验 → restore → 单元测试 → `dotnet publish -c Release -r win-x64 --self-contained true` → 组装 zip 与 `SHA256SUMS.txt` → `actions/upload-artifact@v7` 上传（保留 30 天）→ 可选 `gh release create`。
- **版本与产物命名**：`version` 接受 `v1.1.0` 或 `1.1.0`（去掉前导 v 与 `+build`，必须匹配 `X.Y.Z[-pre]`）；发版时必须填写版本号且标签 `v<版本>` 不能已存在（本地 tag 与 `git ls-remote` 双重校验）。发版产物 `MiniLrcMusicPlayer-<tag>-win-x64.zip`，仅打包产物 `MiniLrcMusicPlayer-<版本>-dev.<短提交>-win-x64.zip`，不会和正式发行包重名。
- **发版带上该次发版之前的提交**：
  - 标签通过 `gh release create --target "$GITHUB_SHA"` 指向本次运行的提交，该次发版之前的全部提交历史都包含在标签内；
  - Release 说明自动列出提交清单：用 `git describe --tags --abbrev=0 --match 'v*' HEAD` 找当前提交可达的最近版本标签，有则 `prev..HEAD`，无（首次发版）则 `HEAD` 全部历史；每条为 `- 短哈希 主题（作者，日期）`，并注明总数与范围；
  - 同一份说明同时写入包内 `release-notes.md`、`release-notes` 临时文件作为 `--notes-file`，并输出到 Actions 运行摘要（`$GITHUB_STEP_SUMMARY`）；包内另带 `README.md`、`LICENSE`、`THIRD_PARTY_NOTICES.md`、`docs/WORKLOG.md`。
  - 仅打包时说明改为「本次构建包含的提交」，不出现「版本标签」措辞。
- **版本注入**：publish 时传 `-p:Version=<semver> -p:InformationalVersion=<semver> -p:IncludeSourceRevisionInInformationalVersion=false`；`SettingsViewModel.AppVersion` 原先硬编码 `"1.0.0"`，改为读取程序集 `AssemblyInformationalVersionAttribute`（去掉 `+` 元数据），使设置页显示的版本与发版版本号一致，本地构建仍为 `1.0.0`。
- **压缩**：`dotnet publish` 去掉 pdb（`DebugType=none`、`DebugSymbols=false`）；发布目录约 189 MB，zip 约 60 MB 量级（自包含 .NET 10 Desktop 运行时）。
- **CI 安全**：顶层 `permissions: contents: write`（创建 Release 需要），`concurrency` 按 ref 串行不取消；发布脚本通过 `env` 传入输入值，不直接拼接 `${{ inputs.* }}` 到 bash，避免注入；Token 用 `${{ github.token }}` 提供给 `gh`。

### 遇到的问题与处理

| 问题 | 原因 | 处理 |
| --- | --- | --- |
| PowerShell 步骤里带反引号的 Markdown 行内代码报“字符串缺少终止符” | PowerShell 中反引号是转义符，不能像 bash 那样用 `\`` 表示字面反引号 | zip step 的摘要改为数组 + `Add-Content`，不再在 PowerShell 字符串里写反引号 |
| 在 PowerShell 中调用 `[System.IO.Compression.ZipFile]::CreateFromDirectory` 依赖程序集加载 | pwsh 7 默认未加载 `System.IO.Compression.ZipFile` 类型 | 改用内置 `Compress-Archive -CompressionLevel Optimal` |
| 本地模拟中 `git tag` 报 “Terminal is dumb, but EDITOR unset” | 本机 git 配置了签名 / 附注标签，轻量 tag 不传消息触发编辑器 | 模拟测试改用 `-c tag.gpgSign=false -c tag.forceSignAnnotated=false tag -m ...` 创建临时附注标签，用完删除 |
| 首次发版 / 仅打包时说明文案不当 | 初版固定写「更早版本的提交见上一版本的 Release」 | 按 `META_RELEASE` 与是否存在 `prev_tag` 条件生成措辞与标题（dev 包显示 `v<版本>-dev.<短提交>`） |
| `gh release create` 报 `no matches found for \`create\`` | `args` 数组里已含子命令 `release create`，调用处又写了 `gh release create "${args[@]}"`，实际参数变成 `gh release create release create v...`，`gh` 把多余的 `create` 当作待上传文件通配符 | 改为 `gh "${args[@]}"`，并用桩函数本地干跑验证 3 种 flag 组合的参数顺序正确 |
| `SHA256SUMS.txt` 用 `sha256sum -c` 校验报 FAILED | PowerShell `Out-File` 写入 CRLF，`sha256sum` 把 `\r` 算进文件名 | 改用 `[IO.File]::WriteAllText` + `UTF8Encoding(false)` 写单行 LF；CI 产物实测 `od -c` 行尾为 `\n` |

### 验证记录

- 本地 `dotnet build -c Release` 通过；本地 `dotnet publish -c Release -r win-x64 --self-contained true -p:Version=1.0.0 ...` 成功（252 个文件，189 MB），直接启动发布目录的 `MiniLrcMusicPlayer.exe`，日志显示字体 `SC=True JP=True Loaded=True`、主窗口已显示。
- 从 workflow 中提取 bash 步骤做本地模拟：
  - 版本解析：` v1.1.0 ` + `release=true` → tag `v1.1.0`、包名 `MiniLrcMusicPlayer-v1.1.0-win-x64.zip`；空版本 + `release=false` → dev 包名；空版本 + `release=true` → 报错退出；`v1.2` → 格式错误退出；
  - 说明生成：有 `v1.0.0` 标签时列出 `v1.0.0..HEAD` 的 1 个提交；无标签首次发版列出全部 2 个提交；仅打包时标题/标签措辞正确；`$GITHUB_OUTPUT` 的 `file` 输出正常。
- GitHub 实跑（push 后 `gh workflow run package.yml`）：
  - **仅打包**（`release=false`，版本留空）：run [50448021418](https://github.com/uu123bb/MiniLrcMusicPlayer/actions/runs/50448021418)（提交 `80c4b3a`）1m16s 成功，10 个步骤中「创建 GitHub Release（可选）」为 skipped；无 Release、无 tag。Artifact `MiniLrcMusicPlayer-1.0.0-dev.80c4b3a-win-x64`（93,888,346 字节）；下载解压得到 `MiniLrcMusicPlayer-1.0.0-dev.80c4b3a-win-x64.zip`（94,299,293 字节，SHA-256 `18baaa66…`，271 个条目），包含 exe、Core/WPF 程序集、4 个 Noto Sans OTF、`README.md`、`LICENSE`、`THIRD_PARTY_NOTICES.md`、`docs/WORKLOG.md`、`release-notes.md`；包内说明为「本次构建包含的提交」并列出当时的 3 个提交。
  - **发版草稿测试**（`version=v0.0.0-test`、`release=true`、`prerelease=true`、`draft=true`）：
    - 第一次 run [50448791617](https://github.com/uu123bb/MiniLrcMusicPlayer/actions/runs/50448791617) 在 Release 步骤失败，错误 `no matches found for \`create\``；修复调用后重跑（提交 `4012a63`）。
    - 第二次 run [50449057743](https://github.com/uu123bb/MiniLrcMusicPlayer/actions/runs/50449057743) 1m36s 全部通过。GitHub API 中草稿 Release：`name=MiniLrcMusicPlayer v0.0.0-test`、`tag_name=v0.0.0-test`、`target_commitish=4012a6362a20ac9038d561f6f7a04f23697249e8`、`draft=true`、`prerelease=true`，资产 2 个（`MiniLrcMusicPlayer-v0.0.0-test-win-x64.zip` 94,299,450 字节、`SHA256SUMS.txt` 109 字节且为单 LF 结尾、哈希 `5f7c741a…`）；Release 说明列出该次发版之前的全部 5 个提交（`583f749`、`5afe720`、`80c4b3a`、`03e0eed`、`4012a63`）并注明标签指向的提交；草稿状态下远程没有创建 tag（符合 GitHub 行为，Publish 时才建 tag）。
    - 验证完成后 `gh release delete v0.0.0-test --yes` 删除草稿，确认仓库 releases 数 0、远程 tags 数 0，未留测试痕迹。
  - 线上 run 摘要（Step Summary）由两段脚本写入：包含完整版本说明与打包产物信息（包名、大小、SHA-256、Artifact 名）。

### 后续可做

- Release 说明中的提交按时间倒序列出，未按 Conventional Commits 分组；如需分类可再引入分组脚本。
- 可再增加 winget / 便携更新器发布与 MSIX 安装包。

## 9. 迭代记录：选择歌词与在线来源优先顺序（2026-12-19）

### 需求

- **选择歌词**：为当前曲目手动选择歌词来源或候选（自动 / 内嵌标签 / 同名文件 / 本地歌词文件 / 在线候选），并记住到曲目上。
- **调整在线获取的优先顺序**：设置页可启用 / 停用来源，并用上移 / 下移调整在线来源的尝试顺序，调整后立即生效。

### 设计

**Core（Models / Lyrics）**

- `Track.LyricSelection`：手动选择键，随 `library.json` 持久化：`embedded` | `file`（同名歌词文件）| `file:<路径>`（指定的本地歌词文件）| `online:<providerId>`（在线候选，载荷存本地歌词缓存）；`null` 为自动。`LyricsSelectionKey` 负责规范化 / 解析 / `MatchesSource`。
- `LyricsOption`：选择列表的一项（Kind：Auto / Embedded / LocalFile / CustomFile / Online；Key、Title、SourceLabel、Detail、Payload、SourceKind、ProviderId、Score）。
- `ILyricsProvider.FetchCandidatesAsync(query, maxCount, ct)`：多候选接口，带默认实现（回退 `FetchAsync` 单条，方便测试替身）。三来源实现：
  - QQ：候选按 `id:` / `mid:` 去重取最高分；`maxCount == 1` 时逐个顺序尝试（与原行为一致）；`maxCount > 1` 时对前 `maxCount + 1` 个候选**并行**下载（每候选先 QRC 后 LRC），每个候选有 8 秒→6 秒时限，搜索阶段总预算 4 秒（多个搜索词 × 主 / 备接口），过滤纯音乐占位歌词。
  - 酷狗：歌曲候选按 `Hash|Title|Artist` 去重，按分数取前几名逐首请求 KRC 候选并下载，过滤占位。
  - 网易云：搜索列表按打分降序去重，逐首取 `LRC + 翻译`，过滤占位。
- `LyricsService`：
  - `ResolveAsync` 开头调用 `ResolveManualSelection`：`embedded` / `file` / `file:<路径>` / `online:<pid>`（读缓存，`LyricsCacheStore.TryGet(..., validate: false)`，且缓存来源必须与所选来源一致）；所选来源不可用时继续自动流程（回落）。
  - **自动流程的缓存语义调整**：内嵌 → 同名文件之后进入「在线获取」循环，严格按 `ProviderOrder` 遍历已启用来源；当轮到缓存对应的来源时直接返回缓存（高优先来源均未命中，不重复联网）；若在线关闭或所有来源未命中，回退缓存（离线可用）。这样把来源顺序调前之后，旧的低优先缓存不会挡住新的高优先来源，同时保留离线可用。
  - 新增选择相关 API：`GetLocalOptions`、`SearchOnlineOptionsAsync`（并行各来源、单来源 12 秒超时、按来源顺序 + 匹配分排序，每来源最多 5 条）、`CreateCustomFileOption`、`GetSelectedOnlineOption`、`SaveOnlineOption`、`ClearOnlineCache`、`DescribeDocument`（格式 · 逐字/逐行 · 行数 · 翻译 · 罗马音 · Ruby）。
  - `LyricsCacheStore.TryGet` 增加 `validate` 参数（手动选择的在线歌词不校验标题 / 时长）；`LibraryService.UpdateTrack` 修复为：库内同一实例的就地修改（`LyricSelection`、时长回写）也要写回保存——之前因 `AreEquivalent` 对同一引用恒为真而漏存；`AreEquivalent` 增加 `LyricSelection`，`AddFiles` 刷新已有曲目标签时保留用户的 `LyricSelection`。

**WPF**

- 设置页「歌词」卡片：新的「在线来源与获取顺序」列表（序号、名称 + 说明、启用复选框、上移 / 下移箭头；首行上移与末行下移置灰）。`ProviderOrderItemViewModel` 包装一行；`SettingsViewModel.ProviderItems`、`MoveProvider(id, delta)`、`SetProviderEnabled`、`RebuildProviderItems`；旧的只读顺序显示与单独三个 CheckBox 移除。调整即写入 `settings.json`。
- 正在播放页：歌词来源徽章右侧新增「选择歌词」按钮（有曲目时显示）；无歌词面板新增「选择歌词来源…」按钮；点击打开 `LyricsPickerDialog`，应用选择后 Toast 提示实际来源（手选来源不可用回落到其它来源时也会说明）；来源徽章对自定义文件显示「本地歌词文件」。
- `LyricsPickerDialog`：本地项（自动 / 内嵌标签 / 同名文件 / 当前自定义文件）立即列出；在线候选异步搜索，状态行显示进度与结果数，右上角刷新；「选择本地歌词文件…」用 `OpenFileDialog`（`.lrc/.qrc/.krc`），解析失败时状态行提示；初始选中按保存的选择键定位（在线候选优先匹配同一 `ProviderItemId`，其次同来源第一项，缓存项不在候选中时保留为一项）。选择结果由 `Show(owner, services, track)` 返回。
- `PlaybackService`：`ApplyLyricsSelectionAsync(option)` 更新选择（自动清除在线缓存；在线候选写入缓存）→ `_library.UpdateTrack(track)` → 重新解析并返回文档；抽取 `BeginLyricsResolution` / `ReloadLyricsAsync`；`OnSettingsChanged` 比较歌词路由快照（在线开关、`ProviderOrder`、三个来源开关），变化且有当前曲目时重新解析歌词。

### 遇到的问题与处理

| 问题 | 原因 | 处理 |
| --- | --- | --- |
| 选择在线候选后界面歌词变了，但重启后选择丢失（`LyricSelection` 仍为 null） | `LibraryService.UpdateTrack` 对库内同一 `Track` 引用比较 `AreEquivalent` 恒为真，跳过保存 | 找到曲目即写回并 `SaveLocked()`；补充回归测试 `UpdateTrack_Persists_InPlace_LyricSelection` |
| QQ 来源列出 4 个候选耗时 15~25 秒，8 秒默认超时下候选会被整组丢弃；慢候选会拖累其它来源 | 逐候选串行下载（每个 QRC 失败再试 LRC），且搜索阶段最多 5 个查询词 × 主备接口，无总预算 | 选择列表场景并行下载前 `maxCount + 1` 个候选；每候选 6 秒时限；搜索阶段 4 秒总预算；`FetchAsync(maxCount=1)` 仍顺序尝试 |
| 探测时 QQ 候选为 0（4 秒返回） | 当时 `client_search_cp` 返回 HTTP 500 或 ~5s 延迟，`musicu` 备用接口对中文查询返回空 | 不阻塞其它来源；对话框仍显示酷狗 / 网易云候选，QQ 可刷新重试（属第三方接口波动） |
| 调整来源顺序后当前曲目仍显示旧来源缓存 | 自动流程中缓存无条件优先于在线获取 | 缓存改为在在线循环中轮到对应来源时才复用，在线关闭 / 全部未命中时兜底；新增 3 个测试覆盖「顺序变更替换低优先缓存」「高优先失败回退缓存」「关闭在线仍用缓存」 |
| UI 实测中对话框内点击坐标偏移命中错误候选项 | 截图裁剪与原图存在缩放差（截图显示宽度与实际像素不同） | 按实际像素换算坐标；应用选择结果从 `library.json` / 缓存内容验证 |

### 验证记录

- **单元测试**：`dotnet test` 69 / 69 通过（原 40 + 新增 29：手动在线 / 同名 / 自定义文件选择与缓存重启复用、失效回落、来源不匹配回落自动并命中缓存、自动优先级不变、本地候选列表、自定义文件校验、候选搜索的来源顺序 / 启用开关 / 匹配分排序 / 纯音乐过滤 / 默认接口回退、选择键规范化与来源匹配、持久化回归）。
- **在线候选 probe**（真实网络，`FetchCandidatesAsync(q, 4)`）：
  - 酷狗：`夜に駆ける` / `晴天` / `アイドル` 各 4 个 KRC 候选，1.2~1.8 秒；
  - 网易云：各 3~4 个 LRC + 翻译候选，0.35~0.5 秒；
  - QQ：接口正常时 `夜に駆ける` 4 个 QRC 候选（带翻译）、`晴天` 4 个、`アイドル` 3 个；探测期间一度 `client_search_cp` 返回 500，此时 4 秒预算内返回 0 个且不再长时间阻塞。
- **UI 实测**（真实曲库，测试前备份 `%LocalAppData%\MiniLrcMusicPlayer`，测完还原）：
  - 正在播放页出现「选择歌词」按钮；对话框加载完成后显示本地「自动选择」+ 9 条在线候选（酷狗 5 + 网易云 4，按来源顺序与分数），状态「在线候选 9 个 · 按来源顺序与匹配度排序」；QQ 当时 500 无候选。
  - 选网易云候选 → 「使用所选」→ `library.json` `LyricSelection = online:netease`，缓存 `Source=Netease / Lrc / item=1830187577`，徽章变为「歌词来源：网易云音乐 · LRC（逐行）」，界面切换为网易云歌词与翻译；重开对话框默认高亮同一候选。
  - 「选择本地歌词文件…」→ 选取 `ui_custom.lrc`（放在文件对话框当前目录）后列表顶部出现并选中「本地歌词文件：ui_custom.lrc · LRC · 逐行 · 2 行」；应用后 `LyricSelection = file:C:\Users\Purple\Documents\Euro Truck Simulator 2\music\ui_custom.lrc`，界面显示自定义歌词两行，徽章「本地歌词文件 · LRC（逐行）」；重开默认选中该自定义项。
  - 选「自动选择」→ `LyricSelection` 置 null、清除在线缓存后重新按顺序获取（酷狗 KRC 逐字，与初始一致）。
  - 设置页新列表显示 1 QQ 音乐 / 2 酷狗音乐 / 3 网易云音乐；点网易云「上移」→ `settings.json ProviderOrder = ["qqmusic","netease","kugou"]`、界面行序实时更新、当前曲目重新解析后缓存由酷狗变为网易云（Netease LRC）；点「下移」→ 恢复 `["qqmusic","kugou","netease"]`、缓存回到酷狗 KRC。
  - 测试完成已还原 AppData 备份并删除临时歌词文件 / 测试目录，用户曲库与设置恢复原样。
- **GitHub Actions**：推送后手动触发一次仅打包 workflow（`release=false`）：run [50453420455](https://github.com/uu123bb/MiniLrcMusicPlayer/actions/runs/50453420455)（提交 `631eeff`）1m2s 成功，单元测试 / 发布 / 压缩 / 上传全部通过，Release 步骤 skipped；Artifact `MiniLrcMusicPlayer-1.0.0-dev.631eeff-win-x64`（93,911,276 字节）。

## 10. 迭代记录：批量操作（2026-12-19）

### 需求

- 音乐库与播放列表加入批量操作：批量选择曲目，批量添加到播放列表 / 从音乐库移除，批量移出播放列表、上下移动、加入其他列表。

### 设计

**Core**

- `PlaylistService`：
  - `RemoveTracks(playlistId, trackIds)`：按集合移除并返回数量，一次保存 / 一次 `Changed`；被移除曲目恰为封面引用时封面恢复默认；`RemoveTrack` 改为委托。
  - `MoveTracks(playlistId, trackIds, delta)`：批量上移（delta = -1，从前向后扫描）或下移（+1，从后向前扫描），每处相邻的「已选 / 未选」交换一次，使每个选中项向相邻未选中位置移动一格——连续选中的块整体移动，边界处选中项不动；一次保存 / 一次 `Changed`，返回是否发生移动。
  - `RemoveTracksFromAll(trackIds)`：一次性清理多首曲目在所有播放列表中的引用及封面引用；`RemoveTrackFromAll` 改为委托。
- `LibraryService.RemoveMany(trackIds)`：倒序移除匹配曲目，记录并删除对应封面缓存文件，一次保存 / 一次 `Changed`，返回移除数量；`Remove` 改为委托。

**WPF**

- `TrackRowViewModel`：新增 `IsChecked` 与 `CheckedChanged` 事件。
- `MainViewModel` 批量状态：`IsLibraryBatch` / `IsPlaylistBatch`、两个选中集合（`HashSet<string>`）、`HasLibraryChecked` / `HasPlaylistChecked`、`LibrarySelectionSummary` / `PlaylistSelectionSummary`（「已选 N / M 首」）、`LibrarySelectAllText` / `PlaylistSelectAllText`（全部选中时变「取消全选」）、按钮文字（「批量管理」/「完成批量」）；进入 / 退出批量模式清空选择；`Section` 离开对应页面、`OpenPlaylist` / 切换播放列表时退出批量模式；`SearchText` 变化时清空音乐库选择；`RefreshLibrary` / `RefreshCurrentPlaylist` 重建行时订阅行事件并按选中集合恢复勾选（批量移动后选中保持，批量操作后清空）。
- 批量命令：`ToggleLibraryBatch` / `TogglePlaylistBatch`、`ToggleLibrarySelectAll` / `TogglePlaylistSelectAll`、`GetChecked...Ids`、`AddCheckedLibraryTracksToPlaylist` / `ToNewPlaylist`、`RemoveCheckedLibraryTracks`、`AddCheckedPlaylistTracksToPlaylist` / `ToNewPlaylist`、`RemoveCheckedPlaylistTracks`、`MoveCheckedPlaylistTracks`。
- 界面：
  - 两页工具栏 / 头部按钮行新增「批量管理」按钮（进入后变「完成批量」）；新增批量操作栏（音乐库在工具栏下方，播放列表在头部与表头之间），含已选计数、全选 / 取消全选、操作按钮（`IsEnabled` 绑定 `HasChecked`）与「完成」。
  - 两个列表的 DataTemplate 首列加入复选框（批量模式显示，同时隐藏序号与当前播放图标）；表头、列表整体下移一行。
  - `PreviewMouseLeftButtonDown`：批量模式下点击行任意位置切换勾选（点在复选框内时不拦截、交给 CheckBox 自行处理），并吞掉双击播放；退出批量后恢复双击播放与右键菜单。
  - 批量菜单：「添加到播放列表…」列出现有列表 + 「新建播放列表并添加」；播放列表的「加入其他列表…」排除当前列表；确认型操作（批量移除 / 移出）的 MessageBox 显示数量。

### 验证记录

- **单元测试**：新增 `BatchOperationsTests` 8 个用例（批量移除并清理封面引用 / 保留未引用封面 / 单曲委托与边界输入、不连续上移下移、连续块整体移动、边界与无操作、多播放列表跨列表清理、音乐库批量移除与持久化及单次事件）；共享测试 77 / 77 通过。
- **UI 实测**（真实曲库 30 首、播放列表「音」0 首；测试前备份 `%LocalAppData%\MiniLrcMusicPlayer`，测完还原）：
  - 音乐库：点「批量管理」→ 操作栏出现（已选 0 / 30 首、全选、添加到播放列表…、从音乐库移除、完成均按预期禁用/启用），行前复选框显示且序号隐藏；点击两行 → 「已选 2 / 30 首」，两个按钮启用；点「全选」→「已选 30 / 30 首」按钮变「取消全选」；再点取消 → 0，重新勾选 2 首。
  - 点「添加到播放列表…」→ 菜单显示「音（0 首）」与「新建播放列表并添加」；点新建 → Toast「已创建「新建播放列表」并添加 2 首曲目」，`playlists.json` 新列表含所选 2 首（「乌托邦P,星尘 - 完美的真空」「风与飞鸟」），选择清空为 0 / 30，侧边栏出现新列表。
  - 打开新播放列表 → 头部出现「批量管理」→ 进入后显示操作栏与复选框；勾选第 1 首 → 「已选 1 / 2 首」；点「↓」→ Toast「已下移所选 1 首曲目」，顺序变为「风与飞鸟 / 完美的真空」，选中保留在移动后的第 2 行；点「↑」→ 顺序恢复，选中仍保留。
  - 点「移出播放列表」→ 确认框「批量移出播放列表」→ 剩 1 首「风与飞鸟」，「已选 0 / 1 首」；再勾选剩余 1 首 → 点「加入其他列表…」→ 菜单只列「音（0 首）」（当前列表已排除）→ 选择后 Toast「已添加 1 首曲目到播放列表」，「音」变成 1 首；点「完成」退出批量，复选框消失、序号恢复、按钮回到「批量管理」。
  - 音乐库：进入批量，勾选第一行，点「从音乐库移除」→ 确认框「批量移除曲目」→ 音乐库 30 → 29 首（`library.json` 首项变为「少年幻想总是诗」，播放列表中引用保持有效），列表计数与行更新。
  - 测试后已还原 AppData 备份（30 首、播放列表「音」0 首）并删除备份目录。
- **GitHub Actions**：推送后触发仅打包 workflow（`release=false`）：run [50467495352](https://github.com/uu123bb/MiniLrcMusicPlayer/actions/runs/50467495352)（提交 `322c990`）1m2s 成功（测试 / 发布 / 压缩 / 上传通过，Release 步骤 skipped）；Artifact `MiniLrcMusicPlayer-1.0.0-dev.322c990-win-x64`（93,918,414 字节）。

## 11. 迭代记录：单文件打包与 GitHub Latest Release 自动更新（2026-12-19）

### 需求

- CI 增加**单文件打包**（单 exe 自包含，跨机直接运行），与现有文件夹 zip 并存；
- 应用增加**自动更新**：检测 GitHub Latest Release，比较版本，并按**当前应用的打包方式**决定下载哪个产物、如何替换。

### 设计

**Core（`Services/Updates/`，平台无关、可单测）**

- `SemanticVersion`：SemVer 2.0 解析与比较（可选 `v` 前缀、预发布标识按数值 / 字典序、数字标识优先级低于字母标识、忽略 `+build`）；`1.0.0-alpha < alpha.1 < beta < rc.1 < 1.0.0`。
- `UpdateModels`：`PackageKind`（`PortableFolder` / `SingleFile`）、`ReleaseAssetInfo`、`ReleaseInfo`、`UpdateCheckResult`、`UpdateDownloadProgress`。
- `UpdateAssetSelector`：
  - 命名约定：文件夹版 `MiniLrcMusicPlayer-<tag>-win-x64.zip`，单文件版 `MiniLrcMusicPlayer-<tag>-win-x64-single.exe`（tag 自动补 `v`）；
  - 先精确匹配；未命中时按打包方式后缀兜底（`.zip` + `win-x64` / `.exe` + `win-x64` + `single` 或 `win-x64.exe`），忽略 Source code 等无关附件；找不到匹配附件时仍判定有新版本但 `Asset=null`；
  - `Evaluate(release, kind, currentVersion)`：`latest > current` 才算更新（预发布版低于同号正式版）。
- `GitHubReleaseClient`：`GET /repos/uu123bb/MiniLrcMusicPlayer/releases/latest`（15s 超时、404 返回 null、错误提取 GitHub `message` 转 `UpdateException`）；下载附件到 `.part` 再原子替换（30 分钟上限、按时间节流报告进度、校验 Content-Length）；读取 `SHA256SUMS.txt`。
- `UpdateChecksums`：解析 `hash  file` / `hash *file` / CRLF，计算文件 SHA-256（小写 hex）。

**WPF（`MiniLrcMusicPlayer`）**

- `AppInfo`：版本读取程序集 `InformationalVersion`；打包方式检测——文件夹版输出目录存在 `MiniLrcMusicPlayer.dll`，单文件版只有 `MiniLrcMusicPlayer.exe`（不读 `Assembly.Location`，避免单文件发布的 IL3000 分析警告）。
- 字体：`Assets/Fonts/*.otf` 由 `Content` 改为 `Resource`（嵌入程序集），`FontCatalog` 改用 `pack://application:,,,/` 的 `./Assets/Fonts/#Noto Sans SC|JP` 加载，单文件版无需外部字体文件。
- 设置：`AppSettings.AutoCheckUpdates = true`；设置页 `SettingsViewModel.AutoCheckUpdates` / `Update`。
- `UpdateService`（`ObservableObject`，绑定 `StatusText` / `DownloadPercent` / `ProgressVisible` / `CanCheck` / `CanInstall` / `ShowInstallButton` / `ShowReleaseButton` / `ReleaseNotes` 等）：
  - 启动自动检查（`AutoCheckAsync`，失败只写日志）；手动 `CheckAsync`（失败显示在状态行）；发现新版本触发 `UpdateAvailable`，主窗口 Toast 提示 5 秒；
  - `DownloadAndInstallAsync`：下载匹配附件 → 有 `SHA256SUMS.txt` 条目时校验哈希（不一致删除并中止）→ 检查安装目录可写（写探针文件）→ 暂存；单文件版复制到 `updates/staging/<tag>/MiniLrcMusicPlayer.exe`，文件夹版解压到 `payload/` 并检查存在 `MiniLrcMusicPlayer.exe`；
  - 写入 `updates/apply-update.ps1`（仅 ASCII），以隐藏无窗口 PowerShell 启动，传入等待 PID、模式、暂存路径、目标路径、exe、清理路径、日志；返回 true 后设置页调用 `Application.Shutdown()`；
  - 辅助脚本：轮询等待旧进程退出（最长 40 秒）→ `single` 用 `Copy-Item` 重试 30 次替换 exe；`folder` 递归覆盖安装目录所有文件 → 清理暂存与下载 → 启动 exe；全程写 `updates/update.log`；
  - 启动时清理上次残留 `staging` 与 `*.part`；用户数据在 `%LocalAppData%\MiniLrcMusicPlayer`，与安装目录分离。
- 设置页新增「软件更新」卡片：自动检查开关、当前版本 + 打包方式、状态 + 进度条、检查更新 / 下载并安装更新（Primary）/ 查看 Release 页面按钮、可展开的更新说明。
- 设置页 `InstallUpdate_Click` 按打包方式显示确认文案，成功后关闭应用交由脚本替换并重启。

**CI（`.github/workflows/package.yml`）**

- 版本解析新增 `single` 输出：发版 `MiniLrcMusicPlayer-<tag>-win-x64-single.exe`，仅打包 `MiniLrcMusicPlayer-<semver>-dev.<sha>-win-x64-single.exe`；
- 新增单文件发布步骤：`PublishSingleFile=true`、`IncludeNativeLibrariesForSelfExtract=true`、`EnableCompressionInSingleFile=true`、`DebugType=none`，并强制校验发布目录只有 `MiniLrcMusicPlayer.exe` 一个文件；
- 组装步骤复制单文件 exe 重命名到 `artifacts/`，`SHA256SUMS.txt` 生成两行（zip + single.exe，LF）；Artifact 与 Release 同时上传 zip、single.exe、SHA256SUMS.txt；Release 说明与 Actions 摘要列出两种产物、各自校验值与安装/更新方式。

### 遇到的问题与处理

| 问题 | 原因 | 处理 |
| --- | --- | --- |
| 设置页打开时启动失败：`DownloadPercent` 只读却被双向绑定 | `ProgressBar.Value` 默认 `TwoWay` | 绑定显式 `Mode=OneWay`（`IsIndeterminate` 同样显式 OneWay） |
| 单文件发布时编译警告 IL3000（`Assembly.Location` 恒为空） | 分析器针对单文件发布提示 | 改用 `<BaseDirectory>\MiniLrcMusicPlayer.dll` 是否存在判定打包方式，无警告 |
| 单文件版字体无法依赖磁盘 `Assets/Fonts` | 单文件只打包一个 exe，内容文件不会随 exe 保留 | OTF 改为 `Resource`，按 WPF pack URI 加载（文件夹版与单文件版一致） |
| 更新时运行中的 exe / dll 被占用无法覆盖 | Windows 锁定正在运行的可执行文件与已加载程序集 | 后台 PowerShell 脚本等待旧进程退出后再复制，成功后重启；单文件替换失败重试 30 次 |

### 验证记录

- **单元测试**：`dotnet test` 97 / 97 通过（原 77 + 新增 `UpdateTests` 20：SemVer 排序与解析、预发布、附件选择 / 兜底 / 无关附件忽略、版本比较与无匹配附件、`SHA256SUMS` 解析与 SHA-256 计算、GitHub 响应解析与请求头、404 / 403 错误消息、下载进度 / HTTP 失败清理 / 校验文件读取）。
- **单文件发布**：本地 `dotnet publish`（`PublishSingleFile` 等参数同 CI）输出目录仅 `MiniLrcMusicPlayer.exe` 一个文件，约 92.7 MB（97,209,050 字节），无编译警告。
- **运行时烟测**（测试前备份 `%LocalAppData%\MiniLrcMusicPlayer`，测完还原）：
  - 文件夹版与单文件版启动日志均为 `字体加载完成：SC=True JP=True Loaded=True`；`UpdateService` 日志分别识别为「文件夹版（zip）」与「单文件版」；
  - 启动自动检查命中 GitHub Latest Release `v1.0.1`：文件夹版匹配到 `MiniLrcMusicPlayer-v1.0.1-win-x64.zip`；单文件版因该 Release 尚无单文件附件，判定有更新但 `Asset=无`，设置页提示手动前往 Release；主窗口 Toast/Cancel 路径不阻塞启动；
  - **端到端文件夹版更新**（临时测试入口，验证后已移除）：在 `.workbuddy/update-test-app` 运行版本 1.0.0 → 检查发现 v1.0.1 → 下载 94 MB zip → SHA-256 校验通过 → 解压暂存 → 退出后脚本等待进程结束 → 覆盖 271 个文件 → 清理暂存与下载 → 自动重启；`updates/update.log` 记录 `helper started` / `folder updated: 271 files` / `app restarted (success=True)`，新进程日志显示 v1.0.1 启动成功，安装目录出现 `README.md`、`release-notes.md`、`docs/WORKLOG.md` 等发布文件；
  - 测试结束后已还原 AppData 备份并删除临时测试目录与测试入口代码。
