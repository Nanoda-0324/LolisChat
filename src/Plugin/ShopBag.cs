#nullable enable
using System;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 商店里点「买进背包」没有吃，VPet 也照样报一次「betterbuy」（和买了就吃的一模一样），会被当成他喂了她：委托完成、心愿成真都算上。
    /// 这里在 VPet 商店付完钱那一下（<see cref="VPetPatches.ShopBag"/>）看它是买了就吃还是放进背包，放进背包的，紧跟着报的那一次不算。
    /// 只拦认得准的这一种；补丁没挂上、别的来源（好友喂、VPet 自己买、从背包里拿出来吃），都和原来一样。
    /// </summary>
    internal static class ShopBag
    {
        /// <summary>刚买进背包、还没报的那件。付钱和报来源在同一个线程上一前一后，中间没有别的。</summary>
        [ThreadStatic] private static object? _bagged;

        // Harmony 后缀：参数名要和 VPet 的一样
        internal static void Bought(object? item, bool useImmediately) => _bagged = useImmediately ? null : item;

        /// <summary>VPet 报的这一次是不是只买没吃（问一次就清掉）。</summary>
        public static bool OnlyBought(object food, string? from)
        {
            object? bagged = _bagged;
            _bagged = null;
            return from == "betterbuy" && ReferenceEquals(bagged, food);
        }
    }
}
