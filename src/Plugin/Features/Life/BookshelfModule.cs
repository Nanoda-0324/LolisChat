using System;
using System.IO;
using System.Threading;
using LolisChat.Core;
using VPet_Simulator.Core;
using LolisChat.Features.Life;
using LolisChat.Features.Senses;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 小书架：她开始一件「学习」类的活就翻一页；闲着（桌宠空闲、不在安静时段）满 3 小时也翻一页。
    /// 书架默认在工作区\书架（见 LolisChatPlugin.WorkspaceDir），第一次启动建好并放一份说明。开关在 settings.json 的 senses 节（bookshelf）。
    /// </summary>
    internal sealed class BookshelfModule : ILolisModule
    {
        public const double IdleHours = 3;
        private LolisChatPlugin _host;
        private Bookshelf _shelf;

        public string Name => "小书架";

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _shelf = new Bookshelf(LolisChatPlugin.DataFile("bookshelf.json"));
            string dir = Dir();
            try
            {
                Directory.CreateDirectory(dir);
                string readme = Path.Combine(dir, "书架说明.txt");
                if (!File.Exists(readme))
                    File.WriteAllText(readme, "这是" + Who.Name + "的小书架。\r\n往这个文件夹里放 .txt 或 .md（短文、诗、冷知识卡片都行，UTF-8 编码），按空行分段，一段算一页。\r\n她开始学习、或者闲了几个小时，就会翻一页，翻到的内容会写进她那一刻的实况里。\r\n这份说明本身不会被读。注意：翻到的内容会随对话发给模型接口。\r\n", new System.Text.UTF8Encoding(false));
            }
            catch (Exception ex) { Log.Write("书架文件夹建不了：" + ex.Message); }

            host.State.AddOneShot(() => Cfg.Enabled ? _shelf.Fragment(_host.Now) : null, raw: true);   // 书页是原文，不换称呼
            host.StatusPills.Add(() =>
            {
                var n = _shelf.Now;
                if (!Cfg.Enabled || string.IsNullOrEmpty(n.File) || (_host.Now - n.TurnedAt).TotalHours > 12) return null;
                string book = Path.GetFileNameWithoutExtension(n.File);
                return new StatusPill { Kind = "book", Text = $"《{Txt.Brief(book, 10)}》", Tip = $"在读《{book}》第 {n.Page + 1} 页 · {n.TurnedAt:HH:mm} 翻到这里" };
            });
            host.State.AddSideOnly(() => Cfg.Enabled ? _shelf.Peek(_host.Now) : null, raw: true);
            host.Pet.WorkStarted += w => { if (w != null && w.Type == GraphHelper.Work.WorkType.Study && Cfg.Enabled) TurnPage("开始学习"); };
            // 书架状态里存的是文件名：拼上书架目录再查（不然查的是进程的当前目录，研究选题就找不到正在读的书）
            host.CurrentBook = () =>
            {
                var now = _shelf.Now;
                if (!Cfg.Enabled || now.File == null) return (null, -1);
                string full = Path.Combine(Dir(), now.File);
                return File.Exists(full) ? (full, now.Page) : (null, -1);
            };
            var k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，小书架不启动");
            k.Heartbeat.Every("小书架", TimeSpan.FromMinutes(30), _ => IdleTick(k.World.Current), TimeSpan.FromMinutes(5));
            k.Console.Register("翻书", "翻书：马上翻一页（不看开关以外的条件）", _ => Cfg.Enabled ? TurnPage("调试") ?? "书架上没有能读的" : "小书架在设置里关着");
            Log.Write($"小书架就绪：{dir}（{Bookshelf.Books(dir).Count} 本）");
        }

        private BookshelfConfig Cfg => _host.Settings.Bookshelf.Value;

        private string Dir()
        {
            string d = Cfg.Dir;
            return string.IsNullOrWhiteSpace(d) ? Path.Combine(LolisChatPlugin.WorkspaceDir(), "书架") : Environment.ExpandEnvironmentVariables(d.Trim());
        }

        /// <summary>闲着（她没在干活睡觉、不在安静时段）满 3 小时翻一页。</summary>
        private void IdleTick(LolisChat.Kernel.World.WorldSnapshot w)
        {
            try
            {
                if (!Cfg.Enabled || !_shelf.DueIdle(_host.Now, IdleHours) || w.QuietHours) return;
                if (w.Activity != LolisChat.Kernel.World.PetActivity.Idle) return;
                TurnPage("闲着");
            }
            catch (Exception ex) { Log.Write("书架：闲时翻页失败 " + ex.Message); }
        }

        private const string ReadNote = "读书 · ";

        /// <summary>从事件簿的「读书 · 《小王子》第 3 页」里认出书名；不是这一种返回 null。</summary>
        internal static string TitleIn(string note)
        {
            int end = (note ?? "").LastIndexOf("》第 ", StringComparison.Ordinal);
            return end > 0 && note.StartsWith(ReadNote + "《", StringComparison.Ordinal) ? note.Substring(ReadNote.Length + 1, end - ReadNote.Length - 1) : null;
        }

        /// <summary>翻一页，返回翻到哪（没书返回 null）。</summary>
        private string TurnPage(string why)
        {
            string page = _shelf.Turn(Dir(), _host.Now);
            if (page == null) return null;
            string book = Path.GetFileNameWithoutExtension(_shelf.Now.File);
            string at = $"《{book}》第 {_shelf.Now.Page + 1} 页";
            Log.Write($"小书架：{why}，翻到{at}");
            _host.Note("life", ReadNote + at);
            return "翻到" + at;
        }

        public void Dispose() { }
    }
}
