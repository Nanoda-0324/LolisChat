#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using LolisChat.Core;
using LolisChat.Features.Calendar;
using VPet_Simulator.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 零点那声带的动作：VPet 自己升级那段（LevelUP\Happy）的后半截，甩手、蹦出去、举拳喊、放下手笑，前面发光的不要。
    /// 直接放 VPet 文件夹里的原图，动作包里不另存一份。换了别的形象、VPet 改过这段画的，找不到就不做，照旧张嘴喊。UI 线程。
    /// </summary>
    internal sealed partial class PetSpeech
    {
        private const string CheerName = "newyear";
        private PNGAnimation? _cheer;

        /// <summary>先把那一段备好：头一回要拼一张大图，得花一两秒。</summary>
        public void ReadyCheer()
        {
            if (_cheer is { IsFail: false }) return;
            try { _cheer = FindCheer(); }
            catch (Exception ex) { _cheer = null; Log.Write("跨年：官方那段动作没备好 " + ex.Message); return; }
            if (_cheer == null) Log.Write("跨年：没找到官方那段动作，零点照旧张嘴喊");
        }

        private PNGAnimation? FindCheer()
        {
            if (MW.Core.Graph is not { } graphs || MW.MODPath is not { } mods) return null;
            // 她现在升级时放的是哪份画，就从哪份里取：VPet 拼好的大图按「清晰度_文件夹路径_张数」起名，对得上才是
            var now = graphs.FindGraphs("levelup", GraphInfo.AnimatType.Single, IGameSave.ModeType.Happy).OfType<PNGAnimation>()
                .Where(g => g.GraphInfo.ModeType == IGameSave.ModeType.Happy).Select(g => Path.GetFileName(g.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (now.Count == 0) return null;
            foreach (var mod in mods)
            {
                var pets = new DirectoryInfo(Path.Combine(mod.FullName, "pet"));
                if (!pets.Exists) continue;
                foreach (var pet in pets.GetDirectories())
                {
                    var folder = new DirectoryInfo(Path.Combine(pet.FullName, "LevelUP", "Happy"));
                    if (!folder.Exists) continue;
                    var files = folder.GetFiles("*.png").OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToArray();
                    if (NewYear.CheerPart(files) is not { } part || !now.Contains($"{graphs.Resolution}_{Mark(folder.FullName)}_{files.Length}.png")) continue;
                    return new PNGAnimation(graphs, folder.FullName, part, new GraphInfo(CheerName, GraphInfo.GraphType.Common, GraphInfo.AnimatType.Single, IGameSave.ModeType.Happy));
                }
            }
            return null;
        }

        /// <summary>VPet 给文件夹路径算的那个数（LinePutScript 的 Sub.GetHashCode，取绝对值）。</summary>
        private static long Mark(string folder) => Math.Abs(BitConverter.ToInt64(SHA512.HashData(Encoding.UTF8.GetBytes(folder)), 0));

        /// <summary>做那个动作，做完站回去。没备好、关了动作、她心情差或病着、腾不出来的返回 false。</summary>
        public bool Cheer()
        {
            if (_cheer is not { IsReady: true } act || !_host.Settings.Bubble.Value.Actions || MW.Core.Save?.Mode is not (IGameSave.ModeType.Happy or IGameSave.ModeType.Nomal)) return false;
            var main = MW.Main;
            return Turn(() => main.Display(act, (Action)(() =>
            {
                _cheer = null;   // 一年就这一回，图别一直占着内存
                if (Showing(CheerName)) main.DisplayToNomal();
            })));
        }
    }
}
