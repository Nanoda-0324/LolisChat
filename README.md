# LolisChat

<sub>English: see [In English](#in-english) at the bottom.</sub>

VPet（虚拟桌宠模拟器）的一个聊天 mod：把桌宠「萝莉斯」变成一个有自己生活的角色。她会聊天、主动开口、自言自语，
自己找事做，画画、研究并留下作品，和你之间攒下小委托和约定。每天早上给自己定个小计划，也能照你排的日程来，你早上回来时递一张昨天的小报；
夜里会做梦，记得你们一起听过的歌，过节知道是什么日子，画得越多（你点的 ♥ 也算）越熟练。纸条下面可以回她一句，她第二天读到。
创意工坊：[LolisChat](https://steamcommunity.com/sharedfiles/filedetails/?id=3864950113)，选装的动作 [LolisActions](https://steamcommunity.com/sharedfiles/filedetails/?id=3864949306)。
她自己不带 AI，要接一家 AI 服务商（有免费的）：第一次用看[从零到第一句话](docs/从零到第一句话.md)。

在 VPet 的设置面板 →「聊天设置」里，「使用模式」选「自定义聊天接口」，下面的下拉框选「LolisChat」，桌面上就能直接打字跟她聊。用 VPet 原版的选项对话、关着聊天框也行，别的都照常，想打字聊就打开主面板；选了别的聊天 mod，它就不再插手。
平时她只陪你聊天；勾上菜单栏里的「小助手」，聊天时也能让她看文件、上网查、打开东西、到点叫你；改文件、跑命令的活在工作台。
菜单栏「自定 → LolisChat」里有主面板和工作台。主面板一个窗口，左边一条能收起来的栏目：聊天（`/1`）、回忆册（研究笔记、小纸条、贴纸、小约定、里程碑、一起听过的歌、她的成长）、相册（VPet 照片图库里解锁的照片按日子排，和她的画）、她的一天（那天做了什么）、日历（一年里的节日和你们的日子，给她、给你自己排日程）、小铺（做委托、实现心愿得星糖，换主面板皮肤、气泡、特效、贴纸样式和话框）、工作台（`/4`）、设置；
VPet 设置 → MOD → LolisChat 的「设置」直接打开主面板的设置。菜单栏里还有「安静一会儿」（一小时或今晚，她先不主动出声）。
第一次装上、还没接模型时会自动打开新手引导（五步：认识她、接上模型、在哪跟她聊、她自己的生活、去哪找她；不接模型也能走完，小动作、小游戏、日程提醒这些照常）。能和她玩什么，看设置「关于 LolisChat」里的「快速上手」。
设置页按「你想做什么」分十页（概览、她、陪伴、她的生活、我们之间、表现、能力与安全、连接与花费、记忆与记录、关于 LolisChat；另有平时收着的「实验室」），改了马上生效，右下角可以撤销。
动作的开关、频率、试做单独一页，从「概览 · 搭配的 mod」进。
不靠别的 mod 也能用；自己的动作 mod「LolisActions」是选装的；别家的专门适配过「\歌舞应援/!」（装了的话，你放歌时她更爱去应援），
设置「概览 · 搭配的 mod」里看认出来没有，详见[使用说明](docs/使用说明.md#搭配的-mod)。

| 聊天 | 她的一天 |
|---|---|
| ![聊天：她主动找你、自言自语、小事插在中间](docs/images/chat.png) | ![她的一天：开口、嘀咕、画、委托、日记](docs/images/day.png) |
| **回忆册** | **设置** |
| ![回忆册：画、笔记、纸条、贴纸、里程碑、成长](docs/images/album.png) | ![设置：按「你想做什么」分页，大多数时候拖档位就够](docs/images/settings.png) |
| **相册** | **日历** |
| ![相册：VPet 图库里解锁的照片按日子排，和她画的画](docs/images/photos.png) | ![日历：节日、你们的日子，哪天照哪套日程来](docs/images/calendar.png) |
| **小铺** | |
| ![小铺：星糖、装扮、能换的样子](docs/images/shop.png) | |

<sub>截图里的聊天和日常是编的样例（调试命令「渲染样例」生成），设置页是默认值。桌宠本体和动画来自 [VPet](https://github.com/LorisYounger/VPet)。</sub>

## 先读这几份

- [docs/从零到第一句话.md](docs/从零到第一句话.md)：第一次用——装上、拿一把密钥（有免费的）、填进去，到她跟你打招呼
- [docs/使用说明.md](docs/使用说明.md)：给用的人——装上、第一次设置、去哪找她、快捷指令、怎么让她安静、花费、隐私、备份和迁移、遇到问题
- [docs/改装指南.md](docs/改装指南.md)：不写代码也能改的——人设、提示词、档位、节日、书架、自定义快捷指令、给工作台加 MCP 工具、直接改 settings.json、内容包；给写 mod 的人：插件协议
- [examples/HelloLolis](examples/HelloLolis/README.md)：一个能照抄的小 mod，怎么给她加工具、让她说一句
- [examples/HelloPack](examples/HelloPack/README.md)：一个能照抄的内容包，不写代码给她加样子、动作、节日和资料
- [ARCHITECTURE.md](ARCHITECTURE.md)：三层（内核 / 领域 / 接 VPet 的桥）、内核的十件东西、各领域、扩展点、数据目录、搬家进度
- [CONTRIBUTING.md](CONTRIBUTING.md)：八条硬规矩，以及怎么加一项设置、一件定时做的事、她想说的一句话、一件作品、一门手艺、一条调试命令
- [docs/行为清单.md](docs/行为清单.md)：每个功能该有的行为，改动后逐条对照
- [CHANGELOG.md](CHANGELOG.md)：每个版本改了什么

## 构建、测试、部署

**只想用的人跳过这一节**，看[从零到第一句话](docs/从零到第一句话.md)；下面是给改代码的人的。

需要 .NET 8 SDK 和 VPet（Steam）。VPet 不在默认位置时，复制 `LolisChat.local.props.example` 为 `LolisChat.local.props`，改成你的路径（这个文件不进仓库）。

```powershell
dotnet build LolisChat.csproj -c Release
dotnet run --project tests/CoreTest -c Release   # 跑全部断言，最后一行要是「全部通过」
.\deploy.ps1 -Restart                            # 部署到 VPet\mod\LolisChat 并重启 VPet（她正在出图时不重启；VPet 没开就只放好 dll，不替你启动）
.\pack.ps1                                       # 打发布包 dist\LolisChat-<版本>.zip（解压到 VPet\mod 就能用）
```

版本号在 `LolisChat.csproj` 的 `<Version>`，改的时候 `mod/info.lps` 的 `ver` 和 [CHANGELOG.md](CHANGELOG.md) 一起改（测试会对）。

## 数据目录 `%APPDATA%\LolisChat`

2.0 布局（`layout.json` 记着版本）：

- `settings.json`：各功能的设置，一个功能一节（`companion`、`paint`、`quests`……；手改也行，2 秒内生效）
- `persona\`：`persona.txt`（人设；新装时放一份默认的，就是仓库里的 `defaults/persona.txt`）、`core_memory.md`（可选：手写的核心记忆）、`holidays.txt`（你自己加的日子，一行一个「日期 名字」）、`prompts\`（主动搭话、画画的提示词）
- `connections\`：`config.json`（对话线路和参数）、`models.json`（模型档案）、`mcp.json`、`keys\`（绘画、看图、联网搜索的密钥）
- `chats\`（聊天历史、工作台历史、`archive\` 归档）、`memory\`（三层记忆）
- `journal\`：事件簿，她身上发生的每件事按月一个文件（开口、心气、开工收工、跟着音乐应援、委托、画……），「她的一天」、聊天记录里的小标签、工作日志都从这里读；调试命令「工作日志 导出」把工作日志排成一份文字
- `state\`：运行状态（心气、委托、画到哪一步、展台、预算、小计划、梦、游记、听过的歌、♥……）
- `logs\`：`log.txt`、`speak_log.txt`（开口日志）、`usage\`（用量账本）
- `backups\`：迁移前、大改前的整份备份（迁移前那份留 30 天，到期自动清掉）；`legacy-v1\` 是 1.x 时代散在各处的旧备份和旧日志；`texts\` 是保存人设、提示词、手写核心记忆之前留的旧版本（每个文件最多 20 份，设置页编辑框下面「旧版本」能和现在逐行对比、放回框里）
- `作品\`：她的画（`画\`）和笔记（`笔记\`，里面还有 `游记\`、`回顾\`）；不进自动备份。早先放在桌面，那里还有的照样读
- `workspace\`：工作区，你自己往里放、自己去翻的文件：书架（`书架\`，她闲着时翻）、自己加的表情图（`表情\`）、画画的参考图和仓库、截图、发言蒸馏本；不进自动备份。早先的版本放在 `VPet\mod\LolisChat\workspace`，那里已经有的接着用
- `save_swap*.txt`：在线换档通道（外部脚本往 `save_swap.txt` 写存档文件名，mod 在线换档，结果写 `save_swap_result.txt`）；默认关，在设置「能力与安全 · 存档保护」的细调里打开
- `away.txt`：熄屏标记。`/2` 熄屏时 mod 自己写，自己写的熄屏脚本也可以写它（一行本地时间）；他回来动了键鼠、或者过了 12 小时，mod 自己作废
- 密钥（`config.json`、`models.json`、`*.key`）用 Windows 数据保护加密，换电脑或换 Windows 账户要重填；`config.json`、`models.json` 里手填的原文也认，下次启动自动加密（绘画、看图、搜索单独的那几把要在设置里填：得一起记下是给哪家的）

从 1.x 的平铺布局搬过来：调试命令「迁移」先演练（列出要怎么搬），「迁移 确认」下次启动时搬（先整份备份、搬完逐个核对内容，对不上自动退回）；
搬完 30 天内「迁移 回退」能原样退回（搬完以后新写的内容也一起带回去）。1.x 写在 VPet 的 `ModData\LolisWorkLog` 里的工作日志，启动时自动导入事件簿。

调试：聊天里发 `/调试 <命令>`，或者在设置「实验室 · 调试命令」里跑（在「概览」标题上连点五下打开「实验室」）；`帮助` 列出全部命令。给脚本用的 `debug.cmd`（一行一条，两秒内结果写进 `debug.out`）默认不认，在同一张卡的细调里打开。

## 致谢

自理（她闲着自己挑活）参考了创意工坊 SelfCare 插件（GPL-3.0）的行为，按行为重写，没有拷代码。
心气低时的几种样子（撒娇、生气、毒舌）、讨吃的、掉档嘀咕和状态面板里的心气条，点子来自创意工坊「情绪对话」，按行为重写，没有用它的代码和台词；连点摸摸也算次数参考了「疯狂摸摸摸」；
天气（快下雨提醒、小报里的天气）借了「WeatherTalk」的点子，数据来自 [open-meteo](https://open-meteo.com)；等回复时的思考动作参考了「SmartLolis」；她按心情自己挑动作，参考了官方 ChatVPet 的播放动作工具；番茄钟参考了官方 DemoClock。
睡下收活用了 [Harmony](https://github.com/pardeike/Harmony)（MIT），见 `libs/THIRD-PARTY.md`。
桌宠本体是 [虚拟桌宠模拟器 VPet](https://github.com/LorisYounger/VPet)（代码 Apache-2.0）；桌宠的动画和内置图片版权归虚拟主播模拟器制作组，见它 README 里的「动画版权声明与授权」。
本仓库不包含 VPet 的任何文件（dll、动画、图片），构建时引用本机装好的 VPet，运行时调用。

## In English

LolisChat is a chat mod for [VPet](https://github.com/LorisYounger/VPet), the desktop pet on Steam. It turns the pet, Lolis, into a character with a life of her own:
she chats with you through any OpenAI-compatible API, starts conversations on her own and mutters to herself, picks her own activities,
paints and researches and keeps what she makes, and builds up small requests and promises with you over the days.

**The interface, the default persona and all prompts are in Chinese, and she replies in Chinese.**

- **Install**: download `LolisChat-<version>.zip` from the releases page and unzip it into VPet's `mod` folder (you should get `VPet\mod\LolisChat\info.lps`).
  Enable LolisChat in VPet's MOD manager, allow it to run code, restart VPet, then choose LolisChat as the chat interface in VPet's settings.
  The first-run guide helps you connect a model (DeepSeek, OpenAI, OpenRouter, a local Ollama and others have presets).
- **Privacy**: everything is stored locally in `%APPDATA%\LolisChat`; API keys are encrypted with Windows DPAPI. Network access is limited to the API endpoints you configure, open-meteo (only after you set a city), Bing for the free web search, and the pages she opens while researching.
- **Build from source**: .NET 8 SDK and a local VPet install; `dotnet build LolisChat.csproj -c Release`, tests with `dotnet run --project tests/CoreTest -c Release`.
  The architecture notes ([ARCHITECTURE.md](ARCHITECTURE.md)) and contribution rules ([CONTRIBUTING.md](CONTRIBUTING.md)) are in Chinese.
- **License**: MIT.

## 许可证

MIT，见 [LICENSE](LICENSE)。默认人设（`defaults/persona.txt`）也在这个许可证下。
