using System.Collections.Generic;
using BepInEx.Configuration;
using ClueDetail.Core;

namespace ClueDetail.Features.Host.TrapSilhouette
{
    /// <summary>
    /// 机关死亡（DT 陷阱）的剪影帧：不显示凶手出刀，改回当事人真实剪影。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 0.2.0 的 <c>TimelineRecorder.Capture</c> 把 <c>black</c>（机关死亡时传的是真实黑）
    /// 的剪影标成 <c>Killer=true</c> + <c>State=Attack</c> + 手持刀，于是剪影里会出现
    /// “黑在机关处出刀”。本功能在帧副本上把这些标记清掉，保留受害者的倒地剪影。
    /// </para>
    /// <para>
    /// 判定只认 <see cref="ClueDetail.Features.Host.DTTrap.Death"/> 登记的机关致死记录，
    /// 普通黑刀击杀完全不动。
    /// </para>
    /// </remarks>
    [PatchFeature(
        "ClueTrapSilhouette",
        "机关死亡（水池/法阵/黑洞）的剪影帧不播放凶手出刀动画，改为当事人真实倒地剪影；红标保留。",
        defaultEnabled: true,
        side: FeatureSide.Host)]
    internal partial class TrapSilhouetteFeature
    {
        /// <summary>当前对局内“机关致死”的玩家 id → 死亡时刻（游戏分钟）。</summary>
        private static readonly Dictionary<int, int> TrapDeaths = new Dictionary<int, int>();

        static void Bind(ConfigFile config, string section)
        {
            // 本功能没有额外子配置；段开关即总开关。
        }

        static void OnLoaded()
        {
            TrapDeaths.Clear();
        }

        static void OnDisabled()
        {
            TrapDeaths.Clear();
        }

        /// <summary>换局时清空机关致死登记，避免下局同一玩家在 ±10 秒内被普通刀杀时被误判成机关死。</summary>
        internal static void Reset()
        {
            TrapDeaths.Clear();
        }

        /// <summary>机关触发死亡时登记（由 DTTrap/Death.Trigger 调）。</summary>
        internal static void Remember(int playerId, int surviveTime)
        {
            if (playerId <= 0)
            {
                return;
            }

            TrapDeaths[playerId] = surviveTime;
        }

        /// <summary>该玩家最近一次死亡是否由机关造成（死亡时刻 ±10 秒容差；SurviveTime 是整数秒）。</summary>
        internal static bool IsTrapDeath(int playerId, int deadTime)
        {
            return TrapDeaths.TryGetValue(playerId, out int t)
                && global::System.Math.Abs(t - deadTime) <= 10;
        }
    }
}
