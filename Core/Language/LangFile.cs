using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace ClueDetail.Core.Language
{
    /// <summary>
    /// 一个语言 JSON 文件的解析结果：<c>{version:1, language:"zh", entries:{"键":"文本"}}</c>。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 用 <see cref="JsonTextReader"/> 流式读取而不是反序列化成对象：重复键在反序列化时会被
    /// 静默合并成最后一个值，而这里必须**逐个键**看到它们并记 Warning。
    /// </para>
    /// <para>
    /// 空值（<c>""</c> 或 <c>null</c>）跳过：空文本比"缺列"更糟，缺列还能回退到别的语言，
    /// 空文本会显示成空白气泡。
    /// </para>
    /// </remarks>
    internal sealed class LangFile
    {
        /// <summary>格式版本；当前只支持 1。</summary>
        public int Version;

        /// <summary>文件声明的语言代码；自定义文件靠它决定词条归到哪种语言。</summary>
        public string Language;

        /// <summary>键 → 文本（区分大小写；重复键后者覆盖前者）。</summary>
        public readonly Dictionary<string, string> Entries =
            new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>
        /// 读取并校验一个语言文件。
        /// </summary>
        /// <returns>成功返回结果；文件不存在、非法 JSON、版本不为 1 时返回 null（已记日志）。</returns>
        public static LangFile Load(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return null;
            }

            try
            {
                using (var stream = File.OpenRead(path))
                using (var text = new StreamReader(stream))
                using (var reader = new JsonTextReader(text))
                {
                    LangFile file = Read(reader, path);
                    if (file == null)
                    {
                        return null;
                    }

                    if (file.Version != 1)
                    {
                        Log.Warn(
                            $"语言文件 {Path.GetFileName(path)} 的 version 为 {file.Version}，" +
                            "只支持 1，已跳过。");
                        return null;
                    }

                    return file;
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"语言文件 {Path.GetFileName(path)} 解析失败，已跳过：{ex.Message}");
                return null;
            }
        }

        /// <summary>逐 token 读取根对象，只关心 version / language / entries。</summary>
        private static LangFile Read(JsonTextReader reader, string path)
        {
            var file = new LangFile();
            bool sawEntries = false;

            while (reader.Read())
            {
                if (reader.TokenType != JsonToken.PropertyName)
                {
                    continue;
                }

                string name = reader.Value as string;
                if (!reader.Read())
                {
                    break;
                }

                if (string.Equals(name, "version", StringComparison.OrdinalIgnoreCase))
                {
                    int version;
                    file.Version = int.TryParse(Convert.ToString(reader.Value), out version) ? version : 0;
                }
                else if (string.Equals(name, "language", StringComparison.OrdinalIgnoreCase))
                {
                    file.Language = reader.TokenType == JsonToken.String ? reader.Value as string : null;
                }
                else if (string.Equals(name, "entries", StringComparison.OrdinalIgnoreCase))
                {
                    sawEntries = true;
                    ReadEntries(reader, file, path);
                }
                else
                {
                    reader.Skip();                    // 未知字段：整个子树跳过
                }
            }

            if (!sawEntries)
            {
                Log.Warn($"语言文件 {Path.GetFileName(path)} 没有 entries 字段，按空表处理。");
            }

            return file;
        }

        /// <summary>读取 entries 对象；重复键与空值只告警，不中断整个文件。</summary>
        private static void ReadEntries(JsonTextReader reader, LangFile file, string path)
        {
            string name = Path.GetFileName(path);
            if (reader.TokenType != JsonToken.StartObject)
            {
                Log.Warn($"语言文件 {name} 的 entries 不是对象，已跳过。");
                reader.Skip();
                return;
            }

            while (reader.Read())
            {
                if (reader.TokenType == JsonToken.EndObject)
                {
                    return;
                }

                if (reader.TokenType != JsonToken.PropertyName)
                {
                    continue;
                }

                string key = reader.Value as string;
                if (!reader.Read())
                {
                    return;
                }

                if (reader.TokenType != JsonToken.String)
                {
                    Log.Warn($"语言文件 {name} 的键「{key}」不是字符串，已跳过。");
                    reader.Skip();
                    continue;
                }

                string value = reader.Value as string;
                if (string.IsNullOrEmpty(value))
                {
                    Log.Warn($"语言文件 {name} 的键「{key}」是空值，已跳过。");
                    continue;
                }

                if (file.Entries.ContainsKey(key))
                {
                    Log.Warn($"语言文件 {name} 的键「{key}」重复，后者覆盖前者。");
                }

                file.Entries[key] = value;
            }
        }
    }
}
