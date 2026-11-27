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
        /// 扫描结束后，把同房间（含合并组）其他设备的线索补发给扫描者。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 与 <c>ClueShare.ScanShareHook</c> 同形；本补丁只发给扫描者本人，
        /// 不改变原版 <c>Device.Scan</c> 的任何行为。
        /// </para>
        /// <para>
        /// ⚠️ 原版 <c>DeviceManager.Scan</c>（0.2.0 :216036-216042）只是个转发：旁观者直接跳过，
        /// <c>Device.Scan</c>（:215654-215676）自己还有两道早退（<c>Bubble != -1</c>、扫描次数用完）
        /// ⇒ **Postfix 一律会跑**。不在 <see cref="Scanned"/> 里复刻这两道门，就等于
        /// "点一下设备白拿整屋线索、还不扣次数"。
        /// </para>
        /// </remarks>
        [HarmonyPatch(typeof(ServerGameDeviceManager), "Scan", new[] { typeof(ServerGamePlayer), typeof(int) })]
        internal static class ScanHook
        {
            private static void Postfix(ServerGameDeviceManager __instance, ServerGamePlayer player, int id)
            {
                if (!FeatureLoader.Enabled<RoomScanFeature>()) return;
                if (__instance == null || player == null || player.PublicInfo == null || player.Session == null)
                {
                    return;
                }

                try
                {
                    Server.Game.Device scanned = FindDevice(__instance, id);
                    if (scanned == null || !Scanned(player, scanned))
                    {
                        return;
                    }

                    Expand(__instance, player, scanned);
                }
                catch (Exception ex)
                {
                    global::ClueDetail.Core.Log.Warn($"整房间线索补发失败：{ex.Message}");
                }
            }
        }

        /// <summary>原版这一趟是否**真的**发了 <c>S_SCAN_DEVICE</c>。</summary>
        /// <remarks>
        /// 判据全是原版方法自己的门，不猜：<c>Bubble != -1</c>（:215656-215659）、
        /// 旁观者（:216038）、扫描次数（:215660-215666）。活着的玩家扫成功后
        /// <c>InvestigatedDeviceIds</c> 一定有这个 id（首次成功时被 Add，重复扫本来就在）。
        /// </remarks>
        private static bool Scanned(ServerGamePlayer player, Server.Game.Device device)
        {
            if (device.DeviceInfo != null && device.DeviceInfo.Bubble != -1)
            {
                return false;
            }

            if (player.IsSpectator)
            {
                // 旁观者本来就扫不了；只有 SpectatorScan 把 IsSpectator 临时放开时才真扫过。
                return FeatureLoader.Enabled<ClueDetail.Features.Host.SpectatorScan.SpectatorScanFeature>();
            }

            if (player.IsAlive && !player.InvestigatedDeviceIds.Contains(device.ID))
            {
                return false;
            }

            return true;
        }

        /// <summary>把同一"房间"其他设备的线索逐条补发给扫描者。</summary>
        /// <remarks>
        /// <para>
        /// ⚠️ 下发方式（2026-11-27 修正）：**<c>S_ADD_CLUE</c> 不进界面**。0.2.0 的
        /// <c>PacketHandler.Handle_S_ADD_CLUE</c>（:57021-57029）只做 <c>ClueMirror.Add</c> +
        /// 刷新证据气泡；平板列表由 <c>Handle_S_ADD_MY_CLUES</c>（:57973-57981 →
        /// <c>ClueManager.AddClue</c>）与 <c>S_SCAN_DEVICE</c> 喂。只发前者的话一条都不会出现在列表里。
        /// 所以两条都发：
        /// </para>
        /// <list type="number">
        /// <item><c>S_ADD_CLUE</c>（带 <c>DeviceId</c>）先发 —— 客户端 ClueMirror 拿到设备号，
        /// ClueRender 的 <c>ClueMirrorHook</c> 顺手把「线索 → 设备」记准（活动卡面要用）；</item>
        /// <item><c>S_ADD_MY_CLUES</c> 汇总一条 —— 客户端逐条 <c>AddClue</c> 进列表。</item>
        /// </list>
        /// <para>
        /// 必须去重：<c>Handle_S_ADD_MY_CLUES</c> 没有 <c>AlreadyExistClue</c> 判重，
        /// 重复补发就会重复入列。这里按游戏自己的「已收到线索」表 <c>Player.ReceivedClues</c>
        /// 过滤并登记 —— 原版扫描也是在 :215671-215674 这么记的。
        /// </para>
        /// </remarks>
        private static void Expand(ServerGameDeviceManager dm, ServerGamePlayer player, Server.Game.Device scanned)
        {
            HashSet<int> rooms = RoomsFor(scanned.RoomID);
            var batch = new S_SCAN_DEVICE();
            int sent = 0;
            int devices = 0;

            for (int i = 0; i < dm.Objects.Count; i++)
            {
                Server.Game.Device device = dm.Objects[i];
                if (device == null || device.ID == scanned.ID)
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

                    // ⚠️ 不能拿 Player.ReceivedClues 当「跳过」判据：原版 Device.Scan 扫**任何**
                    // 设备都会把该设备的线索登记进去（:215671-215674）。玩家先扫过同房间另一台，
                    // 那些线索就已经在表里 ⇒ 这里全部被跳过、一条都补不出去（实机症状：只收到
                    // 当前设备的线索）。客户端 Handle_S_ADD_MY_CLUES → ClueManager.AddClue 自带
                    // AlreadyExistClue(playerId,roomId,time) 去重，重复发不会重复入列。

                    player.Session.Send(new S_ADD_CLUE
                    {
                        DeviceId = device.ID,
                        Info = info.Clone()
                    });
                    batch.InfoList.Add(info.Clone());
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

            if (batch.InfoList.Count > 0)
            {
                // ⚠️ 纯服务端：用原版 S_SCAN_DEVICE 让**原版客户端**把它显示到扫描面板，
                // 客户端不加任何补丁。TakeDeviceClue(:38490) 自己 AlreadyExistClue 去重，
                // 然后 ScanDevice 显示；每条线索的 S_ADD_CLUE 已在前面发过，ClueMirror 里
                // 有正确的 DeviceId，活动卡面按镜像反查。
                player.Session.Send(batch);
            }

            if (sent > 0)
            {
                global::ClueDetail.Core.Log.Info(
                    $"整房间线索：扫描设备={scanned.ID} 房间={scanned.RoomID}，补发 {sent} 条 / {devices} 台设备。");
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