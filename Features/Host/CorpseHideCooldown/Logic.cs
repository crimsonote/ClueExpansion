using ServerCorpse = Server.Game.Corpse;
using ServerTimeManager = Server.Game.TimeManager;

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
        /// 只在「调用前确实藏着」时由 <c>Patch.SurfaceHook</c> 调用（0.2.2 Server.Game/Corpse.cs:426），
        /// 所以 <c>Warp.SurfaceHiddenCorpse</c> 对同一设备里其它尸体的递归 <c>Surface</c>
        /// （0.2.2 Server.Game/Warp.cs:270）不会被重复计时 —— 它们要么本来就藏着、各自有记录，
        /// 要么已翻出、<c>Surface</c> 本身是空操作。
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

            HideCooldownState.LastSurfaced[corpse.DeviceInfo.DeviceId] = new SurfaceRecord
            {
                At = Now,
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
            if (now < record.At)
            {
                HideCooldownState.LastSurfaced.Remove(corpseId);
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
    }
}
