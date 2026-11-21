using ClueDetail.Core;
using ClueDetail.Features.Host.ShadowSabotage;
using HarmonyLib;
using Protocol;
using ServerDevice = Server.Game.Device;
using ServerDeviceManager = Server.Game.DeviceManager;
using ServerFishing = Server.Game.Fishing;
using ServerGamePlayer = Server.Game.Player;
using ServerGameRoom = Server.Game.GameRoom;
using ServerOccult = Server.Game.Occult;
using ServerWarp = Server.Game.Warp;

namespace ClueDetail.Features.Host.DTTrap
{
    /// <summary>DT 陷阱的全部 Harmony 挂点。补丁类必须是功能的直接嵌套类型。</summary>
    internal partial class DTTrapFeature
    {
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

                // Block：只拦武装之后新开始的钓鱼；武装前已开始的不干预。
                if (BlackBehavior == BlackBehaviorKind.Block
                    && player.Color == EPlayerColor.Black
                    && msg.IsPlaying && !msg.IsSuccess
                    && !(state.PreArmFishingPid == player.PublicInfo.PlayerId
                         && state.PreArmFishingDeviceId == __instance.ID))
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
