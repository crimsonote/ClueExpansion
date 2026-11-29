using System.Collections.Generic;
using Protocol;
using ServerAreaManager = Server.Game.AreaManager;

namespace ClueDetail.Features.Host.TapeGuard
{
    /// <summary>
    /// 磁带过滤的具体判定。只处理 <c>C_TAPE.SnapShots</c> 的副本。
    /// </summary>
    internal static class TapeGuardLogic
    {
        /// <summary>
        /// 过滤一次上传的磁带。异常时保留原包（放行）。
        /// </summary>
        /// <param name="pkt">客户端上传的磁带包。</param>
        internal static void Sanitize(C_TAPE pkt)
        {
            if (pkt == null || pkt.SnapShots == null || pkt.SnapShots.Count == 0)
            {
                return;
            }

            try
            {
                bool discard = TapeGuardFeature.IsDiscard;
                var known = CollectKnownDeviceIds();
                var badDevices = new HashSet<int>();
                var kept = new List<SnapShot>(pkt.SnapShots.Count);
                int dropped = 0;

                for (int i = 0; i < pkt.SnapShots.Count; i++)
                {
                    var shot = pkt.SnapShots[i];
                    if (shot == null)
                    {
                        dropped++;
                        continue;
                    }

                    if (!IsKnownType(shot.Type))
                    {
                        dropped++;
                        continue;
                    }

                    if (!TryGetDeviceId(shot, out int deviceId))
                    {
                        dropped++;      // 设备帧但结构缺失：Add 没有 Device / Modify 没有 Info
                        continue;
                    }

                    if (deviceId != 0 && !known.Contains(deviceId))
                    {
                        if (discard)
                        {
                            badDevices.Add(deviceId);
                            dropped++;
                            continue;
                        }

                        // Rewrite：保留该设备快照，交给回放端跳过；不在这里丢帧。
                    }

                    kept.Add(shot);
                }

                // 同一台坏设备的 Add/Modify/Remove 一起剔除。
                if (badDevices.Count > 0)
                {
                    for (int i = kept.Count - 1; i >= 0; i--)
                    {
                        if (TryGetDeviceId(kept[i], out int id) && badDevices.Contains(id))
                        {
                            kept.RemoveAt(i);
                        }
                    }
                }

                if (kept.Count == pkt.SnapShots.Count)
                {
                    return;
                }

                if (TapeGuardFeature.ShouldLog)
                {
                    global::ClueDetail.Core.Log.Warn(
                        $"磁带过滤：剔除 {pkt.SnapShots.Count - kept.Count} 帧（不可信设备 {badDevices.Count} 个，模式 {(discard ? "Discard" : "Rewrite")}）。");
                }

                pkt.SnapShots.Clear();
                pkt.SnapShots.AddRange(kept);
            }
            catch (global::System.Exception ex)
            {
                global::ClueDetail.Core.Log.Exception(ex, "磁带过滤失败，保留原包。");
            }
        }

        /// <summary>
        /// 收集“可信设备 ID”：本局静态设备表 + 服务端当前区域设备表。
        /// </summary>
        private static HashSet<int> CollectKnownDeviceIds()
        {
            var set = new HashSet<int>();

            if (Managers.Data != null && Managers.Data.DeviceDic != null)
            {
                foreach (int key in Managers.Data.DeviceDic.Keys)
                {
                    set.Add(key);
                }
            }

            var areaManager = ServerAreaManager.Instance;
            if (areaManager != null && areaManager.Areas != null)
            {
                foreach (var area in areaManager.Areas)
                {
                    if (area?.Info?.DeviceInfos == null)
                    {
                        continue;
                    }

                    foreach (var device in area.Info.DeviceInfos)
                    {
                        if (device != null)
                        {
                            set.Add(device.DeviceId);
                        }
                    }
                }
            }

            return set;
        }

        /// <summary>快照类型是否在枚举范围内。</summary>
        private static bool IsKnownType(ESnapShotType type)
        {
            int value = (int)type;
            return value >= 0 && value <= (int)ESnapShotType.EmoteShot;
        }

        /// <summary>
        /// 取快照引用的设备 ID；非设备帧返回 0；设备帧结构缺失返回 false。
        /// </summary>
        private static bool TryGetDeviceId(SnapShot shot, out int deviceId)
        {
            deviceId = 0;
            switch (shot.Type)
            {
                case ESnapShotType.AddShot:
                    if (shot.Add?.Device == null)
                    {
                        return false;
                    }

                    deviceId = shot.Add.Device.DeviceId;
                    return true;

                case ESnapShotType.ModifyShot:
                    if (shot.Modify?.Info == null)
                    {
                        return false;
                    }

                    deviceId = shot.Modify.Info.DeviceId;
                    return true;

                case ESnapShotType.RemoveShot:
                    if (shot.Remove == null)
                    {
                        return false;
                    }

                    deviceId = shot.Remove.DeviceId;
                    return true;

                default:
                    return true;
            }
        }
    }
}
