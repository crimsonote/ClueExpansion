using System.Collections.Generic;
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

        /// <summary>延迟死亡还没到点的受害者：playerId → 到点时刻（realtime 秒）。</summary>
        private static readonly Dictionary<int, float> PendingUntil = new Dictionary<int, float>();

        /// <summary>陷阱延迟窗口末尾（剩余≤400ms）黑出刀时，让陷阱先到点。</summary>
        /// <remarks>
        /// 原版刀杀在 <c>OnDamaged</c> 里 <c>PushAfter(400, → OnDead)</c>（0.2.3 Player.cs:924-938）。
        /// 若陷阱会在 400ms 内到点，刀杀的 400ms 回调会在陷阱 <c>OnDead</c> 之后才执行：
        /// 其中的 <c>attacker.RecordTime = SurviveTime</c> 与 <c>S_RECORD_REPLAY</c> 仍会跑，
        /// 把陷阱死亡刚锁好的录像状态改坏/多发一盘。这里让这次 <c>OnDamaged</c> 不排队，
        /// 白仍由陷阱到点杀死；黑的出刀已由 <c>UseWeapon</c> 扣掉，<c>OnTrapKilled</c> 会跳过陷阱这一刀。
        /// </remarks>
        internal static bool ShouldLetKnifePreempt(ServerGamePlayer victim)
        {
            if (victim == null || victim.PublicInfo == null)
            {
                return false;
            }

            float until;
            if (!PendingUntil.TryGetValue(victim.PublicInfo.PlayerId, out until))
            {
                return false;
            }

            return Logic.Now + 0.4f >= until;
        }

        private static int DelayMsOf(TrapKind kind)
        {
            switch (kind)
            {
                case TrapKind.Pond:
                    return PondDeathMs;
                case TrapKind.Occult:
                    return OccultDeathMs;
                default:
                    return WarpDeathMs;
            }
        }

        private static void ClearPending(ServerGamePlayer victim)
        {
            if (victim != null && victim.PublicInfo != null)
            {
                PendingUntil.Remove(victim.PublicInfo.PlayerId);
            }
        }

        /// <summary>换局时清空延迟窗口登记（回调不一定执行到，避免旧时间戳把下一局的 OnDamaged 当末段拦掉）。</summary>
        internal static void Reset()
        {
            PendingUntil.Clear();
        }

        internal static void Trigger(
            TrapKind kind, ServerGamePlayer victim, ServerDevice device, ServerWarp warp, ServerGamePlayer killer,
            int beforeKill)
        {
            if (victim == null || victim.PublicInfo == null || !victim.IsAlive)
            {
                return;
            }

            // OnDeadMurder -> CreateHiddenCorpse 会解引用 black（记录尸体元数据 / 脚步），
            // 不能传 null；传真正的黑，但 S_DEADLY_TRICK 的 AttackerId 仍为 0（不演黑的动作）。
            if (killer == null || killer.PublicInfo == null)
            {
                global::ClueDetail.Core.Log.Warn("DT陷阱：黑玩家不存在，取消死亡（避免尸体创建空引用）。");
                return;
            }

            PendingUntil[victim.PublicInfo.PlayerId] = Logic.Now + DelayMsOf(kind) / 1000f;

            switch (kind)
            {
                case TrapKind.Pond:
                    TriggerPond(victim, device as ServerDeadlyTrickStage, killer, beforeKill);
                    break;
                case TrapKind.Occult:
                    TriggerOccult(victim, device as ServerDeadlyTrickStage, killer, beforeKill);
                    break;
                default:
                    TriggerWarp(victim, warp, killer, beforeKill);
                    break;
            }
        }

        private static void TriggerPond(
            ServerGamePlayer victim, ServerDeadlyTrickStage stage, ServerGamePlayer killer, int beforeKill)
        {
            if (stage == null)
            {
                ClearPending(victim);
                global::ClueDetail.Core.Log.Warn("DT陷阱：水池 stage 不存在，取消 DS 表现但仍按普通死亡处理。");
                victim.OnDead(killer, EDeathType.Murder);
                Logic.OnTrapKilled(TrapKind.Pond, beforeKill);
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
                ClearPending(victim);
                if (room.State != EGameState.Survive || !victim.IsAlive || victim.Color == EPlayerColor.Black)
                {
                    return;
                }

                // 真正陷阱致死时才登记剪影/录像：刀杀抢先时延迟回调在上面的 return 就走了，
                // 不会把刀杀帧误判成机关死，也不会多出一段没有死亡的陷阱黑镜头。
                global::ClueDetail.Features.Host.TrapSilhouette.TrapSilhouetteFeature.Remember(
                    victim.PublicInfo.PlayerId,
                    ServerTimeManager.Instance != null ? ServerTimeManager.Instance.SurviveTime : 0);
                DTTrapReplay.PrepareDeath(victim, killer);

                victim.DeathPondPos = new PosInfo { X = edge.NearestX, Y = edge.NearestY };
                victim.DeathPondStageId = stage.ID;
                victim.DeathPondSplashBit = 1 << (int)edge.Edge;
                global::ClueDetail.Core.DeathCauseHint.Set(victim.PublicInfo.PlayerId, "溺水");
                victim.OnDead(killer, EDeathType.Murder);
                Logic.OnTrapKilled(TrapKind.Pond, beforeKill);
            });
        }

        private static void TriggerOccult(
            ServerGamePlayer victim, ServerDeadlyTrickStage stage, ServerGamePlayer killer, int beforeKill)
        {
            if (stage == null)
            {
                ClearPending(victim);
                global::ClueDetail.Core.Log.Warn("DT陷阱：法阵 stage 不存在，取消 DS 表现但仍按普通死亡处理。");
                victim.OnDead(killer, EDeathType.Murder);
                Logic.OnTrapKilled(TrapKind.Occult, beforeKill);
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
                ClearPending(victim);
                if (room.State != EGameState.Survive || !victim.IsAlive || victim.Color == EPlayerColor.Black)
                {
                    return;
                }

                global::ClueDetail.Features.Host.TrapSilhouette.TrapSilhouetteFeature.Remember(
                    victim.PublicInfo.PlayerId,
                    ServerTimeManager.Instance != null ? ServerTimeManager.Instance.SurviveTime : 0);
                DTTrapReplay.PrepareDeath(victim, killer);

                victim.DeathOccultStageId = stage.ID;
                global::ClueDetail.Core.DeathCauseHint.Set(victim.PublicInfo.PlayerId, "魔法");
                victim.OnDead(killer, EDeathType.Murder);
                Logic.OnTrapKilled(TrapKind.Occult, beforeKill);
                MissionBridge.ArmSummonCandles();
            });
        }

        private static void TriggerWarp(
            ServerGamePlayer victim, ServerWarp warp, ServerGamePlayer killer, int beforeKill)
        {
            if (warp == null)
            {
                ClearPending(victim);
                global::ClueDetail.Core.Log.Warn("DT陷阱：黑洞设备不存在，取消 DS 表现但仍按普通死亡处理。");
                victim.OnDead(killer, EDeathType.Murder);
                Logic.OnTrapKilled(TrapKind.Warp, beforeKill);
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
                ClearPending(victim);
                if (room.State != EGameState.Survive || !victim.IsAlive || victim.Color == EPlayerColor.Black)
                {
                    return;
                }

                global::ClueDetail.Features.Host.TrapSilhouette.TrapSilhouetteFeature.Remember(
                    victim.PublicInfo.PlayerId,
                    ServerTimeManager.Instance != null ? ServerTimeManager.Instance.SurviveTime : 0);
                DTTrapReplay.PrepareDeath(victim, killer);

                victim.DeathWarp = hide;
                global::ClueDetail.Core.DeathCauseHint.Set(victim.PublicInfo.PlayerId, "黑洞");
                victim.OnDead(killer, EDeathType.Murder);
                Logic.OnTrapKilled(TrapKind.Warp, beforeKill);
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
