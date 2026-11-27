using BepInEx.Configuration;
using ClueDetail.Core;

namespace ClueDetail.Features.Host.RoomScan
{
    /// <summary>
    /// 房主侧实验功能：整房间线索。
    /// </summary>
    /// <remarks>
    /// 扫描一台设备后，把同房间（含 <see cref="MergedRooms"/> 指定的合并组）其他设备的
    /// 未销毁线索逐条以 <c>S_ADD_CLUE</c> 单发给扫描者，并登记到 <c>/clue</c> 的逐人表。
    /// <para>
    /// 为什么不用 <c>S_SCAN_DEVICE</c> 补发：它只有 <c>InfoList</c>、没有设备号，
    /// 客户端的 <c>ActivityMap</c> 会用"本机刚发起的扫描"配对，补发的包会被误当成
    /// 当前设备的线索，活动卡面全部算错。<c>S_ADD_CLUE</c> 自带 <c>DeviceId</c>，活动解析正确。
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
