using System.Collections.Generic;
using ClueDetail.Core.Net;
using DummyClient;

namespace ClueDetail.Core
{
    /// <summary>
    /// 客户端能力登记（服务端侧）：哪些玩家装了本模块。
    /// </summary>
    /// <remarks>
    /// 走自定义协议 <c>CdHello</c>：客户端在向当前房主**第一次发包时**顺带声明（挂在
    /// <c>HostPeerSession.Send</c> 的 Prefix 上，那是所有出站包的必经之路），服务端收到即登记。
    /// 未装本模块的客户端不会发这条消息 —— 天然区分，不需要往返协商。
    /// <para>
    /// 登记结果用于 <c>HostMigration</c>：房主离开时，在同房间玩家快照里优先排列支持者。
    /// 支持者按玩家号（<c>PlayerId</c>）匹配，与迁移快照 <c>SnapshotPlayer.PlayerId</c> 一致。
    /// </para>
    /// </remarks>
    internal static class ClientCapability
    {
        /// <summary>能力版本，上报内容变化就 +1。</summary>
        public const int Version = 1;

        private static readonly HashSet<int> Supporters = new HashSet<int>();
        private static IPacketSink _helloTarget;

        /// <summary>登记一条 <c>CdHello</c> 上报。</summary>
        public static void Mark(int playerId, int version)
        {
            if (playerId != 0 && Supporters.Add(playerId))
            {
                Log.Info($"客户端能力上报：玩家 {playerId} 装有本模块（v{version}，累计 {Count} 人）。");
            }
        }

        /// <summary>按玩家号判断一名快照玩家是否上报过能力。</summary>
        public static bool IsSupporter(int playerId)
        {
            return playerId != 0 && Supporters.Contains(playerId);
        }

        public static int Count => Supporters.Count;

        public static void Clear()
        {
            Supporters.Clear();
            ResetHello();
        }

        /// <summary>客户端侧：确保已向当前房主会话声明过能力；房主迁移后目标会话变化会重新声明。</summary>
        public static void EnsureHello(IPacketSink session)
        {
            if (session == null || ReferenceEquals(_helloTarget, session))
            {
                return;
            }

            _helloTarget = session;
            CdWire.Send(session, new CdHello { Version = Version });
        }

        /// <summary>回到大厅 / 换局或热切换时重置，下次连接会重新声明。</summary>
        public static void ResetHello()
        {
            _helloTarget = null;
        }
    }
}