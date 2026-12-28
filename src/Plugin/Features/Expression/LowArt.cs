#nullable enable
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 她低落时，动作包里的动画能不能播：设置「低落时的动作」开着，而且有专门为低落画的那一份。没有的话 VPet 会拿平常的顶上，低落的人忽然笑着蹦起来，所以在这里拦。
    /// 看的是包里实际有什么：以后哪个动作补画了低落那份，装上就能用，代码不用改。
    /// 动作库里一个个关掉的也在这里拦（<see cref="ActSwitches"/>）：平常的画、低落的画各看各的开关。
    /// VPet 自带的动画，开关不管，只问有没有低落的画（<see cref="Has"/>）；VPet 自己闲着时播什么，照它自己的规矩来。
    /// </summary>
    internal static class LowArt
    {
        /// <summary>设置「低落时的动作」（表现模块照着设置拨，见 <see cref="Switch"/>）。</summary>
        public static bool On { get; private set; } = true;

        /// <summary>动作库里关掉了哪些。</summary>
        public static ActSwitches Switches { get; private set; } = ActSwitches.None;

        /// <summary>她现在是低落的样子。任意线程。</summary>
        public static bool Low(IMainWindow mw) => mw.Core.Save?.Mode == IGameSave.ModeType.PoorCondition;

        /// <summary>她病着时这段动画有没有画：没有的话 VPet 一帧都不放，说话也就不张嘴了。没病都行。任意线程。</summary>
        public static bool WhenSick(IMainWindow mw, string graph) =>
            mw.Core.Save?.Mode != IGameSave.ModeType.Ill || mw.Core.Graph!.GraphsList.TryGetValue(graph, out var parts) && parts.Values.SelectMany(g => g).Any(g => g.GraphInfo.ModeType == IGameSave.ModeType.Ill);

        /// <summary>动作包里的这段动画，照她现在的样子能不能播。任意线程。</summary>
        public static bool Allows(IMainWindow mw, string? graph) => Low(mw) ? Drawn(mw.Core.Graph, graph) : !Switches.Off(graph, low: false);

        /// <summary>
        /// 有没有为低落画的、这会儿能用的那一份；设置关着就当没有。只有一张图的不算：那是占位的站姿，免得 VPet 自己闲着时挑中这个动作、拿平常的来播（动作包的 build_release.py 放的）。
        /// </summary>
        public static bool Drawn(GraphCore? graphs, string? graph) =>
            On && Has(graphs, graph) && !Switches.Off(graph, low: true);

        /// <summary>有没有为低落画的那一份，不管设置。VPet 自带的动作看这个：那是它自己的样子，不归「低落时的动作」管。</summary>
        public static bool Has(GraphCore? graphs, string? graph) =>
            graph != null && graphs != null && graphs.GraphsList.TryGetValue(graph, out var parts)
            && parts.Values.SelectMany(g => g).Any(IsLowDrawing);

        // 只给试做借用，不能为了预览把原画放回宿主的闲时动作池。
        internal static IGraph? Shelved(GraphCore? graphs, string? name)
        {
            if (graphs == null || name == null || !graphs.GraphsList.TryGetValue(name, out var parts)) return null;
            return _shelved.FirstOrDefault(x => ReferenceEquals(x.Parts, parts)).Was?.FirstOrDefault(IsLowDrawing);
        }

        private static bool IsLowDrawing(IGraph g) => g.GraphInfo.ModeType == IGameSave.ModeType.PoorCondition && g is not Picture;

        /// <summary>
        /// 拨开关。我们自己做动作都先问 <see cref="Drawn"/>，关着就不做了；VPet 自己闲着时不问我们，它从闲时动作里随便挑、直接拿低落那份来播，
        /// 所以总开关关着、或者单独关了哪个时，把动作包放进闲时动作里的那几个，低落那份换成低落的站姿，再开时换回来。动画载好以后、设置改了都来一次。界面线程。
        /// </summary>
        public static void Switch(GraphCore graphs, bool on, ActSwitches switches)
        {
            (On, Switches) = (on, switches);
            foreach (var (parts, part, was) in _shelved) parts[part] = was;   // 先都换回来再重新换：动画重载过也不会认错
            _shelved.Clear();
            var ours = MoodActions.All.Where(a => a.Packed).SelectMany(a => a.Graphs).ToHashSet(System.StringComparer.OrdinalIgnoreCase);
            if (on) ours.RemoveWhere(name => !switches.Off(name, low: true));
            var stand = ours.Count == 0 ? null : graphs.FindGraph(graphs.FindName(GraphInfo.GraphType.Default), GraphInfo.AnimatType.Single, IGameSave.ModeType.PoorCondition);
            if (stand == null) return;
            foreach (string name in ours)
            {
                if (!graphs.GraphsList.TryGetValue(name, out var parts) || !parts.TryGetValue(GraphInfo.AnimatType.Single, out var was) || !was.Any(g => g.GraphInfo.Type == GraphInfo.GraphType.Idel && IsLowDrawing(g))) continue;
                _shelved.Add((parts, GraphInfo.AnimatType.Single, was));
                parts[GraphInfo.AnimatType.Single] = was.Select(g => IsLowDrawing(g) ? stand : g).ToList();   // 换整张表，不改原来那张：VPet 可能正在别的线程上翻它
            }
        }

        /// <summary>换下来的：哪个动作的哪一段，原来那张表。</summary>
        private static readonly List<(Dictionary<GraphInfo.AnimatType, List<IGraph>> Parts, GraphInfo.AnimatType Part, List<IGraph> Was)> _shelved = new();
    }
}
