namespace ClueDetail.Core
{
    /// <summary>
    /// 原版「线索合并窗口」的**可配置**版本。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 0.1.x 的 <c>Device.RecordLastUsingPlayer</c> 写死 <c>limitTime = surviveTime / 30 * 30</c>
    /// （0.1.18 :166404）。0.2.0 换成**回放时间线槽**：
    /// <c>limitTime = TimelineRecorder.Instance.SlotStart(surviveTime)</c>（0.2.0 :215752），
    /// 槽长 10 秒、按回放 <c>Offset</c> 对齐；还没建 Offset（或早于首个常规帧）时返回
    /// <c>int.MinValue</c>（:232400-232412）—— 原版谓词于是匹配**任何**同 id 的旧线索。
    /// </para>
    /// <para>
    /// 本类把这把尺子交给配置：
    /// <list type="bullet">
    /// <item><c>10</c> = 0.2.0 原版口径（直接转 <c>SlotStart</c>，连同 Offset 对齐与 int.MinValue 的怪癖）；</item>
    /// <item><c>0</c> = **禁用合并**：每次使用都新起一条；</item>
    /// <item>其它值 = 自定义滚动桶（<c>surviveTime / 秒数 * 秒数</c>），例如 30 覆盖得比原版更宽。</item>
    /// </list>
    /// ⚠️ 自定义桶对齐的是**生存阶段计时**，与游戏内时刻、系统时间无关。
    /// </para>
    /// </remarks>
    internal static class ClueMergeWindow
    {
        /// <summary>0.2.0 原版的槽长（秒）：配成这个值就完全交给 <c>SlotStart</c>。</summary>
        public const int VanillaSeconds = 10;

        /// <summary>
        /// 取当前桶长的入口，由 <c>Features/Host/ClueMerge</c> 绑定到配置项。
        /// </summary>
        /// <remarks>
        /// 刻意存成委托而不是直接存 <c>ConfigEntry</c>：Core 层不认识配置体系，
        /// 而且这样每次取都是**热读**（改 .cfg 立刻生效，与其它开关一致）。
        /// </remarks>
        public static global::System.Func<int> Provider = () => 30;

        /// <summary>当前配置的桶长（秒）。</summary>
        public static int Seconds
        {
            get
            {
                global::System.Func<int> provider = Provider;
                return provider != null ? provider() : 30;
            }
        }

        /// <summary>是否就是 0.2.0 原版口径（10 秒时间线槽）。</summary>
        public static bool IsVanilla => Seconds == VanillaSeconds;

        /// <summary>
        /// 当前桶的起点。
        /// </summary>
        /// <remarks>
        /// **禁用合并时返回 <see cref="int.MaxValue"/>**：原版谓词是 <c>x.Time &gt;= limitTime</c>，
        /// 于是任何既有线索都匹配不上 ⇒ 每次使用都追加一条（这正是"0 = 禁用合并"想要的效果）。
        /// </remarks>
        public static int LimitTime(int surviveTime)
        {
            int seconds = Seconds;
            if (seconds <= 0)
            {
                return int.MaxValue;
            }

            if (seconds == VanillaSeconds)
            {
                return global::Server.Game.TimelineRecorder.Instance.SlotStart(surviveTime);
            }

            return surviveTime / seconds * seconds;
        }
    }
}