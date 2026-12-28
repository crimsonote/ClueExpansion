using System.Collections.Generic;
using ClueDetail.Core;
using ClueDetail.Core.Language;
using DummyClient;
using HarmonyLib;
using Protocol;
using ServerChatDevice = Server.Game.ChatDevice;
using ServerDeviceManager = Server.Game.DeviceManager;
using ServerGameHostPacketHandler = Server.Game.HostPacketHandler;
using ServerGameHostPeerSession = Server.Game.HostPeerSession;
using ServerGamePlayer = Server.Game.Player;
using ServerGameRoom = Server.Game.GameRoom;
using ServerArmory = Server.Game.Armory;

namespace ClueDetail.Features.Host.MastermindSelfBlack
{
    /// <summary>黑幕转黑的全部 Harmony 挂点；每个补丁类都是功能的直接嵌套类型。</summary>
    internal partial class MastermindSelfBlackFeature
    {
        /// <summary>
        /// 发信机命令入口：只在发信机（DeviceChat）里认领自己的命令词。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 与 <c>GameChat.ChatCommandHook</c> 一样在 <c>Handle_C_CHAT_MESSAGE</c> 拦截并
        /// <c>room.Push</c> 到主线程；不认识的命令一律放行，不抢其它模块。
        /// </para>
        /// <para>
        /// 命令自身不广播、不写 <c>DeviceChatLog</c>、不调用 <c>ChatDevice.RecordMessageClue</c>，
        /// 因此不会留下任何发信机线索或聊天记录。无论校验是否通过都吞掉命令，避免命令词外泄。
        /// </para>
        /// </remarks>
        [HarmonyPriority(Priority.First)]
        [HarmonyPatch(typeof(ServerGameHostPacketHandler), "Handle_C_CHAT_MESSAGE")]
        internal static class ChatCommandHook
        {
            private static bool Prefix(IPacketSink session, Packet packet)
            {
                if (!FeatureLoader.Enabled<MastermindSelfBlackFeature>()) return true;
                if (!DeviceCommandOn) return true;

                string command = DeviceCommandValue;
                if (command.Length == 0) return true;

                if (!(packet?.Pkt is C_CHAT_MESSAGE msg) || msg.Type != EChatType.DeviceChat)
                {
                    return true;
                }

                if (!string.Equals(
                        (msg.Text ?? string.Empty).Trim(),
                        command,
                        global::System.StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                try
                {
                    ServerGameRoom room = ServerGameRoom.Instance;
                    if (room == null)
                    {
                        return false;
                    }

                    ServerGameHostPeerSession peer = session as ServerGameHostPeerSession;
                    int deviceId = msg.DeviceId;
                    room.Push(delegate
                    {
                        if (!FeatureLoader.Enabled<MastermindSelfBlackFeature>() || !DeviceCommandOn)
                        {
                            return;
                        }

                        if (room.IsMigrating)
                        {
                            return;
                        }

                        ServerGamePlayer sender = peer?.Player;
                        if (sender == null || sender.PublicInfo == null)
                        {
                            return;
                        }

                        ServerChatDevice chatDevice =
                            ServerDeviceManager.Instance?.GetDeviceById(deviceId) as ServerChatDevice;
                        if (chatDevice == null || !chatDevice.IsOccupiedBy(sender))
                        {
                            global::ClueDetail.Core.Log.Info(
                                $"黑幕转黑：发信机命令忽略（发信机占用不匹配 device={deviceId} pid={sender.PublicInfo.PlayerId}）。");
                            ReplyDenied(sender, deviceId);
                            return;
                        }

                        if (!MastermindSelfBlackLogic.TryConvertFromDeviceCommand(
                                room, sender, out _, out string message))
                        {
                            global::ClueDetail.Core.Log.Info($"黑幕转黑：发信机命令未执行（{message}）。");
                            ReplyDenied(sender, deviceId);
                            return;
                        }

                        global::ClueDetail.Core.Log.Info(
                            $"黑幕转黑：黑幕 {sender.Name} 通过发信机转为黑方（device={deviceId}）。");
                    });
                    return false;
                }
                catch (global::System.Exception ex)
                {
                    global::ClueDetail.Core.Log.Exception(ex, "黑幕转黑：发信机命令拦截失败。");
                    return false;
                }
            }

            /// <summary>给尝试执行命令但无法触发的玩家发送私有发信机回执（不广播、不留痕）。</summary>
            private static void ReplyDenied(ServerGamePlayer sender, int deviceId)
            {
                if (sender == null || sender.PublicInfo == null)
                {
                    return;
                }

                string text = LanguageText.T(sender.PublicInfo.PlayerId, "selfblack.denied");
                global::ClueDetail.Features.Host.GameChat.GameChatFeature.SendDeviceLines(
                    sender, deviceId, new List<string> { text });
            }
        }

        /// <summary>
        /// 刀转移倒计时到期：按配置把黑幕转为黑方并保留凶器，不执行原版收刀逻辑。
        /// </summary>
        /// <remarks>
        /// 0.2.5 <c>Server.Game/Armory.ReturnWeapon</c>（private，仅由 <c>TickWeaponRecovery</c> 到期调用）。
        /// 返回 false 时原版不会 <c>RemoveWeapon</c> / <c>ClearWeaponTrace</c> / <c>SpawnNextWeapon</c>，
        /// 武器架线索保持原样。
        /// </remarks>
        [HarmonyPatch(typeof(ServerArmory), "ReturnWeapon")]
        internal static class WeaponTimeoutHook
        {
            private static bool Prefix(ServerArmory __instance, ServerGamePlayer mastermind)
            {
                if (!FeatureLoader.Enabled<MastermindSelfBlackFeature>()) return true;
                if (!AutoConvertOnTimeout) return true;

                ServerGameRoom room = ServerGameRoom.Instance;
                if (room == null)
                {
                    return true;
                }

                if (!MastermindSelfBlackLogic.TryConvertOnWeaponTimeout(
                        room, mastermind, out _, out string message))
                {
                    global::ClueDetail.Core.Log.Info($"黑幕转黑：武器回收超时转黑未执行（{message}）。");
                    return true;
                }

                global::ClueDetail.Core.Log.Info(
                    $"黑幕转黑：武器回收倒计时到期，{mastermind?.Name} 转为黑方并保留凶器（武器架 #{__instance?.ID}）。");
                return false;
            }
        }

        /// <summary>超时结算前恢复已转黑黑幕的黑幕身份，保留原版「黑幕独胜」。</summary>
        [HarmonyPatch(typeof(ServerGameRoom), nameof(ServerGameRoom.GameOver))]
        internal static class TimeoutResultHook
        {
            private static void Prefix(ServerGameRoom __instance)
            {
                if (!FeatureLoader.Enabled<MastermindSelfBlackFeature>()) return;

                try
                {
                    if (MastermindSelfBlackLogic.RestoreForTimeout(__instance))
                    {
                        global::ClueDetail.Core.Log.Info("超时结算：已按黑幕独胜处理转黑的黑幕。");
                    }
                }
                catch (global::System.Exception ex)
                {
                    global::ClueDetail.Core.Log.Exception(ex, "黑幕转黑：超时结算恢复黑幕身份失败。");
                }
            }
        }

        /// <summary>每局设置新黑幕时清空转黑记录。</summary>
        [HarmonyPatch(typeof(ServerGameRoom), nameof(ServerGameRoom.SetMasterMind))]
        internal static class RoundResetHook
        {
            private static void Postfix(ServerGameRoom __instance)
            {
                if (!FeatureLoader.Enabled<MastermindSelfBlackFeature>()) return;
                if (__instance?.MasterMind != null)
                {
                    MastermindSelfBlackLogic.ResetRound();
                }
            }
        }
    }
}
