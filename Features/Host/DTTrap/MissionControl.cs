using System.Collections.Generic;
using Protocol;
using ServerGameRoom = Server.Game.GameRoom;
using ServerWarp = Server.Game.Warp;

namespace ClueDetail.Features.Host.DTTrap
{
    /// <summary>
    /// 任务链控制：水池/法阵的 10 秒强制优先级、黑洞任务封锁与激活。
    /// </summary>
    /// <remarks>
    /// <c>MissionManager</c> 是 internal，具体反射在 <see cref="MissionBridge"/>。
    /// 本类只做队列重排与状态判断，不直接启动任务；真正的启动仍由原版
    /// <c>StartNextFromQueue</c> 完成。
    /// </remarks>
    internal static class MissionControl
    {
        /// <summary>
        /// 在 <c>StartNextFromQueue</c> 之前调整队列：
        /// 把到期的水池/法阵任务提到队首；武装黑洞期间暂存 <c>ScBatteryWarp</c>。
        /// </summary>
        internal static void PrepareQueue()
        {
            object manager = MissionBridge.Instance;
            Queue<global::Data.MissionData> queue = MissionBridge.WaitQueue(manager);
            if (queue == null)
            {
                return;
            }

            int now = Logic.NowInt;
            bool warpBlocked = TrapStates.Warp.Armed && DTTrapFeature.KindEnabled(TrapKind.Warp);

            global::Data.MissionData pondForce = null;
            global::Data.MissionData occultForce = null;
            var keep = new List<global::Data.MissionData>();
            bool changed = false;

            foreach (global::Data.MissionData data in queue)
            {
                if (data == null)
                {
                    continue;
                }

                if (warpBlocked && (data.Type == 26 || data.Type == 13))
                {
                    TrapStates.WarpMissionStashed = true;
                    changed = true;
                    continue;
                }

                if (data.Type == 40 && ShouldForce(TrapStates.Pond, 40, now))
                {
                    if (pondForce == null)
                    {
                        pondForce = data;
                    }

                    changed = true;
                    continue;
                }

                if (data.Type == 4 && ShouldForce(TrapStates.Occult, 4, now))
                {
                    if (occultForce == null)
                    {
                        occultForce = data;
                    }

                    changed = true;
                    continue;
                }

                keep.Add(data);
            }

            if (ShouldForce(TrapStates.Pond, 40, now) && !MissionBridge.HasInProgress(40) && pondForce == null)
            {
                pondForce = MissionBridge.MissionDataOf(40);
                changed = true;
            }

            if (ShouldForce(TrapStates.Occult, 4, now) && !MissionBridge.HasInProgress(4) && occultForce == null)
            {
                occultForce = MissionBridge.MissionDataOf(4);
                changed = true;
            }

            if (!changed)
            {
                return;
            }

            queue.Clear();
            if (pondForce != null)
            {
                queue.Enqueue(pondForce);
            }

            if (occultForce != null)
            {
                queue.Enqueue(occultForce);
            }

            for (int i = 0; i < keep.Count; i++)
            {
                queue.Enqueue(keep[i]);
            }
        }

        private static bool ShouldForce(TrapState state, int missionType, int now)
        {
            return state != null
                   && state.Armed
                   && state.PendingForceAt > 0
                   && now >= state.PendingForceAt
                   && !MissionBridge.HasInProgress(missionType);
        }

        /// <summary>把等待队列里的 <c>ScBatteryWarp</c>（26）暂存起来。</summary>
        internal static void StashWarpMission()
        {
            if (!TrapStates.Warp.Armed)
            {
                return;
            }

            object manager = MissionBridge.Instance;
            Queue<global::Data.MissionData> queue = MissionBridge.WaitQueue(manager);
            if (queue == null)
            {
                return;
            }

            var keep = new List<global::Data.MissionData>();
            bool removed = false;
            foreach (global::Data.MissionData data in queue)
            {
                if (data != null && (data.Type == 26 || data.Type == 13))
                {
                    removed = true;
                    continue;
                }

                keep.Add(data);
            }

            if (!removed)
            {
                return;
            }

            queue.Clear();
            for (int i = 0; i < keep.Count; i++)
            {
                queue.Enqueue(keep[i]);
            }

            TrapStates.WarpMissionStashed = true;
        }

        /// <summary>解除/触发/失效后把暂存的黑洞任务放回等待队列。</summary>
        internal static void RestoreWarpMission()
        {
            if (!TrapStates.WarpMissionStashed)
            {
                return;
            }

            var room = ServerGameRoom.Instance;
            if (room == null || room.State != EGameState.Survive)
            {
                TrapStates.WarpMissionStashed = false;
                return;
            }

            if (MissionBridge.HasInProgress(26))
            {
                TrapStates.WarpMissionStashed = false;
                return;
            }

            object manager = MissionBridge.Instance;
            Queue<global::Data.MissionData> queue = MissionBridge.WaitQueue(manager);
            if (queue == null)
            {
                return;
            }

            foreach (global::Data.MissionData data in queue)
            {
                if (data != null && data.Type == 26)
                {
                    TrapStates.WarpMissionStashed = false;
                    return;
                }
            }

            global::Data.MissionData mission = MissionBridge.MissionDataOf(26);
            if (mission != null)
            {
                queue.Enqueue(mission);
                global::ClueDetail.Core.Log.Info("DT陷阱：黑洞任务已放回等待队列。");
            }

            TrapStates.WarpMissionStashed = false;
        }

        /// <summary>
        /// 武装黑洞期间维持“可传送”状态：
        /// 无任务 → 立即开门；有任务 → 电池送到且电脑室无白后强制开门，否则等任务完成。
        /// </summary>
        internal static void MaintainWarpActivation()
        {
            if (!TrapStates.Warp.Armed)
            {
                return;
            }

            ServerWarp science = Logic.FindWarpScience();
            ServerWarp magic = Logic.FindWarpMagic();
            if (science == null || magic == null || science.DeviceInfo == null || magic.DeviceInfo == null)
            {
                return;
            }

            var sl = science.DeviceInfo.StateList;
            var ml = magic.DeviceInfo.StateList;
            bool scienceOpen = sl.Count > 1 && sl[1] == 1;
            bool magicOpen = ml.Count > 0 && ml[0] != 0;
            if (scienceOpen && magicOpen)
            {
                return;
            }

            bool batteryDelivered = sl.Count > 2 && sl[2] == 1;
            bool mission = MissionBridge.HasInProgress(26) || MissionBridge.HasInProgress(13);

            if (mission)
            {
                if (batteryDelivered && Logic.NoNonBlackInComputerRoom())
                {
                    MissionBridge.AbortWarpMissions();
                    ServerWarp.ForceGatesOpen();
                    global::ClueDetail.Core.Log.Info(
                        "DT陷阱：电池已送到且电脑室无非黑/黑幕存活玩家，强制激活黑洞。");
                }

                return;
            }

            ServerWarp.ForceGatesOpen();
            global::ClueDetail.Core.Log.Info("DT陷阱：当前没有黑洞任务，立即激活黑洞。");
        }
    }
}
