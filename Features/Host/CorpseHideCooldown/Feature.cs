using BepInEx.Configuration;
using ClueDetail.Core;

namespace ClueDetail.Features.Host.CorpseHideCooldown
{
    /// <summary>
    /// 尸体翻出冷却：一具尸体被从隐藏点翻出后，短时间内不允许再次被丢入隐藏点。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 纯服务端（Host）拦截，不新增任何自定义协议或客户端表现：命中时只是不广播原版
    /// <c>S_DEADLY_TRICK</c>，装了与没装本模块的客户端表现一致 —— 都是「这次藏尸没发生」。
    /// </para>
    /// <para>
    /// 为什么在好几个点重复拦：<c>Corpse.HideInto</c>（0.2.2 Server.Game/Corpse.cs:204）是最终收口，
    /// 但黑洞 / 柜子的 <c>StoreExistingCorpse</c> 在它前后还有副作用
    /// （<c>Warp.SetCorpseHidden</c>、柜子弹出旧尸体 / 踢出藏柜玩家），只拦收口会留下半状态。
    /// 详见 <c>Logic.TryBlock</c> 与 <c>Patch</c> 各补丁的注释。
    /// </para>
    /// <para>
    /// 计时用 <c>TimeManager.SurviveTime</c>（整数秒），与本模块其余 CD 同源；
    /// 允许 1 秒的整数秒误差（实际拦截 4~5 秒）。改 <c>.cfg</c> 立即生效，不必重启。
    /// </para>
    /// <para>
    /// 冷却**不是**从服务端 <c>Surface</c> 那一刻开始，而是等客户端翻出动画播完、
    /// 尸体真正出现在场上后才开始：各路径的动画时长不同，所以按路径分别配置
    /// <c>StartDelay*Seconds</c>（见 <c>Logic.StartDelayFor</c> 的动画依据）。
    /// </para>
    /// </remarks>
    [PatchFeature(
        "ClueCorpseHideCooldown",
        "尸体翻出冷却（实验性，默认关闭）：一具尸体被从隐藏点（水池/法阵/柜子/黑洞）翻出后，" +
        "等该路径的翻出动画播完、尸体真正出现在场上，再开始计算 N 秒禁藏；每具尸体独立计时。" +
        "纯服务端拦截，不新增客户端表现。",
        defaultEnabled: false,
        side: FeatureSide.Host)]
    internal partial class CorpseHideCooldownFeature
    {
        /// <summary>翻出后的禁藏秒数（游戏秒；0 = 关闭）。</summary>
        public static ConfigEntry<int> CooldownSeconds { get; private set; }

        /// <summary>水池：翻出后等多少秒再开始计冷却（客户端无浮现协程）。</summary>
        public static ConfigEntry<int> StartDelayPondSeconds { get; private set; }

        /// <summary>法阵：翻出后等多少秒再开始计冷却（客户端 <c>CoSummonReveal</c> 约 1.1 秒）。</summary>
        public static ConfigEntry<int> StartDelayOccultSeconds { get; private set; }

        /// <summary>柜子：翻出后等多少秒再开始计冷却（客户端无浮现协程）。</summary>
        public static ConfigEntry<int> StartDelayCabinetSeconds { get; private set; }

        /// <summary>黑洞：翻出后等多少秒再开始计冷却（客户端 <c>CoWarpReveal</c> 约 3.1 秒）。</summary>
        public static ConfigEntry<int> StartDelayWarpSeconds { get; private set; }

        /// <summary>true = 只拦「丢回同一个隐藏点」；false = 任何隐藏点都拦。</summary>
        public static ConfigEntry<bool> SameDeviceOnly { get; private set; }

        /// <summary>拦截时是否给操作者本人发一个原版失败音。</summary>
        public static ConfigEntry<bool> DenySfx { get; private set; }

        public static void Bind(ConfigFile config, string section)
        {
            CooldownSeconds = config.Bind(
                section,
                "CooldownSeconds",
                5,
                new ConfigDescription(
                    "尸体真正出现在场上之后，多少游戏秒内不允许再次被丢入隐藏点（每具尸体独立计时）。\n" +
                    "0 = 关闭。按游戏秒计算，允许 1 秒的整数秒误差（实际拦截 4~5 秒）。\n" +
                    "改完立即生效，不必重启游戏。",
                    new AcceptableValueRange<int>(0, 600)));

            StartDelayPondSeconds = config.Bind(
                section,
                "StartDelayPondSeconds",
                0,
                new ConfigDescription(
                    "水池：尸体翻出后，等多少游戏秒再开始计算冷却。\n" +
                    "客户端对水池取尸没有额外的浮现协程（RevealAt + 水花音效），默认 0。",
                    new AcceptableValueRange<int>(0, 10)));

            StartDelayOccultSeconds = config.Bind(
                section,
                "StartDelayOccultSeconds",
                2,
                new ConfigDescription(
                    "法阵：尸体翻出后，等多少游戏秒再开始计算冷却。\n" +
                    "客户端 CoSummonReveal 约 1.1 秒（0.2.2 客户端 Corpse.cs:236），默认 2（向上取整）。",
                    new AcceptableValueRange<int>(0, 10)));

            StartDelayCabinetSeconds = config.Bind(
                section,
                "StartDelayCabinetSeconds",
                0,
                new ConfigDescription(
                    "柜子：尸体翻出后，等多少游戏秒再开始计算冷却。\n" +
                    "客户端对开柜取尸没有额外的浮现协程（RevealAt + 柜子音效），默认 0。",
                    new AcceptableValueRange<int>(0, 10)));

            StartDelayWarpSeconds = config.Bind(
                section,
                "StartDelayWarpSeconds",
                4,
                new ConfigDescription(
                    "黑洞：尸体翻出后，等多少游戏秒再开始计算冷却。\n" +
                    "客户端 CoWarpReveal 约 3.1 秒（0.2.2 客户端 Corpse.cs:252），默认 4（向上取整）。",
                    new AcceptableValueRange<int>(0, 10)));

            SameDeviceOnly = config.Bind(
                section,
                "SameDeviceOnly",
                false,
                "false = 冷却期内任何隐藏点都拒绝（默认，最严格）；\n" +
                "true = 只有丢回「刚把它翻出来的那个隐藏点」才拒绝，丢到别的隐藏点放行。");

            DenySfx = config.Bind(
                section,
                "DenySfx",
                false,
                "被拒绝时是否给操作者本人播放原版失败音（ESoundType.FailedSfx）。\n" +
                "只发给他自己，未装本模块的客户端也能正常播放。默认关闭。");
        }

        /// <summary>热关闭：清掉所有计时，避免下次开启把旧时间戳当成冷却。</summary>
        public static void OnDisabled()
        {
            Logic.Reset();
        }

        /// <summary>当前配置的冷却秒数（未绑定时按 0 处理 = 关闭）。</summary>
        internal static int CooldownValue => CooldownSeconds == null ? 0 : CooldownSeconds.Value;

        internal static int StartDelayPondValue => StartDelayPondSeconds == null ? 0 : StartDelayPondSeconds.Value;

        internal static int StartDelayOccultValue => StartDelayOccultSeconds == null ? 0 : StartDelayOccultSeconds.Value;

        internal static int StartDelayCabinetValue => StartDelayCabinetSeconds == null ? 0 : StartDelayCabinetSeconds.Value;

        internal static int StartDelayWarpValue => StartDelayWarpSeconds == null ? 0 : StartDelayWarpSeconds.Value;

        /// <summary>是否只拦同一个隐藏点。</summary>
        internal static bool SameDeviceOnlyValue => SameDeviceOnly != null && SameDeviceOnly.Value;

        /// <summary>是否播放失败音。</summary>
        internal static bool DenySfxValue => DenySfx != null && DenySfx.Value;
    }
}
