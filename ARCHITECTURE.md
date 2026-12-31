# LolisChat 架构

> 这份写给想读懂、改装或给 LolisChat 加东西的人。代码规范见 [CONTRIBUTING.md](CONTRIBUTING.md)，现有行为的对照清单见 [docs/行为清单.md](docs/行为清单.md)，
> 不写代码能改的地方见 [docs/改装指南.md](docs/改装指南.md)，2.0 是怎么一步步搭起来的见 [CHANGELOG.md](CHANGELOG.md)。

## 一句话

LolisChat 是 VPet（Steam 上的桌宠）的一个 mod，C# / .NET 8 / WPF。它把桌宠「萝莉斯」变成一个有自己生活的角色：
她会聊天、主动开口、自言自语、自己找事做、画画和研究并留下作品、和你之间攒下委托和约定。模型走 OpenAI 兼容接口。

## 分层

```
表层（Host/UI）     你看到的：VPet 原版气泡和动作、飘字、主面板、角落卡片、工作台
   ▲
领域（Features）    她：状态 · 陪伴 · 生活与作品 · 我们之间 · 记忆 · 对话 · 能力
   ▲
内核（Kernel）      每样只有一份：心跳调度 · 世界快照 · 事件簿 · 开口仲裁 · 灵感服务 · 展台 · 花费账房 · 设置模型 · 数据仓 · 调试台
   ▲
桥（Host/Bridge）   接 VPet 和 Windows：VPet 事件与动作、Harmony 补丁、系统感知
```

**依赖只能往下指：**

| 层 | 目录 | 能引用 | 不能引用 |
|---|---|---|---|
| 内核 | `src/Kernel/` | .NET 自身 | VPet、WPF、领域 |
| 共用件 | `src/Core/`：模型客户端、`Msg`、工具接口和挂载、隐私防护、日志、诊断脱敏、配置…… | 内核 | VPet、WPF、领域 |
| 领域 | `src/Features/<领域>/` | 内核、共用件 | VPet、WPF、别的领域（要协作就走内核：事件簿、开口仲裁、展台……） |
| 桥和表层 | `src/Plugin/`：内核接线在 `Plugin/Kernel/`，各领域接 VPet 的模块在 `Plugin/Features/<领域>/`，设置页在 `Plugin/Settings/`，主面板在 `Plugin/Panel/` | 以上全部、VPet、WPF | — |

测试工程 `tests/CoreTest` 编译内核、共用件和领域的源码，也链接绘画请求、搭话结算、线路切换与设置迁移的部分插件源码。测试用临时目录和离线宿主替代 VPet、WPF 和网络传输。引入 VPet 或 WPF 依赖会导致测试工程编译失败。这就是分层的「守门员」。
它也是 GitHub 上每次提交自动跑的那套测试（`.github/workflows/test.yml`，中文、英文、德语三种系统语言各跑一遍）。

## 内核十件套

| 件 | 命名空间 | 管什么 | 为什么只能有一份 |
|---|---|---|---|
| 时钟与心跳 | `LolisChat.Kernel.Time` | 一个每秒一拍的心跳；任务按节拍登记（每隔多久 / 某个时刻一次）；能快进 | 以前 32 个定时器各走各的，会互相抢；快进和模拟也只有统一时钟才做得到 |
| 世界快照 | `LolisChat.Kernel.World` | 每拍一份只读快照：他在不在（在 / 走开 / 熄屏 / 全屏 / 打字中）、她在干嘛、时段、前台、在放的歌、她的几个数 | 「看见」只能有一个定义，否则就会出现「全屏时算被晾着」这类误判 |
| 事件簿 | `LolisChat.Kernel.Journal` | 她身上发生的每件事，按月追加记录；聊天记录小标签、回忆册、日记、工作日志都是它的视图 | 以前七八处各记各的 |
| 开口仲裁 | `LolisChat.Kernel.Voice` | 所有「想说话」变成候选，按优先级、过期、全局间隔、安静时段、全屏、他是否正在打字选出一句；他让她「安静一会儿」（`Hush`）时只放紧急的 | 以前 22 处直接让她说话，会撞车、会扎堆 |
| 灵感服务 | `LolisChat.Kernel.Muse` | 旁路请求：人设 + 挑过的上下文 + 指令 + 输出格式，统一记账、不开思考、静默判断、表情标签；每个请求写明属于哪一类（`Matter`），分时段设置停用的在发出前拦下 | 以前 10 处各建模型客户端 |
| 展台 | `LolisChat.Kernel.Showcase` | 作品（画、笔记、纸条……）排队、存盘，他看得见时一件件拿出来 | 以前各写一份、只在内存，重启就丢 |
| 花费账房 | `LolisChat.Kernel.Budget` | 按类别（聊天、旁路、看图、出图、搜索）的日预算和档位（省钱 / 平衡 / 尽兴）；分时段设置（`HoursSettings`、`SpendHours`）：当前时刻采用哪份档案、哪一类事停用 | 花钱的地方都要先问它 |
| 设置模型 | `LolisChat.Kernel.Settings` | 配置类自带说明（中文名、说明、单位、范围、归属、主项 / 细调 / 实验室），设置页据此生成；默认值、校验、档位、存盘 | 以前 159 项手工接线、默认值靠补丁 |
| 数据仓 | `LolisChat.Kernel.Storage` | 数据目录布局、带版本的文件、自动备份轮换、一次性迁移 | 以前数据目录平铺 83 个文件 |
| 调试台 | `LolisChat.Kernel.Diagnostics` | 一行命令做调试（让她说一句、开活、快进作画……），聊天里 `/调试`、设置「实验室」、数据目录 `debug.cmd`（设置里打开才认）三个入口 | 以前 10 个 `.flag` 文件 |

## 领域

| 领域 | 目录 | 包含 |
|---|---|---|
| 状态 | `Companion` | 心气、开口欲、和 VPet 心情的联动（只往下压，不直接加 VPet 的钱、经验、属性、好感：官方的 mod 规矩，有测试守着）；效果表（哪件事动哪个数、动多少） |
| 陪伴 | `Companion` | 主动搭话、自言自语、作息（夜间睡眠；安静时段是分时段设置里的一份档案）、补看卡片 |
| 生活与作品 | `Life` | 自理（自己找事做）、日程、手艺引擎（画画、研究……三步）、小书架 |
| 我们之间 | `Bond` | 小委托、心愿单、贴纸、小纸条、约定、里程碑、装扮、星糖和小铺、内容包 |
| 小游戏 | `Play` | 猜拳、掷骰子：判输赢、一局结一次、一天发几次心气、她什么时候来叫他玩 |
| 记忆 | `Memory` | 三层记忆、闪回、日记 |
| 对话 | `Dialogue` | 一轮对话 + 工具循环、提示组装、历史与归档、线路切换 |
| 能力 | `Abilities` | 工具、工作台、MCP、危险命令确认、隐私防护、斜杠指令 |
| 表现 | `Expression` | 气泡、动作、姿势、角落卡片、飘字、表情图 |
| 日历与节日 | `Calendar` | 特殊日子、日历、跨年 |
| 感知 | `Senses` | 场景感知、天气、身体记事 |
| 维护 | `Maintenance` | 存档保护、全屏让路（插件层另有兼容检查、迁移、诊断报告、重启通道） |

## 加东西：扩展点

想加一个新功能，不用改内核，接到下面这些点上就行（每个点的写法见 CONTRIBUTING.md「怎么加……」）：

| 想加 | 接到 |
|---|---|
| 一项设置 | 在配置类的属性上写 `[Setting]`，设置页自动出现 |
| 一种由她发起的模型请求 | `MuseRequest` 写明 `Matter`（未写明的按主动搭话处理，用户安排的写 `Always` 或 `ByUser`）；占用名额、记「今天做过了」之前先查 `Muse.RestingFor` |
| 设置页上手搭的一块（状态小字、按钮、大段文字） | 在 `src/Plugin/Settings/SettingsBlocks.cs` 的 `Register` 登记一行，搭法写在对应那页的 `SettingsBlocks.<页>.cs` 里；里面有要点「保存」的框就登记到 `v.Unsaved`（`Kernel/Settings/UnsavedWork.cs`），没存就走会先问他 |
| 主面板的一栏 | 实现 `IPanelTab`，在 `MainPanel` 加 `public const string` 栏名、`Tabs` 行和 `ViewOf` 分支，并同步加进 `SlashActions.PanelTabs`（`RepoTests` 守着） |
| 右下角的一张卡片（晨间小报这类） | `CornerCards.Show(new CornerCard { … })`：同时只显示一张，别的排队；安静一会儿时先攒着 |
| 一天模拟器里的一块（新功能会开口、会花钱时） | 实现 `ISimPart`（`LolisChat.Kernel.Diagnostics`，用功能自己的真规则走一拍），在 `DaySimulator.Run` 里加进去 |
| 一件定时做的事 | 向心跳登记任务 |
| 她想说的一句话 | 向开口仲裁提交候选 |
| 一件作品（图、文） | 放进展台 |
| 做成一件事后的奖励（心气、爱心、动作、记一条记忆） | 往事件簿记这件事时带上 `Reward`（`LolisChat.Kernel.Journal`）；陪伴、表现、记忆各自订事件簿照做，不直接调别的领域 |
| 一门新手艺（比如写诗） | 实现手艺接口的三步：开工、过程、收工 |
| 一个聊天工具 | 实现 `ITool`，在模块里登记。默认归「小助手」开关管（替他看、查、办的事）；只碰她自己的事、关着小助手也该有的，写上 `AlwaysInChat => true`，并加进测试 `ErrandScopeTests` 的名单 |
| 一条调试命令 | 向调试台登记 |
| 实况里的一句 | 登记实况片段 |
| 她的一个新动作（[打哈欠] 这类） | 在 `src/Core/MoodActions.cs` 登记一行（标签、什么情绪下用、VPet 动画名；名字用调试命令「动作表」查） |
| 她的一个动作想放 VPet 自带画里的一段 | `src/Features/Expression/OfficialCuts.cs` 写取哪个文件夹、一共几张、要哪几张，再把动画名写在 `MoodActions` 那一行的最前面，后面留一个取不到时用的；`OfficialCuts.From` 也加一句用的哪一段，动作库「原版改编」照它写；插进形象里归 `PetSpeech.Cuts`。跑 `pose.sh 真原画` |
| 她什么时候做哪几个动作 | 在 `src/Features/Companion/ActBook.cs` 的总表里加一条或改一条；设置「动作」页照表列出来，用的时候走 `ActRules`（他改过的算数） |
| 一件样子（主面板皮肤、气泡、摸头特效、贴纸样式、对话框）、一个节日的专属 | 往 `mod/lolischat/pack.json` 里加一条，图放 `mod/lolischat/art`；写法和别人的内容包一样（docs/改装指南.md「内容包」）。读包 `LookPacks`，画出来 `Wardrobe`，不用改代码 |
| 设置「关于 LolisChat」里的一条说明 | `mod/lolischat/about.md`（文件开头写着怎么写）；要引用一个数，设置里的写 `{节.项}`，代码里的在 `src/Plugin/Settings/AboutFacts.cs` 登记，写 `{=名字}` |
| 一种能换的东西（比如字体） | `LookKind` 加一种，`LookPacks` 里认它要写什么，`Wardrobe` 里配成画刷，`LookPreview` 画个小样，用的地方问 `Wardrobe` |
| 皮肤里一样会动的东西 | 在哪、多亮、第几张图算在 `src/Features/Bond/Live`（不碰界面，CoreTest 里测），画在 `src/Plugin/Panel/Live` 写一个 `LiveBit`，`LiveBit.Of` 里登记，`LookPacks` 的 `live` 里认一个键。定时器、停在哪、出错了怎么办都归 `LiveStage`，别自己开定时器；一种图只画一次，之后只挪位置 |
| 一块跟着皮肤变色的界面 | 别写死颜色，写 `控件.Follow(属性, nameof(PanelDress.Accent))`（`src/Plugin/Panel/Skin.cs`），换皮肤时自己跟着变；写在纸上的（角落卡片、贴纸、纸条）用 `PaperCard` 搭 |
| 一件给星糖的事 | `src/Features/Bond/Stars.cs` 的 `Of`：哪种事件、几颗、键是什么（同一件事要算出同一个键） |
| 适配一个别家 mod | 在 `src/Kernel/World/Partners.cs` 登记一行，功能里 `Partners.Has(...)`：在就做，不在就当没有 |
| 别的 mod 想给她加工具、资料、实况，或请她说一句 | 那个 mod 调 `LolisChat.LolisChatApi`（`src/Plugin/Api/`，只用 .NET 自带类型，可以反射调；能照抄的例子在 `examples/HelloLolis`，写法见 docs/改装指南.md「插件协议」） |

## 数据目录 `%APPDATA%\LolisChat\`（2.0 布局）

| 位置 | 放什么 |
|---|---|
| `settings.json` | 所有功能设置（一个文件分几节） |
| `layout.json` | 布局版本号、迁移记录（根目录另有 `away.txt` 等外部脚本用的文件） |
| `persona\` | 人设、手写核心记忆、各种提示词 |
| `connections\` | 模型档案、绘画接口、`mcp.json`、`cny_rate.txt`、密钥（`keys\`，Windows 数据保护加密） |
| `state\` | 运行状态：心气、委托、作画进度、展台队列…… |
| `journal\yyyy-MM.jsonl` | 事件簿 |
| `chats\` | 聊天历史、工作台历史、归档 |
| `memory\` | 记忆、日记 |
| `logs\` | 运行日志、开口日志（太大就改名 .old 重新开始）、账本（一天一个文件）、诊断报告 |
| `backups\` | 迁移和大改前的自动备份（最多 10 份，日志和工作区不备） |
| `workspace\` | 工作区：他自己往里放、自己去翻的文件（书架、表情图、画画的参考图和仓库、截图、发言蒸馏本）；早先的版本放在 `VPet\mod\LolisChat\workspace`，那边已有的接着用 |

旧布局（1.x，平铺）由迁移工具一次性搬过来：先备份、再演练、逐项核对、确认后才切换，30 天内能退回。

## 数据文件怎么读写

自己的数据文件一律走 `Kernel.AtomicFile`：写是先写临时文件再一步换上去（可留上一版 `.bak`），读用 `ReadJson<T>`，结果分五种：没有、读好了、从备份恢复、坏了（坏的另存一份）、**暂时读不到**（被别的程序占着、没权限）。
暂时读不到的文件**不能当成空的再存回去**，那会把好好的原文件盖掉。`ReadResult.CanOverwrite` 为 false 时，要么等读到了再写（聊天历史：存盘前补读，把这次新说的接在后面），要么这段时间不写（委托簿、预算账本、设置）。写不进去的要如实返回，别当成写上了。

模块自己的小状态文件（上次哪天做梦、回顾写到哪、听过的歌、♥）用 `Kernel.StateFile<T>`，一行打开、一行存：
`_state = new StateFile<DreamState>(_k.Layout.State("dream.json"), JsonOptions.Data, m => Log.Write("梦：" + m));`，改 `_state.Value` 再 `_state.Save()`。
暂时读不到时它先拿空的顶着、不存盘；定时检查开头调 `_state.TryReload()`，读不到就先别做事（不然会拿空的当底子，以为今天还没做过）。
测试「数据文件都走 StateFile / AtomicFile.ReadJson」会扫源码，新代码手写 `JsonSerializer.Deserialize` 读文件会被拦下；解析的不是整个数据文件的（一行一条的记录、命令里的一段）写进它的例外表并注明原因。

## 她叫什么

她的名字跟着 VPet 设置里的宠物名字走：插件启动时把 `Who.NameSource` 接到 VPet 存档，代码里一律用 `Who.Name`（提示词、署名、界面）。人设空的时候用 `Who.Identity`，发人设用 `Who.Persona(原文)`：人设里写的名字对不上时前面补一句以 VPet 的为准。
默认名「萝莉斯」只在 `Who.DefaultName` 写一次，测试「她的名字只写在 Who 里」扫源码；例外只有默认的画、笔记文件夹名（改名不搬她的画）。

## 时间怎么取

她感知的「现在」（实况、日程、当天的统计、回忆册里的「那天」、候选的过期时间）一律走内核时钟：功能模块用 `_k.Clock.Now`，界面用 `host.Now`。这样以后快进、模拟一天时，插件层也跟着走。
真实时间照常用 `DateTime.Now`：气泡倒计时、防连点、文件名里的时间戳、原始感知（键鼠空闲、熄屏标记）、样例数据。哪些文件可以用真实时间列在测试「插件层她感知的时间都走内核时钟」里，新文件要用就加进去并写明原因。

## 界面上的数字

界面上的小数、百分比、千分位按中文写法，不跟系统语言走：`Num.Format($"命中率 {rate:P1}")`，单个数字 `x.ToString("0.0", Num.Culture)`。存进文件、发给模型的数字用 `CultureInfo.InvariantCulture`。测试「界面上的数字按中文写法」会扫设置页、主面板和小窗口。

## 已知的欠账

都是能跑、但不够干净的地方，欢迎来修（修之前先在 issue 里说一声，免得撞车）：

| 欠账 | 现在的样子 | 想要的样子 |
|---|---|---|
| 插件本体不在云上编 | 编译要引用本机装的 VPet 的 dll，所以 GitHub 上只跑测试工程 | VPet 在 NuGet 上有包（`VPet-Simulator.Windows.Interface`），但版本落后游戏（12 月：包 1.1.0.72，游戏 1.10.83），拿旧接口编出来的对错都不准；等包跟上了，本机找不到 VPet 时改用它 |
