using System.Text;
using ClueDetail.Features.Host.DTTrap;

namespace ClueDetail.Features.Both.CommandBridge
{
    internal partial class CommandBridgeFeature
    {
        /// <summary>
        /// <c>cd_dt_trap</c>：查看 / 强制开关三处 DT 陷阱。
        /// </summary>
        private static void ExecuteDTTrap(string[] parts, out string json, out string display)
        {
            if (!ClueDetail.Core.FeatureLoader.Enabled<DTTrapFeature>())
            {
                Err("DT陷阱功能未启用：先在 [ClueDTTrap] 里把 Enabled 设为 true。", out json, out display);
                return;
            }

            string action = parts.Length > 1 ? parts[1].ToLowerInvariant() : "status";

            // 兼容 `cd_dt_trap pond on/off/toggle`
            string kindArg = null;
            if (action != "status" && action != "reset" && action != "arm" && action != "disarm"
                && action != "toggle" && action != "kill" && action != "help")
            {
                TrapKind directKind;
                bool directAll;
                if (DTTrapFeature.TryParseKind(action, out directKind, out directAll))
                {
                    kindArg = action;
                    action = parts.Length > 2 ? parts[2].ToLowerInvariant() : "status";
                }
            }

            switch (action)
            {
                case "status":
                {
                    string text = DTTrapFeature.DebugStatus();
                    Ok(text, out json, out display);
                    return;
                }

                case "reset":
                {
                    string msg;
                    bool ok = DTTrapFeature.DebugReset(out msg);
                    Result(ok, msg, out json, out display);
                    return;
                }

                case "arm":
                case "disarm":
                case "toggle":
                {
                    string arg = kindArg ?? (parts.Length > 2 ? parts[2] : "all");
                    TrapKind kind;
                    bool all;
                    if (!DTTrapFeature.TryParseKind(arg, out kind, out all))
                    {
                        Err("目标只能是 pond / occult / warp / all。", out json, out display);
                        return;
                    }

                    var sb = new StringBuilder();
                    bool ok = true;
                    if (all)
                    {
                        for (int i = 0; i < TrapStates.All.Length; i++)
                        {
                            string msg;
                            bool one = ApplyDebugAction(action, TrapStates.All[i].Kind, out msg);
                            ok &= one;
                            sb.Append(one ? "✔ " : "✘ ").Append(msg).Append('\n');
                        }
                    }
                    else
                    {
                        string msg;
                        ok = ApplyDebugAction(action, kind, out msg);
                        sb.Append(ok ? "✔ " : "✘ ").Append(msg);
                    }

                    Result(ok, sb.ToString().TrimEnd(), out json, out display);
                    return;
                }

                case "kill":
                {
                    string arg = kindArg ?? (parts.Length > 2 ? parts[2] : null);
                    TrapKind kind;
                    bool all;
                    if (string.IsNullOrEmpty(arg) || !DTTrapFeature.TryParseKind(arg, out kind, out all))
                    {
                        Err("用法：cd_dt_trap kill <pond|occult|warp|all> [玩家ID]", out json, out display);
                        return;
                    }

                    int pid = 0;
                    if (parts.Length > 3 && !int.TryParse(parts[3], out pid))
                    {
                        Err("玩家 ID 必须是数字。", out json, out display);
                        return;
                    }

                    var sb = new StringBuilder();
                    bool ok = true;
                    if (all)
                    {
                        for (int i = 0; i < TrapStates.All.Length; i++)
                        {
                            string msg;
                            bool one = DTTrapFeature.DebugKill(TrapStates.All[i].Kind, pid, out msg);
                            ok &= one;
                            sb.Append(one ? "✔ " : "✘ ").Append(msg).Append('\n');
                        }
                    }
                    else
                    {
                        string msg;
                        ok = DTTrapFeature.DebugKill(kind, pid, out msg);
                        sb.Append(ok ? "✔ " : "✘ ").Append(msg);
                    }

                    Result(ok, sb.ToString().TrimEnd(), out json, out display);
                    return;
                }

                default:
                    Err(
                        "用法：cd_dt_trap status | arm|disarm|toggle <pond|occult|warp|all> | " +
                        "kill <pond|occult|warp> [玩家ID] | reset",
                        out json,
                        out display);
                    return;
            }
        }

        private static bool ApplyDebugAction(string action, TrapKind kind, out string message)
        {
            switch (action)
            {
                case "arm":
                    return DTTrapFeature.DebugArm(kind, out message);
                case "disarm":
                    return DTTrapFeature.DebugDisarm(kind, out message);
                default:
                    return DTTrapFeature.DebugToggle(kind, out message);
            }
        }

        private static void Result(bool ok, string message, out string json, out string display)
        {
            json = "{\"ok\":" + (ok ? "true" : "false")
                   + ",\"message\":" + Quote(message) + "}";
            display = message;
        }

        private static void Ok(string message, out string json, out string display)
        {
            Result(true, message, out json, out display);
        }

        private static void Err(string message, out string json, out string display)
        {
            json = "{\"ok\":false,\"error\":\"bad-arg\",\"message\":" + Quote(message) + "}";
            display = message;
        }
    }
}
