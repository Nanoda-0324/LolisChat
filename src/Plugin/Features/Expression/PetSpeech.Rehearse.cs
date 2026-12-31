#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Features.Expression;
using VPet_Simulator.Core;
using Mode = VPet_Simulator.Core.IGameSave.ModeType;
using Part = VPet_Simulator.Core.GraphInfo.AnimatType;

namespace LolisChat.Plugin
{
    /// <summary>动作库，和试做：设置「LolisActions」那一页里点一下，她马上做给他看。</summary>
    internal sealed partial class PetSpeech
    {
        /// <summary>现在的形象里有哪些动作（关掉的也在内）。UI 线程。</summary>
        public IReadOnlyCollection<string> Known { get { MoodGraph("自若"); return _actionGraphs.Keys; } }

        /// <summary>动作库：形象里的动画全在，照 <see cref="ActCatalog"/> 起名、分排。UI 线程。</summary>
        public IReadOnlyList<ActEntry> Catalog { get { MoodGraph("自若"); return _catalog; } }

        private IReadOnlyList<ActEntry> _catalog = Array.Empty<ActEntry>();
        /// <summary>库里没有标签、但能加进规矩的。她说话时不会自己挑，他加进哪条就在哪条里做。换就整份换，别的线程也读。</summary>
        private Dictionary<string, ActEntry> _extras = new Dictionary<string, ActEntry>();

        /// <summary>把 VPet 载进来的动画全收进动作库。</summary>
        private void Import()
        {
            try
            {
                var jobs = MW.Core.Graph!.GraphConfig.Works.GroupBy(w => w.Graph, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Name, StringComparer.OrdinalIgnoreCase);
                var arts = new List<ActArt>();
                foreach (var (name, parts) in MW.Core.Graph.GraphsList)
                {
                    if (!parts.Keys.Any(p => p is Part.Single or Part.B_Loop)) continue;   // 只有起手或收尾的半截，不成一个动作
                    var all = parts.Values.SelectMany(x => x).Select(g => g.GraphInfo).ToList();
                    if (all.Count == 0) continue;   // 图坏了、没载成的，VPet 会把它从表里拿掉，只剩个空名字
                    arts.Add(new ActArt(name, all[0].Type.ToString(), all.All(i => i.ModeType == Mode.PoorCondition), jobs.GetValueOrDefault(name), LowArt.Has(MW.Core.Graph, name),
                        _cuts.Contains(name) ? OfficialCuts.From.GetValueOrDefault(name.ToLowerInvariant()) : null, OfficialCuts.Blends(name.ToLowerInvariant())));
                }
                _catalog = ActCatalog.List(arts);
                ActBook.WithPack = _catalog.Any(e => e.Ours);
                _extras = _catalog.Where(e => !e.Tag && e.Addable && (e.Shelf != ActShelf.Stock || !ActBook.WithPack)).ToDictionary(e => e.Name);
                Log.Write($"动作库：{_catalog.Count} 个，" + string.Join("、", _catalog.GroupBy(e => e.Shelf).Select(g => $"{g.Key} {g.Count()}")));
            }
            catch (Exception ex) { Log.Write("动作库没列出来，只有带标签的能用：" + ex.Message); }
        }

        /// <summary>这个动作在动作库里（带标签的、不带的都算）。</summary>
        public bool Has(string name) => GraphOf(name) != null;

        /// <summary>这个动作的动画名；形象里没有是 null。</summary>
        private string? GraphOf(string name) => _actionGraphs.TryGetValue(name, out var g) ? g : _catalog.FirstOrDefault(e => e.Name == name)?.Graph;

        /// <summary>这种心情下放得出来（VPet 自己会拿相近的顶上，顶不上的就没有）。</summary>
        private bool Plays(string graph, Mode mode) => new[] { Part.A_Start, Part.Single, Part.B_Loop }.Any(p => MW.Core.Graph!.FindGraph(graph, p, mode) != null);

        private bool Suits(ActEntry e) => LowArt.WhenSick(MW, e.Graph) && Plays(e.Graph, MW.Core.Save?.Mode ?? Mode.Nomal)
            && (!LowArt.Low(MW) ? e.Shelf != ActShelf.Low && LowArt.Allows(MW, e.Graph) : e.Shelf is ActShelf.Ours or ActShelf.Low ? LowArt.Drawn(MW.Core.Graph, e.Graph) : LowArt.Has(MW.Core.Graph, e.Graph));

        /// <summary>这个动作有没有专门为低落画的那一份（不管设置开没开）。</summary>
        public bool HasLow(string tag) => LowArt.Has(MW.Core.Graph, GraphOf(tag)) || LowArt.Shelved(MW.Core.Graph, GraphOf(tag)) != null;

        /// <summary>
        /// 做一遍给他看：关着的、刚做过的、和她现在心情不合的都照做，不算她自己起意。她手上的先放下，做完接着原来的。
        /// 返回 null = 在做了，不然是为什么做不了。UI 线程。
        /// </summary>
        /// <param name="low">看低落时的样子；低落专用的只有这一种。</param>
        public string? Rehearse(string tag, bool low) => Show(tag, low, null);

        /// <summary>同上，放高兴时的那一份：只有高兴时才用官方画面的，照她现在的心情放就看不到。</summary>
        public string? RehearseHappy(string tag) => Show(tag, false, Mode.Happy);

        private string? Show(string tag, bool low, Mode? mood)
        {
            if (Catalog.Count == 0 || GraphOf(tag) is not string graph) return $"现在的形象里没有「{tag}」";
            low |= _catalog.FirstOrDefault(e => e.Name == tag)?.Shelf == ActShelf.Low && HasLow(tag);   // 「被哄好」归在低落那一排，画的是缓过来的样子
            if (low && !HasLow(tag)) return $"「{tag}」没有低落时的画";
            if (FoodShow.On(MW.Main)) return "她正吃着、看着手里的东西，等她收好";
            if (!CanDrop || Opening) return "她这会儿腾不出来（在睡觉、出门、被拎着，或者正要开口）";
            var now = MW.Core.Save!.Mode;
            var mode = low ? Mode.PoorCondition : mood ?? (now is Mode.PoorCondition or Mode.Ill ? Mode.Nomal : now);
            // 没画她现在这种心情的（VPet 的 touch_body 只有生病时的）：放有的那一份
            if (!Plays(graph, mode)) mode = new[] { Mode.Nomal, Mode.Happy, Mode.PoorCondition, Mode.Ill }.FirstOrDefault(m => Plays(graph, m), mode);
            IGraph? Find(Part part) => (low && part == Part.Single ? LowArt.Shelved(MW.Core.Graph, graph) : null)
                ?? MW.Core.Graph!.FindGraph(graph, part, mode);
            var steps = Find(Part.A_Start) != null ? new[] { Part.A_Start, Part.B_Loop, Part.C_End } : Find(Part.Single) != null ? new[] { Part.Single } : new[] { Part.B_Loop };
            var play = steps.Select(Find).OfType<IGraph>().ToArray();
            if (play.Length == 0) return $"「{tag}」一段动画都没找到";
            _host.Pose?.Release();
            void Next(int at)
            {
                if (!Showing(graph)) return;   // 中途摸了她、换成别的了：到此为止
                if (at < play.Length) MW.Main.Display(play[at], () => Next(at + 1)); else MW.Main.DisplayToNomal();
            }
            ActStart.Play(_host, graph, over => MW.Main.Display(play[0], over(() => Next(1))));   // 起手会重来（ActStart），每次都从头一段放
            _own = graph;
            _lastActionAt = _host.Now;
            Log.Write($"动作：试做「{tag}」{(low ? "（低落时的）" : "")}");
            return null;
        }
    }
}
