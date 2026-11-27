using System.Collections.Generic;
using ClueDetail.Core;
using HarmonyLib;
using Protocol;
using ServerDeviceManager = Server.Game.DeviceManager;
using ServerGameRoom = Server.Game.GameRoom;
using ServerTimelineRecorder = Server.Game.TimelineRecorder;

namespace ClueDetail.Features.Host.TimelineClear
{
    internal partial class TimelineClearFeature
    {
        /// <summary>缓存击杀帧（Capture 是帧进入客户端的唯一出口之前）。</summary>
        [HarmonyPatch(typeof(ServerTimelineRecorder), "Capture",
            new[] { typeof(int), typeof(Server.Game.Player), typeof(Server.Game.Player) })]
        internal static class CaptureHook
        {
            [HarmonyPostfix]
            private static void Postfix(TimelineFrame __result)
            {
                if (!FeatureLoader.Enabled<TimelineClearFeature>())
                {
                    return;
                }

                try
                {
                    TimelineClearFeature.Remember(__result);
                }
                catch (global::System.Exception ex)
                {
                    global::ClueDetail.Core.Log.Exception(ex, "时间线清晰优先：缓存击杀帧失败。");
                }
            }
        }

        /// <summary>调查阶段开始：报告状态已定，重发冲突帧。</summary>
        [HarmonyPatch(typeof(ServerGameRoom), "StartDetective")]
        internal static class DetectiveHook
        {
            [HarmonyPostfix]
            private static void Postfix()
            {
                if (!FeatureLoader.Enabled<TimelineClearFeature>())
                {
                    return;
                }

                try
                {
                    ResendConflicts();
                }
                catch (global::System.Exception ex)
                {
                    global::ClueDetail.Core.Log.Exception(ex, "时间线清晰优先：重发冲突帧失败。");
                }
            }
        }

        private static void ResendConflicts()
        {
            ServerTimelineRecorder recorder = ServerTimelineRecorder.Instance;
            ServerGameRoom room = ServerGameRoom.Instance;
            ServerDeviceManager dm = ServerDeviceManager.Instance;
            if (recorder == null || recorder.Offset < 0 || room == null || dm == null || dm.Corpses == null)
            {
                return;
            }

            int offset = recorder.Offset;

            // 已报告尸体：保证清晰的前后两格（自己格 + 下一格）。
            var clear = new HashSet<int>();
            // 未报告尸体：死亡时刻 → 帧。
            var unreported = new List<(int victimId, int deadTime)>();
            for (int i = 0; i < dm.Corpses.Count; i++)
            {
                Server.Game.Corpse corpse = dm.Corpses[i];
                if (corpse == null)
                {
                    continue;
                }

                int deadTime = room.GetCorpseDeadTime(corpse.ID);
                if (deadTime <= 0)
                {
                    continue;
                }

                bool reported = Traverse.Create(corpse).Field("_isReport").GetValue<bool>();
                int slot = Slot(deadTime, offset);
                if (reported)
                {
                    clear.Add(slot);
                    clear.Add(slot + 10);
                }
                else
                {
                    unreported.Add((corpse.ID, deadTime));
                }
            }

            if (clear.Count == 0 || unreported.Count == 0)
            {
                return;
            }

            int resent = 0;
            for (int i = 0; i < unreported.Count; i++)
            {
                (int victimId, int deadTime) = unreported[i];
                int num3 = Slot(deadTime, offset);
                int num4 = (num3 == deadTime) ? deadTime : num3 + 10;

                bool conflict = clear.Contains(num4) || clear.Contains(num3);

                // 只处理“下一格冲突、自己格不冲突”的情况：改 AttackTime 就能把候选缩到自己格。
                if (!clear.Contains(num4) || clear.Contains(num3))
                {
                    continue;
                }

                if (!Kills.TryGetValue(deadTime, out TimelineFrame frame) || frame == null)
                {
                    global::ClueDetail.Core.Log.Info(
                        $"时间线清晰优先：未报告尸体 #{victimId}（{deadTime}）与报告清晰区冲突，但没有缓存的帧，跳过。");
                    continue;
                }

                if (LogOnly != null && LogOnly.Value)
                {
                    global::ClueDetail.Core.Log.Info(
                        $"时间线清晰优先[LogOnly]：未报告尸体 #{victimId}（{deadTime}）候选 {num3}/{num4} 与清晰区冲突，应改 AttackTime={num3}。");
                    continue;
                }

                TimelineFrame copy = frame.Clone();
                copy.AttackTime = num3;
                Server.Game.Replicator.Participants(new Protocol.S_TIMELINE_FRAME
                {
                    Offset = offset,
                    Frame = copy
                });
                resent++;
                global::ClueDetail.Core.Log.Info(
                    $"时间线清晰优先：未报告尸体 #{victimId}（{deadTime}）重发帧，AttackTime={num3}，避免覆盖报告尸体清晰格。");
            }

            if (resent > 0)
            {
                global::ClueDetail.Core.Log.Info($"时间线清晰优先：重发 {resent} 帧。");
            }
        }
    }
}
