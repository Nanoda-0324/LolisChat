using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Kernel;
using VPet_Simulator.Windows.Interface;

namespace LolisChat.Plugin
{
    /// <summary>工作台的项目和目录。</summary>
    public partial class LolisChatPlugin
    {
        private StateFile<WorkProjects> _projects;
        private WorkGate _workGate;

        /// <summary>工作台动手前的那道门：该问的先弹窗问他。</summary>
        internal WorkGate WorkGate => _workGate ??= new WorkGate((act, q, ct) => WorkConsentWindow.AskAsync(MW.Dispatcher, act, q, WorkbenchDir(), ct));

        /// <summary>工作台的项目列表（work_projects.json）。重新读到文件时会换成新的对象：每次用都从这里取。</summary>
        internal WorkProjects Projects => _projects?.Value;

        /// <summary>工作台的目录（显示用）：当前项目的文件夹，没设文件夹的项目用 WorkDir()。文件夹不在了也照原样显示。</summary>
        internal string WorkbenchDir()
        {
            string d = Projects?.CurrentProject.Dir;
            return !string.IsNullOrWhiteSpace(d) ? d : WorkDir();
        }

        /// <summary>当前项目的文件夹不在了：要告诉他的一句；好好的是 null。</summary>
        internal string ProjectMissing() => Projects?.Missing(Directory.Exists);

        /// <summary>工作台的工具用的目录：文件夹不在了就抛出来（工具把这句话当结果交给她），不换成别的目录接着干。</summary>
        private string WorkbenchRoot() =>
            ProjectMissing() is string why ? throw new DirectoryNotFoundException(why) : WorkbenchDir();

        /// <summary>存项目列表；没存上返回 false（调用方把界面改回去、说一声）。</summary>
        internal bool SaveProjects() => ProjectsReady() && _projects.Save();

        /// <summary>
        /// 项目列表真读到了没有。启动时暂时读不到（被别的程序占着）：先只有默认项目、不存盘（存了就把项目列表盖掉了），
        /// 工作台用的是默认项目的记录。这里再读一次；读到了就把「当前项目」对回正在用的那份记录，两边不会一个指 A、一个指 B。
        /// </summary>
        private bool ProjectsReady()
        {
            if (_projects.Ready) return true;
            if (!_projects.TryReload()) return false;
            var inUse = Projects.Items.FirstOrDefault(i => string.Equals(DataFile(i.History), WorkHistory.Path, StringComparison.OrdinalIgnoreCase));
            if (inUse != null) Projects.Current = inUse.Name;
            return true;
        }

        private volatile bool _workSending;

        /// <summary>工作台在忙：按下发送就算，不等后台那一轮真的开跑（中间切了项目，这件活就跑到别的项目里去了）。</summary>
        internal bool WorkBusy => _workSending || WorkAgent.Busy;

        /// <summary>工作台按下了发送 / 这一轮收尾了。</summary>
        internal void WorkSending(bool on) => _workSending = on;

        /// <summary>打开一个工作台项目：切过去、开编辑器（顺序见 <see cref="ProjectOpening"/>）。任意线程可调。act 见 <see cref="ProjectOpener"/>。</summary>
        internal ProjectOpened OpenProject(WorkProject p, Func<Action, bool> act = null) => ProjectOpening.Run(p, Projects.Current, new ProjectOpener(this, act));

        /// <summary>
        /// 切到另一个项目：换记录文件、换目录。正在干活时不切。
        /// 先换记录（当前的存不上就不换），换成了才改「当前项目」：两边不会一个指 A、一个指 B。
        /// </summary>
        internal bool SwitchProject(string name)
        {
            if (WorkBusy) return false;
            if (!ProjectsReady()) { Log.Write($"工作台：项目列表暂时读不到，先不切到「{name}」"); return false; }
            var p = Projects.Find(name);
            if (p == null) return false;
            if (Projects.Current == name) return true;
            try { WorkHistory.SwitchTo(DataFile(p.History)); }
            catch (Exception ex) { Log.Write($"工作台：没切到「{name}」（当前项目的记录存不上）：{ex.Message}"); return false; }
            Projects.Current = name;
            SaveProjects();
            WorkGate.Consent.End();   // 从聊天带来的那件活到此为止
            Log.Write($"工作台：切到项目「{name}」（{WorkbenchDir()}，记录 {WorkHistory.Messages.Count} 条）");
            return true;
        }

        internal string WorkDir()
        {
            string wd = Config?.WorkingDirectory;
            return !string.IsNullOrWhiteSpace(wd) && Directory.Exists(wd)
                ? wd : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        }
    }
}
