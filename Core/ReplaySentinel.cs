namespace ClueDetail.Core
{
    /// <summary>
    /// 回放磁带的私有标记。
    /// </summary>
    /// <remarks>
    /// 服务端在广播“死者死亡磁带”的 <c>S_TAPE</c> 时，把 <c>TapeCount</c> 临时写成一个远大于正常
    /// 磁带数的魔数；客户端 <c>ClueTrapReplay</c> 据此跳过对死者的黑影遮罩。原版客户端忽略
    /// <c>TapeCount</c>，所以未装本模块的客户端不受影响，只是仍会看到死者黑影。
    /// </remarks>
    internal static class ReplaySentinel
    {
        internal const int TapeMarker = 987654321;
    }
}
