#nullable enable
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Abilities;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 打开项目时动手的几下（顺序在 <see cref="ProjectOpening"/>）：切工作台在 UI 线程上做，编辑器直接启动，打不开就让资源管理器开文件夹。
    /// </summary>
    internal sealed class ProjectOpener : IProjectHands
    {
        private readonly LolisChatPlugin _host;
        private readonly Func<Action, bool> _act;

        /// <param name="act">动手的那一下经过它，返回做没做：小助手带来的要核对开关还开着；不给就直接做。</param>
        public ProjectOpener(LolisChatPlugin host, Func<Action, bool>? act = null)
        {
            _host = host;
            _act = act ?? (a => { a(); return true; });
        }

        public bool FolderExists(string dir) => Directory.Exists(dir);

        public string? Switch(string name, string dir) => _host.MW.Dispatcher.Invoke(() =>
        {
            if (_host.WorkBusy) return "工作台正在做任务，请等它做完再切换";
            if (WorkbenchView.HasDraft) return "工作台的输入框里有没发送的内容，请先发送或删除，再切换";
            if (ProjectOpening.Folder(_host.Projects.Find(name)) != dir) return "这个项目刚改过，请再打开一次";
            bool ok = false;
            if (!_act(() => ok = WorkbenchView.Switch(_host, name))) return Closed;
            return ok ? null : "当前项目的记录无法保存，或者项目列表无法读取，请过一会儿再试";
        });

        private const string Closed = "开关刚刚关闭";

        public OpenedFolder Open(string dir)
        {
            var (exe, why) = ProjectOpening.PickEditor(_host.Settings.Codemate.Value.Editor, VsCode, File.Exists);
            if (exe != null)
            {
                why = Start(Editor(exe, dir));
                if (why == null) return new OpenedFolder(Editor: true);
            }
            string? failed = Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = false });
            return new OpenedFolder(false, failed == null, why ?? failed);
        }

        private string? Start(ProcessStartInfo psi)
        {
            try { return _act(() => Process.Start(psi)?.Dispose()) ? null : Closed; }
            catch (Exception ex)
            {
                Log.Write("打开项目：启动不了 " + ex.Message);
                return "Windows 没能启动它";   // 系统的原话里带着程序和项目的路径，这句会进聊天，不能照抄
            }
        }

        /// <summary>编辑器是直接启动的：把 VPet 带着的 Steam 环境变量去掉，不然从编辑器里跑起来的东西会以为自己是 VPet。</summary>
        internal static ProcessStartInfo Editor(string exe, string dir)
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = dir };
            psi.ArgumentList.Add(dir);
            foreach (string key in psi.Environment.Keys.Where(k => k.StartsWith("Steam", StringComparison.OrdinalIgnoreCase)).ToList()) psi.Environment.Remove(key);
            return psi;
        }

        private static string[] VsCode => new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        }.Where(d => d.Length > 0).Select(d => Path.Combine(d, "Microsoft VS Code", "Code.exe")).ToArray();
    }
}
