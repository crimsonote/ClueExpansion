using System;
using ClueDetail.Core;
using HarmonyLib;
using Protocol;
using ServerArea = Server.Game.Area;
using ServerAreaManager = Server.Game.AreaManager;

namespace ClueDetail.Features.Host.AreaGuard
{
    internal partial class AreaGuardFeature
    {
        /// <summary>
        /// <c>AreaManager.GetArea(PosInfo)</c> 的 Finalizer：仅在原方法已经抛出索引越界时
        /// 夹取到合法区域并吞掉异常。
        /// </summary>
        /// <remarks>
        /// 使用 <see cref="Priority.Last"/>：若 HideAndSeek 的 AreaGuard 已处理并返回 null，
        /// 这里看不到异常，直接放行；若它未启用/模式关闭，则本功能接手。
        /// </remarks>
        [HarmonyPriority(Priority.Last)]
        [HarmonyPatch(typeof(ServerAreaManager), "GetArea", new[] { typeof(PosInfo) })]
        internal static class GetAreaHook
        {
            [HarmonyFinalizer]
            private static Exception Finalizer(
                ServerAreaManager __instance,
                PosInfo pos,
                ref ServerArea __result,
                Exception __exception)
            {
                if (__exception == null)
                {
                    return null;
                }

                if (!FeatureLoader.Enabled<AreaGuardFeature>())
                {
                    return __exception;
                }

                if (pos == null || !(__exception is ArgumentOutOfRangeException))
                {
                    return __exception;
                }

                try
                {
                    ServerArea safe = AreaGuardLogic.SafeLookup(__instance, pos);
                    if (safe == null)
                    {
                        return __exception;
                    }

                    __result = safe;
                    global::ClueDetail.Core.Log.Warn(
                        $"AreaGuard：GetArea 网格越界 pos=({pos.X:F0},{pos.Y:F0}) → 已夹取到安全区域。");
                    return null;
                }
                catch (Exception ex)
                {
                    global::ClueDetail.Core.Log.Exception(ex, "AreaGuard：兜底查找失败，保留原异常。");
                    return __exception;
                }
            }
        }
    }
}
