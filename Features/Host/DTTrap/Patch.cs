using ClueDetail.Core;
using ClueDetail.Features.Host.ShadowSabotage;
using HarmonyLib;
using Protocol;
using ServerDevice = Server.Game.Device;
using ServerDeviceManager = Server.Game.DeviceManager;
using ServerFishing = Server.Game.Fishing;
using ServerGamePlayer = Server.Game.Player;
using ServerGameRoom = Server.Game.GameRoom;
using ServerItemData = Data.ItemData;
using ServerOccult = Server.Game.Occult;
using ServerWarp = Server.Game.Warp;

namespace ClueDetail.Features.Host.DTTrap
{
    /// <summary>DT 陷阱的全部 Harmony 挂点。补丁类必须是功能的直接嵌套类型。</summary>
    internal partial class DTTrapFeature
    {
        /// <summary>
        /// 只对“真黑 + 真武器”的 <c>OnDamaged</c>：窗口末尾（剩余≤400ms）时跳过这次 400ms 刀杀延迟，让陷阱先到点。
        /// </summary>
        /// <remarks>
        /// 否则陷阱先到点杀死白后，刀杀的 400ms 回调仍会执行 <c>attacker.RecordTime = SurviveTime</c>
        /// 并再发一个 <c>S_RECORD_REPLAY</c>，把陷阱死亡刚锁好的录像状态改坏/撞 key。
        /// 这里不记命中标记：标记只在 <c>UseWeapon</c> / <c>UseDeadlyTrick</c> 的成功扣刀路径记（见下面两个 hook），
        /// 所以假武器（走 UseItem → AttackPlayer → OnDamaged）和其它攻击者不会参与陷阱扣刀判定。
        /// </remarks>
        [HarmonyPatch(typeof(ServerGamePlayer), nameof(ServerGamePlayer.OnDamaged))]
        internal static class OnDamagedHook
        {
            [HarmonyPrefix]
            private static bool Prefix(ServerGamePlayer __instance, ServerGamePlayer attacker, ServerItemData weapon)
            {
                if (!FeatureLoader.Enabled<DTTrapFeature>()) return true;
                try
                {
                    if (weapon == null || weapon.Type != EItemType.Weapon) return true;
                    if (attacker == null || attacker.PublicInfo == null) return true;
                    if (attacker != Logic.FindBlackPlayer()) return true;
                    return !Death.ShouldLetKnifePreempt(__instance);
                }
                catch
                {
                    return true;
                }
            }
        }

        /// <summary>
        /// 真出刀的成功路径：<c>UseWeapon</c> 命中并走到 <c>ConsumeKillAndRearm</c>（RemainKill 降低）后，
        /// 若目标是陷阱延迟窗口里的受害者，就记一笔“已被黑成功出招命中”。
        /// </summary>
        /// <remarks>
        /// <c>UseWeapon</c> 自带 <c>CanAttack &amp;&amp; Weapon != null</c> 与全部目标校验（0.2.3 Player.cs:1261-1313），
        /// 天然只含真武器出刀；假武器命中不经过这里（UseItem → AttackPlayer → OnDamaged）。
        /// </remarks>
        [HarmonyPatch(typeof(ServerGamePlayer), nameof(ServerGamePlayer.UseWeapon), new[] { typeof(int) })]
        internal static class UseWeaponHook
        {
            [HarmonyPrefix]
            private static void Prefix(ServerGamePlayer __instance, out int __state)
            {
                __state = __instance != null ? __instance.RemainKill : -1;
            }

            [HarmonyPostfix]
            private static void Postfix(ServerGamePlayer __instance, int targetId, int __state)
            {
                if (!FeatureLoader.Enabled<DTTrapFeature>()) return;
                try
                {
                    if (__instance == null || __instance.PublicInfo == null) return;
                    if (__state < 0 || __instance.RemainKill >= __state) return;
                    if (__instance != Logic.FindBlackPlayer()) return;
                    Death.NoteHit(targetId);
                }
                catch
                {
                    // 记录失败不影响出刀原流程。
                }
            }
        }

        /// <summary>
        /// 原版 DT 对活人的成功路径：<c>UseDeadlyTrick</c> 成功扣刀后，若目标是陷阱延迟窗口里的受害者，同样记一笔。
        /// </summary>
        /// <remarks>
        /// 0.2.3 Player.cs:1316-1427：活人分支只在 <c>Color == Black &amp;&amp; CanAttack &amp;&amp; Weapon != null</c> 且全部校验通过后
        /// 才 <c>ConsumeKillAndRearm()</c>；这里用 RemainKill 是否降低来确认“真的成功施放并扣了刀”，
        /// 对尸体 DT（UseCorpseDeadlyTrick）或非法施放不会误记。
        /// </remarks>
        [HarmonyPatch(typeof(ServerGamePlayer), nameof(ServerGamePlayer.UseDeadlyTrick))]
        internal static class UseDeadlyTrickHook
        {
            [HarmonyPrefix]
            private static void Prefix(ServerGamePlayer __instance, out int __state)
            {
                __state = __instance != null ? __instance.RemainKill : -1;
            }

            [HarmonyPostfix]
            private static void Postfix(ServerGamePlayer __instance, C_DEADLY_TRICK pkt, int __state)
            {
                if (!FeatureLoader.Enabled<DTTrapFeature>()) return;
                try
                {
                    if (__instance == null || __instance.PublicInfo == null || pkt == null) return;
                    if (__state < 0 || __instance.RemainKill >= __state) return;
                    if (__instance != Logic.FindBlackPlayer()) return;
                    Death.NoteHit(pkt.TargetId);
                }
                catch
                {
                    // 记录失败不影响 DT 原流程。
                }
            }
        }

        [HarmonyPatch(typeof(ServerGameRoom), "StartSurvive")]
        internal static class StartSurviveHook
        {
            [HarmonyPostfix]
            private static void Postfix()
            {
                if (!FeatureLoader.Enabled<DTTrapFeature>()) return;
                try
                {
                    Logic.OnStartSurvive();
                }
                catch (global::System.Exception ex)
                {
                    global::ClueDetail.Core.Log.Exception(ex, "DT陷阱：开局初始化失败。");
                }
            }
        }

        [HarmonyPatch(typeof(ServerGameRoom), "SurvivalTick")]
        internal static class SurvivalTickHook
        {
            [HarmonyPostfix]
            private static void Postfix()
            {
                if (!FeatureLoader.Enabled<DTTrapFeature>()) return;
                try
                {
                    Logic.Tick();
                }
                catch (global::System.Exception ex)
                {
                    global::ClueDetail.Core.Log.Exception(ex, "DT陷阱：每秒维护失败。");
                }
            }
        }

        [HarmonyPatch(typeof(ServerGameRoom), nameof(ServerGameRoom.ChangeGameState), new[] { typeof(EGameState) })]
        internal static class LeaveSurviveHook
        {
            [HarmonyPostfix]
            private static void Postfix(EGameState state)
            {
                if (!FeatureLoader.Enabled<DTTrapFeature>()) return;
                if (state == EGameState.Survive) return;

                try
                {
                    Logic.OnLeaveSurvive();
                }
                catch (global::System.Exception ex)
                {
                    global::ClueDetail.Core.Log.Exception(ex, "DT陷阱：离开生存阶段清理失败。");
                }
            }
        }

        [HarmonyPatch(typeof(Server.Game.ItemManager), nameof(Server.Game.ItemManager.DropItem))]
        internal static class DropItemHook
        {
            [HarmonyPrefix]
            private static bool Prefix(ServerGamePlayer player)
            {
                if (!FeatureLoader.Enabled<DTTrapFeature>()) return true;
                if (player == null || player.PublicInfo == null) return true;

                int pid = player.PublicInfo.PlayerId;
                if (!BreakBar.IsActive(pid)) return true;

                BreakBar.Resend(pid);
                return false;
            }
        }

        [HarmonyPatch(typeof(Server.Game.ItemManager), nameof(Server.Game.ItemManager.AcquireItem))]
        internal static class AcquireItemHook
        {
            [HarmonyPrefix]
            private static bool Prefix(ServerGamePlayer player)
            {
                if (!FeatureLoader.Enabled<DTTrapFeature>()) return true;
                if (player == null || player.PublicInfo == null) return true;

                int pid = player.PublicInfo.PlayerId;
                if (!BreakBar.IsActive(pid)) return true;

                BreakBar.Resend(pid);
                return false;
            }
        }

        [HarmonyPatch(typeof(ServerFishing), nameof(ServerFishing.HandleEvent))]
        internal static class PondEventHook
        {
            [HarmonyPrefix]
            private static bool Prefix(
                ServerFishing __instance, ServerGamePlayer player, global::Packet pkt, ref bool __state)
            {
                __state = false;
                if (!FeatureLoader.Enabled<DTTrapFeature>()) return true;
                if (__instance == null || player == null || pkt == null) return true;

                var msg = pkt.Pkt as C_HANDLE_FISHING;
                if (msg == null) return true;

                TrapState state = TrapStates.Pond;
                if (state == null || !state.Armed || !Logic.IsPondFishing(__instance)) return true;

                // Block：只拦新开始的钓鱼（IsPlaying=true, IsSuccess=false）。
                // 已经开始的钓鱼不会再发开始包，因此不会被这里打断。
                if (BlackBehavior == BlackBehaviorKind.Block
                    && player.Color == EPlayerColor.Black
                    && msg.IsPlaying && !msg.IsSuccess)
                {
                    global::ClueDetail.Core.Log.Info("DT陷阱[水池]：Block 模式阻止黑开始钓鱼。");
                    return false;
                }

                if (msg.IsSuccess && !msg.IsPlaying
                    && __instance.HasActiveMission
                    && ServerDeviceManager.Instance.GetSubmergedPondCorpses().Count == 0)
                {
                    __state = true;
                }

                return true;
            }

            [HarmonyPostfix]
            private static void Postfix(ServerFishing __instance, ServerGamePlayer player, bool __state)
            {
                if (!FeatureLoader.Enabled<DTTrapFeature>()) return;
                if (!__state) return;

                try
                {
                    Logic.OnPondCompletion(__instance, player);
                }
                catch (global::System.Exception ex)
                {
                    global::ClueDetail.Core.Log.Exception(ex, "DT陷阱：水池完成触发失败。");
                }
            }
        }

        [HarmonyPatch(typeof(ServerOccult), "CheckAllCandle")]
        internal static class OccultCheckHook
        {
            [HarmonyPrefix]
            private static void Prefix(ServerOccult __instance, ServerGamePlayer player, ref bool __state)
            {
                __state = false;
                if (!FeatureLoader.Enabled<DTTrapFeature>()) return;
                if (__instance == null || !Logic.IsOccultCandle(__instance)) return;

                try
                {
                    __state = MissionBridge.CheckAllCandle();
                }
                catch (global::System.Exception ex)
                {
                    global::ClueDetail.Core.Log.Exception(ex, "DT陷阱：读取法阵完成判定失败。");
                }
            }

            [HarmonyPostfix]
            private static void Postfix(ServerOccult __instance, ServerGamePlayer player, bool __state)
            {
                if (!FeatureLoader.Enabled<DTTrapFeature>()) return;
                if (!__state) return;

                try
                {
                    Logic.OnOccultCompletion(__instance, player);
                }
                catch (global::System.Exception ex)
                {
                    global::ClueDetail.Core.Log.Exception(ex, "DT陷阱：法阵完成触发失败。");
                }
            }
        }

        [HarmonyPatch(typeof(ServerOccult), nameof(ServerOccult.Interact))]
        internal static class OccultInteractBlockHook
        {
            [HarmonyPrefix]
            private static bool Prefix(ServerOccult __instance, ServerGamePlayer player)
            {
                if (!FeatureLoader.Enabled<DTTrapFeature>()) return true;
                if (BlackBehavior != BlackBehaviorKind.Block) return true;
                if (player == null || player.Color != EPlayerColor.Black) return true;
                if (__instance == null || !TrapStates.Occult.Armed || !Logic.IsOccultCandle(__instance)) return true;

                global::ClueDetail.Core.Log.Info("DT陷阱[法阵]：Block 模式阻止黑操作蜡烛。");
                return false;
            }
        }

        [HarmonyPatch(typeof(ServerWarp), "InteractMain")]
        internal static class WarpScienceHook
        {
            [HarmonyPrefix]
            private static bool Prefix(ServerWarp __instance, ServerGamePlayer player)
            {
                if (!FeatureLoader.Enabled<DTTrapFeature>()) return true;
                if (__instance == null || __instance.DeviceData == null || __instance.DeviceData.SubType != 0)
                {
                    return true;
                }

                if (!Logic.IsWarpTeleportBranch(__instance)) return true;

                if (TrapStates.Warp.Armed
                    && BlackBehavior == BlackBehaviorKind.Block
                    && player != null && player.Color == EPlayerColor.Black)
                {
                    global::ClueDetail.Core.Log.Info("DT陷阱[黑洞]：Block 模式阻止黑从电脑室端传送。");
                    return false;
                }

                return Logic.OnWarpTeleport(__instance, player);
            }
        }

        [HarmonyPatch(typeof(ServerWarp), "InteractMagic")]
        internal static class WarpMagicHook
        {
            [HarmonyPrefix]
            private static bool Prefix(ServerWarp __instance, ServerGamePlayer player)
            {
                if (!FeatureLoader.Enabled<DTTrapFeature>()) return true;
                if (__instance == null || __instance.DeviceData == null || __instance.DeviceData.SubType != 1)
                {
                    return true;
                }

                if (!Logic.IsWarpTeleportBranch(__instance)) return true;

                if (TrapStates.Warp.Armed
                    && BlackBehavior == BlackBehaviorKind.Block
                    && player != null && player.Color == EPlayerColor.Black)
                {
                    global::ClueDetail.Core.Log.Info("DT陷阱[黑洞]：Block 模式阻止黑从图书馆端传送。");
                    return false;
                }

                return Logic.OnWarpTeleport(__instance, player);
            }
        }

        [HarmonyPatch(typeof(ServerDevice), nameof(ServerDevice.AddHiddenCorpse))]
        internal static class HiddenCorpseHook
        {
            [HarmonyPostfix]
            private static void Postfix(ServerDevice __instance)
            {
                if (!FeatureLoader.Enabled<DTTrapFeature>()) return;

                try
                {
                    Logic.OnHiddenCorpse(__instance);
                }
                catch (global::System.Exception ex)
                {
                    global::ClueDetail.Core.Log.Exception(ex, "DT陷阱：藏尸失效处理失败。");
                }
            }
        }
    }
}
