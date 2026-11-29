using ClueDetail.Core;
using DummyClient;
using HarmonyLib;
using Protocol;
using ServerGameHostPacketHandler = Server.Game.HostPacketHandler;

namespace ClueDetail.Features.Host.TapeGuard
{
    /// <summary>
    /// 房主侧磁带过滤：<c>HostPacketHandler.Handle_C_TAPE</c>（0.2.0 :227877）的 Prefix。
    /// </summary>
    /// <remarks>
    /// 原方法签名是 <c>Handle_C_TAPE(IPacketSink session, Packet packet)</c>，
    /// 参数名必须按 <c>session</c>/<c>packet</c> 写（写 <c>c_TAPE</c> 会挂载失败，
    /// 2026-11-29 实机踩过：Harmony 报 “Parameter c_TAPE not found”）。
    /// </remarks>
    [HarmonyPatch(typeof(ServerGameHostPacketHandler), "Handle_C_TAPE")]
    internal static class TapeGuardHook
    {
        private static void Prefix(IPacketSink session, Packet packet)
        {
            if (!FeatureLoader.Enabled<TapeGuardFeature>())
            {
                return;
            }

            if (!(packet?.Pkt is C_TAPE tape))
            {
                return;
            }

            TapeGuardLogic.Sanitize(tape);
        }
    }
}
