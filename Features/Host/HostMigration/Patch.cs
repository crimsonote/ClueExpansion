using System;
using System.Collections.Generic;
using ClueDetail.Core;
using Google.Protobuf;
using HarmonyLib;
using Protocol;
using ServerSnapshotCodec = Server.Game.SnapshotCodec;
using ServerGameRoom = Server.Game.GameRoom;

namespace ClueDetail.Features.Host.HostMigration
{
    internal partial class HostMigrationFeature
    {
        /// <summary>
        /// 旧房主广播状态快照前，把手工置顶玩家、支持者稳定分区到 <c>Players</c> 前列。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 所有客户端（含未装本模块的原版客户端）都按同一条选举路径读取快照：
        /// <c>StateSnapshot.Players</c> → <c>MigrationOrchestrator.ComputeSuccessor</c>
        /// （0.2.5 <c>Server.Game/MigrationOrchestrator.cs:73-96</c>）。
        /// 手工置顶由 DT WebConsole 的 <c>cd_host_migration_top</c> 设置，持续到下一次迁移、失主机身份、
        /// 重开会话或主动取消/更新；支持者由 <c>CdHello</c> 按 PlayerId 登记。
        /// </para>
        /// <para>
        /// 重排只改本机生成、即将广播的副本；异常时保留原结果，避免中断原版快照广播。
        /// </para>
        /// </remarks>
        [HarmonyPatch(typeof(ServerSnapshotCodec), nameof(ServerSnapshotCodec.Serialize), new[] { typeof(ServerGameRoom) })]
        internal static class SerializeHook
        {
            private static int _lastErrorTick;
            private static bool _errorLogged;

            private static void Postfix(ref byte[] __result)
            {
                if (!FeatureLoader.Enabled<HostMigrationFeature>()) return;
                if (__result == null || __result.Length == 0) return;
                if (!RoomState.IsHost) return;

                int pinnedId = GetPinnedPlayerId();
                if (pinnedId == 0 && ClientCapability.Count == 0) return;

                try
                {
                    StateSnapshot snapshot = ServerSnapshotCodec.Parse(__result);
                    if (snapshot.Players.Count == 0) return;

                    SnapshotPlayer pinned = null;
                    var supporters = new List<SnapshotPlayer>();
                    var others = new List<SnapshotPlayer>();
                    for (int i = 0; i < snapshot.Players.Count; i++)
                    {
                        SnapshotPlayer player = snapshot.Players[i];
                        if (pinnedId != 0 && pinned == null && IsEligiblePlayer(player) && player.PlayerId == pinnedId)
                        {
                            pinned = player;
                            continue;
                        }

                        if (IsEligibleSupporter(player))
                        {
                            supporters.Add(player);
                        }
                        else
                        {
                            others.Add(player);
                        }
                    }

                    if (pinned == null && supporters.Count == 0)
                    {
                        return;
                    }

                    var ordered = new List<SnapshotPlayer>(snapshot.Players.Count);
                    if (pinned != null)
                    {
                        ordered.Add(pinned);
                    }
                    ordered.AddRange(supporters);
                    ordered.AddRange(others);

                    bool alreadyOrdered = ordered.Count == snapshot.Players.Count;
                    for (int i = 0; alreadyOrdered && i < ordered.Count; i++)
                    {
                        if (!ReferenceEquals(snapshot.Players[i], ordered[i]))
                        {
                            alreadyOrdered = false;
                        }
                    }
                    if (alreadyOrdered)
                    {
                        return;
                    }

                    snapshot.Players.Clear();
                    for (int i = 0; i < ordered.Count; i++)
                    {
                        snapshot.Players.Add(ordered[i]);
                    }

                    __result = snapshot.ToByteArray();
                }
                catch (Exception ex)
                {
                    LogExceptionThrottled(ex);
                }
            }

            private static bool IsEligiblePlayer(SnapshotPlayer player)
            {
                return player != null
                    && !player.IsSpectator
                    && !player.IsDummy
                    && !player.IsHost
                    && player.PlayerId != 0;
            }

            private static bool IsEligibleSupporter(SnapshotPlayer player)
            {
                return IsEligiblePlayer(player) && ClientCapability.IsSupporter(player.PlayerId);
            }

            private static void LogExceptionThrottled(Exception ex)
            {
                int now = Environment.TickCount;
                if (_errorLogged && unchecked((uint)(now - _lastErrorTick)) < 60000u)
                {
                    return;
                }
                _errorLogged = true;
                _lastErrorTick = now;
                global::ClueDetail.Core.Log.Exception(ex, "房主迁移优先重排快照失败，已回退原快照：");
            }
        }
    }
}