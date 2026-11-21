using ClueDetail.Core;
using Google.Protobuf;
using HarmonyLib;
using Protocol;
using ServerGameRoom = Server.Game.GameRoom;

namespace ClueDetail.Features.Host.DTTrap
{
    internal partial class DTTrapFeature
    {
        /// <summary>调查阶段：在原生索取正常刀杀磁带之后，追加索取陷阱磁带。</summary>
        [HarmonyPatch(typeof(ServerGameRoom), "StartDetective")]
        internal static class ReplayTrialHook
        {
            [HarmonyPostfix]
            private static void Postfix(ServerGameRoom __instance)
            {
                if (!FeatureLoader.Enabled<DTTrapFeature>()) return;

                try
                {
                    ServerGameRoom room = __instance ?? ServerGameRoom.Instance;
                    if (room == null)
                    {
                        return;
                    }

                    room.PushAfter(1000, delegate
                    {
                        try
                        {
                            DTTrapReplay.RequestTapes();
                        }
                        catch (global::System.Exception ex)
                        {
                            global::ClueDetail.Core.Log.Exception(ex, "DT陷阱回放：索取磁带失败。");
                        }
                    });
                }
                catch (global::System.Exception ex)
                {
                    global::ClueDetail.Core.Log.Exception(ex, "DT陷阱回放：调查阶段调度失败。");
                }
            }
        }

        /// <summary>给死者死亡磁带的 S_TAPE 打 TapeCount 魔数（客户端据此跳过黑影）。</summary>
        [HarmonyPatch(typeof(ServerGameRoom), nameof(ServerGameRoom.Broadcast), new[] { typeof(IMessage), typeof(int) })]
        internal static class ReplayMarkerHook
        {
            [HarmonyPrefix]
            private static void Prefix(IMessage packet)
            {
                if (!FeatureLoader.Enabled<DTTrapFeature>()) return;
                if (!(packet is S_TAPE tape)) return;
                if (DTTrapReplay.VictimKey == 0 || tape.RecordTime != DTTrapReplay.VictimKey) return;

                tape.TapeCount = ReplaySentinel.TapeMarker;
            }
        }
    }
}
