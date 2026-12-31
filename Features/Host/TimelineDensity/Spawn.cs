using System.Collections.Generic;
using ClueDetail.Core;
using HarmonyLib;
using Protocol;
using ServerGamePlayer = Server.Game.Player;
using ServerGameRoom = Server.Game.GameRoom;
using ServerTimeManager = Server.Game.TimeManager;
using ServerTimelineRecorder = Server.Game.TimelineRecorder;

namespace ClueDetail.Features.Host.TimelineDensity
{
    internal partial class TimelineDensityFeature
    {
        /// <summary>开局：记录出生位置，并安排延迟发送“开局时刻”占位帧（0.2.6 起为 18:00）。</summary>
        [HarmonyPatch(typeof(ServerGameRoom), "StartSurvive")]
        internal static class StartSurviveHook
        {
            private static void Postfix(ServerGameRoom __instance)
            {
                if (!FeatureLoader.Enabled<TimelineDensityFeature>())
                {
                    return;
                }

                SpawnFrameLogic.OnStartSurvive(__instance);
            }
        }

        /// <summary>生存阶段每秒 tick：到点后发送占位帧。</summary>
        [HarmonyPatch(typeof(ServerTimelineRecorder), nameof(ServerTimelineRecorder.OnSurvivalTick),
            new[] { typeof(int) })]
        internal static class SpawnTickHook
        {
            private static void Postfix(int surviveTime)
            {
                if (!FeatureLoader.Enabled<TimelineDensityFeature>())
                {
                    return;
                }

                SpawnFrameLogic.Tick(surviveTime);
            }
        }
    }

    /// <summary>
    /// 开局出生位置占位帧：开局缓存所有活人的出生位置，延迟若干秒后直接广播。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 时间取 <c>StartSurvive</c> 当时的 <c>TimeManager.SurviveTime</c>；
    /// 0.2.6 起开局时钟为 1080 = 18:00（0.2.5 为 420 = 7:00）。
    /// 发送延迟用 <c>OnSurvivalTick</c> 的秒数判断，不依赖 <c>PushAfter</c>；
    /// 暂停期间 tick 不推进，延迟也会顺延。
    /// </para>
    /// <para>
    /// ⚠️ 直接构造 <c>S_TIMELINE_FRAME</c> 走 <c>Replicator.Participants</c>，
    /// 绕过 <c>TimelineRecorder.Send</c> ⇒ 不受密度过滤影响，也不会被 Send 的后处理二次处理；
    /// <c>ClearFigures</c> 开启时这里自己清空。
    /// </para>
    /// </remarks>
    internal static class SpawnFrameLogic
    {
        private static readonly List<TimelineFigure> Figures = new List<TimelineFigure>();

        private static int _frameTime = -1;

        private static int _sendAt = -1;

        private static bool _armed;

        private static bool _sent;

        internal static void OnStartSurvive(ServerGameRoom room)
        {
            KillFrameCache.Clear();     // 换局：丢掉上一局未报告的死亡帧
            Figures.Clear();
            _frameTime = -1;
            _sendAt = -1;
            _armed = false;
            _sent = false;

            if (TimelineDensityFeature.SpawnFrame == null || !TimelineDensityFeature.SpawnFrame.Value)
            {
                return;
            }

            if (room == null)
            {
                return;
            }

            ServerTimeManager time = ServerTimeManager.Instance;
            _frameTime = time != null ? time.SurviveTime : 1080;

            int delay = TimelineDensityFeature.SpawnFrameDelaySeconds != null
                ? TimelineDensityFeature.SpawnFrameDelaySeconds.Value
                : 5;
            _sendAt = _frameTime + System.Math.Max(0, delay);

            for (int i = 0; i < room.AlivePlayers.Count; i++)
            {
                ServerGamePlayer player = room.AlivePlayers[i];
                if (player == null || player.PublicInfo == null)
                {
                    continue;
                }

                Figures.Add(new TimelineFigure
                {
                    Type = ETimelineFigure.FigureAlive,
                    Pos = player.PublicInfo.Pos.Clone(),
                    LookLeft = player.PublicInfo.LookLeft,
                    State = EPlayerState.Idle,
                    HandItemId = -1,
                });
            }

            _armed = true;
        }

        internal static void Tick(int surviveTime)
        {
            if (!_armed || _sent)
            {
                return;
            }

            if (surviveTime < _sendAt)
            {
                return;
            }

            _sent = true;
            Send();
        }

        private static void Send()
        {
            ServerGameRoom room = ServerGameRoom.Instance;
            if (room == null || room.State != EGameState.Survive)
            {
                return;
            }

            ServerTimelineRecorder recorder = ServerTimelineRecorder.Instance;
            if (recorder == null || recorder.Offset < 0)
            {
                return;
            }

            TimelineFrame frame = new TimelineFrame
            {
                Time = _frameTime,
                IsKill = false,
            };

            bool clear = TimelineDensityFeature.ClearFigures != null
                && TimelineDensityFeature.ClearFigures.Value;
            if (!clear)
            {
                for (int i = 0; i < Figures.Count; i++)
                {
                    frame.Figures.Add(Figures[i]);
                }
            }

            Server.Game.Replicator.Participants(new S_TIMELINE_FRAME
            {
                Offset = recorder.Offset,
                Frame = frame,
            });

            int hour = _frameTime / 60;
            int minute = _frameTime % 60;
            global::ClueDetail.Core.Log.Info(
                $"剪影密度：已发送 {hour:D2}:{minute:D2} 出生位置占位帧 t={_frameTime}，剪影 {frame.Figures.Count} 个。");
        }
    }
}
