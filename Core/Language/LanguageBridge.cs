using System;
using System.Collections.Generic;

namespace ClueDetail.Core.Language
{
    /// <summary>
    /// 跨模组共享的「玩家 → 语言」表。数据放在 <see cref="AppDomain"/> 数据槽
    /// <c>DT.LanguageHub</c> 里，只用 BCL 类型，因此其它模组无需引用本程序集也能读写同一份数据。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 数据格式与命令行为以 DT_Tools 的 <c>docs/语言表约定.md</c> 为唯一约定：
    /// 槽里是一个 <c>Dictionary&lt;string, object&gt;</c>，含
    /// <c>version</c> / <c>gate</c> / <c>table</c> / <c>changed</c> / <c>handled</c> / <c>providers</c>。
    /// 表内每一行是 <c>[代码, 来源, 更新时刻, SteamId]</c>。
    /// </para>
    /// <para>
    /// <b>先到者创建、后到者复用</b>：没有 DT_Tools 时任意模组都能建表，后加载的模组拿到的是
    /// 同一个对象。约定版本不匹配时**只读**，绝不覆盖别人建的表。
    /// </para>
    /// <para>
    /// <b>线程</b>：写入在主线程，读取可能来自 HTTP 线程，所以全部访问都在
    /// <c>hub["gate"]</c> 这一把锁内；<b>回调一律在锁外执行</b>（回调里可能再读写本表，
    /// 锁内调用会自锁）。
    /// </para>
    /// </remarks>
    internal static class LanguageBridge
    {
        /// <summary>房主用 <c>/lang set</c> 指定的语言。</summary>
        public const string SourceManual = "Manual";

        /// <summary>玩家自己用 <c>/lang &lt;语言&gt;</c> 设置的语言。</summary>
        public const string SourceSelf = "Self";

        /// <summary>客户端自动上报（暂未启用）。</summary>
        public const string SourceAuto = "Auto";

        /// <summary>原版房间语言。</summary>
        public const string SourceRoom = "Room";

        /// <summary>房主本机语言。</summary>
        public const string SourceHostLocal = "HostLocal";

        /// <summary>配置里的默认语言。</summary>
        public const string SourceDefault = "Default";

        /// <summary>数据槽键。三个模组必须逐字一致。</summary>
        private const string SlotKey = "DT.LanguageHub";

        /// <summary>当前约定版本。与 DT_Tools 的 <c>LanguageHub</c> 保持一致。</summary>
        private const int ContractVersion = 1;

        /// <summary>命令去重条目的有效期（秒）。</summary>
        private const int HandledTtlSeconds = 30;

        /// <summary>去重表超过这个条数时顺手清理过期项。</summary>
        private const int HandledCleanupAt = 512;

        // ── 共享表里的字段（后到者直接复用先到者的对象） ──
        private static object _gate;
        private static Dictionary<int, string[]> _table;
        private static List<Action<int, string>> _changed;
        private static Dictionary<string, string> _handled;
        private static Dictionary<string, Func<int, string>> _providers;

        private static bool _readOnly;
        private static readonly object InitGate = new object();

        /// <summary>是否已接入共享表（成功解析过数据槽）。</summary>
        public static bool Ready { get; private set; }

        /// <summary>
        /// 是否只读。版本不匹配、或表结构不完整时为 true；此时 <see cref="Get"/> /
        /// <see cref="Snapshot"/> 仍可用，写操作全部拒绝。
        /// </summary>
        public static bool ReadOnly => _readOnly;

        /// <summary>
        /// 接入数据槽：没有就创建，有就复用。
        /// </summary>
        /// <returns>成功接入返回 true；失败只影响语言功能，不抛异常。</returns>
        public static bool Ensure()
        {
            if (Ready)
            {
                return true;
            }

            lock (InitGate)
            {
                if (Ready)
                {
                    return true;
                }

                try
                {
                    var hub = AppDomain.CurrentDomain.GetData(SlotKey) as Dictionary<string, object>;
                    if (hub == null)
                    {
                        hub = new Dictionary<string, object>(StringComparer.Ordinal)
                        {
                            ["version"] = ContractVersion,
                            ["gate"] = new object(),
                            ["table"] = new Dictionary<int, string[]>(),
                            ["changed"] = new List<Action<int, string>>(),
                            ["handled"] = new Dictionary<string, string>(StringComparer.Ordinal),
                            ["providers"] = new Dictionary<string, Func<int, string>>(StringComparer.Ordinal),
                        };
                        AppDomain.CurrentDomain.SetData(SlotKey, hub);

                        // 另一个模组可能在同一瞬间也建了表：以数据槽里的最终对象为准，
                        // 否则两个模组会各拿一份表，互相看不见。
                        hub = AppDomain.CurrentDomain.GetData(SlotKey) as Dictionary<string, object> ?? hub;
                    }

                    _gate = Field<object>(hub, "gate") ?? new object();
                    _table = Field<Dictionary<int, string[]>>(hub, "table");
                    _changed = Field<List<Action<int, string>>>(hub, "changed");
                    _handled = Field<Dictionary<string, string>>(hub, "handled");
                    _providers = Field<Dictionary<string, Func<int, string>>>(hub, "providers");

                    object versionObj = null;
                    hub.TryGetValue("version", out versionObj);
                    int version = versionObj is int v ? v : 0;

                    if (version != ContractVersion)
                    {
                        _readOnly = true;
                        Log.Warn($"共享语言表版本 {version} 与约定 {ContractVersion} 不一致，只读使用。");
                    }
                    else if (_table == null || _changed == null || _handled == null || _providers == null)
                    {
                        _readOnly = true;
                        Log.Warn("共享语言表结构不完整（缺少表 / 回调 / 去重 / 来源字段），只读使用。");
                    }

                    Ready = true;
                    return true;
                }
                catch (Exception ex)
                {
                    Log.Warn($"初始化共享语言表失败：{ex.Message}");
                    return false;
                }
            }
        }

        /// <summary>读取玩家登记的语言；未登记返回 null。</summary>
        public static string Get(int playerId)
        {
            if (!Ensure() || _table == null)
            {
                return null;
            }

            lock (_gate)
            {
                return _table.TryGetValue(playerId, out string[] row) && row != null && row.Length > 0
                    ? row[0]
                    : null;
            }
        }

        /// <summary>登记语言；同一玩家覆盖旧值，并在锁外通知订阅者。</summary>
        public static void Set(int playerId, string code, string source)
        {
            if (!Ensure() || _readOnly || _table == null || string.IsNullOrEmpty(code))
            {
                return;
            }

            List<Action<int, string>> listeners;
            lock (_gate)
            {
                _table[playerId] = new[]
                {
                    code,
                    source ?? string.Empty,
                    DateTime.UtcNow.Ticks.ToString(),
                    string.Empty,
                };

                listeners = _changed == null
                    ? new List<Action<int, string>>()
                    : new List<Action<int, string>>(_changed);
            }

            // 锁外回调：订阅者可能再读写本表，锁内调用会自锁。
            for (int i = 0; i < listeners.Count; i++)
            {
                try
                {
                    listeners[i](playerId, code);
                }
                catch (Exception ex)
                {
                    Log.Warn($"语言变更回调失败：{ex.Message}");
                }
            }
        }

        /// <summary>移除玩家条目。</summary>
        public static void Remove(int playerId)
        {
            if (!Ensure() || _readOnly || _table == null)
            {
                return;
            }

            lock (_gate)
            {
                _table.Remove(playerId);
            }
        }

        /// <summary>注册语言来源；同一模组重复注册时后者覆盖。</summary>
        public static void RegisterProvider(string modId, Func<int, string> provider)
        {
            if (!Ensure() || _readOnly || _providers == null
                || string.IsNullOrEmpty(modId) || provider == null)
            {
                return;
            }

            lock (_gate)
            {
                _providers[modId] = provider;
            }
        }

        /// <summary>取第一个能给出语言的来源；没有返回 null。</summary>
        public static string ProviderFor(int playerId)
        {
            if (!Ensure() || _providers == null)
            {
                return null;
            }

            List<Func<int, string>> providers;
            lock (_gate)
            {
                providers = new List<Func<int, string>>(_providers.Values);
            }

            // 回调在锁外执行：来源可能反过来读写本表。
            for (int i = 0; i < providers.Count; i++)
            {
                try
                {
                    string code = providers[i](playerId);
                    if (!string.IsNullOrEmpty(code))
                    {
                        return code;
                    }
                }
                catch (Exception ex)
                {
                    Log.Warn($"语言来源回调失败：{ex.Message}");
                }
            }

            return null;
        }

        /// <summary>订阅语言变更。</summary>
        public static void Subscribe(Action<int, string> handler)
        {
            if (!Ensure() || _changed == null || handler == null)
            {
                return;
            }

            lock (_gate)
            {
                _changed.Add(handler);
            }
        }

        /// <summary>
        /// 命令去重：同一 token 只允许一个模组认领，30 秒后过期。
        /// </summary>
        /// <remarks>
        /// token 约定为 <c>senderId:原始聊天文本</c>。已存在且属于其它模组 ⇒ 返回 false（让路）；
        /// 不存在或已过期 ⇒ 记为本模组认领并返回 true。
        /// 正确性依赖去重，不依赖 Harmony 优先级。
        /// </remarks>
        public static bool TryClaim(string token, string modId)
        {
            if (!Ensure() || string.IsNullOrEmpty(token))
            {
                return true;
            }

            if (_handled == null)
            {
                return true;
            }

            long now = DateTime.UtcNow.Ticks;
            long ttl = TimeSpan.FromSeconds(HandledTtlSeconds).Ticks;

            lock (_gate)
            {
                if (_handled.TryGetValue(token, out string owner))
                {
                    string[] parts = owner.Split('|');
                    long at = parts.Length > 1 && long.TryParse(parts[1], out long parsed) ? parsed : 0;
                    if (now - at < ttl)
                    {
                        return parts[0] == modId;
                    }
                }

                _handled[token] = modId + "|" + now;
                if (_handled.Count > HandledCleanupAt)
                {
                    CleanupHandled(now, ttl);
                }

                return true;
            }
        }

        /// <summary>当前表的只读快照（按玩家 id 排序，便于稳定输出）。</summary>
        public static IReadOnlyList<KeyValuePair<int, string>> Snapshot()
        {
            var list = new List<KeyValuePair<int, string>>();
            if (!Ensure() || _table == null)
            {
                return list;
            }

            lock (_gate)
            {
                foreach (var pair in _table)
                {
                    if (pair.Value != null && pair.Value.Length > 0 && !string.IsNullOrEmpty(pair.Value[0]))
                    {
                        list.Add(new KeyValuePair<int, string>(pair.Key, pair.Value[0]));
                    }
                }
            }

            list.Sort((a, b) => a.Key.CompareTo(b.Key));
            return list;
        }

        // ══════════════════ 内部 ══════════════════

        private static T Field<T>(Dictionary<string, object> hub, string key) where T : class
        {
            return hub.TryGetValue(key, out object value) ? value as T : null;
        }

        /// <summary>清理过期的去重条目（调用方必须已持有 <see cref="_gate"/>）。</summary>
        private static void CleanupHandled(long now, long ttl)
        {
            var expired = new List<string>();
            foreach (var pair in _handled)
            {
                string[] parts = pair.Value.Split('|');
                long at = parts.Length > 1 && long.TryParse(parts[1], out long parsed) ? parsed : 0;
                if (now - at >= ttl)
                {
                    expired.Add(pair.Key);
                }
            }

            for (int i = 0; i < expired.Count; i++)
            {
                _handled.Remove(expired[i]);
            }
        }
    }
}
