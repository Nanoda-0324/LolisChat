#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace LolisChat.Features.Abilities
{
    /// <summary>一个文件此刻的样子（在不在、内容的指纹）。给他看过、点了允许以后，动手前再拍一张比一比：不一样就不写。</summary>
    internal sealed class FileShot
    {
        private readonly byte[]? _hash;
        private FileShot(byte[]? hash) { _hash = hash; }
        public bool Exists => _hash != null;

        public static FileShot Take(string path)
        {
            if (!File.Exists(path)) return new FileShot(null);
            using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return new FileShot(SHA256.HashData(s));
        }

        public static FileShot Of(byte[] bytes) => new FileShot(SHA256.HashData(bytes));

        public bool Same(FileShot other) => _hash == null ? other._hash == null : other._hash != null && _hash.SequenceEqual(other._hash);
    }
}
