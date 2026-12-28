#nullable enable
using System;
using System.IO;
using System.Text.Json;
using LolisChat.Core;

namespace LolisChat.Features.Expression
{
    /// <summary>
    /// 举牌子时，牌面在画面上的哪一块（占整张图的比例，左上角算起）。写在动作包的 pet\showcard.json 里：
    /// {"left":0.35,"top":0.52,"width":0.3,"height":0.22}。没有这个文件、写得不对，就不举牌子。
    /// 低落时那套的牌子画得不一样大，就再写一份 "low":{…}；不写就两套共用。
    /// </summary>
    public sealed record ShowBoard(double Left, double Top, double Width, double Height)
    {
        public const string FileName = "showcard.json";

        /// <summary>低落时的牌面在哪；没写是 null。</summary>
        public ShowBoard? Low { get; init; }

        public ShowBoard For(bool low) => low && Low is { Valid: true } own ? own : this;

        public bool Valid => Left >= 0 && Top >= 0 && Width > 0.02 && Height > 0.02 && Left + Width <= 1 && Top + Height <= 1;

        public static ShowBoard? Read(string path)
        {
            // 这是动作包的文件。只读当前版本，不留坏档、不替别的包恢复备份。
            if (!File.Exists(path)) return null;
            try
            {
                var board = JsonFile.ReadExternal<ShowBoard>(path);
                return board is { Valid: true } ? board : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
        }

        /// <summary>牌面上写的字：书名、标题取前面一截，两行，一行四个字。</summary>
        public static string Words(string? title)
        {
            string t = (title ?? "").Trim().Trim('《', '》', '「', '」');
            return t.Length <= 4 ? t : t.Substring(0, 4) + "\n" + (t.Length <= 8 ? t.Substring(4) : t.Substring(4, 3) + "…");
        }
    }
}
