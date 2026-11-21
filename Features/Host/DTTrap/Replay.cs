using System;
using System.Reflection;
using ClueDetail.Core;
using HarmonyLib;
using Protocol;
using ServerGamePlayer = Server.Game.Player;
using ServerGameRoom = Server.Game.GameRoom;

namespace ClueDetail.Features.Host.DTTrap
{
    /// <summary>
    /// 服务端回放磁带：破坏（黑）、死亡现场（死者）、同时刻黑镜头（黑）。
    /// </summary>
    /// <remarks>
    /// 只做香草回放；HideAndSeek 的 EndReplay 回放激活时自动跳过，避免两套 key/磁带互相干扰。
    /// 客户端对死者磁带的黑影修复在「ClueTrapReplay」里，默认关闭。
    /// </remarks>
    internal static class DTTrapReplay
    {
        private static readonly PropertyInfo RecordTimeProperty =
            typeof(ServerGamePlayer).GetProperty("RecordTime", BindingFlags.Public | BindingFlags.Instance);

        private static int _sabotageKey;
        private static int _sabotagePid;
        private static int _victimKey;
        private static int _victimPid;
        private static int _blackKey;
        private static int _blackPid;
        private static bool _requested;
        private static bool _setterWarned;

        /// <summary>破坏被解除/失效且没有死亡：丢弃破坏磁带，避免在无关回放里多出一段。</summary>
        internal static void ClearSabotage()
        {
            _sabotageKey = 0;
            _sabotagePid = 0;
        }

        internal static void Clear()
        {
            _sabotageKey = 0;
            _sabotagePid = 0;
            _victimKey = 0;
            _victimPid = 0;
            _blackKey = 0;
            _blackPid = 0;
            _requested = false;
        }

        /// <summary>武装完成：给黑录一段“黑破坏小熊”的磁带。</summary>
        internal static void OnArmed(ServerGamePlayer black)
        {
            if (!ReplayEnabled() || !IsRealClient(black))
            {
                return;
            }

            int key = NextKey(0);
            _sabotageKey = key;
            _sabotagePid = black.PublicInfo.PlayerId;
            SendRecord(black, key);
            global::ClueDetail.Core.Log.Info($"DT陷阱回放：已请黑 #{_sabotagePid} 录制破坏磁带 key={key}。");
        }

        /// <summary>死亡触发：给死者录死亡现场，给黑录同时刻镜头；并清掉黑的旧 RecordTime。</summary>
        internal static void PrepareDeath(ServerGamePlayer victim, ServerGamePlayer black)
        {
            // 不管回放开关如何，都清掉黑身上上一次刀杀的 RecordTime，避免尸体被串到旧磁带。
            ClearBlackRecordTime(black);

            if (!ReplayEnabled())
            {
                return;
            }

            int baseKey = NextKey(_sabotageKey);

            if (DTTrapFeature.ReplayVictimTapeValue && IsRealClient(victim))
            {
                _victimKey = NextKey(baseKey);
                _victimPid = victim.PublicInfo.PlayerId;
                SendRecord(victim, _victimKey);
                global::ClueDetail.Core.Log.Info(
                    $"DT陷阱回放：已请死者 #{_victimPid} 录制死亡现场 key={_victimKey}。");
            }

            if (DTTrapFeature.ReplayBlackShotValue && IsRealClient(black))
            {
                _blackKey = NextKey(_victimKey != 0 ? _victimKey : baseKey);
                _blackPid = black.PublicInfo.PlayerId;
                SendRecord(black, _blackKey);
                global::ClueDetail.Core.Log.Info(
                    $"DT陷阱回放：已请黑 #{_blackPid} 录制同时刻镜头 key={_blackKey}。");
            }
        }

        /// <summary>调查阶段：向对应客户端索取这三段磁带。</summary>
        internal static void RequestTapes()
        {
            if (_requested || !ReplayEnabled())
            {
                return;
            }

            _requested = true;
            SendRequest(_sabotagePid, _sabotageKey, "破坏");
            SendRequest(_victimPid, _victimKey, "死亡现场");
            SendRequest(_blackPid, _blackKey, "黑镜头");
        }

        internal static int VictimKey => _victimKey;

        // ══════════════════ 内部 ══════════════════

        private static bool ReplayEnabled()
        {
            if (!DTTrapFeature.ReplayTapeValue || DTTrapFeature.ReplayModeOff)
            {
                return false;
            }

            if (DTTrapFeature.ReplayModeForce)
            {
                return true;
            }

            return !HideAndSeekReplayActive();
        }

        private static bool IsRealClient(ServerGamePlayer player)
        {
            return player != null
                   && player.PublicInfo != null
                   && player.Session != null
                   && !player.IsDummy;
        }

        private static int NextKey(int avoid)
        {
            int key = Logic.NowInt;
            if (key <= 0)
            {
                key = 1;
            }

            if (avoid != 0 && key == avoid)
            {
                key++;
            }

            return key;
        }

        private static void SendRecord(ServerGamePlayer player, int key)
        {
            try
            {
                player.Session.Send(new S_RECORD_REPLAY { RecordTime = key });
            }
            catch (global::System.Exception ex)
            {
                global::ClueDetail.Core.Log.Exception(ex, "DT陷阱回放：发送 S_RECORD_REPLAY 失败。");
            }
        }

        private static void SendRequest(int pid, int key, string label)
        {
            if (pid == 0 || key == 0)
            {
                return;
            }

            var player = Logic.FindPlayer(pid);
            if (!IsRealClient(player))
            {
                return;
            }

            try
            {
                var pkt = new S_REQUEST_TAPE { RecordTime = key };
                pkt.RecordTimes.Add(key);
                player.Session.Send(pkt);
                global::ClueDetail.Core.Log.Info(
                    $"DT陷阱回放：向 #{pid} 索取{label}磁带 key={key}。");
            }
            catch (global::System.Exception ex)
            {
                global::ClueDetail.Core.Log.Exception(ex, $"DT陷阱回放：索取{label}磁带失败。");
            }
        }

        private static void ClearBlackRecordTime(ServerGamePlayer black)
        {
            if (black == null || RecordTimeProperty == null)
            {
                return;
            }

            try
            {
                MethodInfo setter = RecordTimeProperty.GetSetMethod(true);
                if (setter == null)
                {
                    return;
                }

                setter.Invoke(black, new object[] { 0 });
            }
            catch (global::System.Exception ex)
            {
                if (!_setterWarned)
                {
                    _setterWarned = true;
                    global::ClueDetail.Core.Log.Exception(ex, "DT陷阱回放：清零黑 RecordTime 失败（可能串带）。");
                }
            }
        }

        /// <summary>
        /// HideAndSeek 的 EndReplay 是否处于激活状态（纯反射，未安装/禁用都返回 false）。
        /// </summary>
        private static bool HideAndSeekReplayActive()
        {
            try
            {
                Type mode = AccessTools.TypeByName("HideAndSeek.Core.ModeRuntime");
                PropertyInfo bypass = mode?.GetProperty("Bypass", BindingFlags.Public | BindingFlags.Static);
                if (bypass != null && bypass.GetValue(null) is bool b && b)
                {
                    return false;
                }

                Type diag = AccessTools.TypeByName("HideAndSeek.Core.Diagnostics");
                MethodInfo isLoaded = diag?.GetMethod("IsLoaded", new[] { typeof(string) });
                if (isLoaded == null || !(isLoaded.Invoke(null, new object[] { "EndReplay" }) is bool loaded && loaded))
                {
                    return false;
                }

                Type replay = AccessTools.TypeByName("HideAndSeek.Features.Replay.ReplayFeature");
                FieldInfo playOnEnd = replay?.GetField("PlayOnEnd", BindingFlags.Public | BindingFlags.Static);
                if (playOnEnd != null)
                {
                    object entry = playOnEnd.GetValue(null);
                    PropertyInfo value = entry?.GetType().GetProperty("Value", BindingFlags.Public | BindingFlags.Instance);
                    if (value != null && value.GetValue(entry) is bool on && !on)
                    {
                        return false;
                    }
                }

                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
