using ClueDetail.Core;
using HarmonyLib;
using Protocol;
using ServerGamePlayer = Server.Game.Player;

namespace ClueDetail.Features.Host.BlackSelfKillGuard
{
    internal partial class BlackSelfKillGuardFeature
    {
        /// <summary>
        /// 服务端出刀入口：拒绝目标为自己的出刀包。
        /// </summary>
        /// <remarks>
        /// 0.2.5 <c>Server.Game/Player.cs</c> 的 <c>UseWeapon(int targetId)</c>：
        /// <c>Handle_C_KILL_PLAYER</c> 把包排到主线程后调用它；原版没有 <c>targetId == 自己</c> 的排除，
        /// 自刀包会直接命中自己并进入 <c>OnDamaged → OnDead(Murder)</c>。
        /// 这里在方法入口直接返回 false：不扣刀、不启动冷却、不调用 <c>HolsterWeaponAfterSwing</c>。
        /// </remarks>
        [HarmonyPatch(typeof(ServerGamePlayer), nameof(ServerGamePlayer.UseWeapon), new[] { typeof(int) })]
        internal static class UseWeaponHook
        {
            private static bool Prefix(ServerGamePlayer __instance, int targetId)
            {
                if (!FeatureLoader.Enabled<BlackSelfKillGuardFeature>()) return true;

                if (__instance == null || __instance.PublicInfo == null) return true;
                if (targetId != __instance.PublicInfo.PlayerId) return true;

                global::ClueDetail.Core.Log.Info(
                    $"黑方自刀拦截：已拒绝 pid={__instance.PublicInfo.PlayerId} 指向自己的出刀包" +
                    $"（Color={__instance.Color}）。");
                return false;
            }
        }
    }
}
