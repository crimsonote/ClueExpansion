using System;
using System.Collections.Generic;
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

        /// <summary>一次武装完成（安装陷阱）对应的破坏磁带：黑是谁、录像 key 是多少。</summary>
        /// <remarks>
        /// ⚠️ 必须是列表而不是单槽：每次武装完成都会新发一个 `S_RECORD_REPLAY`，
        /// 只留最后一个 key 的话，调查阶段 `RequestTapes` 只会索取最后一次，
        /// 之前每次安装的破坏磁带永远不回放。
        /// </remarks>
        private struct SabotageTape
        {
            public int Pid;
            public int Key;
            public TrapKind Kind;

            public SabotageTape(int pid, int key, TrapKind kind)
            {
                Pid = pid;
                Key = key;
                Kind = kind;
            }
        }

        /// <summary>一次陷阱致死对应的磁带：死者死亡现场 key、同时刻黑镜头 key。</summary>
        /// <remarks>
        /// 必须是按次的列表：同局两次陷阱致死时，单槽的死亡/黑镜头 key 会被后一次覆盖，
        /// 调查阶段只索取最后一次，前一次的死亡磁带永远不回放。
        /// </remarks>
        private struct DeathTape
        {
            public int VictimPid;
            public int VictimKey;
            public int BlackPid;
            public int BlackKey;
        }

        private static readonly List<SabotageTape> _sabotage = new List<SabotageTape>();
        private static readonly List<DeathTape> _deaths = new List<DeathTape>();
        private static bool _requested;
        private static bool _setterWarned;
        private static readonly HashSet<int> UsedKeys = new HashSet<int>();
        private static bool _deathSeen;
        private static bool _hsForceWarned;

        private static int LastSabotageKey
        {
            get
            {
                int max = 0;
                for (int i = 0; i < _sabotage.Count; i++)
                {
                    if (_sabotage[i].Key > max)
                    {
                        max = _sabotage[i].Key;
                    }
                }

                return max;
            }
        }

        /// <summary>破坏被解除/失效且没有死亡：丢弃破坏磁带，避免在无关回放里多出一段。</summary>
        internal static void ClearSabotage(TrapKind kind)
        {
            // 已经发生过陷阱死亡时，破坏磁带与死亡回放是同一批素材，不能因为
            // 藏尸/黑解除而丢掉。新一局由 Clear() 重置 _deathSeen。
            if (_deathSeen)
            {
                return;
            }

            // 只清这个陷阱种类自己的破坏磁带，别把同时武装的其它陷阱还没回放的素材一起删了。
            _sabotage.RemoveAll(delegate(SabotageTape tape) { return tape.Kind == kind; });
        }

        internal static void Clear()
        {
            _sabotage.Clear();
            _deaths.Clear();
            _requested = false;
            _deathSeen = false;
            _hsForceWarned = false;
            UsedKeys.Clear();
        }

        /// <summary>
        /// 陷阱已触发（延迟死亡开始）：只记“已有死亡”，保护破坏磁带不被 ClearSabotage 丢弃。
        /// </summary>
        /// <remarks>
        /// 真正的录像请求（PrepareDeath：清黑 RecordTime、发死亡现场/黑镜头的 S_RECORD_REPLAY）
        /// 不在这里做，而是延后到 <c>Death</c> 的延迟回调确认受害者还活着、即将被陷阱杀死时。
        /// 否则动画期间黑出刀把白砍死（刀杀抢先）时，会多出一盘没有对应陷阱死亡的黑镜头，
        /// 且与刀杀在 400ms 回调里设置的 RecordTime / S_RECORD_REPLAY 撞 key。
        /// </remarks>
        internal static void NoteTriggered()
        {
            _deathSeen = true;
        }

        /// <summary>武装完成：给黑录一段“黑破坏小熊”的磁带（每次安装各记一段）。</summary>
        internal static void OnArmed(ServerGamePlayer black, TrapKind kind)
        {
            if (!ReplayEnabled() || !IsRealClient(black))
            {
                return;
            }

            int key = NextKey(0);
            _sabotage.Add(new SabotageTape(black.PublicInfo.PlayerId, key, kind));
            SendRecord(black, key);
            global::ClueDetail.Core.Log.Info(
                $"DT陷阱回放：已请黑 #{black.PublicInfo.PlayerId} 录制破坏磁带 key={key} kind={kind}（累计 {_sabotage.Count} 段）。");
        }

        /// <summary>死亡触发：给死者录死亡现场，给黑录同时刻镜头；并清掉黑的旧 RecordTime。</summary>
        internal static void PrepareDeath(ServerGamePlayer victim, ServerGamePlayer black)
        {
            // 不管回放开关如何，都清掉黑身上上一次刀杀的 RecordTime，避免尸体被串到旧磁带。
            ClearBlackRecordTime(black);
            _deathSeen = true;

            if (!ReplayEnabled())
            {
                return;
            }

            int baseKey = NextKey(LastSabotageKey);
            var entry = new DeathTape
            {
                VictimPid = victim != null && victim.PublicInfo != null ? victim.PublicInfo.PlayerId : 0,
                BlackPid = black != null && black.PublicInfo != null ? black.PublicInfo.PlayerId : 0,
            };

            if (DTTrapFeature.ReplayVictimTapeValue && IsRealClient(victim))
            {
                entry.VictimKey = NextKey(baseKey);
                SendRecord(victim, entry.VictimKey);
                global::ClueDetail.Core.Log.Info(
                    $"DT陷阱回放：已请死者 #{entry.VictimPid} 录制死亡现场 key={entry.VictimKey}。");
            }

            if (DTTrapFeature.ReplayBlackShotValue && IsRealClient(black))
            {
                entry.BlackKey = NextKey(entry.VictimKey != 0 ? entry.VictimKey : baseKey);
                SendRecord(black, entry.BlackKey);
                global::ClueDetail.Core.Log.Info(
                    $"DT陷阱回放：已请黑 #{entry.BlackPid} 录制同时刻镜头 key={entry.BlackKey}。");
            }

            if (entry.VictimKey != 0 || entry.BlackKey != 0)
            {
                _deaths.Add(entry);
            }
        }

        /// <summary>调查阶段：向对应客户端索取全部破坏磁带 + 死亡现场 + 同时刻黑镜头。</summary>
        internal static void RequestTapes()
        {
            if (_requested || !ReplayEnabled())
            {
                return;
            }

            _requested = true;
            var sab = new List<string>();
            for (int i = 0; i < _sabotage.Count; i++)
            {
                sab.Add($"#{_sabotage[i].Pid}/{_sabotage[i].Key}");
            }

            var deaths = new List<string>();
            for (int i = 0; i < _deaths.Count; i++)
            {
                DeathTape d = _deaths[i];
                if (d.VictimKey != 0)
                {
                    deaths.Add($"V#{d.VictimPid}/{d.VictimKey}");
                }

                if (d.BlackKey != 0)
                {
                    deaths.Add($"B#{d.BlackPid}/{d.BlackKey}");
                }
            }

            global::ClueDetail.Core.Log.Info(
                $"DT陷阱回放：侦探阶段请求磁带 sabotage=[{string.Join(", ", sab)}]（共 {_sabotage.Count} 段），" +
                $"deaths=[{string.Join(", ", deaths)}]（共 {_deaths.Count} 条）。");
            for (int i = 0; i < _sabotage.Count; i++)
            {
                SendRequest(_sabotage[i].Pid, _sabotage[i].Key, "破坏");
            }

            for (int i = 0; i < _deaths.Count; i++)
            {
                DeathTape d = _deaths[i];
                SendRequest(d.VictimPid, d.VictimKey, "死亡现场");
                SendRequest(d.BlackPid, d.BlackKey, "黑镜头");
            }
        }

        /// <summary>这个 RecordTime 是否是某次陷阱致死的死者磁带（用于 OnServerTape 的首帧改写）。</summary>
        internal static bool IsVictimTape(int recordTime)
        {
            if (recordTime == 0)
            {
                return false;
            }

            for (int i = 0; i < _deaths.Count; i++)
            {
                if (_deaths[i].VictimKey == recordTime)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 死者回传的磁带：首帧剪影固定给黑，让受害者本人作为普通 Spawn 出场。
        /// </summary>
        /// <remarks>
        /// 原版 `BeginTape` 只给**首帧**玩家上黑影（0.1.21 Assembly-CSharp.decompiled.cs:32973）。
        /// 首帧 `ApplySpawn`（:33277）、镜头 `ApplyArea`（:33339）、`ApplyRespawn`（:33298）、
        /// `ChangeMyPlayer`（:32592）。这里固定把首帧换成黑：
        /// - 黑本来就在磁带里（`RecordAllType` 记录了所有玩家）：直接复用黑的 Spawn，位置不动，
        ///   首帧就是黑的原版黑影，黑没出刀也不突兀。
        /// - 黑不在磁带里：注入黑的 Spawn（`IsGhost=true` + `State=Hide` 柜子隐藏态，身体和
        ///   名牌都不显示），再 `RespawnShot` 瞬移到 2000 外，镜头用 `AreaShot` 锁到受害者。
        /// 受害者始终补一个普通 `SpawnShot`。这样完全不需要客户端补丁。
        /// 只改死者死亡磁带；捉迷藏磁带不经过本函数。
        /// 运行时机：`GameRoom.Broadcast` 的 Prefix（主线程），此时 `S_TAPE` 已由原版组好。
        /// </remarks>
        internal static bool OnServerTape(S_TAPE pkt)
        {
            if (pkt == null)
            {
                return false;
            }

            DeathTape death = default(DeathTape);
            bool found = false;
            for (int i = 0; i < _deaths.Count; i++)
            {
                if (_deaths[i].VictimKey != 0 && _deaths[i].VictimKey == pkt.RecordTime)
                {
                    death = _deaths[i];
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                return false;
            }

            int victimId = death.VictimPid;
            int blackId = death.BlackPid;

            if (pkt.SnapShots == null || pkt.SnapShots.Count < 2)
            {
                return false;
            }

            SnapShot first = pkt.SnapShots[0];
            if (first == null || first.Type != ESnapShotType.SpawnShot || first.Spawn == null)
            {
                return false;
            }

            // 同一条 S_TAPE 若被重复广播，首帧已经是黑，直接跳过，避免二次改写。
            if (first.Spawn.PlayerId == blackId)
            {
                return true;
            }

            if (blackId <= 0 || blackId == victimId)
            {
                global::ClueDetail.Core.Log.Warn(
                    "DT陷阱回放：没有可用的黑，死者磁带保持原样（可能出现黑影）。");
                return false;
            }

            PublicPlayerInfo victimSpawn = first.Spawn.Clone();
            PublicPlayerInfo existingBlack = FindSpawn(pkt, blackId);
            PublicPlayerInfo standIn;
            bool blackPresent = existingBlack != null;
            if (blackPresent)
            {
                // 黑在场上：复用他的真实 Spawn，首帧直接是黑的原版黑影。
                standIn = existingBlack.Clone();
                standIn.PlayerId = blackId;
                standIn.IsGhost = false;
                standIn.State = EPlayerState.Idle;
            }
            else
            {
                // 黑不在磁带里：注入黑的替身并隐藏，随后瞬移出画面。
                var standInPlayer = Logic.FindPlayer(blackId);
                if (standInPlayer == null || standInPlayer.PublicInfo == null)
                {
                    return false;
                }

                standIn = standInPlayer.PublicInfo.Clone();
                standIn.PlayerId = blackId;
                standIn.IsGhost = true;
                // 只 IsGhost 还不够：Hide 会像躲柜子一样把身体和名牌一起藏掉。
                standIn.State = EPlayerState.Hide;
                if (victimSpawn.Pos != null)
                {
                    standIn.Pos = victimSpawn.Pos.Clone();
                }
            }

            first.Spawn = standIn;
            victimSpawn.IsGhost = false;
            victimSpawn.State = EPlayerState.Idle;

            // 首帧之后先让受害者本人正常出场。
            pkt.SnapShots.Insert(1, new SnapShot
            {
                Type = ESnapShotType.SpawnShot,
                TimeStamp = first.TimeStamp,
                Spawn = victimSpawn,
            });

            int next = 2;
            AreaSnapShot area = FindFirstArea(pkt);
            if (area != null && !DTTrapFeature.FixTapeCameraValue)
            {
                // 旧行为（0.1.21）：把受害者玩家 ID 写进 CameraTargetId 锁镜头。
                // 0.2.0 该字段是设备 ID，写玩家 ID 会查错设备（黑屏），所以 FixTapeCamera=true 时整段跳过。
                AreaSnapShot camera = area.Clone();
                camera.CameraTargetId = victimId;
                pkt.SnapShots.Insert(next++, new SnapShot
                {
                    Type = ESnapShotType.AreaShot,
                    TimeStamp = first.TimeStamp,
                    Area = camera,
                });
            }

            if (!blackPresent && area != null && !DTTrapFeature.FixTapeCameraValue)
            {
                // 同上：只有旧注入路径才有“镜头锁受害者”，才需要把替身瞬移出画面。
                pkt.SnapShots.Insert(next, new SnapShot
                {
                    Type = ESnapShotType.RespawnShot,
                    TimeStamp = first.TimeStamp,
                    Respawn = new RespawnSnapShot
                    {
                        PlayerId = blackId,
                        Pos = new PosInfo
                        {
                            X = standIn.Pos.X + 2000f,
                            Y = standIn.Pos.Y,
                        },
                    },
                });
            }

            global::ClueDetail.Core.Log.Info(
                $"DT陷阱回放：死者磁带 key={pkt.RecordTime} 首帧黑影=#{blackId}（{(blackPresent ? "场上复用" : "注入隐藏")}），受害者 #{victimId} 正常出场。");
            return true;
        }

        private static PublicPlayerInfo FindSpawn(S_TAPE pkt, int playerId)
        {
            for (int i = 0; i < pkt.SnapShots.Count; i++)
            {
                SnapShot s = pkt.SnapShots[i];
                if (s != null && s.Type == ESnapShotType.SpawnShot && s.Spawn != null
                    && s.Spawn.PlayerId == playerId)
                {
                    return s.Spawn;
                }
            }

            return null;
        }

        private static AreaSnapShot FindFirstArea(S_TAPE pkt)
        {
            for (int i = 0; i < pkt.SnapShots.Count; i++)
            {
                SnapShot s = pkt.SnapShots[i];
                if (s != null && s.Type == ESnapShotType.AreaShot && s.Area != null)
                {
                    return s.Area;
                }
            }

            return null;
        }

        // ══════════════════ 内部 ══════════════════

        private static bool ReplayEnabled()
        {
            if (!DTTrapFeature.ReplayTapeValue || DTTrapFeature.ReplayModeOff)
            {
                return false;
            }

            if (HideAndSeekReplayActive())
            {
                if (DTTrapFeature.ReplayModeForce && !_hsForceWarned)
                {
                    _hsForceWarned = true;
                    global::ClueDetail.Core.Log.Warn(
                        "DT陷阱回放：捉迷藏 ReplayFeature 已激活，ForceVanilla 让步，本次不再抢录/索取磁带。");
                }

                return false;
            }

            return true;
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
            // 只在同一录制时刻内做顺序补位：优先使用当前 SurviveTime 作为 key，
            // 被占用时向后找一个空位。这样死者/黑镜头同秒录制时仍是死者先，
            // 但不会把整轮 DTTrap 的 key 单调推到未来，整体播放仍按时间顺序。
            int key = Logic.NowInt;
            if (key < 1)
            {
                key = 1;
            }

            while (UsedKeys.Contains(key) || (avoid != 0 && key <= avoid) || IsVanillaKey(key))
            {
                key++;
            }

            UsedKeys.Add(key);
            return key;
        }

        private static bool IsVanillaKey(int key)
        {
            var room = ServerGameRoom.Instance;
            if (room == null || room.CorpseMetas == null)
            {
                return false;
            }

            foreach (var pair in room.CorpseMetas)
            {
                if (pair.Value != null && pair.Value.RecordTime == key)
                {
                    return true;
                }
            }

            return false;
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
                // Armed 是 HS 自己的唯一真相：!ModeRuntime.Bypass && PlayOnEnd && IsLoaded("EndReplay")。
                // 只读它，避免“HS 已加载但模式没开”时误判成回放激活。
                Type replayFeature = AccessTools.TypeByName("HideAndSeek.Features.Replay.ReplayFeature");
                PropertyInfo armed = replayFeature?.GetProperty(
                    "Armed", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (armed != null && armed.GetValue(null) is bool armedValue)
                {
                    return armedValue;
                }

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
