# 第三方组件与协议参考

MiniLrcMusicPlayer 的源代码以 MIT 许可发布（见 `LICENSE`）。下列第三方组件、字体与协议实现思路一并致谢：

## 运行时依赖（NuGet）

| 组件 | 用途 | 许可 |
| --- | --- | --- |
| [WPF-UI](https://github.com/lepoco/wpfui) | Fluent Design 控件、主题、Mica/Acrylic 背景 | MIT |
| [TagLib#](https://github.com/mono/taglib-sharp) (`TagLibSharp`) | 读取音频标签、内嵌歌词、封面与时长 | LGPL-2.1 |
| [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) | `ObservableObject` 等 MVVM 基础设施 | MIT |

## 字体

| 字体 | 许可 |
| --- | --- |
| [Noto Sans SC](https://github.com/notofonts/noto-cjk) Regular / Bold | SIL Open Font License 1.1 |
| [Noto Sans JP](https://github.com/notofonts/noto-cjk) Regular / Bold | SIL Open Font License 1.1 |

字体文件随应用分发于 `src/MiniLrcMusicPlayer/Assets/Fonts/`，未做修改。

## 协议与实现参考

- **ClassLink v1 协议**：[laoshuikaixue/ClassLink-ClassIsland](https://github.com/laoshuikaixue/ClassLink-ClassIsland)（ClassIsland 2.x 插件）。
  本项目的 `ClassLinkReporter` / `ClassLinkPayloadBuilder` 按该插件公开的服务端行为（`/v1/state`、`/v1/anchor`、`/v1/cover`、`/v1/heartbeat`、Bearer 令牌、修订号与锚点序号规则）独立实现客户端。
- **在线歌词获取思路**：参考 [bywhite0/MediaIsland](https://github.com/bywhite0/MediaIsland)（AGPL-3.0）的
  「多来源搜索 → 候选打分 → 逐字/逐行优先级 → 翻译/罗马音按时间戳合并 → `[kana]` 注音校验和」方案。
  本项目仅参考其实现思路与公开的第三方接口调用方式，歌词解析、加解密与调度代码均为独立编写，未复制其源代码。
- **QQ 音乐 QRC 解密**：QRC 载荷的 Triple-DES 变体（S2[23]=15、S4[53]=10）与 24 字节固定密钥属于 QQ 音乐客户端协议，
  由社区在 [Lyricify.Lyrics.Helper](https://github.com/WXRIW/Lyricify-Lyrics-Helper)（Apache-2.0，`Qrc.DESHelper`）中整理公开。
  本项目的 `QqDes` 按这些协议常量与公开位编号约定独立实现。
- **酷狗 KRC 解密**：Base64 → 跳过 `krc1` 魔数 → 16 字节循环 XOR → zlib，为酷狗客户端公开协议格式。
- **在线歌词接口**：QQ 音乐、酷狗音乐、网易云音乐的搜索与歌词接口均为各平台未公开承诺的 Web 接口，
  仅用于按曲目信息获取对应歌词；歌词版权归原权利人所有。接口随时可能调整或失效，届时可在设置中关闭对应来源。
