using Protocol;
using ServerDevice = Server.Game.Device;
using ServerGamePlayer = Server.Game.Player;

namespace ClueDetail.Features.Host.DTTrap
{
    /// <summary>
    /// 一只伪装成小熊的服务端陷阱破坏点。
    /// </summary>
    /// <remarks>
    /// 与现有 <c>ShadowSabotage.BreakerDevice</c> 同型：设备类型报 <c>Summon</c> 以复用小熊外观，
    /// <c>StateList</c> 固定 2 槽（[0] 外观 0/2，[1] 假主人）。
    /// 本功能**不**把熊放进 <c>AreaInfo</c>，而是只向黑定向发送 <c>S_SPAWN_DEVICE</c>，
    /// 因此未装本模块的客户端和其他玩家都看不到它。
    /// </remarks>
    internal sealed class TrapDevice : ServerDevice
    {
        public TrapKind Kind { get; private set; }

        public TrapDevice(TrapKind kind, int deviceId, float posX, float posY)
        {
            Kind = kind;

            var data = new Data.DeviceData
            {
                DataId = deviceId,
                DeviceType = EDeviceType.Summon,
                Pos = new PosInfo { X = posX, Y = posY },

                // 不参与原版线索系统；线索由本功能在武装完成时自己写。
            };

            SetInfo(data);

            DeviceInfo.StateList.Clear();
            DeviceInfo.StateList.Add(0);
            DeviceInfo.StateList.Add(0);
        }

        public override void Interact(ServerGamePlayer player, global::Packet pkt)
        {
            Logic.OnInteract(this, player);
        }
    }
}
