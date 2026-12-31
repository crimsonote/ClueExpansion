using BepInEx.Configuration;
using ClueDetail.Core;

namespace ClueDetail.Features.Host.TimelineDensity
{
    /// <summary>
    /// 实验性：按类 cron 规则过滤剪影帧（只保留死亡帧与命中规则的常规帧）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 剪影原版每 10 分钟一帧（<c>TimelineRecorder.OnSurvivalTick</c>：<c>surviveTime % 10 == Offset</c>），
    /// 时间单位是游戏内分钟（<c>SurviveTime</c> 从 1080 = 18:00 开始；0.2.5 为 420 = 7:00）。
    /// 本功能挂 <c>TimelineRecorder.Send</c> 的 Prefix：命中规则的帧放行，其余常规帧不广播；
    /// 死亡现场帧（<c>IsKill</c>）默认总是保留。
    /// </para>
    /// <para>
    /// 规则是“类 cron”的 5 段（分 时 日 月 周），只对“分/时”求值；支持
    /// <c>*</c>、<c>*/N</c>、<c>a,b,c</c>、<c>a-b</c>。多个规则用逗号分隔，任一命中即保留。
    /// </para>
    /// </remarks>
    [PatchFeature(
        "ClueTimelineDensity",
        "实验性：按类 cron 规则过滤剪影帧（默认关）。KeepPatterns 逗号分隔多个 cron，" +
        "只保留死亡帧与命中规则的常规帧；默认只留整点帧（0 * * * *）。" +
        "另含：开局出生位置占位帧（0.2.6 为 18:00）、死亡帧仅报告时保留、清空帧内剪影。",
        defaultEnabled: false,
        side: FeatureSide.Host)]
    internal partial class TimelineDensityFeature
    {
        /// <summary>
        /// 保留规则（逗号分隔的类 cron，5 段：分 时 日 月 周；只判分/时）。
        /// </summary>
        public static ConfigEntry<string> KeepPatterns { get; private set; }

        /// <summary>死亡现场帧的保留方式：always / reported / never。</summary>
        public static ConfigEntry<string> KeepKillFrames { get; private set; }

        /// <summary>是否填充开局时刻（0.2.6 为 18:00）的出生位置占位帧。</summary>
        public static ConfigEntry<bool> SpawnFrame { get; private set; }

        /// <summary>出生位置占位帧的发送延迟（游戏秒）。</summary>
        public static ConfigEntry<int> SpawnFrameDelaySeconds { get; private set; }

        /// <summary>是否清空所有帧里的剪影（只保留物品、设备、黑暗与攻击时刻）。</summary>
        public static ConfigEntry<bool> ClearFigures { get; private set; }

        /// <summary>是否写拦截日志。</summary>
        public static ConfigEntry<bool> LogDropped { get; private set; }

        /// <summary>
        /// 是否按原版帧偏移（`TimelineRecorder.Offset`）对齐后再匹配 cron。
        /// </summary>
        public static ConfigEntry<bool> AlignToOffset { get; private set; }

        static void Bind(ConfigFile config, string section)
        {
            KeepPatterns = config.Bind(
                section,
                "KeepPatterns",
                "0 * * * *",
                "逗号分隔的类 cron 规则（5 段：分 时 日 月 周，只判分/时）。" +
                "例：`0 * * * *` = 整点；`*/30 * * * *` = 每 30 分钟；`*/10 * * * *` = 原版密度。" +
                "支持 *、*/N、a,b,c、a-b；任一规则命中即保留该常规帧。");

            KeepKillFrames = config.Bind(
                section,
                "KeepKillFrames",
                "always",
                new ConfigDescription(
                    "死亡现场帧（IsKill=true）的保留方式：\n" +
                    "· always = 总是保留（不受 KeepPatterns 限制，默认）；\n" +
                    "· reported = 仅当尸体已被报告时保留；未报告先缓存，报告后补发；\n" +
                    "· reported_masked = 未报告时命中 KeepPatterns 的帧降级为非作案幕发出" +
                    "（保留人物剪影、不显示作案高亮），报告后补发 IsKill=true 覆盖；" +
                    "未报告且未命中 KeepPatterns 的帧直接丢弃；\n" +
                    "· cron_or_reported = 命中 KeepPatterns 直接保留作案帧；未命中但已报告也保留；" +
                    "两者都不满足才不保留（未报告先缓存，报告后补发 IsKill=true）；\n" +
                    "· never = 不特殊保留，交给 KeepPatterns 决定。\n" +
                    "兼容旧 cfg 的 true/false（true→always，false→never）。",
                    new AcceptableValueList<string>("always", "reported", "reported_masked", "cron_or_reported", "never")));

            SpawnFrame = config.Bind(
                section,
                "SpawnFrame",
                false,
                "是否填充开局时刻（0.2.6 为 18:00）的占位帧：每个剪影对应开局时所有人的出生位置。\n" +
                "该帧在开局 SpawnFrameDelaySeconds 秒后再发送，给客户端留初始化时间；" +
                "时间取开局当时的 SurviveTime（0.2.6 为 1080 = 18:00）。");

            SpawnFrameDelaySeconds = config.Bind(
                section,
                "SpawnFrameDelaySeconds",
                5,
                new ConfigDescription(
                    "出生位置占位帧的发送延迟（游戏秒，0–30）。默认 5。",
                    new AcceptableValueRange<int>(0, 30)));

            ClearFigures = config.Bind(
                section,
                "ClearFigures",
                false,
                "剪影后处理：启用后清空所有帧里的剪影（Figures），物品、设备、黑暗、攻击时刻等其余字段不动。\n" +
                "包括开局出生位置占位帧（启用后该帧也只留空剪影）。");

            LogDropped = config.Bind(
                section,
                "LogDropped",
                true,
                "拦截非保留帧时写一行日志。");

            AlignToOffset = config.Bind(
                section,
                "AlignToOffset",
                true,
                "按原版帧偏移（TimelineRecorder.Offset）对齐后再匹配 cron。" +
                "原版帧是 `surviveTime % 10 == Offset`；开启后 `*/10 * * * *` 对所有局都等效“每 10 分钟一帧”。");
        }

        internal static bool ShouldLog => LogDropped == null || LogDropped.Value;

        /// <summary>热关闭：清掉未补发的死亡帧缓存。</summary>
        public static void OnDisabled()
        {
            KillFrameCache.Clear();
        }
    }
}
