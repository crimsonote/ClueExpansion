using System;
using System.Collections.Generic;

namespace ClueDetail.Core.Language
{
    /// <summary>
    /// 语言代码目录：以游戏 <see cref="Define.ELanguage"/> 为唯一来源，补充 ISO 代码与显示名。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 运行时用 <c>Enum.GetValues</c> 读取（<c>0.2.3 Define.cs:199</c>），游戏新增语言时自动纳入；
    /// 静态表只提供 ISO 代码与显示名。未登记的枚举值用枚举名小写兜底并记 Warning，不抛异常。
    /// </para>
    /// <para>
    /// 约定见 DT_Tools 的 <c>docs/语言表约定.md</c> §2：代码、显示名与别名必须与其它模组一致，
    /// 否则同一玩家在不同模组里会被识别成不同的语言。
    /// </para>
    /// </remarks>
    internal static class LanguageCodes
    {
        /// <summary>一种游戏语言的三份标识：枚举值、ISO 代码、显示名。</summary>
        internal sealed class Info
        {
            public Define.ELanguage Value;
            public string Name;
            public string Code;
            public string Display;
        }

        /// <summary>
        /// 静态补充表。**只补枚举没有的信息**（ISO 代码与显示名），语言集合本身永远来自枚举。
        /// </summary>
        private static readonly (Define.ELanguage Value, string Code, string Display)[] Known =
        {
            (Define.ELanguage.KOR, "ko", "한국어"),
            (Define.ELanguage.ENG, "en", "English"),
            (Define.ELanguage.JPN, "ja", "日本語"),
            (Define.ELanguage.CHS, "zh", "简体中文"),
            (Define.ELanguage.CHT, "zh-TW", "繁體中文"),
            (Define.ELanguage.RUS, "ru", "Русский"),
            (Define.ELanguage.FRA, "fr", "Français"),
            (Define.ELanguage.ESL, "es", "Español"),
            (Define.ELanguage.PTB, "pt-BR", "Português"),
        };

        /// <summary>常用简写。解析时先查原词，再查别名。</summary>
        private static readonly Dictionary<string, string> Aliases =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["jp"] = "ja",
                ["kr"] = "ko",
                ["cn"] = "zh",
                ["tw"] = "zh-TW",
                ["pt"] = "pt-BR",
                ["zh-cn"] = "zh",
                ["zh-tw"] = "zh-TW",
            };

        private static readonly object Gate = new object();

        private static List<Info> _all;
        private static Dictionary<string, Info> _lookup;

        /// <summary>游戏支持的全部语言，顺序与枚举声明一致。</summary>
        public static IReadOnlyList<Info> All
        {
            get
            {
                Ensure();
                return _all;
            }
        }

        /// <summary>按枚举值取语言信息；不在枚举里时返回 null。</summary>
        public static Info FromELanguage(Define.ELanguage value)
        {
            Ensure();
            for (int i = 0; i < _all.Count; i++)
            {
                if (_all[i].Value == value)
                {
                    return _all[i];
                }
            }

            return null;
        }

        /// <summary>
        /// 解析 ISO 代码、显示名、枚举名或别名（大小写不敏感）；无法识别返回 null。
        /// </summary>
        public static Info Find(string text)
        {
            Ensure();
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            string key = text.Trim();
            if (_lookup.TryGetValue(key, out Info info))
            {
                return info;
            }

            if (Aliases.TryGetValue(key, out string code) && _lookup.TryGetValue(code, out info))
            {
                return info;
            }

            return null;
        }

        /// <summary>规范化成内部 ISO 代码；无法识别返回 null。</summary>
        public static string Normalize(string text)
        {
            return Find(text)?.Code;
        }

        /// <summary>建表一次，之后只读。锁保护懒初始化（HTTP 线程也可能来读）。</summary>
        private static void Ensure()
        {
            if (_all != null)
            {
                return;
            }

            lock (Gate)
            {
                if (_all != null)
                {
                    return;
                }

                var all = new List<Info>();
                var lookup = new Dictionary<string, Info>(StringComparer.OrdinalIgnoreCase);

                foreach (Define.ELanguage value in Enum.GetValues(typeof(Define.ELanguage)))
                {
                    Info info = null;
                    for (int i = 0; i < Known.Length; i++)
                    {
                        if (Known[i].Value != value)
                        {
                            continue;
                        }

                        info = new Info
                        {
                            Value = value,
                            Name = value.ToString(),
                            Code = Known[i].Code,
                            Display = Known[i].Display,
                        };
                        break;
                    }

                    if (info == null)
                    {
                        info = new Info
                        {
                            Value = value,
                            Name = value.ToString(),
                            Code = value.ToString().ToLowerInvariant(),
                            Display = value.ToString(),
                        };
                        Log.Warn($"语言 {value} 未登记 ISO 代码，暂用 {info.Code}。");
                    }

                    all.Add(info);
                    lookup[info.Code] = info;
                    lookup[info.Name] = info;
                    if (!string.IsNullOrEmpty(info.Display))
                    {
                        lookup[info.Display] = info;
                    }
                }

                foreach (var alias in Aliases)
                {
                    if (lookup.TryGetValue(alias.Value, out Info target))
                    {
                        lookup[alias.Key] = target;
                    }
                }

                _lookup = lookup;
                _all = all;
            }
        }
    }
}
