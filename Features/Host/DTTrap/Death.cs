using System;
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

        /// <summary>延迟死亡还没到点的受害者：playerId → JobTimer 实际到期 tick（Environment.TickCount 毫秒）。</summary>
        private static readonly Dictionary<int, int> PendingUntil = new Dictionary<int, int>();

        /// <summary>本次延迟窗口内已被黑的一次成功出招（真出刀/原版 DT，当场扣过刀）命中的受害者。</summary>
        private static readonly HashSet<int> KnifeHitPending = new HashSet<int>();

        /// <summary>黑成功出招并扣刀后（<c>UseWeapon</c> / <c>UseDeadlyTrick</c> 的成功路径）：只在该受害者正处于陷阱延迟窗口时记一笔。</summary>
        internal static void NoteHit(int victimId)
        {
            if (PendingUntil.ContainsKey(victimId))
            {
                KnifeHitPending.Add(victimId);
            }
        }

        /// <summary>取走本次受害者的命中标记（同时清掉）；没有标记表示这一刀没被黑出刀命中过。</summary>
        internal static bool ConsumeKnifeHit(ServerGamePlayer victim)
        {
            if (victim == null || victim.PublicInfo == null)
            {
                return false;
            }

            return KnifeHitPending.Remove(victim.PublicInfo.PlayerId);
        }

        /// <summary>受害者没有死在这次陷阱上（刀杀先到/切阶段/功能关闭）：丢掉未消费的命中标记。</summary>
        internal static void DiscardHit(ServerGamePlayer victim)
        {
            if (victim != null && victim.PublicInfo != null)
            {
                KnifeHitPending.Remove(victim.PublicInfo.PlayerId);
            }
        }

        /// <summary>陷阱延迟窗口末尾（剩余≤400ms）黑出刀时，让陷阱先到点。</summary>
        /// <remarks>
        /// 原版刀杀在 <c>OnDamaged</c> 里 <c>PushAfter(400, → OnDead)</c>（0.2.3 Player.cs:924-938）。
        /// 若陷阱会在 400ms 内到点，刀杀的 400ms 回调会在陷阱 <c>OnDead</c> 之后才执行：
        /// 其中的 <c>attacker.RecordTime = SurviveTime</c> 与 <c>S_RECORD_REPLAY</c> 仍会跑，
        /// 把陷阱死亡刚锁好的录像状态改坏/多发一盘。这里让这次 <c>OnDamaged</c> 不排队，
        /// 白仍由陷阱到点杀死；黑的出刀已由 <c>UseWeapon</c> 扣掉并记了命中标记，<c>OnTrapKilled</c> 会跳过陷阱这一刀。
        /// 到期时刻用 PushAfter 返回的 JobElem.execTick（毫秒），不用整秒的 Logic.Now。
        /// </remarks>
        internal static bool ShouldLetKnifePreempt(ServerGamePlayer victim)
        {
            if (victim == null || victim.PublicInfo == null)
            {
                return false;
            }

            int until;
            if (!PendingUntil.TryGetValue(victim.PublicInfo.PlayerId, out until))
            {
                return false;
            }

            // 含等号：同一 tick 时 JobTimer 的堆会让后推入的刀杀回调先执行，陷阱要优先。
            return unchecked(until - Environment.TickCount) <= 400;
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
            KnifeHitPending.Clear();
            global::ClueDetail.Features.Host.TrapSilhouette.TrapSilhouetteFeature.Reset();
        }

        internal static void Trigger(
            TrapKind kind, ServerGamePlayer victim, ServerDevice device, ServerWarp warp, ServerGamePlayer killer)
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

            int pid = victim.PublicInfo.PlayerId;
            PendingUntil[pid] = Environment.TickCount + DelayMsOf(kind);
            KnifeHitPending.Remove(pid);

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
                ClearPending(victim);
                global::ClueDetail.Core.Log.Warn("DT陷阱：水池 stage 不存在，取消 DS 表现但仍按普通死亡处理。");
                victim.PendingKill = new SnapshotKill
                {
                    AttackerId = killer?.PublicInfo?.PlayerId ?? 0,
                    TrickType = EDeadlyTrickType.NoneTrick
                };
                victim.OnDead(killer, EDeathType.Murder);
                Logic.OnTrapKilled(TrapKind.Pond, victim);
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
                ClearPending(victim);
                return;
            }

            var pondJob = room.PushAfter(PondDeathMs, delegate
            {
                ClearPending(victim);
                if (!global::ClueDetail.Core.FeatureLoader.Enabled<DTTrapFeature>())
                {
                    DiscardHit(victim);
                    return;
                }
                if (room.State != EGameState.Survive || !victim.IsAlive || victim.Color == EPlayerColor.Black)
                {
                    DiscardHit(victim);
                    return;
                }

                // 真正陷阱致死时才登记剪影/录像：刀杀抢先时延迟回调在上面的 return 就走了，
                // 不会把刀杀帧误判成机关死，也不会多出一段没有死亡的陷阱黑镜头。
                global::ClueDetail.Features.Host.TrapSilhouette.TrapSilhouetteFeature.Remember(
                    victim.PublicInfo.PlayerId,
                    ServerTimeManager.Instance != null ? ServerTimeManager.Instance.SurviveTime : 0);
                DTTrapReplay.PrepareDeath(victim, killer);

                victim.PendingKill = new SnapshotKill {
                    AttackerId = killer?.PublicInfo?.PlayerId ?? 0,
                    TrickType = EDeadlyTrickType.PondTrick,
                    DeviceId = stage.ID,
                    SplashBit = 1 << (int)edge.Edge,
                };
                global::ClueDetail.Core.DeathCauseHint.Set(victim.PublicInfo.PlayerId, "death.cause.drown");
                victim.OnDead(killer, EDeathType.Murder);
                Logic.OnTrapKilled(TrapKind.Pond, victim);
            });
            if (pondJob != null)
            {
                PendingUntil[victim.PublicInfo.PlayerId] = pondJob.execTick;
            }
        }

        private static void TriggerOccult(
            ServerGamePlayer victim, ServerDeadlyTrickStage stage, ServerGamePlayer killer)
        {
            if (stage == null)
            {
                ClearPending(victim);
                global::ClueDetail.Core.Log.Warn("DT陷阱：法阵 stage 不存在，取消 DS 表现但仍按普通死亡处理。");
                victim.PendingKill = new SnapshotKill
                {
                    AttackerId = killer?.PublicInfo?.PlayerId ?? 0,
                    TrickType = EDeadlyTrickType.NoneTrick
                };
                victim.OnDead(killer, EDeathType.Murder);
                Logic.OnTrapKilled(TrapKind.Occult, victim);
                return;
            }

            PosInfo center = stage.GetFixedStagePos();
            LockAndDrop(victim, OccultLockMs);
            victim.Move(center, true);
            BroadcastTrick(EDeadlyTrickType.OccultTrick, victim, stage.ID);

            var room = ServerGameRoom.Instance;
            if (room == null)
            {
                ClearPending(victim);
                return;
            }

            var occultJob = room.PushAfter(OccultDeathMs, delegate
            {
                ClearPending(victim);
                if (!global::ClueDetail.Core.FeatureLoader.Enabled<DTTrapFeature>())
                {
                    DiscardHit(victim);
                    return;
                }
                if (room.State != EGameState.Survive || !victim.IsAlive || victim.Color == EPlayerColor.Black)
                {
                    DiscardHit(victim);
                    return;
                }

                global::ClueDetail.Features.Host.TrapSilhouette.TrapSilhouetteFeature.Remember(
                    victim.PublicInfo.PlayerId,
                    ServerTimeManager.Instance != null ? ServerTimeManager.Instance.SurviveTime : 0);
                DTTrapReplay.PrepareDeath(victim, killer);

                victim.PendingKill = new SnapshotKill {
                    AttackerId = killer?.PublicInfo?.PlayerId ?? 0,
                    TrickType = EDeadlyTrickType.OccultTrick,
                    DeviceId = stage.ID,
                };
                global::ClueDetail.Core.DeathCauseHint.Set(victim.PublicInfo.PlayerId, "death.cause.magic");
                victim.OnDead(killer, EDeathType.Murder);
                Logic.OnTrapKilled(TrapKind.Occult, victim);
                MissionBridge.ArmSummonCandles();
            });
            if (occultJob != null)
            {
                PendingUntil[victim.PublicInfo.PlayerId] = occultJob.execTick;
            }
        }

        private static void TriggerWarp(
            ServerGamePlayer victim, ServerWarp warp, ServerGamePlayer killer)
        {
            if (warp == null)
            {
                ClearPending(victim);
                global::ClueDetail.Core.Log.Warn("DT陷阱：黑洞设备不存在，取消 DS 表现但仍按普通死亡处理。");
                victim.PendingKill = new SnapshotKill
                {
                    AttackerId = killer?.PublicInfo?.PlayerId ?? 0,
                    TrickType = EDeadlyTrickType.NoneTrick
                };
                victim.OnDead(killer, EDeathType.Murder);
                Logic.OnTrapKilled(TrapKind.Warp, victim);
                return;
            }

            ServerWarp science = Logic.FindWarpScience();
            ServerWarp hide = science != null ? science : warp;

            LockAndDrop(victim, WarpLockMs);
            BroadcastTrick(EDeadlyTrickType.WarpTrick, victim, warp.ID);

            var room = ServerGameRoom.Instance;
            if (room == null)
            {
                ClearPending(victim);
                return;
            }

            var warpJob = room.PushAfter(WarpDeathMs, delegate
            {
                ClearPending(victim);
                if (!global::ClueDetail.Core.FeatureLoader.Enabled<DTTrapFeature>())
                {
                    DiscardHit(victim);
                    return;
                }
                if (room.State != EGameState.Survive || !victim.IsAlive || victim.Color == EPlayerColor.Black)
                {
                    DiscardHit(victim);
                    return;
                }

                global::ClueDetail.Features.Host.TrapSilhouette.TrapSilhouetteFeature.Remember(
                    victim.PublicInfo.PlayerId,
                    ServerTimeManager.Instance != null ? ServerTimeManager.Instance.SurviveTime : 0);
                DTTrapReplay.PrepareDeath(victim, killer);

                victim.PendingKill = new SnapshotKill {
                    AttackerId = killer?.PublicInfo?.PlayerId ?? 0,
                    TrickType = EDeadlyTrickType.WarpTrick,
                    DeviceId = hide.ID,
                };
                global::ClueDetail.Core.DeathCauseHint.Set(victim.PublicInfo.PlayerId, "death.cause.blackhole");
                victim.OnDead(killer, EDeathType.Murder);
                Logic.OnTrapKilled(TrapKind.Warp, victim);
            });
            if (warpJob != null)
            {
                PendingUntil[victim.PublicInfo.PlayerId] = warpJob.execTick;
            }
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
