using System;
using System.Collections.Generic;
using ClueDetail.Core;
using ClueDetail.Core.Language;
using DummyClient;
using HarmonyLib;
using Protocol;
using Steamworks;
using ServerGameHostPacketHandler = Server.Game.HostPacketHandler;
using ServerGameHostPeerSession = Server.Game.HostPeerSession;
using ServerGamePlayer = Server.Game.Player;
using ServerGameRoom = Server.Game.GameRoom;

namespace ClueDetail.Features.Both.LanguageCommand
{
    internal partial class LanguageCommandFeature
    {
        /// <summary>
        /// 聊天入口：认领 <c>/lang</c> 并交给主线程执行。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 挂载点：<c>Server.Game.HostPacketHandler.Handle_C_CHAT_MESSAGE(IPacketSink, Packet)</c>
        /// （0.2.3 Server.Game/HostPacketHandler.cs:502，<c>public static</c>）。
        /// 发送者解析与其它聊天命令一致：<c>session as HostPeerSession</c> → <c>peer.Player</c>。
        /// </para>
        /// <para>
        /// 只认 <c>NormalChat</c>：发信机 / 密聊频道有自己的占用与冷却逻辑，一个字节都不动。
        /// </para>
        /// <para>
        /// Prefix 里只做「是不是我的命令 / 有没有人先认领」的判断，
        /// 真正的解析与发包经 <c>room.Push</c> 排到主线程（与 <c>GameChat</c> 同款）。
        /// </para>
        /// <para>
        /// 去重 token 为 <c>senderId:原始聊天文本</c>（不去空白、不做哈希）；
        /// 别的模组已认领时返回 true 让路，本模块认领后返回 false 吞掉，命令不会进公聊。
        /// </para>
        /// </remarks>
        [HarmonyPatch(typeof(ServerGameHostPacketHandler), "Handle_C_CHAT_MESSAGE")]
        internal static class LangChatHook
        {
            private static bool Prefix(IPacketSink session, Packet packet)
            {
                if (!FeatureLoader.Enabled<LanguageCommandFeature>()) return true;

                try
                {
                    if (!(packet?.Pkt is C_CHAT_MESSAGE msg) || msg.Type != EChatType.NormalChat)
                    {
                        return true;
                    }

                    if (!(session is ServerGameHostPeerSession peer))
                    {
                        return true;
                    }

                    ServerGamePlayer player = peer.Player;
                    if (player == null || player.PublicInfo == null)
                    {
                        return true;
                    }

                    string text = msg.Text ?? string.Empty;
                    string trimmed = text.TrimStart();
                    if (trimmed.Length < 2 || trimmed[0] != '/')
                    {
                        return true;
                    }

                    string[] parts = trimmed.Substring(1)
                        .Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length == 0 || !parts[0].Equals("lang", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;                       // 只认领 /lang，其它命令原样放行
                    }

                    ServerGameRoom room = ServerGameRoom.Instance;
                    if (room == null)
                    {
                        return true;
                    }

                    // 去重：三个模组共享同一 token。别的模组先认领 ⇒ 让路，不吞。
                    string token = $"{player.PublicInfo.PlayerId}:{text}";
                    if (!LanguageBridge.TryClaim(token, LanguageCommandFeature.ModId))
                    {
                        return true;
                    }

                    int space = trimmed.IndexOfAny(new[] { ' ', '\t' });
                    string arg = space < 0 ? string.Empty : trimmed.Substring(space + 1).Trim();

                    room.Push(delegate { Run(room, player, arg); });
                    return false;                          // 已认领：吞掉，避免命令进公聊
                }
                catch (Exception ex)
                {
                    global::ClueDetail.Core.Log.Exception(ex, "语言命令：拦截失败（交还原版）。");
                    return true;
                }
            }
        }

        /// <summary>解析并执行一条已认领的 <c>/lang</c>（主线程）。</summary>
        private static void Run(ServerGameRoom room, ServerGamePlayer player, string arg)
        {
            try
            {
                string[] parts = Split(arg);
                if (parts.Length == 0)
                {
                    ShowSelf(player);
                    return;
                }

                switch (parts[0].ToLowerInvariant())
                {
                    case "set":
                        SetOther(room, player, parts);
                        return;

                    case "clear":
                    case "list":
                    case "room":
                    case "reload":
                    case "cd":
                    case "hs":
                        HintWebUi(player, parts[0]);
                        return;

                    case "help":
                        ReplyHelp(player);
                        return;

                    default:
                        SetSelf(player, arg.Trim());
                        return;
                }
            }
            catch (Exception ex)
            {
                global::ClueDetail.Core.Log.Warn($"语言命令执行失败：{ex.Message}");
                Reply(player, LanguageText.T(IdOf(player),
                    "语言命令执行失败，已写入日志。",
                    "Language command failed; details were written to the log."));
            }
        }

        /// <summary><c>/lang</c>：显示自己的语言与房间语言。</summary>
        /// <remarks>
        /// 回退顺序与约定一致：玩家登记（含模组来源）→ 房间语言 → 房主本机语言。
        /// 房间语言是 Steam 大厅数据键 <c>lang</c>，值是显示名（如「简体中文」），经
        /// <see cref="LanguageCodes"/> 解析。
        /// </remarks>
        private static void ShowSelf(ServerGamePlayer player)
        {
            int id = player.PublicInfo.PlayerId;
            string mine = LanguageBridge.Get(id) ?? LanguageBridge.ProviderFor(id);
            string roomLang = RoomLanguage();
            if (string.IsNullOrEmpty(mine))
            {
                mine = !string.IsNullOrEmpty(roomLang) ? roomLang : HostLanguage();
            }

            string mineText = Describe(mine, id);
            string roomText = Describe(roomLang, id);
            Reply(player, LanguageText.T(id, $"你的语言：{mineText}", $"Your language: {mineText}"));
            Reply(player, LanguageText.T(id, $"房间语言：{roomText}", $"Room language: {roomText}"));
        }

        /// <summary><c>/lang &lt;语言&gt;</c>：设置自己的语言（来源 <c>Self</c>）。</summary>
        private static void SetSelf(ServerGamePlayer player, string text)
        {
            int id = IdOf(player);
            LanguageCodes.Info info = LanguageCodes.Find(text);
            if (info == null)
            {
                Reply(player, LanguageText.T(id,
                    $"不支持的语言：{text}",
                    $"Unsupported language: {text}"));
                Reply(player, LanguageText.T(id,
                    $"可用：{SupportedCodes()}",
                    $"Available: {SupportedCodes()}"));
                return;
            }

            if (!CanWrite(player))
            {
                return;
            }

            LanguageBridge.Set(player.PublicInfo.PlayerId, info.Code, LanguageBridge.SourceSelf);
            Reply(player, LanguageText.T(id,
                $"已把你的语言设为 {info.Code}（{info.Display}）。",
                $"Your language is now {info.Code} ({info.Display})."));
        }

        /// <summary><c>/lang set &lt;玩家&gt; &lt;语言&gt;</c>：仅房主，来源 <c>Manual</c>。</summary>
        /// <remarks>
        /// 房主判据是「发送者就是本房间的房主」：<c>Server.Game.GameRoom.Host</c>
        /// （0.2.3 Server.Game/GameRoom.cs:155）。不能只判断「本机是服务端」——
        /// 所有玩家在房主进程里都有会话，那样人人都能改别人的语言。
        /// </remarks>
        private static void SetOther(ServerGameRoom room, ServerGamePlayer player, string[] parts)
        {
            int id = IdOf(player);
            if (room.Host == null || room.Host.PublicInfo == null
                || room.Host.PublicInfo.PlayerId != player.PublicInfo.PlayerId)
            {
                Reply(player, LanguageText.T(id,
                    "只有房主可以调整他人的语言。",
                    "Only the host can change another player's language."));
                return;
            }

            if (parts.Length < 3)
            {
                Reply(player, LanguageText.T(id,
                    "用法：/lang set <玩家> <语言>",
                    "Usage: /lang set <player> <language>"));
                return;
            }

            ServerGamePlayer target = FindTarget(room, parts[1]);
            if (target == null || target.PublicInfo == null)
            {
                Reply(player, LanguageText.T(id,
                    $"未找到玩家：{parts[1]}",
                    $"Player not found: {parts[1]}"));
                return;
            }

            LanguageCodes.Info info = LanguageCodes.Find(parts[2]);
            if (info == null)
            {
                Reply(player, LanguageText.T(id,
                    $"不支持的语言：{parts[2]}",
                    $"Unsupported language: {parts[2]}"));
                Reply(player, LanguageText.T(id,
                    $"可用：{SupportedCodes()}",
                    $"Available: {SupportedCodes()}"));
                return;
            }

            if (!CanWrite(player))
            {
                return;
            }

            LanguageBridge.Set(target.PublicInfo.PlayerId, info.Code, LanguageBridge.SourceManual);
            Reply(player, LanguageText.T(id,
                $"已把玩家 #{target.PublicInfo.PlayerId} 的语言设为 {info.Code}（{info.Display}）。",
                $"Set player #{target.PublicInfo.PlayerId}'s language to {info.Code} ({info.Display})."));
        }

        /// <summary>写表前的统一检查：先确保接入，再拒绝只读表。</summary>
        private static bool CanWrite(ServerGamePlayer player)
        {
            int id = IdOf(player);
            if (!LanguageBridge.Ensure())
            {
                Reply(player, LanguageText.T(id,
                    "共享语言表初始化失败，无法修改。",
                    "The shared language table could not be initialized; nothing was changed."));
                return false;
            }

            if (LanguageBridge.ReadOnly)
            {
                Reply(player, LanguageText.T(id,
                    "共享语言表只读（版本不匹配），无法修改。",
                    "The shared language table is read-only (version mismatch); nothing was changed."));
                return false;
            }

            return true;
        }

        /// <summary>其余子命令：聊天框不处理，提示改用 WebUI 命令。</summary>
        private static void HintWebUi(ServerGamePlayer player, string sub)
        {
            int id = IdOf(player);
            Reply(player, LanguageText.T(id,
                "聊天框只处理 /lang、/lang <语言>、/lang set。",
                "Chat handles only /lang, /lang <language>, and /lang set."));
            Reply(player, LanguageText.T(id,
                $"其余请用 WebUI 命令：/lang {sub} ...",
                $"Use the WebUI command for the rest: /lang {sub} ..."));
        }

        /// <summary><c>/lang help</c>：三条支持的写法。</summary>
        private static void ReplyHelp(ServerGamePlayer player)
        {
            int id = IdOf(player);
            Reply(player, LanguageText.T(id,
                "/lang  查看自己的语言与房间语言",
                "/lang  show your language and the room language"));
            Reply(player, LanguageText.T(id,
                "/lang <语言>  设置自己的语言",
                "/lang <language>  set your language"));
            Reply(player, LanguageText.T(id,
                "/lang set <玩家> <语言>（房主）",
                "/lang set <player> <language> (host)"));
        }

        /// <summary>按玩家 ID（精确）或昵称（先全等、再包含）找玩家。</summary>
        private static ServerGamePlayer FindTarget(ServerGameRoom room, string who)
        {
            if (room.Players == null || string.IsNullOrEmpty(who))
            {
                return null;
            }

            if (int.TryParse(who, out int pid))
            {
                for (int i = 0; i < room.Players.Count; i++)
                {
                    ServerGamePlayer p = room.Players[i];
                    if (p != null && p.PublicInfo != null && p.PublicInfo.PlayerId == pid)
                    {
                        return p;
                    }
                }
            }

            ServerGamePlayer fuzzy = null;
            for (int i = 0; i < room.Players.Count; i++)
            {
                ServerGamePlayer p = room.Players[i];
                string name = p == null ? null : p.Name;
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                if (string.Equals(name, who, StringComparison.OrdinalIgnoreCase))
                {
                    return p;
                }

                if (fuzzy == null && name.IndexOf(who, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    fuzzy = p;
                }
            }

            return fuzzy;
        }

        /// <summary>
        /// 原版房间语言（已规范化）；不在大厅、值为 ANY 或无法识别时返回 null。
        /// </summary>
        /// <remarks>
        /// 读 Steam 大厅数据键 <c>lang</c>：键名常量在
        /// <c>DummyClient/SteamLobbyManager.cs:20</c>（0.2.3），读取方式与游戏自己的
        /// <c>SteamMatchmaking.GetLobbyData</c> 相同。只在主线程调用（Steamworks API）。
        /// </remarks>
        private static string RoomLanguage()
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
                global::ClueDetail.Core.Log.Warn($"语言命令：读取房间语言失败（{ex.Message}）。");
                return null;
            }
        }

        /// <summary>房主本机语言（游戏当前语言）；取不到返回 null。</summary>
        private static string HostLanguage()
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

        /// <summary>把语言代码渲染成「代码（显示名）」；未设置或未登记时退化为原文。</summary>
        private static string Describe(string code, int id)
        {
            if (string.IsNullOrEmpty(code))
            {
                return LanguageText.T(id, "未设置", "not set");
            }

            LanguageCodes.Info info = LanguageCodes.Find(code);
            return info == null ? code : $"{info.Code}（{info.Display}）";
        }

        /// <summary>可用语言代码的一行清单（短，避免撑爆聊天气泡）。</summary>
        private static string SupportedCodes()
        {
            var codes = new List<string>();
            foreach (LanguageCodes.Info info in LanguageCodes.All)
            {
                codes.Add(info.Code);
            }

            return string.Join(" ", codes.ToArray());
        }

        /// <summary>
        /// 回执：按普通聊天发给操作者本人（只发给他，不广播）。
        /// </summary>
        /// <remarks>
        /// 与 <c>GameChat</c> 的回执同形：<c>PlayerId</c> = 自己，死者按死者样式（<c>IsDead</c>）。
        /// 单条只放一行短文本；多行拆成多条（气泡上限见 <c>GameChat</c> 的说明）。
        /// </remarks>
        private static void Reply(ServerGamePlayer player, string text)
        {
            if (player == null || player.Session == null || string.IsNullOrEmpty(text))
            {
                return;
            }

            try
            {
                player.Session.Send(new S_CHAT_MESSAGE
                {
                    Type = EChatType.NormalChat,
                    Text = text,
                    PlayerId = player.PublicInfo != null ? player.PublicInfo.PlayerId : 0,
                    IsDead = !player.IsAlive,
                });
            }
            catch (Exception ex)
            {
                global::ClueDetail.Core.Log.Warn($"语言命令：回执发送失败（{ex.Message}）。");
            }
        }

        /// <summary>取回执对象的玩家 id；PublicInfo 缺失时按 0（未知）处理，文案回退英文。</summary>
        private static int IdOf(ServerGamePlayer player)
        {
            return player != null && player.PublicInfo != null ? player.PublicInfo.PlayerId : 0;
        }

        private static string[] Split(string text)
        {
            return string.IsNullOrEmpty(text)
                ? Array.Empty<string>()
                : text.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        }
    }
}
