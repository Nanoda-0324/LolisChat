using System.Collections.Generic;

namespace LolisChat.Features.Bond
{
    public sealed partial class QuestBook
    {
        // 先取走并存好才发请求。纸条和约定按顺序领取，谢礼可以指定。
        internal bool BeginNote(string reason) { lock (_sync) return TakeLocked(State.PendingNotes, reason); }
        internal bool BeginUnlock(int at) { lock (_sync) return TakeLocked(State.PendingUnlocks, at); }

        private bool TakeLocked<T>(List<T> list, T item, bool firstOnly = true)
        {
            int index = list.IndexOf(item);
            if (!Ready || index < 0 || (firstOnly && index != 0)) return false;
            list.RemoveAt(index);
            if (SaveLocked()) return true;
            list.Insert(index, item);
            return false;
        }

        // 预算拒绝、开关变化等需要还回原待办的情况。纸条允许两张原因相同。
        internal void ReturnNote(string reason)
        {
            lock (_sync) { State.PendingNotes.Insert(0, reason); SaveDeliveryLocked(); }
        }

        internal void ReturnUnlock(int at)
        {
            lock (_sync)
            {
                if (State.PendingUnlocks.Contains(at) || State.Unlocks.Exists(u => u.At == at)) return;
                State.PendingUnlocks.Insert(0, at);
                SaveDeliveryLocked();
            }
        }

        private bool _deliveryDirty;
        private bool SaveDeliveryLocked()
        {
            _deliveryDirty = !SaveLocked();
            return !_deliveryDirty;
        }

        // 已经拿到的结果留在簿子里，重试只写文件。
        internal void FlushDelivery() { lock (_sync) if (_deliveryDirty) SaveDeliveryLocked(); }
    }
}
