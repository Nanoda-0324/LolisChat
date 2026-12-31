using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LolisChat.Core;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.World;

namespace LolisChat.Plugin
{
    // 新手引导的五步各长什么样，和它们用的几个小零件。
    internal sealed partial class WelcomeWindow
    {
        // ---------------- 小零件 ----------------

        private static StackPanel Page(string title, string lead)
        {
            var p = new StackPanel();
            var t = SettingsTheme.Title(title);
            t.Margin = new Thickness(0, 0, 0, 6);
            p.Children.Add(t);
            if (lead != null)
            {
                var l = SettingsTheme.Body(lead, SettingsTheme.SubText);
                l.Margin = new Thickness(0, 0, 0, 14);
                p.Children.Add(l);
            }
            return p;
        }

        /// <summary>一条带小圆点的说明。</summary>
        private static FrameworkElement Point(string head, string text, Brush accent)
        {
            var g = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var dot = PanelParts.Dot(accent);
            dot.Margin = new Thickness(2, 7, 12, 0);
            DockPanel.SetDock(dot, Dock.Left);
            g.Children.Add(dot);
            var t = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = SettingsTheme.BodySize, Foreground = SettingsTheme.Text };
            t.Inlines.Add(new System.Windows.Documents.Run(head) { FontWeight = FontWeights.SemiBold });
            if (!string.IsNullOrEmpty(text)) t.Inlines.Add(new System.Windows.Documents.Run("　" + text) { Foreground = SettingsTheme.SubText });
            g.Children.Add(t);
            return g;
        }

        private static Border Box(UIElement child) => new Border
        {
            Background = SettingsTheme.CardBg, BorderBrush = PanelDress.Plain.Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 0, 0, 12), Child = child,
        };

        // ---------------- 五步 ----------------

        private FrameworkElement Hello()
        {
            var p = Page("认识" + Who.Name, "她是住在你桌面上的 VPet 桌宠。LolisChat 让她能跟你聊天，也有一点自己的生活：");
            p.Children.Add(Point("聊天", "在她头上的输入框打字，或者在主面板的「聊天」里说。", SettingsTheme.BlueGray));
            p.Children.Add(Point("主动搭话", "她攒够了想说的话，就会主动搭话，心情好时也会自言自语。不想被打扰时，可以让她安静一会儿。", SettingsTheme.GrayPurple));
            p.Children.Add(Point("自己找事做", "闲着时自己去玩，想去工作、学习时会先来问你。研究会写成笔记，接上绘画接口后，学画画会真的画一张，都收进回忆册。", SettingsTheme.GrayGreen));
            p.Children.Add(Point("记得你们的事", "聊过的事记在她的记忆里，每天还会补写一篇日记。", SettingsTheme.PaleGold));
            p.Children.Add(Point("小委托", "她会向你提一些小请求：摸摸头、一起听歌、喝口水……完成后可以攒贴纸，解锁小约定。", SettingsTheme.GrayPink));
            var privacy = SettingsTheme.Small("密钥加密保存在本机。对话会带上你正在用的程序。默认对所有模型接口隐藏窗口标题，遮住能识别的敏感内容。使用模型可能产生费用。", SettingsTheme.Faint);
            privacy.Margin = new Thickness(0, 8, 0, 0);
            p.Children.Add(Box(ChoiceRow("address", "pronoun", "她提到你时用哪个字", "写给模型的背景说明里怎么称呼你。她对你说话时仍会叫「你」「主人」。以后可以在设置「她 · 人设」的细调里修改")));
            p.Children.Add(privacy);
            return p;
        }

        /// <summary>几个选项挑一个（称呼这种）：读写 settings.json 那一节的那一项，和设置页是同一份。</summary>
        private FrameworkElement ChoiceRow(string section, string path, string label, string hint)
        {
            var src = _host.Settings.Store.Find(section);
            var s = src?.Descriptor.Find(path);
            var holder = new ContentControl { Focusable = false, VerticalAlignment = VerticalAlignment.Center };
            void Draw()
            {
                if (s == null) return;
                var options = s.Options;
                string now = Convert.ToString(s.GetValue(src.Current));
                int current = options.ToList().FindIndex(o => o.value == now) + 1;
                holder.Content = SettingsTheme.Segments(options.Select(o => o.label).ToList(), current, level =>
                {
                    try
                    {
                        src.Write(new Dictionary<string, JsonNode> { [s.Path] = SettingsHistory.ToJson(s, options[level - 1].value) });
                        Log.Write($"新手引导：{label} → {options[level - 1].label}");
                    }
                    catch (Exception ex) { Log.Write("新手引导：没存上 " + ex.Message); }
                    Draw();
                });
            }
            Draw();
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            DockPanel.SetDock(holder, Dock.Right);
            row.Children.Add(holder);
            row.Children.Add(new StackPanel { Children = { SettingsTheme.Body(label), SettingsTheme.Small(hint, SettingsTheme.Faint) } });
            return row;
        }

        private FrameworkElement Model()
        {
            var p = Page("接上模型", "接入一家 AI 服务商后，她才能与你对话。选择服务商，点「获取密钥」注册并复制密钥，粘贴后点「保存并使用」，会自动测试是否可用。");
            var status = SettingsTheme.Small("", SettingsTheme.SubText);
            void Refresh()
            {
                bool need = NeedsModel(_host);
                string profile = string.IsNullOrWhiteSpace(_host.Config?.Profile) ? _host.Config?.Model : _host.Config.Profile;
                status.Text = need ? "" : $"✓ 当前使用「{profile}」，可在设置中更换。";
                status.Foreground = SettingsTheme.Darken(SettingsTheme.GrayGreen, 0.75);
                status.Visibility = need ? Visibility.Collapsed : Visibility.Visible;
            }
            Refresh();
            p.Children.Add(status);
            var leaveErr = SettingsTheme.Small("", SettingsTheme.Bad);
            leaveErr.Margin = new Thickness(0, 4, 0, 0);
            leaveErr.Visibility = Visibility.Collapsed;
            p.Children.Add(leaveErr);
            var editor = new ModelPanel(_host, _modelWork);
            var root = editor.Root;
            root.Unloaded += (_, __) => editor.StopFetching();
            root.Margin = new Thickness(0);
            SettingsTheme.Soften(root);
            p.Children.Add(Box(root));
            editor.ProfilesChanged += () => { _host.ReloadConfig(); Refresh(); };   // 存下了：上面那行马上跟着变
            // 填了没点保存就走：替他存上；存不成就在窗口里显示原因并停在这一步
            _leave.Add(() =>
            {
                if (_closeConfirmed) return true;
                // 密钥填了、模型还空着：存得下，可她说不出话。只拦往下走；往回走、关窗口不拦
                if (_forward && editor.NeedsModelName)
                {
                    leaveErr.Text = "尚未选择模型：请点「抓取模型」选择，或手动填写模型名";
                    leaveErr.Visibility = Visibility.Visible;
                    return false;
                }
                string r = editor.SaveIfChanged(out bool error);
                if (r != null) Log.Write("新手引导：离开时 " + r);
                if (!error) { leaveErr.Visibility = Visibility.Collapsed; return true; }
                leaveErr.Text = r + "（请修改后再点「下一步」，或先点「保存并使用」）";
                leaveErr.Visibility = Visibility.Visible;
                return false;
            });
            // 先摆要填的；不想接的往下看得到这一句
            if (NeedsModel(_host))
            {
                var skip = Box(new StackPanel { Children = {
                    SettingsTheme.Body("不接模型也能用"),
                    SettingsTheme.Small("小动作和摸头反应、小游戏、日程提醒、专心计时、天气、相册都照常，她说的是 VPet 自带的话。想先这样，直接点「下一步」。", SettingsTheme.SubText) } });
                skip.Margin = new Thickness(0, 12, 0, 12);
                p.Children.Add(skip);
            }
            return p;
        }

        private FrameworkElement WhereToTalk()
        {
            var p = Page("在哪跟她聊", "两种都可以，随时能切换：右键点她 → 自定 → 快捷设置 → 聊天窗口。");
            p.Children.Add(Point("LolisChat 的输入框", "选「Agent 式」。右键点她就能打字。", SettingsTheme.BlueGray));
            p.Children.Add(Point("VPet 原版的对话", "选「桌宠式」或「关闭」。她头顶没有输入框，打字和 /指令 都在主面板的「聊天」里输入，其他照常。", SettingsTheme.GrayGreen));
            var status = SettingsTheme.Body("");
            void Refresh()
            {
                var now = _host.Talking();
                status.Text = now switch
                {
                    TalkMode.Ours => "✓ 现在是 LolisChat 的输入框。",
                    TalkMode.Original => "✓ 当前是 VPet 原版的对话，或者已关闭聊天框。这样使用也可以。",
                    TalkMode.Other => "当前由其他聊天模组接管，LolisChat 暂时不说话。切换后请点下面的「再看一眼」。",
                    _ => "VPet 还没有准备好，请等几秒后点下面的「再看一眼」。",
                };
                status.Foreground = now is TalkMode.Ours or TalkMode.Original ? SettingsTheme.Darken(SettingsTheme.GrayGreen, 0.75) : SettingsTheme.Text;
            }
            Refresh();
            p.Children.Add(Box(status));
            var again = SettingsTheme.Button("再看一眼");
            again.HorizontalAlignment = HorizontalAlignment.Left;
            again.Click += (_, __) => Refresh();
            p.Children.Add(again);
            return p;
        }

        private FrameworkElement Life()
        {
            var p = Page("她自己的生活", "下面几项用默认设置就可以，也可以先关闭几项。以后都能在主面板「设置」里修改，立即生效。");
            // 这一页的改动（换一套玩法、下面几行单独改的）记在一处：撤销从最后改的那样退起，不会把后来自己调的盖回去
            var history = new SettingsHistory();
            var undo = SettingsTheme.LinkButton("");
            undo.HorizontalAlignment = HorizontalAlignment.Left;
            var box = new StackPanel();
            var problem = SettingsTheme.Small("", SettingsTheme.Bad);
            problem.Visibility = Visibility.Collapsed;
            void After(string log)
            {
                problem.Visibility = Visibility.Collapsed;
                Log.Write("新手引导：" + log);
                undo.Content = "撤销：" + history.Last;
                undo.Visibility = history.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            string Save(string what, params (ISettingsSource source, Dictionary<string, JsonNode> values)[] parts)
            {
                try { history.Apply(what, parts); After(what); return null; }
                catch (Exception ex)
                {
                    Log.Write($"新手引导：{what} 没成 {ex.Message}");
                    Rows();   // 写失败时仍按实际设置显示，尤其不能让还在花钱的开关看起来已经关了
                    problem.Text = $"「{what}」未能保存：{ex.Message}";
                    problem.Visibility = Visibility.Visible;
                    problem.BringIntoView();
                    return ex.Message;
                }
            }
            undo.Visibility = Visibility.Collapsed;
            void Rows()
            {
                box.Children.Clear();
                box.Children.Add(ChoiceRow(Save, "companion", "talk", null, Rows));
                box.Children.Add(Toggle(Save, "companion", "enabled", "主动搭话", "她攒够了想说的话，就会主动搭话"));
                box.Children.Add(PresetRow(Save, "companion", "黏人程度", "越黏人，主动搭话越频繁，没得到回应也更快再来"));
                box.Children.Add(Toggle(Save, "selfcare", "enabled", "自己找事做", "闲着时自己去玩，想去工作、学习时先来问你（签了日程套餐就自己去）"));
                box.Children.Add(ChoiceRow(Save, "paint", "source", "她学画画完成后会画一张。用预设仓库的图不产生费用，模型画需要接绘画接口，按张收费"));
                box.Children.Add(Toggle(Save, "research", "enabled", "研究时真的研究", "写成一篇笔记给你看", costs: true));
                box.Children.Add(ChoiceRow(Save, "budget", "level", "每天允许她自己做几次会产生费用的事，你找她聊天不受限制"));
            }
            Rows();
            var picker = new PlayStylePicker(_host.Settings.Store, (what, parts) => Save(what, parts));
            picker.Applied += Rows;   // 换了、撤销了，下面那几行按新的值重画
            undo.Click += (_, __) =>
            {
                try { After("撤销 " + history.Undo()); Rows(); }
                catch (Exception ex) { undo.Content = "没有撤销成功，请再点一次：" + ex.Message; }
            };
            _leave.Add(() => { picker.Detach(); return true; });
            p.Children.Add(Box(new StackPanel { Children = { picker.Root, undo } }));
            p.Children.Add(Box(box));
            p.Children.Add(problem);
            return p;
        }

        /// <summary>写一次改动：说明、要改的几节 → 没成的原因（成了是 null）。</summary>
        private delegate string SaveChange(string what, params (ISettingsSource source, Dictionary<string, JsonNode> values)[] parts);

        /// <summary>一个开关：读写 settings.json 里那一节的那一项（和设置页是同一份）。</summary>
        private FrameworkElement Toggle(SaveChange save, string section, string path, string label, string hint, bool costs = false)
        {
            var src = _host.Settings.Store.Find(section);
            var s = src?.Descriptor.Find(path);
            var row = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
            var sw = SettingsTheme.Switch(s != null && Convert.ToBoolean(s.GetValue(src.Current)));
            sw.IsEnabled = s != null;
            void Write(bool on) => save($"{label} → {(on ? "开" : "关")}", (src, new Dictionary<string, JsonNode> { [s.Path] = SettingsHistory.ToJson(s, on) }));
            sw.Checked += (_, __) => Write(true);
            sw.Unchecked += (_, __) => Write(false);
            DockPanel.SetDock(sw, Dock.Right);
            row.Children.Add(sw);
            var name = new StackPanel { Orientation = Orientation.Horizontal, Children = { SettingsTheme.Body(label) } };
            if (costs) name.Children.Add(SettingsTheme.Chip("¥", SettingsTheme.PaleGold, "开启会产生费用（受预算限制）"));
            row.Children.Add(new StackPanel { Children = { name, SettingsTheme.Small(hint, SettingsTheme.Faint) } });
            if (s != null) Rest(row, src, s.Card, s.Path);
            return row;
        }

        /// <summary>一根档位（黏人程度）：一档同时改好几项，和设置页那根是同一份。</summary>
        private FrameworkElement PresetRow(SaveChange save, string section, string label, string hint)
        {
            var src = _host.Settings.Store.Find(section);
            var preset = src?.Descriptor.Presets.FirstOrDefault(p => p.Label == label);
            var holder = new ContentControl { Focusable = false, VerticalAlignment = VerticalAlignment.Center };
            void Draw()
            {
                if (preset == null) return;
                holder.Content = SettingsTheme.Segments(preset.Levels, preset.Detect(src.Current), level =>
                {
                    save($"{label} → {preset.Levels[level - 1]}", (src, preset.Keys.ToDictionary(k => k.setting.Path, k => SettingsHistory.ToJson(k.setting, k.values[level - 1]))));
                    Draw();
                });
            }
            Draw();
            var row = new DockPanel { Margin = new Thickness(0, 8, 0, 4) };
            DockPanel.SetDock(holder, Dock.Right);
            row.Children.Add(holder);
            row.Children.Add(new StackPanel { Children = { SettingsTheme.Body(label), SettingsTheme.Small(hint, SettingsTheme.Faint) } });
            if (preset != null) Rest(row, src, preset.Card);
            return row;
        }

        /// <summary>这一行这会儿用不上（选了「被动应答」，黏人程度就不管用）：变淡、拨不动，说明换成为什么。只停一部分的，说明后面再写一行（<see cref="Limits"/>）。</summary>
        private void Rest(DockPanel row, ISettingsSource src, string card, string path = null)
        {
            var hint = (TextBlock)((StackPanel)row.Children[1]).Children[1];
            var limit = src == null || path == null ? null : Limits.Of(src.Descriptor.Key, path, _host.Setbacks() & Setback.Passive);   // 模型在前一页接，这里不提
            string why = src?.Descriptor.WhyMoot(card, src.Current) ?? (limit is { Locks: true } ? limit.Why : null);
            if (why == null) { if (limit != null) hint.Text += "\n" + limit.Why; return; }
            row.IsEnabled = false;
            row.Opacity = 0.5;
            hint.Text = why;
        }

        /// <summary>几选一的一项，和设置页是同一份。hint 不写就用设置里的说明；after：选好以后再做点什么。</summary>
        private FrameworkElement ChoiceRow(SaveChange save, string section, string path, string hint, Action after = null)
        {
            var src = _host.Settings.Store.Find(section);
            var s = src?.Descriptor.Find(path);
            var holder = new ContentControl { Focusable = false, VerticalAlignment = VerticalAlignment.Center };
            void Draw()
            {
                if (s == null) return;
                int now = s.Options.ToList().FindIndex(o => s.Same(s.GetValue(src.Current), s.Coerce(o.value)));
                holder.Content = SettingsTheme.Segments(s.Options.Select(o => o.label).ToList(), now + 1, n =>
                {
                    save($"{s.Label} → {s.Options[n - 1].label}", (src, new Dictionary<string, JsonNode> { [s.Path] = SettingsHistory.ToJson(s, s.Coerce(s.Options[n - 1].value)) }));
                    if (after != null) after(); else Draw();
                });
            }
            Draw();
            var row = new DockPanel { Margin = new Thickness(0, 8, 0, 4) };
            DockPanel.SetDock(holder, Dock.Right);
            row.Children.Add(holder);
            row.Children.Add(new StackPanel { Children = { SettingsTheme.Body(s?.Label ?? path), SettingsTheme.Small(hint ?? s?.HintFor(s.GetValue(src.Current)) ?? "", SettingsTheme.Faint) } });
            return row;
        }

        private FrameworkElement WhereToFind()
        {
            var p = Page("去哪找她", "都在 VPet 菜单栏的「自定」里。「LolisChat」那一项下面是：");
            p.Children.Add(Point("主面板", "聊天、回忆册（笔记、小纸条、贴纸）、相册（解锁的照片和她的画）、她的一天、设置，都在一个窗口里。", SettingsTheme.BlueGray));
            p.Children.Add(Point("工作台", "主面板里帮你做任务的一栏：读写文件、执行命令（危险的会先问你）、查资料。", SettingsTheme.GrayGreen));
            var beside = SettingsTheme.Small("旁边还有三项：", SettingsTheme.SubText);
            beside.Margin = new Thickness(0, 8, 0, 4);
            p.Children.Add(beside);
            p.Children.Add(Point("小功能", "和她玩、专心计时、让她安静一会儿、看天气。", SettingsTheme.GrayPurple));
            p.Children.Add(Point("快捷设置", "常用的几个开关。比如「小助手」：默认关闭，开启后聊天时也能让她看文件、上网查找、打开东西、定时提醒你。", SettingsTheme.GrayPurple));
            var slash = new StackPanel();
            slash.Children.Add(SettingsTheme.Small("「快捷指令」点击就会运行，也可以在输入框里输入："));
            foreach (var (cmd, what) in new[] { ("/1", "打开聊天"), ("/4", "打开工作台"), ("/3", "截图"), ("/6", "框选发给看图模型，可能收费"), ("/5 8", "给她刚说的话打 8 分（她会记住并改进）") })
            {
                var t = new TextBlock { FontSize = SettingsTheme.BodySize, Margin = new Thickness(0, 4, 0, 0) };
                t.Inlines.Add(new System.Windows.Documents.Run(cmd) { FontFamily = SettingsTheme.Mono, Foreground = SettingsTheme.Darken(SettingsTheme.BlueGray, 0.75) });
                t.Inlines.Add(new System.Windows.Documents.Run("　" + what) { Foreground = SettingsTheme.Text });
                slash.Children.Add(t);
            }
            p.Children.Add(Box(slash));
            var guide = SettingsTheme.GoLink("看快速上手");
            guide.HorizontalAlignment = HorizontalAlignment.Left;
            guide.Click += (_, __) => MainPanel.OpenSettings(_host, SettingsPages.About, SettingsBlocks.QuickStart);
            p.Children.Add(Box(new StackPanel { Children = { SettingsTheme.Body("能和她玩什么，都写在「设置 → 关于 LolisChat → 快速上手」里。"), guide } }));
            p.Children.Add(SettingsTheme.Small("想再看这份引导，去「设置 → 概览」。", SettingsTheme.Faint));
            if (NeedsModel(_host))
            {
                var connect = SettingsTheme.LinkButton("回去接模型");
                connect.HorizontalAlignment = HorizontalAlignment.Left;
                connect.Click += (_, __) => Go(1);
                p.Children.Add(Box(new StackPanel { Children = { SettingsTheme.Body("还没有接入模型，先这样使用也可以。想和她聊天时再接入。"), connect } }));
            }
            _greetHead = SettingsTheme.Body("", SettingsTheme.Bad);
            _greetHead.FontWeight = FontWeights.SemiBold;
            _greetAdvice = SettingsTheme.Small("", SettingsTheme.SubText);
            _greetAdvice.Margin = new Thickness(0, 4, 0, 10);
            var goModel = SettingsTheme.Button("去接模型");
            goModel.Click += (_, __) => Go(1);
            var openConn = SettingsTheme.Button("打开连接设置");
            openConn.Click += (_, __) => MainPanel.OpenSettings(_host, SettingsPages.Connection, "对话线路");
            var enterAnyway = SettingsTheme.Button("先进入主面板");
            enterAnyway.Click += (_, __) => { if (!_preview) MarkDone("走完了"); Close(); MainPanel.Open(_host, MainPanel.Chat); };
            _greetBox = new Border
            {
                Background = SettingsTheme.Tint(SettingsTheme.Bad, 0.08), BorderBrush = SettingsTheme.Bad, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 12, 0, 0),
                Visibility = Visibility.Collapsed,
                Child = new StackPanel { Children = { _greetHead, _greetAdvice, new WrapPanel { Children = { goModel, openConn, enterAnyway } } } },
            };
            p.Children.Add(_greetBox);
            return p;
        }
    }
}
