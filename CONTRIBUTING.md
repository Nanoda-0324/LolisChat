# 参与 LolisChat

先读 [ARCHITECTURE.md](ARCHITECTURE.md) 了解分层。这里是写代码时要守的约定，和「怎么加某样东西」的做法。

## 准备

1. 装 .NET 8 SDK 和 VPet（Steam）。
2. VPet 不在 `C:\Program Files (x86)\Steam\steamapps\common\VPet` 的话，复制 `LolisChat.local.props.example` 为 `LolisChat.local.props`，改成你的路径（这个文件不进仓库）。
3. 常用命令：

| 做什么 | 命令 |
|---|---|
| 编译 | `dotnet build LolisChat.csproj -c Release` |
| 跑测试 | `dotnet run --project tests/CoreTest -c Release`（最后一行是「全部通过」才算过） |
| 换一种系统语言跑测试 | 先设环境变量 `LOLIS_TEST_CULTURE=en-US`（或 `de-DE`），再跑上面那条 |
| 改了开关、提示词、聊天工具以后，看请求变没变 | Git Bash 里 `bash tests/PluginRig/compare.sh [旧提交]`：装真插件、假 VPet、假接口，逐字节比最终请求体，并查「小助手」关着时聊天请求里没有替他办事的工具 |
| 改了到点提醒以后 | Git Bash 里 `bash tests/PluginRig/deliver.sh`：断电、存不上、气泡抛错、取消撞上到点……各走一遍 |
| 改了小助手（打开程序和网站、记收藏、看屏幕）以后 | Git Bash 里 `bash tests/PluginRig/errands.sh`：真插件照剧本走一遍；后面写上几句话，就用你自己的模型接口真说这几句，看她怎么答（花几次对话的钱，不碰你真的数据） |
| 想换一份画画提示词，先看看画出来什么样 | Git Bash 里 `bash tests/PluginRig/paint.sh 模板.txt "题材" …`：用你自己的生图接口真出几张（花出图的钱，不算她画的）；前面加 `DRY=1` 只看最后发出去的提示词 |
| 改了工作台的确认、命令危不危险怎么认以后 | Git Bash 里 `bash tests/PluginRig/work.sh`：真的开工作台，看从聊天带来的活动手前问不问、点了哪个就怎么做（窗口开在屏幕外面，约二十秒） |
| 改了设置页的编辑框、模型档案以后 | Git Bash 里 `bash tests/PluginRig/panel.sh`：真的把设置页点一遍，看没存就换页、关窗口问不问，密钥会不会自己发出去（窗口开在屏幕外面，约二十秒） |
| 改了陪写代码、`/项目` 以后 | Git Bash 里 `bash tests/PluginRig/codemate.sh`：四种开关下各打开了什么，他又动了手还说不说（约一分钟） |
| 改了气泡、姿势、说话的先后以后 | Git Bash 里 `bash tests/PluginRig/pose.sh`：真的 VPet 主控件放在屏幕外面，看一段段播了什么、回执准不准（约一分钟；后面写「坐」「听」这类名字只跑那一段） |
| 改了什么时候做哪个动作以后 | `bash tests/PluginRig/pose.sh 规矩`：设置「动作」页上的每一条都照真的触发走几遍，看她做的是不是表里写的（约一分钟） |
| 改了从 VPet 自带画里挑的那几段（`OfficialCuts`），或者 VPet 更新过画以后 | Git Bash 里 `PACK=动作包文件夹 VPET=VPet文件夹 bash tests/PluginRig/pose.sh 真原画`：每一段按标签做一遍，看插进去了没有、放的是不是那段（约一分钟）；每段拼成一条图，放在每份最后一行写的文件夹里 |
| 改了新手引导、服务商预设以后 | Git Bash 里 `bash tests/PluginRig/first.sh`：空的数据目录，照 [从零到第一句话](docs/从零到第一句话.md) 走到她的第一句话出现在气泡里（约十秒），引导改了步骤教程跟着改 |
| 改了里程碑、回忆册、「她的一天」以后 | Git Bash 里 `bash tests/PluginRig/marks.sh`：装上时补齐只弹一张卡、正好那天实况里只提一次、存不进去时不乱报、重启不报第二遍；前面加 `LOLIS_RIG_SHOTS=文件夹`，顺手把样例画面存成 PNG |
| 改了装扮（攒贴纸解锁的皮肤、气泡、特效）、气泡样子以后 | Git Bash 里 `bash tests/PluginRig/looks.sh`：报一次、换上真的变色又原样还回去、重启（约一分钟）；前面加 `LOLIS_RIG_SHOTS=文件夹`，顺手把几种气泡和卡片存成 PNG |
| 改了成长（做熟了的事）、熟练度以后 | Git Bash 里 `bash tests/PluginRig/growth.sh`：编一份事件簿，看数得对不对、他说到时给没给她那一句、关掉以后还有没有、重启说不说第二遍；前面加 `LOLIS_RIG_SHOTS=文件夹`，顺手把样例画面存成 PNG |
| 往 dll 里嵌了文件、加了 P/Invoke、换了带的 dll 以后 | `.\tools\ModCheck.ps1`：拿装着的 VPet 自己的代码插件检测照一遍，会拦的说出原因（三秒，不启动 VPet）。它拦下的 mod 整个不加载；比如嵌进去的 `.svg` 它不认得，就算没查完。`deploy.ps1`、`pack.ps1` 也会先查 |
| 改了星糖、小铺、节日专属、内容包以后 | Git Bash 里 `bash tests/PluginRig/shop.sh`：开张、得、换、试一试、关了再开、把钟拨到圣诞、存档退回和没了、`examples/HelloPack` 和写坏的包（约一分钟）；前面加 `LOLIS_RIG_SHOTS=文件夹`，顺手把几页存成 PNG；改了皮肤、卡片的样子，加上它跑 `shop.sh 出图 各页`，每一款皮肤、每种角落卡片、设置每一页都出图 |
| 改了日程、自己找事做的套餐以后 | Git Bash 里 `bash tests/PluginRig/schedule.sh`：没套餐先来问、排好的到点去做、提醒照原话说、在日历里真的点一遍（约一分半） |
| 改了她多久动一次、动作怎么挑、作息以后，想看一整天 | Git Bash 里 `PACK=动作包文件夹 bash tests/PluginRig/days.sh 剧本……`：全套动画和真主控件，钟和计时器一起快几十倍，主人照剧本来、说话、摸她；过完给一张表：做了多少动作、哪来的、哪几个小时最密、心气怎么走（40 倍时一天约二十五分钟，几个剧本一起跑；剧本怎么写见文件开头） |
| 要她的动图、宣传片素材 | Git Bash 里 `PACK=动作包文件夹 bash tests/PluginRig/film.sh 剧本.tsv 文件夹`：照剧本演一遍，把她和气泡存成透明底的一帧帧图；屏幕上不出窗口 |
| 加了每隔几秒跑一次的事、动了气泡和陪伴层以后，看占多少电脑 | Git Bash 里 `bash tests/PluginRig/load.sh`：他在用电脑、他全屏打游戏、LolisChat 收工只剩 VPet，各量一段，列出最费的几件事（约一分半）。开着的 VPet 里看：`/调试 耗时` |
| 改了心气的数字以后 | `LOLIS_TEST_ONLY=RangeTests dotnet run --project tests/CoreTest -c Release`：九种用法各过两星期，看还在不在「正常范围」里（几秒钟） |
| 改了聊天里的表情图、它的说明表（`mod/lolischat/chatpics.json`）以后 | Git Bash 里 `bash tests/PluginRig/pics.sh`：没解锁的不提、隔几句给她挑、聊天页有图、图没了只说话，桌面表情几时冒、摆哪儿、自己加的图（约半分钟）；前面加 `LOLIS_RIG_SHOTS=文件夹 VPET=VPet 文件夹`，顺手用官方的图存两张样子 |
| 改了特殊日子、日历以后 | Git Bash 里 `bash tests/PluginRig/festive.sh`：把钟拨到圣诞、跨年夜走一遍（约一分钟） |
| 改了飘字（心气、数值、好感）以后 | Git Bash 里 `bash tests/PluginRig/floats.sh`：真的摸、喂、收工，看头边画出来的是什么、VPet 原来那行还出不出；前面加 `LOLIS_RIG_SHOTS=文件夹`，顺手存几张图 |
| 改了插件协议（`src/Plugin/Api/`）以后 | Git Bash 里 `bash tests/PluginRig/mods.sh`：把示例 mod（`examples/HelloLolis`）和真插件装在一起跑一遍（约四十秒） |
| 改了小游戏以后 | Git Bash 里 `bash tests/PluginRig/play.sh`：从菜单开局点到分出胜负，她来叫他玩，全屏、睡着、他在写代码、关掉、没装动作包各走一遍（窗口开在屏幕外面，约一分半钟）；前面加 `LOLIS_RIG_SHOTS=文件夹`，顺手把卡片存成图 |
| 部署到 VPet | `./deploy.ps1`；加 `-Restart` 让 VPet 存档后自己重启（VPet 没开就只放好 dll） |
| 打发布包 | `./pack.ps1` → `dist\LolisChat-<版本>.zip` |
| 拿一份干净的数据试新装 | mod 文件夹（`VPet\mod\LolisChat`，info.lps 旁边）放一个 `data-dir.txt`，第一行写一个文件夹的完整路径，重启 VPet：数据目录换成那里（新手引导、默认设置都按新装走），自己的 `%APPDATA%\LolisChat` 不动。试完删掉这个文件 |
| 发布前检查 | `./tools/release-check.ps1`（编译 0 警告、测试、搜密钥和私人信息……步骤见 [docs/发布检查.md](docs/发布检查.md)） |

上面几套台架互不影响，可以一起跑：先编好一次，再各自带着 `BUILT=1` 开。

GitHub 上每次推送、每个 PR 都会自动跑测试，中文、英文、德语三种系统语言各跑一遍（`.github/workflows/test.yml`）。插件本体要引用本机的 VPet，云上不编，所以提交前自己编一遍，**0 个警告**。

## 八条硬规矩

1. **分层不能破**：内核和领域里不能出现 `VPet_Simulator`、`System.Windows`（测试工程编译不过就是破了）；内核不引用共用件和领域，共用件不引用领域，领域之间不直接引用（测试「分层没有越级」扫源码拦着）。
2. **不自己让她说话**：想让她开口，向「开口仲裁」提交候选，不要直接调气泡。例外：对他刚做的事的直接回应（聊天的回复、斜杠指令和打分的回执）马上说，用宿主的 `Say`，不排队。
3. **不自己起定时器**：向「心跳」登记任务。例外：界面动画（打字效果、淡出、飘字）可以用窗口自己的 `DispatcherTimer`；重启通道自己起定时器（部署靠它重启 VPet，内核坏了也得能用）。
4. **不自己建模型客户端**：旁路请求一律走「灵感服务」，它会记账、过预算。例外：看图要带图片，走 `SeeImageTool`（灵感服务目前只管文字）；她自己发起的看图先问账房（`CostKind.Vision`）。
5. **花钱前问账房**：她自己发起的出图、看图、搜索、旁路请求都先过「花费账房」。他发起的（他找她聊天、聊天里她调工具、工作台里替他干活）不拦。
6. **设置写在配置类上**：属性加 `[Setting]`，不要去改设置页的代码。
7. **存东西按数据目录的布局放**：新的运行状态用 `kernel.Layout.State("名字.json")`；要读写 1.x 时代就有的老文件（人设、历史、记忆、密钥……）用 `LolisChatPlugin.DataFile("老文件名")`，别自己 `Path.Combine(DataDir, …)`——搬家只改迁移表那一处。读写用 `StateFile<T>`（见 ARCHITECTURE「数据文件怎么读写」），别手写 `Deserialize(File.ReadAllText(…))`。
8. **纯逻辑要有测试**：内核和领域里的每个规则都要在 `tests/CoreTest` 里有断言。

另外 `tests/CoreTest` 的 `RepoTests` 还会扫源码拦住这几条：冷却判断走 `Later.Within`、日期 `ToString` 带 `CultureInfo.InvariantCulture`、界面数字走 `Num.Format` / `Num.Culture`、插件层她感知的时间走内核时钟、默认名只写在 `Who` 里、不直接改 VPet 的钱/经验/属性/好感、编进 dll 的资源只用 VPet 检测认得的扩展名（`.txt` `.json` `.xml` `.lps` `.csv` `.png`）。

## 代码风格

- **命名**：类型、方法、属性用英文 PascalCase，私有字段 `_camelCase`。名字说清是什么，不用缩写。
- **注释、日志、界面文字用简体中文**。注释写「为什么」和「坑在哪」，不复述代码在干什么。每个公开类型都写一句 `<summary>`。
- **文件**：一个文件一个主要类型。超过 300 行就该想想能不能拆；超过 500 行必须拆。
- **新代码打开可空检查**：新文件顶上写 `#nullable enable`。旧代码搬家时顺手加上。
- **异常**：边界处（VPet 事件回调、定时任务、工具执行）兜住并写日志；内部逻辑别吞异常。
- **线程**：碰 VPet 和 WPF 的只能在 UI 线程；内核的服务都是线程安全的，文档里写明。
- **格式**：照 `.editorconfig`：UTF-8、LF、四空格。PowerShell 脚本是 UTF-8 带 BOM、CRLF（Windows PowerShell 5.1 不认无 BOM 的中文）。

## 用户能看到的文字

- **状态、系统提示**：书面、简短、不卖萌，例如「开始学习 · 学画画」「委托完成 · 摸摸头 ×4」「思考中…」。
- **她自己说的话**：可以可爱，但这部分由人设和提示词决定，代码里不写死她的台词（调试用的除外）。
- **不念机制**：数字、规则、奖励给界面显示；给模型的提示里写明「别报数字、别提奖励」，或者干脆不让她知道具体数字。
- **写给模型的字里指用户就写「他」**：发出去之前会按设置换成「她」「TA」（`Who.T`）。系统提示、实况片段、旁路请求的指令、工具说明、历史里的占位句已经统一过一遍；
  新加一条不经过这些的出口（比如工具返回的提示语），自己套一层 `Who.T(...)`。别人写的原文（书页、网页、文件、他说的话）别套，实况片段是原文就用 `raw: true` 挂。
- **小字说明**：名字看得懂的不写。要写就一句话（34 字以内，不用分号，测试对着查），用书面语；例外、边界、「关掉会怎样」写进 `mod/lolischat/about.md` 和使用说明。
- **配色**：浅灰底、白卡片，强调色只用低饱和的蓝灰、淡金、灰粉、灰绿、灰紫，并且只用在小记号上。新界面不能压住 VPet 的输入框、右键菜单和气泡。

## 怎么加……

### 一项设置

在配置类上加属性和 `[Setting]`：

```csharp
[Setting("两次随口一句至少隔", Unit = "分钟", Level = SettingLevel.Tune, Min = 15, Max = 1440)]
public double QuickMinGapMinutes { get; set; } = 180;
```

默认值就是属性的初始值。设置页上的那一行、搜索、「改过」的小圆点、单项和整卡「恢复默认」、撤销都会自动有，不用碰界面代码。

整个配置类是 settings.json 里的一节（类上写 `[SettingsSection("key", "页", "卡")]`）。新的配置类在 `LolisSettings` 里加一行 `new Setting<你的配置类>(store, store.Section<你的配置类>(), null)`（只有迁移 1.x 旧文件才用 `Open<T>("旧文件名.json", ...)`），
模块里读 `host.Settings.你的.Value`（别直接改它的属性）；要改用 `Update(x => ...)`，没写设置说明的键（比如列表里放对象）用 `Patch("路径", 值)`。
读出来要修正的（越界拉回、空列表补上）写成配置类的静态 `Normalize`，作为第三个参数传给 `new Setting<T>`。

设置页怎么排，全看说明：

- **页**只能是 `SettingsPages` 里那些（概览、她、陪伴、她的生活、我们之间、表现、能力与安全、连接与花费、记忆与记录、动作、实验室），测试守着。「动作」是概览下面的一页，不在左边目录里单列（`SettingsPages.ParentOf`）。
- **卡**：同一页同名的卡会合成一张（「作息」就是陪伴和夜间睡眠两节凑的）。属性上写 `Card = "…"` 放到同一页的另一张卡；
  要放到别的页、或者指定在页里的顺序，在类上写 `[SettingCard("卡名", Page = "连接与花费", Order = 2.5, Summary = "…")]`。
- **层**：`Level` 主项一直看得见；`Tune` 收在卡片的「细调」里；`Lab` 只在实验室打开时出现（在「概览」标题上连点五下）。默认看得见的项尽量少。
- **先后**：同一张卡里按写的先后排，`Order` 大的往后；负数的摆在档位上面（「对话模式」）。选项各要一句说明时写 `Notes = "…|…"`，跟着选的那个变；选项少、字短的摆成一排。
- **用不上**：这张卡要看别的一项选了什么才有用，在类上写 `[SettingCard("找你说话", When = "talk=Both", Otherwise = "「被动应答」时用不上")]`，不满足时变灰并写上原因。
- **跟着停**：别处的情形会让它停着（选了「被动应答」、没接模型、桌面上是别的聊天 mod），在 `src/Plugin/Settings/Limits.cs` 的表里加一行：哪一项、停多少、一句为什么。菜单「快捷设置」、设置页、新手引导都照它标，不用各改各的。她自己起头的功能、要模型才能做的开关都该有。
- **总开关**：`Switch = true` 的那项放在卡片标题右边，关着时卡里别的项变淡。一张卡最多一个（测试守着）。
- **花钱**：`Costs = true` 旁边标 ¥。**写法**：`Format = SettingFormat.Time` 的要写成 23:00，写错了设置页不存。
- **档位**：`[SettingPreset("黏人程度", "很独立|…|超黏人", "drive.threshold=55,42,30,22,15; …")]` 一档同时改几项，中间那档通常等于默认值。

不是「一项一项」的内容（模型档案、人设这类大段文字、密钥、用量、状态小字、打开文件夹的按钮）在 `src/Plugin/Settings/SettingsBlocks.cs` 的 `Register` 里一行登记一块（搭法写在那页的 `SettingsBlocks.<页>.cs` 里）：
放在哪页哪张卡、卡里哪个位置（主项上面、下面、细调里）、怎么搭。和某一节的卡同名就放进那张卡，不同名就自成一张。

### 一件定时做的事

```csharp
kernel.Heartbeat.Every("小书架", TimeSpan.FromMinutes(30), _ => TurnPageIfIdle(kernel.World.Current), firstDelay: TimeSpan.FromMinutes(5));
```

要用到的「他在不在」「她在干嘛」「饿不饿」从世界快照 `kernel.World.Current` 里拿，不要自己去查。
要碰 VPet 界面（读存档、开活）就用 `EveryAsync`，在里面 `await MW.Dispatcher.InvokeAsync(...)`：上一次没做完，下一次不会叠上来。

### 她想说的一句话

```csharp
kernel.Voice.Offer(new Utterance("委托", ComposeAnnounceAsync)
{
    Key = "quest:announce", Priority = VoicePriority.Normal, Expires = DateTime.Now.AddMinutes(10), NeedsPresence = true,
});
```

仲裁会在合适的时候（他看得见、不在安静时段、没在跟她说话、离上一句够久）调用 `ComposeAnnounceAsync` 拿到要说的话，再让她说出来。
他让她「安静一会儿」时，只有 `VoicePriority.Urgent` 的会说（线路断了这类），别的等安静完。

### 让一天模拟器也算上它

新功能会自己开口、会花钱的话，给一天模拟器出一块：实现 `ISimPart`（`Tick` 每 30 秒走一拍，用功能自己的规则决定这拍干不干；要说话就往时间线里加一件 `SimEvent`，`CostTag` 写账本里的来源名，好按平均价估钱），
再在 `src/Plugin/Features/Companion/DaySimulator.cs` 的 `Run` 里加进 `parts`。别在模拟器里另写一份规则——陪伴就是把每一拍的编排抽成 `CompanionLoop`，模块和模拟器共用。

### 右下角的一张卡片

```csharp
CornerCards.Show(new CornerCard
{
    Key = "morning:" + day, Head = "早上好", Body = () => BuildReport(), LinkText = "打开她的一天", Link = () => MainPanel.Open(host, MainPanel.Day),
});
```

右下角同时只有一张，别的排队（卡片上写着「还有 N 张」）；同一个 Key 再来就换掉内容。全屏时藏、安静一会儿时先攒着，都不用自己管。必须在 UI 线程调用。

### 做成一件事以后的奖励

心气、爱心、动作、让她记一条记忆，都不直接调别的领域（陪伴、表现、记忆），而是在往事件簿记这件事时带上一份 `Reward`：

```csharp
_k.Journal.Add(JournalKinds.QuestDone, "委托完成 · 摸摸头", new Reward { Morale = 5, Why = "委托完成", Hearts = 8 }.ToData());
```

陪伴订事件簿管心气（正的加、负的软扣），表现管爱心和动作，记忆管 `Remember` 那条。没写奖励的事件谁都不管。

### 一件作品（图、文）

```csharp
kernel.Showcase.Add(new Exhibit { Kind = "picture", Source = "画画", Title = "雪夜", Caption = "画好啦～雪夜", File = path });
```

展台会存盘排队，等他看得见时在气泡里举出来（图片带缩略图，`Kind = "note"` 带卡片），最多等 6 小时。举出来时触发 `Showcase.Shown`，按 `Source` 认领自己的。

### 一门新手艺

实现 `ICraft`（`src/Features/Life/CraftBench.cs`），在模块启动时交给手艺台：

```csharp
internal sealed class PoemCraft : ICraft
{
    public string Name => "写诗";
    public bool Wants(string work) => work.Contains("写作");                          // 挂在哪些活上
    public IReadOnlyList<double> Plan(CraftJob job) => new[] { job.Minutes / 2 };      // 过程：干到一半打草稿
    public async Task<bool> BeginAsync(CraftJob job) { job.Set("topic", await PickTopicAsync()); return true; }
    public async Task StepAsync(CraftJob job, int step) => job.Set("draft", await DraftAsync(job.Get("topic")));
    public async Task FinishAsync(CraftJob job, bool finished, string reason) { if (finished) Present(job.Get("draft")); }
}

host.Crafts.Add(new PoemCraft());
```

什么时候做哪一步（挂在心跳上）、收工时上一步还没做完先等它、`job.Set` 记的东西存盘（VPet 重启后还在干同一件就接着做）、
调试快进（`host.Crafts.FastForward("写诗", ...)`），都由手艺台管。花钱的那步先问账房：`kernel.Budget.Use(CostKind.Image, "写诗")`，
没额度会抛 `OverBudgetException`，接住它按降级处理（不画了、用现成的），别当成接口坏了。

### 一条调试命令

```csharp
console.Register("开活", "开活 <活名> [不加倍]：马上开一件活", args => StartWorkNow(args));
```

会花钱、删东西、搬数据的命令，不带「确认」只说会发生什么，带了才做（「快进作画 确认」「画 确认 …」「迁移 确认」「清空历史 确认」）。

### 改 VPet 自己的行为（Harmony 补丁）

能不改就不改：先找 VPet 的事件和接口。真要改，补丁登记在 `src/Plugin/VPetPatches.cs`（挂在哪个方法、哪个功能用、补丁方法是哪个），
功能模块启动时 `VPetPatches.Apply(...)`、退出时 `VPetPatches.Remove(...)`。挂不上（VPet 更新后对不上）只停用这一个功能并记日志；
补丁方法写成 `internal static`，里面的异常全部自己吞掉，绝不影响 VPet 原来的方法。调试命令「补丁」看每个挂上没有。

`0Harmony.dll` 别改名：平常和别的 mod 共用先装上的那一份，补丁才排得到一起；先装上的太旧时，`OwnHarmony` 才单独装自己带的。
两份 Harmony 互相看不见，改到同一个方法时后来的会冲掉先来的。

### 一个聊天工具

1. 写一个 `ITool`（`src/Features/<领域>/`）：名字、说明、参数、`ExecuteAsync`。说明是写给模型的，指用户写「他」。
2. 在 `LolisChatPlugin` 里建工具表的地方 `.Add(...)`；要按需挂载的，给 `Agent.ToolGate.SetKeywords` 写几个词。
3. 想清楚归不归「小助手」管：替他看、查、办的事默认归它，关着时聊天请求里看不到；只碰她自己的事才写 `AlwaysInChat => true`，并加进测试 `ErrandScopeTests` 的名单。
4. 不会带回外面内容的（算个数、记一笔），名字加进 `TurnContext.Inside`；没加的，用过以后这一轮就按「读过外面的内容」对待。
5. 要花钱或者会碰文件、网络的，先问账房、先过 `ToolGuard`；测试里用假的接口跑一遍。

### 一个姿势

她说话、听、睡着说话时换的样子（`src/Features/Expression/Poses.cs`）。什么时候用哪个写在 `PoseChoice`（纯规则，要测试），一段段怎么播写在 `PoseRun`，插件层的 `PoseTalk` 只管照着播。
图由动作包带，文件夹怎么放见[改装指南](docs/改装指南.md)。播到一半被别的动画顶掉就让开，不要再抢回来；气泡什么时候出、回执什么时候回和姿势无关。

### 我们自己的子 mod

放在 `addons/<名字>/`，各是一个 VPet 插件工程，不引用 LolisChat。要在 VPet 的 mod 设置里打开 LolisChat 的某一页，照 `addons/LolisActions`：
LolisChat 这边在 `SettingsDoor` 里往 VPet 的 `DynamicResources` 放一个 `Action`，那边按名字取出来叫。`PluginName` 要和 `info.lps` 里的 mod 名一样，VPet 才会给它「设置」按钮。
在 `Partners.cs` 里登记时写上 `Ours = true`，概览里就排在「LolisChat 的子 mod」下面。

### 适配一个别家 mod

1. 在 `src/Kernel/World/Partners.cs` 的清单里登记一行：键（`PartnerKeys` 里加一个常量）、创意工坊上的名字、认法
   （不带代码的 mod 写编号或 info.lps 里的名字；带代码的写插件程序集名，只开着没给代码权限的不算）、装了多什么、没装时怎样。
   设置「概览 · 搭配的 mod」、调试命令「搭配」、诊断报告都从这张表读，不用另外改。
2. 功能里用 `kernel.Partners.Has(PartnerKeys.X)` 判断：在就做，不在就当这块不存在（不报错、不提示、不留空壳）。
   纯逻辑要用到的，让模块把「在不在」当参数传进去，领域里不碰 VPet。
3. 要读别家 mod 的数据，写一个只读的桥：全部反射、读不到返回 null，绝不改它的东西；反射的入口加进兼容检查（`CompatCheck`）。
   能看实际能力的就别认 mod（比如比心：看当前形象里有没有比心动作，`PetSpeech` 里查的），那样别人换了同类 mod 也照样能用。
4. 别家 mod 做得到、我们想给没装它的人一个简版的：简版在那个 mod 在时自动让开（比如连点摸摸：`PetClicks.TouchReplayRunning`），设置里留一个开关。

### 用到 VPet 的新东西

新用到 VPet 的方法、字段（尤其是反射调的、只有新版 VPet 才有的），加进 `src/Plugin/Features/Maintenance/CompatCheck.cs` 的清单。
VPet 更新以后先发调试命令「兼容检查」：补丁、反射调用、存档字段、旅行字段一项项列出来在不在，少了哪项就修哪项。
只有新版 VPet 才有的字段用反射读，读不到当没有（比如 `src/Plugin/VPetTravel.cs` 读旅行去哪），别让旧版 VPet 上的人整个功能跑不起来。

## 提交

- 提交说明用中文，第一行写「改了什么」，后面写「为什么」和「怎么验证的」。
- 改了行为就对照 [docs/行为清单.md](docs/行为清单.md) 看看有没有影响别的条目。
- 涉及花钱、改存档、改用户数据的改动，在提交说明里写明。
- 改了默认值、设置的键名、数据目录里文件的格式，写进 [CHANGELOG.md](CHANGELOG.md)；数据格式变了要带迁移（见 ARCHITECTURE「数据目录」）。
