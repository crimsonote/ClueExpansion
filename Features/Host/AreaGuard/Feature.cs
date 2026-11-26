using ClueDetail.Core;

namespace ClueDetail.Features.Host.AreaGuard
{
    /// <summary>
    /// 地图查找兜底：修正 <c>AreaManager.GetArea</c> 在贴边坐标越界时抛异常，
    /// 避免尸体生成中断死亡流程。
    /// </summary>
    /// <remarks>
    /// 根因与锚点见 <c>HideAndSeek/Features/System/AreaGuardFeature.cs</c>：
    /// 原版 <c>GetArea(PosInfo)</c> 直接访问 <c>MapArray[x][y]</c>，没有边界检查；
    /// 地图边缘尸体构造的 ±100 探针越界后会抛 <c>ArgumentOutOfRangeException</c>，
    /// 把 <c>Player.OnDead</c> 拦腰截断成“半死”。
    /// 本功能只在异常路径兜底，正常路径零改动。
    /// </remarks>
    [PatchFeature(
        "ClueAreaGuard",
        "地图查找兜底：修正 AreaManager.GetArea 在贴边坐标越界时抛异常，避免尸体生成中断死亡流程。",
        defaultEnabled: true,
        side: FeatureSide.Host)]
    internal partial class AreaGuardFeature
    {
    }
}
