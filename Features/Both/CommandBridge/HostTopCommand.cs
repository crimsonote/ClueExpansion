using System;
using ClueDetail.Core;
using ClueDetail.Features.Host.HostMigration;

namespace ClueDetail.Features.Both.CommandBridge
{
    internal partial class CommandBridgeFeature
    {
        /// <summary>
        /// <c>cd_host_migration_top</c>：手工置顶 / 查看 / 取消下一次房主迁移的首选玩家。
        /// </summary>
        private static void ExecuteHostTop(string[] parts, out string json, out string display)
        {
            string sub = parts.Length > 1 ? parts[1].ToLowerInvariant() : "status";

            if (sub == "status")
            {
                display = HostMigrationFeature.PinStatusText();
                json = "{\"ok\":true,\"message\":" + Quote(display) + "}";
                return;
            }

            if (!RoomState.IsHost)
            {
                Err("只有房主可以查看/设置迁移置顶。", out json, out display);
                return;
            }

            if (sub == "cancel" || sub == "clear" || sub == "off")
            {
                string msg;
                bool ok = HostMigrationFeature.TryCancelPin(out msg);
                if (!ok)
                {
                    Err(msg, out json, out display);
                    return;
                }

                string bErr;
                bool broadcast = BroadcastSnapshotNow(out bErr);
                display = broadcast
                    ? msg + " 已立即广播一次快照。"
                    : msg + $" 但立即广播失败（{bErr}），将在下一次定时快照生效。";
                json = "{\"ok\":true,\"message\":" + Quote(display) + "}";
                return;
            }

            if (parts.Length < 2 || !int.TryParse(parts[1], out int playerId) || playerId <= 0)
            {
                Err("用法：cd_host_migration_top <玩家ID> | status | cancel", out json, out display);
                return;
            }

            string message;
            if (!HostMigrationFeature.TryPinPlayer(playerId, out message))
            {
                Err(message, out json, out display);
                return;
            }

            string broadcastError;
            bool broadcasted = BroadcastSnapshotNow(out broadcastError);
            display = broadcasted
                ? message + " 已立即广播一次快照。"
                : message + $" 但立即广播失败（{broadcastError}），将在下一次定时快照生效。";
            json = "{\"ok\":true,\"message\":" + Quote(display) + "}";
        }

        private static bool BroadcastSnapshotNow(out string error)
        {
            error = null;
            try
            {
                if (!RoomState.IsHost || Managers.Host == null)
                {
                    error = "当前不是房主或 HostRuntime 不可用";
                    return false;
                }

                Managers.Host.BroadcastFinalSnapshot();
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                global::ClueDetail.Core.Log.Warn($"[HostMigration] cd_host_migration_top 立即广播快照失败：{ex.Message}");
                return false;
            }
        }
    }
}