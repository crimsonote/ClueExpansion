using BepInEx.Configuration;
using ClueDetail.Core;

namespace ClueDetail.Features.Host.RoomScan
{
    /// <summary>
    /// 房主侧实验功能：整房间线索。
    /// </summary>
    /// <remarks>
    /// 扫描一台设备后，把同房间（含 <see cref="MergedRooms"/> 指定的合并组）其他设备的
    /// 未销毁线索补发给扫描者，并登记到 <c>/clue</c> 的逐人表。
    /// <para>
    /// 下发方式（2026-11-27 修正）：<c>S_ADD_CLUE</c>（带 <c>DeviceId</c>，先发）喂客户端
    /// <c>ClueMirror</c> 与本模块的「线索 → 设备」表；随后一条 <c>S_ADD_MY_CLUES</c>
    /// 让客户端把线索**真正加进平板列表**。0.2.0 的 <c>Handle_S_ADD_CLUE</c>（:57021-57029）
    /// 不碰列表，只发它等于什么都没发生。去重走游戏自己的 <c>Player.ReceivedClues</c>。
    /// </para>
    /// <para>
    /// 不用 <c>S_SCAN_DEVICE</c> 补发：它只有 <c>InfoList</c>、没有设备号，
    /// 客户端的扫描配对会把它算到"本机刚扫的那台设备"上，活动卡面全部算错。
    /// </para>
    /// <para>
    /// 不改客户端、不做"覆盖后不可搜"：同房间其他设备照旧可扫，与原版一致。
    /// </para>
    /// </remarks>
    [PatchFeature(
        "ClueRoomScan",
        "房主侧实验功能：扫描一台设备后，把同房间（含指定合并组）其他设备的未销毁线索补发给扫描者；所有人可见、含角色线索、不限条数。",
        defaultEnabled: false,
        side: FeatureSide.Host)]
    internal partial class RoomScanFeature
    {
        /// <summary>
        /// 房间合并组，格式 <c>A,B;C,D</c>；同组视为同一房间。
        /// </summary>
        /// <remarks>
        /// 默认五组（已与用户确认）：炼金室+走廊、手术室+消毒室A/B、仓库+走廊、教室+走廊、矿山+外围。
        /// 运行时不做任何启发式判断，只认这份配置。
        /// </remarks>
        public static ConfigEntry<string> MergedRooms { get; private set; }

        /// <summary>是否包含 11037/11038 角色线索。</summary>
        public static ConfigEntry<bool> IncludeRoleClues { get; private set; }

        /// <summary>是否包含已销毁线索。</summary>
        public static ConfigEntry<bool> IncludeDestroyed { get; private set; }

        public static void Bind(ConfigFile config, string section)
        {
            MergedRooms = config.Bind(
                section,
                "MergedRooms",
                "100002,100003;100004,100005,100006;100023,100024;100018,100019;100028,100029",
                "房间合并组，格式 A,B;C,D（同一组视为同一房间）。\n" +
                "默认：炼金室+炼金室走廊、手术室+消毒室A+消毒室B、仓库+仓库走廊、教室+教室走廊、矿山+矿山外围。\n" +
                "清空则只覆盖被扫描设备所在 RoomID。");

            IncludeRoleClues = config.Bind(
                section,
                "IncludeRoleClues",
                true,
                "是否把断电/销毁这类角色线索（11037/11038）一起补发。");

            IncludeDestroyed = config.Bind(
                section,
                "IncludeDestroyed",
                false,
                "是否补发已销毁（Destroyed）的线索。");
        }
    }
}
