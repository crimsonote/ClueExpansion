using ClueDetail.Core;

namespace ClueDetail.Features.Host.BlackSelfKillGuard
{
    /// <summary>
    /// 房主侧：拦截黑方以自己为目标的出刀包，避免正常局内出现黑刀杀死自己。
    /// </summary>
    /// <remarks>
    /// DT_Tools 的 <c>/world.execute me</c> 会发送 <c>C_KILL_PLAYER { TargetId = 自己 }</c>；
    /// 原版 <c>Server.Game.Player.UseWeapon(int)</c> 只校验目标存活、距离、阶段等，
    /// 不排除 <c>attacker == target</c>，于是走 <c>OnDamaged → OnDead(Murder)</c> 把自己杀掉。
    /// 本功能只在服务端 UseWeapon 入口拒绝指向自己的出刀，不改其它目标与原版校验。
    /// </remarks>
    [PatchFeature(
        "ClueBlackSelfKillGuard",
        "黑方自刀出刀包拦截：房主侧拒绝目标为自己的 UseWeapon（C_KILL_PLAYER 自刀），" +
        "避免 DT_Tools 的 /world.execute me 等自刀出刀包在正常局内让黑刀杀死自己；" +
        "不影响对其他玩家的正常出刀。",
        defaultEnabled: true,
        side: FeatureSide.Host)]
    internal partial class BlackSelfKillGuardFeature
    {
    }
}
