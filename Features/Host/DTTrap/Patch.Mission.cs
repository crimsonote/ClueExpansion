using System;
using System.Reflection;
using ClueDetail.Core;
using HarmonyLib;

namespace ClueDetail.Features.Host.DTTrap
{
    /// <summary>任务链的两个 Harmony 挂点（MissionManager 是 internal，只能反射定位）。</summary>
    internal partial class DTTrapFeature
    {
        [HarmonyPatch]
        internal static class MissionQueueHook
        {
            [HarmonyTargetMethod]
            private static MethodBase Target()
            {
                Type type = AccessTools.TypeByName("Server.Game.MissionManager");
                if (type == null)
                {
                    global::ClueDetail.Core.Log.Warn(
                        "DT陷阱：找不到 Server.Game.MissionManager，任务链优先级补丁不会挂载。");
                    return null;
                }

                return AccessTools.Method(type, "StartNextFromQueue", Type.EmptyTypes);
            }

            [HarmonyPrefix]
            private static void Prefix()
            {
                if (!FeatureLoader.Enabled<DTTrapFeature>()) return;

                try
                {
                    MissionControl.PrepareQueue();
                }
                catch (Exception ex)
                {
                    global::ClueDetail.Core.Log.Exception(ex, "DT陷阱：调整任务队列失败。");
                }
            }
        }

        [HarmonyPatch]
        internal static class MissionStartHook
        {
            [HarmonyTargetMethod]
            private static MethodBase Target()
            {
                Type type = AccessTools.TypeByName("Server.Game.MissionManager");
                if (type == null)
                {
                    return null;
                }

                return AccessTools.Method(type, "StartMission", new[] { typeof(global::Data.MissionData) });
            }

            [HarmonyPostfix]
            private static void Postfix(global::Data.MissionData data)
            {
                if (!FeatureLoader.Enabled<DTTrapFeature>()) return;

                try
                {
                    Logic.OnMissionStarted(data);
                }
                catch (Exception ex)
                {
                    global::ClueDetail.Core.Log.Exception(ex, "DT陷阱：任务启动后处理失败。");
                }
            }
        }
    }
}
