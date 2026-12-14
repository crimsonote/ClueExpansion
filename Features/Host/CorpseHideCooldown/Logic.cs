using System.Reflection;
using HarmonyLib;
using UnityEngine;
using ServerCorpse = Server.Game.Corpse;

namespace ClueDetail.Features.Host.CorpseHideCooldown
{
    /// <summary>
    /// 尸体翻出冷却的扩展逻辑：只读/延长原版冷却，判定本身仍归原版。
    /// </summary>
    internal static class Logic
    {
        // 0.2.3 热修（2026-12-11 12:24）新增：private float _trickReadyTime;
        // 依据 .tmps/decomp-20261211/Server.Game/Corpse.cs:14（字段）、:32（IsTrickCooling）、
        // :430-440（Surface 里设值）。低于该版本时字段不存在 ⇒ 降级为「不延长」。
        private static readonly FieldInfo TrickReadyField =
            AccessTools.Field(typeof(ServerCorpse), "_trickReadyTime");

        private static bool _fieldWarned;

        /// <summary>
        /// 在原版冷却值之上追加 <see cref="CorpseHideCooldownFeature.ExtraValue"/> 秒。
        /// </summary>
        /// <remarks>
        /// 由 <c>Corpse.Surface</c> 的 Postfix 调用——此时原版刚写完冷却值，直接加偏移即可。
        /// 额外为 0、字段不存在或尸体为空时不动作（功能空转/降级）。
        /// </remarks>
        /// <param name="corpse">刚被翻出的尸体（原版 <see cref="Server.Game.Corpse"/>）。</param>
        internal static void Extend(ServerCorpse corpse)
        {
            int extra = CorpseHideCooldownFeature.ExtraValue;
            if (extra <= 0 || corpse == null)
                return;

            if (TrickReadyField == null)
            {
                if (!_fieldWarned)
                {
                    _fieldWarned = true;
                    global::ClueDetail.Core.Log.Warn(
                        "尸体翻出冷却：找不到 Corpse._trickReadyTime（游戏低于 0.2.3 热修？）——" +
                        "仅保留原版冷却，不延长。");
                }
                return;
            }

            float current = (float)TrickReadyField.GetValue(corpse);
            float now = Time.realtimeSinceStartup;
            TrickReadyField.SetValue(corpse, Mathf.Max(current, now) + extra);
        }

        /// <summary>
        /// 只读原版冷却状态（供可选失败音使用）。
        /// </summary>
        /// <param name="corpse">要判断的尸体；null 时返回 false。</param>
        /// <returns>原版认为该尸体仍在藏尸冷却中时为 true。</returns>
        internal static bool IsTrickCooling(ServerCorpse corpse)
            => corpse != null && corpse.IsTrickCooling;
    }
}
