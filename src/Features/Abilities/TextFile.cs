using System;
using System.IO;
using System.Linq;
using System.Text;
using LolisChat.Core;

namespace LolisChat.Features.Abilities
{
    /// <summary>
    /// 读写他的文本文件，保住原来的编码：UTF-8（带不带 BOM）、UTF-16、GBK（中文 Windows 上的老 .bat / .txt / .ini 多是它）。
    /// 认不出的（二进制、混着几种编码）不改：按猜的编码写回去，别处的字就全毁了。
    /// </summary>
    public sealed class TextFile
    {
        static TextFile() { try { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); } catch { } }

        public string Text { get; private set; }
        /// <summary>UTF-8 / UTF-8 BOM / UTF-16 / GBK；认不出为 null（这时 Text 是按 UTF-8 硬读的，只能看不能写回）。</summary>
        public string Name { get; private set; }
        private Encoding _enc;
        private byte[] _bom = Array.Empty<byte>();

        public static TextFile Decode(byte[] b)
        {
            bool Head(params byte[] h) => b.Length >= h.Length && b.AsSpan(0, h.Length).SequenceEqual(h);
            if (Head(0xEF, 0xBB, 0xBF)) return Try(b, new UTF8Encoding(false, true), "UTF-8 BOM", 3) ?? Loose(b);
            // UTF-32LE 的前两个字节和 UTF-16LE 一样。按短标记写回会破坏后续字符。
            if (Head(0xFF, 0xFE, 0, 0) || Head(0, 0, 0xFE, 0xFF)) return Loose(b);
            if (Head(0xFF, 0xFE)) return Try(b, new UnicodeEncoding(false, false, true), "UTF-16", 2) ?? Loose(b);
            if (Head(0xFE, 0xFF)) return Try(b, new UnicodeEncoding(true, false, true), "UTF-16", 2) ?? Loose(b);
            if (Array.IndexOf(b, (byte)0) >= 0) return Loose(b);
            return Try(b, new UTF8Encoding(false, true), "UTF-8", 0) ?? Try(b, Gbk(), "GBK", 0) ?? Loose(b);
        }

        private static Encoding Gbk()
        {
            try { return Encoding.GetEncoding(936, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback); } catch { return null; }
        }

        /// <summary>解得开、再编回去一字节不差，才算认出来了。</summary>
        private static TextFile Try(byte[] b, Encoding enc, string name, int skip)
        {
            if (enc == null) return null;
            try
            {
                string s = enc.GetString(b, skip, b.Length - skip);
                if (!enc.GetBytes(s).AsSpan().SequenceEqual(b.AsSpan(skip))) return null;
                return new TextFile { Text = s, Name = name, _enc = enc, _bom = b.Take(skip).ToArray() };
            }
            catch (ArgumentException) { return null; }
        }

        private static TextFile Loose(byte[] b) => new TextFile { Text = Encoding.UTF8.GetString(b) };

        /// <summary>按原来的编码编回去；新内容里有这种编码存不下的字（GBK 里的 emoji）返回 null。</summary>
        public byte[] Encode(string text)
        {
            try { return _enc == null ? null : _bom.Concat(_enc.GetBytes(text)).ToArray(); }
            catch (EncoderFallbackException) { return null; }
        }

        /// <summary>先写临时文件再换过去；File.Replace 会保留原文件的权限和属性。</summary>
        public static void Save(string path, byte[] bytes) =>
            LolisChat.Kernel.AtomicFile.Swap(path, bytes, tmp => { if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path); });
    }
}
