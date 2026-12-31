using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LolisChat.Core;
using LolisChat.Kernel;

namespace LolisChat.Features.Abilities
{
    /// <summary>工作台的一个项目：自己的工作目录 + 自己的一份工作记录。</summary>
    public sealed class WorkProject
    {
        public string Name { get; set; }
        public string Dir { get; set; }
        /// <summary>记录文件名（在数据目录下）。默认项目是 work_history.json，沿用原来的记录。</summary>
        public string History { get; set; }
    }

    /// <summary>work_projects.json：项目列表和当前选中的那个。</summary>
    public sealed class WorkProjects
    {
        public List<WorkProject> Items { get; set; } = new List<WorkProject>();
        public string Current { get; set; }

        public const string DefaultName = "默认";
        public const string DefaultHistory = "work_history.json";

        /// <summary>打开 work_projects.json（读写规矩见 <see cref="StateFile{T}"/>）：读出来补齐默认项目、对上当前项目。</summary>
        public static StateFile<WorkProjects> Open(string path) => new StateFile<WorkProjects>(path, JsonOptions.Data, Log.Write, Fix);

        private static void Fix(WorkProjects p)
        {
            p.Items ??= new List<WorkProject>();
            p.Items.RemoveAll(i => i == null || string.IsNullOrWhiteSpace(i.Name) || string.IsNullOrWhiteSpace(i.History));
            if (!p.Items.Any(i => i.History == DefaultHistory))
                p.Items.Insert(0, new WorkProject { Name = DefaultName, Dir = "", History = DefaultHistory });
            if (p.Find(p.Current) == null) p.Current = p.Items[0].Name;
        }

        public WorkProject Find(string name) => Items.FirstOrDefault(i => i.Name == name);
        public WorkProject CurrentProject => Find(Current) ?? Items[0];

        /// <summary>
        /// 当前项目的文件夹不在了（改名、移走、盘没插）就返回要告诉他的一句，好好的返回 null。
        /// 不在了要停下来说，不能悄悄换成默认目录：接着写的文件、跑的命令会落到别处。没设文件夹的项目用工作目录，不算不在。
        /// </summary>
        public string Missing(Func<string, bool> exists)
        {
            var p = CurrentProject;
            return string.IsNullOrWhiteSpace(p.Dir) || exists(p.Dir) ? null
                : $"找不到项目「{p.Name}」的文件夹：{p.Dir}。请在左边右键这个项目，选「换文件夹…」，或者换一个项目";
        }

        /// <summary>按文件夹加一个项目；名字重复就加序号。返回新项目。</summary>
        /// <param name="fileTaken">那个记录文件是不是已经在了：移除项目时记录文件留着，新项目不能接着用它的编号（不然会读到别人的对话）。</param>
        public WorkProject Add(string dir, Func<string, bool> fileTaken = null)
        {
            string baseName = Path.GetFileName((dir ?? "").TrimEnd('\\', '/'));
            if (string.IsNullOrWhiteSpace(baseName)) baseName = "项目";
            string name = baseName;
            for (int n = 2; Find(name) != null; n++) name = baseName + " " + n;
            int k = 1;
            while (Items.Any(i => i.History == $"work_projects\\p{k}.json") || (fileTaken?.Invoke($"work_projects\\p{k}.json") ?? false)) k++;
            var p = new WorkProject { Name = name, Dir = dir, History = $"work_projects\\p{k}.json" };
            Items.Add(p);
            return p;
        }

        public bool Rename(string from, string to)
        {
            to = (to ?? "").Trim();
            var p = Find(from);
            if (p == null || to.Length == 0 || Find(to) != null) return false;
            p.Name = to;
            if (Current == from) Current = to;
            return true;
        }

        /// <summary>从列表里拿掉（记录文件不删）。默认项目拿不掉。</summary>
        public bool Remove(string name)
        {
            var p = Find(name);
            if (p == null || p.History == DefaultHistory) return false;
            Items.Remove(p);
            if (Current == name) Current = Items[0].Name;
            return true;
        }
    }
}
