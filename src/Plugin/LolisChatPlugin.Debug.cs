using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Kernel.Muse;

namespace LolisChat.Plugin
{
    /// <summary>维护用的调试命令（调试台）：导出资源键、把各个窗口渲染成图、预约清空聊天历史。</summary>
    public partial class LolisChatPlugin
    {
        /// <summary>试说：把一个旁路请求发出去，只把她写的话交回来看。不说出口、不进历史。</summary>
        internal async Task<string> Rehearse(string what, MuseRequest req)
        {
            var r = await Kernel.Muse.AskAsync(req).ConfigureAwait(false);
            return $"试说（{what}）：" + (!r.Ok ? "没说成，" + r.Error : r.Silent ? "她没出声" : r.Text);
        }

        private void RegisterHostCommands()
        {
            var c = Kernel?.Console;
            if (c == null) return;
            c.Register("诊断", "诊断：写一份诊断报告到 logs\\诊断-日期.txt（版本、模块和补丁、改过的设置、最近的出错；已脱敏，可以贴进反馈）", _ =>
            {
                string path = DiagnosticReport.Write(this);
                return "写好了：" + path + "\n\n" + File.ReadAllText(path);
            });
            c.RegisterAsync("资源键", "资源键：把 VPet 的全局资源键（主题画刷、样式）写进 resources_keys.txt", async _ => await MW.Dispatcher.InvokeAsync(DumpResources).Task.ConfigureAwait(false));
            c.RegisterAsync("渲染", "渲染：把主面板（聊天、回忆册、她的一天、设置每一页）、工作台、新手引导、角落卡片渲染成 PNG，放在 settings_preview（看排版用）", async _ =>
                await (await MW.Dispatcher.InvokeAsync(RenderPreviews).Task.ConfigureAwait(false)).ConfigureAwait(false));
            c.RegisterAsync("渲染聊天", "渲染聊天：用编的样例聊天，穿着现在这一身渲染成 settings_preview\\chat_worn.png", async _ =>
            {
                string path = Path.Combine(DataDir, "settings_preview", "chat_worn.png");
                await (await MW.Dispatcher.InvokeAsync(() => MainPanel.RenderChat(this, path)).Task.ConfigureAwait(false)).ConfigureAwait(false);
                return "渲染好了：" + path;
            });
            c.RegisterAsync("渲染卡片", "渲染卡片：只把右下角的几种卡片渲染成 PNG，放在 settings_preview（比「渲染」快）", async _ =>
            {
                await (await MW.Dispatcher.InvokeAsync(() => RenderCards(Path.Combine(DataDir, "settings_preview"))).Task.ConfigureAwait(false)).ConfigureAwait(false);
                return "渲染好了";
            });
            c.RegisterAsync("主面板", "主面板 [栏]：打开主面板（聊天 / 回忆册 / 她的一天 / 设置；不写就回到上次那一栏）", async args =>
                await MW.Dispatcher.InvokeAsync(() => { MainPanel.Open(this, args.Length > 0 ? args[0] : null); return "开了"; }).Task.ConfigureAwait(false));
            c.RegisterAsync("设置页", "设置页 [页名] [卡名]：打开主面板的设置，可以直接跳到某页某张卡（比如「设置页 连接与花费 用量」）", async args =>
                await MW.Dispatcher.InvokeAsync(() => { MainPanel.OpenSettings(this, args.Length > 0 ? args[0] : null, args.Length > 1 ? args[1] : null); return "开了"; }).Task.ConfigureAwait(false));
            c.RegisterAsync("渲染样例", "渲染样例：用编的样例数据把聊天、回忆册、她的一天渲染成 PNG，放在 settings_preview\\样例（不带你的任何数据，给 docs/images 用）", async _ =>
            {
                string dir = Path.Combine(DataDir, "settings_preview", "样例");
                await (await MW.Dispatcher.InvokeAsync(() => MainPanel.RenderSamples(this, dir)).Task.ConfigureAwait(false)).ConfigureAwait(false);
                return "渲染好了：" + dir;
            });
            c.RegisterAsync("渲染设置页", "渲染设置页：只把设置逐页渲染成 PNG，放在 settings_preview\\settings（比「渲染」快）", async _ =>
            {
                string dir = Path.Combine(DataDir, "settings_preview");
                await (await MW.Dispatcher.InvokeAsync(() => MainPanel.RenderAll(this, dir, panelTabs: false)).Task.ConfigureAwait(false)).ConfigureAwait(false);
                return "渲染好了：" + Path.Combine(dir, "settings");
            });
            c.RegisterAsync("引导", "引导 [第几步]：打开新手引导（第一次用、还没接模型时启动后会自己打开）", async args =>
                await MW.Dispatcher.InvokeAsync(() => { WelcomeWindow.Open(this, args.Length > 0 && int.TryParse(args[0], out int s) ? s - 1 : 0); return "开了"; }).Task.ConfigureAwait(false));
            c.RegisterAsync("模拟一天", "模拟一天 [上班族|整天|晚上] [少|一般|多]：按现在的设置用假时钟跑一天，列出她几点开口、嘀咕、出委托，估一估花多少钱（不调模型）", async args =>
            {
                string preset = args.Length > 0 && args[0].StartsWith("整") ? "整天在电脑前" : args.Length > 0 && args[0].StartsWith("晚") ? "晚上才在" : "上班族";
                double per = args.Length > 1 ? (args[1].StartsWith("少") ? 0.2 : args[1].StartsWith("多") ? 1.0 : 0.5) : 0.5;
                var o = await System.Threading.Tasks.Task.Run(() => DaySimulator.Run(this, preset, per, Environment.TickCount)).ConfigureAwait(false);
                return $"剧本：{preset}，他每小时找她 {per} 次\n" + DaySimulator.Text(o);
            });
            c.Register("补丁", "补丁：改 VPet 行为的几个 Harmony 补丁挂上没有、现在的 VPet 里还找不找得到目标方法", _ => VPetPatches.Report());
            c.RegisterAsync("兼容检查", "兼容检查：LolisChat 用到的 VPet 接口（补丁、反射调用、存档字段、旅行字段）现在还在不在；VPet 更新以后先跑这个", async _ =>
                await MW.Dispatcher.InvokeAsync(() => CompatCheck.Report(this)).Task.ConfigureAwait(false));
            c.Register("迁移", "迁移 [确认 | 回退]：数据目录搬到 2.0 布局。不带参数是演练（只列出要怎么搬）；确认 = 下次启动时搬（先整份备份、搬完逐个核对，对不上自动退回）；回退 = 下次启动时搬回 1.x（30 天内）", args =>
                args.Length > 0 && args[0] == "确认" ? LayoutMigration.Request(rollback: false)
                : args.Length > 0 && args[0] == "回退" ? LayoutMigration.Request(rollback: true)
                : LayoutMigration.DryRun());
            c.RegisterAsync("主面板自检", "主面板自检：屏幕外开主面板，每一栏和设置每页都搭一遍，跳到某张卡，改一项再撤销，核对文件真的变了又变回来", async _ =>
                await (await MW.Dispatcher.InvokeAsync(() => MainPanel.SelfTest(this)).Task.ConfigureAwait(false)).ConfigureAwait(false));
            c.Register("清空历史", "清空历史 确认：下次启动时清空聊天历史（先备份、先归档）", args =>
            {
                if (args.Length == 0 || args[0] != "确认") return "会清掉全部聊天历史（先备份、先归档）。真要清就发「清空历史 确认」";
                File.WriteAllText(Path.Combine(DataDir, "history_reset.flag"), DateTime.Now.ToString("s"));
                return "下次启动 VPet 时清空；反悔了就删掉数据目录里的 history_reset.flag";
            });
        }

        /// <summary>VPet 的全局资源键（主题画刷、样式）写进 resources_keys.txt。在 UI 线程上调。</summary>
        private string DumpResources()
        {
            try
            {
                var lines = new List<string>();
                void Walk(System.Windows.ResourceDictionary d, string src)
                {
                    foreach (var k in d.Keys)
                    {
                        object v = null;
                        try { v = d[k]; } catch { }
                        string extra = v is System.Windows.Media.SolidColorBrush b ? " = " + b.Color : v is System.Windows.Style s ? " → " + s.TargetType?.Name : "";
                        lines.Add($"{src}\t{(k is Type t ? "{x:Type " + t.Name + "}" : k)}\t{v?.GetType().Name}{extra}");
                    }
                    foreach (var m in d.MergedDictionaries) Walk(m, m.Source?.ToString() ?? src);
                }
                Walk(System.Windows.Application.Current.Resources, "App");
                string path = Path.Combine(DataDir, "resources_keys.txt");
                File.WriteAllLines(path, lines);
                Log.Write($"调试：导出 {lines.Count} 个全局资源键");
                return $"导出了 {lines.Count} 个：{path}";
            }
            catch (Exception ex) { Log.Write("导出资源键失败：" + ex.Message); return "失败了：" + ex.Message; }
        }

        /// <summary>把主面板各栏、设置各页、工作台、新手引导、角落卡片渲染成 PNG（看排版用）。在 UI 线程上调。</summary>
        private async System.Threading.Tasks.Task<string> RenderPreviews()
        {
            string dir = Path.Combine(DataDir, "settings_preview");
            var failed = new List<string>();
            try { WorkConsentWindow.RenderPreview(dir); } catch (Exception ex) { failed.Add("确认窗口"); Log.Write("预览确认窗口失败：" + ex.Message); }
            try { await MainPanel.RenderAll(this, dir); } catch (Exception ex) { failed.Add("主面板"); Log.Write("预览主面板失败：" + ex); }
            try { await WelcomeWindow.RenderAll(this, dir); } catch (Exception ex) { failed.Add("新手引导"); Log.Write("预览新手引导失败：" + ex); }
            try { await RenderCards(dir); } catch (Exception ex) { failed.Add("角落卡片"); Log.Write("预览角落卡片失败：" + ex); }
            try
            {
                // 人设的「旧版本」展开后的样子：现在的人设和最老的那份比
                string persona = DataFile("persona.txt");
                if (File.Exists(persona)) await UiPreview.SaveElement(VersionPanel.Demo("persona.txt", File.ReadAllText(persona)), Path.Combine(dir, "versions_demo.png"));
            }
            catch (Exception ex) { failed.Add("旧版本"); Log.Write("预览旧版本失败：" + ex); }
            try
            {
                // 斜杠指令：编辑器打开着的样子、截图卡片（拿刚渲染的设置页当截图）
                await UiPreview.SaveElement(SlashPanel.Demo(this), Path.Combine(dir, "slash_editor.png"));
                string shot = Path.Combine(dir, "settings", "page00.png");
                if (File.Exists(shot)) await UiPreview.SaveElement(CornerCards.Build(SlashModule.ShotCard(shot, true, () => { }), 0), Path.Combine(dir, "corner_screenshot.png"));
            }
            catch (Exception ex) { failed.Add("斜杠指令"); Log.Write("预览斜杠指令失败：" + ex); }
            return (failed.Count == 0 ? "渲染好了：" : "渲染了一部分（" + string.Join("、", failed) + " 失败，看日志）：") + dir;
        }

        /// <summary>右下角的几种卡片，各一张样例。在 UI 线程上调。</summary>
        private async System.Threading.Tasks.Task RenderCards(string dir)
        {
            // 角落卡片：补看（后面还排着一张）、小纸条
            var lines = new List<LolisChat.Features.Expression.MissedLine>
            {
                new LolisChat.Features.Expression.MissedLine { At = DateTime.Now.AddMinutes(-12), Text = "主人，人家刚研究完树懒为什么那么慢，原来全靠低能耗硬撑喵。" },
                new LolisChat.Features.Expression.MissedLine { At = DateTime.Now.AddMinutes(-3), Text = "你去哪儿啦？回来记得跟我说一声。" },
            };
            await UiPreview.SaveElement(CornerCards.Build(ReplayCard.Card(lines, _ => { }), 1), Path.Combine(dir, "corner_replay.png"));
            await UiPreview.SaveElement(CornerCards.Build(ErrandCards.Open(new[]
            {
                new LolisChat.Features.Abilities.OpenEntry(LolisChat.Features.Abilities.OpenKind.Program, "网易云音乐", @"C:\样例\网易云音乐.lnk"),
                new LolisChat.Features.Abilities.OpenEntry(LolisChat.Features.Abilities.OpenKind.Game, "星露谷物语", @"C:\样例\星露谷物语.lnk"),
            }, (_, __) => { }), 0), Path.Combine(dir, "corner_errand.png"));
            await UiPreview.SaveElement(CornerCards.Build(ErrandCards.Open(new[] { new LolisChat.Features.Abilities.OpenEntry(LolisChat.Features.Abilities.OpenKind.Game, "样例游戏 Sample Quest 2", "steam://rungameid/1") },
                (_, __) => { }, nick: "SQ2"), 0), Path.Combine(dir, "corner_errand_nick.png"));
            await UiPreview.SaveElement(CornerCards.Build(ErrandCards.Kept(LolisChat.Features.Abilities.OpenCatalog.ParseFavorite("小破站、样例站 = example.com").entry, () => { }, () => { }), 0), Path.Combine(dir, "corner_errand_kept.png"));
            await UiPreview.SaveElement(CornerCards.Build(ErrandCards.Rest(new[] { new LolisChat.Features.Abilities.Reminder { Id = 2, Set = Now, Due = Now.AddMinutes(20), Note = "泡面" } }, Now, () => { }), 0), Path.Combine(dir, "corner_errand_rest.png"));
            await UiPreview.SaveElement(CornerCards.Build(NudgeModule.Card(new List<LolisChat.Features.Companion.Nudge> { new LolisChat.Features.Companion.Nudge { At = Now, Text = "时间到啦：泡面" } }, Now), 0), Path.Combine(dir, "corner_nudge.png"));
            var note = new LolisChat.Features.Bond.QuestNote { At = DateTime.Now, Reason = "今日委托他已经连续完成 3 天了", Text = "连着三天都没让我失望呢。\n……才、才没有很感动。\n——" + Who.Name };
            await UiPreview.SaveElement(CornerCards.Build(QuestBookParts.NoteCard(note, () => { }), 0), Path.Combine(dir, "corner_note.png"));
            // 晨间小报：平常的一天、没什么大事的一天，都是编的
            var at = DateTime.Today.AddHours(8.5);
            string art = System.Linq.Enumerable.FirstOrDefault(Directory.GetFiles(PanelSample.Create(Path.Combine(dir, "样例")).PaintingsDir, "*.png"));
            var full = new LolisChat.Features.Expression.MorningInput
            {
                Yesterday = at.AddDays(-1), Chats = 23, Paintings = new[] { "一杯热可可" }, Research = new[] { "猫为什么总爱往高处爬" }, PlanToday = new[] { "学一会儿书法", "画一张画" },
                Dream = "雪落在画纸上，一片一片都变成了小猫，排着队要吃布丁。", Weather = "今天 晴 0~8°C",
                Summary = new LolisChat.Features.Expression.DaySummary { QuestsDone = 2, FirstMood = "平常", LastMood = "美滋滋" },
            };
            var quiet = new LolisChat.Features.Expression.MorningInput { Yesterday = at.AddDays(-1), Chats = 8, PlanToday = new[] { "翻一会儿资料" }, Summary = new LolisChat.Features.Expression.DaySummary { FirstMood = "平常", LastMood = "平常" } };
            await UiPreview.SaveElement(CornerCards.Build(MorningModule.MorningCard(full, "早呀主人，可可画好啦。今天外面冷，围巾别忘了喵。", art, at, () => { }), 0), Path.Combine(dir, "corner_morning.png"));
            await UiPreview.SaveElement(CornerCards.Build(MorningModule.MorningCard(quiet, null, null, at.AddHours(4), () => { }), 0), Path.Combine(dir, "corner_morning_quiet.png"));
            // 游记：样例（不调模型）
            var trip = new LolisChat.Features.Life.TravelTrip { Destination = "海边", End = DateTime.Now.AddMinutes(-2), Minutes = 95 };
            await UiPreview.SaveElement(CornerCards.Build(TravelNoteModule.Card(trip, "（样例）海边的风", "海风比想象中大，帽子差点被吹跑。沙子是暖的，踩上去软软的。\n捡了一块圆圆的白石头，想带回来给你看。下次……要不要一起去？", () => { }), 0), Path.Combine(dir, "corner_travel.png"));
        }
    }
}
