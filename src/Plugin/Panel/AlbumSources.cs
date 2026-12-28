using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LolisChat.Features.Bond;
using LolisChat.Features.Life;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 回忆册里的全部东西从哪来：画、研究笔记、游记、回顾（各自的文件夹），小纸条、贴纸、小约定（心愿簿）。
    /// 回忆册拿它画页面，回顾拿它数一个月做成了什么。传了样例就只读样例的文件夹。
    /// </summary>
    internal static class AlbumSources
    {
        public static List<AlbumItem> Gather(LolisChatPlugin host, PanelSample sample, QuestBook book)
        {
            var items = new List<AlbumItem>();
            var notes = sample != null ? OutputFolders.Just(sample.NotesDir) : LolisChatPlugin.Notes(host.Settings.Outputs.Value);
            items.AddRange(Album.Paintings(sample != null ? OutputFolders.Just(sample.PaintingsDir) : LolisChatPlugin.Paintings(host.Settings.Paint.Value)));
            items.AddRange(Album.ResearchNotes(notes));
            items.AddRange(Album.TravelNotes(notes.Sub(OutputFolders.Travel)));
            items.AddRange(Album.Recaps(notes.Sub(OutputFolders.Recaps)));
            if (book != null)
            {
                var (stickers, slips, _) = book.Snapshot(host.Now);
                items.AddRange(slips.Select(n => new AlbumItem { At = n.At, Kind = AlbumKind.Note, Title = "小纸条", Text = n.Text }));
                items.AddRange(stickers.Select(s => new AlbumItem { At = s.At, Kind = AlbumKind.Sticker, Title = s.Title, Text = s.Comment }));
                items.AddRange(book.UnlockList().Select(u => new AlbumItem { At = u.When, Kind = AlbumKind.Unlock, Title = u.Text, Text = Unlock.Label(u.Kind) }));
            }
            return items;
        }
    }
}
