using Protocol;
using ServerDeadlyTrickStage = Server.Game.DeadlyTrickStage;
using ServerDevice = Server.Game.Device;
using ServerGamePlayer = Server.Game.Player;
using ServerGameRoom = Server.Game.GameRoom;
using ServerTimeManager = Server.Game.TimeManager;
using ServerWarp = Server.Game.Warp;

namespace ClueDetail.Features.Host.DTTrap
{
    /// <summary>三种 DT 死亡表现与藏尸。</summary>
    internal static class Death
    {
        private const int PondLockMs = 2067;
        private const int PondDeathMs = 1767;
        private const int OccultLockMs = 2667;
        private const int OccultDeathMs = 1967;
        private const int WarpLockMs = 2517;
        private const int WarpDeathMs = 2517;

        internal static void Trigger(
            TrapKind kind, ServerGamePlayer victim, ServerDevice device, ServerWarp warp, ServerGamePlayer killer)
        {
            if (victim == null || victim.PublicInfo == null || !victim.IsAlive)
            {
                return;
            }

            // 剪影：把机关致死登记下来，Capture 的 Postfix 据此把“凶手出刀”剪影换回当事人。
            global::ClueDetail.Features.Host.TrapSilhouette.TrapSilhouetteFeature.Remember(
                victim.PublicInfo.PlayerId,
                ServerTimeManager.Instance != null ? ServerTimeManager.Instance.SurviveTime : 0);

            // OnDeadMurder -> CreateHiddenCorpse 会解引用 black（记录尸体元数据 / 脚步），
            // 不能传 null；传真正的黑，但 S_DEADLY_TRICK 的 AttackerId 仍为 0（不演黑的动作）。
            if (killer == null || killer.PublicInfo == null)
            {
                global::ClueDetail.Core.Log.Warn("DT陷阱：黑玩家不存在，取消死亡（避免尸体创建空引用）。");
                return;
            }

            switch (kind)
            {
                case TrapKind.Pond:
                    TriggerPond(victim, device as ServerDeadlyTrickStage, killer);
                    break;
                case TrapKind.Occult:
                    TriggerOccult(victim, device as ServerDeadlyTrickStage, killer);
                    break;
                default:
                    TriggerWarp(victim, warp, killer);
                    break;
            }
        }

        private static void TriggerPond(
            ServerGamePlayer victim, ServerDeadlyTrickStage stage, ServerGamePlayer killer)
        {
            if (stage == null)
            {
                global::ClueDetail.Core.Log.Warn("DT陷阱：水池 stage 不存在，取消 DS 表现但仍按普通死亡处理。");
                victim.OnDead(killer, EDeathType.Murder);
                Logic.OnTrapKilled(TrapKind.Pond);
                return;
            }

            float x = victim.PublicInfo.Pos != null ? victim.PublicInfo.Pos.X : stage.DeviceData.Pos.X;
            float y = victim.PublicInfo.Pos != null ? victim.PublicInfo.Pos.Y : stage.DeviceData.Pos.Y;
            var edge = stage.GetEdgePlacement(x, y, x);

            LockAndDrop(victim, PondLockMs);
            victim.Move(new PosInfo { X = edge.TargetX, Y = edge.TargetY }, true);
            BroadcastTrick(EDeadlyTrickType.PondTrick, victim, stage.ID);

            var room = ServerGameRoom.Instance;
            if (room == null)
            {
                return;
            }

            room.PushAfter(PondDeathMs, delegate
            {
                if (room.State != EGameState.Survive || !victim.IsAlive || victim.Color == EPlayerColor.Black)
                {
                    return;
                }

                victim.DeathPondPos = new PosInfo { X = edge.NearestX, Y = edge.NearestY };
                victim.DeathPondStageId = stage.ID;
                victim.DeathPondSplashBit = 1 << (int)edge.Edge;
                global::ClueDetail.Core.DeathCauseHint.Set(victim.PublicInfo.PlayerId, "溺水");
                victim.OnDead(killer, EDeathType.Murder);
                Logic.OnTrapKilled(TrapKind.Pond);
            });
        }

        private static void TriggerOccult(
            ServerGamePlayer victim, ServerDeadlyTrickStage stage, ServerGamePlayer killer)
        {
            if (stage == null)
            {
                global::ClueDetail.Core.Log.Warn("DT陷阱：法阵 stage 不存在，取消 DS 表现但仍按普通死亡处理。");
                victim.OnDead(killer, EDeathType.Murder);
                Logic.OnTrapKilled(TrapKind.Occult);
                return;
            }

            PosInfo center = stage.GetFixedStagePos();
            LockAndDrop(victim, OccultLockMs);
            victim.Move(center, true);
            BroadcastTrick(EDeadlyTrickType.OccultTrick, victim, stage.ID);

            var room = ServerGameRoom.Instance;
            if (room == null)
            {
                return;
            }

            room.PushAfter(OccultDeathMs, delegate
            {
                if (room.State != EGameState.Survive || !victim.IsAlive || victim.Color == EPlayerColor.Black)
                {
                    return;
                }

                victim.DeathOccultStageId = stage.ID;
                global::ClueDetail.Core.DeathCauseHint.Set(victim.PublicInfo.PlayerId, "魔法");
                victim.OnDead(killer, EDeathType.Murder);
                Logic.OnTrapKilled(TrapKind.Occult);
                MissionBridge.ArmSummonCandles();
            });
        }

        private static void TriggerWarp(
            ServerGamePlayer victim, ServerWarp warp, ServerGamePlayer killer)
        {
            if (warp == null)
            {
                global::ClueDetail.Core.Log.Warn("DT陷阱：黑洞设备不存在，取消 DS 表现但仍按普通死亡处理。");
                victim.OnDead(killer, EDeathType.Murder);
                Logic.OnTrapKilled(TrapKind.Warp);
                return;
            }

            ServerWarp science = Logic.FindWarpScience();
            ServerWarp hide = science != null ? science : warp;

            LockAndDrop(victim, WarpLockMs);
            BroadcastTrick(EDeadlyTrickType.WarpTrick, victim, warp.ID);

            var room = ServerGameRoom.Instance;
            if (room == null)
            {
                return;
            }

            room.PushAfter(WarpDeathMs, delegate
            {
                if (room.State != EGameState.Survive || !victim.IsAlive || victim.Color == EPlayerColor.Black)
                {
                    return;
                }

                victim.DeathWarp = hide;
                global::ClueDetail.Core.DeathCauseHint.Set(victim.PublicInfo.PlayerId, "黑洞");
                victim.OnDead(killer, EDeathType.Murder);
                Logic.OnTrapKilled(TrapKind.Warp);
            });
        }

        private static void LockAndDrop(ServerGamePlayer victim, int lockMs)
        {
            try
            {
                victim.SkillComponent?.CancelTeleport();
                victim.BuffComponent?.AddBuff(EBuffType.Stop, lockMs);
                Server.Game.ItemManager.Instance?.DropItem(victim);
            }
            catch (global::System.Exception ex)
            {
                global::ClueDetail.Core.Log.Exception(ex, "DT陷阱：锁定/掉落物品失败（可忽略）。");
            }
        }

        private static void BroadcastTrick(EDeadlyTrickType type, ServerGamePlayer victim, int deviceId)
        {
            var room = ServerGameRoom.Instance;
            if (room == null || victim == null || victim.PublicInfo == null)
            {
                return;
            }

            try
            {
                room.Broadcast(new S_DEADLY_TRICK
                {
                    TrickType = type,
                    AttackerId = 0,
                    TargetId = victim.PublicInfo.PlayerId,
                    DeviceId = deviceId,
                    IsCorpse = false,
                });
            }
            catch (global::System.Exception ex)
            {
                global::ClueDetail.Core.Log.Exception(ex, "DT陷阱：广播 S_DEADLY_TRICK 失败。");
            }
        }
    }
}
