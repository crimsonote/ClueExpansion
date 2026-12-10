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
    /// 尸体真正出现在场上后才开始。服务端观测不到客户端协程结束（没有回执），
    /// 所以按客户端反编译出的固定动画时长做**内置补偿**（见 <c>Logic.StartDelayFor</c>）；
    /// 不再把每条路径的延迟暴露成配置项。
    /// </para>
    /// </remarks>
    [PatchFeature(
        "ClueCorpseHideCooldown",
        "尸体翻出冷却（实验性，默认关闭）：一具尸体被从隐藏点（水池/法阵/柜子/黑洞）翻出后，" +
        "等该路径的翻出动画播完（内置补偿）、尸体真正出现在场上，再开始计算 N 秒禁藏；" +
        "每具尸体独立计时。纯服务端拦截，不新增客户端表现。",
        defaultEnabled: false,
        side: FeatureSide.Host)]
    internal partial class CorpseHideCooldownFeature
    {
        /// <summary>翻出后的禁藏秒数（游戏秒；0 = 关闭）。</summary>
        public static ConfigEntry<int> CooldownSeconds { get; private set; }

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
                    "各路径的翻出动画时长由代码内置补偿，不需要配置；改完立即生效，不必重启。",
                    new AcceptableValueRange<int>(0, 600)));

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

        /// <summary>是否只拦同一个隐藏点。</summary>
        internal static bool SameDeviceOnlyValue => SameDeviceOnly != null && SameDeviceOnly.Value;

        /// <summary>是否播放失败音。</summary>
        internal static bool DenySfxValue => DenySfx != null && DenySfx.Value;
    }
}
