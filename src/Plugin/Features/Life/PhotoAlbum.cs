#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Expression;
using LolisChat.Features.Life;
using VPet_Simulator.Windows.Interface;

namespace LolisChat.Plugin
{
    /// <summary>
    /// VPet 的照片图库：已解锁的有哪些、哪天解锁的。只读，不解锁也不改收藏（官方规矩：不许绕过解锁）。
    /// </summary>
    internal sealed class PhotoAlbum
    {
        private readonly IMainWindow _mw;
        public PhotoAlbum(IMainWindow mw) { _mw = mw; }

        /// <summary>相册那一栏要摆的：已解锁、相册包也在的，会动的也算，带着哪天解锁的；total 是图库里一共有多少张。UI 线程。</summary>
        public (List<ShelfPhoto> photos, int total) Shelf()
        {
            var all = (_mw.Photos ?? new List<Photo>()).Where(p => p != null).ToList();
            return (Shelf(all), all.Count);
        }

        /// <summary>
        /// 过节那天主面板要摆的：解锁条件写着这个节、或者就写着今天这个日子的，而且已经解锁了。day 是 <see cref="SpecialDay.Id"/>。
        /// 日子对不对用自己的日历认，不问 VPet（它把没填生日的当成 1 月 1 日过生日，农历也没跳过闰月）。UI 线程。
        /// </summary>
        public List<ShelfPhoto> Festive(IReadOnlyCollection<string> days, DateTime today) => Shelf((_mw.Photos ?? new List<Photo>())
            .Where(p => p?.UnlockAble is { } u && (Holidays.TryGetValue(u.Holiday, out var id) ? days.Contains(id) : u.Date is { } d && d.Month == today.Month && d.Day == today.Day)));

        private static readonly Dictionary<Photo.UnlockCondition.HolidayType, string> Holidays = new Dictionary<Photo.UnlockCondition.HolidayType, string>
        {
            [Photo.UnlockCondition.HolidayType.New_Years_Day] = "newyear", [Photo.UnlockCondition.HolidayType.Spring_Festival] = "spring",
            [Photo.UnlockCondition.HolidayType.Dragon_Boat_Festival] = "dragonboat", [Photo.UnlockCondition.HolidayType.Qixi_Festival] = "qixi",
            [Photo.UnlockCondition.HolidayType.Mid_Autumn_Festival] = "midautumn", [Photo.UnlockCondition.HolidayType.Christmas] = "xmas",
            [Photo.UnlockCondition.HolidayType.Player_Birthday] = "birthday",
        };

        private List<ShelfPhoto> Shelf(IEnumerable<Photo> all)
        {
            var packs = new Dictionary<string, string?>();
            var list = new List<ShelfPhoto>();
            foreach (var p in all.Where(p => p.IsUnlock && !string.IsNullOrEmpty(p.Zip) && !string.IsNullOrEmpty(p.Path)))
            {
                if (!packs.TryGetValue(p.Zip, out var pack)) packs[p.Zip] = pack = Pack(p);
                if (pack != null) list.Add(new ShelfPhoto(p.TranslateName ?? "", p.Description ?? "", pack, p.Path, UnlockedAt(p), p.Type == Photo.PhotoType.Thumbnail));
            }
            return list;
        }

        /// <summary>已解锁、相册包也在的，带着标签（聊天里的表情图从这里挑）：哪张、在哪个包里、包里叫什么。UI 线程。</summary>
        public List<(OpenPhoto photo, string pack, string entry)> Open()
        {
            var packs = new Dictionary<string, string?>();
            var list = new List<(OpenPhoto, string, string)>();
            foreach (var p in (_mw.Photos ?? new List<Photo>()).Where(p => p is { IsUnlock: true } && !string.IsNullOrEmpty(p.Zip) && !string.IsNullOrEmpty(p.Path)))
            {
                if (!packs.TryGetValue(p.Zip, out var pack)) packs[p.Zip] = pack = Pack(p);
                if (pack != null) list.Add((new OpenPhoto(p.Zip + "/" + p.Path, p.Name ?? "", p.Tags?.ToList() ?? new List<string>()), pack, p.Path));
            }
            return list;
        }

        /// <summary>哪天解锁的；存档里没记的读出来是很早以前，当没有。</summary>
        private static DateTime? UnlockedAt(Photo p) => p.PlayerInfo?.UnlockTime is { Year: > 2000 } t ? t : null;

        /// <summary>相册包在哪：和 VPet 自己的照片图库问的是同一处。</summary>
        private string? Pack(Photo p) => p.ResolveZipPath(_mw) is { } f && File.Exists(f) ? f : null;
    }
}
