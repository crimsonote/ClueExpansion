using System.Reflection;
using ClueDetail.Core;
using HarmonyLib;
using Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using ServerGameRoom = Server.Game.GameRoom;

namespace ClueDetail.Features.Both.SearchLimit
{
    internal partial class SearchLimitFeature
    {
        /// <summary>
        /// 服务端：原版在 <c>SetLobbyPresetFields</c> 里把 ScanLimit 夹到 1..10，
        /// 这里在 Postfix 里按功能口径写回（覆盖值优先，其次接受 UI 选出的高档位）。
        /// </summary>
        /// <remarks>
        /// 0.2.x 反编译：Custom 分支 <c>Math.Clamp(info.ScanLimit, 1, 10)</c>；
        /// 预设难度分支直接用预设表的值。所以只在 Postfix 里覆盖最终字段，
        /// 不改原方法体，也不动难度的其它字段。
        /// <para>
        /// 同一个方法被 <c>ApplyLobbyPreset</c>（房主保存）、<c>LoadSavedLobbyPreset</c>（开局读档）、
        /// <c>RestoreDifficultAfterMigration</c>（主机迁移）三条链调用，一个 Postfix 全部覆盖。
        /// </para>
        /// </remarks>
        [HarmonyPatch(typeof(ServerGameRoom), "SetLobbyPresetFields")]
        internal static class HostPresetHook
        {
            private static void Postfix(ServerGameRoom __instance, LobbyPresetInfo info)
            {
                if (!FeatureLoader.Enabled<SearchLimitFeature>())
                {
                    return;
                }

                if (__instance == null)
                {
                    return;
                }

                if (OverrideUI != null && OverrideUI.Value)
                {
                    __instance.ScanLimit = Mathf.Clamp(OverrideScanLimit.Value, 1, MaxScanLimit);
                    return;
                }

                // 原版范围（<=10）保持原方法的结果；只有本模块的 UI 会产出 >10 的值。
                if (info != null && info.ScanLimit >= FirstBeyondVanilla)
                {
                    __instance.ScanLimit = Mathf.Clamp(info.ScanLimit, FirstBeyondVanilla, MaxScanLimit);
                }
            }
        }

        /// <summary>大厅设置页：把「搜索次数」滑条的范围从 1..10 换成档位索引。</summary>
        [HarmonyPatch(typeof(UI_LobbyPreset), "InitSliders")]
        internal static class LadderInitHook
        {
            private static void Postfix(UI_LobbyPreset __instance)
            {
                if (!FeatureLoader.Enabled<SearchLimitFeature>())
                {
                    RestoreVanilla(__instance);
                    return;
                }

                ApplySliderMode(__instance);
            }
        }

        /// <summary>
        /// 大厅设置页：拖动时把「档位索引」翻译成真实次数。
        /// </summary>
        /// <remarks>
        /// 必须 Prefix 接管并返回 false：原方法会把滑条值直接写进 <c>_working.ScanLimit</c>
        /// 并刷新文本，而档位模式下滑条值是下标（0..N-1），写进去就成了 0..16。
        /// 用 <c>SetValueWithoutNotify</c> 回写下标，避免递归触发 onValueChanged。
        /// </remarks>
        [HarmonyPatch(typeof(UI_LobbyPreset), "OnScanLimitChanged")]
        internal static class LadderValueHook
        {
            private static bool Prefix(UI_LobbyPreset __instance, float v)
            {
                if (!FeatureLoader.Enabled<SearchLimitFeature>())
                {
                    return true;   // 放行原方法（开关关掉时恢复原版 1..10 语义）
                }

                if (__instance == null)
                {
                    return true;
                }

                // 原方法用 _suppressCallback 挡「刷新时回写」；这里保持一致。
                if (SuppressField != null && (bool)SuppressField.GetValue(__instance))
                {
                    return true;
                }

                LobbyPresetInfo working = GetWorking(__instance);
                if (working == null)
                {
                    return true;
                }

                // off：把残留的档位范围收回原版，并按原版 1..10 写入。
                if (Mode == ModeOff)
                {
                    RestoreVanilla(__instance);

                    int vanilla = Mathf.Clamp(Mathf.RoundToInt(v), 1, 10);
                    working.ScanLimit = vanilla;

                    TMP_Text vanillaText = TextOf(__instance);
                    if (vanillaText != null)
                    {
                        vanillaText.text = vanilla.ToString();
                    }

                    return false;
                }

                // linear：滑条值就是真实次数，放行原版方法。
                if (Mode == ModeLinear)
                {
                    return true;
                }

                int index = Mathf.Clamp(Mathf.RoundToInt(v), 0, Ladder.Length - 1);
                int real = Ladder[index];
                working.ScanLimit = real;

                Slider slider = SliderOf(__instance);
                if (slider != null)
                {
                    slider.SetValueWithoutNotify(index);
                }

                TMP_Text text = TextOf(__instance);
                if (text != null)
                {
                    text.text = real.ToString();
                }

                return false;
            }
        }

        /// <summary>
        /// 大厅设置页：每次刷新都按真实次数回显到档位索引；功能关闭时恢复原版范围。
        /// </summary>
        /// <remarks>
        /// 原方法先 <c>SetValueWithoutNotify(_working.ScanLimit)</c>（5000 会被 Unity 夹到滑条上限），
        /// 所以必须在 Postfix 里按 <see cref="LadderIndexOf"/> 重新对位。
        /// </remarks>
        [HarmonyPatch(typeof(UI_LobbyPreset), "RefreshDeductionPage")]
        internal static class LadderRefreshHook
        {
            private static void Postfix(UI_LobbyPreset __instance)
            {
                if (__instance == null)
                {
                    return;
                }

                if (!FeatureLoader.Enabled<SearchLimitFeature>())
                {
                    // 热关闭后残留的档位范围要收掉（这是「恢复原版」，不是功能生效）。
                    RestoreVanilla(__instance);
                    return;
                }

                ApplySliderMode(__instance);
            }
        }

        // ══════════════════ 反射与滑条辅助 ══════════════════

        /// <summary><c>UI_Base.GetSlider(int)</c>（protected）。</summary>
        private static readonly MethodInfo GetSliderMethod =
            AccessTools.Method(typeof(UI_Base), "GetSlider", new[] { typeof(int) });

        /// <summary><c>UI_Base.GetText(int)</c>（protected）。</summary>
        private static readonly MethodInfo GetTextMethod =
            AccessTools.Method(typeof(UI_Base), "GetText", new[] { typeof(int) });

        private static readonly System.Reflection.FieldInfo WorkingField =
            AccessTools.Field(typeof(UI_LobbyPreset), "_working");

        private static readonly System.Reflection.FieldInfo SuppressField =
            AccessTools.Field(typeof(UI_LobbyPreset), "_suppressCallback");

        /// <summary>当前打开着的设置页（<c>UI_LobbyPreset.s_opened</c>，private static）。</summary>
        private static readonly System.Reflection.FieldInfo OpenedField =
            AccessTools.Field(typeof(UI_LobbyPreset), "s_opened");

        /// <summary>「搜索次数」滑条在 <c>UI_LobbyPreset.Sliders</c> 里的下标。</summary>
        /// <remarks>0.2.x 反编译：<c>GetSlider(8)</c>（<c>Sliders.ScanLimitSlider</c>）。</remarks>
        private const int ScanLimitSliderIndex = 8;

        /// <summary>「搜索次数」数值在 <c>UI_LobbyPreset.Texts</c> 里的下标。</summary>
        /// <remarks>0.2.x 反编译：<c>SetValue(Texts.ScanLimitValue, ...)</c>，枚举下标 26。</remarks>
        private const int ScanLimitValueTextIndex = 26;

        /// <summary>按滑条模式分流：off = 原版 1..10；linear = 1..SliderMax；ladder = 档位表。</summary>
        private static void ApplySliderMode(UI_LobbyPreset instance)
        {
            switch (Mode)
            {
                case ModeOff:
                    RestoreVanilla(instance);
                    return;
                case ModeLinear:
                    ApplyLinear(instance);
                    return;
                default:
                    ApplyLadder(instance);
                    return;
            }
        }

        /// <summary>线性模式：滑条 1..SliderMax，滑条值就是真实次数（原版拖动/刷新逻辑天然正确）。</summary>
        private static void ApplyLinear(UI_LobbyPreset instance)
        {
            Slider slider = SliderOf(instance);
            if (slider == null)
            {
                return;
            }

            int max = Mathf.Clamp(SliderMax == null ? 1000 : SliderMax.Value, 10, MaxScanLimit);
            slider.wholeNumbers = false;
            slider.minValue = 1f;
            slider.maxValue = max;

            LobbyPresetInfo working = GetWorking(instance);
            if (working == null)
            {
                return;
            }

            slider.SetValueWithoutNotify(Mathf.Clamp(working.ScanLimit, 1, max));

            TMP_Text text = TextOf(instance);
            if (text != null)
            {
                text.text = working.ScanLimit.ToString();
            }
        }

        /// <summary>把滑条切成档位模式，并按当前工作值回显。</summary>
        private static void ApplyLadder(UI_LobbyPreset instance)
        {
            Slider slider = SliderOf(instance);
            if (slider == null)
            {
                return;
            }

            slider.wholeNumbers = true;
            slider.minValue = 0f;
            slider.maxValue = Ladder.Length - 1;

            LobbyPresetInfo working = GetWorking(instance);
            if (working == null)
            {
                return;
            }

            slider.SetValueWithoutNotify(LadderIndexOf(working.ScanLimit));

            TMP_Text text = TextOf(instance);
            if (text != null)
            {
                text.text = working.ScanLimit.ToString();
            }
        }

        /// <summary>把滑条恢复原版 1..10（热关闭 / 功能未启用时）。</summary>
        private static void RestoreVanilla(UI_LobbyPreset instance)
        {
            Slider slider = SliderOf(instance);
            if (slider == null)
            {
                return;
            }

            slider.wholeNumbers = false;
            slider.minValue = 1f;
            slider.maxValue = 10f;

            LobbyPresetInfo working = GetWorking(instance);
            if (working == null)
            {
                return;
            }

            int clamped = Mathf.Clamp(working.ScanLimit, 1, 10);
            slider.SetValueWithoutNotify(clamped);

            TMP_Text text = TextOf(instance);
            if (text != null)
            {
                text.text = clamped.ToString();
            }
        }

        /// <summary>热切换时把已经打开着的设置页同步到新口径（由 Feature 的 OnEnabled/OnDisabled 调）。</summary>
        internal static void SyncOpened()
        {
            if (OpenedField == null)
            {
                return;
            }

            if (!(OpenedField.GetValue(null) is UI_LobbyPreset opened) || opened == null)
            {
                return;
            }

            if (FeatureLoader.Enabled<SearchLimitFeature>())
            {
                ApplySliderMode(opened);
            }
            else
            {
                RestoreVanilla(opened);
            }
        }

        private static Slider SliderOf(UI_LobbyPreset instance)
        {
            if (GetSliderMethod == null)
            {
                return null;
            }

            return GetSliderMethod.Invoke(instance, new object[] { ScanLimitSliderIndex }) as Slider;
        }

        private static TMP_Text TextOf(UI_LobbyPreset instance)
        {
            if (GetTextMethod != null)
            {
                var text = GetTextMethod.Invoke(instance, new object[] { ScanLimitValueTextIndex }) as TMP_Text;
                if (text != null)
                {
                    return text;
                }
            }

            // 兜底：UI_Base.BindTexts 按枚举名找节点，名字就是 ScanLimitValue。
            Transform node = FindDeep(instance.transform, "ScanLimitValue");
            return node != null ? node.GetComponent<TMP_Text>() : null;
        }

        private static LobbyPresetInfo GetWorking(UI_LobbyPreset instance)
        {
            return WorkingField != null ? WorkingField.GetValue(instance) as LobbyPresetInfo : null;
        }

        /// <summary>真实次数 → 最近档位下标（表外值如 531 取 500 这一档）。</summary>
        private static int LadderIndexOf(int value)
        {
            int best = 0;
            int bestDiff = int.MaxValue;
            for (int i = 0; i < Ladder.Length; i++)
            {
                int diff = Mathf.Abs(Ladder[i] - value);
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    best = i;
                }
            }

            return best;
        }

        private static Transform FindDeep(Transform root, string name)
        {
            if (root == null)
            {
                return null;
            }

            if (root.name == name)
            {
                return root;
            }

            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindDeep(root.GetChild(i), name);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

    }
}
