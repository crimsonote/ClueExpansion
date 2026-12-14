using System.Collections.Generic;
using ClueDetail.Core;
using HarmonyLib;
using Protocol;
using ServerGameRoom = Server.Game.GameRoom;
using ServerTimelineRecorder = Server.Game.TimelineRecorder;

namespace ClueDetail.Features.Host.TimelineDensity
{
    internal partial class TimelineDensityFeature
    {
        /// <summary>
        /// 挂在 <c>TimelineRecorder.Send</c>（0.2.0 :232468，private）上的剪影帧过滤。
        /// </summary>
        /// <remarks>
        /// Prefix 返回 false 只跳过本次广播（<c>Send</c> 只做 <c>Replicator.Participants</c>），
        /// 不影响 <c>Capture</c>/帧内容/其他裁剪逻辑。
        /// </remarks>
        [HarmonyPatch(typeof(ServerTimelineRecorder), "Send")]
        internal static class Hook
        {
            private static bool Prefix(TimelineFrame frame)
            {
                if (!FeatureLoader.Enabled<TimelineDensityFeature>())
                {
                    return true;
                }

                // 死亡帧按模式分流：reported = 严格缓存；reported_masked = 命中 cron 时降级为非作案幕。
                if (frame != null && frame.IsKill)
                {
                    string mode = TimelineDensityLogic.KillMode();
                    if (mode == "reported" && !TimelineDensityLogic.IsKillReported(frame))
                    {
                        KillFrameCache.Stash(frame);
                        return false;
                    }

                    if (mode == "reported_masked" && !TimelineDensityLogic.IsKillReported(frame))
                    {
                        if (TimelineDensityLogic.MatchesKeepPatterns(frame))
                        {
                            // 命中 KeepPatterns：降级为普通幕发出（保留人物剪影，去掉作案高亮）。
                            // 同时缓存 IsKill=true 副本，尸体报告后补发覆盖。
                            KillFrameCache.Stash(frame.Clone());
                            frame.IsKill = false;

                            if (TimelineDensityFeature.ShouldLog)
                            {
                                global::ClueDetail.Core.Log.Info(
                                    $"剪影密度：未报告死亡帧 t={frame.Time} 命中 KeepPatterns，降级为非作案幕。");
                            }
                        }
                        else
                        {
                            // 未报告且未命中 KeepPatterns：不出现在剪影列表。
                            if (TimelineDensityFeature.ShouldLog)
                            {
                                global::ClueDetail.Core.Log.Info(
                                    $"剪影密度：丢弃未报告死亡帧 t={frame.Time}（未命中 KeepPatterns）。");
                            }

                            return false;
                        }
                    }
                    if (mode == "cron_or_reported" && !TimelineDensityLogic.IsKillReported(frame))
                    {
                        if (TimelineDensityLogic.MatchesKeepPatterns(frame))
                        {
                            // 命中 KeepPatterns：直接保留作案帧（不降级、不缓存）。
                        }
                        else
                        {
                            // 未命中且未报告：缓存，报告后补发；本次不发出。
                            KillFrameCache.Stash(frame);
                            if (TimelineDensityFeature.ShouldLog)
                            {
                                global::ClueDetail.Core.Log.Info(
                                    $"剪影密度：未报告死亡帧 t={frame.Time} 未命中 KeepPatterns，缓存待报告补发。");
                            }
                            return false;
                        }
                    }
                }

                if (!TimelineDensityLogic.ShouldSend(frame))
                {
                    return false;
                }

                TimelineDensityLogic.PostProcess(frame);
                return true;
            }
        }
    }

    /// <summary>
    /// 剪影帧保留判定 + 类 cron 解析。
    /// </summary>
    internal static class TimelineDensityLogic
    {
        private static string _cachedRaw;

        private static List<string[]> _cachedPatterns;

        /// <summary>
        /// 该帧是否放行。死亡帧按开关保留；其余帧命中任一 cron 规则才放行。
        /// </summary>
        internal static bool ShouldSend(TimelineFrame frame)
        {
            if (frame == null)
            {
                return true;
            }

            // 死亡现场帧：always = 总是保留；reported = 仅尸体已报告时保留；never = 交给 cron。
            if (frame.IsKill)
            {
                string killMode = KillMode();
                if (killMode == "always")
                {
                    return true;
                }

                if (killMode == "reported")
                {
                    if (IsKillReported(frame))
                    {
                        return true;
                    }

                    if (TimelineDensityFeature.ShouldLog)
                    {
                        global::ClueDetail.Core.Log.Info(
                            $"剪影密度：拦截死亡帧 t={frame.Time}（尸体尚未报告）。");
                    }

                    return false;
                }

                if (killMode == "reported_masked")
                {
                    // 已报告 → 正常死亡帧；未报告的降级/丢弃已在 Hook 里处理。
                    return IsKillReported(frame);
                }

                if (killMode == "cron_or_reported")
                {
                    return IsKillReported(frame) || MatchesKeepPatterns(frame);
                }
            }

            return MatchesKeepPatterns(frame);
        }

        /// <summary>只按 KeepPatterns（类 cron）判定，不含死亡帧特判。</summary>
        internal static bool MatchesKeepPatterns(TimelineFrame frame)
        {
            if (frame == null)
            {
                return true;
            }

            int time = frame.Time;
            int offset = 0;
            if (TimelineDensityFeature.AlignToOffset == null
                || TimelineDensityFeature.AlignToOffset.Value)
            {
                offset = ServerTimelineRecorder.Instance != null
                    ? ServerTimelineRecorder.Instance.Offset
                    : 0;
                if (offset < 0)
                {
                    offset = 0;
                }
            }

            int aligned = time - offset;
            int minute = ((aligned % 60) + 60) % 60;
            int hour = (((aligned / 60) % 24) + 24) % 24;

            List<string[]> patterns = GetPatterns();
            bool keep = false;
            for (int i = 0; i < patterns.Count; i++)
            {
                if (Matches(patterns[i], minute, hour))
                {
                    keep = true;
                    break;
                }
            }

            if (!keep && TimelineDensityFeature.ShouldLog)
            {
                global::ClueDetail.Core.Log.Info(
                    $"剪影密度：拦截 t={time}（{hour:D2}:{minute:D2}，未命中保留规则）。");
            }

            return keep;
        }

        /// <summary>清空剪影的后处理（放行之后、原版广播之前执行）。</summary>
        internal static void PostProcess(TimelineFrame frame)
        {
            if (frame == null)
            {
                return;
            }

            if (TimelineDensityFeature.ClearFigures == null
                || !TimelineDensityFeature.ClearFigures.Value)
            {
                return;
            }

            frame.Figures.Clear();
        }

        /// <summary>解析 <c>KeepKillFrames</c> 三值；兼容旧 cfg 的 true/false。</summary>
        internal static string KillMode()
        {
            string raw = TimelineDensityFeature.KeepKillFrames != null
                ? TimelineDensityFeature.KeepKillFrames.Value
                : "always";

            string value = (raw ?? string.Empty).Trim().ToLowerInvariant();
            if (value == "reported")
            {
                return "reported";
            }

            if (value == "reported_masked")
            {
                return "reported_masked";
            }

            if (value == "cron_or_reported")
            {
                return "cron_or_reported";
            }

            if (value == "never" || value == "false" || value == "0" || value == "off")
            {
                return "never";
            }

            return "always";
        }

        /// <summary>该死亡帧对应的尸体是否已经报告（按 DeadTime 匹配 <c>GameRoom.CorpseMetas</c>）。</summary>
        internal static bool IsKillReported(TimelineFrame frame)
        {
            ServerGameRoom room = ServerGameRoom.Instance;
            if (room == null || room.CorpseMetas == null)
            {
                return false;
            }

            foreach (var meta in room.CorpseMetas.Values)
            {
                if (meta != null && meta.DeadTime == frame.Time && meta.IsReport)
                {
                    return true;
                }
            }

            return false;
        }

        private static List<string[]> GetPatterns()
        {
            string raw = TimelineDensityFeature.KeepPatterns != null
                ? TimelineDensityFeature.KeepPatterns.Value
                : string.Empty;

            if (_cachedPatterns != null && raw == _cachedRaw)
            {
                return _cachedPatterns;
            }

            _cachedRaw = raw;
            _cachedPatterns = new List<string[]>();

            if (string.IsNullOrEmpty(raw))
            {
                return _cachedPatterns;
            }

            foreach (string piece in raw.Split(','))
            {
                string trimmed = piece.Trim();
                if (trimmed.Length == 0)
                {
                    continue;
                }

                string[] parts = trimmed.Split(' ');
                var fields = new List<string>();
                foreach (string p in parts)
                {
                    if (p.Length > 0)
                    {
                        fields.Add(p);
                    }
                }

                if (fields.Count < 2)
                {
                    global::ClueDetail.Core.Log.Warn(
                        $"剪影密度：cron 规则 `{trimmed}` 字段不足（至少 分 时），已忽略。");
                    continue;
                }

                _cachedPatterns.Add(new[] { fields[0], fields[1] });
            }

            return _cachedPatterns;
        }

        private static bool Matches(string[] pattern, int minute, int hour)
        {
            return FieldMatches(pattern[0], minute, 0, 59)
                && FieldMatches(pattern[1], hour, 0, 23);
        }

        /// <summary>
        /// 单字段匹配：*、*/N、a,b、a-b、a-b/N、数字。
        /// </summary>
        private static bool FieldMatches(string field, int value, int min, int max)
        {
            if (string.IsNullOrEmpty(field) || field == "*")
            {
                return true;
            }

            foreach (string item in field.Split(','))
            {
                if (ItemMatches(item.Trim(), value, min, max))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ItemMatches(string item, int value, int min, int max)
        {
            if (item == "*")
            {
                return true;
            }

            string range = item;
            int step = 1;
            int slash = item.IndexOf('/');
            if (slash >= 0)
            {
                range = item.Substring(0, slash);
                if (!int.TryParse(item.Substring(slash + 1), out step) || step <= 0)
                {
                    return false;
                }
            }

            if (range == "*")
            {
                return (value - min) % step == 0;
            }

            int dash = range.IndexOf('-');
            if (dash > 0)
            {
                if (!int.TryParse(range.Substring(0, dash), out int from)
                    || !int.TryParse(range.Substring(dash + 1), out int to)
                    || from > to)
                {
                    return false;
                }

                return value >= from && value <= to && (value - from) % step == 0;
            }

            return int.TryParse(range, out int single) && single == value;
        }
    }
}
