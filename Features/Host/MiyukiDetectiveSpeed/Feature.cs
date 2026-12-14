using BepInEx.Configuration;
using ClueDetail.Core;

namespace ClueDetail.Features.Host.MiyukiDetectiveSpeed
{
    /// <summary>
    /// 调查阶段：持有黄毛（美幸）技能的角色移动速度倍率。
    /// </summary>
    /// <remarks>
    /// 判据是**技能**而不是角色 id：美幸技能从 <c>Managers.Data.CharacterDic</c> 里
    /// DataId=107 的 <c>CharacterData.Skill</c> 解析，再比 <c>SkillComponent.Data.Type</c>
    /// （与捉迷藏 MiyukiScanFeature.HasMiyukiAbility 同口径：技能被偷/换掉就不再生效，
    /// 偷到技能的非美幸角色则生效）。
    /// 只在 <c>EGameState.Detective</c> 生效；生存阶段不受影响。
    /// </remarks>
    [PatchFeature(
        "MiyukiDetectiveSpeed",
        "调查阶段：持有黄毛（美幸）技能的角色移动速度倍率（默认 300%）。",
        defaultEnabled: false,
        side: FeatureSide.Host)]
    internal partial class MiyukiDetectiveSpeedFeature
    {
        /// <summary>调查阶段移动速度倍率（1.0 = 原版，3.0 = 300%）。</summary>
        public static ConfigEntry<float> SpeedMultiplier { get; private set; }

        public static void Bind(ConfigFile config, string section)
        {
            SpeedMultiplier = config.Bind(
                section,
                "SpeedMultiplier",
                3.0f,
                new ConfigDescription(
                    "调查阶段，持有黄毛（美幸）技能的角色移动速度倍率（1.0 = 原版，3.0 = 300%）。\n" +
                    "只在调查阶段生效；生存阶段不受影响。",
                    new AcceptableValueRange<float>(1f, 10f)));
        }

        /// <summary>热关闭：把已乘上去的额外速度清掉（只撤销本功能乘过的玩家）。</summary>
        public static void OnDisabled()
        {
            RestoreSpeeds();
        }
    }
}
