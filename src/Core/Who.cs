#nullable enable
using System;
using System.Text;
using System.Text.RegularExpressions;
using LolisChat.Kernel.Settings;

namespace LolisChat.Core
{
    /// <summary>提示词里怎么称呼你（设置「她 · 人设」的细调、新手引导第一页）。</summary>
    [SettingsSection("address", "她", "人设", Order = 1)]
    public sealed class AddressConfig
    {
        [Setting("提到你时用哪个字", Options = "他=他|她=她|TA=TA", Level = SettingLevel.Tune,
            Hint = "写给模型看的背景里怎么称呼你，她嘴上照样叫「主人」", Keywords = "他 她 TA 代称 提示词")]
        public string Pronoun { get; set; } = "他";

        [Setting("告诉她你的称呼", Level = SettingLevel.Tune,
            Hint = "VPet 里填的「主人称呼」，没填就是 Steam 昵称。会发给模型")]
        public bool TellHost { get; set; }
    }

    /// <summary>
    /// 谁是谁：她叫什么（<see cref="Name"/>），提示词里怎么叫你（<see cref="T"/>）。
    ///
    /// 她的名字跟着 VPet 设置里的宠物名字走（插件启动时把 <see cref="NameSource"/> 接到 VPet 存档上），提示词、署名、界面都从 <see cref="Name"/> 取，
    /// 代码里别再写死名字（测试「她的名字只写在 Who 里」扫源码）。人设是他自己写的文字，不改；人设里写的名字和现在的对不上时，
    /// <see cref="Persona"/> 在前面补一句以现在的为准。
    ///
    /// 提示词里的「他」（指你）换成设置里选的字。我们自己写给模型的字（系统提示、实况、旁路请求的指令、工具说明、
    /// 历史里的占位句）在发出去之前过一遍 <see cref="T"/>；你说的话、聊天记录、文件和网页的内容不过这里。
    /// 不换的：「其他」「他们」「他人」「吉他」「他乡」这些词里的「他」，以及「」《》“”里的字（别人的原话、歌名书名）。
    /// 默认就是「他」，原样返回：提示词和以前一个字都不差（缓存不受影响）。
    /// </summary>
    public static class Who
    {
        /// <summary>现在选的字（插件启动时接上设置；测试里换成假的）。</summary>
        public static Func<string> Pronoun { get; set; } = () => "他";

        /// <summary>没接上 VPet、或者 VPet 里的名字是空的时候用这个。</summary>
        public const string DefaultName = "萝莉斯";

        /// <summary>她的名字从哪来（插件启动时接上 VPet 存档的宠物名字；测试里换成假的）。</summary>
        public static Func<string?> NameSource { get; set; } = () => null;

        /// <summary>她现在叫什么：VPet 设置里起的名字；读不到、空的是 <see cref="DefaultName"/>。</summary>
        public static string Name => _pinned?.Name ?? ReadName();

        private static string ReadName()
        {
            string? n = null;
            try { n = NameSource?.Invoke()?.Trim(); } catch { }
            return string.IsNullOrEmpty(n) ? DefaultName : n!;
        }

        /// <summary>她的名字和怎么称呼他，同一刻的一份。拼 system 时从头到尾用它（<see cref="With"/>），拼完记着是按哪一份拼的，变了就重拼。</summary>
        public sealed record Names(string Name, string HostLine);

        /// <summary>现在的名字和称呼。</summary>
        public static Names Current => _pinned ?? new Names(ReadName(), ReadHostLine());

        [ThreadStatic] private static Names? _pinned;

        /// <summary>拼一段字，中间读到的名字和称呼都是 names 这一份：他正好在这时候改了设置，也不会一半新一半旧。</summary>
        public static string With(Names names, Func<string> build)
        {
            var had = _pinned;
            _pinned = names;
            try { return build(); }
            finally { _pinned = had; }
        }

        /// <summary>他在 VPet 设置里填的「主人称呼」（设置里打开了才给，没打开是 null）。VPet 没填时会自动填 Steam 昵称或电脑用户名。</summary>
        public static Func<string?> HostSource { get; set; } = () => null;

        /// <summary>告诉她怎么称呼他的一句；没打开、没填、填的就是「主人」都是空的。</summary>
        private static string HostLine() => _pinned?.HostLine ?? ReadHostLine();

        private static string ReadHostLine()
        {
            string? h = null;
            try { h = HostSource?.Invoke(); } catch { }
            h = Regex.Replace(h ?? "", @"[\s「」]+", " ").Trim();
            if (h.Length > 20) h = h.Substring(0, 20).Trim();
            return h.Length == 0 || h == "主人" ? "" : $"（他在 VPet 设置里填的称呼是「{h}」：平时怎么叫他照旧，偶尔可以这样叫他一声。）\n";
        }

        /// <summary>人设是空的、或者这次请求不带人设时，顶上的一句。</summary>
        public static string Identity => $"你是{Name}，他桌面上的桌宠。";

        /// <summary>
        /// 发给模型的人设：空的用 <see cref="Identity"/>；人设里没写现在这个名字（他在 VPet 里改了名，人设还写着原来的），
        /// 前面补一句以现在的为准。他打开了「告诉她你的称呼」时再补一句称呼。人设文件本身一个字不动。
        /// </summary>
        public static string Persona(string? persona)
        {
            string host = HostLine();
            if (string.IsNullOrWhiteSpace(persona)) return host + Identity;
            string p = host + persona!.Trim(), n = Name;
            return persona.Contains(n) ? p : $"（你叫「{n}」，是他在 VPet 设置里给你起的名字：自称、署名都用它；下面人设里写的要是别的名字，以这个为准。）\n" + p;
        }

        /// <summary>现在用的那个字（「他」「她」「TA」）。</summary>
        public static string He => Normalize(Pronoun?.Invoke());

        private static readonly Regex Him = new Regex("(?<![其吉])他(?![们人乡])", RegexOptions.Compiled);
        private static readonly Regex Quoted = new Regex("「[^」]*」|《[^》]*》|“[^”]*”|" + ToneTag.Pattern, RegexOptions.Compiled);

        /// <summary>把我们写的字里指你的「他」换成选的那个字；选的是「他」就原样返回。</summary>
        public static string T(string text) => WithPronoun(text, He);

        internal static string WithPronoun(string text, string p)
        {
            if (p == "他" || string.IsNullOrEmpty(text) || text.IndexOf('他') < 0) return text;
            var sb = new StringBuilder(text.Length + 8);
            int last = 0;
            foreach (Match m in Quoted.Matches(text))
            {
                sb.Append(Him.Replace(text.Substring(last, m.Index - last), p)).Append(m.Value);
                last = m.Index + m.Length;
            }
            return sb.Append(Him.Replace(text.Substring(last), p)).ToString();
        }

        private static string Normalize(string? p) => p == "她" || p == "TA" ? p : "他";
    }
}
