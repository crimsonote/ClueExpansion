using System;
using System.Text;
using ClueDetail.Core;
using DummyClient;
using HarmonyLib;
using ServerGamePlayer = Server.Game.Player;
using ServerGameRoom = Server.Game.GameRoom;

namespace ClueDetail.Features.Host.HostMigration
{
    internal partial class HostMigrationFeature
    {
        private static readonly object PinLock = new object();
        private static int _pinnedPlayerId;

        /// <summary>当前手工置顶玩家号；0 表示未置顶。</summary>
        internal static int GetPinnedPlayerId()
        {
            lock (PinLock)
            {
                return _pinnedPlayerId;
            }
        }

        internal static void ClearPin()
        {
            lock (PinLock)
            {
                _pinnedPlayerId = 0;
            }
        }

        /// <summary>
        /// DT WebConsole：把指定玩家手工置顶为下一次房主迁移的首选。
        /// 置顶持续到下一次迁移 / 失主机身份 / 重开会话，或由命令主动取消/更新。
        /// </summary>
        internal static bool TryPinPlayer(int playerId, out string message)
        {
            if (!FeatureLoader.Enabled<HostMigrationFeature>())
            {
                message = "房主迁移功能未启用（[HostMigration].Enabled = false），无法置顶。";
                return false;
            }

            if (!RoomState.IsHost)
            {
                message = "只有房主可以手工置顶。";
                return false;
            }

            if (playerId <= 0)
            {
                message = "玩家 ID 必须大于 0。";
                return false;
            }

            ServerGameRoom room = ServerGameRoom.Instance;
            if (room == null || room.Players == null)
            {
                message = "当前没有房间玩家列表，无法置顶。";
                return false;
            }

            ServerGamePlayer target = null;
            var available = new StringBuilder();
            for (int i = 0; i < room.Players.Count; i++)
            {
                ServerGamePlayer p = room.Players[i];
                if (p == null || p.PublicInfo == null)
                {
                    continue;
                }

                if (available.Length > 0)
                {
                    available.Append('、');
                }
                available.Append('#').Append(p.PublicInfo.PlayerId);
                if (p.PublicInfo.PlayerId == playerId)
                {
                    target = p;
                }
            }

            if (target == null)
            {
                message = $"房间里没有 #{playerId}，置顶未生效。现有玩家：{(available.Length > 0 ? available.ToString() : "无")}";
                return false;
            }

            if (target.IsSpectator)
            {
                message = $"#{playerId} 是旁观者，不会成为房主迁移候选，无法置顶。";
                return false;
            }

            if (target.IsDummy)
            {
                message = $"#{playerId} 是电脑/Dummy 玩家，不会成为房主迁移候选，无法置顶。";
                return false;
            }

            if (target == room.Host)
            {
                message = $"#{playerId} 是当前房主，无法把自己置顶为迁移后的下一任房主。";
                return false;
            }

            lock (PinLock)
            {
                _pinnedPlayerId = playerId;
            }
            message = $"已将 #{playerId} 置顶为下一次房主迁移的首选；持续到下一次迁移或 cd_host_migration_top cancel/更新。";
            global::ClueDetail.Core.Log.Info("[HostMigration] " + message);
            return true;
        }

        internal static bool TryCancelPin(out string message)
        {
            int old = GetPinnedPlayerId();
            if (old == 0)
            {
                message = "当前没有手工置顶玩家。";
                return true;
            }

            if (!RoomState.IsHost)
            {
                message = "只有房主可以取消手工置顶。";
                return false;
            }

            ClearPin();
            message = $"已取消手工置顶 #{old}。";
            global::ClueDetail.Core.Log.Info("[HostMigration] " + message);
            return true;
        }

        internal static string PinStatusText()
        {
            int id = GetPinnedPlayerId();
            if (id == 0)
            {
                return "当前没有手工置顶玩家。";
            }

            bool present = false;
            ServerGameRoom room = ServerGameRoom.Instance;
            if (room != null && room.Players != null)
            {
                for (int i = 0; i < room.Players.Count; i++)
                {
                    ServerGamePlayer p = room.Players[i];
                    if (p != null && p.PublicInfo != null && p.PublicInfo.PlayerId == id)
                    {
                        present = true;
                        break;
                    }
                }
            }

            return present
                ? $"当前手工置顶：#{id}（在下一次房主迁移前持续生效；cd_host_migration_top cancel 取消或 cd_host_migration_top <玩家ID> 更新）。"
                : $"当前手工置顶：#{id}（当前不在房间中，快照重排会跳过它并按普通规则排序；可用 cd_host_migration_top cancel 取消）。";
        }

        /// <summary>热关闭 / 失主机身份 / 新会话时清空手工置顶。</summary>
        public static void OnDisabled()
        {
            ClearPin();
        }

        [HarmonyPatch(typeof(HostRuntime), nameof(HostRuntime.BecomeGuest))]
        internal static class BecomeGuestHook
        {
            private static void Postfix()
            {
                if (FeatureLoader.Enabled<HostMigrationFeature>())
                {
                    ClearPin();
                }
            }
        }

        [HarmonyPatch(typeof(HostRuntime), nameof(HostRuntime.ResetForNewSession))]
        internal static class ResetForNewSessionHook
        {
            private static void Postfix()
            {
                if (FeatureLoader.Enabled<HostMigrationFeature>())
                {
                    ClearPin();
                }
            }
        }
    }
}