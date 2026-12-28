#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using LolisChat.Features.Life;
using LolisChat.Kernel.World;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 旅行 DLC 的入口：她这一趟走到哪了、走完以后路上都碰到了什么。只读，不替他开始、暂停、选任何东西（官方的 mod 规则：每一趟都要他自己点）。
    /// DLC 把接口（ITravelPetApi）放在主窗口的 DynamicResources 里；一律反射读，不引用它的 dll——没装 DLC、DLC 改了接口都不出错，当没在旅行。
    /// 本体里碰 DLC 的只有这个文件；旅行的新内容做成单独的附加 mod，不往这里加。没装、坏了两种情况在 tests/PluginRig/travel.sh 里试。
    /// 用到的成员在 <see cref="Used"/>，「兼容检查」照着它查。全部要在 UI 线程上叫。
    /// </summary>
    internal static class VPetTravel
    {
        private const string Key = "VPet.TravelPet.Api";
        private const string StoryWindow = "winGalGame";

        /// <summary>用到的接口成员：方法名 → 它返回的东西上要读的属性。</summary>
        public static readonly IReadOnlyDictionary<string, string[]> Used = new Dictionary<string, string[]>
        {
            ["GetStatus"] = new[] { "Phase", "TripId", "DestinationId", "RegionName", "VehicleName", "IsPaused", "PauseReason", "RemainingSeconds", "ActiveRoadEventId" },
            ["GetCatalog"] = new[] { "Destinations" },
            ["GetStoryState"] = new[] { "RoadEvent" },
            ["GetTravelLogs"] = new[] { "TripId", "DepartureUtc", "EndedUtc", "ResultTitle", "Entries" },   // 一串，属性在每一条上
        };

        private static readonly PropertyInfo? Name = typeof(Main).GetProperty("TravelName", BindingFlags.Public | BindingFlags.Instance);
        private static (string id, string? name) _place;

        /// <summary>DLC 的接口；没装、还没加载是 null。</summary>
        public static object? Api(IMainWindow mw)
        {
            try { return mw.DynamicResources?.TryGetValue(Key, out var api) == true ? api : null; }
            catch { return null; }
        }

        /// <summary>这一趟现在的样子；没在旅行、读不到都是 null。</summary>
        public static TripNow? Now(IMainWindow mw)
        {
            try
            {
                if (Api(mw) is not object api || Call(api, "GetStatus") is not object s) return null;
                TripStage? stage = Get(s, "Phase")?.ToString() switch
                {
                    "Travelling" => TripStage.OnRoad, "Story" => TripStage.AtPlace, "Settlement" => TripStage.Home, _ => null,
                };
                if (stage == null || Text(s, "TripId") is not string id) return null;
                return new TripNow
                {
                    Id = id,
                    Stage = stage.Value,
                    Place = PlaceName(api, Text(s, "DestinationId")),
                    Region = Text(s, "RegionName"),
                    Vehicle = Text(s, "VehicleName"),
                    Paused = Get(s, "IsPaused") is true,
                    PauseReason = Text(s, "PauseReason"),
                    MinutesLeft = Get(s, "RemainingSeconds") is double sec ? Math.Max(0, sec / 60) : 0,
                    RoadEvent = Text(s, "ActiveRoadEventId") != null && Call(api, "GetStoryState") is object story && Get(story, "RoadEvent") is object e ? Text(e, "Name") : null,
                    Watching = stage == TripStage.AtPlace && mw.Windows?.Any(w => w.IsVisible && w.WindowState != System.Windows.WindowState.Minimized && w.GetType().Name == StoryWindow) == true,
                };
            }
            catch { return null; }
        }

        /// <summary>
        /// 走完的那一趟留下的记录；DLC 里没有这一趟是 null。
        /// 等他看结算的时候同一趟有两条：前一条是「正在进行的」，没有结束时间和结局——要后面归了档的那条。
        /// </summary>
        public static TripDone? Done(IMainWindow mw, string? id)
        {
            try
            {
                if (id == null || Api(mw) is not object api || Call(api, "GetTravelLogs") is not IEnumerable logs) return null;
                var mine = logs.Cast<object>().Where(l => Text(l, "TripId") == id).ToList();
                if ((mine.FirstOrDefault(l => Get(l, "EndedUtc") != null) ?? mine.FirstOrDefault()) is not object log) return null;
                double? minutes = Get(log, "DepartureUtc") is DateTime from && Get(log, "EndedUtc") is DateTime to && to > from ? (to - from).TotalMinutes : null;
                var lines = Get(log, "Entries") is IEnumerable entries ? entries.OfType<string>() : Array.Empty<string>();
                return new TripDone(minutes, Text(log, "ResultTitle"), TripDone.Worth(lines));
            }
            catch { }
            return null;
        }

        /// <summary>去哪：先看 DLC 报的，读不到就用 VPet 自己记的那个名字（Main.TravelName）。没在旅行是 null。</summary>
        public static string? Destination(IMainWindow mw, TripNow? trip)
        {
            if (trip?.Where is string where) return where;
            try { return Name?.GetValue(mw.Main) is string s && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null; }
            catch { return null; }
        }

        /// <summary>接口里少了哪些要用的（DLC 更新以后查）；没装 DLC 是 null，都在是空的。</summary>
        public static List<string>? Missing(IMainWindow mw)
        {
            if (Api(mw) is not object api) return null;
            var gone = new List<string>();
            foreach (var (method, props) in Used)
            {
                var m = api.GetType().GetMethod(method, Type.EmptyTypes);
                if (m == null) gone.Add(method);
                else gone.AddRange(props.Where(p => Item(m.ReturnType).GetProperty(p) == null).Select(p => method + "." + p));
            }
            return gone;
        }

        /// <summary>返回一串的，属性在每一条上。</summary>
        internal static Type Item(Type t) => t.IsGenericType ? t.GetGenericArguments()[0] : t;

        /// <summary>地名只在目录里有，目录很大：同一个地方只查一次。</summary>
        private static string? PlaceName(object api, string? id)
        {
            if (id == null) return null;
            if (_place.id == id) return _place.name;
            string? name = null;
            if (Call(api, "GetCatalog") is object catalog && Get(catalog, "Destinations") is IEnumerable all)
                foreach (object d in all) if (Text(d, "Id") == id) { name = Text(d, "Name"); break; }
            if (name != null) _place = (id, name);
            return name;
        }

        private static object? Call(object o, string method) => o.GetType().GetMethod(method, Type.EmptyTypes)?.Invoke(o, null);
        private static object? Get(object o, string property) => o.GetType().GetProperty(property)?.GetValue(o);
        private static string? Text(object o, string property) => Get(o, property) is string s && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;
    }
}
