using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using P = LolisChat.Kernel.Settings.SettingsPages;

namespace LolisChat.Plugin
{
    // 设置页上手搭的内容：「连接与花费」的看图接口、搜索服务，和「能力与安全 · 看图与联网」里通往它们的入口。登记在 SettingsBlocks.cs 的 Register 里。
    internal static partial class SettingsBlocks
    {
        /// <summary>看图现在走哪：一句话（「能力与安全」的入口和「看图接口」卡都显示）。</summary>
        private static string VisionNow(LolisChatPlugin h)
        {
            var v = h.Settings.Vision.Value;
            if (!v.Enabled) return "看图：已关闭";
            var cur = h.Config;
            if (cur == null) return "看图：对话线路还没有连接";
            var route = SeeImageTool.Route(cur, v, LolisChatPlugin.VisionKey(VisionConfig.BaseUrl(v.Endpoint), out string other), h.Models().Items);
            if (VisionConfig.BaseUrl(v.Endpoint).Length > 0)
                return $"看图：使用单独的看图接口（{PrivacyGuard.HostOf(route.ChatEndpoint)} · {route.Model}）" + (string.IsNullOrWhiteSpace(route.ApiKey) ? $"（{NoVisionKey(other)}）" : "");
            if (v.Model.Length == 0) return $"看图：使用对话模型看图（{cur.Model}，模型需支持视觉）";
            return route.Profile != cur.Profile ? $"看图：用「{route.Profile}」档案的 {route.Model}" : $"看图：用对话接口的 {route.Model}";
        }

        private static string NoVisionKey(string other) => other == null ? "这个接口要单独填密钥" : $"已保存的看图密钥是 {other} 的，这个接口需要另外填写";

        /// <summary>联网现在走哪：一句话。</summary>
        private static string SearchNow(LolisChatPlugin h)
        {
            var t = h.SearchTarget();
            if (t.MissingAddress is string problem) return problem;
            if (t.Fallback != null) return $"联网：{t.Fallback}，先用免费的网页搜索";
            if (t.Provider == SearchProviders.Web) return "联网：免费的网页搜索（读取 Bing 的结果页，不需要密钥）";
            return $"联网：{SearchProviders.Label(t.Provider)}（{PrivacyGuard.HostOf(t.Url)}）";
        }

        /// <summary>「能力与安全 · 看图与联网」：现在走哪，和去「连接与花费」填的两个入口。</summary>
        private static FrameworkElement VisionSearchIndex(SettingsView v)
        {
            var h = v.Host;
            var panel = new StackPanel();
            panel.Children.Add(Note(VisionNow(h) + "\n" + SearchNow(h), SettingsTheme.Faint));
            panel.Children.Add(Buttons(("填看图接口 ›", () => v.Open(P.Connection, "看图接口")), ("填搜索服务 ›", () => v.Open(P.Connection, "搜索服务"))));
            return panel;
        }

        /// <summary>看图接口：现在走哪、单独的密钥、连通测试（只问模型列表，不花钱）。</summary>
        private static FrameworkElement VisionLine(SettingsView v)
        {
            var h = v.Host;
            var panel = new StackPanel();
            panel.Children.Add(Note(VisionNow(h), SettingsTheme.Faint));
            var key = KeyFile(v, LolisChatPlugin.KeyFile("vision.key"), "看图密钥", "域名和对话线路相同时可不填，共用密钥",
                () => VisionConfig.BaseUrl(h.Settings.Vision.Value.Endpoint));
            panel.Children.Add(key.Root);
            var tip = SettingsTheme.Small("连通测试不产生费用。", SettingsTheme.Faint);
            var test = SettingsTheme.Button("连通测试");
            test.Click += async (_, __) => await Try(test, tip, "测试看图接口", async () =>
            {
                var vis = h.Settings.Vision.Value;
                string typed = key.ReadFor(VisionConfig.BaseUrl(vis.Endpoint));
                if (typed == null) return (false, KeyMoved);
                string own = LolisChatPlugin.VisionKey(VisionConfig.BaseUrl(vis.Endpoint), out string other);
                var route = SeeImageTool.Route(h.Config, vis, typed.Length > 0 ? typed : own, h.Models().Items);
                if (string.IsNullOrWhiteSpace(route.ApiKey))
                    return (false, VisionConfig.BaseUrl(vis.Endpoint).Length > 0 && !PrivacyGuard.SameHost(route.ApiBaseUrl, h.Config.ApiBaseUrl)
                        ? NoVisionKey(other) + "（看图地址和对话线路不是同一个域名）"
                        : "没有 API 密钥：先填对话线路或看图接口的密钥");
                tip.Text = $"测试中（{PrivacyGuard.HostOf(route.ChatEndpoint)} · {route.Model}）…";
                var (ok, text) = await ModelApi.CheckModelAsync(route.ApiBaseUrl, route.ApiKey, route.Model, CancellationToken.None);
                return (ok, text + (ok && typed.Length > 0 ? "。框里的密钥还没有保存，请点「保存」" : ""));
            });
            panel.Children.Add(new WrapPanel { Margin = new Thickness(0, 6, 0, 0), Children = { test } });
            panel.Children.Add(tip);
            return panel;
        }

        /// <summary>搜索服务：现在走哪、密钥、试搜一下（真搜一次：Tavily 这类按次数算额度）。</summary>
        private static FrameworkElement SearchLine(SettingsView v)
        {
            var h = v.Host;
            var panel = new StackPanel();
            panel.Children.Add(Note(SearchNow(h), SettingsTheme.Faint));
            var key = KeyFile(v, LolisChatPlugin.KeyFile("search.key"), "搜索密钥", "Tavily、博查、Brave 需填写，更换后要重填", () => SearchProviders.UrlOf(h.Settings.Search.Value));
            panel.Children.Add(key.Root);
            var tip = SettingsTheme.Small("测试搜索会消耗一次额度。", SettingsTheme.Faint);
            var test = SettingsTheme.Button("测试搜索");
            test.Click += async (_, __) => await Try(test, tip, "试搜", async () =>
            {
                var cfg = h.Settings.Search.Value;
                string typed = key.ReadFor(SearchProviders.UrlOf(cfg));
                if (typed == null) return (false, KeyMoved);
                var target = typed.Length == 0 ? h.SearchTarget() : SearchProviders.Target(cfg, typed);
                if (target.MissingAddress is string problem) return (false, problem);
                tip.Text = $"正在搜索（{(target.Provider == SearchProviders.Web ? "网页搜索" : SearchProviders.Label(target.Provider))}）…";
                using var http = new HttpClient(NetProxy.Handler()) { Timeout = TimeSpan.FromSeconds(25) };
                using var doc = JsonDocument.Parse("{\"query\":\"今天的天气预报\"}");
                string r = await new SearchWebTool(http, () => target).ExecuteAsync(doc.RootElement, CancellationToken.None);
                bool fellBack = target.Provider != SearchProviders.Web && r.StartsWith("（", StringComparison.Ordinal);
                bool ok = !fellBack && r.Contains("\n1. ");
                string first = Array.Find(r.Split('\n'), l => l.StartsWith("1. ", StringComparison.Ordinal));
                string head = fellBack ? r.Split('\n')[0] : ok ? "搜索成功，第一条：" + Txt.Brief(first?.Substring(3) ?? "", 60) : Txt.Brief(r.Replace('\n', ' '), 120);
                return (ok, head + (ok && typed.Length > 0 ? "。框里的密钥还没有保存，请点「保存」" : ""));
            });
            panel.Children.Add(new WrapPanel { Margin = new Thickness(0, 6, 0, 0), Children = { test } });
            panel.Children.Add(tip);
            return panel;
        }

        /// <summary>点一下按钮跑一件联网的事：跑的时候按钮变灰，结果写在下面那行小字里（成了灰绿、没成红）。</summary>
        private static async Task Try(Button button, TextBlock tip, string doing, Func<Task<(bool ok, string text)>> act)
        {
            button.IsEnabled = false;
            try
            {
                tip.Foreground = SettingsTheme.Faint;
                var (ok, text) = await act();
                Log.Write("设置页：" + doing + (ok ? "，通过" : "，失败"));
                tip.Foreground = ok ? SettingsTheme.Darken(SettingsTheme.GrayGreen, 0.8) : SettingsTheme.Bad;
                tip.Text = text;
            }
            catch (Exception ex)
            {
                string why = ex is HttpRequestException { StatusCode: not null } ? ex.Message : LineGuard.Reason(ex);
                Log.Write("设置页：" + doing + "，失败：" + Diagnosis.TurnFailure(ex));
                tip.Foreground = SettingsTheme.Bad;
                tip.Text = "没有成功：" + why;
            }
            finally { button.IsEnabled = true; }
        }
    }
}
