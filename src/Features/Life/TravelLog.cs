#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.World;

namespace LolisChat.Features.Life
{
    /// <summary>
    /// 旅行进事件簿：插件层每几秒喂一次「她现在是不是在旅行、去哪」，出门那一拍记一条、回来那一拍记一条（去哪、走了多久、路上碰到了什么）。
    /// 停在半路、到了地方等他看故事都还算在外面，走完了才算回来。
    /// 「她的一天」时间线、以后的游记都从这两条读。纯逻辑，不碰 VPet。
    /// </summary>
    public sealed class TravelLog
    {
        private bool _away;
        private string? _where;
        private DateTime _since;
        private TripNow? _trip;
        private string? _id;
        private DateTime? _resumed;

        /// <summary>一趟旅行最多算多久：事件簿里的「出门」比这还早又没有「回来」，多半是那次 VPet 没正常关，不接着算。</summary>
        public static readonly TimeSpan LongestTrip = TimeSpan.FromHours(48);

        /// <summary>刚启动时 DLC 还没把存档读进来，看着像没在旅行：等这么久还没有，才当她真的回来了。</summary>
        public static readonly TimeSpan LoadTime = TimeSpan.FromMinutes(2);

        /// <summary>
        /// 启动时接上：事件簿里最后一条旅行记录是「出门」、还没「回来」（旅行中 VPet 重启过）：当她还在外面，别再记一次出门。
        /// </summary>
        public void Resume(JournalEntry? lastTravel, DateTime now)
        {
            if (lastTravel?.Kind != JournalKinds.TravelStarted) return;
            _since = lastTravel.At;
            _where = lastTravel.Get("destination");
            _id = lastTravel.Get("trip");
            _away = now - lastTravel.At <= LongestTrip;
            _resumed = now;
        }

        /// <summary>这一拍要记的事件（没有就是 null）。</summary>
        /// <param name="traveling">VPet 的状态是不是旅行（没装 DLC 时只有这个）。</param>
        /// <param name="trip">DLC 报的这一趟；没有是 null。</param>
        /// <param name="done">回来时去查这一趟（按 id）的记录。</param>
        public (string kind, string text, Dictionary<string, string> data)? Step(bool traveling, string? destination, DateTime now, TripNow? trip = null, Func<string?, TripDone?>? done = null)
        {
            destination = string.IsNullOrWhiteSpace(destination) ? null : destination!.Trim();
            if (trip != null) { traveling = trip.Unfinished; destination = trip.Where ?? destination; }
            bool same = trip != null && trip.Id == _id;
            if (_away && trip != null && _id != null && !same) return Back(now, done);   // 上一趟在我们没看着的时候走完了，这已经是新的一趟：先记回来，下一拍再记出门
            if (traveling) { _resumed = null; _trip = trip ?? _trip; _id = trip?.Id ?? _id; }
            if (traveling && !_away && same) { _away = true; return null; }   // 停在半路好几天的那趟接着走
            if (traveling && !_away)
            {
                _away = true; _since = now; _where = destination;
                var d = new Dictionary<string, string>();
                Note(d);
                return (JournalKinds.TravelStarted, destination == null ? "出门旅行" : "出门旅行 · 去" + destination, d);
            }
            if (traveling)
            {
                _where ??= destination;   // 出门那一拍还没读到去哪，后来读到了补上
                return null;
            }
            if (!_away || trip == null && _resumed is DateTime up && now - up < LoadTime) return null;
            return Back(now, done);
        }

        private (string kind, string text, Dictionary<string, string> data) Back(DateTime now, Func<string?, TripDone?>? done)
        {
            var record = done?.Invoke(_id);
            double minutes = record?.Minutes ?? Math.Max(0, (now - _since).TotalMinutes);
            var back = new Dictionary<string, string> { ["minutes"] = minutes.ToString("0", CultureInfo.InvariantCulture) };
            Note(back);
            if (record?.Result != null) back["result"] = record.Result;
            if (record?.Events.Count > 0) back["events"] = string.Join("\n", record.Events);
            (_away, _trip, _id, _resumed) = (false, null, null, null);
            string how = minutes >= 90
                ? (minutes / 60).ToString("0.#", CultureInfo.InvariantCulture) + " 小时"
                : minutes.ToString("0", CultureInfo.InvariantCulture) + " 分钟";
            return (JournalKinds.TravelEnded, (_where == null ? "旅行回来" : "旅行回来 · " + _where) + $"（走了 {how}）", back);
        }

        /// <summary>两条都要写的：去哪、哪一带、坐什么、这一趟的编号。</summary>
        private void Note(Dictionary<string, string> d)
        {
            void Put(string key, string? value) { if (!string.IsNullOrWhiteSpace(value)) d[key] = value!; }
            Put("destination", _where);
            Put("region", _trip?.Region);
            Put("vehicle", _trip?.Vehicle);
            Put("trip", _id);
        }
    }
}
