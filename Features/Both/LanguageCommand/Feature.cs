using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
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
    /// 聊天入口只处理四条：<c>/lang</c>（查看）、<c>/lang &lt;语言&gt;</c>（设置自己）、
    /// <c>/lang set &lt;玩家&gt; &lt;语言&gt;</c>（仅房主）、<c>/lang help</c>（帮助）。
    /// 其余子命令回一句提示，指向 <c>/lang help</c>。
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
    /// <para>
    /// 段名从 <c>LanguageCommand</c> 改为 <c>ClueLanguageCommand</c>：DT 的标签按段名索引，
    /// 与 HideAndSeek 同名会被后注册者覆盖。旧段的值在启动时一次性迁移，见 <see cref="Bind"/>。
    /// </para>
    /// </remarks>
    [PatchFeature(
        "ClueLanguageCommand",
        "聊天框 /lang 命令：查看自己的语言与房间语言；/lang <语言> 设置自己；/lang set <玩家> <语言> 由房主调整他人；/lang help 显示用法。语言表经 AppDomain 数据槽 DT.LanguageHub 与其它模组共享，重复消息按同一 token 去重。",
        defaultEnabled: true,
        side: FeatureSide.Host)]
    internal partial class LanguageCommandFeature
    {
        /// <summary>本模块在共享表与去重记录里的名字。三个模组各用自己的名字。</summary>
        internal const string ModId = "ClueDetail";

        /// <summary>改名前的旧配置段；只在启动迁移时读取。</summary>
        private const string LegacySection = "LanguageCommand";

        /// <summary>
        /// 绑定子项，并把旧段 <c>[LanguageCommand]</c> 的键一次性搬到本段。
        /// </summary>
        /// <remarks>
        /// FeatureLoader 绑完 <c>Enabled</c> 后调用一次。迁移**只覆盖新段里不存在的键**：
        /// 配置文件里已经有 <c>[ClueLanguageCommand]</c> 同名键时保留新值。
        /// </remarks>
        public static void Bind(ConfigFile config, string section)
        {
            MigrateLegacy(config, LegacySection, section);
        }

        /// <summary>
        /// 把旧段的键复制到新段，保留新段自己的默认值与描述，只搬实际值。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 旧段已经没有任何代码绑定它，条目只留在 <c>ConfigFile</c> 的 OrphanedEntries 里
        /// （公开 API 读不到），所以直接解析配置文件文本。
        /// </para>
        /// <para>
        /// 值用 <see cref="ConfigEntryBase.SetSerializedValue"/> 写回：与从文件读值走同一套
        /// 类型转换，不会因为把字符串硬塞进泛型条目而类型不匹配。
        /// </para>
        /// </remarks>
        private static void MigrateLegacy(ConfigFile config, string oldSection, string newSection)
        {
            string path = config == null ? null : config.ConfigFilePath;
            Dictionary<string, string> old = ReadSection(path, oldSection);
            if (old.Count == 0)
            {
                return;
            }

            Dictionary<string, string> existing = ReadSection(path, newSection);
            var moved = new List<string>();

            foreach (var pair in old)
            {
                if (existing.ContainsKey(pair.Key))
                {
                    continue;                          // 新段已有：保留新值
                }

                ConfigEntryBase entry = FindEntry(config, newSection, pair.Key);
                if (entry == null)
                {
                    continue;                          // 新段没有这个键（功能已删）：不搬
                }

                try
                {
                    entry.SetSerializedValue(pair.Value);
                    moved.Add($"{pair.Key}={pair.Value}");
                }
                catch (Exception ex)
                {
                    global::ClueDetail.Core.Log.Warn(
                        $"语言命令：迁移旧配置 {pair.Key}={pair.Value} 失败（{ex.Message}）。");
                }
            }

            if (moved.Count > 0)
            {
                global::ClueDetail.Core.Log.Info(
                    $"语言命令：已从 [{oldSection}] 迁移 {moved.Count} 个键到 [{newSection}]：" +
                    string.Join(", ", moved.ToArray()) + "。");
            }
        }

        /// <summary>在已绑定的条目里按段名 / 键名（不区分大小写）找目标。</summary>
        private static ConfigEntryBase FindEntry(ConfigFile config, string section, string key)
        {
            foreach (ConfigDefinition def in config.Keys)
            {
                if (def.Section.Equals(section, StringComparison.OrdinalIgnoreCase)
                    && def.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    return config[def];
                }
            }

            return null;
        }

        /// <summary>解析配置文件里一个段的原始键值（INI 形状；值保持 BepInEx 写出的原文）。</summary>
        private static Dictionary<string, string> ReadSection(string path, string section)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return result;
            }

            bool inSection = false;
            foreach (string line in File.ReadAllLines(path))
            {
                string trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith("#"))
                {
                    continue;
                }

                if (trimmed.StartsWith("[") && trimmed.EndsWith("]"))
                {
                    inSection = trimmed.Substring(1, trimmed.Length - 2).Trim()
                        .Equals(section, StringComparison.OrdinalIgnoreCase);
                    continue;
                }

                if (!inSection)
                {
                    continue;
                }

                int eq = trimmed.IndexOf('=');
                if (eq <= 0)
                {
                    continue;
                }

                string k = trimmed.Substring(0, eq).Trim();
                if (k.Length > 0)
                {
                    // 重复键后者覆盖，与 BepInEx 的读取一致。
                    result[k] = trimmed.Substring(eq + 1).Trim();
                }
            }

            return result;
        }
    }
}
