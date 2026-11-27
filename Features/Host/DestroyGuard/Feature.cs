using ClueDetail.Core;

namespace ClueDetail.Features.Host.DestroyGuard
{
    /// <summary>
    /// 房主侧：断电 / 销毁证据这类角色线索不被 <c>DestroyEvidence</c> 一起清掉。
    /// </summary>
    /// <remarks>
    /// 0.2.0 的 <c>Device.DestroyEvidence</c>（:215833）遍历的是
    /// <c>ClueList.Where(x =&gt; !x.Destroyed)</c>，**没有排除角色线索** ——
    /// 断电留下的 11037 会被一起标记 <c>Destroyed</c> 并广播 <c>S_REMOVE_CLUE</c>，
    /// 客户端于是把它当“已销毁”清掉。用户的预期是：断电/销毁证据的线索属于“设备被破坏”的痕迹，
    /// 不该被“销毁证据”这个动作再清一次。</remarks>
    [PatchFeature(
        "DestroyGuard",
        "房主侧：断电（11037）与销毁证据（11038）这类角色线索不会被 DestroyEvidence 一起清掉；设备只剩角色线索时也不再允许销毁。",
        defaultEnabled: true,
        side: FeatureSide.Host)]
    internal partial class DestroyGuardFeature
    {
    }
}
