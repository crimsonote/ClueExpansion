namespace ClueDetail.Core
{
    /// <summary>
    /// 回放磁带的私有标记。
    /// </summary>
    /// <remarks>
    /// 正常情况下服务端会原生改写死者磁带的首次 Spawn，不需要客户端补丁。
    /// 只有原生改写失败时，才在广播“死者死亡磁带”的 <c>S_TAPE</c> 时把 <c>TapeCount</c> 临时写成
    /// 一个远大于正常磁带数的魔数；客户端 <c>ClueTrapReplay</c>（默认关）据此兜底撤销死者黑影。
    /// 原版客户端忽略 <c>TapeCount</c>，未启用兜底功能的客户端不受影响。
    /// </remarks>
    internal static class ReplaySentinel
    {
        internal const int TapeMarker = 987654321;
    }
}
