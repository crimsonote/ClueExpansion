using Protocol;

namespace ClueDetail.Core.Language
{
    /// <summary>
    /// 按**查看者**语言解析游戏自带文本（活动名、特殊线索词条、人物占位）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 服务端只有一个 <c>Managers.Language</c>（房主本机语言），<c>Managers.GetText</c> 只服务当前加载的
    /// 那一份 <c>TextDic</c>。直接用它，同一行 <c>/clue</c> 就会把房主的语言和收件人的 <c>/lang</c>
    /// 语言混在一起。
    /// </para>
    /// <para>
    /// 本类**只读**：不写 <c>TextDic</c>、不改 <c>Managers.Language</c>、不碰 UI 或原版渲染。
    /// 活动名优先取 <see cref="LocalizationData"/>（编译进本程序集的静态表，含
    /// CHS / CHT / ENG / JPN / KOR 五列），缺列才回退 <c>Managers.GetText</c>（房主语言），
    /// 最后回退键名。
    /// </para>
    /// <para>
    /// 查看者语言经 <see cref="LanguageCatalog.Resolve"/> 得到：玩家 <c>/lang</c> 登记 →
    /// 房间语言 → 房主本机语言。
    /// </para>
    /// <para>
    /// 房间名表（<c>room.&lt;ERoomType&gt;</c>）来自 <b>0.1.18 的旧版 TextData 导出</b>，
    /// 个别名字可能与 0.2.x 官方不同；DefaultRoom / WaitingRoom / DarkRoom 没有导出值，
    /// 调用方回退 <c>Managers.GetText</c>。
    /// </para>
    /// </remarks>
    internal static class GameText
    {
        /// <summary>
        /// 查看者语言对应的 <see cref="LocalizationData"/> 列名。
        /// </summary>
        /// <remarks>
        /// 该表只有五列。ru / fr / es / pt-BR 在表里没有对应列，统一退英文
        /// （英文总比"中文混进非中文行"可读）；无法识别的语言同样退英文。
        /// </remarks>
        private static string ColumnOf(int viewerId)
        {
            string code = LanguageCodes.Normalize(LanguageCatalog.Resolve(viewerId));
            switch (code)
            {
                case "zh": return "CHS";
                case "zh-TW": return "CHT";
                case "ja": return "JPN";
                case "ko": return "KOR";
                case "en": return "ENG";
                default: return "ENG";
            }
        }

        /// <summary>
        /// 按查看者语言取一条游戏词条。
        /// </summary>
        /// <param name="key">游戏词条键，如 <c>WChat</c> / <c>WFusebox</c>。</param>
        /// <param name="viewerId">收件人的玩家 id（决定语言）。</param>
        /// <returns>本地化文本；三条路都取不到时返回键名本身。</returns>
        public static string Key(string key, int viewerId)
        {
            if (string.IsNullOrEmpty(key))
            {
                return string.Empty;
            }

            // 先查我们自己的词条表（房间名等）：有就按查看者语言直接返回，不再碰游戏表。
            if (LanguageText.TryT(viewerId, key, out string own))
            {
                return own;
            }

            string column = ColumnOf(viewerId);
            if (LocalizationData.Entries != null
                && LocalizationData.Entries.TryGetValue(key, out var entry)
                && entry != null
                && entry.TryGetValue(column, out string localized)
                && !string.IsNullOrEmpty(localized))
            {
                return localized;
            }

            // 静态表缺列（或本来就不是 W* 词条）⇒ 只能用房主语言。
            try
            {
                string text = Managers.GetText(key);
                return string.IsNullOrEmpty(text) || text == key ? key : text;
            }
            catch
            {
                return key;
            }
        }

        /// <summary>活动显示名（<see cref="EWhatType"/> 的数值）。0 = 未知，返回空串。</summary>
        public static string What(int what, int viewerId)
        {
            if (what <= 0)
            {
                return string.Empty;
            }

            return Key(((EWhatType)what).ToString(), viewerId);
        }

        /// <summary>人物占位「某人」：走我们自己的 lang 键，不读游戏表。</summary>
        public static string WhoSomeone(int viewerId)
        {
            return LanguageText.T(viewerId, "who.someone");
        }
    }
}
