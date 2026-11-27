using ClueDetail.Core;
using HarmonyLib;
using Protocol;
using ServerGamePlayer = Server.Game.Player;
using ServerTimelineRecorder = Server.Game.TimelineRecorder;

namespace ClueDetail.Features.Host.TrapSilhouette
{
    internal partial class TrapSilhouetteFeature
    {
        /// <summary>
        /// 机关死亡的帧副本：把 <c>Killer=true</c> 的剪影改成普通待机剪影。
        /// </summary>
        /// <remarks>
        /// <c>TimelineRecorder.Capture</c>（0.2.0 :232479，private）产出的帧里，
        /// <c>CreateLivingFigure(black)</c> 会把 black 标成 <c>Killer=true</c>、
        /// <c>State=Attack</c>、<c>HandItemId=黑刀</c>（:232543-232548）。
        /// 机关死亡不是刀杀，这里只清这三个标记，保留受害者的 <c>FigureFalling</c>。
        /// </remarks>
        [HarmonyPatch(typeof(ServerTimelineRecorder), "Capture",
            new[] { typeof(int), typeof(ServerGamePlayer), typeof(ServerGamePlayer) })]
        internal static class CaptureHook
        {
            [HarmonyPostfix]
            private static void Postfix(TimelineFrame __result, ServerGamePlayer victim)
            {
                if (!FeatureLoader.Enabled<TrapSilhouetteFeature>())
                {
                    return;
                }

                if (__result == null || !__result.IsKill || victim == null || victim.PublicInfo == null)
                {
                    return;
                }

                int victimId = victim.PublicInfo.PlayerId;
                if (!TrapSilhouetteFeature.IsTrapDeath(victimId, __result.Time))
                {
                    return;
                }

                for (int i = 0; i < __result.Figures.Count; i++)
                {
                    TimelineFigure fig = __result.Figures[i];
                    if (fig == null || !fig.Killer)
                    {
                        continue;
                    }

                    fig.Killer = false;
                    fig.State = EPlayerState.Idle;
                    fig.HandItemId = -1;
                }
            }
        }
    }
}
