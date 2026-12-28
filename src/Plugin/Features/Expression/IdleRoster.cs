#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using VPet_Simulator.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// VPet 自己闲着时从哪几个动作里挑：他在设置里单独关掉的拿出来，再打开时放回去。我们自己做动作另有一道关（PetSpeech），管不着 VPet 自己挑的。
    /// 全拿光了 VPet 会出错，那就一个都不拿。界面线程。
    /// </summary>
    internal static class IdleRoster
    {
        private static HashSet<string>? _all, _left;

        /// <param name="off">关掉的动作的动画名。</param>
        public static void Keep(GraphCore graphs, IReadOnlyCollection<string> off)
        {
            if (!graphs.GraphsName.TryGetValue(GraphInfo.GraphType.Idel, out var now)) return;
            if (!ReferenceEquals(now, _left)) _all = now;   // 头一回，或者动画重新载过
            var left = _all!.Where(n => !off.Contains(n, StringComparer.OrdinalIgnoreCase)).ToHashSet();
            _left = left.Count == 0 || left.Count == _all!.Count ? _all : left;
            graphs.GraphsName[GraphInfo.GraphType.Idel] = _left!;   // 换一份新的，不改原来那份：VPet 可能正在别的线程上挑
        }
    }
}
