#nullable enable
using System;
using System.Linq;
using System.Text.Json.Nodes;

namespace LolisChat.Features.Bond
{
    // 主面板皮肤的 live：会动的那几样
    public static partial class LookPacks
    {
        private const int MaxFrames = 8;

        private static LookLive? Live(JsonObject look, PackWorld world, Action<string> note)
        {
            if (look["live"] is not JsonNode node) return null;
            var o = node as JsonObject ?? throw new FormatException("live 要写成一对大括号");
            string? One(string key) => Text(o, key) is string file ? Picture(file, world) : null;
            string[] Several(JsonObject from, string key, int max, params string[] ends) => Strings(from, key).Take(max).Select(f => File(f, world, MaxArtBytes, ends.Length > 0 ? ends : new[] { ".svg", ".png" })).ToArray();
            double Between(string key, double usual, double low, double high)
            {
                if (Number(o, key) is not double n) return usual;
                double kept = Math.Clamp(n, low, high);
                if (kept != n) note($"live 的 {key} 只能是 {low}～{high}，按 {kept} 算");
                return kept;
            }
            var plain = new LookLive();
            string pile = Text(o, "pile") ?? "heap";
            return new LookLive
            {
                Scene = One("scene"), Glow = One("glow"), Boat = One("boat"), Flyer = One("flyer"),
                Waves = Several(o, "waves", 3, ".svg"), Stars = Several(o, "stars", FallPlan.MaxKinds), Trim = Several(o, "trim", 3, ".svg"),
                Walker = Walker(), Smoke = Smoke(),
                Light = Text(o, "light") is string light ? LookColor.Parse(light) ?? throw new FormatException("live 的 light 要写成 #RRGGBB") : null,
                Pile = pile switch { "heap" => PileKind.Heap, "snow" => PileKind.Snow, "none" => PileKind.None, _ => throw new FormatException($"无法识别 live 的 pile 的值「{pile}」，只能填 heap、snow、none") },
                PileHigh = Between("high", plain.PileHigh, 4, 26), PileSeconds = Between("seconds", plain.PileSeconds, 5, 600), Many = Between("many", plain.Many, 0.3, 3),
            };

            LookSmoke? Smoke()
            {
                if (o["smoke"] is not JsonNode n) return null;
                if (n is not JsonObject s || Number(s, "x") is not double x || Number(s, "y") is not double y) throw new FormatException("live 的 smoke 要写成 {\"x\": 90, \"y\": 3, \"color\": \"#D5E4DE\"}");
                return new LookSmoke(Math.Clamp(x, 0, 160), Math.Clamp(y, 0, 40), LookColor.Parse(Text(s, "color") ?? "#D8DDE2") ?? throw new FormatException("smoke 的 color 要写成 #RRGGBB"));
            }

            LookWalker? Walker()
            {
                if (o["walker"] is not JsonNode n) return null;
                var w = n as JsonObject ?? throw new FormatException("live 的 walker 要写成一对大括号");
                string[] Frames(string key) => Several(w, key, MaxFrames);
                var all = new LookWalker(Frames("walk"), Frames("sit"), Frames("lick"), Frames("nap"), Frames("stretch"), Frames("pet"));
                return all.Sit.Length > 0 ? all : throw new FormatException("live 的 walker 至少要有一张 sit");
            }
        }
    }
}
