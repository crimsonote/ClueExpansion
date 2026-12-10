using System.Collections.Generic;

namespace ClueDetail.Features.Host.CorpseHideCooldown
{
    /// <summary>一具尸体最近一次被翻出的记录。</summary>
    internal sealed class SurfaceRecord
    {
        /// <summary>翻出时刻（<c>TimeManager.SurviveTime</c>，游戏秒）。用于识别换局回退。</summary>
        public int SurfacedAt;

        /// <summary>
        /// 冷却起点（<c>SurfacedAt + 起始延迟</c>）。客户端翻出动画播完、尸体真正出现在场上后，
        /// 才从这里开始计 <c>CooldownSeconds</c>。
        /// </summary>
        public int At;

        /// <summary>当时藏着它的隐藏点 deviceId（用于 <c>SameDeviceOnly</c> 判定）。</summary>
        public int DeviceId;
    }

    /// <summary>尸体翻出冷却的运行期状态。</summary>
    /// <remarks>
    /// 键是尸体 id（= 死者 PlayerId，<c>Corpse.DeviceInfo.DeviceId</c>）；每具尸体独立一条，
    /// 互不影响。条目只在判定时过期删除，规模 ≤ 本局尸体数，不需要定时器。
    /// </remarks>
    internal static class HideCooldownState
    {
        /// <summary>尸体 id → 最近一次翻出记录。</summary>
        internal static readonly Dictionary<int, SurfaceRecord> LastSurfaced =
            new Dictionary<int, SurfaceRecord>();

        internal static void Reset()
        {
            LastSurfaced.Clear();
        }
    }
}
