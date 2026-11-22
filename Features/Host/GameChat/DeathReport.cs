using System.Collections.Generic;
using ClueDetail.Core;
using HarmonyLib;
using Protocol;
using ServerAreaManager = Server.Game.AreaManager;
using ServerCorpse = Server.Game.Corpse;
using ServerDeviceManager = Server.Game.DeviceManager;
using ServerGamePlayer = Server.Game.Player;
using ServerGameRoom = Server.Game.GameRoom;

namespace ClueDetail.Features.Host.GameChat
{
    internal partial class GameChatFeature
    {
        /// <summary>尸体 id → 扫描过它的玩家 id。</summary>
        private static readonly Dictionary<int, HashSet<int>> CorpseScanned =
            new Dictionary<int, HashSet<int>>();

        /// <summary>死者 playerId → 死因文本（刀伤 / 黑洞 / 魔法 / 溺水 / 其他）。</summary>
        private static readonly Dictionary<int, string> DeathCauses =
            new Dictionary<int, string>();

        /// <summary>DeviceManager.Scan 的 Postfix 调用：记下谁扫描了尸体。</summary>
        internal static void NoteCorpseScan(ServerDeviceManager dm, ServerGamePlayer player, int deviceId)
        {
            if (dm == null || player == null || player.PublicInfo == null)
            {
                return;
            }

            ServerCorpse corpse = dm.GetCorpse(deviceId);
            if (corpse == null)
            {
                return;
            }

            int pid = player.PublicInfo.PlayerId;
            HashSet<int> set;
            if (!CorpseScanned.TryGetValue(corpse.ID, out set))
            {
                set = new HashSet<int>();
                CorpseScanned[corpse.ID] = set;
            }

            set.Add(pid);
        }

        /// <summary>Player.OnDead Prefix：在死亡字段被清理前记下死因。</summary>
        internal static void NoteDeath(ServerGamePlayer victim, EDeathType type)
        {
            if (victim == null || victim.PublicInfo == null)
            {
                return;
            }

            string cause;
            if (type != EDeathType.Murder)
            {
                cause = "其他";
            }
            else if (victim.DeathPondPos != null || victim.DeathPondStageId != 0)
            {
                cause = "溺水";
            }
            else if (victim.DeathOccultStageId != 0)
            {
                cause = "魔法";
            }
            else if (victim.DeathWarp != null)
            {
                cause = "黑洞";
            }
            else
            {
                cause = "刀伤";
            }

            DeathCauses[victim.PublicInfo.PlayerId] = cause;
            global::ClueDetail.Core.Log.Info(
                $"死亡信息：记录 #{victim.PublicInfo.PlayerId} type={type} → {cause}" +
                $"（pond={victim.DeathPondStageId}/{victim.DeathPondPos != null}，" +
                $"occult={victim.DeathOccultStageId}，warp={victim.DeathWarp != null}）。");
        }

        /// <summary>
        /// 清空所有玩家的死亡藏尸标记。新一局开始时调用，避免上一局/上一个陷阱的
        /// DeathPond* 残留把当前黑洞死亡误判成溺水。
        /// </summary>
        internal static void ClearDeathMarkers()
        {
            var room = ServerGameRoom.Instance;
            if (room == null || room.Players == null)
            {
                return;
            }

            for (int i = 0; i < room.Players.Count; i++)
            {
                ServerGamePlayer p = room.Players[i];
                if (p == null)
                {
                    continue;
                }

                p.DeathPondPos = null;
                p.DeathPondStageId = 0;
                p.DeathPondSplashBit = 0;
                p.DeathOccultStageId = 0;
                p.DeathWarp = null;
            }
        }

        /// <summary>会议报告末尾的死亡信息行。返回 0 条时调用方不发消息。</summary>
        private static List<string> BuildDeathLines(
            ServerGameRoom room, ServerGamePlayer player, bool seesAll)
        {
            var lines = new List<string>();
            if (room == null || player == null || player.PublicInfo == null)
            {
                return lines;
            }

            var dm = ServerDeviceManager.Instance;
            if (dm == null || dm.Corpses == null)
            {
                return lines;
            }

            int viewer = player.PublicInfo.PlayerId;
            for (int i = 0; i < dm.Corpses.Count; i++)
            {
                ServerCorpse corpse = dm.Corpses[i];
                if (corpse == null)
                {
                    continue;
                }

                if (!seesAll && !HasScanned(viewer, corpse.ID))
                {
                    continue;
                }

                string cause;
                if (!DeathCauses.TryGetValue(corpse.ID, out cause))
                {
                    cause = "其他";
                }

                int time;
                int timeEnd;
                corpse.GetDisplayTime(out time, out timeEnd);
                string when = timeEnd > time
                    ? ClockOf(time) + " ~ " + ClockOf(timeEnd)
                    : ClockOf(time);

                string roomName = "未知房间";
                try
                {
                    var area = ServerAreaManager.Instance.GetArea(corpse.DeadPos);
                    if (area != null && area.Data != null)
                    {
                        roomName = RoomNameOf(area.Data.DataId);
                    }
                }
                catch
                {
                    // keep fallback
                }

                string name;
                try
                {
                    name = NameOf(corpse.ID);
                }
                catch
                {
                    name = "#" + corpse.ID;
                }

                lines.Add($"{name}在{when}于{roomName}死于{cause}。");
            }

            return lines;
        }

        private static bool HasScanned(int playerId, int corpseId)
        {
            HashSet<int> set;
            return CorpseScanned.TryGetValue(corpseId, out set) && set.Contains(playerId);
        }

        internal static void ResetDeathReport()
        {
            CorpseScanned.Clear();
            DeathCauses.Clear();
        }

        /// <summary>Player.OnDead 的 Prefix：只记录，不改变行为。</summary>
        [HarmonyPatch(typeof(ServerGamePlayer), nameof(ServerGamePlayer.OnDead))]
        internal static class DeathCauseHook
        {
            [HarmonyPrefix]
            private static void Prefix(ServerGamePlayer __instance, EDeathType type)
            {
                if (!FeatureLoader.Enabled<GameChatFeature>()) return;

                try
                {
                    NoteDeath(__instance, type);
                }
                catch (global::System.Exception ex)
                {
                    global::ClueDetail.Core.Log.Exception(ex, "死亡信息：记录死因失败。");
                }
            }
        }
    }
}
