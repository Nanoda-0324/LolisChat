using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using LolisChat.Core;
using LolisChat.Kernel.Settings;

namespace LolisChat.Plugin
{
    /// <summary>主面板的调试部分：渲染成图、自检。</summary>
    internal sealed partial class MainPanel
    {
        /// <summary>
        /// 调试：屏幕外开一个主面板，把每一栏渲染成 PNG（panel_栏.png 是窗口里看到的，panel_栏_full.png 是整页）；
        /// settingsToo = 设置的每一页也渲染（settings\pageNN.png 一屏、_full 整页细调收着、_tune 细调全展开）。
        /// 实验室这一趟是打开的，渲染完恢复原样。
        /// </summary>
        public static async Task RenderAll(LolisChatPlugin host, string dir, bool panelTabs = true, bool settingsToo = true)
        {
            Directory.CreateDirectory(dir);
            bool lab = SettingsView.LabOpen;
            var w = new MainPanel(host, preview: true);
            try
            {
                w.Show();
                if (panelTabs)
                {
                    foreach (var (tab, file) in new[] { (Chat, "chat"), (Album, "album"), (Photos, "photos"), (Day, "day"), (Calendar, "calendar"), (Shop, "shop"), (Workbench, "workbench") })
                    {
                        w.Select(tab);
                        w.UpdateLayout();
                        await Task.Delay(tab is Album or Photos ? 1800 : 900);   // 缩略图在后台解码
                        UiPreview.Save(w, Path.Combine(dir, $"panel_{file}.png"));
                        var full = PageOf(w._stage.Content);
                        if (full != null) UiPreview.Save(full, Path.Combine(dir, $"panel_{file}_full.png"));
                        if (w._stage.Content is ShopView shop) await Turns(w, shop, dir, "panel");
                    }
                    // 样例心愿簿的回忆册（看纸条、贴纸、小约定都有时的排版）
                    var demo = new AlbumView(host, QuestBookParts.Demo());
                    w._stage.Content = demo;
                    demo.Shown();
                    w.UpdateLayout();
                    await Task.Delay(1500);
                    UiPreview.Save(demo.PageContent, Path.Combine(dir, "panel_album_demo_full.png"));
                    demo.Detach();
                }
                if (settingsToo)
                {
                    w.Select(Settings);
                    var view = (SettingsView)w.ViewOf(Settings);
                    string sdir = Path.Combine(dir, "settings");
                    Directory.CreateDirectory(sdir);
                    var pages = view.Layout.Pages.Where(p => p.Cards.Count > 0 || p.Name == SettingsPages.Overview).Select(p => p.Name).ToList();
                    for (int i = 0; i < pages.Count; i++)
                    {
                        foreach (bool expand in new[] { false, true })
                        {
                            view.ForPreview(lab: true, expandAll: expand);
                            view.Open(pages[i]);
                            w.UpdateLayout();
                            await Task.Delay(expand ? 500 : 900);
                            string name = $"page{i:00}";
                            if (!expand) UiPreview.Save(w, Path.Combine(sdir, name + ".png"));
                            UiPreview.Save(view.PageContent, Path.Combine(sdir, name + (expand ? "_tune.png" : "_full.png")));
                        }
                    }
                    File.WriteAllText(Path.Combine(sdir, "pages.txt"), string.Join(Environment.NewLine, pages.Select((p, i) => $"page{i:00} {p}")));
                    view.ForPreview(lab, false);
                }
                Log.Write("调试：主面板已渲染到 " + dir);
            }
            finally { w.Close(); }
        }

        /// <summary>小铺的另外两块。</summary>
        private static async Task Turns(MainPanel w, ShopView shop, string dir, string head)
        {
            foreach (var (page, name) in new[] { (ShopView.Mine, "mine"), (ShopView.Guide, "guide") })
            {
                shop.Turn(page);
                w.UpdateLayout();
                await Task.Delay(200);
                UiPreview.Save(w, Path.Combine(dir, $"{head}_shop_{name}.png"));
                UiPreview.Save(shop.PageContent, Path.Combine(dir, $"{head}_shop_{name}_full.png"));
            }
        }

        /// <summary>整页内容；聊天、工作台没有「整页」。</summary>
        private static FrameworkElement PageOf(object view) => view switch { AlbumView a => a.PageContent, PhotosView p => p.PageContent, DayView d => d.PageContent, CalendarView c => c.PageContent, ShopView s => s.PageContent, _ => null };

        /// <summary>
        /// 用编的样例（<see cref="PanelSample"/>）把聊天、回忆册、相册、她的一天、日历、小铺渲染成图，放进 dir：sample_chat.png、sample_album(_full).png……
        /// 不读他的任何聊天、记忆、画和事件，图可以直接放进 docs/images；样例的画和笔记写在 dir\样例数据 里。
        /// </summary>
        public static async Task RenderSamples(LolisChatPlugin host, string dir)
        {
            Directory.CreateDirectory(dir);
            var sample = PanelSample.Create(Path.Combine(dir, "样例数据"));
            var w = new MainPanel(host, preview: true);
            w.Dress(PanelDress.Plain);
            try
            {
                w.Show();
                foreach (var (tab, file, wait) in new[] { (Chat, "chat", 900), (Album, "album", 1800), (Photos, "photos", 1800), (Day, "day", 900), (Calendar, "calendar", 900), (Shop, "shop", 900) })
                {
                    w.Select(tab);   // 左边栏亮这一格
                    FrameworkElement view = tab switch
                    {
                        Chat => new ChatView(host, sample: sample),
                        Album => new AlbumView(host, null, sample),
                        Photos => new PhotosView(host, sample),
                        Calendar => new CalendarView(host, sample),
                        Shop => new ShopView(host, sample),
                        _ => new DayView(host, sample),
                    };
                    w._stage.Content = view;
                    ((IPanelTab)view).Shown();
                    w.UpdateLayout();
                    await Task.Delay(wait);
                    UiPreview.Save(w, Path.Combine(dir, $"sample_{file}.png"));
                    var full = PageOf(view);
                    if (full != null) UiPreview.Save(full, Path.Combine(dir, $"sample_{file}_full.png"));
                    if (view is ShopView shop) await Turns(w, shop, dir, "sample");
                    ((IPanelTab)view).Detach();
                }
                Log.Write("调试：样例已渲染到 " + dir);
            }
            finally { w.Close(); }
        }

        /// <summary>样例聊天，穿着现在这一身渲染成一张图（看皮肤、对话框用）。more：再隔 gap 毫秒接着画几张（看会动的皮肤），文件名后面加 _01、_02。</summary>
        public static async Task RenderChat(LolisChatPlugin host, string path, int more = 0, int gap = 0)
        {
            var w = new MainPanel(host, preview: true);
            try
            {
                w.Show();
                w.Select(Chat);
                var sample = PanelSample.Create(Path.Combine(Path.GetDirectoryName(path), "样例数据"));
                sample.ChatLook = host.Looks?.Worn(Features.Bond.LookKind.Chat);
                var view = new ChatView(host, sample: sample);
                w._stage.Content = view;
                view.Shown();
                w.UpdateLayout();
                await Task.Delay(500);
                UiPreview.Save(w, path);
                for (int i = 1; i <= more; i++)
                {
                    await Task.Delay(gap);
                    UiPreview.Save(w, Path.ChangeExtension(path, null) + $"_{i:00}.png");
                }
                view.Detach();
            }
            finally { w.Close(); }
        }

        /// <summary>
        /// 调试：屏幕外开一个主面板，每一栏都搭一遍；设置的每页（细调全展开、实验室打开）搭一遍，跳到「连接与花费 · 用量」看滚没滚过去；
        /// 再改一项（表现 · 气泡停留 +1 秒）、撤销，核对 settings.json 里真的变了、又原样变回来。不动别的设置。
        /// </summary>
        public static async Task<string> SelfTest(LolisChatPlugin host)
        {
            bool lab = SettingsView.LabOpen;
            var w = new MainPanel(host, preview: true);
            var lines = new List<string>();
            try
            {
                w.Show();
                foreach (var (tab, _) in Tabs)
                {
                    w.Select(tab);
                    w.UpdateLayout();
                    await Task.Delay(200);
                }
                bool chatOk = w._views[Chat] is ChatView;
                var album = w._views[Album] as AlbumView;
                var day = w._views[Day] as DayView;
                lines.Add($"{Tabs.Length} 栏都搭出来了：聊天 {(chatOk ? "对" : "出错")}，回忆册 {album?.ItemCount.ToString() ?? "出错"} 件，相册 {(w._views[Photos] as PhotosView)?.ItemCount.ToString() ?? "出错"} 张，她的一天今天 {day?.ItemCount.ToString() ?? "出错"} 件，工作台 {(w._views[Workbench] is WorkbenchView ? "对" : "出错")}");

                var v = (SettingsView)w._views[Settings];
                v.ForPreview(lab: true, expandAll: true);
                int pages = 0;
                foreach (var p in v.Layout.Pages.Where(p => p.Cards.Count > 0))
                {
                    v.Open(p.Name);
                    w.UpdateLayout();
                    await Task.Delay(150);
                    pages++;
                }
                lines.Add($"设置 {pages} 页都搭出来了，手搭的内容出错 {v.BlockErrors} 块" + (v.BlockErrors > 0 ? "（看日志）" : ""));
                v.ForPreview(lab: true, expandAll: false);
                v.Open(SettingsPages.Connection, "用量");
                w.UpdateLayout();
                await Task.Delay(400);
                lines.Add($"跳到「连接与花费 · 用量」：滚到 {v.ScrollOffset:0}" + (v.ScrollOffset > 0 ? "，对" : "，没滚动，不对"));

                var store = host.Settings.Store;
                string Raw() => store.ReadSection("expression").FirstOrDefault(kv => string.Equals(kv.Key, "holdSeconds", StringComparison.OrdinalIgnoreCase)).Value?.ToJsonString() ?? "（没写）";
                double before = host.Settings.Bubble.Value.HoldSeconds;
                string raw0 = Raw();
                v.Set("expression", "holdSeconds", before + 1);
                double changed = host.Settings.Bubble.Value.HoldSeconds;
                v.UndoLast();
                double back = host.Settings.Bubble.Value.HoldSeconds;
                string raw1 = Raw();
                bool ok = changed == before + 1 && back == before && raw0 == raw1;
                lines.Add($"改一项再撤销：气泡停留 {before} → {changed} → {back}，文件里 {raw0} → {raw1}：" + (ok ? "对" : "不对"));
                v.ForPreview(lab, false);
                return string.Join(Environment.NewLine, lines);
            }
            finally { w.Close(); }
        }
    }
}
