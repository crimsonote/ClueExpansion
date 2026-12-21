using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace ClueDetail.Core.Dt
{
    /// <summary>
    /// 与 DT_Tools 的**可选**集成：把本模块的配置条目镜像进它的 CONFIG 页。
    /// </summary>
    /// <remarks>
    /// DT_Tools 是**可选依赖**：不装它，本模块全部功能照常工作，这里只记一行提示。
    /// <para>
    /// 权威来源永远是本模块自己的 <c>BepInEx/config/ClueDetail.cfg</c>；
    /// 镜像进 DT 的只是**同一批 ConfigEntry 对象**，所以值只有一份 ——
    /// 从 DT CONFIG 页改，会直接生效并落到本模块的 cfg 里。
    /// </para>
    /// <para>
    /// 两条路径，**同一 modId 只走其中一条**：
    /// <list type="number">
    /// <item><b>新路径</b>：DT 提供 <c>DT_Tools.Api.ExternalConfig</c> 时，经
    /// <c>Register</c> / <c>DeclareTag</c> / <c>Attach</c> 交给 DT 自己登记与镜像
    /// （见 <see cref="TryMirrorViaExternalApi"/>）。标签位由 DT 从空余位分配，
    /// 本模块不硬编码位号，也不碰它的内部表。</item>
    /// <item><b>旧路径</b>：没有该 API 时，反射 DT 的内部结构（见 <see cref="MirrorLegacy"/>）。</item>
    /// </list>
    /// </para>
    /// <para>
    /// ⚠️ **2026-10-19 用 Cecil 重核过部署版（游戏里是 DT_Tools 2.0.0.6）**，
    /// 更正两条早前的错误结论（都属于"查类型用全名精确匹配 + 过滤可见性"造成的假阴性）：
    /// <list type="bullet">
    /// <item>配置入口仍在 <c>DT_Tools.Core.Engine.Config</c>（public static 属性）⇒ 镜像可行；</item>
    /// <item><c>WebConsole.ExecuteCommandText(string)</c> **仍然存在**
    /// （<c>internal static CommandResult ExecuteCommandText(string)</c>）⇒ 命令桥可行，
    /// 见 <c>Features/Both/CommandBridge/</c>；</item>
    /// <item><c>Engine.SectionCategories</c>（旧版的"分类"）**确实已删除**，现在归组走
    /// <c>Engine.SectionTags : Dictionary&lt;string, FeatureTag&gt;</c> +
    /// <c>Engine.SectionGroups : Dictionary&lt;string, string&gt;</c>，
    /// 标签的显示信息来自 <c>FeatureTagCatalog.Entries</c>（<c>ConfigApi.HandleTags</c> 直接投影它）
    /// ⇒ 外来模块要自己**追加一个标签**并登记段，见 <see cref="TryRegisterTag"/>。</item>
    /// </list>
    /// </para>
    /// </remarks>
    internal static class DtBridge
    {
        private const string EngineTypeName = "DT_Tools.Core.Engine";

        private const string CatalogTypeName = "DT_Tools.Core.Attributes.FeatureTagCatalog";
        private const string TagEnumTypeName = "DT_Tools.Core.Attributes.FeatureTag";

        /// <summary>外部配置 API 的入口类型（新路径；取不到时走旧反射路径）。</summary>
        private const string ExternalConfigTypeName = "DT_Tools.Api.ExternalConfig";

        /// <summary>外部模组描述类型（<c>Id</c> / <c>DisplayName</c> / <c>Author</c> / <c>SectionOrder</c>）。</summary>
        private const string ExternalDescriptorTypeName = "DT_Tools.Api.ExternalModDescriptor";

        /// <summary>
        /// 旧路径占用的标签位。<c>FeatureTag</c> 是 <c>[Flags]</c> 的 <c>ulong</c>，
        /// 上游已定义到 <c>Peripheral = 1 &lt;&lt; 38</c>；取次高位 62，与现有位保持距离。
        /// </summary>
        /// <remarks>
        /// 新路径**不使用**这个常量：标签位由 DT 从空余位自动分配，
        /// 外部模组不得持久化位号（见 docs/外部配置API.md）。
        /// </remarks>
        private const ulong OwnTagBit = 1UL << 62;

        /// <summary>本模块在 DT 里的标签键（ASCII，前端按它归类）。</summary>
        public const string OwnTagKey = "ClueDetail";

        /// <summary>本模块的显示名（配置页里的文件夹名）。</summary>
        public const string OwnTagLabel = "线索拓展";

        /// <summary>新路径的标签分组：DT 约定外部模组归入「外部程序」。</summary>
        private const string OwnTagGroup = "外部程序";

        /// <summary>新路径的标签说明。</summary>
        private const string OwnTagDescription = "线索拓展的全部设置";

        /// <summary>DT_Tools 是否已加载（只探类型，不依赖它的 Awake 是否跑过）。</summary>
        public static bool HasDtTools => AccessTools.TypeByName(EngineTypeName) != null;

        /// <summary>取 DT_Tools 的 ConfigFile；拿不到返回 null（未装或入口改名）。</summary>
        public static ConfigFile TryGetDtConfig()
        {
            try
            {
                System.Type type = AccessTools.TypeByName(EngineTypeName);
                PropertyInfo property = type?.GetProperty("Config", BindingFlags.Public | BindingFlags.Static);
                return property?.GetValue(null) as ConfigFile;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 把本模块的条目镜像进 DT_Tools 的 CONFIG 页。
        /// </summary>
        /// <remarks>
        /// 必须在**全部 Bind 之后**调用：早一步会镜像进一批残缺条目。
        /// 优先走 DT 的外部配置 API；没有该 API 时才退回旧反射路径。
        /// </remarks>
        public static void TryMirror(ConfigFile own, ManualLogSource log)
        {
            if (own == null)
            {
                return;
            }

            // 新路径一旦登记 modId 就独占到底，绝不与旧路径同时写同一批条目。
            if (TryMirrorViaExternalApi(own, log))
            {
                return;
            }

            MirrorLegacy(own, log);
        }

        /// <summary>
        /// 走 DT 的官方外部配置 API：<c>DT_Tools.Api.ExternalConfig</c>。
        /// </summary>
        /// <returns>
        /// true = 已由新路径处理（含"已登记但后续失败"的情形），调用方不得再走旧路径；
        /// false = API 不可用或尚未登记，调用方退回旧反射路径。
        /// </returns>
        /// <remarks>
        /// 全程反射，保持零编译依赖。签名按 docs/外部配置API.md 核对：
        /// <c>ExternalHandle Register(ExternalModDescriptor)</c>、
        /// <c>FeatureTag DeclareTag(ExternalHandle, string, string, string, string)</c>、
        /// <c>bool TryGetTag(string, out FeatureTag)</c>、
        /// <c>ExternalHandle Attach(ExternalHandle, ConfigFile)</c>。
        /// 任一必需方法缺失都返回 false，且不写任何东西。
        /// </remarks>
        private static bool TryMirrorViaExternalApi(ConfigFile own, ManualLogSource log)
        {
            bool registered = false;
            try
            {
                System.Type api = AccessTools.TypeByName(ExternalConfigTypeName);
                System.Type descriptorType = AccessTools.TypeByName(ExternalDescriptorTypeName);
                if (api == null || descriptorType == null)
                {
                    return false;
                }

                MethodInfo register = FindExternalMethod(api, "Register", descriptorType);
                MethodInfo attach = FindExternalMethod(api, "Attach", null, typeof(ConfigFile));
                MethodInfo declareTag = FindExternalMethod(api, "DeclareTag",
                    null, typeof(string), typeof(string), typeof(string), typeof(string));
                MethodInfo tryGetTag = FindExternalMethod(api, "TryGetTag", typeof(string), null);
                if (register == null || attach == null || (declareTag == null && tryGetTag == null))
                {
                    return false;
                }

                object descriptor = System.Activator.CreateInstance(descriptorType);
                SetMember(descriptorType, descriptor, "Id", OwnTagKey);
                SetMember(descriptorType, descriptor, "DisplayName", OwnTagLabel);
                SetMember(descriptorType, descriptor, "Author", string.Empty);

                object handle = register.Invoke(null, new[] { descriptor });
                if (handle == null)
                {
                    log.LogWarning("[ClueDetail] DT 外部配置 API 未返回句柄，回退旧反射路径。");
                    return false;
                }

                // 到这里 modId 已登记：后面无论成败都不再走旧路径（同一 modId 不得两条路径）。
                registered = true;

                object tag = declareTag?.Invoke(null,
                    new[] { handle, OwnTagKey, OwnTagGroup, OwnTagLabel, OwnTagDescription });
                if (IsNoTag(tag) && tryGetTag != null)
                {
                    object[] args = { OwnTagKey, null };
                    if ((bool)tryGetTag.Invoke(null, args))
                    {
                        tag = args[1];
                    }
                }

                if (IsNoTag(tag))
                {
                    log.LogWarning("[ClueDetail] DT 外部配置 API 没有给出「线索拓展」标签位，配置段会归入默认分组。");
                }
                else
                {
                    log.LogInfo($"[ClueDetail] 已通过 DT 外部配置 API 登记标签「{OwnTagLabel}」（{OwnTagKey}）。");
                }

                attach.Invoke(null, new[] { handle, own });
                log.LogInfo("[ClueDetail] 已通过 DT 外部配置 API 接入 CONFIG 页（条目由 DT 镜像，不再反射其内部表）。");
                return true;
            }
            catch (System.Exception ex)
            {
                log.LogWarning($"[ClueDetail] DT 外部配置 API 调用失败（{ex.GetType().Name}: {ex.Message}）；" +
                               (registered ? "模组已登记，不再回退旧路径。" : "回退旧反射路径。"));
                return registered;
            }
        }

        /// <summary>
        /// 在外部 API 类型上按名字与参数形状找静态方法。
        /// </summary>
        /// <remarks>
        /// 参数类型传 null 表示该位不校验（<c>out FeatureTag</c> 是 byref，调用方无法在编译期给出确切类型）。
        /// 只认 public static，避免误取实例方法或重载。
        /// </remarks>
        private static MethodInfo FindExternalMethod(System.Type type, string name, params System.Type[] parameterTypes)
        {
            foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (method.Name != name)
                {
                    continue;
                }

                ParameterInfo[] parameters = method.GetParameters();
                if (parameters.Length != parameterTypes.Length)
                {
                    continue;
                }

                bool match = true;
                for (int i = 0; i < parameters.Length; i++)
                {
                    if (parameterTypes[i] != null && parameters[i].ParameterType != parameterTypes[i])
                    {
                        match = false;
                        break;
                    }
                }

                if (match)
                {
                    return method;
                }
            }

            return null;
        }

        /// <summary><c>FeatureTag</c> 的 0 值（<c>None</c>）表示没拿到标签位。</summary>
        private static bool IsNoTag(object tag)
        {
            if (tag == null)
            {
                return true;
            }

            try
            {
                return System.Convert.ToUInt64(tag) == 0UL;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 旧路径：把本模块的条目直接注入 DT 的 <see cref="ConfigFile"/> 条目表。
        /// </summary>
        /// <remarks>
        /// DT 没有外部配置 API 时完全按原逻辑：逐键检查是否已被占用，撞车就跳过 ——
        /// 覆盖上游条目远比"少显示几项"严重。
        /// </remarks>
        private static void MirrorLegacy(ConfigFile own, ManualLogSource log)
        {
            ConfigFile dtConfig = TryGetDtConfig();
            if (dtConfig == null)
            {
                log.LogInfo("[ClueDetail] 未检测到可用的 DT_Tools 配置入口，本模块独立运行（配置见 ClueDetail.cfg）。");
                return;
            }

            Dictionary<ConfigDefinition, ConfigEntryBase> ownEntries = ConfigEntries.Of(own);
            Dictionary<ConfigDefinition, ConfigEntryBase> dtEntries = ConfigEntries.Of(dtConfig);
            if (ownEntries == null || dtEntries == null)
            {
                log.LogWarning("[ClueDetail] 拿不到配置条目表（BepInEx 内部结构可能变了），跳过镜像；本模块功能不受影响。");
                return;
            }

            int added = 0;
            int skipped = 0;

            foreach (var pair in ownEntries)
            {
                if (dtEntries.ContainsKey(pair.Key))
                {
                    skipped++;
                    log.LogWarning($"[ClueDetail] 配置键 [{pair.Key.Section}] {pair.Key.Key} 与 DT_Tools 撞名，跳过镜像。");
                    continue;
                }

                dtEntries[pair.Key] = pair.Value;
                added++;
            }

            log.LogInfo($"[ClueDetail] 已把 {added} 条配置镜像进 DT_Tools 的 CONFIG 页" +
                        (skipped > 0 ? $"（跳过 {skipped} 条与上游撞名的键）" : "。"));

            TryRegisterTag(ownEntries, log);
        }

        /// <summary>
        /// 旧路径专用：往 DT 的标签体系里**追加一个「线索拓展」标签**，并把本模块的配置段都挂上去。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 上游的标签是编译期 <c>[Flags]</c> 枚举 + 装载期填的三张表，外来的段不在表里 ⇒
        /// 不补登记，本模块的段会全落在 CONFIG 页的「其他」里。这里做三件事（全部反射，不改上游一个字节）：
        /// </para>
        /// <list type="number">
        /// <item>给 <c>FeatureTagCatalog.Entries</c> 追加一条 <c>Entry</c>
        /// （<c>{Tag, Key, Group, Label, Description}</c>）—— 前端 <c>/api/config/tags</c> 直接投影它；</item>
        /// <item>把占用的位并进 <c>FeatureTagCatalog.AllBits</c>（上游用它判"是否是已定义标签"）；</item>
        /// <item>写 <c>Engine.SectionTags[段] = 本标签</c> 与 <c>Engine.SectionGroups[段] = 「线索拓展」</c>。</item>
        /// </list>
        /// <para>
        /// ⚠️ 用**未使用的高位**而不是自造枚举名：枚举成员无法在运行期新增，
        /// 但 <c>[Flags]</c> 值的"名字"是查 <c>Entries</c> 得到的 ⇒ 追加目录条目就等于新增了标签。
        /// </para>
        /// </remarks>
        private static void TryRegisterTag(
            Dictionary<ConfigDefinition, ConfigEntryBase> ownEntries, ManualLogSource log)
        {
            try
            {
                System.Type engine = AccessTools.TypeByName(EngineTypeName);
                System.Type catalog = AccessTools.TypeByName(CatalogTypeName);
                System.Type tagEnum = AccessTools.TypeByName(TagEnumTypeName);
                System.Type entryType = catalog?.GetNestedType("Entry");
                if (engine == null || catalog == null || tagEnum == null || entryType == null)
                {
                    log.LogWarning("[ClueDetail] DT_Tools 的标签体系结构与预期不符，跳过标签登记（配置仍可在「其他」里改）。");
                    return;
                }

                object ownTag = System.Enum.ToObject(tagEnum, (long)OwnTagBit);
                var sections = new HashSet<string>();
                if (ownEntries != null)
                {
                    foreach (var pair in ownEntries)
                    {
                        sections.Add(pair.Key.Section);
                    }
                }

                if (sections.Count == 0)
                {
                    return;
                }

                // ① 标签目录 + AllBits
                //
                // ⚠️ Unity Mono 的 `FieldInfo.GetValue` **不会**触发 `beforefieldinit` 类型的静态构造：
                // 直接读 `Entries` 可能得到 null，随后「读不到旧值 → 只追加自己 → 写回」
                // 就会把上游的全部条目覆盖成我们这一条（HideAndSeek 用 `PrimeTagCatalog` 规避）。
                // 所以这里先手动跑一次静态构造，再读；仍然拿不到就**放弃登记**，绝不写入。
                System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(catalog.TypeHandle);

                FieldInfo entriesField = catalog.GetField("Entries", BindingFlags.Public | BindingFlags.Static);
                object oldEntries = entriesField?.GetValue(null);
                if (entriesField == null || oldEntries == null)
                {
                    log.LogWarning("[ClueDetail] DT 标签目录未初始化（Entries 为 null），跳过标签登记以免覆盖上游条目；" +
                                   "配置仍可在 CONFIG 页的「其他」里修改。");
                    return;
                }

                if (!ContainsTag(oldEntries, ownTag))
                {
                    object entry = System.Activator.CreateInstance(entryType);
                    SetMember(entryType, entry, "Tag", ownTag);
                    SetMember(entryType, entry, "Key", OwnTagKey);
                    SetMember(entryType, entry, "Group", OwnTagLabel);
                    SetMember(entryType, entry, "Label", OwnTagLabel);
                    SetMember(entryType, entry, "Description",
                        "ClueDetail 模块：详细活动还原、线索卡片、隐蔽破坏点与线索污染。");

                    var list = (System.Collections.IList)System.Activator.CreateInstance(
                        typeof(List<>).MakeGenericType(entryType));
                    if (oldEntries is System.Collections.IEnumerable old)
                    {
                        foreach (object item in old)
                        {
                            list.Add(item);
                        }
                    }

                    list.Add(entry);
                    entriesField.SetValue(null, list);

                    FieldInfo allBits = catalog.GetField("AllBits", BindingFlags.Public | BindingFlags.Static);
                    if (allBits != null && allBits.GetValue(null) is ulong bits)
                    {
                        allBits.SetValue(null, bits | OwnTagBit);
                    }
                }

                // ② 段 → 标签 / 分组
                int tagged = WriteSectionMap(engine, "SectionTags", sections, ownTag);
                WriteSectionMap(engine, "SectionGroups", sections, OwnTagLabel);
                log.LogInfo($"[ClueDetail] 已登记 DT 标签「{OwnTagLabel}」（{OwnTagKey}），" +
                            $"本模块 {tagged} 个配置段归入该标签。");
            }
            catch (System.Exception ex)
            {
                log.LogWarning($"[ClueDetail] 标签登记失败（{ex.GetType().Name}: {ex.Message}）；" +
                               "配置仍可在 CONFIG 页的「其他」里修改。");
            }
        }

        /// <summary>目录里是否已经有这个标签（热重载时避免重复追加）。</summary>
        private static bool ContainsTag(object entries, object ownTag)
        {
            if (entries is System.Collections.IEnumerable list && ownTag != null)
            {
                foreach (object item in list)
                {
                    if (item == null)
                    {
                        continue;
                    }

                    FieldInfo tag = item.GetType().GetField("Tag");
                    if (tag != null && Equals(tag.GetValue(item), ownTag))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static void SetMember(System.Type type, object target, string name, object value)
        {
            FieldInfo field = type.GetField(name);
            if (field != null)
            {
                field.SetValue(target, value);
                return;
            }

            PropertyInfo property = type.GetProperty(name);
            property?.SetValue(target, value);
        }

        /// <summary>写 <c>Engine</c> 里的私有静态字典（<c>Dictionary&lt;string, X&gt;</c>）。</summary>
        private static int WriteSectionMap(System.Type engine, string fieldName, HashSet<string> sections, object value)
        {
            FieldInfo field = engine.GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
            if (!(field?.GetValue(null) is System.Collections.IDictionary map))
            {
                return 0;
            }

            int count = 0;
            foreach (string section in sections)
            {
                map[section] = value;
                count++;
            }

            return count;
        }
    }
}
