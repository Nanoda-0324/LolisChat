#nullable enable
using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;

namespace LolisChat.Kernel
{
    /// <summary>错位文件的来源标记，和合并后的数据一起原子保存。</summary>
    public interface IMigrationReceipt
    {
        string? ImportedSource { get; set; }
    }

    /// <summary>
    /// 一个模块自己的小状态文件（上次哪天做的、做到第几个、一份缓存）。读写都走 <see cref="AtomicFile"/>，并记住读的时候是哪一种：
    /// · 没有、坏了：从 new T() 开始（坏的那份 AtomicFile 已经另存了），可以存。
    /// · 暂时读不到（被别的程序占着、没权限）：先拿 new T() 顶着，<see cref="Ready"/> 为 false，<see cref="Save"/> 不写——
    ///   写了就把好好的原文件盖掉了。Save 会顺手再读一次，读到了就换成文件里的那份（这期间在空底子上做的改动作废）。
    /// 有定时检查的模块，检查开头调 <see cref="TryReload"/>：读不到就先别做事，免得拿空的状态做判断（比如以为今天还没做梦）。
    /// 不加锁：线程由调用方管，和它自己的其他字段一样。
    /// <code>
    /// _state = new StateFile&lt;DreamState&gt;(_k.Layout.State("dream.json"), JsonOptions.Data, Log.Write);
    /// ...
    /// _state.Value.LastDay = today; _state.Save();
    /// </code>
    /// </summary>
    public sealed class StateFile<T> where T : class, new()
    {
        private readonly JsonSerializerOptions? _options;
        private readonly Action<string>? _log;
        private readonly Action<T>? _fix;
        private readonly bool _keepBackup;

        /// <param name="path">null：只在内存里（测试用），Save 什么都不做。</param>
        /// <param name="options">读写同一种写法；换写法会读不出旧文件（属性名大小写）。</param>
        /// <param name="log">读坏了、暂时读不到、存不进去时记一句（前面带文件名）。</param>
        /// <param name="fix">读出来之后补齐（旧文件缺的列表、越界的值）；每次读都会调。</param>
        /// <param name="keepBackup">存的时候把上一版留成 .bak，坏了能恢复（丢了心疼的才开）。</param>
        public StateFile(string? path, JsonSerializerOptions? options = null, Action<string>? log = null, Action<T>? fix = null, bool keepBackup = false)
        {
            Path = path;
            _options = options;
            _log = log;
            _fix = fix;
            _keepBackup = keepBackup;
            Load();
        }

        public string? Path { get; }

        /// <summary>当前的状态。重新读到文件时会换成新的对象：别把它长期存在别处，每次用 Value 取。</summary>
        public T Value { get; private set; } = new T();

        /// <summary>上一次读的结果是哪一种。</summary>
        public ReadState State { get; private set; } = ReadState.Missing;

        /// <summary>读到了真内容，或者确定没有 / 坏了。文件在但暂时读不到时为 false：这时不存盘。</summary>
        public bool Ready => State != ReadState.Unavailable;

        /// <summary>上次没读到：再读一次。读到了（或者本来就好好的）返回 true。</summary>
        public bool TryReload()
        {
            if (Ready) return true;
            Load();
            if (Ready) Say("这次读到了");
            return Ready;
        }

        /// <summary>
        /// 存盘，成功返回 true。暂时读不到时不写，改成再读一次（读到了就换成文件里的，这次的改动作废），返回 false。
        /// 写不进去记一句、返回 false，不抛。
        /// </summary>
        public bool Save()
        {
            if (Path == null) return true;
            if (!Ready) { TryReload(); return false; }
            if (AtomicFile.TryWrite(Path, JsonSerializer.Serialize(Value, _options), _keepBackup, out var error)) return true;
            Say("存不进去：" + error);
            return false;
        }

        /// <summary>换成一份新的状态（清零、整份替换时用）；不存盘。</summary>
        public void Replace(T value) => Value = value ?? new T();

        private void Load()
        {
            if (Path == null) { State = ReadState.Missing; return; }
            bool wasUnavailable = State == ReadState.Unavailable;
            var r = AtomicFile.ReadJson<T>(Path, _options);
            State = r.State;
            var v = r.Value ?? new T();
            _fix?.Invoke(v);
            Value = v;
            switch (r.State)
            {
                case ReadState.Unavailable:
                    if (!wasUnavailable) Say("暂时读不到，先不存盘、过一会儿再读：" + r.Error);
                    break;
                case ReadState.Damaged: Say("坏了、备份也用不了（坏的另存了一份），从空的开始：" + r.Error); break;
                case ReadState.FromBackup: Say("坏了，改用上一版备份：" + r.Error); break;
            }
        }

        /// <summary>
        /// 一次性迁移：把写错位置或名字的旧状态文件合并进 targetPath，写成功后把旧文件改名成 .bak（不删、不覆盖已有备份）。
        /// 两个文件都可读时，以最后修改时间较新的一份作为 newer 传给 merge；时间相同时 strayPath 算 newer。
        /// 任一方暂时读不到，或 strayPath 损坏时不动文件、返回 false，留待下次启动重试；targetPath 损坏（已另存 .bad-*）时用 strayPath 恢复。
        /// 完成合并并改名留底返回 true。
        /// </summary>
        public static bool MergeStrayFile(string strayPath, string targetPath, JsonSerializerOptions? options,
            Func<T, T, T> merge, Action<string>? log = null, Action<T>? fix = null)
        {
            if (string.IsNullOrWhiteSpace(strayPath) || string.IsNullOrWhiteSpace(targetPath)) return false;
            if (!File.Exists(strayPath)) return false;
            if (string.Equals(System.IO.Path.GetFullPath(strayPath), System.IO.Path.GetFullPath(targetPath), StringComparison.OrdinalIgnoreCase)) return false;

            string strayName = System.IO.Path.GetFileName(strayPath);
            string targetName = System.IO.Path.GetFileName(targetPath);

            // 在 ReadJson 之前先记修改时间：若文件损坏并从 .bak 恢复，ReadJson 会把 .bak 写回原文件，刷新原文件修改时间
            DateTime strayTime = File.GetLastWriteTimeUtc(strayPath);
            string strayBak = strayPath + ".bak";
            DateTime? strayBakTime = File.Exists(strayBak) ? File.GetLastWriteTimeUtc(strayBak) : (DateTime?)null;
            DateTime? targetTime = File.Exists(targetPath) ? File.GetLastWriteTimeUtc(targetPath) : (DateTime?)null;
            string targetBak = targetPath + ".bak";
            DateTime? targetBakTime = File.Exists(targetBak) ? File.GetLastWriteTimeUtc(targetBak) : (DateTime?)null;

            var stray = AtomicFile.ReadJson<T>(strayPath, options);
            if (stray.State == ReadState.Missing) return false;
            if (stray.State == ReadState.Unavailable) { log?.Invoke($"{strayName} 暂时读不到，先不合并，下次启动再试：{stray.Error}"); return false; }
            if (stray.State == ReadState.Damaged) { log?.Invoke($"{strayName} 坏了，不合并（原文件留着，备份见 .bad-*）：{stray.Error}"); return false; }
            T strayVal = stray.Value ?? new T();
            fix?.Invoke(strayVal);

            var target = AtomicFile.ReadJson<T>(targetPath, options);
            if (target.State == ReadState.Unavailable) { log?.Invoke($"{targetName} 暂时读不到，先不合并，下次启动再试：{target.Error}"); return false; }

            // 写目标和改名不能跨文件原子提交。重启时若内容已入账，只补改名。
            string source = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                JsonSerializer.SerializeToUtf8Bytes(strayVal, options)));
            bool imported = target.Value is IMigrationReceipt receipt && receipt.ImportedSource == source;
            if (imported && target.State == ReadState.Ok)
                return ArchiveStray(strayPath, targetName, strayTime, log);

            T merged;
            if (target.State == ReadState.Missing)
            {
                merged = strayVal;
            }
            else if (target.State == ReadState.Damaged)
            {
                log?.Invoke($"{targetName} 坏了（已另存 .bad-*），改用 {strayName} 恢复");
                merged = strayVal;
            }
            else
            {
                T targetVal = target.Value ?? new T();
                fix?.Invoke(targetVal);
                DateTime effectiveStrayTime = stray.State == ReadState.FromBackup && strayBakTime.HasValue ? strayBakTime.Value : strayTime;
                DateTime effectiveTargetTime = target.State == ReadState.FromBackup && targetBakTime.HasValue ? targetBakTime.Value : (targetTime ?? DateTime.MinValue);
                bool strayNewer = effectiveStrayTime >= effectiveTargetTime;
                merged = imported ? targetVal : strayNewer ? merge(strayVal, targetVal) : merge(targetVal, strayVal);
            }
            fix?.Invoke(merged);
            if (merged is IMigrationReceipt mark) mark.ImportedSource = source;

            if (!AtomicFile.TryWrite(targetPath, JsonSerializer.Serialize(merged, options), true, out var error))
            {
                log?.Invoke($"{strayName} 合并后写不进 {targetName}，下次启动再试：{error}");
                return false;
            }

            return ArchiveStray(strayPath, targetName, strayTime, log);
        }

        private static bool ArchiveStray(string strayPath, string targetName, DateTime strayTime, Action<string>? log)
        {
            string strayName = System.IO.Path.GetFileName(strayPath);
            string bak = strayPath + ".bak";
            if (File.Exists(bak))
            {
                string stem = strayPath + ".bak-" + strayTime.ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                bak = stem;
                for (int i = 2; File.Exists(bak); i++) bak = $"{stem}-{i}";
            }
            try
            {
                for (int i = 0; ; i++)
                {
                    try { File.Move(strayPath, bak, overwrite: false); break; }
                    catch (Exception ex) when (i < 4 && AtomicFile.IsTransient(ex) && !File.Exists(bak)) { Thread.Sleep(30 << i); }
                }
            }
            catch (Exception ex)
            {
                log?.Invoke($"{strayName} 已合并到 {targetName}，但改名留底失败（下次启动重试留底）：{ex.Message}");
                return false;
            }
            log?.Invoke($"{strayName} 已合并到 {targetName}（留底 {System.IO.Path.GetFileName(bak)}）");
            return true;
        }

        private void Say(string message) => _log?.Invoke(System.IO.Path.GetFileName(Path) + " " + message);
    }
}
