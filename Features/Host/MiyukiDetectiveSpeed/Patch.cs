using System.Collections.Generic;
using ClueDetail.Core;
using HarmonyLib;
using Protocol;
using ServerGameRoom = Server.Game.GameRoom;

namespace ClueDetail.Features.Host.MiyukiDetectiveSpeed
{
    internal partial class MiyukiDetectiveSpeedFeature
    {
        /// <summary>美幸（黄毛）的角色 DataId（CharacterData.json / CharacterDic）。</summary>
        private const int MiyukiCharacterId = 107;

        private static bool _skillResolved;
        private static ESkillType _miyukiSkill;

        /// <summary>被我们乘过速的玩家：PlayerId → 当时乘的倍率。离开调查阶段时按它恢复。</summary>
        private static readonly Dictionary<int, float> _multiplied = new Dictionary<int, float>();

        /// <summary>
        /// 是否拥有美幸（黄毛）技能：只判技能类型，不判角色 id。
        /// 美幸技能取自 <c>Managers.Data.CharacterDic</c> 里 DataId=107 的 <c>Skill</c>
        /// （与捉迷藏 MiyukiScanFeature.HasMiyukiAbility 同口径，
        /// 技能被偷/换掉的人不该继续保留能力，偷到技能的非美幸角色则应该生效）。
        /// </summary>
        private static bool HasMiyukiAbility(Server.Game.Player player)
        {
            var dic = Managers.Data?.CharacterDic;
            if (!_skillResolved && dic != null)
            {
                foreach (var kv in dic)
                {
                    var cd = kv.Value;
                    if (cd != null && cd.DataId == MiyukiCharacterId)
                    {
                        _miyukiSkill = cd.Skill;
                        _skillResolved = true;
                        break;
                    }
                }
            }

            return _skillResolved
                && player.SkillComponent?.Data != null
                && player.SkillComponent.Data.Type == _miyukiSkill;
        }

        /// <summary>
        /// 服务端：调查阶段，持有黄毛（美幸）技能的角色移动速度倍率。
        /// </summary>
        /// <remarks>
        /// 速度唯一来源是 <c>Server.Game.BuffComponent.RefreshSpeed</c>（与捉迷藏 SpeedBoost 同款）：
        /// Postfix 里乘倍率并 <c>SendChangeSpeed</c> 下发（只发自己）。
        /// 只在 <c>EGameState.Detective</c> 生效；生存阶段不触发。
        /// </remarks>
        [HarmonyPatch(typeof(Server.Game.BuffComponent), nameof(Server.Game.BuffComponent.RefreshSpeed))]
        internal static class RefreshSpeedHook
        {
            private static void Postfix(Server.Game.BuffComponent __instance)
            {
                if (!FeatureLoader.Enabled<MiyukiDetectiveSpeedFeature>())
                {
                    return;
                }

                if (SpeedMultiplier == null)
                {
                    return;
                }

                float mul = SpeedMultiplier.Value;
                if (mul <= 1.001f)
                {
                    return;
                }

                var player = __instance?.Owner;
                if (player == null || !player.IsAlive || player.PublicInfo == null
                    || player.PublicInfo.IsGhost)
                {
                    return;
                }

                var room = ServerGameRoom.Instance;
                if (room == null || room.State != EGameState.Detective)
                {
                    return;
                }

                if (!HasMiyukiAbility(player))
                {
                    return;
                }

                player.PrivateInfo.Speed *= mul;
                player.SendChangeSpeed();
                _multiplied[player.PublicInfo.PlayerId] = mul;
            }
        }

        /// <summary>
        /// 阶段切换：只在**离开调查阶段**（Detective → 其它）时，把乘上去的倍率恢复掉。
        /// </summary>
        /// <remarks>
        /// 不调 <c>RefreshSpeed</c>：它会触发别的 mod 在同一点挂的 Postfix（如捉迷藏的黑方倍率），
        /// 反复乘会改变别人的速度。这里只对**我们自己乘过**的玩家做 <c>/= mul</c> 并回发一次
        /// <c>SendChangeSpeed</c>；死亡/幽灵跳过（速度由原版直接设置，不归本功能管）。
        /// </remarks>
        [HarmonyPatch(typeof(ServerGameRoom), nameof(ServerGameRoom.ChangeGameState),
            new[] { typeof(EGameState) })]
        internal static class StateChangeHook
        {
            private static EGameState _lastState;

            private static void Prefix(ServerGameRoom __instance)
            {
                _lastState = __instance == null ? EGameState.NoneState : __instance.State;
            }

            private static void Postfix(ServerGameRoom __instance, EGameState __0)
            {
                if (!FeatureLoader.Enabled<MiyukiDetectiveSpeedFeature>())
                {
                    return;
                }

                if (__instance == null || _lastState != EGameState.Detective
                    || __0 == EGameState.Detective)
                {
                    return;
                }

                RestoreSpeeds();
            }
        }

        /// <summary>把 <see cref="_multiplied"/> 里记录的倍率逐人撤销；找不到/已死亡/幽灵则跳过。</summary>
        internal static void RestoreSpeeds()
        {
            if (_multiplied.Count == 0)
            {
                return;
            }

            var room = ServerGameRoom.Instance;
            if (room == null)
            {
                _multiplied.Clear();
                return;
            }

            foreach (var p in room.Players)
            {
                if (p == null || p.PublicInfo == null || !p.IsAlive || p.PublicInfo.IsGhost)
                {
                    continue;
                }

                if (!_multiplied.TryGetValue(p.PublicInfo.PlayerId, out float mul)
                    || mul <= 0.001f)
                {
                    continue;
                }

                p.PrivateInfo.Speed /= mul;
                p.SendChangeSpeed();
            }

            _multiplied.Clear();
        }
    }
}
