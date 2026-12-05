using System.Collections.Generic;
using ClueDetail.Core;
using HarmonyLib;
using Protocol;
using ServerGameRoom = Server.Game.GameRoom;

namespace ClueDetail.Features.Host.TimelineDensity
{
    internal partial class TimelineDensityFeature
    {
        /// <summary>
        /// 尸体报告完成：把该尸体对应的缓存死亡帧补发出去。
        /// </summary>
        /// <remarks>
        /// <c>GameRoom.FinalizeCorpseForensics(corpseId, isReport, discoverdDone)</c>（public）
        /// 在报告完成 / 结算物证时调用；只有 <c>isReport=true</c> 时才补发。
        /// </remarks>
        [HarmonyPatch(typeof(ServerGameRoom), nameof(ServerGameRoom.FinalizeCorpseForensics),
            new[] { typeof(int), typeof(bool), typeof(bool) })]
        internal static class KillFrameReportHook
        {
            private static void Postfix(int corpseId, bool isReport)
            {
                if (!FeatureLoader.Enabled<TimelineDensityFeature>())
                {
                    return;
                }

                if (!isReport)
                {
                    return;
                }

                KillFrameCache.OnReported(corpseId);
            }
        }
    }

    /// <summary>
    /// <c>reported</c> 模式下未报告死亡帧的临时缓存：按死亡时刻暂存，报告后补发。
    /// </summary>
    /// <remarks>
    /// 死亡帧在 <c>OnMurder</c> 时发送，此时尸体尚未报告 ⇒ 先压住；等
    /// <c>FinalizeCorpseForensics(..., isReport: true)</c> 时按
    /// <c>CorpseMetas[corpseId].DeadTime</c> 找到对应帧，再用
    /// <c>Replicator.Participants(S_TIMELINE_FRAME)</c> 补发。
    /// 一直未报告的尸体其帧在换局时清空。
    /// </remarks>
    internal static class KillFrameCache
    {
        private static readonly Dictionary<int, TimelineFrame> Pending =
            new Dictionary<int, TimelineFrame>();

        internal static void Stash(TimelineFrame frame)
        {
            if (frame == null)
            {
                return;
            }

            Pending[frame.Time] = frame;
        }

        internal static void OnReported(int corpseId)
        {
            ServerGameRoom room = ServerGameRoom.Instance;
            if (room == null || room.CorpseMetas == null)
            {
                return;
            }

            if (!room.CorpseMetas.TryGetValue(corpseId, out var meta) || meta == null)
            {
                return;
            }

            if (!Pending.TryGetValue(meta.DeadTime, out TimelineFrame frame) || frame == null)
            {
                return;
            }

            Pending.Remove(meta.DeadTime);

            if (TimelineDensityFeature.ClearFigures != null && TimelineDensityFeature.ClearFigures.Value)
            {
                frame.Figures.Clear();
            }

            Server.Game.TimelineRecorder recorder = Server.Game.TimelineRecorder.Instance;
            if (recorder == null || recorder.Offset < 0)
            {
                return;
            }

            Server.Game.Replicator.Participants(new S_TIMELINE_FRAME
            {
                Offset = recorder.Offset,
                Frame = frame,
            });

            global::ClueDetail.Core.Log.Info(
                $"剪影密度：尸体 {corpseId} 已报告，补发死亡帧 t={meta.DeadTime}。");
        }

        internal static void Clear()
        {
            Pending.Clear();
        }
    }
}
