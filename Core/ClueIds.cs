namespace ClueDetail.Core
{
    /// <summary>
    /// 角色线索 ID 与判定的本地副本（游戏删掉这些常量后用）。</summary>
    /// <remarks>
    /// <para>
    /// 0.2.0 的 <c>Define</c> 只剩 <c>POWER_CUT_CLUE_ID = 11037</c> 与
    /// <c>DESTROY_EVIDENCE_CLUE_ID = 11038</c>（常量区 :134687-134689），
    /// <c>IsRoleClueId</c> 也只认这两个（:136243-136250，已用 IL 核对）。
    /// 0.1.x 的 <c>BLACK_DESTROY_ID = 66613</c> 在 0.2.0 里**不存在**
    /// （全程序集搜不到 ldc.i4 66613）：黑方与黑幕的「销毁了证据」合并成 11038
    /// （<c>Device.DestroyEvidence</c> :215850，Black/Dark 两色都写这一个 id）。
    /// </para>
    /// <para>
    /// ⚠️ 因此 <see cref="BlackId"/> 只是**语义别名**（= <see cref="DestroyEvidenceId"/>）。
    /// 任何地方再往线索里写 66613，0.2.0 客户端会判 <c>UI_ClueSubItem.IsValid</c> 失败
    /// （:125196）而把整张卡清空（:125045-125048）—— 看起来就是一条空白行。
    /// </para>
    /// </remarks>
    internal static class ClueIds
    {
        /// <summary>黑幕「切断了电力」的线索 ID（0.2.0 <c>Define.POWER_CUT_CLUE_ID</c>）。</summary>
        public const int SabotageId = 11037;

        /// <summary>「销毁了证据」的线索 ID（0.2.0 <c>Define.DESTROY_EVIDENCE_CLUE_ID</c>）。</summary>
        public const int DestroyEvidenceId = 11038;

        /// <summary>黑方「销毁了证据」的线索 ID。0.2.0 起与 <see cref="DestroyEvidenceId"/> 同一个值。</summary>
        public const int BlackId = DestroyEvidenceId;

        /// <summary>「切断了电力」的语言表键（0.2.0 <c>Define.WHAT_POWER_CUT</c>；旧的 WhatCutPower 已删）。</summary>
        public const string WhatCutPowerKey = "WFusebox";

        /// <summary>角色线索判定 —— 与 0.2.0 <c>Define.IsRoleClueId</c>（:136243）= {11037, 11038} 完全一致。</summary>
        public static bool IsRoleClue(int playerId)
            => playerId == SabotageId || playerId == DestroyEvidenceId;

        /// <summary>0.1.x <c>IsMastermindClueId</c> 的语义（11037/11038）；0.2.0 起与角色线索判定同集。</summary>
        public static bool IsMastermindClue(int playerId) => IsRoleClue(playerId);
    }
}