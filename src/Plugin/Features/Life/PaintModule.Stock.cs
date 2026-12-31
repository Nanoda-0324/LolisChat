using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using LolisChat.Core;
using LolisChat.Features.Life;

namespace LolisChat.Plugin
{
    /// <summary>画画模块的一部分：「她的画」选了「预设仓库」时，从仓库里拿一张没用过的。</summary>
    internal sealed partial class PaintModule
    {
        private List<StockPicture> Stock(PaintConfig cfg, bool doodle) =>
            PaintStock.All(cfg.Stock, _host.Packs?.PaintingDirs() ?? Array.Empty<(string, string)>(), StockDir(cfg), doodle);

        /// <summary>
        /// 拿下一张：拷一份到画的目录，叫「仓库_…」（随手画画的叫「涂鸦_…」），旁边写着名字，记下用过了。
        /// 用尽、空着、没拿成时留一行小字，返回 null。
        /// </summary>
        /// <param name="doodle">随手画画：只从仓库的「涂鸦」文件夹里拿。</param>
        private (string path, string title) TakeFromStock(PaintConfig cfg, bool doodle)
        {
            string shelf = doodle ? "涂鸦仓库" : "画作仓库";
            try
            {
                var all = Stock(cfg, doodle);
                StockPicture pick;
                lock (_sync) pick = PaintStock.Next(all, _state.Value.StockUsed);
                if (pick == null)
                {
                    Log.Write($"画画：{shelf}里没有能拿的（" + (all.Count == 0 ? "空的" : $"{all.Count} 张都用过了") + "），这张没有画");
                    _host.Note("down", shelf + (all.Count == 0 ? "是空的" : "用尽"));
                    return (null, null);
                }
                string title = pick.Title(), dir = OutDir(cfg);
                Directory.CreateDirectory(dir);
                string path = PaintLogic.OutputPath(dir, _k.Clock.Now, doodle ? Hobbies.Doodle + "_" : "仓库_", Path.GetExtension(pick.File));
                File.Copy(pick.File, path);
                File.WriteAllText(Path.ChangeExtension(path, ".txt"), title ?? "随手画的", new UTF8Encoding(false));
                lock (_sync) { _state.Value.StockUsed.Add(pick.Key); _state.Save(); }
                Log.Write($"画画：从仓库拿了 {pick.Key}，还剩 {all.Count(p => !_state.Value.StockUsed.Contains(p.Key))} 张");
                return (path, title);
            }
            catch (Exception ex) { Log.Write("画画：从仓库拿图失败 " + ex.Message); _host.Note("down", "没能从仓库取出画作"); return (null, null); }
        }

        /// <summary>设置页「学画画」卡片上的一行：仓库里还剩几张。</summary>
        internal string StockStatus()
        {
            var cfg = Cfg;
            var paintings = Stock(cfg, doodle: false);
            var doodles = Stock(cfg, doodle: true);
            lock (_sync) return PaintStock.Status(paintings, _state.Value.StockUsed) + "；" + PaintStock.Status(doodles, _state.Value.StockUsed, "涂鸦仓库");
        }

        /// <summary>从头再用一遍：用过的都当没用过。</summary>
        internal void StockAgain()
        {
            lock (_sync) { _state.Value.StockUsed.Clear(); _state.Save(); }
            Log.Write("画画：仓库从头再用一遍");
        }
    }
}
