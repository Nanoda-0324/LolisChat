using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LolisChat.Kernel;

namespace LolisChat.Core
{
    /// <summary>
    /// 密钥加密存放，用 Windows 自带的数据保护（DPAPI）：只有这台电脑上的这个 Windows 账户解得开，文件拿到别处没用。
    /// 文件里是「dpapi:…」，内存里一直是原文。没加密的（手填的、老文件）照样认，下次启动换成加密的。
    /// </summary>
    public static class Secret
    {
        public const string Mark = "dpapi:";
        private static bool _told;

        public static string Protect(string plain)
        {
            string s = (plain ?? "").Trim();
            if (s.Length == 0 || s.StartsWith(Mark)) return s;
            try
            {
                string enc = Mark + Convert.ToBase64String(Crypt(Encoding.UTF8.GetBytes(s), protect: true));
                return Reveal(enc) == s ? enc : s;   // 确认解得回来才用，免得把密钥弄丢
            }
            catch (Exception ex) { Log.Write("密钥加密不了，先按原文存：" + ex.Message); return s; }
        }

        /// <summary>还原；解不开（换了电脑或 Windows 账户）返回空串，等于没填。</summary>
        public static string Reveal(string stored)
        {
            string s = (stored ?? "").Trim();
            if (!s.StartsWith(Mark)) return s;
            try { return Encoding.UTF8.GetString(Crypt(Convert.FromBase64String(s.Substring(Mark.Length)), protect: false)); }
            catch (Exception ex)
            {
                if (!_told) Log.Write("有密钥解不开（换过电脑或 Windows 账户？），到设置里重填：" + ex.Message);
                _told = true;
                return "";
            }
        }

        /// <summary>有密钥解不开：换过电脑或 Windows 账户，要重填。</summary>
        public static bool AnyLocked => _told;

        /// <summary>读写 *.key 文件。</summary>
        /// <summary>这份密钥文件在，却在这台电脑上解不开。</summary>
        public static bool Locked(string path)
        {
            try { return File.Exists(path) && AtomicFile.Read(path) is var s && s.TrimStart().StartsWith(Mark) && Reveal(s).Length == 0; }
            catch { return false; }
        }
        public static string ReadFile(string path) => File.Exists(path) ? Reveal(AtomicFile.Read(path)) : "";
        public static void WriteFile(string path, string key) => AtomicFile.Write(path, Protect(key) + "\n");

        private static string ProtectJson(string text)
        {
            byte[] source = Encoding.UTF8.GetBytes(text);
            var reader = new Utf8JsonReader(source, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            using var output = new MemoryStream();
            int offset = 0;
            bool key = false;
            try
            {
                while (reader.Read())
                {
                    if (key && reader.TokenType == JsonTokenType.String)
                    {
                        string value = reader.GetString();
                        if (!string.IsNullOrWhiteSpace(value) && !value.TrimStart().StartsWith(Mark, StringComparison.Ordinal))
                        {
                            string encrypted = Protect(value);
                            if (encrypted.StartsWith(Mark, StringComparison.Ordinal))
                            {
                                output.Write(source, offset, (int)reader.TokenStartIndex - offset);
                                output.Write(JsonSerializer.SerializeToUtf8Bytes(encrypted, JsonOptions.Compact));
                                offset = (int)reader.BytesConsumed;
                            }
                        }
                    }
                    key = reader.TokenType == JsonTokenType.PropertyName && string.Equals(reader.GetString(), "ApiKey", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch (JsonException) { /* 旧坏档可能在末尾中断。只替换前面读完整的字符串，其余字节不动。 */ }
            if (offset == 0) return text;
            output.Write(source, offset, source.Length - offset);
            return Encoding.UTF8.GetString(output.ToArray());
        }

        /// <summary>
        /// 把数据目录里还是原文的密钥换成加密的：config.json、models.json（连同 .bak、before-xxx 这些旧备份）和 *.key。
        /// 按文字替换，别的内容和排版不动。返回改了哪些文件。
        /// </summary>
        public static List<string> ProtectFolder(string dir)
        {
            var done = new List<string>();
            foreach (string f in Directory.GetFiles(dir))
            {
                string name = Path.GetFileName(f);
                bool json = name.StartsWith("config.json") || name.StartsWith("models.json");
                if (name.EndsWith(".tmp") || !json && !name.EndsWith(".key")) continue;
                try
                {
                    string text = AtomicFile.Read(f);
                    string now = json ? ProtectJson(text)
                        : text.Trim().Length == 0 || text.TrimStart().StartsWith(Mark) ? text : Protect(text) + "\n";
                    if (now == text) continue;
                    AtomicFile.Write(f, now);
                    done.Add(name);
                }
                catch (Exception ex) { Log.Write($"{name} 里的密钥没换成加密的：{ex.Message}"); }
            }
            return done;
        }

        /// <summary>挂在 JSON 属性上：写出去加密，读进来还原。</summary>
        public sealed class Json : JsonConverter<string>
        {
            public override string Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => Reveal(reader.GetString());
            public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(Protect(value));
        }

        // ---------------- Windows 数据保护 ----------------

        [StructLayout(LayoutKind.Sequential)]
        private struct Blob { public int Size; public IntPtr Data; }

        private const int NoPrompt = 1;

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptProtectData(ref Blob input, string name, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
        [DllImport("crypt32.dll", SetLastError = true)]
        private static extern bool CryptUnprotectData(ref Blob input, IntPtr name, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr p);

        private static byte[] Crypt(byte[] data, bool protect)
        {
            var pin = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                var input = new Blob { Size = data.Length, Data = pin.AddrOfPinnedObject() };
                bool ok = protect
                    ? CryptProtectData(ref input, "LolisChat", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, NoPrompt, out Blob output)
                    : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, NoPrompt, out output);
                if (!ok) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                try
                {
                    var result = new byte[output.Size];
                    Marshal.Copy(output.Data, result, 0, output.Size);
                    return result;
                }
                finally { LocalFree(output.Data); }
            }
            finally { pin.Free(); }
        }
    }
}
