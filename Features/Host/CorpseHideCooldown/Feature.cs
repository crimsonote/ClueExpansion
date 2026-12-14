using BepInEx.Configuration;
using ClueDetail.Core;

namespace ClueDetail.Features.Host.CorpseHideCooldown
{
    /// <summary>
    /// 尸体翻出冷却的**扩展**：原版 0.2.3 热修（2026-12-11）已内置「翻出后按尸体冷却」，
    /// 本模块默认关闭，只在需要额外延长时启用。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 原版行为（0.2.3 热修，<c>Server.Game/Corpse.cs</c>）：尸体被翻出时 <c>Surface</c> 写
    /// <c>_trickReadyTime = now + (CorpseRevealMs + 3000) / 1000</c>；<c>Player.UseCorpseDeadlyTrick</c>
    /// 用 <c>Corpse.IsTrickCooling</c> 拒绝。冷却时长由藏尸点决定（水池/柜子 3 秒、法阵 4.1 秒、
    /// 黑洞 6.1 秒），客户端另有同公式的本地镜像用于输入门控。
    /// </para>
    /// <para>
    /// 本模块不重复实现判定：只在原版 <c>Surface</c> 的 Postfix 里把官方冷却值再加
    /// <c>ExtraSeconds</c>；判定位置仍是原版的 <c>Player.UseCorpseDeadlyTrick</c>。
    /// </para>
    /// <para>
    /// 纯服务端（Host），不新增自定义协议或客户端表现；<c>ExtraSeconds = 0</c> 时功能空转。
    /// </para>
    /// </remarks>
    [PatchFeature(
        "ClueCorpseHideCooldown",
        "尸体翻出冷却（扩展，默认关闭）：原版 0.2.3 热修已内置「翻出后按尸体冷却（翻出动画时长 + 3 秒）」；" +
        "本模块只在其之上追加额外的禁藏秒数，0 = 完全使用原版。纯服务端，不新增客户端表现。",
        defaultEnabled: false,
        side: FeatureSide.Host)]
    internal partial class CorpseHideCooldownFeature
    {
        /// <summary>在原版冷却之上额外延长的秒数（0 = 只使用原版冷却）。</summary>
        public static ConfigEntry<int> ExtraSeconds { get; private set; }

        /// <summary>官方拒绝时是否给操作者本人发原版失败音。</summary>
        public static ConfigEntry<bool> DenySfx { get; private set; }

        public static void Bind(ConfigFile config, string section)
        {
            ExtraSeconds = config.Bind(
                section,
                "ExtraSeconds",
                0,
                new ConfigDescription(
                    "在原版「翻出动画时长 + 3 秒」冷却之上额外延长的秒数（每具尸体独立计时）。\n" +
                    "0 = 完全使用原版冷却（功能空转）；>0 = 原版冷却 + 本值。\n" +
                    "原版冷却时长由藏尸点决定：水池/柜子 3 秒、法阵 4.1 秒、黑洞 6.1 秒。\n" +
                    "改完立即生效，不必重启。",
                    new AcceptableValueRange<int>(0, 600)));

            DenySfx = config.Bind(
                section,
                "DenySfx",
                false,
                "官方冷却期内藏尸被拒时，是否给操作者本人播放原版失败音（ESoundType.FailedSfx）。\n" +
                "只发给他自己，未装本模块的客户端也能正常播放。默认关闭。");
        }

        /// <summary>额外延长的秒数（未绑定时按 0 处理 = 关闭）。</summary>
        internal static int ExtraValue => ExtraSeconds == null ? 0 : ExtraSeconds.Value;

        /// <summary>是否播放失败音。</summary>
        internal static bool DenySfxValue => DenySfx != null && DenySfx.Value;
    }
}
