using System.Text;
using Protocol;
using ServerDevice = Server.Game.Device;
using ServerGamePlayer = Server.Game.Player;
using ServerGameRoom = Server.Game.GameRoom;
using ServerWarp = Server.Game.Warp;

namespace ClueDetail.Features.Host.DTTrap
{
    /// <summary>DT 陷阱的调试入口（只由命令桥调用；房主侧）。</summary>
    internal partial class DTTrapFeature
    {
        internal static string DebugStatus()
        {
            var room = ServerGameRoom.Instance;
            if (room == null)
            {
                return "当前不是服务端，无法查看 DT 陷阱状态。";
            }

            var sb = new StringBuilder();
            sb.Append("DT陷阱状态（").Append(room.State).Append("）：");
            sb.Append("\n  · BlackMode=").Append(BlackBehavior)
              .Append("，ClueAnchor=").Append(NearestClue ? "Nearest" : "First")
              .Append("，MarkMap=").Append(MarkMapValue);

            var black = Logic.FindBlackPlayer();
            sb.Append("\n  · 黑：");
            if (black == null)
            {
                sb.Append("无（未拿武器 / 未分配）");
            }
            else
            {
                sb.Append('#').Append(black.PublicInfo.PlayerId)
                  .Append("，存活=").Append(black.IsAlive)
                  .Append("，出刀次数=").Append(black.RemainKill);
            }

            int cool = TrapStates.LastArmAt + ArmCooldownValue - Logic.NowInt;
            sb.Append("\n  · 全局 CD：").Append(cool > 0 ? cool + " 秒" : "已过")
              .Append("；WarpMissionStashed=").Append(TrapStates.WarpMissionStashed);

            for (int i = 0; i < TrapStates.All.Length; i++)
            {
                TrapState state = TrapStates.All[i];
                TrapDevice bear = Logic.FindDevice(state);
                sb.Append("\n  · ").Append(Logic.KindName(state.Kind))
                  .Append("：").Append(state.Armed ? "已武装" : "未武装")
                  .Append("，小熊=").Append(bear != null ? "#" + state.BearId : "缺失")
                  .Append("，藏尸=").Append(Logic.HasHiddenCorpse(state.Kind) ? "有" : "无")
                  .Append("，待强制=").Append(state.PendingForceAt > 0
                      ? (state.PendingForceAt - Logic.NowInt) + " 秒"
                      : "无")
                  .Append("，解除保护=").Append(state.Armed
                      ? global::System.Math.Max(0f, state.ArmedAt + DisarmCooldownValue - Logic.Now).ToString("F1") + " 秒"
                      : "-")
                  .Append("，读条=").Append(state.SessionMode.ToString());
            }

            ServerWarp science = Logic.FindWarpScience();
            ServerWarp magic = Logic.FindWarpMagic();
            if (science != null && magic != null)
            {
                var sl = science.DeviceInfo.StateList;
                var ml = magic.DeviceInfo.StateList;
                sb.Append("\n  · 黑洞：电脑室端=")
                  .Append(sl.Count > 1 && sl[1] == 1 ? "开" : "关")
                  .Append("，图书馆端=")
                  .Append(ml.Count > 0 && ml[0] != 0 ? "开" : "关")
                  .Append("，电池=")
                  .Append(sl.Count > 2 && sl[2] == 1 ? "已送到" : "未送到")
                  .Append("，电池任务=").Append(MissionBridge.HasInProgress(26) ? "进行中" : "无")
                  .Append("，激活任务=").Append(MissionBridge.HasInProgress(13) ? "进行中" : "无")
                  .Append("，电脑室无白=").Append(Logic.NoNonBlackInComputerRoom() ? "是" : "否");
            }

            return sb.ToString();
        }

        internal static bool DebugArm(TrapKind kind, out string message)
        {
            var room = ServerGameRoom.Instance;
            if (room == null || room.State != EGameState.Survive)
            {
                message = "只能在服务端 Survive 阶段调试 DT 陷阱。";
                return false;
            }

            Logic.EnsureDevices();
            TrapState state = TrapStates.Of(kind);
            TrapDevice bear = Logic.FindDevice(state);
            if (state == null || bear == null || !KindEnabled(kind))
            {
                message = $"DT陷阱[{Logic.KindName(kind)}] 小熊未生成（可能被配置关闭或坐标无效）。";
                return false;
            }

            if (state.Armed)
            {
                message = $"DT陷阱[{Logic.KindName(kind)}] 已经是武装状态。";
                return true;
            }

            state.Armed = true;
            state.Broken = true;
            state.BaseProgress = 0f;
            state.SessionPid = 0;
            state.SessionStartAt = 0f;
            state.SessionMode = TrapSessionMode.None;
            state.ArmedAt = Logic.Now;
            state.PendingForceAt = kind == TrapKind.Warp ? 0 : Logic.NowInt + 10;
            state.PreArmFishingPid = 0;
            state.PreArmFishingDeviceId = 0;
            Logic.SetSlot0(bear, 2);
            TrapStates.LastArmAt = Logic.NowInt;

            // 调试武装与真实武装走同一收口：写破坏线索、黑洞任务/开门、图钉。
            ClueWriter.RecordSabotage(kind);
            DTTrapReplay.OnArmed(Logic.FindBlackPlayer());
            if (kind == TrapKind.Warp)
            {
                MissionControl.StashWarpMission();
                MissionControl.MaintainWarpActivation();
            }

            Logic.SyncPins();
            message = $"已强制武装 DT陷阱[{Logic.KindName(kind)}]（#{state.BearId}）。";
            return true;
        }

        internal static bool DebugDisarm(TrapKind kind, out string message)
        {
            var room = ServerGameRoom.Instance;
            if (room == null)
            {
                message = "当前不是服务端。";
                return false;
            }

            Logic.Invalidate(kind, "调试解除");
            message = $"已强制解除 DT陷阱[{Logic.KindName(kind)}]。";
            return true;
        }

        internal static bool DebugToggle(TrapKind kind, out string message)
        {
            TrapState state = TrapStates.Of(kind);
            if (state != null && state.Armed)
            {
                return DebugDisarm(kind, out message);
            }

            return DebugArm(kind, out message);
        }

        internal static bool DebugKill(TrapKind kind, int pid, out string message)
        {
            var room = ServerGameRoom.Instance;
            if (room == null || room.State != EGameState.Survive)
            {
                message = "只能在服务端 Survive 阶段调试 DT 陷阱。";
                return false;
            }

            TrapState state = TrapStates.Of(kind);
            if (state == null)
            {
                message = "未知陷阱。";
                return false;
            }

            if (!state.Armed)
            {
                string armMsg;
                if (!DebugArm(kind, out armMsg))
                {
                    message = armMsg;
                    return false;
                }
            }

            ServerGamePlayer victim = pid > 0 ? Logic.FindPlayer(pid) : FindDebugVictim();
            if (victim == null || victim.PublicInfo == null)
            {
                message = pid > 0 ? $"房间里没有 #{pid}。" : "没有可用的白/黑幕存活玩家。";
                return false;
            }

            ServerDevice device;
            ServerWarp warp = null;
            switch (kind)
            {
                case TrapKind.Pond:
                    device = Logic.FindPondStage();
                    break;
                case TrapKind.Occult:
                    device = Logic.FindOccultStage();
                    break;
                default:
                    warp = Logic.FindWarpScience() ?? Logic.FindWarpMagic();
                    device = warp;
                    break;
            }

            if (device == null)
            {
                message = $"DT陷阱[{Logic.KindName(kind)}] 的设备不存在。";
                return false;
            }

            Logic.TriggerResult result = Logic.TryTrigger(kind, victim, device, warp);
            switch (result)
            {
                case Logic.TriggerResult.Death:
                    message = $"已对 #{victim.PublicInfo.PlayerId} 触发 {Logic.KindName(kind)} DT 死亡。";
                    return true;
                case Logic.TriggerResult.Invalidated:
                    message = $"{Logic.KindName(kind)} 陷阱已失效（藏尸 / 黑取消 / 出刀次数不足）。";
                    return false;
                default:
                    message = $"{Logic.KindName(kind)} 陷阱未触发死亡（黑 / 露娜 / 非白黑幕）。";
                    return false;
            }
        }

        private static ServerGamePlayer FindDebugVictim()
        {
            var room = ServerGameRoom.Instance;
            if (room == null || room.Players == null)
            {
                return null;
            }

            ServerGamePlayer dark = null;
            for (int i = 0; i < room.Players.Count; i++)
            {
                var p = room.Players[i];
                if (p == null || p.PublicInfo == null || !p.IsAlive || p.IsSpectator || p.PublicInfo.IsGhost)
                {
                    continue;
                }

                if (p.Color == EPlayerColor.White)
                {
                    return p;
                }

                if (p.Color == EPlayerColor.Dark && dark == null)
                {
                    dark = p;
                }
            }

            return dark;
        }

        internal static bool DebugReset(out string message)
        {
            var room = ServerGameRoom.Instance;
            if (room == null)
            {
                message = "当前不是服务端。";
                return false;
            }

            for (int i = 0; i < TrapStates.All.Length; i++)
            {
                Logic.Invalidate(TrapStates.All[i].Kind, "调试复位");
            }

            TrapStates.LastArmAt = -9999;
            Logic.ResetBears();
            Logic.SyncAll();
            message = "DT陷阱已复位：全部解除、全局 CD 清零、小熊恢复普通状态。";
            return true;
        }

        /// <summary>解析 pond / occult / warp，all 返回 null 由调用方展开。</summary>
        internal static bool TryParseKind(string text, out TrapKind kind, out bool all)
        {
            all = false;
            kind = TrapKind.Pond;
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            switch (text.ToLowerInvariant())
            {
                case "pond":
                case "pool":
                case "water":
                    kind = TrapKind.Pond;
                    return true;
                case "occult":
                case "candle":
                case "magic":
                    kind = TrapKind.Occult;
                    return true;
                case "warp":
                case "hole":
                case "blackhole":
                    kind = TrapKind.Warp;
                    return true;
                case "all":
                    all = true;
                    return true;
                default:
                    return false;
            }
        }
    }
}
