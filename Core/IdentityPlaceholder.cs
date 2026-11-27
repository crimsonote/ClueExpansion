namespace ClueDetail.Core
{
    /// <summary>
    /// 「嫁祸给角色」的旁路：0.2.0 删了 <c>EWhatState.Mastermind</c>/<c>Black</c>，
    /// 身份污染不能再借 state 携带角色 ID，改由本字段在一次记录内传递。</summary>
    /// <remarks>
    /// 写入方：<c>ShadowSabotage</c> 的 <c>RecordLastUsingPlayer</c> Prefix。
    /// 读取方：<c>RecordDetail</c> 与 <c>ClueMerge</c>（整替补丁）在方法执行期间取值。
    /// 约定：每次 Prefix 先清 0；读取方取到后也清 0，避免串到下一条线索。
    /// </remarks>
    internal static class IdentityPlaceholder
    {
        /// <summary>当前这条线索要嫁祸的角色 ID；0 表示不嫁祸。</summary>
        public static int CurrentId;
    }
}