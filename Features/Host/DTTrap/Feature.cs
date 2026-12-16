using BepInEx.Configuration;
using ClueDetail.Core;

namespace ClueDetail.Features.Host.DTTrap
{
    /// <summary>
    /// 实验性：三处 DT 点的小熊破坏陷阱（花园水池 / 教室蜡烛法阵 / 电脑室黑洞）。
    /// </summary>
    /// <remarks>
    /// 口径（2026-11 用户定稿）：
    /// <list type="bullet">
    /// <item>小熊只对黑可见、可操作；破坏完成需可配置秒数（默认 3 秒）；</item>
    /// <item>破坏完成时在设施的可搜索部件上写一条“黑 切断了电力”的角色线索；</item>
    /// <item>白 / 黑幕触发水池、法阵、黑洞传送时死亡并触发对应 DT 藏尸；黑永不死亡；</item>
    /// <item>任何藏尸事件（无论来源）都会让对应破坏立即失效；</item>
    /// <item>地图图钉表示“这里可以破坏”，不是“已经破坏完成”。</item>
    /// </list>
    /// </remarks>
    [PatchFeature(
        "ClueDTTrap",
        "实验性：花园水池、教室蜡烛法阵、电脑室黑洞旁各有一只只有黑能看见的小熊。" +
        "黑按 E 完成 3 秒破坏后，设施进入陷阱状态，并在设施的可搜索部件上留下“黑 切断了电力”线索。" +
        "白 / 黑幕第一个完成水池、最后一个完成法阵，或从激活的黑洞任一端传送时死亡并触发 DT 藏尸；黑永不死亡。" +
        "破坏期间会调整任务链优先级、控制黑洞激活；任何藏尸事件都会立即让对应破坏失效，" +
        "并停止为小熊分配假主人、图钉与读条资格。解除需 2 秒读条，武装后 1.5 秒内不会开始解除。" +
        "小熊只对黑可见，黑靠近才能操作；地图图钉只在“可以破坏”时出现。",
        defaultEnabled: false,
        side: FeatureSide.Host)]
    internal partial class DTTrapFeature
    {
        // ══════════════════ 配置 ══════════════════

        public static ConfigEntry<bool> EnablePond { get; private set; }
        public static ConfigEntry<bool> EnableOccult { get; private set; }
        public static ConfigEntry<bool> EnableWarp { get; private set; }

        public static ConfigEntry<float> PosPondX { get; private set; }
        public static ConfigEntry<float> PosPondY { get; private set; }
        public static ConfigEntry<float> PosOccultX { get; private set; }
        public static ConfigEntry<float> PosOccultY { get; private set; }
        public static ConfigEntry<float> PosWarpX { get; private set; }
        public static ConfigEntry<float> PosWarpY { get; private set; }

        public static ConfigEntry<float> BreakSeconds { get; private set; }
        public static ConfigEntry<int> ArmCooldownSeconds { get; private set; }
        public static ConfigEntry<float> DisarmCooldownSeconds { get; private set; }
        public static ConfigEntry<float> DisarmSeconds { get; private set; }
        public static ConfigEntry<float> InteractRadius { get; private set; }
        public static ConfigEntry<string> BlackMode { get; private set; }
        public static ConfigEntry<string> ClueAnchor { get; private set; }
        public static ConfigEntry<bool> MarkMap { get; private set; }

        public static ConfigEntry<bool> ReplayTape { get; private set; }
        public static ConfigEntry<bool> ReplayVictimTape { get; private set; }
        public static ConfigEntry<bool> ReplayBlackShot { get; private set; }
        public static ConfigEntry<string> ReplayMode { get; private set; }
        /// <summary>是否修正回放磁带的镜头注入（0.2.0 的 AreaSnapShot.CameraTargetId 是设备 ID）。</summary>
        public static ConfigEntry<bool> FixTapeCamera { get; private set; }

        public static void Bind(ConfigFile config, string section)
        {
            EnablePond = config.Bind(section, "EnablePond", true, "是否启用花园水池的小熊破坏点。");
            EnableOccult = config.Bind(section, "EnableOccult", true, "是否启用教室蜡烛法阵的小熊破坏点。");
            EnableWarp = config.Bind(section, "EnableWarp", true, "是否启用电脑室黑洞的小熊破坏点。");

            PosPondX = config.Bind(section, "PosPondX", 9039f, "水池小熊的 X 坐标（默认在水池中央附近，实机需复核可达性）。");
            PosPondY = config.Bind(section, "PosPondY", 5000f, "水池小熊的 Y 坐标（默认在水池中央附近，实机需复核可达性）。");
            PosOccultX = config.Bind(section, "PosOccultX", 3458f, "法阵小熊的 X 坐标（默认在蜡烛圈中心）。");
            PosOccultY = config.Bind(section, "PosOccultY", 5607f, "法阵小熊的 Y 坐标（默认在蜡烛圈中心，对齐 SchoolOccultTrick 的 3458,5607）。");
            PosWarpX = config.Bind(section, "PosWarpX", 8962f, "黑洞小熊的 X 坐标（默认在电脑室 WarpScience 附近，实机需复核可达性）。");
            PosWarpY = config.Bind(section, "PosWarpY", 3459f, "黑洞小熊的 Y 坐标（默认在电脑室 WarpScience 附近，实机需复核可达性）。");

            BreakSeconds = config.Bind(
                section,
                "BreakSeconds",
                3f,
                "黑完成一次破坏需要多少秒（默认 3）。\n" +
                "中途离开会保留已推进的进度。");

            ArmCooldownSeconds = config.Bind(
                section,
                "ArmCooldownSeconds",
                30,
                "全局武装冷却（秒）：任意小熊破坏完成后，多少秒内不能再武装任何小熊。\n" +
                "默认 30。");

            InteractRadius = config.Bind(
                section,
                "InteractRadius",
                120f,
                "“假主人”的进入半径（游戏单位）。\n" +
                "黑只在这个距离内才会变成小熊主人、看到按 E 提示；离开半径是它的 4/3。");

            BlackMode = config.Bind(
                section,
                "BlackMode",
                "Keep",
                new ConfigDescription(
                    "黑触发陷阱时怎么处理：\n" +
                    "Keep = 黑正常完成/传送，不死亡、不扣刀；陷阱保持，水池/法阵进入 10 秒强制；黑洞等下一个人。\n" +
                    "Block = 只阻止武装后新开始的水池钓鱼、法阵蜡烛交互、黑洞传送；已开始的操作不会被 Block 打断，但钓鱼完成仍会进入陷阱判定。\n" +
                    "Cancel = 黑完成/传送时取消这次破坏（小熊重置、撤图钉），不死亡；操作照常。\n" +
                    "三档都不会让黑死亡。",
                    new AcceptableValueList<string>("Keep", "Block", "Cancel")));

            ClueAnchor = config.Bind(
                section,
                "ClueAnchor",
                "Nearest",
                new ConfigDescription(
                    "“黑 切断了电力”线索挂在哪个可搜索部件上：\n" +
                    "Nearest = 水池用离熊最近的钓竿、法阵用离熊最近的蜡烛、黑洞用 WarpScience。\n" +
                    "First = 水池 FishingList 第一根、法阵 OccultCandleList 第一根、黑洞 WarpScience。",
                    new AcceptableValueList<string>("Nearest", "First")));

            MarkMap = config.Bind(
                section,
                "MarkMap",
                true,
                "是否为黑发送“这里可以破坏”的地图图钉与平板条目。\n" +
                "图钉只在可破坏时出现，武装完成/冷却中/出刀次数不足时消失。");

            ReplayTape = config.Bind(
                section,
                "ReplayTape",
                true,
                "是否为本功能的破坏/死亡补回放磁带（服务端）。\n" +
                "默认 Auto 模式下，若捉迷藏 EndReplay 回放处于激活状态会自动跳过，避免冲突。");

            ReplayVictimTape = config.Bind(
                section,
                "ReplayVictimTape",
                false,
                "是否让死者客户端录一段“死亡现场”磁带。\n" +
                "⚠ 原版回放会把磁带录制者当成黑影；要消除死者的黑影，需要客户端同时启用「ClueTrapReplay」。\n" +
                "默认关闭，避免未启用客户端补丁时看到死者黑影。");

            ReplayBlackShot = config.Bind(
                section,
                "ReplayBlackShot",
                true,
                "是否在死亡时额外录一段“与此同时黑在哪里”的磁带，排在死亡磁带之后。\n" +
                "用于在回放里揭示黑的位置；黑本来就会以黑影显示。");

            ReplayMode = config.Bind(
                section,
                "ReplayMode",
                "Auto",
                new ConfigDescription(
                    "回放磁带模式：\n" +
                    "Auto = 默认；若捉迷藏 EndReplay 回放激活则跳过，否则使用香草回放磁带。\n" +
                    "Off = 不补任何磁带（仍会把黑 RecordTime 清零，避免串带）。\n" +
                    "ForceVanilla = 仅在捉迷藏回放未激活时强制发送；已激活时会让步并告警一次，避免双开冲突。",
                    new AcceptableValueList<string>("Auto", "Off", "ForceVanilla")));

            FixTapeCamera = config.Bind(
                section,
                "FixTapeCamera",
                true,
                "修正死者磁带的镜头注入：0.2.0 的 AreaSnapShot.CameraTargetId 是设备 ID，" +
                "旧代码把受害者玩家 ID 写进去会查错设备；true = 不再注入 AreaShot（保留首帧换黑与受害者出场）。");
        }

        // ══════════════════ 生命周期 ══════════════════

        public static void OnLoaded()
        {
            TrapStates.ResetAll();
            DTTrapReplay.Clear();
            MigrateOccultPosition();
        }

        /// <summary>
        /// 旧默认坐标 (3458,5850) 在法阵北侧；新默认是蜡烛圈中心 (3458,5607)。
        /// 仅在用户没改过旧默认时做一次性迁移，避免覆盖手工坐标。
        /// </summary>
        private static void MigrateOccultPosition()
        {
            if (PosOccultX == null || PosOccultY == null)
            {
                return;
            }

            bool oldX = global::System.Math.Abs(PosOccultX.Value - 3458f) < 0.01f;
            bool oldY = global::System.Math.Abs(PosOccultY.Value - 5850f) < 0.01f;
            if (!oldX || !oldY)
            {
                return;
            }

            PosOccultY.Value = 5607f;
            global::ClueDetail.Core.Log.Info(
                "DT陷阱：法阵小熊坐标从旧默认 (3458,5850) 迁移到蜡烛圈中心 (3458,5607)。");
        }

        public static void OnEnabled()
        {
            TrapStates.ResetAll();
            MigrateOccultPosition();
            Logic.ResetRoundState();

            // 大厅 / 选人阶段不要建设备：TrapDevice.SetInfo 需要地图区域。
            // 真正的初始化为 StartSurvive 的 Postfix；局中热开则这里补。
            if (Logic.IsSurvive)
            {
                Logic.EnsureDevices();
                Logic.ResetBears();
                Logic.SyncAll();
            }

            global::ClueDetail.Core.Log.Info("DT陷阱：功能已热开启。");
        }

        public static void OnDisabled()
        {
            Logic.CleanupAll();
            DTTrapReplay.Clear();
            Death.Reset();
            TrapStates.ResetAll();
            global::ClueDetail.Core.Log.Info("DT陷阱：功能已热关闭。");
        }

        // ══════════════════ 配置读取 ══════════════════

        internal static bool KindEnabled(TrapKind kind)
        {
            switch (kind)
            {
                case TrapKind.Pond:
                    return EnablePond == null || EnablePond.Value;
                case TrapKind.Occult:
                    return EnableOccult == null || EnableOccult.Value;
                default:
                    return EnableWarp == null || EnableWarp.Value;
            }
        }

        internal static float XOf(TrapKind kind)
        {
            switch (kind)
            {
                case TrapKind.Pond:
                    return PosPondX != null ? PosPondX.Value : 9039f;
                case TrapKind.Occult:
                    return PosOccultX != null ? PosOccultX.Value : 3458f;
                default:
                    return PosWarpX != null ? PosWarpX.Value : 8962f;
            }
        }

        internal static float YOf(TrapKind kind)
        {
            switch (kind)
            {
                case TrapKind.Pond:
                    return PosPondY != null ? PosPondY.Value : 5000f;
                case TrapKind.Occult:
                    return PosOccultY != null ? PosOccultY.Value : 5607f;
                default:
                    return PosWarpY != null ? PosWarpY.Value : 3459f;
            }
        }

        internal static float BreakSecondsValue
        {
            get
            {
                float v = BreakSeconds != null ? BreakSeconds.Value : 3f;
                return v < 0.5f ? 0.5f : v;
            }
        }

        internal static int ArmCooldownValue
        {
            get
            {
                int v = ArmCooldownSeconds != null ? ArmCooldownSeconds.Value : 30;
                return v < 0 ? 0 : v;
            }
        }

        internal static float DisarmCooldownValue
        {
            get
            {
                float v = DisarmCooldownSeconds != null ? DisarmCooldownSeconds.Value : 1.5f;
                return v < 0f ? 0f : v;
            }
        }

        internal static float DisarmSecondsValue
        {
            get
            {
                float v = DisarmSeconds != null ? DisarmSeconds.Value : 2f;
                return v < 0.5f ? 0.5f : v;
            }
        }

        internal static float EnterRadiusSq
        {
            get
            {
                float r = InteractRadius != null ? InteractRadius.Value : 120f;
                return r * r;
            }
        }

        internal static float ExitRadiusSq
        {
            get
            {
                float r = InteractRadius != null ? InteractRadius.Value : 120f;
                r *= 4f / 3f;
                return r * r;
            }
        }

        internal static BlackBehaviorKind BlackBehavior
        {
            get
            {
                string v = BlackMode != null ? BlackMode.Value : null;
                if (string.Equals(v, "Block", global::System.StringComparison.OrdinalIgnoreCase))
                {
                    return BlackBehaviorKind.Block;
                }

                if (string.Equals(v, "Cancel", global::System.StringComparison.OrdinalIgnoreCase))
                {
                    return BlackBehaviorKind.Cancel;
                }

                return BlackBehaviorKind.Keep;
            }
        }

        internal static bool NearestClue
        {
            get
            {
                string v = ClueAnchor != null ? ClueAnchor.Value : null;
                return !string.Equals(v, "First", global::System.StringComparison.OrdinalIgnoreCase);
            }
        }

        internal static bool MarkMapValue => MarkMap == null || MarkMap.Value;

        internal static bool ReplayTapeValue => ReplayTape == null || ReplayTape.Value;
        internal static bool ReplayVictimTapeValue => ReplayVictimTape != null && ReplayVictimTape.Value;
        internal static bool ReplayBlackShotValue => ReplayBlackShot == null || ReplayBlackShot.Value;
        internal static bool FixTapeCameraValue => FixTapeCamera == null || FixTapeCamera.Value;

        internal static bool ReplayModeOff
        {
            get
            {
                string v = ReplayMode != null ? ReplayMode.Value : null;
                return string.Equals(v, "Off", global::System.StringComparison.OrdinalIgnoreCase);
            }
        }

        internal static bool ReplayModeForce
        {
            get
            {
                string v = ReplayMode != null ? ReplayMode.Value : null;
                return string.Equals(v, "ForceVanilla", global::System.StringComparison.OrdinalIgnoreCase);
            }
        }

        // ══════════════════ 常量 ══════════════════

        internal const int PondBearId = 900111;
        internal const int OccultBearId = 900112;
        internal const int WarpBearId = 900113;

        internal const int BarItemId = 1039;
        internal const int BarMax = 24;
        internal const int BarStepMs = 100;
        internal const float ResendSeconds = 1.5f;
    }

    internal enum BlackBehaviorKind
    {
        Keep = 0,
        Block = 1,
        Cancel = 2,
    }
}
