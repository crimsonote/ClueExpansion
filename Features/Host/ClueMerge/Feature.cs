using BepInEx.Configuration;
using ClueDetail.Core;

namespace ClueDetail.Features.Host.ClueMerge
{
    /// <summary>
    /// 房主侧：把原版「线索合并窗口」变成可配置。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 0.1.x 的原版（<c>Device.RecordLastUsingPlayer</c>，0.1.18 :166404）用
    /// <c>limitTime = surviveTime / 30 * 30</c> 决定"这次使用是刷新上一条，还是新起一条"。
    /// **0.2.0 改成了回放时间线槽**：<c>TimelineRecorder.Instance.SlotStart(surviveTime)</c>
    /// （0.2.0 :215752），槽长 10 秒、按回放 Offset 对齐，开局前还会返回 <c>int.MinValue</c>。
    /// </para>
    /// <para>
    /// 本功能<b>总是接管</b>该方法（2026-10-20 起）：原版合并判据只有
    /// <c>PlayerId + 桶</c>，不看这条线索是不是产生于污染期，会把"真实记录"和"匿名记录"并成一条。
    /// 接管后由 <c>SamePollution</c> 追加一条"污染标记相同才允许合并"的条件。
    /// </para>
    /// <para>
    /// <b>10</b> = 0.2.0 原版口径（完全转 <c>SlotStart</c>）；<b>0</b> = 禁用合并；
    /// 其它值 = 自定义滚动桶（对齐生存阶段计时，与游戏内时刻无关）。
    /// </para>
    /// </remarks>
    [PatchFeature(
        "ClueMergeWindow",
        "房主侧：可配置线索合并窗口 —— 10 = 0.2.0 原版（10 秒回放时间线槽）；0 = 禁用合并（每次使用都新起一条）；其它值 = 自定义秒数（越大覆盖越多线索）。",
        defaultEnabled: true,
        side: FeatureSide.Host)]
    internal partial class ClueMergeFeature
    {
        /// <summary>线索合并窗口（秒）。10 = 0.2.0 原版口径（转 SlotStart）。</summary>
        public static ConfigEntry<int> Seconds { get; private set; }

        public static void Bind(ConfigFile config, string section)
        {
            Seconds = config.Bind(
                section,
                "Seconds",
                30,
                new ConfigDescription(
                    "线索合并窗口（秒）。\n" +
                    "原版口径：同一台设备 + 同一身份 + 同一个窗口内反复使用，只留一条（时间刷成最后一次）。\n" +
                    "· 10 = 0.2.0 原版：直接调 TimelineRecorder.SlotStart（10 秒时间线槽，按回放 Offset 对齐；\n" +
                    "  开局还没建 Offset 时它是 int.MinValue ⇒ 会跟任何同身份的旧线索合并，这是原版行为）；\n" +
                    "· 0 = 禁用合并，每次使用都新起一条；\n" +
                    "· 其它值（例如 30，本模块旧默认）= 自定义滚动桶 surviveTime ÷ 秒数 × 秒数，比原版更宽。\n" +
                    "⚠️ 自定义桶是「滚动桶」，不是滑动窗口；桶边界对齐生存阶段计时，与系统时间无关。\n" +
                    "⚠️ 0.2.0 起本功能**总是接管**原方法（为了按污染标记分组），所以 10 也只是\"与原版同窗口\"，\n" +
                    "不是\"完全放行原版\"。",
                    new AcceptableValueRange<int>(0, 600)));

            ClueMergeWindow.Provider = () => Seconds != null ? Seconds.Value : 30;
        }
    }
}