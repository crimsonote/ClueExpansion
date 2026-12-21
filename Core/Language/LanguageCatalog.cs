using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using BepInEx;
using DummyClient;
using Steamworks;

namespace ClueDetail.Core.Language
{
    /// <summary>
    /// 语言词条目录：加载内置表与外部 JSON，按玩家语言查文本。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>加载顺序</b>（后者覆盖前者）：
    /// </para>
    /// <list type="number">
    /// <item>内置默认：本文件里的最小表，保证外部文件全丢时仍有最基本的文案；</item>
    /// <item>随插件提供的 <c>lang\&lt;code&gt;.json</c>（csproj 复制到输出目录）；</item>
    /// <item>用户覆盖 <c>BepInEx\config\ClueDetail\lang\&lt;code&gt;.json</c>；</item>
    /// <item><c>lang\custom\*.json</c>：插件目录与配置目录各扫一份，按文件名排序，
    /// 配置目录在后（所以用户的文件最后生效）。自定义文件靠 <c>language</c> 字段归类。</item>
    /// </list>
    /// <para>
    /// <b>回退</b>：请求的语言 → 基础语言（<c>zh-TW → zh</c>）→ 中文（源文）→ 英文 →
    /// <c>[missing:键]</c>。中文是原文，所以排在英文之前。占位符用
    /// <see cref="string.Format(IFormatProvider, string, object[])"/>（<c>{0}</c>、<c>{1}</c>…），
    /// 富文本标签（如 <c>&lt;color&gt;</c>）原样保留、不转义。
    /// </para>
    /// <para>
    /// <b>线程</b>：加载在锁内一次性完成，之后表只读；查询可以来自任意线程。
    /// </para>
    /// </remarks>
    internal static class LanguageCatalog
    {
        /// <summary>缺词条时返回的前缀；完整结果是 <c>[missing:键]</c>。</summary>
        private const string MissingPrefix = "[missing:";

        /// <summary>
        /// 语言代码 → (键 → 文本)。加载完成后整体替换（不在旧表上原地改），
        /// 所以并发查询看到的总是一份完整的表。代码不区分大小写。
        /// </summary>
        private static Dictionary<string, Dictionary<string, string>> _tables =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        private static readonly object Gate = new object();
        private static bool _loaded;

        /// <summary>
        /// 内置最小表。**只放最基本、丢了就没法看的文案**；完整词条在 lang\*.json。
        /// 每个键都必须有中文条目：中文是源文，也是回退链的最终兜底之一。
        /// </summary>
        private static readonly Dictionary<string, Dictionary<string, string>> BuiltIn =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
            {
                {
                    "zh",
                    new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        { "common.notSet", "未设置" },
                        { "common.available", "可用：{0}" },
                        { "common.unsupported", "不支持的语言：{0}" },
                        { "common.playerNotFound", "未找到玩家：{0}" },
                    }
                },
                {
                    "en",
                    new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        { "common.notSet", "not set" },
                        { "common.available", "Available: {0}" },
                        { "common.unsupported", "Unsupported language: {0}" },
                        { "common.playerNotFound", "Player not found: {0}" },
                    }
                },
            };

        /// <summary>按玩家语言取文本并填占位符。</summary>
        public static string T(int playerId, string key, params object[] args)
        {
            return T(Resolve(playerId), key, args);
        }

        /// <summary>按已知语言取文本并填占位符。</summary>
        public static string T(string lang, string key, params object[] args)
        {
            if (string.IsNullOrEmpty(key))
            {
                return string.Empty;
            }

            EnsureLoaded();

            string code = LanguageCodes.Normalize(lang);
            string text = ResolveText(code, key);

            if (text == null)
            {
                return MissingPrefix + key + "]";
            }

            return FormatText(text, args);
        }

        /// <summary>没有玩家上下文（如纯逻辑层兜底）时用房主本机语言。</summary>
        public static string T(string key, params object[] args)
        {
            return T(HostLanguage(), key, args);
        }

        /// <summary>
        /// 按玩家语言尝试取一条词条（同样的回退：请求语言 → 基础语言 → 中文 → 英文），
        /// 取不到返回 false 而不生成 <c>[missing:]</c> 占位。供「有就用自己的、没有就用游戏词条」的场景使用。
        /// </summary>
        public static bool TryGet(int playerId, string key, out string text)
        {
            return TryGet(Resolve(playerId), key, out text);
        }

        /// <summary>按已知语言尝试取一条词条；取不到返回 false。</summary>
        public static bool TryGet(string lang, string key, out string text)
        {
            text = null;
            if (string.IsNullOrEmpty(key))
            {
                return false;
            }

            EnsureLoaded();

            string code = LanguageCodes.Normalize(lang);
            text = ResolveText(code, key);
            return !string.IsNullOrEmpty(text);
        }

        /// <summary>
        /// 玩家语言：登记值 → 房间语言 → 房主本机语言。
        /// </summary>
        public static string Resolve(int playerId)
        {
            string code = LanguageBridge.Get(playerId);
            if (string.IsNullOrEmpty(code))
            {
                code = RoomLanguage();
            }

            if (string.IsNullOrEmpty(code))
            {
                code = HostLanguage();
            }

            return code;
        }

        /// <summary>
        /// 原版房间语言（已规范化）；不在大厅、值为 ANY 或无法识别时返回 null。
        /// </summary>
        /// <remarks>
        /// 读 Steam 大厅数据键 <c>lang</c>：键名常量在
        /// <c>DummyClient/SteamLobbyManager.cs:20</c>（0.2.3），读取方式与游戏自己的
        /// <c>SteamMatchmaking.GetLobbyData</c> 相同。只在主线程调用（Steamworks API）。
        /// </remarks>
        public static string RoomLanguage()
        {
            try
            {
                SteamLobbyManager lobby = Managers.Network?.Lobby;
                if (lobby == null || lobby.LobbyId == CSteamID.Nil)
                {
                    return null;
                }

                string raw = SteamMatchmaking.GetLobbyData(lobby.LobbyId, SteamLobbyManager.LOBBY_DATA_LANG_KEY)
                             ?? string.Empty;
                if (raw.Length == 0 || raw.Equals("ANY", StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                return LanguageCodes.Normalize(raw);
            }
            catch (Exception ex)
            {
                Log.Warn($"读取房间语言失败（{ex.Message}）。");
                return null;
            }
        }

        /// <summary>房主本机语言（游戏当前语言）；取不到返回 null。</summary>
        public static string HostLanguage()
        {
            try
            {
                return LanguageCodes.FromELanguage(Managers.Language)?.Code;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>丢弃已加载的表，下次查询时重新从磁盘读取（供将来的 /lang reload 用）。</summary>
        public static void Reload()
        {
            lock (Gate)
            {
                _loaded = false;
            }
        }

        // ══════════════════ 加载 ══════════════════

        private static void EnsureLoaded()
        {
            if (_loaded)
            {
                return;
            }

            lock (Gate)
            {
                if (_loaded)
                {
                    return;
                }

                var tables = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
                foreach (var pair in BuiltIn)
                {
                    Merge(tables, pair.Key, pair.Value);
                }

                string pluginLang = PluginLangDir();
                string configLang = ConfigLangDir();

                LoadDirectory(tables, pluginLang);
                LoadDirectory(tables, configLang);
                LoadCustom(tables, Path.Combine(pluginLang, "custom"));
                LoadCustom(tables, Path.Combine(configLang, "custom"));

                _tables = tables;                    // 整份替换：读取方不会看到半张表
                _loaded = true;
            }
        }

        /// <summary>加载目录下全部 <c>*.json</c>，文件名（不含扩展名）即语言代码。</summary>
        private static void LoadDirectory(Dictionary<string, Dictionary<string, string>> tables, string dir)
        {
            string[] files = ListFiles(dir);
            for (int i = 0; i < files.Length; i++)
            {
                string expected = Path.GetFileNameWithoutExtension(files[i]);
                LangFile file = LangFile.Load(files[i]);
                if (file == null)
                {
                    continue;
                }

                string declared = LanguageCodes.Normalize(file.Language) ?? file.Language;
                if (!string.IsNullOrEmpty(declared)
                    && !string.Equals(declared, expected, StringComparison.OrdinalIgnoreCase))
                {
                    Log.Warn(
                        $"语言文件 {Path.GetFileName(files[i])} 声明 language=\"{file.Language}\" " +
                        $"与文件名 {expected} 不一致，按文件名加载。");
                }

                Merge(tables, expected, file.Entries);
            }
        }

        /// <summary>加载自定义目录：语言必须由文件里的 <c>language</c> 字段声明。</summary>
        private static void LoadCustom(Dictionary<string, Dictionary<string, string>> tables, string dir)
        {
            string[] files = ListFiles(dir);
            for (int i = 0; i < files.Length; i++)
            {
                LangFile file = LangFile.Load(files[i]);
                if (file == null)
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(file.Language))
                {
                    Log.Warn($"自定义语言文件 {Path.GetFileName(files[i])} 缺少 language 字段，已跳过。");
                    continue;
                }

                string code = LanguageCodes.Normalize(file.Language) ?? file.Language.Trim();
                Merge(tables, code, file.Entries);
            }
        }

        /// <summary>目录下的 json 文件，按文件名排序；目录不存在时返回空数组。</summary>
        private static string[] ListFiles(string dir)
        {
            try
            {
                if (!Directory.Exists(dir))
                {
                    return Array.Empty<string>();
                }

                string[] files = Directory.GetFiles(dir, "*.json");
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                return files;
            }
            catch (Exception ex)
            {
                Log.Warn($"枚举语言目录 {dir} 失败（{ex.Message}）。");
                return Array.Empty<string>();
            }
        }

        private static void Merge(
            Dictionary<string, Dictionary<string, string>> tables, string code,
            Dictionary<string, string> entries)
        {
            if (tables == null || string.IsNullOrEmpty(code) || entries == null)
            {
                return;
            }

            if (!tables.TryGetValue(code, out Dictionary<string, string> table))
            {
                table = new Dictionary<string, string>(StringComparer.Ordinal);
                tables[code] = table;
            }

            foreach (var pair in entries)
            {
                table[pair.Key] = pair.Value;             // 后加载的覆盖先加载的
            }
        }

        // ══════════════════ 查询 ══════════════════

        /// <summary>
        /// 统一的回退链：请求语言 → 基础语言 → 中文（源文）→ 英文。
        /// </summary>
        /// <remarks>
        /// 中文是源文，所以排在英文之前：没有对应语言文件、或该语言缺这条时，
        /// 中文比英文更接近原意。基础语言只去掉地区/文字子标签（<c>zh-TW → zh</c>），
        /// 让繁中在缺条目时至少落到简中，而不是直接跳到英文。
        /// </remarks>
        private static string ResolveText(string code, string key)
        {
            return Lookup(code, key)
                   ?? Lookup(BaseOf(code), key)
                   ?? Lookup("zh", key)
                   ?? Lookup("en", key);
        }

        /// <summary>去掉地区/文字子标签；没有子标签（或为空）时返回 null。</summary>
        private static string BaseOf(string code)
        {
            if (string.IsNullOrEmpty(code))
            {
                return null;
            }

            int dash = code.IndexOf('-');
            return dash > 0 ? code.Substring(0, dash) : null;
        }

        private static string Lookup(string code, string key)
        {
            if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(key))
            {
                return null;
            }

            Dictionary<string, Dictionary<string, string>> tables = _tables;
            return tables.TryGetValue(code, out Dictionary<string, string> table)
                   && table.TryGetValue(key, out string text)
                   && !string.IsNullOrEmpty(text)
                ? text
                : null;
        }

        private static string FormatText(string text, object[] args)
        {
            if (args == null || args.Length == 0)
            {
                return text;
            }

            try
            {
                return string.Format(CultureInfo.InvariantCulture, text, args);
            }
            catch (FormatException)
            {
                // 文本里有不成对的 { }：原样返回，至少不让命令崩掉。
                Log.Warn($"语言文本格式错误，已原样返回：{text}");
                return text;
            }
        }

        // ══════════════════ 路径 ══════════════════

        /// <summary>插件自己的 <c>lang</c> 目录（随 DLL 一起部署）。</summary>
        private static string PluginLangDir()
        {
            string dir = null;
            try
            {
                dir = Path.GetDirectoryName(typeof(LanguageCatalog).Assembly.Location);
            }
            catch
            {
                // Location 在某些加载方式下会抛：退回 BepInEx 插件目录。
            }

            if (string.IsNullOrEmpty(dir))
            {
                dir = Path.Combine(Paths.PluginPath, "ClueDetail");
            }

            return Path.Combine(dir, "lang", "ClueDetail");
        }

        /// <summary>用户覆盖目录：<c>BepInEx\config\ClueDetail\lang</c>。</summary>
        private static string ConfigLangDir()
        {
            return Path.Combine(Paths.ConfigPath, "ClueDetail", "lang");
        }
    }
}
