using ServerCabinet = Server.Game.Cabinet;
using ServerCorpse = Server.Game.Corpse;
using ServerDeadlyTrickStage = Server.Game.DeadlyTrickStage;
using ServerDeviceManager = Server.Game.DeviceManager;
using ServerTimeManager = Server.Game.TimeManager;
using ServerWarp = Server.Game.Warp;

namespace ClueDetail.Features.Host.CorpseHideCooldown
{
    /// <summary>尸体翻出冷却的判定与记账。</summary>
    internal static class Logic
    {
        /// <summary>现在（游戏秒）。<c>SurviveTime</c> 是整数秒，与本模块其余 CD 同源。</summary>
        private static int Now
        {
            get
            {
                ServerTimeManager tm = ServerTimeManager.Instance;
                return tm == null ? 0 : tm.SurviveTime;
            }
        }

        /// <summary>记录一具尸体刚被翻出。</summary>
        /// <remarks>
        /// 只在「调用前确实藏着」时由 <c>Patch.SurfaceHook</c> 调用（0.2.2 Server.Game/Corpse.cs:426）。
        /// <para>
        /// 冷却起点不是翻出那一刻，而是 <c>翻出时刻 + 该路径的起始延迟</c>：
        /// 服务端 <c>Surface</c> 只是把尸体 <c>RevealAt</c> 出来，客户端还要播翻出动画 ——
        /// 法阵 <c>CoSummonReveal</c> 约 1.1 秒（0.2.2 客户端 Corpse.cs:236），
        /// 黑洞 <c>CoWarpReveal</c> 约 3.1 秒（同文件 :252），水池/柜子没有额外的浮现协程。
        /// 延迟按整数秒向上取整，保证「动画还没播完就拦」的情况不会发生。
        /// </para>
        /// </remarks>
        internal static void NoteSurfaced(ServerCorpse corpse, int hideDeviceId)
        {
            if (corpse == null || corpse.DeviceInfo == null)
            {
                return;
            }

            if (CorpseHideCooldownFeature.CooldownValue <= 0)
            {
                return;
            }

            int now = Now;
            HideCooldownState.LastSurfaced[corpse.DeviceInfo.DeviceId] = new SurfaceRecord
            {
                SurfacedAt = now,
                At = now + StartDelayFor(hideDeviceId),
                DeviceId = hideDeviceId,
            };
        }

        /// <summary>
        /// 该尸体现在是否应被拒绝再次藏入。命中时返回 true，并给出剩余秒数。
        /// </summary>
        /// <param name="corpse">要藏入的尸体。</param>
        /// <param name="targetDeviceId">目标隐藏点 deviceId。</param>
        /// <param name="remainingSeconds">剩余冷却秒数（仅命中时有意义）。</param>
        internal static bool TryBlock(ServerCorpse corpse, int targetDeviceId, out int remainingSeconds)
        {
            remainingSeconds = 0;

            int seconds = CorpseHideCooldownFeature.CooldownValue;
            if (seconds <= 0 || corpse == null || corpse.DeviceInfo == null)
            {
                return false;
            }

            int corpseId = corpse.DeviceInfo.DeviceId;
            SurfaceRecord record;
            if (!HideCooldownState.LastSurfaced.TryGetValue(corpseId, out record))
            {
                return false;
            }

            int now = Now;

            // 换局时 SurviveTime 从 420 重来（0.1.18 :181787 同款口径），时间会回退。
            // 正常路径已经由 StartSurvive 清空，这里只是双保险。
            if (now < record.SurfacedAt)
            {
                HideCooldownState.LastSurfaced.Remove(corpseId);
                return false;
            }

            // 翻出动画还没播完：尸体还没真正出现在场上，冷却尚未开始，放行。
            if (now < record.At)
            {
                return false;
            }

            int elapsed = now - record.At;
            if (elapsed >= seconds)
            {
                HideCooldownState.LastSurfaced.Remove(corpseId);
                return false;
            }

            // SameDeviceOnly：只拦「丢回刚把它翻出来的那个隐藏点」。
            if (CorpseHideCooldownFeature.SameDeviceOnlyValue && targetDeviceId != record.DeviceId)
            {
                return false;
            }

            remainingSeconds = seconds - elapsed;
            global::ClueDetail.Core.Log.Info(
                $"尸体翻出冷却：拒绝尸体 #{corpseId} 在 {elapsed} 秒后再次藏入设备 #{targetDeviceId}" +
                $"（翻出自设备 #{record.DeviceId}，还需 {remainingSeconds} 秒）。");
            return true;
        }

        /// <summary>清空全部计时（开局 / 热关 / 回大厅）。</summary>
        internal static void Reset()
        {
            HideCooldownState.Reset();
        }

        /// <summary>按隐藏点类型取「翻出后到冷却开始」的延迟秒数。</summary>
        /// <remarks>
        /// 设备分类与动画依据（0.2.2）：
        /// <list type="bullet">
        /// <item>水池 <c>DeadlyTrickStage</c> SubType 2：<c>RevealAt</c> + 水花音效，无浮现协程 → 默认 0；</item>
        /// <item>法阵 <c>DeadlyTrickStage</c> SubType 3：客户端 <c>CoSummonReveal</c> 约 1.1 秒 → 默认 2；</item>
        /// <item>柜子 <c>Cabinet</c>：<c>RevealAt</c> + 开门音效，无浮现协程 → 默认 0；</item>
        /// <item>黑洞 <c>Warp</c>：客户端 <c>CoWarpReveal</c> 约 3.1 秒 → 默认 4。</item>
        /// </list>
        /// 取整是**向上**取到整数秒（宁可多等，也不在动画中途开始计时）。
        /// </remarks>
        private static int StartDelayFor(int hideDeviceId)
        {
            ServerDeviceManager dm = ServerDeviceManager.Instance;
            var device = dm == null ? null : dm.GetDeviceById(hideDeviceId);
            if (device == null)
            {
                return 0;
            }

            if (device is ServerDeadlyTrickStage stage)
            {
                bool isOccult = stage.DeviceData != null && stage.DeviceData.SubType == 3;
                return isOccult
                    ? CorpseHideCooldownFeature.StartDelayOccultValue
                    : CorpseHideCooldownFeature.StartDelayPondValue;
            }

            if (device is ServerWarp)
            {
                return CorpseHideCooldownFeature.StartDelayWarpValue;
            }

            if (device is ServerCabinet)
            {
                return CorpseHideCooldownFeature.StartDelayCabinetValue;
            }

            return 0;
        }
    }
}
