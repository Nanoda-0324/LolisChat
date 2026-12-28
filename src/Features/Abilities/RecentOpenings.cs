using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using LolisChat.Core;
using LolisChat.Kernel;

namespace LolisChat.Features.Abilities
{
    /// <summary>最近几次主动搭话的开头（话头去重用），存 recent_openings.json。</summary>
    public sealed class RecentOpenings
    {
        private readonly object _sync = new object();
        private readonly StateFile<List<string>> _state;
        public int Keep { get; }

        public RecentOpenings(string path, int keep = 3)
        {
            Keep = keep;
            _state = new StateFile<List<string>>(path, JsonOptions.Compact, Log.Write);
        }

        public IReadOnlyList<string> Items { get { lock (_sync) return _state.Value.ToList(); } }

        /// <summary>记下一次搭话：取第一行有字的（去掉开头的「（学习）」这种类别标）。</summary>
        public void Add(string reply)
        {
            string first = Opening(reply);
            if (first == null) return;
            lock (_sync)
            {
                if (!_state.TryReload()) return;
                var items = _state.Value;
                items.Add(first);
                while (items.Count > Keep) items.RemoveAt(0);
                _state.Save();
            }
        }

        public static string Opening(string reply)
        {
            foreach (string raw in (reply ?? "").Replace("\r", "").Split('\n'))
            {
                string l = Regex.Replace(raw.Trim(), @"^（[^）]{1,6}）", "").Trim();
                if (l.Length > 1 && !Speech.IsSilent(l)) return Txt.Brief(l, 30);
            }
            return null;
        }
    }
}
