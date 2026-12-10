using ClueDetail.Core;
using HarmonyLib;
using Protocol;
using ServerCabinet = Server.Game.Cabinet;
using ServerCorpse = Server.Game.Corpse;
using ServerDeviceManager = Server.Game.DeviceManager;
using ServerGamePlayer = Server.Game.Player;
using ServerGameRoom = Server.Game.GameRoom;
using ServerWarp = Server.Game.Warp;

namespace ClueDetail.Features.Host.CorpseHideCooldown
{
    /// <summary>尸体翻出冷却的全部 Harmony 挂点。补丁类必须是功能的直接嵌套类型。</summary>
    internal partial class CorpseHideCooldownFeature
    {
        /// <summary>
        /// 尸体被翻出的唯一入口：水池钓鱼、法阵蜡烛、柜子开门、黑洞取尸、调查阶段强制翻出
        /// 最终都走它。
        /// </summary>
        /// <remarks>
        /// 0.2.2 Server.Game/Corpse.cs:426。只在「调用前确实藏着」时记时间：
        /// 方法本身对未藏尸体是空操作（<c>HideDeviceId == 0</c> 直接跳过），
        /// 而 <c>Warp.SurfaceHiddenCorpse</c>（0.2.2 Server.Game/Warp.cs:270）会把同一黑洞里的
        /// 其它尸体再调一次 <c>Surface</c> —— 那些尸体若还藏着会各自记一条（正确），
        /// 已翻出的则是空操作（不重复计时）。
        /// </remarks>
        [HarmonyPatch(typeof(ServerCorpse), nameof(ServerCorpse.Surface))]
        internal static class SurfaceHook
        {
            [HarmonyPrefix]
            private static void Prefix(ServerCorpse __instance, ref int __state)
            {
                __state = 0;
                if (!FeatureLoader.Enabled<CorpseHideCooldownFeature>()) return;
                if (__instance == null || !__instance.IsHidden) return;

                // 翻出后 HideDeviceId 会被清 0，必须在这里把原隐藏点记下来。
                __state = __instance.HideDeviceId;
            }

            [HarmonyPostfix]
            private static void Postfix(ServerCorpse __instance, int __state)
            {
                if (!FeatureLoader.Enabled<CorpseHideCooldownFeature>()) return;
                if (__instance == null || __state == 0) return;

                try
                {
                    Logic.NoteSurfaced(__instance, __state);
                }
                catch (global::System.Exception ex)
                {
                    global::ClueDetail.Core.Log.Exception(ex, "尸体翻出冷却：记录翻出时刻失败。");
                }
            }
        }

        /// <summary>
        /// 玩家拖尸丢入隐藏点的主入口（private，字符串名挂）。
        /// </summary>
        /// <remarks>
        /// 0.2.2 Server.Game/Player.cs:1465。拦在 <c>S_DEADLY_TRICK</c> 广播之前
        /// （:1475）⇒ 客户端不会播动作，也不扣出刀奖励 / 不开始致命诡计冷却。
        /// </remarks>
        [HarmonyPatch(typeof(ServerGamePlayer), "UseCorpseDeadlyTrick", new[] { typeof(C_DEADLY_TRICK) })]
        internal static class UseCorpseDeadlyTrickHook
        {
            [HarmonyPrefix]
            private static bool Prefix(ServerGamePlayer __instance, C_DEADLY_TRICK pkt)
            {
                if (!FeatureLoader.Enabled<CorpseHideCooldownFeature>()) return true;
                if (__instance == null || pkt == null) return true;

                try
                {
                    ServerDeviceManager dm = ServerDeviceManager.Instance;
                    ServerCorpse corpse = dm == null ? null : dm.GetCorpse(__instance.CarryingCorpseId);
                    if (corpse == null) return true;

                    int remaining;
                    if (!Logic.TryBlock(corpse, pkt.DeviceId, out remaining)) return true;

                    // 可选反馈：只给操作者本人发原版失败音（未装本模块的客户端也能播）。
                    if (DenySfxValue)
                    {
                        ServerGameRoom room = ServerGameRoom.Instance;
                        if (room != null)
                        {
                            room.SendSystemSFX(ESoundType.FailedSfx, __instance);
                        }
                    }

                    return false;
                }
                catch (global::System.Exception ex)
                {
                    global::ClueDetail.Core.Log.Exception(ex, "尸体翻出冷却：拖尸拦截失败（已放行原版）。");
                    return true;
                }
            }
        }

        /// <summary>
        /// 兜底收口：任何路径（原版、模组、命令）把已有尸体藏入隐藏点，最终都经过它。
        /// </summary>
        /// <remarks>
        /// 0.2.2 Server.Game/Corpse.cs:204。只拦它不够 ——
        /// 黑洞 / 柜子的 <c>StoreExistingCorpse</c> 在调用前后还有别的副作用，
        /// 所以另外两个入口也各拦一次（幂等，不会重复发提示）。
        /// </remarks>
        [HarmonyPatch(typeof(ServerCorpse), nameof(ServerCorpse.HideInto))]
        internal static class HideIntoHook
        {
            [HarmonyPrefix]
            private static bool Prefix(ServerCorpse __instance, int deviceId)
            {
                if (!FeatureLoader.Enabled<CorpseHideCooldownFeature>()) return true;
                if (__instance == null) return true;

                try
                {
                    int remaining;
                    return !Logic.TryBlock(__instance, deviceId, out remaining);
                }
                catch (global::System.Exception ex)
                {
                    global::ClueDetail.Core.Log.Exception(ex, "尸体翻出冷却：藏尸兜底拦截失败（已放行原版）。");
                    return true;
                }
            }
        }

        /// <summary>
        /// 黑洞藏尸：先拦它，避免 <c>SetCorpseHidden(true)</c> 在 <c>HideInto</c> 被拒后
        /// 仍然把两端设备标成「有尸体」，留下「显示有尸、实际取不出」的半状态。
        /// </summary>
        /// <remarks>0.2.2 Server.Game/Warp.cs:227。</remarks>
        [HarmonyPatch(typeof(ServerWarp), nameof(ServerWarp.StoreExistingCorpse))]
        internal static class WarpStoreExistingCorpseHook
        {
            [HarmonyPrefix]
            private static bool Prefix(ServerWarp __instance, ServerCorpse corpse)
            {
                if (!FeatureLoader.Enabled<CorpseHideCooldownFeature>()) return true;
                if (__instance == null || corpse == null || __instance.DeviceInfo == null) return true;

                try
                {
                    int remaining;
                    return !Logic.TryBlock(corpse, __instance.DeviceInfo.DeviceId, out remaining);
                }
                catch (global::System.Exception ex)
                {
                    global::ClueDetail.Core.Log.Exception(ex, "尸体翻出冷却：黑洞藏尸拦截失败（已放行原版）。");
                    return true;
                }
            }
        }

        /// <summary>
        /// 柜子藏尸：先拦它，避免原版先把柜里旧尸体弹出、把藏柜的玩家踢出来，
        /// 再在 <c>HideInto</c> 处被拒（那会白弹一次）。
        /// </summary>
        /// <remarks>0.2.2 Server.Game/Cabinet.cs:61。</remarks>
        [HarmonyPatch(typeof(ServerCabinet), nameof(ServerCabinet.StoreExistingCorpse))]
        internal static class CabinetStoreExistingCorpseHook
        {
            [HarmonyPrefix]
            private static bool Prefix(ServerCabinet __instance, ServerCorpse corpse)
            {
                if (!FeatureLoader.Enabled<CorpseHideCooldownFeature>()) return true;
                if (__instance == null || corpse == null || __instance.DeviceInfo == null) return true;

                try
                {
                    int remaining;
                    return !Logic.TryBlock(corpse, __instance.DeviceInfo.DeviceId, out remaining);
                }
                catch (global::System.Exception ex)
                {
                    global::ClueDetail.Core.Log.Exception(ex, "尸体翻出冷却：柜子藏尸拦截失败（已放行原版）。");
                    return true;
                }
            }
        }

        /// <summary>每局开局清空计时（上一局的记录不能带进新一局）。</summary>
        /// <remarks>0.2.2 Server.Game/GameRoom.cs:1919（private，字符串名挂）。</remarks>
        [HarmonyPatch(typeof(ServerGameRoom), "StartSurvive")]
        internal static class StartSurviveHook
        {
            [HarmonyPostfix]
            private static void Postfix()
            {
                if (!FeatureLoader.Enabled<CorpseHideCooldownFeature>()) return;

                try
                {
                    Logic.Reset();
                }
                catch (global::System.Exception ex)
                {
                    global::ClueDetail.Core.Log.Exception(ex, "尸体翻出冷却：开局清理失败。");
                }
            }
        }
    }
}
