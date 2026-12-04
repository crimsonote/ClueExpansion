using BepInEx.Configuration;
using ClueDetail.Core;

namespace ClueDetail.Features.Both.SearchLimit
{
    /// <summary>
    /// 两端：把大厅「搜索次数」上限从原版 1..10 放开，并给设置页滑条加高档位。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 原版钳制只在服务端 <c>Server.Game.GameRoom.SetLobbyPresetFields</c>：
    /// Custom 难度分支 <c>Math.Clamp(info.ScanLimit, 1, 10)</c>，预设分支取预设表的 1..10。
    /// 客户端收到 <c>S_LOBBY_PRESET</c> 后直接 <c>LobbyPreset = info</c>，
    /// <c>GameManagerEX.ScanLimit</c> 与 <c>RemainDeviceScan</c> 都没有上限判断（0.2.x 反编译），
    /// 所以只要服务端放行、广播带出大值，客户端就会原样显示并继续放行搜索。
    /// </para>
    /// <para>
    /// 本功能三段：
    /// ① 服务端 Postfix 把 UI 选出的高档位（&gt;10）原样写回 <c>GameRoom.ScanLimit</c>；
    /// ② 大厅设置页的滑条从 1..10 换成档位表（10 以上：20/30/50/100/200/500/1000）；
    /// ③ <see cref="OverrideUI"/> 打开时，用 <see cref="OverrideScanLimit"/>（可填任意正整数，
    /// 如 531）覆盖设置页的选择。
    /// </para>
    /// <para>
    /// 保留原版「每台设备每局只能搜一次」（服务端 <c>InvestigatedDeviceIds</c>），只放开总次数。
    /// ⚠️ 与 ClueClient 的 <c>[ClueSearchLimit]</c> 不要同时装：两边都会改同一个滑条与服务端字段。
    /// </para>
    /// </remarks>
    [PatchFeature(
        "ClueSearchLimit",
        "把大厅「搜索次数」上限从原版 1..10 放开：滑条 10 以上按 20/30/50/100/200/500/1000 跳档；" +
        "另可用 OverrideUI 让 OverrideScanLimit（如 531）覆盖 UI 选择。每台设备每局只能搜一次的限制保留。",
        defaultEnabled: true,
        side: FeatureSide.Both)]
    internal partial class SearchLimitFeature
    {
        /// <summary>滑条接管方式：off = 原版 1..10；linear = 线性 1..SliderMax；ladder = 非线性档位。</summary>
        public static ConfigEntry<string> SliderMode { get; private set; }

        /// <summary>linear 模式的滑条上限（1..SliderMax 连续整数）。</summary>
        public static ConfigEntry<int> SliderMax { get; private set; }

        /// <summary>是否用 <see cref="OverrideScanLimit"/> 覆盖大厅设置页的选择。</summary>
        public static ConfigEntry<bool> OverrideUI { get; private set; }

        /// <summary>不接管滑条（原版 1..10）。</summary>
        public const string ModeOff = "off";

        /// <summary>线性滑条：滑条值就是真实次数，原版逻辑天然正确，不需要翻译补丁。</summary>
        public const string ModeLinear = "linear";

        /// <summary>非线性档位：滑条值是下标，需要翻译成 <see cref="Ladder"/> 里的真实值。</summary>
        public const string ModeLadder = "ladder";

        /// <summary>当前滑条模式（未绑定时兜底 ladder，保持旧行为）。</summary>
        public static string Mode
        {
            get { return SliderMode == null ? ModeLadder : (SliderMode.Value ?? ModeLadder); }
        }

        /// <summary>覆盖值：任意正整数（服务端会夹到 1..10000）。</summary>
        public static ConfigEntry<int> OverrideScanLimit { get; private set; }

        /// <summary>
        /// 滑条档位表（下标 = 滑条值）。1..10 与原版逐值一致，10 以上按阶梯跳档。
        /// </summary>
        /// <remarks>
        /// 改档位只改这个数组即可；<see cref="LadderIndexOf"/> 对表外值取最近档位。
        /// 顺序必须递增，且不能有重复值。
        /// </remarks>
        public static readonly int[] Ladder =
        {
            1, 2, 3, 4, 5, 6, 7, 8, 9, 10,
            20, 30, 50, 100, 200, 500, 1000,
        };

        /// <summary>「原版范围之外」的起点（= 11）。服务端用它判断 UI 是否选了高档位。</summary>
        public const int FirstBeyondVanilla = 11;

        /// <summary>覆盖值与 UI 档位值的统一上限，防 int 溢出与 UI 排版问题。</summary>
        public const int MaxScanLimit = 10000;

        public static void Bind(ConfigFile config, string section)
        {
            SliderMode = config.Bind(
                section,
                "SliderMode",
                ModeLadder,
                new ConfigDescription(
                    "大厅设置页「搜索次数」滑条的接管方式：\n" +
                    "· off = 不接管，保持原版 1..10（服务端放行 / OverrideUI 覆盖仍生效）；\n" +
                    "· linear = 线性 1..SliderMax 连续整数：滑条值就是真实次数，原版拖动/刷新逻辑天然正确，" +
                    "不需要翻译补丁，但拖动精度差（精确值建议配合 OverrideUI）；\n" +
                    "· ladder = 非线性档位（1..10 与 20/30/50/100/200/500/1000）：需要翻译补丁把滑条下标映成真实值。\n" +
                    "默认 ladder（保持旧行为）。",
                    new AcceptableValueList<string>(ModeOff, ModeLinear, ModeLadder)));

            SliderMax = config.Bind(
                section,
                "SliderMax",
                1000,
                new ConfigDescription(
                    "linear 模式下滑条的上限：滑条范围 1..SliderMax 连续整数。默认 1000。\n" +
                    "上限越高拖动精度越差；要精确值（如 531）建议直接开 OverrideUI 填。",
                    new AcceptableValueRange<int>(10, MaxScanLimit)));

            OverrideUI = config.Bind(
                section,
                "OverrideUI",
                false,
                "是否用下面的 OverrideScanLimit 覆盖大厅设置页的「搜索次数」选择。\n" +
                "· false（默认）= 以设置页滑条为准（1..10，以及 20/30/50/100/200/500/1000 这些高档位）；\n" +
                "· true = 无视设置页选择，服务端一律使用 OverrideScanLimit。");

            OverrideScanLimit = config.Bind(
                section,
                "OverrideScanLimit",
                5000,
                new ConfigDescription(
                    "OverrideUI = true 时生效的搜索次数上限。可以直接填任意正整数（例如 531），" +
                    "不必是滑条档位；服务端会夹到 1..10000。\n" +
                    "注意：不要填 int.MaxValue —— 客户端 RemainDeviceScan 会做 ScanLimit + 3 的整数加法，溢出成负数。",
                    new AcceptableValueRange<int>(1, MaxScanLimit)));
        }

        /// <summary>热开启：把已经打开的设置页滑条切到档位模式。</summary>
        public static void OnEnabled()
        {
            SyncOpened();
            global::ClueDetail.Core.Log.Info(
                "搜索次数上限已启用：" +
                $"滑条模式 = {Mode}（linear 上限 {SliderMax?.Value}，ladder {Ladder.Length} 档），" +
                $"覆盖开关 = {OverrideUI?.Value}，覆盖值 = {OverrideScanLimit?.Value}。");
        }

        /// <summary>热关闭：把滑条恢复原版 1..10（设置页开着时立刻收掉档位范围）。</summary>
        public static void OnDisabled()
        {
            SyncOpened();
            global::ClueDetail.Core.Log.Info("搜索次数上限已停用：滑条与上限恢复原版 1..10。");
        }
    }
}
