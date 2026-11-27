namespace ClueDetail.Core
{
    /// <summary>
    /// 0.2.0 删掉的角色线索 ID 常量与判定。</summary>
    /// <remarks>
    /// 0.1.x 的 <c>Define.IsMastermindClueId</c> 等价于 11037/11038；<c>Define.IsRoleClueId</c> 额外含 66613。
    /// 0.2.0 只保留 <c>Define.IsRoleClueId</c>（11037/11038/66613），且删了
    /// <c>BLACK_DESTROY_ID</c>/<c>MASTERMIND_DESTROY_ID</c>/<c>MASTERMIND_SABOTAGE_ID</c>/
    /// <c>WHAT_CUT_POWER</c>，因此这里各留一份字面量，语义与 0.1.21a 一致。
    /// </remarks>
    internal static class ClueIds
    {
        /// <summary>黑幕「切断了电力」的线索 ID。</summary>
        public const int SabotageId = 11037;

        /// <summary>「销毁了证据」的线索 ID。</summary>
        public const int DestroyEvidenceId = 11038;

        /// <summary>黑方「销毁了证据」的线索 ID。</summary>
        public const int BlackId = 66613;

        /// <summary>「切断了电力」的语言表键。0.2.0 的键是 <c>WFusebox</c>（旧的 <c>WhatCutPower</c> 已删）。</summary>
        public const string WhatCutPowerKey = "WFusebox";

        /// <summary>旧 <c>IsMastermindClueId</c> 的语义：11037 或 11038。</summary>
        public static bool IsMastermindClue(int playerId)
            => playerId == SabotageId || playerId == DestroyEvidenceId;

        /// <summary>0.1.x <c>IsRoleClueId</c> 的语义：11037 / 11038 / 66613。</summary>
        public static bool IsRoleClue(int playerId)
            => IsMastermindClue(playerId) || playerId == BlackId;
    }
}