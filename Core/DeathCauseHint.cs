using System.Collections.Generic;

namespace ClueDetail.Core
{
    /// <summary>
    /// 一次性死因提示：由真正导致死亡的机关在调用 <c>Player.OnDead</c> 前写入，
    /// 由 <c>GameChat.DeathReport</c> 在 OnDead Prefix 里消费。
    /// </summary>
    /// <remarks>
    /// 只服务“直接死因”，与 DeathPondPos / DeathWarp 等藏尸字段无关。
    /// 普通刀杀和黑自己的 Q 处决不会写提示，DeathReport 默认按刀伤处理。
    /// </remarks>
    internal static class DeathCauseHint
    {
        private static readonly Dictionary<int, string> Pending = new Dictionary<int, string>();

        internal static void Set(int playerId, string cause)
        {
            if (playerId <= 0 || string.IsNullOrEmpty(cause))
            {
                return;
            }

            Pending[playerId] = cause;
        }

        internal static string Consume(int playerId)
        {
            string cause;
            if (!Pending.TryGetValue(playerId, out cause))
            {
                return null;
            }

            Pending.Remove(playerId);
            return cause;
        }

        internal static void Clear()
        {
            Pending.Clear();
        }
    }
}
