using System.Collections.Generic;
using System.Reflection;
using ClueDetail.Core;
using HarmonyLib;
using Protocol;

namespace ClueDetail.Features.Client.TrapReplay
{
    /// <summary>
    /// 客户端兜底：服务端原生改写失败时，让「死者死亡磁带」不要给死者套黑影。
    /// </summary>
    /// <remarks>
    /// 原版 <c>RecordManager.BeginTape</c> 把磁带第一条 Spawn 的玩家当成“黑”，并调用
    /// <c>ChangeSilhouette(true)</c>。我们用服务端在 <c>S_TAPE.TapeCount</c> 里写的魔数识别
    /// 本模块的死者磁带，只对这些磁带还原剪影；捉迷藏回放的磁带没有魔数，完全不受影响。
    /// 正常情况下服务端已经原生改写首帧，不会打魔数；本功能默认关闭，仅作兜底。
    /// </remarks>
    [PatchFeature(
        "ClueTrapReplay",
        "客户端兜底：仅当服务端原生改写失败时，对 DT 陷阱的“死者死亡磁带”跳过原版黑影遮罩。" +
        "默认关闭；捉迷藏回放的磁带不受影响。需服务端开 ReplayVictimTape。",
        defaultEnabled: false,
        side: FeatureSide.Client)]
    internal partial class ClueTrapReplayFeature
    {
        private static readonly HashSet<int> MarkedKeys = new HashSet<int>();
        private static readonly HashSet<List<SnapShot>> MarkedTapes = new HashSet<List<SnapShot>>();

        private static void Reset()
        {
            MarkedKeys.Clear();
            MarkedTapes.Clear();
        }

        /// <summary>收到带魔数的 S_TAPE：记下 key。</summary>
        [HarmonyPatch]
        internal static class TapeMarkHook
        {
            private static bool Prepare()
            {
                return AccessTools.TypeByName("PacketHandler") != null;
            }

            [HarmonyTargetMethod]
            private static MethodBase Target()
            {
                return AccessTools.Method(AccessTools.TypeByName("PacketHandler"), "Handle_S_TAPE");
            }

            [HarmonyPrefix]
            private static void Prefix(global::Packet packet)
            {
                if (!FeatureLoader.Enabled<ClueTrapReplayFeature>()) return;
                if (packet == null || !(packet.Pkt is S_TAPE tape)) return;
                if (tape.TapeCount != ReplaySentinel.TapeMarker) return;

                MarkedKeys.Add(tape.RecordTime);
            }
        }

        /// <summary>该 key 的磁带进入播放列表：按引用记下，供 BeginTape 判断。</summary>
        [HarmonyPatch(typeof(RecordManager), "AddPlayTape")]
        internal static class AddTapeHook
        {
            [HarmonyPostfix]
            private static void Postfix(int recordTime, List<SnapShot> tape)
            {
                if (!FeatureLoader.Enabled<ClueTrapReplayFeature>()) return;
                if (tape == null || !MarkedKeys.Contains(recordTime)) return;

                MarkedTapes.Add(tape);
            }
        }

        /// <summary>开始播放磁带：如果是死者磁带，撤销黑影。</summary>
        [HarmonyPatch(typeof(RecordManager), "BeginTape")]
        internal static class BeginTapeHook
        {
            [HarmonyPostfix]
            private static void Postfix(RecordManager __instance)
            {
                if (!FeatureLoader.Enabled<ClueTrapReplayFeature>()) return;

                var session = Traverse.Create(__instance).Field("_session")
                    .GetValue<List<List<SnapShot>>>();
                int index = Traverse.Create(__instance).Field("_tapeIndex").GetValue<int>();
                if (session == null || index < 0 || index >= session.Count)
                {
                    return;
                }

                List<SnapShot> tape = session[index];
                if (tape == null || !MarkedTapes.Contains(tape))
                {
                    return;
                }

                int blackId = Traverse.Create(__instance).Field("_blackId").GetValue<int>();
                if (blackId == 0)
                {
                    return;
                }

                var player = Managers.Player.GetPlayerCache(blackId);
                player?.ChangeSilhouette(false, 0f);
            }
        }

        /// <summary>回放结束/换局：清掉标记。</summary>
        [HarmonyPatch(typeof(RecordManager), nameof(RecordManager.Clear))]
        internal static class ClearHook
        {
            [HarmonyPostfix]
            private static void Postfix()
            {
                if (!FeatureLoader.Enabled<ClueTrapReplayFeature>()) return;
                Reset();
            }
        }
    }
}
