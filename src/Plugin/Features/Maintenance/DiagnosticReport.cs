using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using LolisChat.Core;
using LolisChat.Kernel.World;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 诊断报告：遇到问题时导出一份，贴进反馈里（设置「关于 LolisChat」的按钮、调试命令「诊断」）。
    /// 写版本、各模块和补丁的情况、改过的设置、最近的出错记录；不带密钥、聊天内容、网址、用户名（都过 <see cref="Diagnosis"/>）。
    /// 文件放在 logs\诊断-日期.txt，贴之前他自己还能再看一眼。
    /// </summary>
    internal static class DiagnosticReport
    {
        /// <summary>写一份报告，返回文件路径。</summary>
        public static string Write(LolisChatPlugin host)
        {
            string dir = LolisChatPlugin.Layout.LogsDir;
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, $"诊断-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
            File.WriteAllText(path, Build(host), new UTF8Encoding(false));
            Log.Write("诊断报告：" + Path.GetFileName(path));
            return path;
        }

        public static string Build(LolisChatPlugin host)
        {
            var sb = new StringBuilder();
            sb.AppendLine("LolisChat 诊断报告");
            sb.AppendLine("（贴进反馈之前，请自己再检查一遍：密钥、网址、用户名、聊天内容都已经隐藏）");
            sb.AppendLine($"生成于 {DateTime.Now:yyyy-MM-dd HH:mm}");

            Section(sb, "版本");
            sb.AppendLine($"LolisChat {LolisChatPlugin.BuildVersion} · VPet {CompatCheck.VPetVersion(host)} · {Environment.OSVersion.VersionString} · .NET {Environment.Version} · {CultureInfo.CurrentUICulture.Name}");
            var layout = LolisChatPlugin.Layout;
            sb.AppendLine($"数据目录：布局 {layout.DetectVersion()}（{(layout.VersionNote() == LolisChat.Kernel.Storage.DataLayout.FreshNote ? "新装" : "从旧版本迁移来的")}）");

            Section(sb, "运行情况");
            Line(sb, () =>
            {
                var w = host.Kernel?.World.Current;
                if (w == null) return "内核没有启动";
                return "桌面上的聊天：" + host.MW.Dispatcher.Invoke(host.Talking) switch
                {
                    TalkMode.Ours => "LolisChat 的输入框",
                    TalkMode.Original => "VPet 原版的对话，或者已关闭（她照常生活。想用 LolisChat 的输入框：菜单「快捷设置 → 聊天窗口」，或 VPet 设置面板 → 聊天设置 → 使用模式选「自定义聊天接口」，下面再选 LolisChat）",
                    TalkMode.Other => "由别的聊天模组接管，LolisChat 不说话",
                    _ => "无法判断",
                };
            });
            Line(sb, () =>
            {
                var c = host.Config;
                if (c == null) return "对话线路：无法读取配置";
                string kind = Diagnosis.EndpointKind(c.ApiBaseUrl);
                return $"对话线路：{kind} · 模型 {Diagnosis.Describe(c.Model)} · 思考 {c.EffectiveThinkingLevel} · 密钥{(string.IsNullOrWhiteSpace(c.ApiKey) ? "未填写" : "已填写")} · 备用线路{(string.IsNullOrWhiteSpace(c.BackupProfile) ? "未设置" : "已设置")}";
            });
            Line(sb, () =>
            {
                var all = host.ModuleNames;
                var started = host.StartedModules;
                var missing = all.Where(n => !started.Contains(n)).ToList();
                return $"模块：已启动 {started.Count}/{all.Count}" + (missing.Count > 0 ? "；没有启动的：" + string.Join("、", missing) : "");
            });
            Line(sb, () => "补丁：\n" + Diagnosis.Scrub(VPetPatches.Report()));
            Line(sb, () => CompatCheck.Summary(host));
            Line(sb, () => "搭配模组：" + (host.Kernel?.Partners.Summary() ?? "（内核没有启动）"));

            Section(sb, "改过的设置（和默认值不一样的项）");
            Line(sb, () =>
            {
                var sources = new SettingsSources(host);
                var lines = new List<string>();
                foreach (var card in sources.Layout.Cards)
                    foreach (var (sec, s) in card.Settings)
                    {
                        var src = sources.For(sec);
                        if (src == null) continue;
                        object now = s.GetValue(src.Current), def = s.GetValue(src.Defaults);
                        if (s.Same(now, def)) continue;
                        lines.Add($"{card.Page} · {card.Title} · {sec.Key}.{s.Path}：{Diagnosis.Describe(now)}（默认 {Diagnosis.Describe(def)}）");
                    }
                return lines.Count == 0 ? "（都是默认值）" : string.Join("\n", lines);
            });

            Section(sb, "最近的问题（日志里最近 40 条出错、失败、超时的记录，已隐藏隐私内容）");
            Line(sb, () =>
            {
                string log = LolisChatPlugin.DataFile("log.txt");
                if (!File.Exists(log)) return "（没有日志）";
                var hits = ReadTail(log, 4000).Where(Diagnosis.IsProblemEntry).TakeLast(40).Select(Diagnosis.Scrub).ToList();
                return hits.Count == 0 ? "（没有）" : string.Join("\n", hits);
            });
            return sb.ToString();
        }


        private static IEnumerable<string> ReadTail(string path, int lines)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var r = new StreamReader(fs, Encoding.UTF8);
                var q = new Queue<string>(lines);
                for (string l; (l = r.ReadLine()) != null;)
                {
                    if (q.Count == lines) q.Dequeue();
                    q.Enqueue(l);
                }
                return q.ToList();
            }
            catch { return Array.Empty<string>(); }
        }

        private static void Section(StringBuilder sb, string title) => sb.AppendLine().AppendLine("【" + title + "】");

        /// <summary>一段内容；出错了写一句，不让整份报告失败。</summary>
        private static void Line(StringBuilder sb, Func<string> part)
        {
            try { sb.AppendLine(part()); }
            catch (Exception ex) { sb.AppendLine("（这一段无法读取：" + Diagnosis.Scrub(ex.Message) + "）"); }
        }
    }
}
