using ClueDetail.Core;
using HarmonyLib;
using Protocol;
using ServerCorpse = Server.Game.Corpse;
using ServerDeviceManager = Server.Game.DeviceManager;
using ServerGamePlayer = Server.Game.Player;
using ServerGameRoom = Server.Game.GameRoom;

namespace ClueDetail.Features.Host.CorpseHideCooldown
{
    /// <summary>尸体翻出冷却扩展的全部 Harmony 挂点。补丁类必须是功能的直接嵌套类型。</summary>
    internal partial class CorpseHideCooldownFeature
    {
        /// <summary>
        /// 原版翻出入口：在官方冷却值之上追加额外秒数。
        /// </summary>
        /// <remarks>
        /// 0.2.3 热修（2026-12-11）<c>Server.Game/Corpse.cs:430</c>：<c>Surface</c> 里
        /// <c>_trickReadyTime = now + (CorpseRevealMs + 3000)/1000</c>。判定位置仍是原版
        /// <c>Player.UseCorpseDeadlyTrick</c>（本模块不拦截）。
        /// </remarks>
        [HarmonyPatch(typeof(ServerCorpse), nameof(ServerCorpse.Surface))]
        internal static class SurfaceHook
        {
            [HarmonyPostfix]
            private static void Postfix(ServerCorpse __instance)
            {
                if (!FeatureLoader.Enabled<CorpseHideCooldownFeature>()) return;
                if (__instance == null) return;

                try
                {
                    Logic.Extend(__instance);
                }
                catch (global::System.Exception ex)
                {
                    global::ClueDetail.Core.Log.Exception(ex, "尸体翻出冷却：延长原版冷却失败。");
                }
            }
        }

        /// <summary>
        /// 官方拒绝前的可选反馈：只读官方冷却状态，不拦截（判定归原版）。
        /// </summary>
        /// <remarks>
        /// <c>Server.Game/Player.cs</c> 的 <c>UseCorpseDeadlyTrick</c>（private，字符串名挂）
        /// 在官方冷却中会拒绝；这里只在同一条件下给操作者本人补一个失败音。
        /// </remarks>
        [HarmonyPatch(typeof(ServerGamePlayer), "UseCorpseDeadlyTrick", new[] { typeof(C_DEADLY_TRICK) })]
        internal static class DenySfxHook
        {
            [HarmonyPrefix]
            private static void Prefix(ServerGamePlayer __instance)
            {
                if (!FeatureLoader.Enabled<CorpseHideCooldownFeature>()) return;
                if (!DenySfxValue || __instance == null) return;

                try
                {
                    ServerDeviceManager dm = ServerDeviceManager.Instance;
                    ServerCorpse corpse = dm == null ? null : dm.GetCorpse(__instance.CarryingCorpseId);
                    if (!Logic.IsTrickCooling(corpse)) return;

                    ServerGameRoom room = ServerGameRoom.Instance;
                    room?.SendSystemSFX(ESoundType.FailedSfx, __instance);
                }
                catch (global::System.Exception ex)
                {
                    global::ClueDetail.Core.Log.Exception(ex, "尸体翻出冷却：发送失败音失败。");
                }
            }
        }
    }
}
