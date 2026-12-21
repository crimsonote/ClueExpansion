namespace ClueDetail.Core.Language
{
    /// <summary>
    /// 命令与提示文本的本地化入口：把键交给 <see cref="LanguageCatalog"/>，按玩家语言取文本。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 词条存放在 <c>lang\&lt;code&gt;.json</c>（随插件提供）与
    /// <c>BepInEx\config\ClueDetail\lang\</c>（用户覆盖），加载顺序与回退规则见
    /// <see cref="LanguageCatalog"/>。
    /// </para>
    /// <para>
    /// 调用点一律写**字面量键**，<c>tools\check-language.ps1</c> 靠它核对"代码用到的键都存在"。
    /// 占位符写 <c>{0}</c>、<c>{1}</c>，按参数顺序填；富文本标签（如 <c>&lt;color&gt;</c>）
    /// 原样保留，不做转义。
    /// </para>
    /// <para>
    /// 同一玩家在不同模组里的语言由共享语言表统一（<see cref="LanguageBridge"/>）；
    /// 玩家没登记时依次回退房间语言、房主本机语言。
    /// </para>
    /// </remarks>
    internal static class LanguageText
    {
        /// <summary>按玩家登记的语言取文本并填占位符。</summary>
        public static string T(int playerId, string key, params object[] args)
        {
            return LanguageCatalog.T(playerId, key, args);
        }

        /// <summary>按已知语言（代码、枚举名、显示名或别名）取文本并填占位符。</summary>
        public static string T(string lang, string key, params object[] args)
        {
            return LanguageCatalog.T(lang, key, args);
        }

        /// <summary>没有玩家上下文时按房主本机语言取文本（少用；命令回执应传玩家 id）。</summary>
        public static string T(string key, params object[] args)
        {
            return LanguageCatalog.T(key, args);
        }

        /// <summary>
        /// 按玩家语言尝试取词条；取不到返回 false（不生成 <c>[missing:]</c>）。
        /// 用于「自己的表优先、缺了再回退游戏词条」的场合（如房间名）。
        /// </summary>
        public static bool TryT(int playerId, string key, out string text)
        {
            return LanguageCatalog.TryGet(playerId, key, out text);
        }
    }
}
