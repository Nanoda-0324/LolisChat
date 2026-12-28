#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace LolisChat.Features.Bond
{
    /// <summary>陪伴了多久、从哪看来的（Steam 哪个账号、VPet 自己的统计）。来源换了，数字会一下子跳：那次跨过的里程碑不算今天到的。</summary>
    public sealed record CompanyTime(double Hours, string Source);

    /// <summary>
    /// Steam 的配置文件（KeyValues 写法：<c>"名字" "值"</c>、<c>"名字" { … }</c>）里按路径取一个值。
    /// 只认写在那条路径上的：同一个编号在别的段落里也会出现。边读边找，不把整份留在手里。
    /// </summary>
    public static class SteamVdf
    {
        /// <summary>path 是从最外层那一段里面起、一层层的名字（不分大小写）；没有是 null。</summary>
        public static string? Find(TextReader text, params string[] path)
        {
            int depth = 0, on = 0;   // 现在在第几层；其中从外往里连着对上了几层
            string? name = null;
            foreach (string? token in Tokens(text))
            {
                if (token == "{")
                {
                    // 最外层那一段叫什么不管；往里每一层都要对上
                    if (depth > 0 && on == depth - 1 && on < path.Length - 1 && Same(name, path[on])) on++;
                    depth++;
                    name = null;
                }
                else if (token == "}")
                {
                    depth--;
                    if (on > Math.Max(0, depth - 1)) on = Math.Max(0, depth - 1);
                    name = null;
                }
                else
                {
                    string word = token.Substring(1);
                    if (name == null) { name = word; continue; }
                    if (on == path.Length - 1 && depth == path.Length && Same(name, path[on])) return word;
                    name = null;
                }
            }
            return null;
        }

        private static bool Same(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        /// <summary>大括号原样给，引号里的词前面加一个引号（好和大括号分开）。</summary>
        private static IEnumerable<string> Tokens(TextReader r)
        {
            for (int c = r.Read(); c >= 0; c = r.Read())
            {
                if (c is '{' or '}') yield return ((char)c).ToString();
                else if (c == '"')
                {
                    var word = new StringBuilder("\"");
                    for (c = r.Read(); c >= 0 && c != '"'; c = r.Read())
                        word.Append((char)(c == '\\' && r.Peek() >= 0 ? r.Read() : c));
                    if (c < 0) yield break;   // Steam 正写到一半，引号还没收：半截的数不能当真
                    yield return word.ToString();
                }
            }
        }
    }
}
