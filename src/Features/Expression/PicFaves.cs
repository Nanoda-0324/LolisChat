#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace LolisChat.Features.Expression
{
    /// <summary>state\picfaves.json：输入栏的表情里他收藏的，摆在最前头。记的是图在哪（<see cref="ChatPic.Photo"/>），改了名字也还认得。</summary>
    public sealed class PicFaves
    {
        /// <summary>按摆的先后。</summary>
        public List<string> Photos { get; set; } = new List<string>();

        public bool Has(ChatPic pic) => Photos.Contains(pic.Photo, StringComparer.OrdinalIgnoreCase);

        /// <summary>收藏这张，摆到最前；收藏过的挪到最前。</summary>
        public void Front(ChatPic pic)
        {
            Drop(pic);
            Photos.Insert(0, pic.Photo);
        }

        public void Drop(ChatPic pic) => Photos.RemoveAll(p => p.Equals(pic.Photo, StringComparison.OrdinalIgnoreCase));

        /// <summary>现在能摆的收藏，按先后。锁上了、相册包停用了的先不摆，记录留着。</summary>
        public List<ChatPic> Among(IEnumerable<ChatPic> pics)
        {
            var by = pics.GroupBy(p => p.Photo, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            return Photos.Where(by.ContainsKey).Select(p => by[p]).ToList();
        }

        public static void Fix(PicFaves s) => s.Photos = (s.Photos ?? new List<string>()).Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
