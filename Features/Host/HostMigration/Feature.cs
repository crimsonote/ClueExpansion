using ClueDetail.Core;

namespace ClueDetail.Features.Host.HostMigration
{
    /// <summary>
    /// 房主侧：房主迁移时优先让装有本模块的玩家接任。
    /// </summary>
    /// <remarks>
    /// 所有客户端（含未装本模块的原版客户端）都按同一条选举路径读取快照：
    /// <c>StateSnapshot.Players</c> → <c>MigrationOrchestrator.ComputeSuccessor</c>
    /// （0.2.5 <c>Server.Game/MigrationOrchestrator.cs:73-96</c>）。
    /// 因此只在旧房主序列化快照前对玩家列表做稳定分区：支持者在前，其余玩家保持原相对顺序。
    /// 不新增协议字段；支持者由 <c>CdHello</c> 登记，未装本模块的一端不会发 hello，自动回退原版顺序。
    /// </remarks>
    [PatchFeature(
        "HostMigration",
        "房主迁移时优先让已安装并启用 ClueDetail 的玩家接任新房主；所有客户端读取同一份重排后的快照，无支持者或旧房主未装本模块时保持原版顺序。DT WebConsole 可用 cd_host_migration_top 手工置顶指定玩家（持续到下一次迁移或取消/更新）。",
        defaultEnabled: true,
        side: FeatureSide.Host)]
    internal partial class HostMigrationFeature
    {
    }
}
