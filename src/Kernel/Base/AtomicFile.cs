#nullable enable
using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace LolisChat.Kernel
{
    /// <summary>读一个数据文件的结果是哪一种（决定能不能放心覆盖它）。</summary>
    public enum ReadState
    {
        /// <summary>没有这个文件：按空的来，可以写。</summary>
        Missing,
        /// <summary>读好了。</summary>
        Ok,
        /// <summary>主文件坏了，用上一版 .bak 恢复了（坏的另存了一份，主文件已经写回好的）。</summary>
        FromBackup,
        /// <summary>坏了、也没有能用的备份：坏的另存了一份，按空的来，可以写。</summary>
        Damaged,
        /// <summary>暂时读不到（被别的程序占着、没权限），或者坏了但坏的那份没能另存：<b>不能覆盖</b>，过一会儿再读。</summary>
        Unavailable,
    }

    /// <summary>
    /// 读 JSON 的结果：值、是哪一种、出错原因。读不到、坏了时值是 null；
    /// 只有一种例外：坏的那份没能另存、但备份是好的，这时 State 是 Unavailable（先别写），值是备份里的。
    /// </summary>
    public sealed class ReadResult<T> where T : class
    {
        public T? Value { get; init; }
        public ReadState State { get; init; }
        public string? Error { get; init; }
        /// <summary>读到了真内容，或者确定没有 / 坏了：可以放心写。暂时读不到时为 false。</summary>
        public bool CanOverwrite => State != ReadState.Unavailable;
    }

    /// <summary>
    /// 自己的数据文件怎么读写，全 mod 只有这一处：
    /// · 写：先写临时文件（自己新建的随机名字，旁边有同名的也不碰；落到盘上）再一步换过去，断电不留半截；可以把上一版留成 .bak；被占用时隔一会儿再试。
    ///   主文件知道是坏的时候（从备份读回来了、但没能写回去），下一次写不会把它留成 .bak：好的那份备份一直在。
    /// · 读：分清「没有 / 读好了 / 从备份恢复 / 坏了 / 暂时读不到」（<see cref="ReadJson{T}"/>）。
    ///   <b>暂时读不到的文件不能当成空的再存回去</b>：那会把好好的原文件盖掉。调用方看 <see cref="ReadResult{T}.CanOverwrite"/>。
    /// </summary>
    public static class AtomicFile
    {
        private static readonly Encoding Utf8 = new UTF8Encoding(false);
        private static readonly ConcurrentDictionary<string, object> Locks = new ConcurrentDictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        /// <summary>主文件此刻在盘上是坏的（读出来是坏的、还没写回好的）：下一次写别把它留成 .bak。写成功、读好了就去掉。</summary>
        private static readonly ConcurrentDictionary<string, byte[]> BadMain = new ConcurrentDictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        internal static bool PendingRecovery(string path) => BadMain.ContainsKey(Key(path));

        /// <summary>内容读不懂时隔多久再读一次才下结论（别的程序可能正写到一半）。</summary>
        internal static readonly TimeSpan SecondLook = TimeSpan.FromMilliseconds(60);

        /// <summary>这个文件的锁：读改写要一口气做完的（比如只改其中几个键），在外面先拿住它。同一个文件不管路径怎么写都是同一把。</summary>
        public static object LockOf(string path) => Locks.GetOrAdd(Key(path), _ => new object());

        private static string Key(string path) => Path.GetFullPath(path);

        /// <summary>写整个文本。keepBackup：把上一版留成 .bak（记忆、历史、密钥这种丢不起的用）。写不进去抛异常。</summary>
        public static void Write(string path, string text, bool keepBackup = false)
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            lock (LockOf(path))
            {
                BadMain.TryGetValue(Key(path), out var damaged);
                bool backup = keepBackup && damaged == null;
                Retry(() => Swap(path, Utf8.GetBytes(text ?? ""), tmp =>
                {
                    // 只替换当初判坏的那一版。临时文件已落盘，在换名之前最后检查一次。
                    if (damaged != null)
                    {
                        // 用户已移走坏档时只允许新建。检查后万一又出现文件，也不能覆盖它。
                        if (!File.Exists(path)) { File.Move(tmp, path); return; }
                        using var check = StableRead(path);
                        if (!SHA256.HashData(check).AsSpan().SequenceEqual(damaged))
                            throw new IOException("原文件已更新，请重新读取后再保存");
                    }
                    if (backup && File.Exists(path)) Swap(path + ".bak", Bytes(path), bak => File.Move(bak, path + ".bak", true));
                    File.Move(tmp, path, true);
                }));
                BadMain.TryRemove(Key(path), out _);
            }
        }

        /// <summary>
        /// 在 path 旁边新建一个临时文件写好（落到盘上），交给 swap 换过去；没换成就把它删掉。
        /// 名字是随机的、只认自己新建的那个：别人恰好叫 x.tmp 的文件，写成、写不成都不会被盖掉或删掉。
        /// </summary>
        public static void Swap(string path, byte[] bytes, Action<string> swap)
        {
            string tmp = $"{path}.{Guid.NewGuid().ToString("N").Substring(0, 12)}.tmp";
            WriteThrough(tmp, bytes);
            try { swap(tmp); }
            catch { try { File.Delete(tmp); } catch { } throw; }
        }

        /// <summary>新建一个文件，整个写进去，真的落到盘上才返回。已经有这个文件就报错；写到一半出错把自己这半截删掉。</summary>
        private static void WriteThrough(string path, byte[] bytes)
        {
            var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                using (fs) { fs.Write(bytes, 0, bytes.Length); fs.Flush(true); }
            }
            catch { try { File.Delete(path); } catch { } throw; }
        }

        /// <summary>写，不抛：成功返回 true；失败返回 false，error 是原因。</summary>
        public static bool TryWrite(string path, string text, bool keepBackup, out string? error)
        {
            try { Write(path, text, keepBackup); error = null; return true; }
            catch (Exception ex) { error = ex.Message; return false; }
        }

        /// <summary>读整个文本；不存在返回 null；被占用时重试几次，还不行抛 IOException。</summary>
        public static string? Read(string path)
        {
            if (!File.Exists(path)) return null;
            string? text = null;
            Retry(() =>
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sr = new StreamReader(fs, Utf8, detectEncodingFromByteOrderMarks: true);
                text = sr.ReadToEnd();
            });
            return text;
        }

        /// <summary>
        /// 读 JSON，分清五种情况（见 <see cref="ReadState"/>）。整份是 null（写坏了、被别的程序清了）也算坏的：
        /// 不然调用方当成空的，下次存盘把这份 null 当上一版留下，.bak 里的好数据就没了。
        /// 主文件坏了、有 .bak 就用 .bak，并把主文件马上写回好的那份。写不回去也不要紧：记着主文件是坏的，下次存盘不拿它当上一版。
        /// </summary>
        public static ReadResult<T> ReadJson<T>(string path, JsonSerializerOptions? options) where T : class =>
            ReadChecked(path, text => Parse<T>(text, options));

        /// <summary>同上，怎么算「读得懂」由 parse 说了算：读不懂抛 <see cref="JsonException"/>（比如档案列表不能是空的）。</summary>
        public static ReadResult<T> ReadChecked<T>(string path, Func<string, T> parse) where T : class
        {
            if (!File.Exists(path)) return new ReadResult<T> { State = ReadState.Missing };
            try { return Good(path, parse(Read(path) ?? "")); }
            catch (Exception ex) when (IsTransient(ex)) { return new ReadResult<T> { State = ReadState.Unavailable, Error = ex.Message }; }
            catch (JsonException) { /* 可能正赶上别的程序写到一半：下面拿住锁再读一次 */ }
            Thread.Sleep(SecondLook);
            lock (LockOf(path))
            {
                string error;
                try
                {
                    // 允许共享读取的写入者也可能只写了一半。拿不到稳定读句柄就留到下次。
                    using var fs = StableRead(path);
                    using var sr = new StreamReader(fs, Utf8, detectEncodingFromByteOrderMarks: true);
                    try { return Good(path, parse(sr.ReadToEnd())); }
                    catch (JsonException ex)
                    {
                        fs.Position = 0;
                        BadMain[Key(path)] = SHA256.HashData(fs);
                        error = ex.Message;
                    }
                }
                catch (IOException ex) { return new ReadResult<T> { State = ReadState.Unavailable, Error = ex.Message }; }
                catch (UnauthorizedAccessException ex) { return new ReadResult<T> { State = ReadState.Unavailable, Error = ex.Message }; }
                // Windows 下必须先关掉自己的读句柄，才能用备份换掉主文件。
                return Recover(path, parse, error);
            }
        }

        private static FileStream StableRead(string path) =>
            new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);

        private static ReadResult<T> Good<T>(string path, T value) where T : class
        {
            BadMain.TryRemove(Key(path), out _);
            return new ReadResult<T> { Value = value, State = ReadState.Ok };
        }

        /// <summary>主文件确实坏了（锁里调）：先把坏的另存一份，再试备份。</summary>
        private static ReadResult<T> Recover<T>(string path, Func<string, T> parse, string error) where T : class
        {
            bool kept = TryKeepBad(path, out _, out string? keepError);
            string bak = path + ".bak";
            T? value = null;
            string good = "";
            if (File.Exists(bak))
            {
                try { good = Read(bak) ?? ""; value = parse(good); }
                catch (Exception ex) when (IsTransient(ex)) { return new ReadResult<T> { State = ReadState.Unavailable, Error = "主文件已损坏，备份暂时无法读取：" + ex.Message }; }
                catch (JsonException) { kept &= TryKeepBad(bak, out _, out string? e); keepError ??= e; }
            }
            // 坏的没能另存（盘满了、没权限）：先不许覆盖，里面可能还有能救的
            if (!kept) return new ReadResult<T> { Value = value, State = ReadState.Unavailable, Error = $"已损坏（{error}），损坏的文件没能另存：{keepError}" };
            if (value == null) return new ReadResult<T> { State = ReadState.Damaged, Error = error };
            TryWrite(path, good, false, out _);   // 写不回去也不要紧：BadMain 还记着，下次存盘不会拿坏的盖掉这份 .bak
            return new ReadResult<T> { Value = value, State = ReadState.FromBackup, Error = error };
        }

        /// <summary>把坏文件另存成 .bad-修改时间。内容一样的只存一次；同一秒撞名、内容不一样的加 -2、-3。返回有没有留成底，isNew 是不是这次新存的。</summary>
        public static bool TryKeepBad(string path, out bool isNew, out string? error)
        {
            isNew = false;
            error = null;
            try
            {
                byte[] bytes = Bytes(path);
                string stem = path + ".bad-" + File.GetLastWriteTime(path).ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                string to = stem;
                for (int n = 2; File.Exists(to); n++)
                {
                    if (File.ReadAllBytes(to).AsSpan().SequenceEqual(bytes)) return true;
                    to = $"{stem}-{n}";
                }
                WriteThrough(to, bytes);
                return isNew = true;
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }

        /// <summary>整个读出来；别的程序开着它写也读得到（和 <see cref="Read"/> 一样）。</summary>
        private static byte[] Bytes(string path)
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var all = new MemoryStream();
            fs.CopyTo(all);
            return all.ToArray();
        }

        /// <summary>被占用、没权限这类过一会儿可能就好的错误（不是文件内容坏了）。</summary>
        public static bool IsTransient(Exception ex) => ex is UnauthorizedAccessException
            || (ex is IOException && ex is not FileNotFoundException && ex is not DirectoryNotFoundException);

        internal static T Parse<T>(string? text, JsonSerializerOptions? options) where T : class =>
            JsonSerializer.Deserialize<T>(text ?? "", options) ?? throw new JsonException("整份内容是 null");

        private static void Retry(Action act)
        {
            for (int i = 0; ; i++)
            {
                try { act(); return; }
                catch (Exception ex) when (i < 4 && IsTransient(ex)) { Thread.Sleep(30 << i); }
            }
        }
    }
}
