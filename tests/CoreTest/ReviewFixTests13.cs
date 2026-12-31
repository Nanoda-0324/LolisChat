#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;

internal static partial class Program
{
    private static async Task ReviewFix13Tests()
    {
        await VoiceSwitch13();
        EmptyOffName();
        EditPackRules();
        await McpClose13();
        EmptyWords13();
        PreserveTone13();
        KeepFood13();
        Gap13();
        PresetOrder13();
        FixedRow13();
        RehearseLow13();
        BrokenChat13();
        UndoWindow13();
        RetiredActions13();
        WorkWrapper13();
        GiftSwitch13();
        Retune13();
        CatalogKeys13();
        RuleUndo13();
        QueuedBand13();
        CalendarSwitch13();
        QuestSwitch13();
        MorningSwitch13();
    }

    private static void EmptyOffName()
    {
        var cfg = new BodyConfig { Off = new List<string> { null!, "点头", "", "点头" } };
        try
        {
            BodyConfig.Normalize(cfg);
            BodyConfig.Normalize(cfg);
            Check(cfg.Off.SequenceEqual(new[] { "点头" }), "开关清单跳过空名，保留点头");
        }
        catch (NullReferenceException) { Check(false, "动作名为 null 仍能加载设置"); }
    }

    private static async Task VoiceSwitch13()
    {
        var clock = new ManualClock(new DateTime(2026, 12, 1, 12, 0, 0));
        var here = new WorldSnapshot { Now = clock.Now };
        var other = here with { InCharge = false };
        var passive = here with { OnlyAsked = true };
        var speaker = new KSpeaker();
        bool active = true;
        var voice = new VoiceArbiter(speaker, clock, () => new VoiceRules { MinGapSeconds = 0 }) { MayLead = () => active };
        int calls = 0;
        voice.Offer(new Utterance("转告", _ => { calls++; return Task.FromResult<SpokenLine?>(new("转告")); }));
        if (voice.Tick(other) is Task t) await t;
        Check(calls == 0 && speaker.Lines.Count == 0, "别的聊天框在用时不为转告生成或发声");
        voice.Withdraw("转告");
        speaker.Lines.Clear();
        foreach (var change in new[] { passive, other })
        {
            var began = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var reply = new TaskCompletionSource<SpokenLine?>(TaskCreationOptions.RunContinuationsAsynchronously);
            bool? kept = null;
            voice.Offer(new Utterance("天气", _ => { began.SetResult(); return reply.Task; }));
            var task = voice.Tick(here)!;
            await began.Task.WaitAsync(TimeSpan.FromSeconds(5));
            _ = voice.Tick(change);
            reply.SetResult(new SpokenLine("下雨") { Settle = said => kept = said });
            await task;
            Check(kept == false && speaker.Lines.Count == 0, "生成中切换后丢弃主动话且不进历史 " + (change.OnlyAsked ? "被动" : "换模组"));
        }
        // 刚点名、后台还没接手时他开了口，原来的委托也要拿到取消令牌并能收尾。
        var held = new TaskCompletionSource<SpokenLine?>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool cancelled = false;
        bool? settled = null;
        voice.Offer(new Utterance("被打断", ct =>
        {
            ct.Register(() => cancelled = true);
            return held.Task;
        }) { DropWhenUserSpeaks = true });
        var interrupted = voice.Tick(here)!;
        voice.UserSpoke();
        held.SetResult(new SpokenLine("不说") { Settle = said => settled = said });
        await interrupted;
        Check(cancelled && settled == false && speaker.Lines.Count == 0, "用户打断时已有的取消注册和结算都能完成");
        active = false;
        voice.Offer(new Utterance("过时快照", _ => { calls++; return Task.FromResult<SpokenLine?>(new("晚了")); }));
        await voice.Tick(here)!;
        Check(calls == 0, "设置已切被动，实况晚一拍也不发出请求");
        voice.Offer(new Utterance("定点", _ => Task.FromResult<SpokenLine?>(new("定点"))) { Asked = true });
        await voice.Tick(passive)!;
        Check(speaker.Lines.Select(l => l.Text).SequenceEqual(new[] { "定点" }), "被动时给他定下的话留路");
    }

    // CoreTest 不加载 WPF。插件入口另以源码检查守住调用次序。
    private static string Plugin13(string path) =>
        File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin", path)).Replace("\r\n", "\n");

    private static void MorningSwitch13()
    {
        string code = Plugin13("Features/Expression/MorningModule.cs");
        int check = code.IndexOf("if (CanWrite())", StringComparison.Ordinal);
        Check(code.Contains("_k.MayLead") && code.Contains("_host.ModelReady") && check >= 0 &&
            check < code.IndexOf("_k.Muse.AskAsync", StringComparison.Ordinal) && code.Contains("if (!CanWrite()) line = null;"),
            "晨报请求和卡片交付都看当前开关，没接模型只给本地小报");
    }

    private static void QuestSwitch13()
    {
        string code = Plugin13("Features/Bond/QuestModule.cs");
        Check(code.Contains("!CanNote() || !_book.BeginNote(reason)") &&
            code.Contains("!_k.MayLead || !_book.BeginUnlock(at)") &&
            code.Contains("Give(reason, text, state, CanNote)") && code.Contains("Can() && Give(reason, text,") &&
            code.IndexOf("if (!can()) return;", StringComparison.Ordinal) is > 0 and var look && look < code.IndexOf("CornerCards.Show(QuestBookParts.NoteCard", StringComparison.Ordinal) &&
            code.Contains("if (w.OnlyAsked || !_k.MayLead)"),
            "小委托在领取付费任务和显示纸条前复核当前模式");
    }

    private static void CalendarSwitch13()
    {
        string code = Plugin13("Features/Calendar/NewYearModule.cs");
        int at = code.IndexOf("private async Task WriteAsync", StringComparison.Ordinal);
        string before = code[at..code.IndexOf("await _k.Muse.AskAsync", at, StringComparison.Ordinal)];
        Check(before.Contains("!On || !_k.MayLead || !_host.ModelReady"), "节日后台任务实际开始前复查开关和模型");
    }

    private static void QueuedBand13()
    {
        string code = Plugin13("Features/Companion/MomentsModule.cs");
        Check(code.Contains("StillValid = () => _host.Settings.Moments.Value.BandLine &&"),
            "已经排队的掉档嘀咕仍跟随自己的开关");
    }

    private static void RuleUndo13()
    {
        var dir = Directory.CreateTempSubdirectory("lolis_rules_");
        try
        {
            string path = Path.Combine(dir.FullName, "settings.json");
            var sec = new SettingsStore(path, SystemClock.Instance).Section<BodyConfig>();
            var h = new SettingsHistory();
            var head = ActBook.Get(ActBook.Touch, "摸头");
            var hello = ActBook.Get(ActBook.Heard, "打招呼");
            ActRules Read() => new(new SettingsStore(path, SystemClock.Instance).Section<BodyConfig>().Value.Rules);
            void Save(ActOccasion o, bool on) => h.Apply("单条", (sec, ActRules.Patch(new[] { o }, Read().With(o, on: on))));
            sec.Write(new Dictionary<string, JsonNode?> { ["rules.未知/保留"] = new JsonObject { ["on"] = false } });
            Save(head, false);
            Save(hello, false);
            h.Undo();
            Check(!Read().On(head) && Read().On(hello), "两条里撤销后加的，保留先改的");
            Save(hello, false);
            Save(head, true);
            Check(Read().On(head) && !Read().On(hello), "单条改回默认后重开，另一组不动");
            Save(head, false);
            h.Apply("整组", (sec, ActRules.Patch(ActBook.Of(head.Group).Where(Read().Touched))));
            Check(Read().On(head) && !Read().On(hello), "整组重置后读盘，保留别组");
            h.Undo();
            Check(!Read().On(head) && !Read().On(hello), "整组重置也能撤销");
            Check(sec.Written("rules.未知/保留")?["on"]?.GetValue<bool>() == false, "编辑和撤销不清掉不认识的规则");
        }
        finally { dir.Delete(true); }
    }

    private static void CatalogKeys13()
    {
        var arts = new[] {
            new ActArt("hug", "Idel", Low: true), new ActArt("a", "Work", Job: "低落·抱抱"),
            new ActArt(ActBook.Native, "Work"), new ActArt("b", "Work", Job: ActPresets.Stock),
            new ActArt("c", "Work", Job: "别的"), new ActArt("d", "Work", Job: "别的（e）"), new ActArt("e", "Work", Job: "别的")
        };
        var list = ActCatalog.List(arts);
        Check(list.Select(x => x.Name).Distinct().Count() == list.Count && list.All(x => x.Name != ActBook.Native && x.Name != ActPresets.Stock),
            "原版代号、低落副本、已带后缀的重名动作都能分开");
        Check(list.Select(x => (x.Name, x.Graph)).SequenceEqual(ActCatalog.List(arts.Reverse()).Select(x => (x.Name, x.Graph))),
            "倒着列图仍同名同图");
    }

    private static void Retune13()
    {
        var now = new DateTime(2026, 12, 1);
        var desk = new BodyCueDesk(now);
        var cue = BodyCues.Find("到了里程碑")!;
        var o = ActBook.Get(ActBook.Cue, cue.Name);
        var rules = ActRules.Usual;
        desk.Settle(cue, true, now);
        desk.Note(cue, now.AddHours(2));
        var later = now.AddHours(4);
        BodyCue? Pick(ActRules current) => desk.Recheck(cue, current, later);
        Check(Pick(new(rules.With(o, on: false))) == null, "回来前已关掉的里程碑不再做");
        Check(Pick(new(rules.With(o, gap: 360))) == null, "排队中改长间隔也生效");
        Check(Pick(new(rules.With(o, acts: new[] { "点头" })))?.Acts.FirstOrDefault() == "点头", "等人回来时换过动作按新的做");
    }

    private static void GiftSwitch13()
    {
        string code = Plugin13("Features/Expression/BodyLanguageModule.cs");
        Check(code.Contains("!Wanted(p)") && code.Contains("ReferenceEquals(_pending, p)") && code.Contains("Cfg.Reactions && Rules.Acts") &&
            code.IndexOf("!Wanted(p)", StringComparison.Ordinal) < code.IndexOf("FoodShow.Finish(show)", StringComparison.Ordinal),
            "旧礼物定时器在收尾前看是否被替代、开关是否已关、动作是否还在");
    }

    private static void WorkWrapper13()
    {
        string code = Plugin13("Features/Expression/AsleepModule.cs");
        Check(code.Contains("var previous = Main.WorkCheck;") && code.Contains("!_disposed && _work == check") &&
            code.Contains("previous?.Invoke(work)") && code.Contains("_disposed = true;"),
            "每次挂工作检查都保留此前的委托，已被替代或卸载的只转交");
    }

    private static void RetiredActions13()
    {
        string touch = Plugin13("Features/Expression/TouchSwap.cs"), idle = Plugin13("Features/Expression/IdleSwap.cs");
        Check(touch.Contains("_disposed = true;") && touch.Contains("_disposed || field == null") &&
            touch.Contains("if (_disposed) return (Way.Stock, null);") && touch.Contains("if (!_disposed) Do(at, act);"),
            "外层仍握着旧触摸时直接转交，排进界面的旧动作也不再执行");
        Check(idle.Contains("_disposed = true;") && idle.Contains("!_disposed && _ours()"), "卸载后旧闲时委托不再选动作");
    }

    private static void UndoWindow13()
    {
        string code = Plugin13("Windows/TalkSwitch.cs");
        int names = code.IndexOf("mods.Items[ours]", StringComparison.Ordinal);
        Check(names >= 0 && names < code.IndexOf("Pick(off);", StringComparison.Ordinal) && code.Contains("mods.SelectedIndex = oldIndex;") &&
            code.Contains("Pick(previous);"), "换聊天框前校验下拉选项，事件中途失败恢复原选项和按钮");
    }

    private static void BrokenChat13()
    {
        string code = Plugin13("LolisChatPlugin.Talk.cs");
        Check(code.Contains("catch (Exception)") && code.Contains("return null;"), "别的聊天模组取窗口抛错时暂不接管");
    }

    private static void RehearseLow13()
    {
        string code = Plugin13("Features/Expression/PetSpeech.Rehearse.cs");
        Check(code.Contains("LowArt.Shelved(") && code.Contains("part == Part.Single") && code.Contains("?? MW.Core.Graph!.FindGraph"),
            "试做低落单段时优先用收起来的原图，正常找图不受影响");
    }

    private static void FixedRow13()
    {
        var o = ActBook.Get(ActBook.Touch, "睡着时摸她");
        string code = Plugin13("Settings/ActRulesPanel.cs");
        Check(o.Fixed && code.Contains("editing = !o.Fixed && _editing == o.Key"), "从动作库右键跳转也不能编辑固定行");
    }

    private static void PresetOrder13()
    {
        var o = ActBook.Of(ActBook.Heard).First(x => x.Acts.Count > 1);
        var reversed = o.Acts.Reverse().ToList();
        Check(!o.Presets[0].Matches(reversed) && o.Presets[0].Matches(o.Acts), "听话动作按先后挑，反序不再标成默认预设");
    }

    private static void Gap13()
    {
        var o = ActBook.Get(ActBook.Cue, "到了里程碑");
        var updated = ActRules.Usual.With(o, gap: 10081);
        var cfg = new BodyConfig { Rules = updated };
        BodyConfig.Normalize(cfg);
        Check(updated[o.Key].Gap == cfg.Rules[o.Key].Gap && updated[o.Key].Gap == 10080, "界面保存和读取都按同一周上限");
    }

    private static void KeepFood13()
    {
        string acts = Plugin13("Features/Expression/PetSpeech.Acts.cs");
        string touch = Plugin13("Features/Expression/TouchSwap.cs");
        Check(acts.Contains("if (FoodShow.On(MW.Main)) return false;") && acts.Contains("&& !FoodShow.On(MW.Main)") &&
            acts.Contains("|| FoodShow.On(MW.Main) || !chain") && touch.Contains("if (FoodShow.On(_main)) return;"),
            "立即动作、可打断判定、链式播放和二次派发触摸都让进食播完");
    }

    private static void PreserveTone13()
    {
        var saved = Who.Pronoun;
        try
        {
            foreach (string word in new[] { "他", "她", "TA" })
            {
                Who.Pronoun = () => word;
                string rule = Who.T(ToneTag.Rule);
                foreach (string tone in new[] { ToneTag.Scold, ToneTag.Soothe, ToneTag.Praise })
                {
                    var mark = System.Text.RegularExpressions.Regex.Match(rule, @"\[[^\]]+" + tone + @"\]").Value;
                    var split = ToneTag.Split(mark + "[害羞]嘿嘿。");
                    Check(rule.Contains(word + "的口气") && mark == ToneTag.Mark(tone) && split == (tone, "害羞", "嘿嘿。"),
                        $"代称 {word} 的提示照写「{mark}」后识别口气、表情且正文干净");
                }
            }
        }
        finally { Who.Pronoun = saved; }
    }

    private static void EmptyWords13()
    {
        var now = new DateTime(2026, 12, 1);
        var c = new ProactiveConfig();
        c.Morale.SootheWords = new() { null!, "没事" };
        c.Morale.PraiseWords = new() { null!, "真好" };
        ProactiveConfig.Normalize(c);
        var m = new Morale(60, null, now);
        try
        {
            Check(m.UserSaid("", now, c.Morale) == null && m.UserSaid("真好", now.AddMinutes(1), c.Morale) == ToneTag.Praise,
                "选现成话传空串不误判，有效夸奖照常");
        }
        catch (NullReferenceException) { Check(false, "心气词表里有空项仍能结算"); }
    }

    private static async Task McpClose13()
    {
        using var sandbox = new PaintSandbox();
        string js = Path.Combine(sandbox.Next(), "server.js");
        File.WriteAllText(js, FakeMcpJs);
        using var client = new LolisChat.Features.Abilities.McpClient("离线", new() { Command = "node", Args = new() { js } });
        await client.StartAsync(TimeSpan.FromSeconds(8), default);
        try
        {
            await client.CallToolAsync("slow", null, TimeSpan.FromSeconds(3), default, client.Dispose);
            Check(false, "发送时断开不能算作成功");
        }
        catch (IOException) { Check(!client.Busy && !client.Running, "发送中断开按断线收尾，不留下忙碌状态"); }
        catch (Exception ex) { Check(false, "发送中断开不应抛出 " + ex.GetType().Name); }
    }

    private static void EditPackRules()
    {
        var head = ActBook.Get(ActBook.Touch, "摸头");
        bool pack = ActBook.WithPack;
        try
        {
            ActBook.WithPack = false;
            var rules = new ActRules(ActRules.Usual.With(head, acts: new[] { "喵", "点头" }));
            ActBook.WithPack = true;
            Check(rules.Chosen(head).SequenceEqual(new[] { "点头" }), "有包时原版只隐藏");
            var add = new ActRules(rules.With(head, acts: rules.ForEdit(head).Append("鼓掌").ToArray()));
            var cut = new ActRules(add.With(head, acts: add.ForEdit(head).Where(t => t != "点头").ToArray()));
            var stock = new ActRules(ActRules.Usual.With(head, acts: new[] { "喵" }));
            Check(stock.ForEdit(head).SequenceEqual(new[] { "喵" }.Concat(head.Acts)) && !add.With(head, acts: head.Acts).ContainsKey(head.Key), "只藏原版时能编辑回退的清单，主动重置仍能清空");
            var saved = new ActRules(new Dictionary<string, ActRule> { [head.Key] = new() { Acts = head.Acts.ToList() } });
            Check(saved.With(head, on: false)[head.Key].Acts != null, "只拨开关保留原来显式选择的单子");
            ActBook.WithPack = false;
            Check(add.Chosen(head).SequenceEqual(new[] { "喵", "点头", "鼓掌" }) && cut.Chosen(head).SequenceEqual(new[] { "喵", "鼓掌" }), "装包后加减，卸包后仍有原来选的喵");
        }
        finally { ActBook.WithPack = pack; }
    }
}
