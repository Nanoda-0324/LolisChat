#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Kernel.World;

namespace LolisChat.Features.Life
{
    /// <summary>走完一趟以后 DLC 留下的记录：路上净走了多久、结局叫什么、碰到过的事。</summary>
    public sealed record TripDone(double? Minutes, string? Result, IReadOnlyList<string> Events)
    {
        /// <summary>
        /// 旅行日志里值得写进游记的几条：碰到的事、抵达、结局。DLC 的日志一行一条、不带种类，事情的名字都用引号括着；
        /// 吃喝、赶路这种流水账没有引号，不要。
        /// </summary>
        public static IReadOnlyList<string> Worth(IEnumerable<string> lines) => lines
            .Where(l => l != null && l.IndexOfAny(new[] { '「', '“', '"' }) >= 0)
            .Select(l => { string one = string.Join(" ", l.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)).Trim(); return one.Length <= 90 ? one : one.Substring(0, 90) + "…"; })
            .TakeLast(12).ToList();
    }

    /// <summary>旅行的事怎么写给她看（实况里「桌宠：」那一段）、怎么写给他看（概览）。</summary>
    public static class TripWords
    {
        /// <summary>她正走在路上时，「桌宠：」后面写的。trip 是 null：不知道细节，只知道出门了。</summary>
        public static string OnRoad(TripNow? trip, string? where)
        {
            string to = where == null ? "在旅行的路上" : $"在旅行的路上，去{where}";
            if (trip?.Vehicle != null) to += $"（载具：{trip.Vehicle}）";
            if (trip?.MinutesLeft >= 1) to += $"，还要 {TravelNote.Duration(trip.MinutesLeft)}到";
            if (trip?.RoadEvent != null) to += $"；路上碰上了「{trip.RoadEvent}」，正等他选怎么办";
            return to + "。他在桌面上看得见你赶路，聊天照常；走完以前干不了活、睡不了觉";
        }

        /// <summary>没在走、可这一趟还没完的时候，接在「桌宠：空闲」这些后面的半句；没有就是 null。</summary>
        public static string? Aside(TripNow? trip) => trip switch
        {
            null => null,
            { Stage: TripStage.Home } => $"刚从{trip.Where ?? "外面"}旅行回来，结算还等他看",
            { Watching: true } => $"旅行到了{trip.Where ?? "地方"}，他正陪你看这一站的故事",
            { Stage: TripStage.AtPlace } => $"旅行到了{trip.Where ?? "地方"}，这一站的故事等他来一起看",
            _ => $"旅行停在半路（去{trip.Where ?? "一个地方"}{(trip.PauseReason == null ? "" : "；" + trip.PauseReason)}），他在旅行界面里点继续才接着走",
        };

        /// <summary>概览「在做什么」那一格。</summary>
        public static string Short(TripNow? trip, string? where) =>
            (where == null ? "旅行路上" : $"旅行路上（去{where}）") + (trip?.MinutesLeft >= 1 ? $"，还要 {TravelNote.Duration(trip.MinutesLeft)}" : "");
    }
}
