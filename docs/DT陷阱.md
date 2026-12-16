# DT 陷阱（`Features/Host/DTTrap/`，实验性，纯服务端）

三处 DT 点的“小熊破坏点”：花园水池、教室蜡烛法阵、电脑室黑洞。默认关闭。
本文是机制地图与坑清单；规则红线见 `AGENTS.md`。

## 0. 口径

1. **小熊只对黑可见、可操作**；其他人完全看不到。黑靠近一定范围才成为“主人”，出现按 E 提示。
2. **破坏读条**：默认 3 秒，可配置；中断保留进度。读条复用 `ShadowSabotage.BreakBar`（1039 汽水条）。
3. **破坏完成**：小熊 `StateList[0]=2`（`benjamin_on`，红眼），图钉消失，全局 30 秒 CD 开始，并写一条
   “黑 切断了电力”的角色线索。
4. **图钉**表示“这里可以破坏”，不是“已经完成破坏”：
   - 出现：生存阶段、功能开启、小熊未武装、黑 `RemainKill > 0`、全局 CD 已过。
   - 消失：武装完成、CD 中、出刀次数不足、破坏被藏尸/解除/失效、离开 Survive、功能关闭。
5. **死亡对象**：白（`White`）与黑幕（`Dark`）；黑（`Black`）永不死亡。
6. **露娜护盾**：`CharData.Type == Luna` 或 `SkillComponent.Data.Type == Catastrophe` → 不死亡，操作照常，陷阱保持。
7. **藏尸**：任何 `Device.AddHiddenCorpse`（原版 DT、`Warp.StoreCorpse`、拖拽、模组）都会让对应破坏立即失效；
   DT 触发时再查一次。已写下的破坏线索保留。
8. **出刀次数**：每次实际死亡 `RemainKill -= 1`；扣到 0 立即失效所有已武装陷阱，且不能继续武装。
   ⚠️ 2026-12-16：触发后到延迟死亡之间，若**本次陷阱的受害者本人**已被黑的一次成功出招命中并扣过刀，延迟到点的
   `OnTrapKilled` 就**跳过陷阱这一刀**，仍做 `SyncPins` / 刀数归零的 `InvalidateAllArmed`。
   命中标记只在原版 `UseWeapon`（真出刀）与 `UseDeadlyTrick`（对活人成功施放）成功扣刀后按目标受害者记
   （`Death.NoteHit`）；假武器命中不经过这两个入口，不计入。判定只看“这个人是否在本次延迟窗口里被黑的成功出招命中过”，
   **不看全局 `RemainKill` 变化**；黑在窗口里杀别人不影响本受害者这一刀（两者各扣一次）。
9. **黑交互**：`BlackMode` 三档，见 §4。三种都不会让黑死亡。

## 1. 三处设施

| 设施 | 设备 | 房间 | 藏尸/取尸 |
| --- | --- | --- | --- |
| 花园水池 | `DeadlyTrickStage` SubType 2，#10157 | Park 22 | 水池取尸 |
| 教室蜡烛法阵 | `DeadlyTrickStage` SubType 3，#10158 | Classroom 18 | 蜡烛召唤取尸 |
| 电脑室黑洞 | `WarpScience` #10138 | ComputerRoom 15 | 尸体藏 `WarpScience`，电脑室取尸 |
| 图书馆端 | `WarpMagic` #10137 | Library 17 | 与黑洞相连的传送门 |

黑洞两端传送都触发；死亡在操作端；尸体统一藏 `WarpScience`。

## 2. 线索

### 破坏线索

- 在 **3 秒武装完成**时写一次，`PlayerId=66613` + 未知字段 100 = `WFusebox`，渲染“黑 切断了电力”。
- `Time` = 武装完成时刻；`RoomId` = 挂载设备房间。
- 挂载点配置 `ClueAnchor`：
  - `Nearest`（默认）：水池=离熊最近的钓竿；法阵=离熊最近的蜡烛；黑洞=`WarpScience`。
  - `First`：`FishingList` / `OccultCandleList` 第一台；黑洞=`WarpScience`。
- 失效/解除/扣刀不足都不撤这条线索。
- 藏尸后该点进入封锁：不再分配假主人、不再发图钉、不能开始/继续读条，黑靠近只能看。
  封锁按 `HasHiddenCorpse` 判定；新一局清空。

### 传送线索

- 黑洞实际传送时按原版 `RecordLastUsingPlayer` 写在**使用端**。
- 死亡拦截时由本功能手动补写；与破坏线索互相独立。

### 客户端渲染

- `Core/ClueWhat.cs`：允许 `66613 + WFusebox` 走 `WFusebox`（“切断了电力”），卡面仍取设备。
- `Features/Host/GameChat/ClueIndex.cs`：`/clue` 同步显示。
- 未装插件的客户端仍显示原版“销毁了证据”。

## 3. 触发与死亡

- 水池：`Fishing.HandleEvent` 成功完成 `ScAquaticCapture`，任务正常完成 → 约 1.8 秒后 `PondTrick` + `DeathPond*`。
- 法阵：`Occult.CheckAllCandle` 判定仪式完成，仪式正常完成 → 约 2.0 秒后 `OccultTrick` + `DeathOccultStageId` + `ArmSummonCandles()`。
- 黑洞：`Warp.InteractMain`（电脑室端）与 `Warp.InteractMagic`（图书馆端）。只有确定死亡时才 `return false`
  阻止传送；其他情况放行原版。死亡在操作端，约 2.5 秒后 `DeathWarp = WarpScience` + `OnDead`。
- 延迟死亡执行前会再次确认：仍在 Survive、目标存活、目标不是黑。
- **延迟窗口内的黑出刀边界**（2026-12-16）：
  - 原版 `UseWeapon` 命中当场扣刀（0.2.3 `Player.cs:1311-1313`）；其 400ms 刀杀延迟排在
    `Player.OnDamaged` 的武器分支 `PushAfter(400, → OnDead)`（`Player.cs:924-938`）。
  - 命中标记只在 `UseWeapon` 成功路径（`RemainKill` 降低）与 `UseDeadlyTrick` 对活人成功施放后记到目标受害者
    （`Death.NoteHit`）；假武器走 `UseItem → AttackPlayer → OnDamaged`，不参与判定。
  - 刀杀 400ms 先于陷阱到点 → 白死于刀杀（刀伤、正常刀杀剪影/录像）；陷阱延迟回调因 `!victim.IsAlive` 直接返回，
    不登记剪影、不发陷阱录像、不扣陷阱刀。
  - 陷阱到期前 400ms 内黑真刀命中：`DTTrapFeature.OnDamagedHook` 只对“attacker 是黑 + `weapon.Type == EItemType.Weapon`”
    在 `unchecked(untilTick - Environment.TickCount) <= 400` 时拦掉这次 `OnDamaged`（让陷阱先到点），避免陷阱死后
    刀杀的 400ms 回调再改黑 `RecordTime` / 再发一个 `S_RECORD_REPLAY`。白仍由陷阱杀死；出刀那刀照原版已扣
    （标记已记），`OnTrapKilled` 跳过陷阱这一刀。
  - `Death.PendingUntil` 是“受害者 → JobTimer 实际到期 tick（毫秒）”，用 `room.PushAfter` 返回的 `JobElem.execTick`
    登记；`Death.Reset()` 在 `OnStartSurvive` / `OnDisabled` 清空。

## 4. 黑交互 `BlackMode`

| 值 | 行为 |
| --- | --- |
| `Keep` | 黑可正常完成/传送；不死亡、不扣刀；陷阱保持；水池/法阵进入 10 秒强制；黑洞等下一个人 |
| `Block` | 只阻止**武装后新开始**的水池钓鱼、法阵蜡烛交互、黑洞传送；已开始的操作不会被 Block 打断，但钓鱼完成仍会进入陷阱判定；不死亡、不扣刀 |
| `Cancel` | 黑完成/传送时取消这次破坏（小熊重置、撤图钉）；不死亡、不扣刀；操作照常；破坏线索保留 |

- 武装完成后 `DisarmCooldownSeconds`（默认 1.5 秒）内再按 E 不会开始解除。
- 保护窗结束后，解除本身需要跑 `DisarmSeconds`（默认 2 秒）进度条；中途离开会保留进度。

## 5. 任务链

### 水池 / 法阵

- 武装完成即 `PendingForceAt = SurviveTime + 10`：即使对应任务一次都没完成，10 秒后的下一次队列分配也会被强行提到同类型任务。
- 对应任务完成但未触发死亡（露娜、黑 Keep、出刀次数不足）时，从完成时刻续期 `+10`。
- 不延后：10 秒内已分配的其他任务正常跑；强制只作用于 **到点后的下一次队列分配**。
- 只在 `MissionManager.StartNextFromQueue` 把 `ScAquaticCapture`（40）/ `ScCandle`（4）提到队首；
  不替换 `NextType` 续链。水池两根竿随机，法阵只有一套。
- `MissionManager` 是 internal，全部走反射（`MissionBridge`）。

### 黑洞

- `ScBatteryWarp`（26）= 电池运送到黑洞；`ScWarp`（13）= 激活任务；完成激活不死亡，传送才死亡。
- 武装期间：从 `WaitMissionQueue` 暂存 26/13，不分配新黑洞任务。
- 武装时：
  - 没有进行中的黑洞任务 → 立即 `Warp.ForceGatesOpen()`；
  - 有任务：电池未送到（`WarpScience.StateList[2] == 0`）→ 等待；电池已送到且电脑室没有非黑/黑幕存活玩家 →
    `AbortWarpMissions()` + `ForceGatesOpen()`；否则等任务自然完成。
- 解除/触发/失效后恢复暂存的黑洞任务。

## 6. 配置段 `ClueDTTrap`

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `EnablePond` / `EnableOccult` / `EnableWarp` | true | 三点独立开关 |
| `PosPondX/Y` | 9039 / 5000 | 水池熊坐标（实机复核） |
| `PosOccultX/Y` | 3458 / 5607 | 法阵熊坐标（蜡烛圈中心） |
| `PosWarpX/Y` | 8962 / 3459 | 黑洞熊坐标（实机复核） |
| `BreakSeconds` | 3 | 破坏读条 |
| `ArmCooldownSeconds` | 30 | 全局武装 CD |
| `DisarmCooldownSeconds` | 1.5 | 武装完成后的解除保护窗 |
| `DisarmSeconds` | 2 | 解除读条时长（与 ArmCooldownSeconds 独立） |
| `InteractRadius` | 120 | 假主人进入半径 |
| `BlackMode` | `Keep` | `Keep` / `Block` / `Cancel` |
| `ClueAnchor` | `Nearest` | `Nearest` / `First` |
| `MarkMap` | true | 图钉 + 平板条目 |

## 7. 源码锚点（0.1.21）

| 用途 | 位置 |
| --- | --- |
| 回合开始 | `GameRoom.StartSurvive` :174330 |
| 每秒维护 | `GameRoom.SurvivalTick` :174298 |
| 水池完成 | `Fishing.HandleEvent` :168524 |
| 法阵完成 | `Occult.CheckAllCandle(Player)` :170813 |
| 黑洞两端 | `Warp.InteractMain` :171468、`Warp.InteractMagic` :171538 |
| 藏尸事件 | `Device.AddHiddenCorpse` :166354 |
| 死亡 | `Player.OnDead` :179044；藏尸字段 :178270-178278 |
| 出刀次数 | `Player.RemainKill` :178557、`GameRoom.BlackKillLimit` :172602 |
| 任务队列 | `MissionManager.StartNextFromQueue` :169535、`StartMission` :169839 |
| 黑洞任务 | `Start_ScBatteryWarp` :170033、`Start_ScWarp` :170040、`AbortWarpMissions` :169696 |
| 黑洞开门 | `Warp.ForceGatesOpen` :171607 |
| 小熊刷新 | `Summon.RefreshState` :4141 |

## 8. 已知边界

- 图钉使用 `S_SABOTAGE_MISSION` + `ScFusebox`，平板会多一条“拉电闸”式条目。
- 水池 `S_DEADLY_TRICK` 以 `AttackerId=0` 广播，水花方向原版兜底 Bottom；要精确方向需另补客户端表现。
- 黑洞尸体藏 `WarpScience`，取尸在电脑室；图书馆端死亡时尸体不在图书馆。
- 功能关闭/换局会移除小熊和图钉，已写入的破坏线索保留。
- 任务链优先级只改队列分配，不替换 `NextType` 续链。
- `Block` 只影响武装后新开始的操作，不碰已在进行中的操作。
- 小熊不进 `AreaInfo`，所以 `S_INIT_MAP` 不会把它带给非黑客户端。
- `OnDeadMurder → CreateHiddenCorpse` 会解引用 `black`（尸体元数据 / 脚步），所以死亡时传入真实黑；
  `S_DEADLY_TRICK` 的 `AttackerId=0`，**不会给黑发任何出刀动画**，所有客户端只演受害者那套 DT 表现。
  黑只会收到 `S_KILL_PLAYER`（击杀倒计时 / HorrorBgm，单人），不是公共动画。尸体元数据里的 killer 因此是黑
  （原版尸体创建要求非空 black）。

## 9. 调试命令 `cd_dt_trap`

命令桥（DT_Tools 终端 / WebUI / MCP）可用；仅房主。

| 命令 | 作用 |
| --- | --- |
| `cd_dt_trap` / `cd_dt_trap status` | 查看三点状态、黑/出刀次数、全局 CD、黑洞开门/电池/任务 |
| `cd_dt_trap arm <pond\|occult\|warp\|all>` | 强制武装（走真实收口：写破坏线索、黑洞任务/开门、图钉） |
| `cd_dt_trap disarm <...>` | 强制解除 |
| `cd_dt_trap toggle <...>` | 按当前状态切换 |
| `cd_dt_trap kill <pond\|occult\|warp\|all> [玩家ID]` | 强制触发死亡；省略玩家则自动选白/黑幕 |
| `cd_dt_trap <pond\|occult\|warp> <on\|off\|toggle>` | 上面的简写 |
| `cd_dt_trap reset` | 全部解除、清全局 CD、熊恢复普通 |

别名：`cddttrap`。

## 10. 黑幕可见红眼熊（2026-11 追加）

- 只有 `state.Armed == true` 的小熊会对 `EPlayerColor.Dark` 可见；未武装时黑幕看不到。
- 黑幕收到的 `S_SPAWN_DEVICE` 里 `StateList[0]=2`（红眼）、`StateList[1]=0`：没有假主人、没有按 E、不可操作。
- 黑幕**不发图钉**；图钉仍然只表示“黑可以破坏”。
- 黑幕死亡、陷阱失效/触发/解除、角色变化、离开 Survive、热关闭都会同步移除。
- 实现：`Logic.SyncVisibility` / `ShouldSee`；`FinishArm`、`Invalidate`、`TryTrigger` 都会同步。

## 11. 回放磁带（2026-11 追加，默认只开服务端部分）

### 当前原版行为

- `Player.OnDamaged` 只把 `S_RECORD_REPLAY` 发给**凶手**；陷阱死亡直接 `OnDead`，不经过它。
- `OnDeadMurder` 会把 `black.RecordTime` 写进 `CorpseMeta.RecordTime`；陷阱死亡如果不清零，会拿到上一次刀杀的旧时间，导致串带。
- `TrialManager.StartDetective` 只对 `RecordTime > 0` 的尸体向凶手索取磁带。
- 客户端收到 `S_DEADLY_TRICK` 会录 `DeadlyTrickShot`；小熊的 `ModifyShot` 只在黑的磁带里。
- 原版 `RecordManager.BeginTape` 把磁带第一条 Spawn 当“黑”并 `ChangeSilhouette(true)`：死者磁带会让死者变黑影。

### 本模块方案

- 陷阱死亡时先把黑 `RecordTime` 清零，避免串带；再按配置录：
  - **破坏磁带**（黑，武装时）：默认开；
  - **死者死亡磁带**（死者，死亡触发时）：默认关；服务端原生改写首帧，不需要客户端补丁；
  - **同时刻黑镜头**（黑，死亡触发时，排在死亡磁带之后）：默认开，用于揭示黑的位置。
- **触发瞬间 vs 真正致死**（2026-12-16）：`TryTrigger` 只在触发时 `DTTrapReplay.NoteTriggered()`（记 `_deathSeen`，保护破坏磁带）；
  `PrepareDeath`（清黑 `RecordTime`、发死亡现场/黑镜头的 `S_RECORD_REPLAY`）与 `TrapSilhouette.Remember` 都延后到
  延迟回调里确认 `victim` 仍存活、即将被陷阱杀死之后、`OnDead` 之前。刀杀抢先时二者都不执行，
  不会多出一盘没有对应陷阱死亡的黑镜头，也不会把刀杀帧误判成机关死清掉黑出刀剪影。
- 调查阶段在原生索取之后，向对应客户端额外发 `S_REQUEST_TAPE`；磁带按 `RecordTime` 与正常刀杀一起排序播放。DTTrap 磁带按实际录制时刻分配 key；同一时刻的死者/黑镜头会在该秒内依次补位，死者排在黑之前。整体仍按时间顺序，不会因为多次机关把 key 推到未来。
- **多次安装各录一段破坏磁带**（2026-12-16 修复）：`OnArmed` 每次追加 `(黑 pid, key)` 到列表，`RequestTapes` 逐段发 `S_REQUEST_TAPE`。
  此前是单槽 `_sabotageKey`，后一次武装覆盖前一次，调查阶段只索取最后一次 → 回放里只剩最后一次安装。
  破坏磁带逐条单独发（不合并 `RecordTimes`，避免原版 `trim = list.Count >= 2` 的裁剪分支）。
  `SabotageTape` 带 `TrapKind`；`ClearSabotage(kind)` 失效/解除时只清该陷阱种类自己的破坏磁带，不误删其它同时武装的陷阱。
- **死亡磁带按次保存**（2026-12-16）：`DeathTape` 列表每次陷阱致死追加一份 `(死者 pid/key, 黑 pid/key)`，
  `RequestTapes` 遍历请求全部死亡现场 + 黑镜头；`OnServerTape` 按 `pkt.RecordTime` 找对应的死亡记录改写首帧
  （`DTTrapReplay.IsVictimTape`）。同局两次陷阱致死不再只留最后一次。
- 死者磁带的 `S_TAPE` 出站前由服务端原生改写：首帧剪影固定给黑——黑本来在磁带里就复用他的 Spawn（原版黑影），黑不在磁带里就注入 `IsGhost=true` + `State=Hide`（柜子隐藏态）的替身并用 `RespawnShot` 瞬移出画面；同时用 `AreaShot.CameraTargetId` 把镜头锁到受害者。受害者本人补一个普通 `SpawnShot` 正常出场。
- 只有原生改写失败时才把 `S_TAPE.TapeCount` 写成魔数 `ReplaySentinel.TapeMarker`；客户端 `ClueTrapReplay`（默认关）作为兜底，只对这条磁带撤销黑影。
- **HideAndSeek 兼容**：通过反射读取 HS `ReplayFeature.Armed`（`!ModeRuntime.Bypass && PlayOnEnd && IsLoaded("EndReplay")`）判断回放是否真的激活；HS 已加载但 HS_Mode 关闭时 `Armed=false`，本模块正常录制。`Auto` 在 HS 回放激活时完全跳过磁带创建与索取，不改 HS 一行。HS 回放仍会通过它自己的 `KillHook`/`BroadcastHook` 记录陷阱死亡与 DT 帧，但不包含“破坏小熊”镜头。
- **磁带 key 生命周期**：`OnStartSurvive` 清空；`OnLeaveSurvive` / `CleanupAll` 不清，key 必须活到侦探阶段 `RequestTapes`；`OnDisabled` 清空（含 `Death.Reset()`）。发完请求也不清死亡磁带列表，因为 `OnServerTape` 改写死者磁带首帧还要用它。
- **藏尸与回放**：`_deathSeen` 在陷阱触发（`NoteTriggered`）时置位；之后藏尸/黑解除触发的 `ClearSabotage` 不会丢弃已录的破坏磁带。未发生死亡时才丢弃。
- **ForceVanilla**：HS 回放激活时会让步并告警一次，避免两套同时分配 key、发 `S_RECORD_REPLAY`/`S_REQUEST_TAPE`、抢 `S_TAPE` 播放。
- **原生无遮罩**：原版 `BeginTape` 无条件给第一条 Spawn 上黑影。服务端把首帧换成黑，受害者作为普通 Spawn 出场；镜头通过 `AreaShot.CameraTargetId` 锁到受害者，因此观看者不需要客户端补丁。黑本来在磁带里时，首帧黑影就是黑的原版表现；黑不在磁带里时，替身被 `IsGhost=true` + `State=Hide` 隐藏并瞬移出画面。`ClueTrapReplay`（默认关）只在服务端改写失败时兜底。

### 配置

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `ReplayTape` | true | 服务端是否补磁带 |
| `ReplayVictimTape` | false | 是否录死者死亡磁带（服务端原生改写，不需要客户端补丁） |
| `ReplayBlackShot` | true | 是否录同时刻黑镜头 |
| `ReplayMode` | `Auto` | `Auto` / `Off` / `ForceVanilla`（HS 激活时仍让步） |

## 12. 会议死亡信息（2026-11 追加）

- 在 `GameChat` 会议开局个人线索报告的**最末尾**追加 `【死亡信息】`。
- 收件人：活着的玩家只列**自己扫描过**的尸体；死者/旁观者列全部。
- 内容：`死者昵称在[时间]于[房间]死于[死因]。`
- 时间：`Corpse.GetDisplayTime`——已报告为精确，未报告为 `开始 ~ 结束` 模糊区间。
- 死因：默认按直接死亡事件判定。普通刀杀和黑自己的 Q 处决都记 `刀伤`；只有 DTTrap 机关在 `OnDead` 前写一次性提示（溺水/魔法/黑洞）。尸体被搬进水池/法阵不会改变死因。项圈、审判处决等非 Murder 标 `其他`。
- 开关：`[GameChat] DeathSummary`（默认 true）。
- 可选：`[GameChat] AutoReportedFoundLocation`（默认 false）——**关闭时完全保持原样**；
  开启时只把「自动报告尸体」（自动进入调查、`DiscoverdDone && !IsReport`）改为
  `昵称在[时间]死于[死因]，被发现于[尸体当前位置所在房间]。`
  位置复用原版尸体档案口径（`Corpse.SendScanInfo` 的 `RoomId = GetArea(DeviceInfo.Pos)`，
  0.2.3 :319）。手动报告行不变。
- 新一局进入 `Survive` 时清空死因缓存和待定机关提示；死因不再读取 `DeathPond*` / `DeathOccultStageId` / `DeathWarp` 这些藏尸字段。
- `DeathCauseHook` 的 Prefix 对 `!IsAlive` 直接返回：已死的玩家被后到的重复 `OnDead`（例如陷阱先死、后到的刀杀
  400ms 回调）调用时，不再覆盖已记录的陷阱死因。
- `NoteDeath` 会记录一条诊断日志：`pid / type / cause / 是否机关提示`。
- 扫描记录来自 `DeviceManager.Scan` 的 Postfix；换局清空。
