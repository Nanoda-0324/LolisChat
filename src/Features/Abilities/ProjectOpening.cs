#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace LolisChat.Features.Abilities
{
    /// <summary>打开项目时真正动手的几下（插件接上工作台和系统）。</summary>
    public interface IProjectHands
    {
        bool FolderExists(string dir);
        /// <summary>
        /// 工作台换到叫 name、文件夹是 dir 的项目；没换成是原因（刚改过名字或文件夹、在干活、有没发的草稿、记录存不上……），那还在原来的项目。
        /// 能不能换和换要在同一下里做完：分开的话，中间他打的字会跟着到新项目里去。
        /// </summary>
        string? Switch(string name, string dir);
        /// <summary>打开这个文件夹。</summary>
        OpenedFolder Open(string dir);
    }

    /// <summary>文件夹是怎么打开的。Editor：编辑器打开的；否则退回资源管理器，Why 是编辑器为什么没用上。都没打开时 Folder 也是 false。</summary>
    public readonly record struct OpenedFolder(bool Editor, bool Folder = false, string? Why = null);

    /// <summary>打开得怎么样：Done = 工作台在那个项目上，而且编辑器或文件夹打开了。Text 是说给他听的一句，不带句号。</summary>
    public readonly record struct ProjectOpened(bool Done, string Text);

    /// <summary>
    /// 打开一个工作台项目（「/项目 名字」、聊天里说「打开 xx 项目」、点卡片，都走这里）：
    /// 文件夹还在 → 工作台能换 → 换过去 → 开编辑器。哪一步不行就停在哪一步，说清楚停在哪。
    /// </summary>
    public static class ProjectOpening
    {
        /// <summary>按他写的名字找：一字不差的优先；只有一个包含这几个字的就是它；别的情况列出来（say）。</summary>
        public static (WorkProject? hit, string? say) Find(IReadOnlyList<WorkProject> items, string? name, string? current)
        {
            string want = (name ?? "").Trim();
            if (want.Length == 0) return (null, "项目有：" + List(items, current) + "。在「/项目」后面写上名字就能打开");
            var exact = items.FirstOrDefault(p => string.Equals(p.Name.Trim(), want, StringComparison.OrdinalIgnoreCase));
            if (exact != null) return (exact, null);
            var near = items.Where(p => p.Name.Contains(want, StringComparison.OrdinalIgnoreCase)).ToList();
            if (near.Count == 1) return (near[0], null);
            return (null, near.Count > 1 ? $"名字里有「{want}」的项目有 {near.Count} 个：{List(near, current)}。请把名字写全" : $"没有叫「{want}」的项目。现在有：{List(items, current)}");
        }

        private static string List(IReadOnlyList<WorkProject> items, string? current) =>
            string.Join("、", items.Take(12).Select(p => p.Name + (p.Name == current ? "（当前）" : ""))) + (items.Count > 12 ? $" 等 {items.Count} 个" : "");

        /// <summary>这个项目的文件夹；没设是空的。</summary>
        public static string Folder(WorkProject? p) => (p?.Dir ?? "").Trim();

        public static ProjectOpened Run(WorkProject p, string current, IProjectHands hands)
        {
            var (name, dir) = (p.Name, Folder(p));   // 先记下来：项目是活的，他中途改了名字、换了文件夹，这里还是开始时的那一份，对得上才切
            if (dir.Length == 0) return new ProjectOpened(false, $"项目「{name}」没有设置文件夹，无法打开");
            if (!hands.FolderExists(dir)) return new ProjectOpened(false, $"找不到项目「{name}」的文件夹，可以在工作台左边右键这个项目来更换");
            if (name != current && hands.Switch(name, dir) is string why) return new ProjectOpened(false, $"没有切到「{name}」：{why}");
            var o = hands.Open(dir);
            string at = $"工作台在「{name}」了";
            return o.Editor ? new ProjectOpened(true, at + "，编辑器也打开了")
                : o.Folder ? new ProjectOpened(true, at + $"，编辑器没打开（{o.Why}），打开了文件夹")
                : new ProjectOpened(false, at + $"，编辑器和文件夹都没打开（{o.Why}）");
        }

        /// <summary>
        /// 用哪个编辑器：他填了就用他填的，用不了就说为什么，不偷偷换别的；空着才从 known（VS Code 常见的安装位置）里找。
        /// 只认存在的 .exe：批处理和命令行不收。
        /// </summary>
        public static (string? exe, string? why) PickEditor(string? setting, IEnumerable<string> known, Func<string, bool> exists)
        {
            string mine = Environment.ExpandEnvironmentVariables((setting ?? "").Trim().Trim('"').Trim());
            if (mine.Length == 0)
                return known.FirstOrDefault(exists) is string code ? (code, null) : (null, "没有找到 VS Code，可以在设置的「陪写代码」里填写编辑器的路径");
            if (!Path.IsPathFullyQualified(mine) || !mine.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return (null, "设置里的编辑器，要填 .exe 文件的完整路径");
            return exists(mine) ? (mine, null) : (null, "设置里填的编辑器路径不存在");
        }
    }
}
