using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Protocol;
using ServerArmory = Server.Game.Armory;
using ShadowSabotageFeature = ClueDetail.Features.Host.ShadowSabotage.ShadowSabotageFeature;
using ServerGamePlayer = Server.Game.Player;
using ServerGameRoom = Server.Game.GameRoom;

namespace ClueDetail.Features.Host.MastermindSelfBlack
{
    /// <summary>
    /// 黑幕转黑的校验、转换与超时恢复逻辑（纯服务端，主线程调用）。
    /// </summary>
    /// <remarks>
    /// 游戏版本基准 0.2.5：<c>Server.Game.Player.Color</c> 的 setter 已处理变黑通知、
    /// <c>ChangeColor</c> 下发与 5 秒攻击冷却；<c>Server.Game.Armory.ReturnWeapon</c>（private）是
    /// 刀转移倒计时到期的唯一收口；<c>GameRoom.SetMasterMind</c> 每次开局设置新黑幕。
    /// </remarks>
    internal static class MastermindSelfBlackLogic
    {
        private const string Tag = "MastermindSelfBlack";

        private static readonly MethodInfo StopWeaponRecoveryMethod =
            AccessTools.Method(typeof(ServerArmory), "StopWeaponRecovery");

        private static readonly MethodInfo MasterMindPropertySetter =
            AccessTools.Property(typeof(ServerGameRoom), nameof(ServerGameRoom.MasterMind))?.GetSetMethod(true);

        private static readonly FieldInfo MasterMindBackingField =
            AccessTools.Field(typeof(ServerGameRoom), "<MasterMind>k__BackingField");

        /// <summary>本局已转黑玩家 id（0 = 本局尚无转换）。</summary>
        internal static int ConvertedPlayerId { get; private set; }

        /// <summary>清空本局转换记录（换局 / 热关闭）。</summary>
        internal static void ResetRound()
        {
            ConvertedPlayerId = 0;
        }

        /// <summary>场上是否存在除 <paramref name="exclude"/> 外的存活黑方。</summary>
        internal static bool HasOtherAliveBlack(ServerGameRoom room, ServerGamePlayer exclude)
        {
            if (room?.Players == null)
            {
                return false;
            }

            for (int i = 0; i < room.Players.Count; i++)
            {
                ServerGamePlayer player = room.Players[i];
                if (player == null || player == exclude || player.IsSpectator || !player.IsAlive)
                {
                    continue;
                }

                if (player.Color == EPlayerColor.Black)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>发信机命令入口：额外要求场上没有其他存活黑方。</summary>
        internal static bool TryConvertFromDeviceCommand(
            ServerGameRoom room,
            ServerGamePlayer player,
            out string code,
            out string text)
        {
            if (!Validate(room, player, requireNoOtherBlack: true, out code, out text))
            {
                return false;
            }

            return ConvertCore(room, player, "发信机命令", out code, out text);
        }

        /// <summary>刀转移倒计时到期入口：不检查其他存活黑方。</summary>
        internal static bool TryConvertOnWeaponTimeout(
            ServerGameRoom room,
            ServerGamePlayer player,
            out string code,
            out string text)
        {
            if (!Validate(room, player, requireNoOtherBlack: false, out code, out text))
            {
                return false;
            }

            return ConvertCore(room, player, "武器回收倒计时到期", out code, out text);
        }

        /// <summary>超时结算前恢复已转黑玩家的黑幕身份与颜色（保留黑幕独胜待遇）。</summary>
        internal static bool RestoreForTimeout(ServerGameRoom room)
        {
            int id = ConvertedPlayerId;
            if (room == null || id <= 0 || room.State != EGameState.Survive)
            {
                return false;
            }

            ServerGamePlayer player = room.Players?.FirstOrDefault(
                p => p != null && p.PublicInfo != null && p.PublicInfo.PlayerId == id);
            if (player == null)
            {
                return false;
            }

            if (!TrySetMasterMind(room, player))
            {
                return false;
            }

            try
            {
                if (player.Color != EPlayerColor.Dark)
                {
                    player.Color = EPlayerColor.Dark;
                }
            }
            catch (Exception ex)
            {
                global::ClueDetail.Core.Log.Exception(ex, "黑幕转黑：超时结算恢复黑幕颜色失败。");
                try
                {
                    player.PrivateInfo.Color = EPlayerColor.Dark;
                }
                catch
                {
                }
            }

            global::ClueDetail.Core.Log.Info(
                $"超时结算：恢复 {player.Name}（#{id}）的黑幕身份。");
            return true;
        }

        private static bool Validate(
            ServerGameRoom room,
            ServerGamePlayer player,
            bool requireNoOtherBlack,
            out string code,
            out string text)
        {
            if (room == null)
            {
                code = "no room";
                text = "当前没有房间";
                return false;
            }

            if (room.IsMigrating)
            {
                code = "migrating";
                text = "正在主机迁移";
                return false;
            }

            if (room.State != EGameState.Survive)
            {
                code = "invalid state";
                text = $"当前阶段为 {room.State}，只能在生存阶段转黑";
                return false;
            }

            if (player == null || player.PublicInfo == null)
            {
                code = "no player";
                text = "找不到转黑目标";
                return false;
            }

            if (player.IsSpectator)
            {
                code = "spectator";
                text = "观战者不能转黑";
                return false;
            }

            if (!player.IsAlive)
            {
                code = "dead";
                text = "已死亡的黑幕不能转黑";
                return false;
            }

            if (player.Color != EPlayerColor.Dark)
            {
                code = "not dark";
                text = $"目标当前身份为 {player.Color}，不是黑幕";
                return false;
            }

            if (room.MasterMind != player)
            {
                code = "not mastermind";
                text = "目标不是当前黑幕";
                return false;
            }

            if (player.Weapon == null)
            {
                code = "no weapon";
                text = "刀不在黑幕手上，不能转黑";
                return false;
            }

            if (requireNoOtherBlack && HasOtherAliveBlack(room, player))
            {
                code = "other black";
                text = "场上已有其他存活黑方，不能转黑";
                return false;
            }

            code = null;
            text = null;
            return true;
        }

        private static bool ConvertCore(
            ServerGameRoom room,
            ServerGamePlayer player,
            string trigger,
            out string code,
            out string text)
        {
            try
            {
                StopWeaponRecovery(player);
                if (!TrySetMasterMind(room, null))
                {
                    code = "pointer";
                    text = "无法清除黑幕指针";
                    return false;
                }

                player.Color = EPlayerColor.Black;
                try
                {
                    ShadowSabotageFeature.OnMastermindConverted(player);
                }
                catch (Exception ex)
                {
                    global::ClueDetail.Core.Log.Exception(ex, "黑幕转黑：收回黑幕专属破坏点信息失败。");
                }

                player.SendKillLimit();
                player.RemainKill = room.BlackKillLimit;
                ConvertedPlayerId = player.PublicInfo.PlayerId;

                global::ClueDetail.Core.Log.Info(
                    $"{trigger}：黑幕 {player.Name}（#{player.PublicInfo.PlayerId}）转为黑方，保留凶器。");
                code = null;
                text = null;
                return true;
            }
            catch (Exception ex)
            {
                global::ClueDetail.Core.Log.Exception(ex, "黑幕转黑：转换失败。");
                code = "error";
                text = ex.Message;
                return false;
            }
        }

        /// <summary>停止当前武器架的回收倒计时并清零客户端倒计时（不碰武器架线索与其他状态）。</summary>
        private static void StopWeaponRecovery(ServerGamePlayer player)
        {
            ServerArmory armory = Server.Game.DeviceManager.Instance?.CurrentArmory;
            try
            {
                if (armory != null && StopWeaponRecoveryMethod != null)
                {
                    StopWeaponRecoveryMethod.Invoke(armory, new object[] { player, false });
                    return;
                }
            }
            catch (Exception ex)
            {
                global::ClueDetail.Core.Log.Exception(ex, "黑幕转黑：停止武器回收倒计时失败，改用直接清零。");
            }

            try
            {
                if (armory?.DeviceInfo?.StateList != null && armory.DeviceInfo.StateList.Count > 8)
                {
                    armory.DeviceInfo.StateList[7] = 0;
                    armory.DeviceInfo.StateList[8] = 0;
                }

                if (player?.Session != null)
                {
                    player.Session.Send(new S_WEAPON_RECOVERY
                    {
                        RemainSecond = 0,
                        TotalSecond = 0,
                        Locked = false
                    });
                }
            }
            catch (Exception ex)
            {
                global::ClueDetail.Core.Log.Exception(ex, "黑幕转黑：重置武器回收倒计时失败。");
            }
        }

        /// <summary>通过私有属性 setter 直接写 MasterMind，避免触发其它模块对 SetMasterMind 的前缀。</summary>
        private static bool TrySetMasterMind(ServerGameRoom room, ServerGamePlayer player)
        {
            if (room == null)
            {
                return false;
            }

            try
            {
                if (MasterMindPropertySetter != null)
                {
                    MasterMindPropertySetter.Invoke(room, new object[] { player });
                    return true;
                }

                if (MasterMindBackingField != null)
                {
                    MasterMindBackingField.SetValue(room, player);
                    return true;
                }
            }
            catch (Exception ex)
            {
                global::ClueDetail.Core.Log.Exception(ex, "黑幕转黑：设置黑幕指针失败。");
            }

            return false;
        }
    }
}
