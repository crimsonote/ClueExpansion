using System.Collections.Generic;

namespace ClueDetail.Features.Host.DTTrap
{
    /// <summary>三处 DT 陷阱的种类。</summary>
    internal enum TrapKind
    {
        Pond = 0,
        Occult = 1,
        Warp = 2,
    }

    /// <summary>当前读条是破坏还是解除。</summary>
    internal enum TrapSessionMode
    {
        None = 0,
        Break = 1,
        Disarm = 2,
    }

    /// <summary>一个陷阱点的运行期状态。</summary>
    internal sealed class TrapState
    {
        public TrapKind Kind;

        /// <summary>服务端小熊设备 ID。</summary>
        public int BearId;

        /// <summary>是否已成功武装（设施进入陷阱状态）。</summary>
        public bool Armed;

        /// <summary>小熊是否已破坏（外观用）。与 <see cref="Armed"/> 同步，失效时一起复位。</summary>
        public bool Broken;

        /// <summary>读条被中断时保留的共享进度 0..1。</summary>
        public float BaseProgress;

        /// <summary>当前读条会话的玩家（只有黑能操作）。0 = 无。</summary>
        public int SessionPid;

        /// <summary>当前读条会话的开始时刻（SurviveTime 秒）。</summary>
        public float SessionStartAt;

        /// <summary>当前读条会话的类型（破坏 / 解除）。</summary>
        public TrapSessionMode SessionMode;

        /// <summary>武装完成时刻（SurviveTime 秒），用于解除保护窗。</summary>
        public float ArmedAt;

        /// <summary>上次下发的进度条刻度。</summary>
        public int LastBar = -1;

        /// <summary>当前被伪装成“他的小熊”的玩家。</summary>
        public readonly HashSet<int> Faked = new HashSet<int>();

        /// <summary>PlayerId → 上次重发假主人的时刻。</summary>
        public readonly Dictionary<int, float> LastResend = new Dictionary<int, float>();

        /// <summary>
        /// 下一次同类型队列分配被强制的时刻（SurviveTime 秒）。
        /// 武装完成即开始计时；未死亡完成会从完成时刻续期。0 = 没有待强制任务。
        /// </summary>
        public int PendingForceAt;

        /// <summary>
        /// 武装前已经在进行的钓鱼会话（只有水池需要）：玩家 id 与设备 id。
        /// 用于保证功能不干预“武装前已开始”的操作。
        /// </summary>
        public int PreArmFishingPid;

        public int PreArmFishingDeviceId;
    }

    /// <summary>三处陷阱的状态容器。</summary>
    internal static class TrapStates
    {
        public static readonly TrapState Pond = new TrapState
        {
            Kind = TrapKind.Pond,
            BearId = DTTrapFeature.PondBearId,
        };

        public static readonly TrapState Occult = new TrapState
        {
            Kind = TrapKind.Occult,
            BearId = DTTrapFeature.OccultBearId,
        };

        public static readonly TrapState Warp = new TrapState
        {
            Kind = TrapKind.Warp,
            BearId = DTTrapFeature.WarpBearId,
        };

        public static readonly TrapState[] All = { Pond, Occult, Warp };

        /// <summary>全局武装冷却起点（SurviveTime 秒）；-9999 = 本局还没武装过。</summary>
        public static int LastArmAt = -9999;

        /// <summary>PlayerId → 已经收到 spawn 的小熊种类。</summary>
        public static readonly Dictionary<int, HashSet<TrapKind>> Spawned =
            new Dictionary<int, HashSet<TrapKind>>();

        /// <summary>PlayerId → 已经收到图钉的陷阱种类。</summary>
        public static readonly Dictionary<int, HashSet<TrapKind>> Pins =
            new Dictionary<int, HashSet<TrapKind>>();

        /// <summary>黑洞武装期间被暂存的 ScBatteryWarp（只记是否暂存过）。</summary>
        public static bool WarpMissionStashed;

        public static TrapState Of(TrapKind kind)
        {
            switch (kind)
            {
                case TrapKind.Pond:
                    return Pond;
                case TrapKind.Occult:
                    return Occult;
                default:
                    return Warp;
            }
        }

        public static TrapState Of(TrapDevice device)
        {
            return device == null ? null : Of(device.Kind);
        }

        public static bool HasSpawned(int pid, TrapKind kind)
        {
            HashSet<TrapKind> set;
            return Spawned.TryGetValue(pid, out set) && set.Contains(kind);
        }

        public static void MarkSpawned(int pid, TrapKind kind)
        {
            HashSet<TrapKind> set;
            if (!Spawned.TryGetValue(pid, out set))
            {
                set = new HashSet<TrapKind>();
                Spawned[pid] = set;
            }

            set.Add(kind);
        }

        public static void UnmarkSpawned(int pid, TrapKind kind)
        {
            HashSet<TrapKind> set;
            if (Spawned.TryGetValue(pid, out set))
            {
                set.Remove(kind);
                if (set.Count == 0)
                {
                    Spawned.Remove(pid);
                }
            }
        }

        public static void DropSpawned(int pid)
        {
            Spawned.Remove(pid);
        }

        public static bool AnyArmed
        {
            get
            {
                for (int i = 0; i < All.Length; i++)
                {
                    if (All[i].Armed)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        public static void ResetAll()
        {
            LastArmAt = -9999;
            Spawned.Clear();
            Pins.Clear();
            WarpMissionStashed = false;
            for (int i = 0; i < All.Length; i++)
            {
                ResetOne(All[i]);
            }
        }

        public static void ResetOne(TrapState state)
        {
            if (state == null)
            {
                return;
            }

            state.Armed = false;
            state.Broken = false;
            state.BaseProgress = 0f;
            state.SessionPid = 0;
            state.SessionStartAt = 0f;
            state.SessionMode = TrapSessionMode.None;
            state.ArmedAt = 0f;
            state.LastBar = -1;
            state.Faked.Clear();
            state.LastResend.Clear();
            state.PendingForceAt = 0;
            state.PreArmFishingPid = 0;
            state.PreArmFishingDeviceId = 0;
        }
    }
}
