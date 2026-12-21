using System.Collections.Generic;
using ClueDetail.Core;
using ClueDetail.Core.Language;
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

        /// <summary>Player.OnDead Prefix：按死亡事件源记录直接死因。</summary>
        internal static void NoteDeath(ServerGamePlayer victim, EDeathType type)
        {
            if (victim == null || victim.PublicInfo == null)
            {
                return;
            }

            int pid = victim.PublicInfo.PlayerId;
            string cause;
            string hint = null;
            if (type != EDeathType.Murder)
            {
                cause = "death.cause.other";
            }
            else
            {
                // 只有 DTTrap 等真正的机关在 OnDead 前写提示；普通刀杀、黑自己的
                // Q 处决都不写，按刀伤处理。绝不从 DeathPond* 等藏尸字段推死因。
                hint = DeathCauseHint.Consume(pid);
                cause = hint ?? "death.cause.knife";
            }

            DeathCauses[pid] = cause;
            global::ClueDetail.Core.Log.Info(
                $"死亡信息：记录 #{pid} type={type} → {cause}" +
                (hint != null ? "（机关提示）" : "（默认/刀杀）") + "。");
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
                    cause = "death.cause.other";
                }

                // 旧数据/第三方提示可能是原文而不是键：只有我们登记的键才翻译。
                string causeText = cause.StartsWith("death.cause", global::System.StringComparison.Ordinal)
                    ? LanguageText.T(viewer, cause)
                    : cause;

                int time;
                int timeEnd;
                corpse.GetDisplayTime(out time, out timeEnd);
                string when = timeEnd > time
                    ? ClockOf(time) + " ~ " + ClockOf(timeEnd)
                    : ClockOf(time);

                string roomName = LanguageText.T(viewer, "death.roomUnknown");
                try
                {
                    var area = ServerAreaManager.Instance.GetArea(corpse.DeadPos);
                    if (area != null && area.Data != null)
                    {
                        roomName = RoomNameOf(area.Data.DataId, viewer);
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

                // 关闭时完全保持原样；开启时只改「自动报告尸体」的位置口径。
                if (AutoReportedFoundLocationEnabled && IsAutoReported(room, corpse))
                {
                    // 发现位置 = 原版尸体档案口径：RoomId = GetArea(DeviceInfo.Pos)（0.2.3 :319）。
                    string foundRoom = RoomNameAt(
                        corpse.DeviceInfo?.Pos,
                        LanguageText.T(viewer, "death.locationUnknown"),
                        viewer);
                    lines.Add(LanguageText.T(viewer, "death.line.found", name, when, causeText, foundRoom));
                    continue;
                }

                lines.Add(LanguageText.T(viewer, "death.line", name, when, roomName, causeText));
            }

            return lines;
        }

        /// <summary>自动报告尸体 = 自动进入调查、不是玩家手动按 E 报告。</summary>
        private static bool IsAutoReported(ServerGameRoom room, ServerCorpse corpse)
        {
            if (room == null || room.CorpseMetas == null || corpse == null)
            {
                return false;
            }

            if (!room.CorpseMetas.TryGetValue(corpse.ID, out var meta) || meta == null)
            {
                return false;
            }

            return meta.DiscoverdDone && !meta.IsReport;
        }

        /// <summary>把一个坐标反查成房间名；越界/取不到时用 fallback。</summary>
        private static string RoomNameAt(PosInfo pos, string fallback, int viewerId)
        {
            if (pos == null)
            {
                return fallback;
            }

            try
            {
                var area = ServerAreaManager.Instance.GetArea(pos);
                if (area != null && area.Data != null)
                {
                    return RoomNameOf(area.Data.DataId, viewerId);
                }
            }
            catch
            {
                // 贴边坐标会让 GetArea 抛异常；退回 fallback 即可。
            }

            return fallback;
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
            DeathCauseHint.Clear();
        }

        /// <summary>Player.OnDead 的 Prefix：只记录，不改变行为。</summary>
        [HarmonyPatch(typeof(ServerGamePlayer), nameof(ServerGamePlayer.OnDead))]
        internal static class DeathCauseHook
        {
            [HarmonyPrefix]
            private static void Prefix(ServerGamePlayer __instance, EDeathType type)
            {
                if (!FeatureLoader.Enabled<GameChatFeature>()) return;
                // 已经死过的玩家又被调用 OnDead（例如陷阱先死、后到的刀杀 400ms 回调）：
                // 不再重写死亡信息，避免把已记录的陷阱死因覆盖成“刀伤”。
                if (__instance == null || !__instance.IsAlive) return;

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
