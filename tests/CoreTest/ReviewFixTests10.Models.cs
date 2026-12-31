#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Net;
using System.Net.Http;
using LolisChat.Plugin;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Budget;
using System.Threading;
using LolisChat.Features.Dialogue;
using LolisChat.Kernel.Settings;
using LolisChat.Features.Bond;
using LolisChat.Kernel.Journal;
using LolisChat.Features.Expression;
using LolisChat.Features.Life;
using LolisChat.Features.Calendar;
using LolisChat.Features.Companion;
using LolisChat.Features.Abilities;
using LolisChat.Kernel.World;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.Showcase;
using LolisChat.Kernel.Storage;
using LolisChat.Features.Memory;
using Api = LolisChat.LolisChatApi;
using LolisChat.Kernel.Muse;
using LolisChat.Core;
using LolisChat.Kernel;

internal static partial class Program
{
    private static void FixModelPingLog()
    {
        const string marker = "MockZXkey";
        const string stamp = "[2026-06-22 09:12:00] 模型档案：连通测试「演练」→ ";
        string detail = ModelApi.ErrorMessage("""{"error":{"message":"密钥错误 MockZXkey"}}""");
        Check(detail.Contains(marker), "连通测试：界面仍能拿到错误详情");
        foreach (string s in new[] { "不通：HTTP 401 " + detail, "通了：5 ms，模型甲，回了「错误" + marker + "」" })
        {
            string line = Log.Redact(stamp + s);
            Check(Diagnosis.IsProblemEntry(line) && !Diagnosis.Scrub(line).Contains(marker), "连通测试：旧诊断不带接口回显");
        }
        string panel = File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin/Settings/ModelPanel.cs"));
        Check(panel.Contains("Log.Write(ok ? \"模型档案：连通测试通过\" : \"模型档案：连通测试失败\");") &&
            !panel.Contains("→ {text}"), "连通测试：写日志只写结果，不带密钥和回复");
    }

    private static void FixProfileConflict()
    {
        using var sandbox = new PaintSandbox();
        string path = Path.Combine(sandbox.Next(), "models.json");
        File.WriteAllText(path, """{"current":"甲","items":[{"name":"甲","model":"m","apiKey":"dpapi:!old!"},{"name":"乙","model":"n"}]}""");
        var page = ModelProfiles.Load(path, null);
        var other = ModelProfiles.Load(path, null);
        var a = page.Find("甲");
        var b = page.Find("乙");
        bool Reject(Action<ModelProfiles> edit)
        {
            string old = File.ReadAllText(path);
            try { page.SaveChange(path, edit); }
            catch (InvalidOperationException) { return old == File.ReadAllText(path); }
            return false;
        }
        other.SaveChange(path, p => p.Find("甲").Model = "new");
        Check(Reject(p => p.ReplaceEntry(a, a.Clone(), "甲", "甲")), "双窗：模型变了，旧表不能改价盖回去");
        other.SaveChange(path, p => { p.Find("甲").Model = "m"; p.Find("甲").StoredKey = "dpapi:!new!"; });
        Check(Reject(p => p.ReplaceEntry(a, a.Clone(), "甲", "甲")), "双窗：两份密钥都解不开，也能发现变更");
        Check(Reject(p => p.RemoveEntry(b, "乙")), "双窗：删除按已经生效的当前档案复核");
        other.SaveChange(path, p => { p.Find("乙").PriceOut = 4; p.Current = "乙"; });
        Check(Reject(p => p.RemoveEntry(b, "甲")), "双窗：旧窗口不能删掉别人改过的档案");
        var fresh = other.Find("甲");
        var updated = fresh.Clone();
        updated.Model = "x";
        bool apply = true;
        page.SaveChange(path, p => apply = p.ReplaceEntry(fresh, updated, "乙", "甲"));
        Check(!apply && page.Current == "乙" && page.Find("甲").Model == "x" && page.Find("乙").PriceOut == 4,
            "双窗：改原来的当前档案不切回，别处的价格也保留");
        page.SaveChange(path, p => p.RemoveEntry(updated, "乙"));
        Check(page.Items.Count == 1 && Reject(p => p.RemoveEntry(page.Items[0], "")), "双窗：能正常删闲置档案，不删最后一份");
        string panel = File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin/Settings/ModelPanel.cs"));
        Check(panel.Contains("next.FreeName(") && panel.Contains("next.ReplaceEntry(") && panel.Contains("next.RemoveEntry("),
            "双窗：新建、修改、删除都用最新列表");
    }

    private static void FixBlankProfileKey()
    {
        string panel = File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin/Settings/ModelPanel.cs"));
        string form = panel[panel.IndexOf("private ModelProfile FromForm", StringComparison.Ordinal)..panel.IndexOf("private bool SaveProfile", StringComparison.Ordinal)];
        Check(form.Contains("ApiKey = KeyForRequest()") && form.Contains("if (_key.Password.Length > 0 && p.ApiKey.Length == 0)") &&
            panel.Contains("_key.Password.Length > 0 ? _key.Password.Trim() : NeedsNewKey ? \"\" : _models.Find(_editing)?.ApiKey"),
            "模型档案：留空沿用，纯空白不能当成删除已存密钥");
    }

    private static void FixGuideSwitch()
    {
        string wizard = File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin/Panel/WelcomeWindow.Steps.cs"));
        string save = wizard[wizard.IndexOf("string Save(string what", StringComparison.Ordinal)..wizard.IndexOf("void Rows()", StringComparison.Ordinal)];
        string failure = save[save.IndexOf("catch (Exception", StringComparison.Ordinal)..];
        Check(failure.Contains("Rows();") && failure.Contains("未能保存") && failure.Contains("Visibility.Visible"),
            "新手引导：关闭收费项写盘失败，要重画真实开关并显示原因");
    }

    private static void FixGuideLeave()
    {
        string dir = Path.Combine(RepoRoot(), "src/Plugin/Panel");
        string window = File.ReadAllText(Path.Combine(dir, "WelcomeWindow.cs"));
        string steps = File.ReadAllText(Path.Combine(dir, "WelcomeWindow.Steps.cs"));
        Check(steps.Contains("new ModelPanel(_host, _modelWork)") && window.Contains("SettingsView.UnsavedBar(_modelWork)"),
            "引导：切换模型用同一条保存提示");
        Check(window.Contains("_modelWork.MustAsk(") && window.Contains("_modelWork.Leave(") &&
            window.Contains("MainPanel.Quitting") && window.Contains("Dispatcher.HasShutdownStarted") &&
            !window.Contains("if (!_preview) MarkDone(\"跳过了\"); Close();"),
            "引导：关窗和跳过都先问，退出宿主不阻塞");
    }

    private static void FixPresetDraft()
    {
        string panel = File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin/Settings/ModelPanel.cs"));
        string apply = panel[panel.IndexOf("private void ApplySelectedPreset", StringComparison.Ordinal)..panel.IndexOf("var target = ModelPresets.ApplyPreset", StringComparison.Ordinal)];
        Check(apply.Contains("if (_key.Password.Length > 0 && _key.Password != _appliedPreset?.PlaceholderKey)") && apply.Contains("密钥尚未保存") && apply[apply.IndexOf("密钥尚未保存", StringComparison.Ordinal)..].Contains("return;"),
            "选预设：先填的密钥没有存过，不套用新地址，不清输入");
    }
}
