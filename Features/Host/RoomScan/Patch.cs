using System;
using System.Collections.Generic;
using ClueDetail.Core;
using HarmonyLib;
using Protocol;
using ServerGameDeviceManager = Server.Game.DeviceManager;
using ServerGamePlayer = Server.Game.Player;

namespace ClueDetail.Features.Host.RoomScan
{
    internal partial class RoomScanFeature
    {
        /// <summary>
        /// 扫描成功后，把同房间（含合并组）其他设备的线索补发给扫描者。
        /// </summary>
        /// <remarks>
        /// 与 <c>ClueShare.ScanShareHook</c> 同形；本补丁只发给扫描者本人，
        /// 不改变原版 <c>Device.Scan</c> 的任何行为。
        /// </remarks>
        [HarmonyPatch(typeof(ServerGameDeviceManager), "Scan", new[] { typeof(ServerGamePlayer), typeof(int) })]
        internal static class ScanHook
        {
            private static void Postfix(ServerGameDeviceManager __instance, ServerGamePlayer player, int id)
            {
                if (!FeatureLoader.Enabled<RoomScanFeature>())
                {
                    return;
                }

                if (!RoomState.HostBroadcast)
                {
                    return;
                }

                if (__instance == null || player == null || player.PublicInfo == null || player.Session == null)
                {
                    return;
                }

                try
                {
                    Expand(__instance, player, id);
                }
                catch (Exception ex)
                {
                    global::ClueDetail.Core.Log.Warn($"整房间线索补发失败：{ex.Message}");
                }
            }
        }

        /// <summary>把同一"房间"其他设备的线索逐条单发给扫描者。</summary>
        private static void Expand(ServerGameDeviceManager dm, ServerGamePlayer player, int scannedId)
        {
            Server.Game.Device scanned = FindDevice(dm, scannedId);
            if (scanned == null)
            {
                return;
            }

            HashSet<int> rooms = RoomsFor(scanned.RoomID);
            int sent = 0;
            int devices = 0;

            for (int i = 0; i < dm.Objects.Count; i++)
            {
                Server.Game.Device device = dm.Objects[i];
                if (device == null || device.ID == scannedId)
                {
                    continue;
                }

                if (!rooms.Contains(device.RoomID) || device.ClueList == null)
                {
                    continue;
                }

                bool any = false;
                for (int j = 0; j < device.ClueList.Count; j++)
                {
                    PropositionInfo info = device.ClueList[j];
                    if (info == null)
                    {
                        continue;
                    }

                    if (!IncludeDestroyed.Value && info.Destroyed)
                    {
                        continue;
                    }

                    if (!IncludeRoleClues.Value && ClueIds.IsRoleClue(info.PlayerId))
                    {
                        continue;
                    }

                    player.Session.Send(new S_ADD_CLUE
                    {
                        DeviceId = device.ID,
                        Info = info.Clone()
                    });
                    sent++;
                    any = true;
                }

                if (any)
                {
                    devices++;
                    // /clue 的逐人表只在扫描时登记；补发必须同步登记，否则存活者查不到。
                    ClueDetail.Features.Host.GameChat.GameChatFeature.RememberShared(player, device.ID);
                }
            }

            if (sent > 0)
            {
                global::ClueDetail.Core.Log.Info(
                    $"整房间线索：扫描设备={scannedId} 房间={scanned.RoomID}，补发 {sent} 条 / {devices} 台设备。");
            }
        }

        private static Server.Game.Device FindDevice(ServerGameDeviceManager dm, int id)
        {
            for (int i = 0; i < dm.Objects.Count; i++)
            {
                Server.Game.Device device = dm.Objects[i];
                if (device != null && device.ID == id)
                {
                    return device;
                }
            }

            return null;
        }

        /// <summary>被扫描设备所属"房间"：同 RoomID + 配置里的合并组。</summary>
        private static HashSet<int> RoomsFor(int roomId)
        {
            var rooms = new HashSet<int> { roomId };
            Dictionary<int, int> groups = ParseMergedRooms();
            if (groups.Count == 0 || !groups.TryGetValue(roomId, out int group))
            {
                return rooms;
            }

            foreach (KeyValuePair<int, int> pair in groups)
            {
                if (pair.Value == group)
                {
                    rooms.Add(pair.Key);
                }
            }

            return rooms;
        }

        /// <summary>把 <c>A,B;C,D</c> 解析成「房间 → 组号」。</summary>
        private static Dictionary<int, int> ParseMergedRooms()
        {
            var map = new Dictionary<int, int>();
            string raw = MergedRooms != null ? MergedRooms.Value : null;
            if (string.IsNullOrWhiteSpace(raw))
            {
                return map;
            }

            string[] groups = raw.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int g = 0; g < groups.Length; g++)
            {
                string[] parts = groups[g].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < parts.Length; i++)
                {
                    if (int.TryParse(parts[i].Trim(), out int roomId))
                    {
                        map[roomId] = g;
                    }
                }
            }

            return map;
        }
    }
}
