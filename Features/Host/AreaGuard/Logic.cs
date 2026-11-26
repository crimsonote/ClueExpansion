using System.Linq;
using Protocol;
using ServerArea = Server.Game.Area;
using ServerAreaManager = Server.Game.AreaManager;

namespace ClueDetail.Features.Host.AreaGuard
{
    /// <summary>AreaManager.GetArea 的只读安全查找。</summary>
    internal static class AreaGuardLogic
    {
        /// <summary>
        /// 复刻原版 GetArea 的网格换算，但先把坐标夹到合法范围；必要时朝地图中心
        /// 逐格找最近的非空格。找不到时返回 null，由调用方保留原异常。
        /// </summary>
        internal static ServerArea SafeLookup(ServerAreaManager am, PosInfo pos)
        {
            var map = Managers.Data?.MapData;
            var grid = Managers.Data?.MapArray;
            if (am == null || map == null || grid == null || am.Areas == null || am.Areas.Count == 0)
            {
                return null;
            }

            int rows = grid.Count;
            if (rows <= 0)
            {
                return am.Areas[0];
            }

            int x = (int)(pos.X / 224f) - (int)map.MapOffset.X;
            int y = (int)(pos.Y / 224f) - (int)map.MapOffset.Y;

            int cx = x < 0 ? 0 : (x >= rows ? rows - 1 : x);
            int rowLen = grid[cx].Count;
            if (rowLen <= 0)
            {
                return am.Areas[0];
            }

            int cy = y < 0 ? 0 : (y >= rowLen ? rowLen - 1 : y);
            int ctrX = (int)(map.MapSize.X / 2f);
            int ctrY = (int)(map.MapSize.Y / 2f);
            int budget = rows + rowLen + 8;

            for (int step = 0; step < budget; step++)
            {
                if (cx >= 0 && cx < rows && cy >= 0 && cy < grid[cx].Count)
                {
                    byte cell = grid[cx][cy];
                    if (cell != 0)
                    {
                        ServerArea found = am.Areas.FirstOrDefault(
                            a => a.Data != null && a.Data.Type == (ERoomType)cell);
                        if (found != null)
                        {
                            return found;
                        }
                    }
                }

                if (cx == ctrX && cy == ctrY)
                {
                    break;
                }

                cx += cx < ctrX ? 1 : (cx > ctrX ? -1 : 0);
                cy += cy < ctrY ? 1 : (cy > ctrY ? -1 : 0);
            }

            return am.Areas[0];
        }
    }
}
