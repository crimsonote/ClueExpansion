using System.Collections.Generic;
using ClueDetail.Features.Host.ShadowSabotage;
using Protocol;
using ServerAreaManager = Server.Game.AreaManager;
using ServerDeadlyTrickStage = Server.Game.DeadlyTrickStage;
using ServerDevice = Server.Game.Device;
using ServerDeviceManager = Server.Game.DeviceManager;
using ServerFishing = Server.Game.Fishing;
using ServerGamePlayer = Server.Game.Player;
using ServerGameRoom = Server.Game.GameRoom;
using ServerOccult = Server.Game.Occult;
using ServerTimeManager = Server.Game.TimeManager;
using ServerWarp = Server.Game.Warp;

namespace ClueDetail.Features.Host.DTTrap
{
    /// <summary>
    /// 陷阱小熊的生命周期编排：创建、可见性、假主人、读条、武装/解除、图钉、失效。
    /// </summary>
    internal static class Logic
    {
        internal static float Now
        {
            get
            {
                var tm = ServerTimeManager.Instance;
                return tm != null ? tm.SurviveTime : 0f;
            }
        }

        internal static int NowInt => (int)Now;

        internal static bool IsSurvive
        {
            get
            {
                var room = ServerGameRoom.Instance;
                return room != null && room.State == EGameState.Survive;
            }
        }

        // ══════════════════ 设备创建与查找 ══════════════════

        internal static void EnsureDevices()
        {
            var dm = ServerDeviceManager.Instance;
            if (dm == null || dm.Objects == null)
            {
                return;
            }

            for (int i = 0; i < TrapStates.All.Length; i++)
            {
                TrapState state = TrapStates.All[i];
                if (!DTTrapFeature.KindEnabled(state.Kind))
                {
                    RemoveOne(dm, state);
                    continue;
                }

                EnsureOne(dm, state);
            }
        }

        private static void EnsureOne(ServerDeviceManager dm, TrapState state)
        {
            TrapDevice device = FindDevice(dm, state);
            float x = DTTrapFeature.XOf(state.Kind);
            float y = DTTrapFeature.YOf(state.Kind);

            if (device != null)
            {
                var pos = device.DeviceInfo != null ? device.DeviceInfo.Pos : null;
                if (pos != null
                    && global::System.Math.Abs(pos.X - x) < 0.5f
                    && global::System.Math.Abs(pos.Y - y) < 0.5f)
                {
                    return;
                }

                // 坐标热更新：客户端的 S_MODIFY_DEVICE 不更新 Pos，只能移除重建。
                RemoveOne(dm, state);
            }

            try
            {
                device = new TrapDevice(state.Kind, state.BearId, x, y);
                dm.Objects.Add(device);
                global::ClueDetail.Core.Log.Info(
                    $"DT陷阱[{KindName(state.Kind)}] 已生成：#{state.BearId} @({x:F0},{y:F0})。");
            }
            catch (global::System.Exception ex)
            {
                global::ClueDetail.Core.Log.Exception(
                    ex, $"DT陷阱[{KindName(state.Kind)}] 生成异常（坐标 {x:F0},{y:F0}）。");
            }
        }

        private static void RemoveOne(ServerDeviceManager dm, TrapState state)
        {
            TrapDevice device = FindDevice(dm, state);
            if (device == null)
            {
                return;
            }

            try
            {
                Invalidate(state.Kind, "重建设备");
                RemoveSpawnsForKind(state.Kind);
                dm.Objects.Remove(device);
            }
            catch (global::System.Exception ex)
            {
                global::ClueDetail.Core.Log.Exception(
                    ex, $"DT陷阱[{KindName(state.Kind)}] 撤除失败（可忽略）。");
            }
        }

        internal static TrapDevice FindDevice(ServerDeviceManager dm, TrapState state)
        {
            if (dm == null || dm.Objects == null || state == null)
            {
                return null;
            }

            for (int i = 0; i < dm.Objects.Count; i++)
            {
                var d = dm.Objects[i] as TrapDevice;
                if (d != null && d.Kind == state.Kind)
                {
                    return d;
                }
            }

            return null;
        }

        internal static TrapDevice FindDevice(TrapState state)
        {
            return FindDevice(ServerDeviceManager.Instance, state);
        }

        internal static TrapDevice FindBear(TrapKind kind)
        {
            return FindDevice(TrapStates.Of(kind));
        }

        internal static ServerDeadlyTrickStage FindPondStage()
        {
            var dm = ServerDeviceManager.Instance;
            if (dm == null || dm.Objects == null)
            {
                return null;
            }

            for (int i = 0; i < dm.Objects.Count; i++)
            {
                var s = dm.Objects[i] as ServerDeadlyTrickStage;
                if (s != null && s.DeviceData != null && s.DeviceData.SubType == 2)
                {
                    return s;
                }
            }

            return null;
        }

        internal static ServerDeadlyTrickStage FindOccultStage()
        {
            var dm = ServerDeviceManager.Instance;
            if (dm == null || dm.Objects == null)
            {
                return null;
            }

            for (int i = 0; i < dm.Objects.Count; i++)
            {
                var s = dm.Objects[i] as ServerDeadlyTrickStage;
                if (s != null && s.DeviceData != null && s.DeviceData.SubType == 3)
                {
                    return s;
                }
            }

            return null;
        }

        internal static ServerWarp FindWarpScience()
        {
            var dm = ServerDeviceManager.Instance;
            if (dm == null || dm.Objects == null)
            {
                return null;
            }

            for (int i = 0; i < dm.Objects.Count; i++)
            {
                var w = dm.Objects[i] as ServerWarp;
                if (w != null && w.DeviceData != null && w.DeviceData.SubType == 0)
                {
                    return w;
                }
            }

            return null;
        }

        internal static ServerWarp FindWarpMagic()
        {
            var dm = ServerDeviceManager.Instance;
            if (dm == null || dm.Objects == null)
            {
                return null;
            }

            for (int i = 0; i < dm.Objects.Count; i++)
            {
                var w = dm.Objects[i] as ServerWarp;
                if (w != null && w.DeviceData != null && w.DeviceData.SubType == 1)
                {
                    return w;
                }
            }

            return null;
        }

        internal static List<ServerFishing> FindPondFishingDevices()
        {
            var result = new List<ServerFishing>();
            var dm = ServerDeviceManager.Instance;
            var stage = FindPondStage();
            if (dm == null || dm.Objects == null || stage == null)
            {
                return result;
            }

            for (int i = 0; i < dm.Objects.Count; i++)
            {
                var f = dm.Objects[i] as ServerFishing;
                if (f != null && f.RoomID == stage.RoomID)
                {
                    result.Add(f);
                }
            }

            return result;
        }

        internal static List<ServerOccult> FindOccultCandles()
        {
            var result = new List<ServerOccult>();
            var dm = ServerDeviceManager.Instance;
            var stage = FindOccultStage();
            if (dm == null || dm.Objects == null || stage == null)
            {
                return result;
            }

            for (int i = 0; i < dm.Objects.Count; i++)
            {
                var o = dm.Objects[i] as ServerOccult;
                if (o != null && o.DeviceData != null && o.DeviceData.SubType == 2 && o.RoomID == stage.RoomID)
                {
                    result.Add(o);
                }
            }

            return result;
        }

        internal static ServerOccult FindOccultBook()
        {
            var dm = ServerDeviceManager.Instance;
            var stage = FindOccultStage();
            if (dm == null || dm.Objects == null || stage == null)
            {
                return null;
            }

            for (int i = 0; i < dm.Objects.Count; i++)
            {
                var o = dm.Objects[i] as ServerOccult;
                if (o != null && o.DeviceData != null && o.DeviceData.SubType == 0 && o.RoomID == stage.RoomID)
                {
                    return o;
                }
            }

            return null;
        }

        internal static ServerGamePlayer FindPlayer(int pid)
        {
            var room = ServerGameRoom.Instance;
            if (room == null || room.Players == null)
            {
                return null;
            }

            for (int i = 0; i < room.Players.Count; i++)
            {
                var p = room.Players[i];
                if (p != null && p.PublicInfo != null && p.PublicInfo.PlayerId == pid)
                {
                    return p;
                }
            }

            return null;
        }

        internal static ServerGamePlayer FindBlackPlayer()
        {
            var room = ServerGameRoom.Instance;
            if (room == null || room.Players == null)
            {
                return null;
            }

            for (int i = 0; i < room.Players.Count; i++)
            {
                var p = room.Players[i];
                if (p != null && p.PublicInfo != null && p.Color == EPlayerColor.Black)
                {
                    return p;
                }
            }

            return null;
        }

        // ══════════════════ 生命周期 ══════════════════

        internal static void OnStartSurvive()
        {
            TrapStates.ResetAll();
            DTTrapReplay.Clear();
            EnsureDevices();
            ResetBears();
            SyncAll();
        }

        internal static void ResetBears()
        {
            for (int i = 0; i < TrapStates.All.Length; i++)
            {
                TrapDevice d = FindDevice(TrapStates.All[i]);
                if (d == null || d.DeviceInfo == null)
                {
                    continue;
                }

                EnsureTwoSlots(d.DeviceInfo);
                d.DeviceInfo.StateList[0] = 0;
                d.DeviceInfo.StateList[1] = 0;
            }
        }

        internal static void OnLeaveSurvive()
        {
            CleanupAll();
            TrapStates.ResetAll();
        }

        internal static void CleanupAll()
        {
            // 注意：这里不能清 DTTrapReplay 的 key。CleanupAll 会在 Survive→Detective
            // 时调用，磁带 key 还要留给侦探阶段的 RequestTapes 与 S_TAPE 改写。
            // 新一局由 OnStartSurvive 清，功能关闭由 OnDisabled 清。

            for (int i = 0; i < TrapStates.All.Length; i++)
            {
                Invalidate(TrapStates.All[i].Kind, "离开生存阶段");
            }

            RemoveAllPins();

            for (int i = 0; i < TrapStates.All.Length; i++)
            {
                RemoveSpawnsForKind(TrapStates.All[i].Kind);
                RemoveBear(TrapStates.All[i]);
            }

            MissionControl.RestoreWarpMission();
        }

        private static void RemoveBear(TrapState state)
        {
            var dm = ServerDeviceManager.Instance;
            var device = FindDevice(dm, state);
            if (device == null)
            {
                return;
            }

            try
            {
                if (dm.Objects != null)
                {
                    dm.Objects.Remove(device);
                }
            }
            catch (global::System.Exception ex)
            {
                global::ClueDetail.Core.Log.Exception(ex, $"DT陷阱[{KindName(state.Kind)}] 移除设备失败。");
            }
        }

        internal static void ResetRoundState()
        {
            TrapStates.LastArmAt = -9999;
            for (int i = 0; i < TrapStates.All.Length; i++)
            {
                TrapStates.All[i].PendingForceAt = 0;
                TrapStates.All[i].PreArmFishingPid = 0;
                TrapStates.All[i].PreArmFishingDeviceId = 0;
            }
        }

        internal static void SyncAll()
        {
            SyncVisibility();
            RefreshFakes();
            SyncPins();
        }

        // ══════════════════ 每秒维护 ══════════════════

        internal static void Tick()
        {
            var room = ServerGameRoom.Instance;
            if (room == null || room.State != EGameState.Survive)
            {
                return;
            }

            EnsureDevices();
            SyncVisibility();
            RefreshFakes();
            MaintainPreArmFishing();

            var black = FindBlackPlayer();
            if (black == null || !black.IsAlive || black.RemainKill <= 0)
            {
                InvalidateAllArmed("出刀次数不足");
            }

            SyncPins();

            if (TrapStates.Warp.Armed)
            {
                MissionControl.StashWarpMission();
                MissionControl.MaintainWarpActivation();
            }
            else
            {
                MissionControl.RestoreWarpMission();
            }
        }

        private static void MaintainPreArmFishing()
        {
            TrapState state = TrapStates.Pond;
            if (state.PreArmFishingPid == 0)
            {
                return;
            }

            var fishing = FindDeviceById(state.PreArmFishingDeviceId) as ServerFishing;
            if (fishing == null || fishing.FishingPlayer == null
                || fishing.FishingPlayer.PublicInfo == null
                || fishing.FishingPlayer.PublicInfo.PlayerId != state.PreArmFishingPid)
            {
                state.PreArmFishingPid = 0;
                state.PreArmFishingDeviceId = 0;
            }
        }

        private static ServerDevice FindDeviceById(int id)
        {
            var dm = ServerDeviceManager.Instance;
            if (dm == null || dm.Objects == null)
            {
                return null;
            }

            for (int i = 0; i < dm.Objects.Count; i++)
            {
                if (dm.Objects[i] != null && dm.Objects[i].ID == id)
                {
                    return dm.Objects[i];
                }
            }

            return null;
        }

        // ══════════════════ 可见性 / 假主人 ══════════════════

        internal static void SyncVisibility()
        {
            var room = ServerGameRoom.Instance;
            if (room == null || room.Players == null)
            {
                return;
            }

            var viewers = new List<ServerGamePlayer>();
            for (int i = 0; i < room.Players.Count; i++)
            {
                var p = room.Players[i];
                if (p == null || p.PublicInfo == null || p.Session == null)
                {
                    continue;
                }

                if (p.Color == EPlayerColor.Black)
                {
                    viewers.Add(p);
                }
                else if (p.Color == EPlayerColor.Dark && p.IsAlive && !p.IsSpectator && !p.PublicInfo.IsGhost)
                {
                    viewers.Add(p);
                }
            }

            // 收回不该继续看到的 spawn：黑看全部；黑幕只看已武装；其他人一律没有。
            List<int> stalePids = null;
            List<TrapKind> staleKinds = null;
            foreach (var pair in TrapStates.Spawned)
            {
                var p = FindPlayer(pair.Key);
                foreach (TrapKind kind in new List<TrapKind>(pair.Value))
                {
                    TrapState state = TrapStates.Of(kind);
                    if (!DTTrapFeature.KindEnabled(kind) || FindDevice(state) == null || !ShouldSee(p, state))
                    {
                        stalePids = stalePids ?? new List<int>();
                        staleKinds = staleKinds ?? new List<TrapKind>();
                        stalePids.Add(pair.Key);
                        staleKinds.Add(kind);
                    }
                }
            }

            if (stalePids != null)
            {
                for (int i = 0; i < stalePids.Count; i++)
                {
                    var p = FindPlayer(stalePids[i]);
                    SendRemove(p, staleKinds[i]);
                    TrapStates.UnmarkSpawned(stalePids[i], staleKinds[i]);
                }
            }

            for (int i = 0; i < viewers.Count; i++)
            {
                var p = viewers[i];
                int pid = p.PublicInfo.PlayerId;

                for (int j = 0; j < TrapStates.All.Length; j++)
                {
                    TrapState state = TrapStates.All[j];
                    if (!DTTrapFeature.KindEnabled(state.Kind) || !ShouldSee(p, state))
                    {
                        continue;
                    }

                    TrapDevice device = FindDevice(state);
                    if (device == null)
                    {
                        continue;
                    }

                    if (!TrapStates.HasSpawned(pid, state.Kind))
                    {
                        SendSpawn(p, device, state);
                        TrapStates.MarkSpawned(pid, state.Kind);
                    }
                }
            }
        }

        private static bool ShouldSee(ServerGamePlayer p, TrapState state)
        {
            if (p == null || p.PublicInfo == null || p.Session == null || state == null)
            {
                return false;
            }

            if (p.Color == EPlayerColor.Black)
            {
                return true;
            }

            if (p.Color == EPlayerColor.Dark)
            {
                return state.Armed && p.IsAlive && !p.IsSpectator && !p.PublicInfo.IsGhost;
            }

            return false;
        }

        private static void SendSpawn(ServerGamePlayer player, TrapDevice device, TrapState state)
        {
            if (player == null || player.Session == null || device == null)
            {
                return;
            }

            try
            {
                DeviceInfo info = device.DeviceInfo.Clone();
                EnsureTwoSlots(info);
                info.StateList[0] = state.Armed ? 2 : 0;
                info.StateList[1] = 0;
                player.Session.Send(new S_SPAWN_DEVICE { Device = info });
            }
            catch (global::System.Exception ex)
            {
                global::ClueDetail.Core.Log.Warn($"DT陷阱：发送小熊 spawn 失败（{ex.Message}）。");
            }
        }

        private static void SendRemove(ServerGamePlayer player, TrapKind kind)
        {
            if (player == null || player.Session == null)
            {
                return;
            }

            try
            {
                player.Session.Send(new S_REMOVE_DEVICE { DeviceId = IdOf(kind) });
            }
            catch (global::System.Exception ex)
            {
                global::ClueDetail.Core.Log.Warn($"DT陷阱：发送小熊 remove 失败（{ex.Message}）。");
            }
        }

        private static void RemoveSpawnsForKind(TrapKind kind)
        {
            var list = new List<int>();
            foreach (var pair in TrapStates.Spawned)
            {
                if (pair.Value.Contains(kind))
                {
                    list.Add(pair.Key);
                }
            }

            for (int i = 0; i < list.Count; i++)
            {
                int pid = list[i];
                var p = FindPlayer(pid);
                SendRemove(p, kind);
                TrapStates.UnmarkSpawned(pid, kind);
            }
        }

        internal static void RefreshFakes()
        {
            var room = ServerGameRoom.Instance;
            if (room == null || room.Players == null)
            {
                return;
            }

            float now = Now;

            for (int i = 0; i < TrapStates.All.Length; i++)
            {
                TrapState state = TrapStates.All[i];
                TrapDevice device = FindDevice(state);
                if (device == null)
                {
                    state.Faked.Clear();
                    state.LastResend.Clear();
                    continue;
                }

                // 藏尸后停止分配主人：已伪装的人立刻收回，且不再进入下面的距离判定。
                if (HasHiddenCorpse(state.Kind))
                {
                    DropFakes(state, device);
                    continue;
                }

                // 收回不该继续伪装的人
                List<int> drop = null;
                foreach (int pid in state.Faked)
                {
                    var p = FindPlayer(pid);
                    if (p == null || !IsAliveBlack(p) || !TrapStates.HasSpawned(pid, state.Kind))
                    {
                        drop = drop ?? new List<int>();
                        drop.Add(pid);
                    }
                }

                if (drop != null)
                {
                    for (int j = 0; j < drop.Count; j++)
                    {
                        int pid = drop[j];
                        var p = FindPlayer(pid);
                        SendOwnerSlot(device, p, 0);
                        state.Faked.Remove(pid);
                        state.LastResend.Remove(pid);
                    }
                }

                var players = room.Players;
                for (int j = 0; j < players.Count; j++)
                {
                    var p = players[j];
                    if (!IsAliveBlack(p) || !TrapStates.HasSpawned(p.PublicInfo.PlayerId, state.Kind))
                    {
                        continue;
                    }

                    int pid = p.PublicInfo.PlayerId;
                    bool faked = state.Faked.Contains(pid);
                    float limit = faked ? DTTrapFeature.ExitRadiusSq : DTTrapFeature.EnterRadiusSq;

                    if (DistSq(p, device) <= limit)
                    {
                        float last;
                        state.LastResend.TryGetValue(pid, out last);
                        if (!faked || now - last >= DTTrapFeature.ResendSeconds || now < last)
                        {
                            SendOwnerSlot(device, p, pid);
                            state.Faked.Add(pid);
                            state.LastResend[pid] = now;
                        }
                    }
                    else if (faked)
                    {
                        SendOwnerSlot(device, p, 0);
                        state.Faked.Remove(pid);
                        state.LastResend.Remove(pid);
                    }
                }
            }
        }

        private static void DropFakes(TrapState state, TrapDevice device)
        {
            if (state == null)
            {
                return;
            }

            if (state.Faked.Count > 0)
            {
                foreach (int pid in new List<int>(state.Faked))
                {
                    var p = FindPlayer(pid);
                    SendOwnerSlot(device, p, 0);
                }
            }

            state.Faked.Clear();
            state.LastResend.Clear();
        }

        private static void SendOwnerSlot(TrapDevice device, ServerGamePlayer player, int owner)
        {
            if (device == null || player == null || player.Session == null)
            {
                return;
            }

            try
            {
                DeviceInfo info = device.DeviceInfo.Clone();
                EnsureTwoSlots(info);
                info.StateList[1] = owner;
                player.Session.Send(new S_MODIFY_DEVICE { Info = info });
            }
            catch (global::System.Exception ex)
            {
                global::ClueDetail.Core.Log.Warn($"DT陷阱：伪装主人下发失败（{ex.Message}）。");
            }
        }

        private static bool IsAliveBlack(ServerGamePlayer p)
        {
            return p != null
                   && p.PublicInfo != null
                   && p.Session != null
                   && p.Color == EPlayerColor.Black
                   && p.IsAlive
                   && !p.IsSpectator
                   && !p.PublicInfo.IsGhost
                   && p.State != EPlayerState.Hide
                   && p.State != EPlayerState.Sit;
        }

        internal static float DistSq(ServerGamePlayer p, TrapDevice device)
        {
            if (p == null || p.PublicInfo == null || p.PublicInfo.Pos == null
                || device == null || device.DeviceInfo == null || device.DeviceInfo.Pos == null)
            {
                return float.MaxValue;
            }

            float dx = p.PublicInfo.Pos.X - device.DeviceInfo.Pos.X;
            float dy = p.PublicInfo.Pos.Y - device.DeviceInfo.Pos.Y;
            return dx * dx + dy * dy;
        }

        // ══════════════════ 图钉 ══════════════════

        internal static void SyncPins()
        {
            if (!DTTrapFeature.MarkMapValue)
            {
                RemoveAllPins();
                return;
            }

            var room = ServerGameRoom.Instance;
            if (room == null || room.Players == null || room.State != EGameState.Survive)
            {
                RemoveAllPins();
                return;
            }

            for (int i = 0; i < room.Players.Count; i++)
            {
                var p = room.Players[i];
                if (p == null || p.PublicInfo == null || p.Session == null || p.Color != EPlayerColor.Black)
                {
                    continue;
                }

                bool alive = p.IsAlive && !p.IsSpectator && !p.PublicInfo.IsGhost;
                int pid = p.PublicInfo.PlayerId;
                for (int j = 0; j < TrapStates.All.Length; j++)
                {
                    TrapState state = TrapStates.All[j];
                    bool want = alive && CanPin(state);
                    bool has = HasPin(pid, state.Kind);
                    if (want == has)
                    {
                        continue;
                    }

                    TrapDevice device = FindDevice(state);
                    if (want && device != null)
                    {
                        SendPin(p, device, true);
                        MarkPin(pid, state.Kind);
                    }
                    else
                    {
                        SendPin(p, device, false);
                        UnmarkPin(pid, state.Kind);
                    }
                }
            }

            // 已离场 / 不再是黑的人：清掉记录（会话没了，不需要发包）
            List<int> stale = null;
            foreach (var pair in TrapStates.Pins)
            {
                var p = FindPlayer(pair.Key);
                if (p == null || p.Session == null || p.Color != EPlayerColor.Black)
                {
                    stale = stale ?? new List<int>();
                    stale.Add(pair.Key);
                }
            }

            if (stale != null)
            {
                for (int i = 0; i < stale.Count; i++)
                {
                    TrapStates.Pins.Remove(stale[i]);
                }
            }
        }

        private static bool CanPin(TrapState state)
        {
            if (state == null || state.Armed || !DTTrapFeature.KindEnabled(state.Kind))
            {
                return false;
            }

            if (FindDevice(state) == null)
            {
                return false;
            }

            if (HasHiddenCorpse(state.Kind))
            {
                return false;
            }

            var black = FindBlackPlayer();
            if (black == null || !black.IsAlive || black.RemainKill <= 0)
            {
                return false;
            }

            return NowInt >= TrapStates.LastArmAt + DTTrapFeature.ArmCooldownValue;
        }

        private static void SendPin(ServerGamePlayer player, TrapDevice device, bool add)
        {
            if (player == null || player.Session == null || device == null)
            {
                return;
            }

            try
            {
                player.Session.Send(new S_SABOTAGE_MISSION
                {
                    MissionType = ESchoolMission.ScFusebox,
                    DeviceId = device.ID,
                    Pos = device.DeviceInfo.Pos.Clone(),
                    IsAdd = add,
                });
            }
            catch (global::System.Exception ex)
            {
                global::ClueDetail.Core.Log.Warn($"DT陷阱：发送图钉失败（{ex.Message}）。");
            }
        }

        private static bool HasPin(int pid, TrapKind kind)
        {
            HashSet<TrapKind> set;
            return TrapStates.Pins.TryGetValue(pid, out set) && set.Contains(kind);
        }

        private static void MarkPin(int pid, TrapKind kind)
        {
            HashSet<TrapKind> set;
            if (!TrapStates.Pins.TryGetValue(pid, out set))
            {
                set = new HashSet<TrapKind>();
                TrapStates.Pins[pid] = set;
            }

            set.Add(kind);
        }

        private static void UnmarkPin(int pid, TrapKind kind)
        {
            HashSet<TrapKind> set;
            if (TrapStates.Pins.TryGetValue(pid, out set))
            {
                set.Remove(kind);
                if (set.Count == 0)
                {
                    TrapStates.Pins.Remove(pid);
                }
            }
        }

        internal static void RemoveAllPins()
        {
            if (TrapStates.Pins.Count == 0)
            {
                return;
            }

            foreach (var pair in TrapStates.Pins)
            {
                var p = FindPlayer(pair.Key);
                if (p == null || p.Session == null)
                {
                    continue;
                }

                foreach (TrapKind kind in new List<TrapKind>(pair.Value))
                {
                    TrapDevice device = FindDevice(TrapStates.Of(kind));
                    SendPin(p, device, false);
                }
            }

            TrapStates.Pins.Clear();
        }

        // ══════════════════ 交互 / 读条 ══════════════════

        internal static void OnInteract(TrapDevice device, ServerGamePlayer player)
        {
            if (device == null || player == null || player.PublicInfo == null)
            {
                return;
            }

            var room = ServerGameRoom.Instance;
            if (room == null || room.State != EGameState.Survive)
            {
                return;
            }

            TrapState state = TrapStates.Of(device.Kind);
            if (state == null || !DTTrapFeature.KindEnabled(state.Kind))
            {
                return;
            }

            // 该点已经有藏尸：小熊只能看，不能开始破坏/解除，也不能重新挂主人。
            if (HasHiddenCorpse(state.Kind))
            {
                return;
            }

            // 小熊只对黑生效；即使有人伪造 C_INTERACT_SUMMON，也不能解除/推进。
            // 解除用离开半径（滞回带内仍可解除）；开始读条由 CanArm 用进入半径收紧。
            if (!IsAliveBlack(player) || DistSq(player, device) > DTTrapFeature.ExitRadiusSq)
            {
                return;
            }

            if (state.Armed)
            {
                float remain = state.ArmedAt + DTTrapFeature.DisarmCooldownValue - Now;
                if (remain > 0f)
                {
                    global::ClueDetail.Core.Log.Info(
                        $"DT陷阱[{KindName(state.Kind)}] 解除保护中，剩余 {remain:F1} 秒。");
                    return;
                }

                TryStartDisarm(device, state, player);
                return;
            }

            TryStartBreak(device, state, player);
        }

        private static void TryStartBreak(TrapDevice device, TrapState state, ServerGamePlayer player)
        {
            if (!CanArm(device, state, player))
            {
                return;
            }

            int pid = player.PublicInfo.PlayerId;
            if (state.SessionPid != 0)
            {
                return;
            }

            int bar = ToBar(state.BaseProgress);
            if (!BreakBar.Begin(player, DTTrapFeature.BarItemId, bar))
            {
                global::ClueDetail.Core.Log.Warn($"DT陷阱[{KindName(state.Kind)}] #{pid} 进度条挂载失败。");
                return;
            }

            state.SessionPid = pid;
            state.SessionStartAt = Now;
            state.SessionMode = TrapSessionMode.Break;
            state.LastBar = bar;
            ScheduleBar(device, state, pid);

            global::ClueDetail.Core.Log.Info(
                $"DT陷阱[{KindName(state.Kind)}] #{pid} 开始破坏（已有进度 {state.BaseProgress * 100f:F0}%）。");
        }

        private static void TryStartDisarm(TrapDevice device, TrapState state, ServerGamePlayer player)
        {
            if (!CanDisarm(device, state, player))
            {
                return;
            }

            int pid = player.PublicInfo.PlayerId;
            if (state.SessionPid != 0)
            {
                return;
            }

            int bar = ToBar(state.BaseProgress);
            if (!BreakBar.Begin(player, DTTrapFeature.BarItemId, bar))
            {
                global::ClueDetail.Core.Log.Warn($"DT陷阱[{KindName(state.Kind)}] #{pid} 解除进度条挂载失败。");
                return;
            }

            state.SessionPid = pid;
            state.SessionStartAt = Now;
            state.SessionMode = TrapSessionMode.Disarm;
            state.LastBar = bar;
            ScheduleBar(device, state, pid);

            global::ClueDetail.Core.Log.Info(
                $"DT陷阱[{KindName(state.Kind)}] #{pid} 开始解除（已有进度 {state.BaseProgress * 100f:F0}%）。");
        }

        private static bool CanDisarm(TrapDevice device, TrapState state, ServerGamePlayer player)
        {
            if (device == null || state == null || player == null || player.PublicInfo == null)
            {
                return false;
            }

            if (!IsAliveBlack(player) || !state.Armed)
            {
                return false;
            }

            if (DistSq(player, device) > DTTrapFeature.EnterRadiusSq)
            {
                return false;
            }

            if (HasHiddenCorpse(state.Kind) || state.SessionPid != 0)
            {
                return false;
            }

            return Now >= state.ArmedAt + DTTrapFeature.DisarmCooldownValue;
        }

        private static bool CanArm(TrapDevice device, TrapState state, ServerGamePlayer player)
        {
            if (device == null || state == null || player == null || player.PublicInfo == null)
            {
                return false;
            }

            if (!IsAliveBlack(player))
            {
                return false;
            }

            if (DistSq(player, device) > DTTrapFeature.EnterRadiusSq)
            {
                return false;
            }

            if (HasHiddenCorpse(state.Kind))
            {
                return false;
            }

            if (state.Armed || state.SessionPid != 0)
            {
                return false;
            }

            var black = FindBlackPlayer();
            if (black == null || black.RemainKill <= 0)
            {
                return false;
            }

            if (NowInt < TrapStates.LastArmAt + DTTrapFeature.ArmCooldownValue)
            {
                return false;
            }

            return true;
        }

        private static void ScheduleBar(TrapDevice device, TrapState state, int pid)
        {
            var room = ServerGameRoom.Instance;
            if (room == null)
            {
                return;
            }

            room.PushAfter(DTTrapFeature.BarStepMs, delegate
            {
                if (state.SessionPid != pid)
                {
                    return;
                }

                var r = ServerGameRoom.Instance;
                var p = r != null ? FindPlayer(pid) : null;
                if (r == null || r.State != EGameState.Survive || p == null || !CanOperate(p, device, state))
                {
                    AbortSession(state, pid);
                    return;
                }

                float progress = ProgressOf(state, pid);
                if (progress >= 1f)
                {
                    if (state.SessionMode == TrapSessionMode.Disarm)
                    {
                        FinishDisarm(state, p);
                    }
                    else
                    {
                        FinishArm(device, state, p);
                    }

                    return;
                }

                int bar = ToBar(progress);
                if (bar != state.LastBar)
                {
                    BreakBar.Set(pid, bar);
                    state.LastBar = bar;
                }

                ScheduleBar(device, state, pid);
            });
        }

        private static bool CanOperate(ServerGamePlayer p, TrapDevice device, TrapState state)
        {
            if (!IsAliveBlack(p) || state.SessionPid != p.PublicInfo.PlayerId)
            {
                return false;
            }

            if (state.SessionMode == TrapSessionMode.Break && state.Armed)
            {
                return false;
            }

            if (state.SessionMode == TrapSessionMode.Disarm && !state.Armed)
            {
                return false;
            }

            if (HasHiddenCorpse(state.Kind))
            {
                return false;
            }

            return DistSq(p, device) <= DTTrapFeature.ExitRadiusSq;
        }

        private static float ProgressOf(TrapState state, int pid)
        {
            if (state.SessionPid != pid)
            {
                return state.BaseProgress;
            }

            float elapsed = Now - state.SessionStartAt;
            if (elapsed < 0f || Now < state.SessionStartAt)
            {
                return state.BaseProgress;
            }

            float seconds = state.SessionMode == TrapSessionMode.Disarm
                ? DTTrapFeature.DisarmSecondsValue
                : DTTrapFeature.BreakSecondsValue;
            float progress = state.BaseProgress + elapsed / seconds;
            return progress > 1f ? 1f : progress;
        }

        private static int ToBar(float progress)
        {
            if (progress <= 0f)
            {
                return 0;
            }

            int bar = (int)(progress * DTTrapFeature.BarMax);
            if (bar < 0)
            {
                return 0;
            }

            return bar > DTTrapFeature.BarMax ? DTTrapFeature.BarMax : bar;
        }

        private static void AbortSession(TrapState state, int pid)
        {
            if (state == null || pid == 0 || state.SessionPid != pid)
            {
                return;
            }

            float progress = ProgressOf(state, pid);
            if (progress > state.BaseProgress)
            {
                state.BaseProgress = progress < 1f ? progress : 1f;
            }

            state.SessionPid = 0;
            state.SessionStartAt = 0f;
            state.SessionMode = TrapSessionMode.None;
            state.LastBar = -1;
            BreakBar.End(pid);
        }

        private static void AbortSession(TrapState state)
        {
            if (state == null || state.SessionPid == 0)
            {
                return;
            }

            AbortSession(state, state.SessionPid);
        }

        private static void FinishDisarm(TrapState state, ServerGamePlayer player)
        {
            int pid = player != null && player.PublicInfo != null ? player.PublicInfo.PlayerId : 0;
            if (pid != 0)
            {
                AbortSession(state, pid);
            }

            state.BaseProgress = 0f;
            state.SessionMode = TrapSessionMode.None;
            state.ArmedAt = 0f;

            global::ClueDetail.Core.Log.Info(
                $"DT陷阱[{KindName(state.Kind)}] #{pid} 解除完成。");
            Invalidate(state.Kind, "黑解除");
        }

        private static void FinishArm(TrapDevice device, TrapState state, ServerGamePlayer player)
        {
            int pid = player != null && player.PublicInfo != null ? player.PublicInfo.PlayerId : 0;
            if (pid != 0)
            {
                AbortSession(state, pid);
            }
            else
            {
                state.SessionPid = 0;
                state.SessionStartAt = 0f;
                state.LastBar = -1;
            }

            state.BaseProgress = 0f;
            state.Armed = true;
            state.Broken = true;
            state.SessionMode = TrapSessionMode.None;
            state.ArmedAt = Now;
            // 武装完成即开始 10 秒强制计时：即使对应任务一次都没完成，10 秒后的
            // 下一次队列分配也会被强行提到同类型任务。未死亡完成会在此基础上续期。
            state.PendingForceAt = state.Kind == TrapKind.Warp ? 0 : NowInt + 10;
            SetSlot0(device, 2);
            TrapStates.LastArmAt = NowInt;

            if (state.Kind == TrapKind.Pond)
            {
                CapturePreArmFishing(state);
            }

            ClueWriter.RecordSabotage(state.Kind);
            DTTrapReplay.OnArmed(player ?? FindBlackPlayer());

            if (state.Kind == TrapKind.Warp)
            {
                MissionControl.StashWarpMission();
                MissionControl.MaintainWarpActivation();
            }

            SyncVisibility();
            SyncPins();

            global::ClueDetail.Core.Log.Info(
                $"DT陷阱[{KindName(state.Kind)}] #{pid} 破坏完成（全局冷却 {DTTrapFeature.ArmCooldownValue} 秒）。");
        }

        private static void CapturePreArmFishing(TrapState state)
        {
            var list = FindPondFishingDevices();
            for (int i = 0; i < list.Count; i++)
            {
                var f = list[i];
                if (f.FishingPlayer != null && f.FishingPlayer.PublicInfo != null)
                {
                    state.PreArmFishingPid = f.FishingPlayer.PublicInfo.PlayerId;
                    state.PreArmFishingDeviceId = f.ID;
                    return;
                }
            }
        }

        // ══════════════════ 触发判定 ══════════════════

        internal enum TriggerResult
        {
            Kept = 0,
            Invalidated = 1,
            Death = 2,
        }

        internal static TriggerResult OnPondCompletion(ServerFishing fishing, ServerGamePlayer player)
        {
            TrapState state = TrapStates.Pond;
            if (!state.Armed)
            {
                return TriggerResult.Kept;
            }

            if (!IsPondFishing(fishing))
            {
                return TriggerResult.Kept;
            }

            if (state.PreArmFishingPid != 0 && player != null && player.PublicInfo != null
                && state.PreArmFishingPid == player.PublicInfo.PlayerId
                && state.PreArmFishingDeviceId == fishing.ID)
            {
                // 武装前已经开始的操作：功能完全不介入。
                state.PreArmFishingPid = 0;
                state.PreArmFishingDeviceId = 0;
                return TriggerResult.Kept;
            }

            var result = TryTrigger(TrapKind.Pond, player, FindPondStage(), null);
            if (result == TriggerResult.Kept)
            {
                state.PendingForceAt = NowInt + 10;
            }

            return result;
        }

        internal static TriggerResult OnOccultCompletion(ServerOccult candle, ServerGamePlayer player)
        {
            TrapState state = TrapStates.Occult;
            if (!state.Armed || !IsOccultCandle(candle))
            {
                return TriggerResult.Kept;
            }

            var result = TryTrigger(TrapKind.Occult, player, FindOccultStage(), null);
            if (result == TriggerResult.Kept)
            {
                state.PendingForceAt = NowInt + 10;
            }

            return result;
        }

        internal static bool OnWarpTeleport(ServerWarp warp, ServerGamePlayer player)
        {
            TrapState state = TrapStates.Warp;
            if (!state.Armed || !IsWarpTeleportBranch(warp))
            {
                return true;
            }

            var result = TryTrigger(TrapKind.Warp, player, warp, warp);
            if (result == TriggerResult.Death)
            {
                ClueWriter.RecordTeleport(warp, player);
                return false;
            }

            return true;
        }

        internal static TriggerResult TryTrigger(TrapKind kind, ServerGamePlayer victim, ServerDevice device, ServerWarp warp)
        {
            TrapState state = TrapStates.Of(kind);
            if (state == null || !state.Armed)
            {
                return TriggerResult.Kept;
            }

            if (HasHiddenCorpse(kind))
            {
                Invalidate(kind, "藏尸");
                return TriggerResult.Invalidated;
            }

            if (victim == null || victim.PublicInfo == null)
            {
                return TriggerResult.Kept;
            }

            if (!victim.IsAlive || victim.IsSpectator || victim.PublicInfo.IsGhost)
            {
                return TriggerResult.Kept;
            }

            if (victim.Color == EPlayerColor.Black)
            {
                switch (DTTrapFeature.BlackBehavior)
                {
                    case BlackBehaviorKind.Cancel:
                        Invalidate(kind, "黑取消");
                        return TriggerResult.Invalidated;
                    default:
                        // Keep / Block：不死亡、不扣刀；Block 的操作拦截在“开始”处，这里不额外处理。
                        return TriggerResult.Kept;
                }
            }

            if (victim.Color != EPlayerColor.White && victim.Color != EPlayerColor.Dark)
            {
                return TriggerResult.Kept;
            }

            if (IsLunaShielded(victim))
            {
                return TriggerResult.Kept;
            }

            var black = FindBlackPlayer();
            if (black == null || !black.IsAlive || black.RemainKill <= 0)
            {
                Invalidate(kind, "出刀次数不足");
                return TriggerResult.Invalidated;
            }

            // 消费陷阱（破坏线索保留），再安排死亡。
            state.Armed = false;
            state.Broken = false;
            state.PendingForceAt = 0;
            state.PreArmFishingPid = 0;
            state.PreArmFishingDeviceId = 0;
            TrapDevice bear = FindDevice(state);
            if (bear != null)
            {
                SetSlot0(bear, 0);
            }

            SyncPins();

            if (kind == TrapKind.Warp)
            {
                MissionControl.RestoreWarpMission();
            }

            SyncVisibility();
            DTTrapReplay.PrepareDeath(victim, black);
            Death.Trigger(kind, victim, device, warp, black);
            return TriggerResult.Death;
        }

        internal static bool HasHiddenCorpse(TrapKind kind)
        {
            switch (kind)
            {
                case TrapKind.Pond:
                    var pond = FindPondStage();
                    return pond != null && pond.HasHiddenCorpse;
                case TrapKind.Occult:
                    var occult = FindOccultStage();
                    return occult != null && occult.HasHiddenCorpse;
                default:
                    var science = FindWarpScience();
                    return science != null && science.HasCorpse;
            }
        }

        internal static bool IsLunaShielded(ServerGamePlayer p)
        {
            if (p == null)
            {
                return false;
            }

            if (p.Data != null && p.Data.Type == ECharacterType.Luna)
            {
                return true;
            }

            return p.SkillComponent != null
                   && p.SkillComponent.Data != null
                   && p.SkillComponent.Data.Type == ESkillType.Catastrophe;
        }

        internal static void Invalidate(TrapKind kind, string reason)
        {
            TrapState state = TrapStates.Of(kind);
            if (state == null)
            {
                return;
            }

            AbortSession(state);

            bool wasArmed = state.Armed;
            state.Armed = false;
            state.Broken = false;
            state.BaseProgress = 0f;
            state.LastBar = -1;
            state.PendingForceAt = 0;
            state.PreArmFishingPid = 0;
            state.PreArmFishingDeviceId = 0;

            // 先清掉假主人记录，SetSlot0 才会把 StateList[1] 真正下发为 0。
            state.Faked.Clear();
            state.LastResend.Clear();

            TrapDevice device = FindDevice(state);
            if (device != null)
            {
                SetSlot0(device, 0);
            }

            if (kind == TrapKind.Warp)
            {
                MissionControl.RestoreWarpMission();
            }

            if (wasArmed)
            {
                DTTrapReplay.ClearSabotage();
            }

            SyncVisibility();
            SyncPins();

            if (wasArmed)
            {
                global::ClueDetail.Core.Log.Info($"DT陷阱[{KindName(kind)}] 已失效：{reason}（破坏线索保留）。");
            }
            else
            {
                global::ClueDetail.Core.Log.Info($"DT陷阱[{KindName(kind)}] 清理：{reason}。");
            }
        }

        internal static void InvalidateAllArmed(string reason)
        {
            for (int i = 0; i < TrapStates.All.Length; i++)
            {
                TrapState s = TrapStates.All[i];
                if (s.Armed || s.SessionPid != 0)
                {
                    Invalidate(s.Kind, reason);
                }
            }
        }

        internal static void OnHiddenCorpse(ServerDevice device)
        {
            if (device == null)
            {
                return;
            }

            TrapKind kind;
            if (!TryKindOfHideDevice(device, out kind))
            {
                return;
            }

            Invalidate(kind, "藏尸");
        }

        private static bool TryKindOfHideDevice(ServerDevice device, out TrapKind kind)
        {
            kind = TrapKind.Pond;

            var stage = device as ServerDeadlyTrickStage;
            if (stage != null && stage.DeviceData != null)
            {
                if (stage.DeviceData.SubType == 2)
                {
                    kind = TrapKind.Pond;
                    return true;
                }

                if (stage.DeviceData.SubType == 3)
                {
                    kind = TrapKind.Occult;
                    return true;
                }
            }

            var warp = device as ServerWarp;
            if (warp != null && warp.DeviceData != null && warp.DeviceData.SubType == 0)
            {
                kind = TrapKind.Warp;
                return true;
            }

            return false;
        }

        internal static void OnTrapKilled(TrapKind kind)
        {
            var black = FindBlackPlayer();
            int before = black != null ? black.RemainKill : -1;

            // 用原版自己的消耗入口：除了 RemainKill--，还会正确处理 CanAttack / 武器冷却。
            // 不能只改 RemainKill：5 人局初始 1 刀时，部分路径会留下“刀数 1、仍可出刀”的不一致。
            if (black != null)
            {
                black.ConsumeKillAndRearm();
            }

            int after = black != null ? black.RemainKill : -1;
            global::ClueDetail.Core.Log.Info(
                $"DT陷阱：消耗出刀 kind={KindName(kind)} black=#{(black != null ? black.PublicInfo.PlayerId : 0)} {before}->{after}。");

            SyncPins();

            if (black == null || black.RemainKill <= 0)
            {
                InvalidateAllArmed("出刀次数不足");
            }
        }

        private static void EnsureTwoSlots(DeviceInfo info)
        {
            if (info.StateList == null)
            {
                return;
            }

            if (info.StateList.Count == 2)
            {
                return;
            }

            info.StateList.Clear();
            info.StateList.Add(0);
            info.StateList.Add(0);
        }

        internal static void SetSlot0(TrapDevice device, int value)
        {
            if (device == null || device.DeviceInfo == null)
            {
                return;
            }

            EnsureTwoSlots(device.DeviceInfo);
            device.DeviceInfo.StateList[0] = value;

            var room = ServerGameRoom.Instance;
            if (room == null || room.Players == null)
            {
                return;
            }

            for (int i = 0; i < room.Players.Count; i++)
            {
                var p = room.Players[i];
                if (p == null || p.PublicInfo == null || p.Session == null || p.Color != EPlayerColor.Black)
                {
                    continue;
                }

                int ppid = p.PublicInfo.PlayerId;
                if (!TrapStates.HasSpawned(ppid, device.Kind))
                {
                    continue;
                }

                try
                {
                    DeviceInfo info = device.DeviceInfo.Clone();
                    EnsureTwoSlots(info);
                    info.StateList[1] = TrapStates.Of(device.Kind).Faked.Contains(ppid) ? ppid : 0;
                    p.Session.Send(new S_MODIFY_DEVICE { Info = info });
                }
                catch (global::System.Exception ex)
                {
                    global::ClueDetail.Core.Log.Warn($"DT陷阱：状态下发失败（{ex.Message}）。");
                }
            }
        }

        // ══════════════════ 触发条件判定 ══════════════════

        internal static bool IsPondFishing(ServerFishing fishing)
        {
            var stage = FindPondStage();
            return fishing != null && stage != null && fishing.RoomID == stage.RoomID;
        }

        internal static bool IsOccultCandle(ServerOccult candle)
        {
            var stage = FindOccultStage();
            return candle != null && stage != null && candle.DeviceData != null
                   && candle.DeviceData.SubType == 2 && candle.RoomID == stage.RoomID;
        }

        internal static bool IsWarpTeleportBranch(ServerWarp warp)
        {
            if (warp == null || warp.DeviceData == null || warp.DeviceInfo == null)
            {
                return false;
            }

            var list = warp.DeviceInfo.StateList;
            if (warp.DeviceData.SubType == 0)
            {
                return list.Count > 1 && list[1] == 1;
            }

            if (warp.DeviceData.SubType == 1)
            {
                return list.Count > 0 && list[0] != 0;
            }

            return false;
        }

        internal static bool NoNonBlackInComputerRoom()
        {
            var science = FindWarpScience();
            if (science == null || science.DeviceInfo == null || science.DeviceInfo.Pos == null)
            {
                return false;
            }

            var area = ServerAreaManager.Instance.GetArea(science.DeviceInfo.Pos);
            if (area == null || area.Players == null)
            {
                return false;
            }

            foreach (var p in area.Players)
            {
                if (p == null || !p.IsAlive || p.IsSpectator)
                {
                    continue;
                }

                if (p.Color != EPlayerColor.Black && p.Color != EPlayerColor.Dark)
                {
                    return false;
                }
            }

            return true;
        }

        internal static int IdOf(TrapKind kind)
        {
            switch (kind)
            {
                case TrapKind.Pond:
                    return DTTrapFeature.PondBearId;
                case TrapKind.Occult:
                    return DTTrapFeature.OccultBearId;
                default:
                    return DTTrapFeature.WarpBearId;
            }
        }

        internal static string KindName(TrapKind kind)
        {
            switch (kind)
            {
                case TrapKind.Pond:
                    return "水池";
                case TrapKind.Occult:
                    return "法阵";
                default:
                    return "黑洞";
            }
        }

        // ══════════════════ 任务链 ══════════════════

        internal static void OnMissionStarted(global::Data.MissionData data)
        {
            if (data == null)
            {
                return;
            }

            if (data.Type == 40 && TrapStates.Pond.Armed && TrapStates.Pond.PendingForceAt > 0
                && NowInt >= TrapStates.Pond.PendingForceAt)
            {
                TrapStates.Pond.PendingForceAt = 0;
                global::ClueDetail.Core.Log.Info("DT陷阱：水池任务已按强制优先级启动。");
            }
            else if (data.Type == 4 && TrapStates.Occult.Armed && TrapStates.Occult.PendingForceAt > 0
                     && NowInt >= TrapStates.Occult.PendingForceAt)
            {
                TrapStates.Occult.PendingForceAt = 0;
                global::ClueDetail.Core.Log.Info("DT陷阱：法阵任务已按强制优先级启动。");
            }
        }
    }
}
