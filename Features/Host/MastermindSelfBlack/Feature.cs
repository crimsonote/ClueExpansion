using BepInEx.Configuration;
using ClueDetail.Core;

namespace ClueDetail.Features.Host.MastermindSelfBlack
{
    /// <summary>
    /// 房主侧：黑幕持刀时可将自己转为黑方并保留凶器。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 两条入口，共用同一套转换逻辑（<see cref="MastermindSelfBlackLogic"/>）：
    /// ① 发信机（<c>DeviceChat</c>）命令：仅当前黑幕、存活、处于生存阶段、占用发信机、刀在自己手上且
    /// 场上没有其他存活黑方时触发；命令文本不广播、不写发信机聊天记录、不留下发信机线索。
    /// ② 刀转移倒计时到期：开关开启时，原版 <c>Armory.ReturnWeapon</c> 到期不再收回凶器，而是把黑幕
    /// 转为黑方并保留刀；不做其他黑方检查，不改武器架原有线索。
    /// </para>
    /// <para>
    /// 转黑后清空 <c>GameRoom.MasterMind</c> 指针，正常流程按普通黑方处理；超时 <c>GameRoom.GameOver</c>
    /// 前恢复其黑幕身份，以保留原版「黑幕独胜」结算。
    /// </para>
    /// <para>
    /// 全部补丁挂载后由 <see cref="FeatureLoader"/> 按配置热切换；入口检查在每个补丁的第一行。
    /// </para>
    /// </remarks>
    [PatchFeature(
        "ClueMastermindSelfBlack",
        "黑幕转黑（房主侧）：黑幕持刀时可将自己转为黑方并保留凶器。发信机输入命令词（需刀在手且无其他存活黑方；命令不广播、不留发信机线索与聊天记录）；或开启刀转移倒计时到期转黑（到期不收回凶器、直接转黑，不做其他黑方检查，不影响武器架原有线索）。超时结算保留黑幕独胜待遇。",
        defaultEnabled: false,
        side: FeatureSide.Host)]
    internal partial class MastermindSelfBlackFeature
    {
        /// <summary>是否启用发信机命令转黑。</summary>
        public static ConfigEntry<bool> DeviceCommandEnabled { get; private set; }

        /// <summary>发信机转黑命令词（整条文本匹配，忽略首尾空白与大小写）。</summary>
        public static ConfigEntry<string> DeviceCommand { get; private set; }

        /// <summary>刀转移倒计时到期是否自动转黑（默认关闭）。</summary>
        public static ConfigEntry<bool> AutoConvertOnWeaponTimeout { get; private set; }

        public static void Bind(ConfigFile config, string section)
        {
            DeviceCommandEnabled = config.Bind(
                section,
                "DeviceCommandEnabled",
                true,
                "启用发信机命令转黑：黑幕在发信机输入命令词后转为黑方并保留刀。\n" +
                "命令需刀在手、处于生存阶段且场上无其他存活黑方；\n" +
                "命令不会广播，不写发信机聊天记录，也不留下发信机线索。\n" +
                "热读，改 .cfg 立即生效。");

            DeviceCommand = config.Bind(
                section,
                "DeviceCommand",
                "/selfblack",
                "发信机转黑命令词（默认 /selfblack）。\n" +
                "只匹配整条发信机消息（忽略首尾空白与大小写）；留空则关闭命令入口。\n" +
                "热读，改 .cfg 立即生效。");

            AutoConvertOnWeaponTimeout = config.Bind(
                section,
                "AutoConvertOnWeaponTimeout",
                false,
                "刀转移倒计时到期转黑：原版黑幕持刀倒计时结束时，不把刀收回武器架，\n" +
                "而是把黑幕转为黑方并保留此刀。不做其他黑方检查，不影响武器架原有线索。\n" +
                "热读，改 .cfg 立即生效。");
        }

        internal static bool DeviceCommandOn => DeviceCommandEnabled == null || DeviceCommandEnabled.Value;

        internal static string DeviceCommandValue
        {
            get
            {
                string raw = DeviceCommand == null ? string.Empty : (DeviceCommand.Value ?? string.Empty);
                return raw.Trim();
            }
        }

        internal static bool AutoConvertOnTimeout =>
            AutoConvertOnWeaponTimeout != null && AutoConvertOnWeaponTimeout.Value;

        /// <summary>热关闭：清空本局转换记录。</summary>
        public static void OnDisabled()
        {
            MastermindSelfBlackLogic.ResetRound();
        }
    }
}
