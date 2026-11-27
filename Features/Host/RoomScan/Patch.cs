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

        /// <summary>把同一"房间"（含合并组）的线索汇总成一条 <c>S_SCAN_DEVICE</c> 补发给扫描者。</summary>
        /// <remarks>
        /// <para>
        /// 为什么是这个包（2026-11-27 定案，纯服务端）：扫描面板只认 <c>S_SCAN_DEVICE</c>。
        /// 客户端的 <c>Handle_S_SCAN_DEVICE</c>（0.2.0 :58118-58122）→ <c>ClueManager.TakeDeviceClue</c>
        /// （:38490-38500）→ <c>TabletManager.ScanDevice</c>（:45790-45802）→
        /// <c>UI_ScannerPopup.ShowDeviceClue</c>（:64138-64146）播卡片；
        /// <c>S_ADD_CLUE</c> 那条路（<c>Handle_S_ADD_CLUE</c> :57021-57029）只写 <c>ClueMirror</c>
        /// 与证据气泡，**不进任何界面**；<c>S_ADD_MY_CLUES</c> 只进平板列表、也不进扫描面板。
        /// </para>
        /// <para>
        /// <c>ScanDevice</c> 是**替换**语义（先 <c>ClearFeed</c> 再照传进来的列表重播），不是追加
        /// ⇒ 补发包必须把被测设备自己也带上凑成"整屋"，否则第二次播报会把原版刚播的当前设备线索清掉。
        /// 去重不用我们做：<c>TakeDeviceClue</c> 里 <c>AlreadyExistClue</c>（:38521-38529）按
        /// 「玩家:时间:房间」判重，重复发不会在平板列表里出现两条。
        /// </para>
        /// <para>
        /// 逐条 <c>S_ADD_CLUE</c> 仍然只发给"别的设备"：它的唯一作用是让活动卡面能按
        /// 「线索 → 设备」反查；被测设备的线索原版扫描/广播已经写过 <c>ClueMirror</c>，
        /// 而 <c>ClueMirror.Add</c>（:231169-231177）是追加语义，重复发会留重复条目。
        /// </para>
        /// </remarks>
        private static void Expand(ServerGameDeviceManager dm, ServerGamePlayer player, Server.Game.Device scanned)
        {
            HashSet<int> rooms = RoomsFor(scanned.RoomID);
            var batch = new S_SCAN_DEVICE();

            // ① 被测设备自己：**必须**一起放进补发包。
            //    0.2.0 的 TabletManager.ScanDevice（:45790-45802）是**替换**语义：
            //    Scanner.ShowDeviceClue(infos) → UI_ScannerPopup.ShowDeviceClue（:64138-64146）
            //    先 ClearFeed 再按传进来的 list 重播卡片，不追加。原版那条 S_SCAN_DEVICE
            //    已经把被测设备的线索播了一遍，我们这条一到就会 ClearFeed 覆盖它
            //    ⇒ 补发包里少了被测设备，面板反而会「凭空少掉当前设备的线索」。
            //    这里不发它的 S_ADD_CLUE：ClueMirror.Add（:231169-231177）是**追加**语义，
            //    原版扫描/广播已经写过，重复发会在镜像里留重复条目。原版规则只有「未销毁」（:215670），照抄。
            int scannedCount = Collect(player, scanned, true, false, batch);

            // ② 同房间（含合并组）其他设备：逐条 S_ADD_CLUE 先喂 ClueMirror / 「线索 → 设备」表
            //    （活动卡面要靠它），再统一进补发包，由客户端 TakeDeviceClue（:38490-38500）
            //    走一次 ScanDevice 把整屋线索显示到扫描面板 + AddClue 进平板列表。
            int shared = 0;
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

                int count = Collect(player, device, false, true, batch);
                if (count > 0)
                {
                    devices++;
                    shared += count;
                    // /clue 的逐人表只在扫描时登记；补发必须同步登记，否则存活者查不到。
                    ClueDetail.Features.Host.GameChat.GameChatFeature.RememberShared(player, device.ID);
                }
            }

            // 没有任何"别的设备"的线索时一个包都不补发 —— 否则等于把原版那条 S_SCAN_DEVICE
            // 重播一遍（两次 cutscene + 一次闪烁），却什么也没多给。
            if (shared == 0)
            {
                return;
            }

            // 被测设备也登记一次 /clue 的逐人表（AddRow 按「玩家:时间:房间」入表，幂等）。
            if (scannedCount > 0)
            {
                ClueDetail.Features.Host.GameChat.GameChatFeature.RememberShared(player, scanned.ID);
            }

            // ⚠️ 纯服务端：用原版 S_SCAN_DEVICE 让**原版客户端**把它显示到扫描面板，
            // 客户端不加任何补丁。Handle_S_SCAN_DEVICE（:58118-58122）→ TakeDeviceClue（:38490）
            // 自己 AlreadyExistClue 去重后 AddClue 进平板列表。
            player.Session.Send(batch);

            global::ClueDetail.Core.Log.Info(
                $"整房间线索：扫描设备={scanned.ID} 房间={scanned.RoomID}，补发 {shared} 条 / {devices} 台设备" +
                $"（另含本设备 {scannedCount} 条，凑成一条整屋 S_SCAN_DEVICE）。");
        }

        /// <summary>把一台设备的线索装进补发包，返回装了几条。</summary>
        /// <remarks>
        /// <paramref name="sendPerClue"/> 为真时同时逐条发 <c>S_ADD_CLUE</c>（带 <c>DeviceId</c>）——
        /// 客户端 <c>Handle_S_ADD_CLUE</c>（:57021-57029）只写 <c>ClueMirror</c> 与证据气泡、**不进界面**，
        /// 所以它只用来让活动卡面按「线索 → 设备」反查，真正的界面内容只由那条 <c>S_SCAN_DEVICE</c> 决定。
        /// </remarks>
        private static int Collect(ServerGamePlayer player, Server.Game.Device device, bool isScanned, bool sendPerClue, S_SCAN_DEVICE batch)
        {
            if (device == null || device.ClueList == null)
            {
                return 0;
            }

            int count = 0;
            for (int i = 0; i < device.ClueList.Count; i++)
            {
                PropositionInfo info = device.ClueList[i];
                if (info == null || !Accepted(info, isScanned))
                {
                    continue;
                }

                if (sendPerClue)
                {
                    player.Session.Send(new S_ADD_CLUE
                    {
                        DeviceId = device.ID,
                        Info = info.Clone()
                    });
                }

                batch.InfoList.Add(info.Clone());
                count++;
            }

            return count;
        }

        /// <summary>这条线索要不要进补发包。</summary>
        /// <remarks>
        /// 被测设备自己：原版 <c>S_SCAN_DEVICE</c> 的筛法只有「未销毁」（0.2.0 :215670），
        /// 必须照抄 —— 否则第二次 <c>ScanDevice</c> 会用一个比原版**更少**的列表把面板覆盖掉
        /// （例：用户把 <see cref="IncludeRoleClues"/> 关掉，被测设备上那两条角色线索就从面板里消失）。
        /// 别的设备才按配置筛。
        /// </remarks>
        private static bool Accepted(PropositionInfo info, bool isScanned)
        {
            if (isScanned && !info.Destroyed)
            {
                return true;
            }

            if (!IncludeDestroyed.Value && info.Destroyed)
            {
                return false;
            }

            if (!IncludeRoleClues.Value && ClueIds.IsRoleClue(info.PlayerId))
            {
                return false;
            }

            return true;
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