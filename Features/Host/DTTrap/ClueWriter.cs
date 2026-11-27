using ClueDetail.Core;
using Protocol;
using ServerDevice = Server.Game.Device;
using ServerDeadlyTrickStage = Server.Game.DeadlyTrickStage;
using ServerGamePlayer = Server.Game.Player;
using ServerGameRoom = Server.Game.GameRoom;
using ServerWarp = Server.Game.Warp;

namespace ClueDetail.Features.Host.DTTrap
{
    /// <summary>破坏完成时的“黑 切断了电力”线索，以及黑洞传送线索。</summary>
    internal static class ClueWriter
    {
        /// <summary>
        /// 「黑 切断了电力」用的线索 id。
        /// </summary>
        /// <remarks>
        /// 0.1.x 用的是 66613（<c>BLACK_DESTROY_ID</c>），它让原版文本变成「销毁了证据」、
        /// 只有我们自己的 /clue 把它渲染成「切断了电力」。0.2.0 删了 66613：客户端
        /// <c>UI_ClueSubItem.IsValid</c>（:125196）认不出它 ⇒ 整张卡清空；
        /// 而「切断了电力」的原版角色线索就是 11037（<c>GetSpecialWhat</c> :38388-38397）。
        /// 所以改用 11037，卡面/文本都与本功能的意图一致。
        /// </remarks>
        private const int BlackSabotagePlayerId = ClueIds.SabotageId;

        /// <summary>在 3 秒武装完成时写一条黑方角色线索。</summary>
        internal static void RecordSabotage(TrapKind kind)
        {
            ServerDevice device = FindAnchorDevice(kind);
            if (device == null || device.ClueList == null)
            {
                global::ClueDetail.Core.Log.Warn(
                    $"DT陷阱[{Logic.KindName(kind)}] 找不到可挂线索的设备，破坏线索未写入。");
                return;
            }

            var room = ServerGameRoom.Instance;
            if (room == null)
            {
                return;
            }

            try
            {
                int now = Logic.NowInt;
                int limitTime = ClueMergeWindow.LimitTime(now);
                PropositionInfo exist = null;
                var list = device.ClueList;
                for (int i = 0; i < list.Count; i++)
                {
                    var x = list[i];
                    if (x == null || x.Destroyed || x.Time < limitTime)
                    {
                        continue;
                    }

                    if (x.PlayerId == BlackSabotagePlayerId
                        && UnknownFields.GetWhat(x) == (int)EWhatType.WFusebox)
                    {
                        exist = x;
                        break;
                    }
                }

                if (exist == null)
                {
                    var fresh = new PropositionInfo
                    {
                        PlayerId = BlackSabotagePlayerId,
                        Time = now,
                        RoomId = device.RoomID,
                    };

                    UnknownFields.SetWhat(fresh, (int)EWhatType.WFusebox);
                    list.Add(fresh);
                    room.Broadcast(new S_ADD_CLUE { DeviceId = device.ID, Info = fresh.Clone() });

                    global::ClueDetail.Core.Log.Info(
                        $"DT陷阱[{Logic.KindName(kind)}] 已写入破坏线索" +
                        $"（黑 / {now} 秒 / 设备 #{device.ID} / 房间 {device.RoomID}）。");
                }
                else
                {
                    var old = exist.Clone();
                    list.Remove(exist);
                    exist.Time = now;
                    list.Add(exist);

                    room.Broadcast(new S_REMOVE_CLUE { DeviceId = device.ID, Info = old });
                    room.Broadcast(new S_ADD_CLUE { DeviceId = device.ID, Info = exist.Clone() });

                    global::ClueDetail.Core.Log.Info(
                        $"DT陷阱[{Logic.KindName(kind)}] 30 秒窗口内已有黑方破坏线索，已更新时间。");
                }

                var black = Logic.FindBlackPlayer();
                if (black != null && black.Session != null)
                {
                    black.Session.Send(new S_LEFT_CLUE { RoleFace = true });
                }
            }
            catch (global::System.Exception ex)
            {
                global::ClueDetail.Core.Log.Exception(ex, "DT陷阱：写入破坏线索失败。");
            }
        }

        /// <summary>黑洞死亡时由我们拦下原版传送，需要手动补一条正常使用线索。</summary>
        internal static void RecordTeleport(ServerWarp warp, ServerGamePlayer player)
        {
            if (warp == null || player == null)
            {
                return;
            }

            try
            {
                warp.RecordLastUsingPlayer(player);
            }
            catch (global::System.Exception ex)
            {
                global::ClueDetail.Core.Log.Exception(ex, "DT陷阱：写入黑洞传送线索失败。");
            }
        }

        private static ServerDevice FindAnchorDevice(TrapKind kind)
        {
            switch (kind)
            {
                case TrapKind.Pond:
                    return FindPondAnchor();
                case TrapKind.Occult:
                    return FindOccultAnchor();
                default:
                    return Logic.FindWarpScience() ?? (ServerDevice)Logic.FindWarpMagic();
            }
        }

        private static ServerDevice FindPondAnchor()
        {
            var list = Logic.FindPondFishingDevices();
            if (list.Count == 0)
            {
                return Logic.FindPondStage();
            }

            if (!DTTrapFeature.NearestClue)
            {
                return list[0];
            }

            return Nearest(list, Logic.FindBear(TrapKind.Pond)) ?? (ServerDevice)list[0];
        }

        private static ServerDevice FindOccultAnchor()
        {
            var list = Logic.FindOccultCandles();
            if (list.Count == 0)
            {
                return Logic.FindOccultBook() ?? (ServerDevice)Logic.FindOccultStage();
            }

            if (!DTTrapFeature.NearestClue)
            {
                return list[0];
            }

            return NearestOccult(list, Logic.FindBear(TrapKind.Occult)) ?? (ServerDevice)list[0];
        }

        private static ServerDevice Nearest(System.Collections.Generic.List<Server.Game.Fishing> list, ServerDevice bear)
        {
            if (bear == null || bear.DeviceInfo == null || bear.DeviceInfo.Pos == null)
            {
                return list.Count > 0 ? list[0] : null;
            }

            ServerDevice best = null;
            float bestD = float.MaxValue;
            for (int i = 0; i < list.Count; i++)
            {
                var d = list[i];
                if (d == null || d.DeviceInfo == null || d.DeviceInfo.Pos == null)
                {
                    continue;
                }

                float dx = d.DeviceInfo.Pos.X - bear.DeviceInfo.Pos.X;
                float dy = d.DeviceInfo.Pos.Y - bear.DeviceInfo.Pos.Y;
                float dist = dx * dx + dy * dy;
                if (dist < bestD)
                {
                    bestD = dist;
                    best = d;
                }
            }

            return best;
        }

        private static ServerDevice NearestOccult(System.Collections.Generic.List<Server.Game.Occult> list, ServerDevice bear)
        {
            if (bear == null || bear.DeviceInfo == null || bear.DeviceInfo.Pos == null)
            {
                return list.Count > 0 ? list[0] : null;
            }

            ServerDevice best = null;
            float bestD = float.MaxValue;
            for (int i = 0; i < list.Count; i++)
            {
                var d = list[i];
                if (d == null || d.DeviceInfo == null || d.DeviceInfo.Pos == null)
                {
                    continue;
                }

                float dx = d.DeviceInfo.Pos.X - bear.DeviceInfo.Pos.X;
                float dy = d.DeviceInfo.Pos.Y - bear.DeviceInfo.Pos.Y;
                float dist = dx * dx + dy * dy;
                if (dist < bestD)
                {
                    bestD = dist;
                    best = d;
                }
            }

            return best;
        }
    }
}
