using System.Collections.Generic;
using ClueDetail.Core;
using HarmonyLib;
using Protocol;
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

                return TimelineDensityLogic.ShouldSend(frame);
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

            // 死亡现场帧：默认总是保留。
            if (TimelineDensityFeature.KeepKillFrames == null
                || TimelineDensityFeature.KeepKillFrames.Value)
            {
                if (frame.IsKill)
                {
                    return true;
                }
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
                    $"剪影密度：拦截 t={time}（{hour:D2}:{minute:D2}，非死亡/非保留规则）。");
            }

            return keep;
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
