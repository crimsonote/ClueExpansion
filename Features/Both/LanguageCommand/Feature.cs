using ClueDetail.Core;

namespace ClueDetail.Features.Both.LanguageCommand
{
    /// <summary>
    /// 聊天框 <c>/lang</c> 命令：查看 / 设置跨模组共享的玩家语言表。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 语言表放在 <c>AppDomain</c> 数据槽 <c>DT.LanguageHub</c> 里（见 <c>Core/Language/LanguageBridge.cs</c>），
    /// 与 DT_Tools、HideAndSeek 共用同一份数据；本模块不引用它们的程序集。
    /// 数据格式与命令口径的唯一约定是 DT_Tools 的 <c>docs/语言表约定.md</c>。
    /// </para>
    /// <para>
    /// 聊天入口只处理三条：<c>/lang</c>（查看）、<c>/lang &lt;语言&gt;</c>（设置自己）、
    /// <c>/lang set &lt;玩家&gt; &lt;语言&gt;</c>（仅房主）。其余子命令回一句提示，指向 WebUI 命令。
    /// </para>
    /// <para>
    /// ⚠️ 三个模组都可能拦截同一条聊天：处理前用 <c>senderId:原始文本</c> 作为 token 去重
    /// （<see cref="LanguageBridge.TryClaim"/>），已属于其它模组就**让路不吞**。
    /// 正确性依赖去重，不依赖 Harmony 优先级。
    /// </para>
    /// <para>
    /// 目录归 <c>Both</c>：语言表是双端共享的数据槽；目前唯一的补丁挂在房主侧聊天入口，
    /// 所以 <c>side</c> 标 <c>Host</c>（<c>side</c> 只用于文档与界面，没有运行时语义）。
    /// </para>
    /// </remarks>
    [PatchFeature(
        "LanguageCommand",
        "聊天框 /lang 命令：查看自己的语言与房间语言；/lang <语言> 设置自己；/lang set <玩家> <语言> 由房主调整他人。其余子命令提示改用 WebUI 命令。语言表经 AppDomain 数据槽 DT.LanguageHub 与其它模组共享，重复消息按同一 token 去重。",
        defaultEnabled: true,
        side: FeatureSide.Host)]
    internal partial class LanguageCommandFeature
    {
        /// <summary>本模块在共享表与去重记录里的名字。三个模组各用自己的名字。</summary>
        internal const string ModId = "ClueDetail";
    }
}
