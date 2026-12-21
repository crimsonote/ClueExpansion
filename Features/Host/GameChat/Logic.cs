using System.Collections.Generic;
using ClueDetail.Core.Language;
using Protocol;
using ServerDevice = Server.Game.Device;
using ServerDeviceManager = Server.Game.DeviceManager;
using ServerGamePlayer = Server.Game.Player;
using ServerGameRoom = Server.Game.GameRoom;
using ServerTimeManager = Server.Game.TimeManager;

namespace ClueDetail.Features.Host.GameChat
{
    internal partial class GameChatFeature
    {
        // ══════════════════ 分发 ══════════════════

        /// <summary>
        /// 命令分发（在主线程 <c>room.Push</c> 里执行）——统一走
        /// <see cref="ChatCommandTable"/>，这里只保留一个薄包装。
        /// </summary>
        /// <remarks>
        /// 命令的归属 / 频道 / 别名 / 吞包标志都在注册表里；本方法不再有 <c>switch</c>。
        /// </remarks>
        internal static bool Dispatch(
            ServerGameRoom room,
            ServerGamePlayer player,
            ChatCommandDef def,
            string arg,
            ChatChannelMask channel,
            int deviceId)
        {
            return ChatCommandTable.Dispatch(room, player, def, arg, channel, deviceId);
        }

        /// <summary>本阶段可用的命令清单（给 <c>/help</c> 与会议报告用）。</summary>
        private static string[] AvailableCommands(ServerGameRoom room, int playerId)
        {
            return ChatCommandTable.HelpLines(room, playerId);
        }

        /// <summary>回执对象自己的玩家 id；PublicInfo 缺失时按 0（未知）处理，文案回退英文。</summary>
        private static int LangOf(ServerGamePlayer player)
        {
            return player != null && player.PublicInfo != null ? player.PublicInfo.PlayerId : 0;
        }

        // ══════════════════ /say ══════════════════

        /// <summary>/say 私聊。只在<b>大厅与会议</b>阶段可用；发信机频道不参与。</summary>
        private static void CmdSay(ServerGameRoom room, ServerGamePlayer player, string arg)
        {
            // 2026-10-28 起调查阶段也可用（黑队沟通需要）。
            if (room.State != EGameState.Lobby && room.State != EGameState.Trial && room.State != EGameState.Detective)
            {
                Reply(room, player, LanguageText.T(LangOf(player), "say.phase"));
                return;
            }

            string[] parts = arg.Split(new[] { ' ', '\t' }, global::System.StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
            {
                Reply(room, player, LanguageText.T(LangOf(player), "say.usage.zero"));
                return;
            }

            string who = parts[0];
            string message = arg.Substring(arg.IndexOf(who, global::System.StringComparison.Ordinal) + who.Length).Trim();
            if (message.Length == 0)
            {
                Reply(room, player, LanguageText.T(LangOf(player), "say.usage"));
                return;
            }

            ServerGamePlayer target;
            if (who == "0")
            {
                // 0 = 黑队暗道：黑幕 ↔ 黑。
                // 分开报错：不是黑队 / 是黑队但队友不在线，两种原因不能混成一句。
                if (!IsBlackTeam(room, player))
                {
                    Reply(room, player, LanguageText.T(LangOf(player), "say.zeroOnlyBlack"));
                    return;
                }

                target = FindPartner(room, player);
                if (target == null)
                {
                    Reply(room, player, LanguageText.T(LangOf(player), "say.partnerOffline"));
                    return;
                }
            }
            else
            {
                target = FindTarget(room, who);
                if (target == null)
                {
                    Reply(room, player, LanguageText.T(LangOf(player), "say.targetNotFound", who));
                    return;
                }
            }

            if (target == player)
            {
                Reply(room, player, LanguageText.T(LangOf(player), "say.self"));
                return;
            }

            // ⚠️ 2026-10-24 改（配合 DT 的「生死互通」）：**允许私聊死者**。
            // IsDead 的语义是「**这条消息的作者是死者**」——只有发送者已死才标。
            // 活人发给死者的那条、以及回给活人的回执，都必须保持正常样式，
            // 否则发送者自己的回执也会变成死者腔。
            bool senderDead = !player.IsAlive;

            // 只有双方可见：目标一份、发送者一份回执，其余人一个字节都不发。
            SendChat(room, target, player,
                LanguageText.T(LangOf(player), "say.toTarget", player.Name, message), senderDead);
            SendChat(room, player, player,
                LanguageText.T(LangOf(player), "say.sent", target.Name, message), senderDead);
        }

        /// <summary>自己是不是黑队（黑幕或黑）。</summary>
        private static bool IsBlackTeam(ServerGameRoom room, ServerGamePlayer self)
        {
            if (room == null || self == null)
            {
                return false;
            }

            return room.MasterMind == self || self.Color == EPlayerColor.Dark || self.Color == EPlayerColor.Black;
        }

        /// <summary>
        /// 黑队暗道：黑幕 ↔ 黑。返回对方；自己不是这两者时返回 null。
        /// </summary>
        private static ServerGamePlayer FindPartner(ServerGameRoom room, ServerGamePlayer self)
        {
            if (room == null || room.Players == null || self == null)
            {
                return null;
            }

            bool isMastermind = room.MasterMind == self || self.Color == EPlayerColor.Dark;
            bool isBlack = !isMastermind && self.Color == EPlayerColor.Black;
            if (!isMastermind && !isBlack)
            {
                return null;
            }

            // 黑 → 黑幕：黑幕可能是 AI 假人，不一定在 room.Players 里，直接取 MasterMind。
            if (isBlack)
            {
                return room.MasterMind;
            }

            // 黑幕 → 黑：黑是真人，必须扫列表。
            for (int i = 0; i < room.Players.Count; i++)
            {
                ServerGamePlayer p = room.Players[i];
                if (p == null || p == self)
                {
                    continue;
                }

                if (p.Color == EPlayerColor.Black)
                {
                    return p;
                }
            }

            return null;
        }
        /// <summary>
        /// /skill [角色名|random]：把技能换成该角色的技能，模型不变（实验性）。
        /// </summary>
        /// <remarks>
        /// 机制：<c>CharacterData.Skill</c> 只是「默认技能」，玩家实际技能由
        /// <c>Player.SkillComponent.Data</c> 决定（0.1.18c :177028）。服务端调
        /// <c>AllocateSkill</c> 换掉它，并只向本人 <c>SendChangeSkill</c> —— 别人看不到，天然匿名。
        /// </remarks>
        private static void CmdSkill(ServerGameRoom room, ServerGamePlayer player, string arg)
        {
            if (room.State != EGameState.PickCharacter && room.State != EGameState.Lobby)
            {
                Reply(room, player, LanguageText.T(LangOf(player), "skill.phase"));
                return;
            }

            string key = arg.Trim();
            if (key.Length == 0)
            {
                Reply(room, player, LanguageText.T(LangOf(player), "skill.usage"));
                return;
            }

            Data.CharacterData data = null;
            if (key == "random" || key == "随机")
            {
                var list = new List<Data.CharacterData>();
                foreach (var c in Managers.Data.CharacterDic.Values)
                {
                    list.Add(c);
                }

                if (list.Count > 0)
                {
                    data = list[new global::System.Random().Next(list.Count)];
                }
            }
            else
            {
                foreach (var c in Managers.Data.CharacterDic.Values)
                {
                    if (c != null && c.Name == key)
                    {
                        data = c;
                        break;
                    }
                }
            }

            if (data == null)
            {
                Reply(room, player, LanguageText.T(LangOf(player), "skill.notFound", key));
                return;
            }

            player.SkillComponent.AllocateSkill(data);
            Reply(room, player, LanguageText.T(LangOf(player), "skill.done", data.Skill));
        }
        /// <summary>按昵称（模糊）或座位号找玩家。</summary>
        private static ServerGamePlayer FindTarget(ServerGameRoom room, string who)
        {
            if (room.Players == null || string.IsNullOrEmpty(who))
            {
                return null;
            }

            // 先按座位号精确匹配（纯数字）
            if (int.TryParse(who, out int pid))
            {
                for (int i = 0; i < room.Players.Count; i++)
                {
                    var p = room.Players[i];
                    if (p != null && p.PublicInfo != null && p.PublicInfo.PlayerId == pid)
                    {
                        return p;
                    }
                }
            }

            // 再按昵称模糊匹配（大小写不敏感；先精确后包含）
            ServerGamePlayer fuzzy = null;
            for (int i = 0; i < room.Players.Count; i++)
            {
                var p = room.Players[i];
                string name = p == null ? null : p.Name;
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                if (string.Equals(name, who, global::System.StringComparison.OrdinalIgnoreCase))
                {
                    return p;
                }

                if (fuzzy == null && name.IndexOf(who, global::System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    fuzzy = p;
                }
            }

            return fuzzy;
        }

        // ══════════════════ /clue ══════════════════

        /// <summary>/clue 搜索自己搜集到的线索。**只在会议阶段可用**（与捉迷藏不同）。</summary>
        /// <summary>每页最多多少个消息气泡（每个气泡 1~3 行）。超过就分页。</summary>
        /// <remarks>
        /// 用户口径 2026-10-19：**以 15 个气泡为上限分页** —— 15 个气泡最多 45 行，
        /// 再多就会把聊天框顶爆，所以超出部分用 /clue ... page:N 翻页。
        /// </remarks>
        private const int MaxBubblesPerPage = 15;

        /// <summary>
        /// 谁能看见行首的 <c>[伪造]</c> 标记：黑方、黑幕、死者。
        /// </summary>
        /// <remarks>
        /// 白方活人只能看到末尾的「其中 N 条可能为伪造」数量提示 —— 具体是哪一条对本局推理
        /// 影响太大，不能给白方。判据按 AGENTS.md §4.9：Black = 黑（杀手）、Dark = 黑幕。
        /// </remarks>
        private static bool CanMarkFake(ServerGamePlayer player)
        {
            if (player == null || player.PublicInfo == null)
            {
                return false;
            }

            if (!player.IsAlive)
            {
                return true;                                    // 死者
            }

            if (player.Color == EPlayerColor.Black)             // 黑（杀手）
            {
                return true;
            }

            if (player.Color == EPlayerColor.Dark)              // 黑幕
            {
                return true;
            }

            ServerGameRoom room = ServerGameRoom.Instance;
            return room != null && room.MasterMind == player;   // 黑幕的另一种表示
        }

        private static void CmdClue(ServerGameRoom room, ServerGamePlayer player, string arg)
        {
            if (room.State != EGameState.Trial)
            {
                Reply(room, player, LanguageText.T(LangOf(player), "clue.phase"));
                return;
            }

            if (player.PublicInfo == null)
            {
                return;
            }

            string query = (arg ?? string.Empty).Trim();
            if (query.Equals("help", global::System.StringComparison.OrdinalIgnoreCase))
            {
                // ⚠️ 2026-10-20（用户口径）：**3 个气泡 × 3 行**，一个气泡一个主题。
                // 早前两种都不合用：3 行挤一个气泡太密（id: 与 page: 没地方写），
                // 4 条单行又太散（占 4 个气泡，每行只讲一句）。
                // 这里交给 Reply → PackBubbles 按 MaxLinesPerMessage=3 自动打包，9 行正好 3 个气泡；
                // 各行宽度按 MaxLineWidth=50 核过（最宽 48），默认配置下不会折行。
                Reply(room, player, null, new List<string>
                {
                    LanguageText.T(LangOf(player), "clue.help.1"),
                    LanguageText.T(LangOf(player), "clue.help.2"),
                    LanguageText.T(LangOf(player), "clue.help.3"),
                    LanguageText.T(LangOf(player), "clue.help.4"),
                    LanguageText.T(LangOf(player), "clue.help.5"),
                    LanguageText.T(LangOf(player), "clue.help.6"),
                    LanguageText.T(LangOf(player), "clue.help.7"),
                    LanguageText.T(LangOf(player), "clue.help.8"),
                    LanguageText.T(LangOf(player), "clue.help.9"),
                });
                return;
            }

            // 剥离分页参数 page:N（它不参与搜索）
            int page = 1;
            var kept = new List<string>();
            foreach (string tk in SplitTokens(query))
            {
                if (tk.StartsWith("page:", global::System.StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(tk.Substring(5), out int pg))
                {
                    page = global::System.Math.Max(1, pg);
                    continue;
                }

                kept.Add(tk);
            }

            query = string.Join(" ", kept.ToArray());

            // ⚠️ 用户口径（2026-10-19）：**单输入命令不许全量**（正常一局线索可达上百条，必然刷屏）；
            // 但只要**给了任何搜索条件**，就允许全量列出结果（超出 15 个气泡则分页）。
            if (string.IsNullOrEmpty(query))
            {
                int total = Search(player, string.Empty).Count;
                Reply(room, player, null, new List<string>
                {
                    LanguageText.T(LangOf(player), "clue.summary.1", total),
                    LanguageText.T(LangOf(player), "clue.summary.2"),
                    LanguageText.T(LangOf(player), "clue.summary.3"),
                });
                return;
            }

            List<ClueRow> rows = Search(player, query);

            var lines = new List<string>();
            lines.Add(LanguageText.T(LangOf(player), "clue.result.count", rows.Count));

            // 黑 / 黑幕 / 死者能看到「哪一条是伪造的」——行首标注；其他人只看得到末尾的数量提示。
            bool markFake = CanMarkFake(player);
            for (int i = 0; i < rows.Count; i++)
            {
                string text = rows[i].Text;
                if (markFake && rows[i].Fake)
                {
                    text = LanguageText.T(LangOf(player), "clue.fakeMark", text);
                }

                lines.Add(text);
            }

            if (rows.Count == 0)
            {
                lines.Add(LanguageText.T(LangOf(player), "clue.result.empty"));
            }

            // 伪造提示只在**会议开始的一次性播报**里出现（Report.SendReport 的 ReportHint）：
            // 「在当前所搜集到的全部线索中，有 N 条可能为伪造」。
            // /clue 是查询工具，不重复这条全局事实 —— 否则每次筛选都弹一次，N 还随条件变，
            // 既重复又没法据此定位哪一条（2026-11-10 用户口径）。

            // 打包成气泡，再按「每页最多 15 个气泡」分页。
            List<List<string>> bubbles = PackBubbles(lines, CurrentWidth());
            int pages = (bubbles.Count + MaxBubblesPerPage - 1) / MaxBubblesPerPage;
            if (pages < 1)
            {
                pages = 1;
            }

            if (page > pages)
            {
                page = pages;
            }

            int startIndex = (page - 1) * MaxBubblesPerPage;
            var pageBubbles = new List<List<string>>();
            for (int i = startIndex; i < bubbles.Count && i < startIndex + MaxBubblesPerPage; i++)
            {
                pageBubbles.Add(bubbles[i]);
            }

            SendBubbles(player, player.PublicInfo.PlayerId, pageBubbles);

            if (pages > 1)
            {
                string tip = page < pages
                    ? LanguageText.T(LangOf(player), "clue.page.next", page, pages, query, page + 1)
                    : LanguageText.T(LangOf(player), "clue.page.last", page, pages);
                SendChat(room, player, player, tip);
            }
        }

        // ══════════════════ /who ══════════════════

        /// <summary>
        /// 列出玩家的 <c>PlayerId</c> 与昵称，方便 <c>/say</c> 指定私聊对象。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>为什么需要这个命令</b>：会议里玩家看到的"座位"是 <c>ESeat</c> 角色位
        /// （0.1.18 :17905，Luna/Miyuki/Rin/Hasung/Noel/Seol），与 <c>PlayerId</c> **没有映射**；
        /// 而 <c>PlayerId</c> 只是进房时分配的**网络槽位号**（<c>GetEmptyID</c> :163818 ——
        /// 16 个槽位里取最小的空闲位、返回位次 + 1，玩家离开即释放）。
        /// 所以界面上根本看不到这个编号，必须给一张对照表。
        /// </para>
        /// <para>任何阶段都可用（大厅里也能先认人再私聊）。</para>
        /// </remarks>
        private static void CmdWho(ServerGameRoom room, ServerGamePlayer player)
        {
            if (room.Players == null || room.Players.Count == 0)
            {
                Reply(room, player, LanguageText.T(LangOf(player), "who.empty"));
                return;
            }

            var list = new List<ServerGamePlayer>();
            for (int i = 0; i < room.Players.Count; i++)
            {
                ServerGamePlayer p = room.Players[i];
                if (p != null && p.PublicInfo != null)
                {
                    list.Add(p);
                }
            }

            list.Sort((a, b) => a.PublicInfo.PlayerId.CompareTo(b.PublicInfo.PlayerId));

            int me = player.PublicInfo != null ? player.PublicInfo.PlayerId : -1;
            var lines = new List<string> { LanguageText.T(LangOf(player), "who.header") };
            for (int i = 0; i < list.Count; i++)
            {
                ServerGamePlayer p = list[i];
                int id = p.PublicInfo.PlayerId;
                string mark = id == me
                    ? LanguageText.T(LangOf(player), "who.you")
                    : (p.IsAlive ? string.Empty : LanguageText.T(LangOf(player), "who.dead"));
                lines.Add(LanguageText.T(LangOf(player), "who.line", id, p.Name, mark));
            }

            Reply(room, player, null, lines);
        }

        // ══════════════════ /help ══════════════════

        /// <summary>报到式帮助：只发本模块的命令，**不吞**（让其它模块继续报各自的）。</summary>
        private static void CmdHelp(ServerGameRoom room, ServerGamePlayer player)
        {
            int id = LangOf(player);
            var lines = new List<string> { LanguageText.T(id, "help.header") };
            lines.AddRange(AvailableCommands(room, id));
            Reply(room, player, null, lines);
        }

        // ══════════════════ 发送 ══════════════════

        /// <summary>给某个玩家发一条（或数条，按 3 行切分）聊天消息。</summary>
        /// <param name="speaker">显示成谁说的话；null = 玩家自己（回执）。</param>
        /// <param name="lines">若干行文本；每 <see cref="MaxLinesPerMessage"/> 行打包成一条消息。</param>
        internal static void Reply(
            ServerGameRoom room, ServerGamePlayer player, string single, List<string> lines = null)
        {
            if (lines == null)
            {
                lines = new List<string> { single ?? string.Empty };
            }

            SendLines(player, player, lines);
        }

        /// <summary>把若干行按 3 行一条拆开发给指定玩家。</summary>
        private static void SendLines(ServerGamePlayer to, ServerGamePlayer speaker, List<string> lines)
        {
            if (to == null || to.Session == null || lines == null || lines.Count == 0)
            {
                return;
            }

            int speakerId = speaker != null && speaker.PublicInfo != null
                ? speaker.PublicInfo.PlayerId
                : 0;

            SendBubbles(to, speakerId, PackBubbles(lines, CurrentWidth()), !to.IsAlive);
        }

        /// <summary>
        /// 把若干行以**发信机频道**（<c>DeviceChat</c>）发给指定玩家 —— 玩家在发信机 UI 里能直接看到。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 为什么需要单独一条：<c>/f</c> 是在发信机的聊天界面里输入的，那个界面消费的是
        /// <c>DeviceChat</c>（客户端 <c>Handle_S_CHAT_MESSAGE</c> :43917 →
        /// <c>Managers.Voice.EnqueueDeviceChat</c>），普通聊天的回执在发信机界面里看不到。
        /// </para>
        /// <para>
        /// 与原版发信机消息同形：<c>PlayerId = 0</c>、带 <c>DeviceId</c> 与 <c>Time</c>、
        /// 只发给操作者本人（不是广播）。
        /// </para>
        /// </remarks>
        internal static void SendDeviceLines(ServerGamePlayer to, int deviceId, List<string> lines)
        {
            if (to == null || to.Session == null || deviceId == 0 || lines == null || lines.Count == 0)
            {
                return;
            }

            int time = 0;
            try
            {
                var tm = ServerTimeManager.Instance;
                time = tm == null ? 0 : tm.SurviveTime;
            }
            catch
            {
                // 取不到时间就发 0（客户端仍显示消息）
            }

            List<List<string>> bubbles = PackBubbles(lines, CurrentWidth());
            for (int i = 0; i < bubbles.Count; i++)
            {
                string text = string.Join("\n", bubbles[i].ToArray());
                if (string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                try
                {
                    to.Session.Send(new S_CHAT_MESSAGE
                    {
                        Type = EChatType.DeviceChat,
                        Text = text,
                        PlayerId = 0,
                        DeviceId = deviceId,
                        Time = time,
                    });
                }
                catch (global::System.Exception ex)
                {
                    global::ClueDetail.Core.Log.Warn($"线索伪造：发信机回执发送失败（{ex.Message}）。");
                    return;
                }
            }
        }

        /// <summary>
        /// 把若干行以**密聊频道**（<c>SecretChat</c>）发给指定玩家 —— 玩家在黑方秘密终端里能直接看到。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <c>/f</c> 只在黑方秘密终端里生效，回执必须回到同一个频道（客户端
        /// <c>Handle_S_CHAT_MESSAGE</c> :43925 的 <c>SecretChat</c> 分支 →
        /// <c>EnqueueDeviceChat(isSecret: true)</c>），否则玩家在秘密终端界面里看不到。
        /// </para>
        /// <para>
        /// 与原版密聊同形：<c>PlayerId = 0</c>、带 <c>DeviceId</c> 与 <c>Time</c>、只发给操作者本人。
        /// 不设 <c>Seq</c>（客户端 <c>SecretChatMirror.Add</c> 只在 <c>Seq != 0</c> 时去重）。
        /// </para>
        /// </remarks>
        internal static void SendSecretLines(ServerGamePlayer to, int deviceId, List<string> lines, bool truncate = true)
        {
            if (to == null || to.Session == null || lines == null || lines.Count == 0)
            {
                return;
            }

            int time = 0;
            try
            {
                var tm = ServerTimeManager.Instance;
                time = tm == null ? 0 : tm.SurviveTime;
            }
            catch
            {
                // 取不到时间就发 0（客户端仍显示消息）
            }

            List<List<string>> bubbles = PackBubbles(lines, CurrentWidth());
            for (int i = 0; i < bubbles.Count; i++)
            {
                string text = string.Join("\n", bubbles[i].ToArray());
                if (string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                try
                {
                    to.Session.Send(new S_CHAT_MESSAGE
                    {
                        Type = EChatType.SecretChat,
                        Text = text,
                        PlayerId = 0,
                        DeviceId = deviceId,
                        Time = time,
                    });
                }
                catch (global::System.Exception ex)
                {
                    global::ClueDetail.Core.Log.Warn($"线索伪造：密聊回执发送失败（{ex.Message}）。");
                    return;
                }
            }
        }

        /// <summary>按命令的来源频道回执：Public → 普通聊天；Device → 发信机；Secret → 黑方秘密终端。</summary>
        internal static void ReplyByChannel(
            ServerGameRoom room,
            ServerGamePlayer player,
            ChatChannelMask channel,
            int deviceId,
            string single,
            List<string> lines)
        {
            if (lines == null)
            {
                lines = new List<string> { single ?? string.Empty };
            }

            if (channel == ChatChannelMask.Secret)
            {
                SendSecretLines(player, deviceId, lines);
                return;
            }

            if (channel == ChatChannelMask.Device)
            {
                SendDeviceLines(player, deviceId, lines);
                return;
            }

            Reply(room, player, null, lines);
        }

        /// <summary>当前的折行宽度（配置热读，带比例字体的保守余量）。</summary>
        /// <remarks>
        /// 配置值按等宽口径书写（CJK=2、ASCII=1），而聊天气泡用 TMP 比例字体，
        /// 英文与大写字母实际更宽；乘 0.8 留余量，避免折行后仍超出气泡被 TMP 省略。
        /// </remarks>
        private static int CurrentWidth()
        {
            int raw = MaxLineWidth != null ? MaxLineWidth.Value : 50;
            return global::System.Math.Max(20, (int)(raw * 0.8f));
        }

        /// <summary>
        /// 把「逻辑行」打包成「消息气泡」，每个气泡 ≤ <see cref="MaxLinesPerMessage"/> 行。
        /// </summary>
        /// <remarks>
        /// <para>
        /// **一条线索允许被拆到多个气泡**（用户口径 2026-10-19 修订：整条挪走会浪费气泡容量），
        /// 但断开处必须**主动截断并加 <c>…</c>** —— 否则玩家会把它当成两条不同的线索。
        /// </para>
        /// <para>
        /// 截断是**真的裁掉行尾 1~2 个字符**以容纳 <c>…</c>（用户口径："需要主动截断文本"）——
        /// 那些字符**不会**接回下一个气泡，代价是丢掉极少量字数。为此把裁切量压到最小：
        /// 先试"原样 + …"，放得下就一个字都不删。
        /// </para>
        /// <para>
        /// ⚠️ 只在**同一条线索**被拆开时打标记；气泡恰好在两条线索之间结束时不打（那不是续行）。
        /// </para>
        /// </remarks>
        private static List<List<string>> PackBubbles(List<string> lines, int width, bool truncateOnContinue = true)
        {
            var bubbles = new List<List<string>>();
            var current = new List<string>();

            for (int i = 0; i < lines.Count; i++)
            {
                List<string> block = WrapLine(lines[i], width);
                for (int k = 0; k < block.Count; k++)
                {
                    if (current.Count >= MaxLinesPerMessage)
                    {
                        bubbles.Add(current);
                        current = new List<string>();
                    }

                    current.Add(block[k]);

                    if (current.Count >= MaxLinesPerMessage)
                    {
                        // 本条线索还有后续（k+1 < block.Count）⇒ 这是"续行断点"，打省略号。
                        if (k + 1 < block.Count)
                        {
                            current[current.Count - 1] =
                                TruncateWithEllipsis(current[current.Count - 1], width);
                        }

                        bubbles.Add(current);
                        current = new List<string>();
                    }
                }
            }

            if (current.Count > 0)
            {
                bubbles.Add(current);
            }

            return bubbles;
        }

        /// <summary>在不超过 <paramref name="width"/> 显示宽度的前提下给行尾加 <c>…</c>。</summary>
        private static string TruncateWithEllipsis(string text, int width)
        {
            const string ellipsis = "…";
            if (string.IsNullOrEmpty(text))
            {
                return ellipsis;
            }

            if (WidthOfString(text + ellipsis) <= width)
            {
                return text + ellipsis;
            }

            var sb = new global::System.Text.StringBuilder(text);
            while (sb.Length > 0 && WidthOfString(sb.ToString() + ellipsis) > width)
            {
                sb.Length--;
            }

            return sb.ToString().TrimEnd() + ellipsis;
        }

        /// <summary>把打包好的气泡依次发给指定玩家。</summary>
        /// <param name="isDead">是否按「死者消息」渲染（死者的回执 / 死者发出的私聊）。</param>
        private static void SendBubbles(
            ServerGamePlayer to, int speakerId, List<List<string>> bubbles, bool isDead = false)
        {
            if (to == null || to.Session == null || bubbles == null)
            {
                return;
            }

            for (int i = 0; i < bubbles.Count; i++)
            {
                string text = string.Join("\n", bubbles[i].ToArray());
                if (string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                try
                {
                    to.Session.Send(new S_CHAT_MESSAGE
                    {
                        Type = EChatType.NormalChat,
                        Text = text,
                        PlayerId = speakerId,
                        IsDead = isDead,
                    });
                }
                catch (global::System.Exception ex)
                {
                    global::ClueDetail.Core.Log.Warn($"游戏内命令：回执发送失败（{ex.Message}）。");
                    return;
                }
            }
        }

        /// <summary>一条私聊/回执（单行）。</summary>
        /// <param name="isDead">是否按「死者消息」渲染（死者发出的私聊必须带上）。</param>
        private static void SendChat(
            ServerGameRoom room, ServerGamePlayer to, ServerGamePlayer speaker, string text, bool isDead = false)
        {
            if (to == null || to.Session == null)
            {
                return;
            }

            try
            {
                to.Session.Send(new S_CHAT_MESSAGE
                {
                    Type = EChatType.NormalChat,
                    Text = text,
                    PlayerId = speaker != null && speaker.PublicInfo != null ? speaker.PublicInfo.PlayerId : 0,
                    IsDead = isDead,
                });
            }
            catch (global::System.Exception ex)
            {
                global::ClueDetail.Core.Log.Warn($"游戏内命令：私聊发送失败（{ex.Message}）。");
            }
        }

        // ══════════════════ 折行 ══════════════════

        /// <summary>
        /// 按**显示宽度**折行：中文/全角算 2，ASCII 算 1。
        /// </summary>
        /// <remarks>
        /// 优先在分隔符（<c>·</c>、空格、逗号）处断开；找不到合适的断点就硬切。
        /// 空行原样保留（用于排版留白）。
        /// </remarks>
        private static List<string> WrapLine(string text, int maxWidth)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(text) || maxWidth <= 0)
            {
                result.Add(text ?? string.Empty);
                return result;
            }

            var current = new global::System.Text.StringBuilder();
            int width = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                int w = DisplayWidth(ch);
                if (width + w > maxWidth && current.Length > 0)
                {
                    int cut = LastBreak(current);
                    if (cut > 0 && cut < current.Length)
                    {
                        result.Add(current.ToString().Substring(0, cut).TrimEnd());
                        string rest = current.ToString().Substring(cut).TrimStart();
                        current.Clear();
                        current.Append(rest);
                        width = WidthOfString(rest);
                    }
                    else
                    {
                        result.Add(current.ToString().TrimEnd());
                        current.Clear();
                        width = 0;
                    }
                }

                current.Append(ch);
                width += w;
            }

            if (current.Length > 0)
            {
                result.Add(current.ToString().TrimEnd());
            }

            if (result.Count == 0)
            {
                result.Add(string.Empty);
            }

            return result;
        }

        /// <summary>在已累积的文本里找最后一个可断处（返回断点后的下标）。</summary>
        private static int LastBreak(global::System.Text.StringBuilder sb)
        {
            for (int i = sb.Length - 1; i > 0; i--)
            {
                char c = sb[i];
                if (c == ' ' || c == '·' || c == '，' || c == '、' || c == '/' || c == '：')
                {
                    return i + 1;
                }
            }

            return -1;
        }

        private static int WidthOfString(string s)
        {
            int w = 0;
            for (int i = 0; i < s.Length; i++)
            {
                w += DisplayWidth(s[i]);
            }

            return w;
        }

        /// <summary>单字符显示宽度：CJK / 全角 = 2，其余 = 1。</summary>
        private static int DisplayWidth(char c)
        {
            if (c < 0x1100)
            {
                return 1;
            }

            bool wide = (c >= 0x1100 && c <= 0x115F)
                        || (c >= 0x2E80 && c <= 0xA4CF)
                        || (c >= 0xAC00 && c <= 0xD7A3)
                        || (c >= 0xF900 && c <= 0xFAFF)
                        || (c >= 0xFE30 && c <= 0xFE6F)
                        || (c >= 0xFF00 && c <= 0xFF60)
                        || (c >= 0xFFE0 && c <= 0xFFE6);
            return wide ? 2 : 1;
        }

        // ══════════════════ 本地化 ══════════════════

        /// <summary>
        /// 房间显示名（与客户端线索行同一套：RoomDic → ERoomType 名 → GetText）。
        /// </summary>
        /// <remarks>
        /// 先查本模块的房间名表 <c>room.&lt;ERoomType&gt;</c>（按收件人语言），
        /// 没有再回退 <c>Managers.GetText</c>（房主语言）。
        /// 词条来源：0.1.18 的旧版 TextData 导出，个别名字可能与 0.2.x 官方不同；
        /// DefaultRoom / WaitingRoom / DarkRoom 没有导出值，走回退。
        /// </remarks>
        private static string RoomNameOf(int roomId, int viewerId)
        {
            try
            {
                if (Managers.Data.RoomDic.TryGetValue(roomId, out var data))
                {
                    string key = global::System.Enum.GetName(typeof(ERoomType), data.Type);
                    if (!string.IsNullOrEmpty(key)
                        && LanguageText.TryT(viewerId, "room." + key, out string localized))
                    {
                        return localized;
                    }

                    string text = Managers.GetText(key);
                    return string.IsNullOrEmpty(text) || text == key ? key : text;
                }
            }
            catch
            {
                // 取不到就退回房间号
            }

            return LanguageText.T(viewerId, "clue.roomFallback", roomId);
        }

        /// <summary>活动显示名：按查看者语言取（<see cref="GameText"/>），不再直接用房主语言的词条表。</summary>
        private static string WhatNameOf(int what, int viewerId)
        {
            return GameText.What(what, viewerId);
        }

        /// <summary>游戏内时钟（与 <c>Util.FormatTimeSentence</c> 同口径：1 小时 = 60 SurviveTime 秒）。</summary>
        private static string ClockOf(int seconds)
        {
            int hour = seconds / 60;
            int minute = seconds % 60;
            string meridiem = hour < 12 ? "am" : "pm";
            if (hour > 12)
            {
                hour -= 12;
            }

            return $"{hour:00}:{minute:00} {meridiem}";
        }
    }
}
