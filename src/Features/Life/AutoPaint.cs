#nullable enable
namespace LolisChat.Features.Life
{
    /// <summary>仅用于学画画的自动步骤：过程图只有模型画、又开着分三步才有。点名和谢礼有自己的开关。</summary>
    public static class AutoPaint
    {
        // 每份活的每个阶段只登记一次。中断后先复用已保存的作品。
        public static bool TryReserve(CraftBench? bench, CraftJob job, string stage, out string reason)
        {
            reason = "手艺台尚未就绪，未发送出图请求";
            return bench != null && bench.TryReserve(job, "image-request:" + stage, out reason);
        }

        public static bool Allowed(PaintConfig cfg, bool process) =>
            cfg.Source == PaintSource.Model ? !process || cfg.Stages : cfg.Source == PaintSource.Own && !process;
    }
}
