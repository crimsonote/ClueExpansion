using System.Reflection;
using ClueDetail.Core;
using HarmonyLib;
using Protocol;
using ServerGameHostPacketHandler = Server.Game.HostPacketHandler;

namespace ClueDetail.Features.Host.TapeGuard
{
    /// <summary>
    /// 房主侧磁带过滤：<c>HostPacketHandler.Handle_C_TAPE</c>（0.2.0 :227877，private）的 Prefix。
    /// </summary>
    /// <remarks>
    /// 只读/改写 <c>C_TAPE.SnapShots</c> 的副本；异常一律放行原方法。
    /// </remarks>
    [HarmonyPatch]
    internal static class TapeGuardHook
    {
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(
                typeof(ServerGameHostPacketHandler),
                "Handle_C_TAPE");
        }

        private static void Prefix(C_TAPE c_TAPE)
        {
            if (!FeatureLoader.Enabled<TapeGuardFeature>()) return;
            TapeGuardLogic.Sanitize(c_TAPE);
        }
    }
}
