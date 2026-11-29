using BepInEx.Configuration;
using ClueDetail.Core;

namespace ClueDetail.Features.Host.TapeGuard
{
    /// <summary>
    /// 实验性：房主侧过滤客户端上传的磁带快照（非法设备 / 未知类型 / 坏坐标）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 背景：磁带由客户端录制（<c>RecordManager.BuildUploadTape</c> → <c>C_TAPE</c>），
    /// 服务端 <c>HostPacketHandler.Handle_C_TAPE</c> 只补 <c>CamNumber/TapeCount</c>，
    /// <c>SnapShots</c> 原样广播。客户端本地注入的设备（如 DT_Tools 的椅子）一旦被录进来，
    /// 回放端没有对应 prefab，就会在 <c>RewindDevices → SpawnForReplay</c> 里
    /// <c>Instantiate</c> 返回 null → NRE → 回放卡死。
    /// </para>
    /// <para>
    /// 本功能只在房主侧改写 <c>C_TAPE.SnapShots</c> 的**副本**，不碰客户端、不碰原版设备表。
    /// </para>
    /// </remarks>
    [PatchFeature(
        "ClueTapeGuard",
        "实验性：房主侧过滤上传磁带里的非法快照（设备不在本局设备表/类型未知/坐标非法）。" +
        "Mode=Discard 剔除非法帧（判定略激进，宁可误伤）；Mode=Rewrite 只剔除无法重写的帧，其余尽量保留。",
        defaultEnabled: true,
        side: FeatureSide.Host)]
    internal partial class TapeGuardFeature
    {
        /// <summary>
        /// 处理模式：Discard = 丢弃非法帧；Rewrite = 尽量保留。
        /// </summary>
        public static ConfigEntry<string> Mode { get; private set; }

        /// <summary>丢弃时是否写日志。</summary>
        public static ConfigEntry<bool> LogDropped { get; private set; }

        static void Bind(ConfigFile config, string section)
        {
            Mode = config.Bind(
                section,
                "Mode",
                "Discard",
                new ConfigDescription(
                    "Discard = 剔除非法帧（判定略激进，误伤率略高但更稳）；Rewrite = 只剔除无法重写的帧，其余保留。",
                    new AcceptableValueList<string>("Discard", "Rewrite")));

            LogDropped = config.Bind(
                section,
                "LogDropped",
                true,
                "丢弃非法帧时写一行日志（便于定位是哪台设备/哪种类型）。");
        }

        /// <summary>是否是 Discard 模式。</summary>
        internal static bool IsDiscard =>
            Mode == null || string.IsNullOrEmpty(Mode.Value) || Mode.Value == "Discard";

        /// <summary>Rewrite 模式（尽量保留）。</summary>
        internal static bool IsRewrite => Mode != null && Mode.Value == "Rewrite";

        /// <summary>是否写丢弃日志。</summary>
        internal static bool ShouldLog => LogDropped == null || LogDropped.Value;
    }
}
