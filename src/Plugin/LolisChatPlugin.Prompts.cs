using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using VPet_Simulator.Windows.Interface;
using LolisChat.Features.Dialogue;
using LolisChat.Features.Memory;
using LolisChat.Kernel;

namespace LolisChat.Plugin
{
    /// <summary>system 提示和工作台实况怎么拼。</summary>
    public partial class LolisChatPlugin
    {
        private PromptAssembler _promptAsm;

        /// <summary>
        /// 最近几轮聊天，排成「主人：…」「她：…」这样的几行（不出声的轮次跳过，每句截到 chars 字）。
        /// 旁路请求的上下文、画画和研究选题都从这里拿，不各自去翻聊天历史：历史怎么存、哪些轮次算不出声，是对话领域的事。
        /// </summary>
        internal List<string> RecentChat(int count, int chars, string him = "主人") =>
            ChatLog.Recent(PromptAssembler.SkipSilent(History.Messages), count, chars, him);   // 聊天内容原样，不换称呼

        /// <summary>人设 / core_memory.md / 说话的规矩改了：下一轮重建 system（缓存失效一次）。她的名字、他的称呼不用管，拼请求时自己会比（<see cref="Who.Stamp"/>）。</summary>
        internal void RebuildSystemPrompt(string why = "人设或常驻记忆改了")
        {
            _promptAsm?.Invalidate();
            _workPromptAsm?.Invalidate();
            Log.Write(why + "，下一轮重建 system（缓存会失效一次）");
        }

        /// <summary>
        /// 第一次装上、数据目录里还没有人设：放一份默认的（仓库 defaults\persona.txt，编进 dll 里）。已经有的一个字都不动。
        /// </summary>
        private static void EnsurePersona()
        {
            string path = DataFile("persona.txt");
            if (File.Exists(path)) return;
            try
            {
                using var stream = typeof(LolisChatPlugin).Assembly.GetManifestResourceStream("LolisChat.defaults.persona.txt");
                if (stream == null) { Log.Write("人设：还没有，默认人设也没编进来，先用一句话的"); return; }
                using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                AtomicFile.Write(path, reader.ReadToEnd());
                Log.Write("人设：还没有，放了一份默认的（设置「她」里能改）");
            }
            catch (Exception ex) { Log.Write("人设：放默认人设没成，先用一句话的：" + ex.Message); }
        }

        /// <summary>工作台的 system：同一个人设和记忆，换成干活的规矩。</summary>
        private string BuildWorkSystemPrompt()
        {
            string persona = Who.Persona(ReadIfExists(DataFile("persona.txt")));
            var budget = Settings.Memory.Value;
            string block = Memory.BuildBlock(budget, ReadIfExists(DataFile("core_memory.md")));
            return Who.T(PromptAssembler.BuildSystem(persona, block, PromptAssembler.WorkRules));   // 称呼按设置换（默认原样）
        }

        /// <summary>工作台每轮的实况：只有时间和工作目录（不带聊天那边的一次性片段）。</summary>
        internal string WorkStateLine()
        {
            var now = Now;
            var sb = new System.Text.StringBuilder($"［实况 {now:MM-dd} {Txt.WeekDay(now)} {now.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)}｜项目：{Projects?.CurrentProject.Name}｜工作目录：{WorkbenchDir()}");
            foreach (var f in WorkFragments)
            {
                string s = null;
                try { s = f(); } catch { }
                if (!string.IsNullOrWhiteSpace(s)) sb.Append('｜').Append(s.Trim());
            }
            return sb.Append('］').ToString();
        }

        /// <summary>工作台实况行的附加片段（只在 Start 阶段添加）。</summary>
        internal List<Func<string>> WorkFragments { get; } = new List<Func<string>>();

        /// <summary>
        /// 某个功能开着时才有的规矩（只在 Start 阶段添加）：关着返回 null，system 和没有这个功能时一字不差。
        /// 开关变了要自己调 <see cref="RebuildSystemPrompt"/>。
        /// </summary>
        internal List<Func<string>> ExtraRules { get; } = new List<Func<string>>();

        private string BuildSystemPrompt()
        {
            string persona = Who.Persona(ReadIfExists(DataFile("persona.txt")));
            // 三层记忆：只在这里（会话开始 / 历史裁剪）升降层和组装，对话中途不动，保缓存。
            // core_memory.md 是手写的核心内容（可空），放在核心层最前面。
            var budget = Settings.Memory.Value;
            foreach (var change in Memory.Rebalance(Now, budget)) Log.Write("记忆升降层：" + change);
            string block = Memory.BuildBlock(budget, ReadIfExists(DataFile("core_memory.md")), w => Log.Write("记忆：" + w));
            return Who.T(PromptAssembler.BuildSystem(persona, block, PromptAssembler.RulesFor(ChatTools.Errands) + string.Concat(ExtraRules.ConvertAll(r => r() ?? ""))));   // 称呼按设置换（默认原样）
        }

        private static string ReadIfExists(string path)
        {
            try { return LolisChat.Kernel.AtomicFile.Read(path); }   // 被占着会等一小会儿再读
            catch (Exception ex) { Log.Write($"{Path.GetFileName(path)} 没读出来，这一场先不带：{ex.Message}"); return null; }
        }
    }
}
