using BepInEx.Configuration;
using ClueDetail.Core;

namespace ClueDetail.Features.Host.GameChat
{
    /// <summary>
    /// 房主侧：游戏内聊天框的**命令**（<c>/say</c>、<c>/clue</c>、<c>/help</c>）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>为什么是服务端功能</b>：命令要影响别人（私聊要只送达两个人）⇒ 必须在房主的进程里拦截
    /// <c>HostPacketHandler.Handle_C_CHAT_MESSAGE</c>（0.1.18 :177661，<c>public static</c>），
    /// 再用 <c>player.Session.Send(...)</c> 单发。客户端不需要装本模块。
    /// </para>
    /// <para>
    /// <b>与其它模块共存的三条约定</b>（2026-10-19 定案，见 <c>docs/游戏内命令.md</c>）：
    /// <list type="number">
    /// <item><b>只认领自己的命令名</b>：名字不匹配就 <c>return true</c> 放行 ⇒ 别人的命令原样流过去；</item>
    /// <item><b>认领了就吞</b>：处理完 <c>return false</c>，命令不会变成聊天广播；</item>
    /// <item><b><c>/help</c> 只"报到"不吞</b>：发自己的帮助后 <c>return true</c>，
    /// 让链上后面的模块（如捉迷藏）继续报各自的帮助 —— 这样**多个模块的帮助都能到达玩家**。</item>
    /// </list>
    /// ⚠️ 必须用 <c>[HarmonyPriority(Priority.First)]</c> 抢在默认优先级（捉迷藏是 <c>Normal</c>）之前，
    /// 否则对方先吞掉 <c>/help</c>，我们连报到机会都没有。
    /// </para>
    /// <para>
    /// <b>阶段门禁</b>：<c>/say</c> 只在<b>大厅与会议</b>可用；<c>/clue</c> 只在<b>会议</b>可用；
    /// <c>/help</c> 任何阶段都可报到。**发信机频道（<c>DeviceChat/SecretChat</c>）不参与**
    /// —— 非 <c>NormalChat</c> 一律放行给原版。
    /// </para>
    /// <para>
    /// <b>颜色</b>：服务端做不到 —— 客户端 <c>Handle_S_CHAT_MESSAGE</c> 会先
    /// <c>Util.NeutralizeRichText</c>（:43911）把 <c>&lt;</c> 换成 <c>&lt;+零宽字符</c>，
    /// 任何 <c>&lt;color&gt;</c> 都会失效。所以一律**纯文本标注**（如 <c>[私聊]</c>）。
    /// </para>
    /// </remarks>
    [PatchFeature(
        "GameChat",
        "房主侧：游戏内聊天框命令。 /say <昵称|ID> <消息> 私聊（仅大厅与会议，只有双方可见）； /clue [条件] 搜索自己搜集到的线索（仅会议）； /help 报到式帮助（不吞噬，其它模块的帮助也能显示）。",
        defaultEnabled: true,
        side: FeatureSide.Host)]
    internal partial class GameChatFeature
    {
        /// <summary>一行最多多少"显示宽度"（中文字按 2 计、ASCII 按 1 计）。</summary>
        /// <remarks>
        /// 聊天气泡宽度固定，超出的部分会被 TMP 直接截断（实机截图里就出现过
        /// "…最后被识别于身份验证屏幕" 被切掉）。所以先用它折行，再按 3 行一条打包。
        /// </remarks>
        public static ConfigEntry<int> MaxLineWidth { get; private set; }

        /// <summary>会议开局报告末尾是否追加“已搜索尸体的死亡信息”。</summary>
        public static ConfigEntry<bool> DeathSummary { get; private set; }

        /// <summary>
        /// 死亡报告是否提供「自动报告尸体」的发现位置。
        /// </summary>
        /// <remarks>
        /// 关闭（默认）= 完全保持原样（模糊/精确时间 + 死亡房间 + 死因）。
        /// 开启 = 只把「自动报告尸体」（<c>DiscoverdDone &amp;&amp; !IsReport</c>，自动进入调查、
        /// 非玩家手动报告）改为「…死于X，被发现于&lt;尸体当前位置&gt;」；
        /// 位置复用原版尸体档案口径 <c>Corpse.SendScanInfo</c> 的
        /// <c>RoomId = GetArea(DeviceInfo.Pos)</c>。手动报告行不变。
        /// </remarks>
        public static ConfigEntry<bool> AutoReportedFoundLocation { get; private set; }

        /// <summary>单条聊天消息最多渲染 2 行（0.2.0 <c>TrialChatEntry.MAX_LINES = 2</c>，:96930）。</summary>
        /// <remarks>
        /// 0.2.0 的聊天面板改成了 <c>UI_TrialChat</c> / <c>TrialChatEntry</c>：气泡最多 2 行，
        /// 超过 2 行会**自动缩字号（18→16）并加省略号**（<c>SetInfo</c> :97065-97072），
        /// 不会撑破布局，但会丢字。所以命令回执仍要主动按 2 行一段拆成多条消息。
        /// </remarks>
        internal const int MaxLinesPerMessage = 2;

        internal static bool DeathSummaryEnabled => DeathSummary == null || DeathSummary.Value;

        /// <summary>自动报告尸体是否改用「被发现于当前位置」。</summary>
        internal static bool AutoReportedFoundLocationEnabled =>
            AutoReportedFoundLocation != null && AutoReportedFoundLocation.Value;

        public static void Bind(ConfigFile config, string section)
        {
            MaxLineWidth = config.Bind(
                section,
                "MaxLineWidth",
                42,
                new ConfigDescription(
                    "一条线索最多显示多宽（中文算 2、ASCII 算 1）。超出的部分会折到下一行，\n" +
                    "折出来的行同样计入「每条消息最多 2 行」的上限。\n" +
                    "0.2.0 气泡文本区宽 380px、字号 18（TrialChatEntry.TEXT_MAX_WIDTH :96928），\n" +
                    "中文约 21 字 ≈ 42 个半角单位；设得更大只会让气泡触发缩字+省略号。",
                    new AcceptableValueRange<int>(20, 200)));

            DeathSummary = config.Bind(
                section,
                "DeathSummary",
                true,
                "会议开局线索报告的最末尾，为“已经扫描过尸体”的玩家追加基本死亡信息：\n" +
                "死者昵称 / 模糊或精确死亡时间 / 死亡房间 / 死因（刀伤、黑洞、魔法、溺水、其他）。\n" +
                "死者与旁观者自动获得全部线索，因此也会收到全部死亡信息。");

            AutoReportedFoundLocation = config.Bind(
                section,
                "AutoReportedFoundLocation",
                false,
                "死亡报告是否提供「自动报告尸体」的发现位置。\n" +
                "自动报告 = 尸体自动进入调查（不是玩家手动按 E 报告）。\n" +
                "关闭（默认）= 完全保持原样（于<死亡房间>死于死因）。\n" +
                "开启 = 自动报告尸体改为「…死于X，被发现于<尸体当前位置所在房间>」；\n" +
                "位置复用原版尸体档案口径 DeviceInfo.Pos。手动报告行不受影响。");
        }

        /// <summary>
        /// 注册本模块的聊天命令（启动时一次，与开关状态无关）。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 命令的「声明」集中在这里：名字 / 别名 / 用法 / 说明 / 频道 / 阶段 / 是否吞包，
        /// 执行委托仍然指向各自的业务方法。新增命令只加一条
        /// <see cref="ChatCommandDef"/>，<see cref="ChatCommandHook"/> 与 <c>/help</c> 都自动跟上。
        /// </para>
        /// <para>
        /// ⚠️ 阶段门禁（<c>/say</c> 大厅/会议/调查、<c>/clue</c> 仅会议、<c>/f</c> 仅生存）
        /// 仍在各命令内部，表里的 <see cref="ChatCommandDef.HelpPhases"/> 只用于帮助列表过滤 ——
        /// 这样迁移前后行为逐字不变。等抽成共享库时再把门禁上移。
        /// </para>
        /// </remarks>
        public static void OnLoaded()
        {
            ChatCommandTable.Clear();

            ChatCommandTable.Register(new ChatCommandDef
            {
                Name = "say",
                Aliases = new[] { "s" },
                UsageKey = "cmd.say.usage",
                DescriptionKey = "cmd.say.desc",
                Channels = ChatChannelMask.Public,
                HelpPhases = ChatPhaseMask.Lobby | ChatPhaseMask.Trial | ChatPhaseMask.Detective,
                Swallow = true,
                Handler = ctx => CmdSay(ctx.Room, ctx.Player, ctx.Args),
            });

            ChatCommandTable.Register(new ChatCommandDef
            {
                Name = "clue",
                Aliases = new[] { "c" },
                UsageKey = "cmd.clue.usage",
                DescriptionKey = "cmd.clue.desc",
                ExtraHelpKeys = new[] { "cmd.clue.extra.1" },
                Channels = ChatChannelMask.Public,
                HelpPhases = ChatPhaseMask.Trial,
                Swallow = true,
                Handler = ctx => CmdClue(ctx.Room, ctx.Player, ctx.Args),
            });

            ChatCommandTable.Register(new ChatCommandDef
            {
                Name = "who",
                Aliases = new[] { "w" },
                UsageKey = string.Empty,
                DescriptionKey = "cmd.who.desc",
                Channels = ChatChannelMask.Public,
                HelpPhases = ChatPhaseMask.Any,
                Swallow = true,
                Handler = ctx => CmdWho(ctx.Room, ctx.Player),
            });

            ChatCommandTable.Register(new ChatCommandDef
            {
                Name = "help",
                // 不再声明 /h 别名：实机 /h 不接收（被其它模块/原版先处理），
                // 帮助里也不该再显示一个不可用的名字。
                Aliases = new string[0],
                UsageKey = string.Empty,
                DescriptionKey = "cmd.help.desc",
                Channels = ChatChannelMask.Public,
                HelpPhases = ChatPhaseMask.Any,
                // ⚠️ 只报到、不吞：让链上后面的模块（捉迷藏等）继续报各自的帮助。
                Swallow = false,
                Handler = ctx => CmdHelp(ctx.Room, ctx.Player),
            });

            ChatCommandTable.Register(new ChatCommandDef
            {
                Name = "fake",
                Aliases = new[] { "f" },
                UsageKey = "cmd.fake.usage",
                DescriptionKey = "cmd.fake.desc",
                // Public / Device 也认领：在这两处输入 /f 要给一句「只能在黑方秘密终端使用」的提示，
                // 不能放行成普通聊天/发信机留言（会议阶段会广播出去）。
                Channels = ChatChannelMask.Public | ChatChannelMask.Device | ChatChannelMask.Secret,
                // 只有黑方/黑幕认领；白方输入 /f 不拦截（像本模块没注册过）。
                Side = ChatSide.Black,
                HelpPhases = ChatPhaseMask.Survive,
                Swallow = true,
                Handler = ctx => ClueDetail.Features.Host.ClueFake.ClueFakeCommand.Handle(
                    ctx.Room, ctx.Player, ctx.DeviceId, ctx.Args, ctx.Channel),
            });

            // 黑幕转黑：只注册到 /help 列表，供展示；真正的发信机命令由
            // MastermindSelfBlack 自己的补丁执行（Channels=None ⇒ 本表永不认领）。
            ChatCommandTable.Register(new ChatCommandDef
            {
                Name = "selfblack",
                Aliases = new string[0],
                UsageKey = string.Empty,
                DescriptionKey = "cmd.selfblack.desc",
                Channels = ChatChannelMask.None,
                HelpPhases = ChatPhaseMask.Any,
                Swallow = false,
                HelpVisible = () =>
                    FeatureLoader.Enabled<ClueDetail.Features.Host.MastermindSelfBlack.MastermindSelfBlackFeature>()
                    && ClueDetail.Features.Host.MastermindSelfBlack.MastermindSelfBlackFeature.DeviceCommandOn
                    && ClueDetail.Features.Host.MastermindSelfBlack.MastermindSelfBlackFeature.DeviceCommandValue.Length > 0,
                HelpCommand = () =>
                    ClueDetail.Features.Host.MastermindSelfBlack.MastermindSelfBlackFeature.DeviceCommandValue,
            });
        }
    }
}
