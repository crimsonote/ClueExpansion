namespace ClueDetail.Core
{
    /// <summary>
    /// 「嫁祸给角色」的旁路：0.2.0 删了 <c>EWhatState.Mastermind</c>/<c>Black</c>，
    /// 身份污染不能再借 state 携带角色 ID，改由本字段在一次记录内传递。</summary>
    /// <remarks>
    /// <para>
    /// 写入方：<c>ShadowSabotage</c> 的 <c>IdentityPolluteHook</c>（<c>Priority.First</c>）。
    /// 读取方：<c>RecordDetail</c>（<c>Prefix</c> 记旁路表、<c>Postfix</c> 打标）与
    /// <c>ClueMerge</c>（整替补丁，<c>Priority.Low</c>），三者都在
    /// <c>Device.RecordLastUsingPlayer</c> 这一次调用之内。
    /// </para>
    /// <para>
    /// ⚠️ <b>读取方一律只读，不清零</b>：清零放在<b>入口</b>（<c>IdentityPolluteHook</c> 的
    /// Prefix 先清再写）。两条理由都是实打实的顺序问题：
    /// <list type="number">
    /// <item><c>RecordDetail</c> 的 Prefix（默认优先级）比 <c>ClueMerge</c> 的 Prefix
    /// （<c>Priority.Low</c>）先跑；若读取方各自清零，后者永远读到 0，嫁祸静默失效。</item>
    /// <item><c>RecordDetail.StampWhat</c> 内部要按同一个 id 查两次（旁路表 + 过滤线索），
    /// 读一次清一次会让第二次查错键。</item>
    /// </list>
    /// 因此不需要"谁取到谁清"：每条线索开始时入口必清一次，不会串场。
    /// </para>
    /// </remarks>
    internal static class IdentityPlaceholder
    {
        /// <summary>当前这条线索要嫁祸的角色 ID；0 表示不嫁祸。</summary>
        public static int CurrentId;
    }
}