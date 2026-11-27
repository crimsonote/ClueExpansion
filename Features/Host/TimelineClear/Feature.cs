using System.Collections.Generic;
using BepInEx.Configuration;
using ClueDetail.Core;
using Protocol;

namespace ClueDetail.Features.Host.TimelineClear
{
    /// <summary>
    /// 报告尸体的保证清晰区优先于未报告尸体的模糊区。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 原版客户端 <c>TimelineManager.Rebuild</c>（0.2.0 :46027-46057）里，
    /// 未报告尸体的隐藏槽（<c>_hidden</c>）优先级高于已报告尸体的保证清晰槽（<c>_removed</c>），
    /// 所以当两具尸体时间接近时，未报告尸体的模糊会把已报告尸体的清晰格吃掉。
    /// </para>
    /// <para>
    /// 服务端不能改客户端优先级，但能改帧数据：<c>TryGetHiddenWindow</c>（:232036）用
    /// <c>AttackTime</c> 决定“是否把下一格也列为候选”。把冲突尸体的帧 <c>AttackTime</c>
    /// 改到它自己的格内，客户端就只会挑它自己的格，不再碰已报告尸体的清晰格。
    /// 调查阶段开始后（报告状态已确定）重发这些帧覆盖客户端镜像。
    /// </para>
    /// </remarks>
    [PatchFeature(
        "ClueTimelineClear",
        "报告尸体的保证清晰区优先：调查阶段开始后，若未报告尸体的模糊窗口会压住已报告尸体的清晰格，重发对应击杀帧（只改 AttackTime，让模糊只落在尸体自己的格）。",
        defaultEnabled: true,
        side: FeatureSide.Host)]
    internal partial class TimelineClearFeature
    {
        /// <summary>只记日志、不重发帧（调试用）。</summary>
        public static ConfigEntry<bool> LogOnly { get; private set; }

        /// <summary>本局缓存：死亡帧 <c>Time</c> → 帧副本（调查阶段重发用）。</summary>
        private static readonly Dictionary<int, TimelineFrame> Kills = new Dictionary<int, TimelineFrame>();

        static void Bind(ConfigFile config, string section)
        {
            LogOnly = config.Bind(
                section,
                "LogOnly",
                false,
                "只记日志、不重发帧（排查冲突判定用）。");
        }

        static void OnLoaded()
        {
            Kills.Clear();
        }

        static void OnDisabled()
        {
            Kills.Clear();
        }

        /// <summary>缓存击杀帧副本（由 Capture Postfix 调）。</summary>
        internal static void Remember(TimelineFrame frame)
        {
            if (frame == null || !frame.IsKill)
            {
                return;
            }

            int time = frame.Time;
            Kills[time] = frame.Clone();
        }

        /// <summary>换局清空。</summary>
        internal static void Clear()
        {
            Kills.Clear();
        }

        private static int Mod(int value, int n)
        {
            return (value % n + n) % n;
        }

        private static int Slot(int time, int offset)
        {
            return time - Mod(time - offset, 10);
        }
    }
}
