using System;
using System.Collections.Generic;
using ClueDetail.Core;
using HarmonyLib;
using Protocol;
using ServerDevice = Server.Game.Device;

namespace ClueDetail.Features.Host.DestroyGuard
{
    internal partial class DestroyGuardFeature
    {
        /// <summary>
        /// 销毁证据前把角色线索临时移出 <c>ClueList</c>，方法结束（含异常）再放回。
        /// </summary>
        /// <remarks>
        /// 用 Prefix + Finalizer 而不是整替原方法：原方法还要扣 30 秒冷却、发
        /// <c>S_COOLTIME_DESTROY_EVIDENCE</c>、广播 <c>S_REMOVE_CLUE</c>/<c>S_ADD_CLUE</c>、
        /// 给操作者发 <c>S_LEFT_CLUE{DestroyedList}</c> —— 这些原版行为一个字都不改，
        /// 只是循环里看不到角色线索。
        /// <para>
        /// 副作用（符合预期）：设备只剩 11037/11038 时，原方法的
        /// <c>ClueList.Any(x =&gt; !x.Destroyed &amp;&amp; !IsDestroyEvidenceClue(x))</c> 变 false，
        /// 直接 return —— 也就是“没有可销毁的普通线索就不允许销毁”。
        /// </para>
        /// </remarks>
        [HarmonyPatch(typeof(ServerDevice), nameof(ServerDevice.DestroyEvidence))]
        internal static class DestroyEvidenceHook
        {
            private static void Prefix(ServerDevice __instance, out List<PropositionInfo> __state)
            {
                __state = null;
                if (!FeatureLoader.Enabled<DestroyGuardFeature>())
                {
                    return;
                }

                if (__instance == null || __instance.ClueList == null)
                {
                    return;
                }

                for (int i = __instance.ClueList.Count - 1; i >= 0; i--)
                {
                    PropositionInfo info = __instance.ClueList[i];
                    if (info == null || !Define.IsRoleClueId(info.PlayerId))
                    {
                        continue;
                    }

                    if (__state == null)
                    {
                        __state = new List<PropositionInfo>();
                    }

                    __state.Add(info);
                    __instance.ClueList.RemoveAt(i);
                }
            }

            private static Exception Finalizer(
                ServerDevice __instance, List<PropositionInfo> __state, Exception __exception)
            {
                if (__state != null && __instance != null && __instance.ClueList != null)
                {
                    __instance.ClueList.AddRange(__state);
                }

                return __exception;
            }
        }
    }
}
