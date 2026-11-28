using System.Collections.Generic;
using ClueDetail.Core;
using HarmonyLib;
using Data;
using Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ClueDetail.Features.Client.ClueCard
{
    /// <summary>
    /// 卡片实例上「我们补出来的那两格」的持有者（**每个卡片实例一个**）。
    /// </summary>
    /// <remarks>
    /// 为什么需要它：补丁是 <c>static</c> 的，而节点是**每个实例**各自的
    /// （同一个 <c>UI_ClueSubItem</c> 实例会按列表需要反复 <c>SetInfo</c> 复用，
    /// 甚至在线索行与伪证行之间来回切换）。
    /// <para>
    /// <see cref="Live"/> 只为**热关闭**服务：那时要把场上所有补出来的节点撤掉
    /// （见 <see cref="ClueCardBuilder.ResetAll"/>）。用 <c>Awake</c>/<c>OnDestroy</c>
    /// 维护而不是 <c>FindObjectsOfType</c>：后者默认找不到「未激活」的对象，
    /// 而平板关掉时这些卡片正好是未激活的。
    /// </para>
    /// </remarks>
    internal sealed class ClueCardExtra : MonoBehaviour
    {
        private static readonly List<ClueCardExtra> Live = new List<ClueCardExtra>();

        private static readonly GameObject[] None = new GameObject[0];

        /// <summary>补出来的节点是否已经就位。</summary>
        public bool Built;

        /// <summary>这一份节点是给「伪证行」建的还是给「线索行」建的（两级容器不同）。</summary>
        public bool IsStatement;

        /// <summary>鼠标此刻是否停在这一行上。</summary>
        public bool Hovering;

        /// <summary>补出来的活动卡面（克隆自房间卡）。</summary>
        public GameObject WhatImage;

        /// <summary>活动卡面的矩形（版式按它调）。</summary>
        public RectTransform WhatRect;

        /// <summary>补出来的整句文本框（克隆自房间名文本框）。</summary>
        public TMP_Text Sentence;

        /// <summary>整句文本框的矩形。</summary>
        public RectTransform SentenceRect;

        /// <summary>原版的图标组节点 —— 悬浮显示整句时要临时把它们藏起来。</summary>
        public GameObject[] IconNodes = None;

        /// <summary>图标组各节点在 prefab 里的原始激活状态（取消悬浮时按它恢复）。</summary>
        public bool[] IconActive;

        public RectTransform WhereImage;

        public RectTransform WhereText;

        public RectTransform WhenText;

        /// <summary>分隔竖线（<c>GetImage(4)</c> = <c>ClueIconLine</c>）；角色线索按普通行渲染时要恢复它。</summary>
        public RectTransform LineNode;

        /// <summary>这一行是否被我们改成了「角色线索按普通行」渲染。</summary>
        public bool RoleNormalized;

        

        /// <summary>「提出命题」按钮（旧版 136x64 @ +215；0.1.18 改成 100x80 @ +244）。</summary>

        public RectTransform SubmitRect;

        public RectTransform Line;

        /// <summary>原版三格（房间卡 / 房间名 / 时间）在 prefab 里的原始激活状态。</summary>
        public bool WhereImageActive;

        public bool WhereTextActive;

        public bool WhenTextActive;

        /// <summary>这一行的根节点（收集「原版角色线索整句」时要扫整棵树）。</summary>
        public Transform Root;

        /// <summary>悬浮期间被我们压掉的原版整句文本（退出悬浮时按它恢复）。</summary>
        public readonly List<TMP_Text> HiddenOriginalSentences = new List<TMP_Text>();

        private void Awake()
        {
            Live.Add(this);
        }

        private void OnDestroy()
        {
            Live.Remove(this);
        }

        /// <summary>取一份当前存活实例的快照（遍历期间可能有对象被销毁，所以先拷出来）。</summary>
        public static ClueCardExtra[] Snapshot()
        {
            return Live.ToArray();
        }
    }

    /// <summary>
    /// 线索卡片上「活动卡面 + 整句文本」两格的全部逻辑。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 0.1.18 的 <c>UI_ClueSubItem</c> prefab（<c>common_prefab</c> bundle，地址
    /// <c>Assets/@Resources/Prefabs/UI/SubItem/UI_ClueSubItem.prefab</c>）里，
    /// 线索行的图标区是 <c>Clue/ClueContent/ClueIconParent</c>，其中直接子节点为：
    /// <c>ClueIconPanel</c>（整条底图）/ <c>ClueWhereImage</c>（房间卡 150x80）/
    /// <c>ClueWhereText</c>（房间名 140x60）/ <c>ClueIconLine</c>（分隔竖线 4x80）/
    /// <c>ClueWhenText</c>（时间 140x60）。伪证行是同一套结构，容器叫
    /// <c>Statement/StatementFrame/StatementContent/StatementIconParent</c>。
    /// </para>
    /// <para>
    /// 我们**不重建 prefab**，只克隆现成节点：
    /// 活动卡面克隆 <c>ClueWhereImage</c>（同一条底图上的一格），
    /// 整句克隆 <c>ClueWhereText</c>（同款 <c>TMP_Text</c>，字体材质跟着来）。
    /// 克隆出来的图形一律关掉 <c>raycastTarget</c>：行悬停靠的是整条的
    /// <c>MousePanel</c>，多一个射线目标就可能把悬停事件截胡。
    /// </para>
    /// </remarks>
    internal static class ClueCardBuilder
    {
        /// <summary>补出来的活动卡面节点名（同时也是「这一格是我们加的」的标记）。</summary>
        public const string WhatNodeName = "ClueDetailWhatCard";

        /// <summary>补出来的整句文本框节点名。</summary>
        public const string SentenceNodeName = "ClueDetailSentence";

        /// <summary>
        /// 原版「角色线索整句」的节点名 —— 悬浮时也要一起压掉，否则两句叠字。
        /// </summary>
        /// <remarks>
        /// 0.2.0 <c>UI_ClueSubItem.FillText</c>（:125078）开头就调 <c>SetSpecial</c>（:125116）：
        /// <c>Define.IsSpecialClue</c>（:136257，= <c>IsRoleClueId</c>，0.2.0 只认 11037 / 11038，:136243）
        /// 为真时，它把房间卡 / 房间名 / 分隔线 / 时间四格全 <c>SetActive(false)</c>（:125131-125134），
        /// 并在 <c>GetObject(1)</c>（= prefab 里的 <c>Clue</c> 节点）下建一个**常显整句**
        /// <c>SpecialSentenceText</c>（478×76 @ +45，:124783-124808，文本 = <c>Util.FormatSpecialClue</c>）。
        /// 它既不在 <c>ClueIconParent</c>（<see cref="ClueCardExtra.IconNodes"/> 的收集容器）里，
        /// 也不是 <c>GetImage(2)/GetText(1)/GetText(2)</c> 那三格 ⇒ 两张隐藏网都罩不到它。
        /// 实机症状：悬浮角色线索（例：「证据被销毁」= 11038）时，我们的整句与原版那句叠在一起。
        /// </remarks>
        public const string OriginalSentenceNodeName = "SpecialSentenceText";

        /// <summary>整句文本框的高度（= 旧版详情句节点 ClueText 的 100，宽度默认同为 350）。</summary>
        private const float SentenceHeight = 100f;

        /// <summary>伪证行的整句高度（= 旧版 StatementText 的 70，宽度 355）。</summary>
        private const float StatementSentenceHeight = 70f;

        private static readonly HashSet<string> MissingSprites = new HashSet<string>();

        private static bool _warned;

        private static bool _childrenLogged;

        private static bool _guessedLogged;

        /// <summary>
        /// 按这一行实际是「线索」还是「伪证」补齐节点、套版式、填内容。
        /// </summary>
        public static void Apply(UI_ClueSubItem item, ClueManager.Clue clue)
        {
            if (item == null || clue == null)
            {
                return;
            }

            ClueCardExtra extra = item.GetComponent<ClueCardExtra>();
            if (extra == null)
            {
                extra = item.gameObject.AddComponent<ClueCardExtra>();
            }

            // 同一个实例会在线索行 / 伪证行之间复用 —— 两级的容器不同，切换时重建。
            if (extra.Built && extra.IsStatement != clue.IsStatement)
            {
                Demolish(extra);
            }

            if (!extra.Built && !Build(extra, item, clue.IsStatement))
            {
                return;
            }

            ApplyLayout(extra, clue.IsStatement);
            FillWhatCard(extra, clue);
            FillSentence(extra, clue);

            // 角色线索（11037/11038）按普通行渲染：原版 SetSpecial 刚刚把房间卡/房间名/
            // 分隔线/时间四格关掉、只留整句，这里反向恢复，并让整句始终不出现。
            extra.RoleNormalized = ClueCardFeature.RoleClueAsNormal != null
                && ClueCardFeature.RoleClueAsNormal.Value
                && Define.IsRoleClueId(clue.Info.PlayerId);
            if (extra.RoleNormalized)
            {
                NormalizeRoleCells(extra);
            }

            // 原版每次 FillText 都会按「是不是角色线索」重排那三格的显隐（SetSpecial），
            // 而同一个实例会在角色行 / 普通行之间复用 ⇒ 原始状态必须每行重记一次。
            // 只在**非悬浮**时记：悬浮时这三格正被我们强制关着，记下来就永远是 false。
            if (!extra.Hovering)
            {
                SnapshotCells(extra);
            }

            // 版式与内容都刷新完之后，按「鼠标此刻在不在这一行上」把显隐对齐一次。
            SetHover(extra, extra.Hovering);
        }

        /// <summary>线索被判为无效（原版走 <c>ClearInfo</c>）时，把我们那一格也清掉。</summary>
        public static void Clear(UI_ClueSubItem item)
        {
            if (item == null)
            {
                return;
            }

            ClueCardExtra extra = item.GetComponent<ClueCardExtra>();
            if (extra == null)
            {
                return;
            }

            SetImageEnabled(extra.WhatImage, false);
            if (extra.Sentence != null)
            {
                extra.Sentence.text = string.Empty;
            }

            SetHover(extra, false);
        }

        /// <summary>悬停切换（由原版 <c>OnEnterClue</c> / <c>OnExitClue</c> 的 Postfix 调）。</summary>
        public static void SetHover(UI_ClueSubItem item, bool hovering)
        {
            if (item == null)
            {
                return;
            }

            ClueCardExtra extra = item.GetComponent<ClueCardExtra>();
            if (extra == null || !extra.Built)
            {
                return;
            }

            SetHover(extra, hovering);
        }

        /// <summary>热关闭：把场上所有补出来的节点撤掉，并恢复被我们藏起来的原版节点。</summary>
        public static void ResetAll()
        {
            ClueCardExtra[] all = ClueCardExtra.Snapshot();
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null)
                {
                    Demolish(all[i]);
                }
            }

            MissingSprites.Clear();
            _warned = false;
            _childrenLogged = false;
            _guessedLogged = false;
        }

        // ══════════════════ 建 / 拆 ══════════════════

        /// <summary>
        /// 克隆出两格节点。返回 false 表示这一份 prefab 的结构与预期不符 ——
        /// 此时**什么都不做**（原版观感保留），并且只记一次日志。
        /// </summary>
        private static bool Build(ClueCardExtra extra, UI_ClueSubItem item, bool isStatement)
        {
            // 0.2.0：prefab 改成按索引绑定（GetImage/GetText），旧对象名（ClueWhereImage 等）不再可靠。
            // 用 UI_Base 的 protected 索引访问器取「房间卡 / 房间名 / 时间」三格，再把前两格各克隆一份。
            var tv = Traverse.Create(item);
            Image roomImage = tv.Method("GetImage", 2).GetValue<Image>();
            Image lineImage = tv.Method("GetImage", 4).GetValue<Image>();
            TMP_Text roomText = tv.Method("GetText", 1).GetValue<TMP_Text>();
            TMP_Text whenText = tv.Method("GetText", 2).GetValue<TMP_Text>();
            if (roomImage == null || roomText == null || whenText == null)
            {
                WarnOnce("卡片结构与预期不符：GetImage(2)/GetText(1)/GetText(2) 为空（0.2.0 是否又改了索引？）");
                return false;
            }

            Transform content = roomImage.transform.parent;
            if (content == null)
            {
                WarnOnce("卡片内容容器为空");
                return false;
            }

            RectTransform whereImage = roomImage.rectTransform;
            RectTransform whereText = roomText.rectTransform;
            RectTransform whenRect = whenText.rectTransform;
            extra.Root = item.transform;
            extra.WhereImage = whereImage;
            extra.SubmitRect = FindDeep(item.transform, "PropositionButton") as RectTransform;
            extra.WhereText = whereText;
            extra.WhenText = whenRect;
            extra.Line = null;
            extra.LineNode = lineImage != null ? lineImage.rectTransform : null;
            SnapshotCells(extra);

            GameObject what = UnityEngine.Object.Instantiate(whereImage.gameObject, content);
            what.name = WhatNodeName;
            DisableRaycast(what);
            SetImageEnabled(what, false);
            extra.WhatImage = what;
            extra.WhatRect = what.GetComponent<RectTransform>();

            GameObject sentence = UnityEngine.Object.Instantiate(whereText.gameObject, content);
            sentence.name = SentenceNodeName;
            DisableRaycast(sentence);
            extra.Sentence = sentence.GetComponent<TMP_Text>();
            extra.SentenceRect = sentence.GetComponent<RectTransform>();
            sentence.SetActive(false);

            // 图标组 = 内容容器的**全部**子节点（除了我们那个整句文本框）——刻意不写死节点名：
            // 官方以后再加一格也不用改代码，悬浮时也不会漏掉谁。
            // （实机反馈过「悬浮时那条分隔条还在」，根因就是当初只枚举了当时认识的那几个名字。）
            var icons = new List<GameObject>(content.childCount);
            var actives = new List<bool>(content.childCount);
            for (int i = 0; i < content.childCount; i++)
            {
                GameObject child = content.GetChild(i).gameObject;
                if (child == sentence)
                {
                    continue;
                }

                bool active = child.activeSelf;



                icons.Add(child);
                actives.Add(active);
            }

            extra.IconNodes = icons.ToArray();
            extra.IconActive = actives.ToArray();

            LogChildrenOnce(content.name, content);

            extra.IsStatement = isStatement;
            extra.Built = true;
            return true;
        }

        /// <summary>
        /// 把图标区的子节点名打一次日志。
        /// </summary>
        /// <remarks>
        /// 实机排查「某条线还在 / 某一格不见了」时，这一行能直接给出**运行期**的节点集合
        /// —— 静态 dump 出来的 prefab 与运行期不一致时（历史上真踩过：dump 到了孤儿 bundle），
        /// 这是最快的对照。
        /// </remarks>
        private static void LogChildrenOnce(string contentName, Transform content)
        {
            if (_childrenLogged)
            {
                return;
            }

            _childrenLogged = true;
            var names = new List<string>(content.childCount);
            for (int i = 0; i < content.childCount; i++)
            {
                GameObject child = content.GetChild(i).gameObject;
                names.Add(child.name + (child.activeSelf ? string.Empty : "(未激活)"));
            }

            global::ClueDetail.Core.Log.Info(
                contentName + " 的图标区节点：" + string.Join(" / ", names.ToArray()));
        }

        /// <summary>撤掉补出来的节点，并把原版图标组恢复显示。</summary>
        private static void Demolish(ClueCardExtra extra)
        {
            if (extra.WhatImage != null)
            {
                UnityEngine.Object.Destroy(extra.WhatImage);
            }

            if (extra.Sentence != null)
            {
                UnityEngine.Object.Destroy(extra.Sentence.gameObject);
            }

            if (extra.IconNodes != null)
            {
                for (int i = 0; i < extra.IconNodes.Length; i++)
                {
                    if (extra.IconNodes[i] != null)
                    {
                        bool wasActive = extra.IconActive == null || i >= extra.IconActive.Length || extra.IconActive[i];
                        extra.IconNodes[i].SetActive(wasActive);
                    }
                }
            }

            extra.WhatImage = null;
            extra.WhatRect = null;
            extra.Sentence = null;
            extra.SentenceRect = null;
            extra.IconNodes = new GameObject[0];
            extra.IconActive = null;
            HideOriginalSentence(extra, false);
            extra.Root = null;
            extra.WhereImage = null;
            extra.SubmitRect = null;
            extra.WhereText = null;
            extra.WhenText = null;
            extra.Line = null;
            extra.Built = false;
            extra.Hovering = false;
        }

        // ══════════════════ 版式 ══════════════════

        private static void ApplyLayout(ClueCardExtra extra, bool isStatement)
        {
            float size = Size();

            if (!isStatement)
            {
                // 线索行：位置与宽度全部走配置 —— 这正是「官方缩减掉的那一栏宽度」的还原入口。
                SetX(extra.WhereImage, ClueCardFeature.RoomX.Value);
                SetWidth(extra.WhereImage, ClueCardFeature.RoomWidth.Value);
                SetX(extra.WhereText, ClueCardFeature.RoomX.Value);
                SetWidth(extra.WhereText, ClueCardFeature.RoomWidth.Value);
                SetX(extra.Line, ClueCardFeature.LineX.Value);
                SetX(extra.WhenText, ClueCardFeature.WhenX.Value);

                if (extra.SubmitRect != null)
                {
                    SetBox(
                        extra.SubmitRect,
                        ClueCardFeature.SubmitX.Value,
                        ClueCardFeature.SubmitWidth.Value,
                        ClueCardFeature.SubmitHeight.Value);
                }

                if (ClueCardFeature.ShowWhatCard.Value)
                {
                    SetBox(extra.WhatRect, ClueCardFeature.WhatX.Value, size, size);
                }

                SetBox(
                    extra.SentenceRect,
                    ClueCardFeature.SentenceX.Value,
                    ClueCardFeature.SentenceWidth.Value,
                    SentenceHeight);
                return;
            }

            // 伪证行没有配置项（它的版式和线索行不同轴）：活动卡面塞进「房间」与「时间」之间的空档，
            // 塞不下就把时间整体右移 —— 伪证行右侧没有「提出命题」按钮，让位是安全的。
            RectTransform where = extra.WhereImage;
            RectTransform when = extra.WhenText;
            if (where == null || when == null)
            {
                return;
            }

            float whereRight = where.anchoredPosition.x + where.sizeDelta.x * 0.5f;
            float whenLeft = when.anchoredPosition.x - when.sizeDelta.x * 0.5f;
            float need = size + Gap * 2f;
            if (whenLeft - whereRight < need)
            {
                float shift = need - (whenLeft - whereRight);
                when.anchoredPosition = new Vector2(when.anchoredPosition.x + shift, when.anchoredPosition.y);
                whenLeft += shift;
            }

            if (ClueCardFeature.ShowWhatCard.Value)
            {
                SetBox(extra.WhatRect, (whereRight + whenLeft) * 0.5f, size, size);
            }

            float whereLeft = where.anchoredPosition.x - where.sizeDelta.x * 0.5f;
            float whenRight = when.anchoredPosition.x + when.sizeDelta.x * 0.5f;
            float center = (whereLeft + whenRight) * 0.5f;
            float width = Mathf.Clamp(whenRight - whereLeft, 200f, 596f);
            SetBox(extra.SentenceRect, center, width, StatementSentenceHeight);
        }

        /// <summary>活动卡面之间的最小留白。</summary>
        private const float Gap = 8f;

        private static float Size()
        {
            return Mathf.Clamp(ClueCardFeature.WhatCardSize.Value, 16f, 200f);
        }

        // ══════════════════ 内容 ══════════════════

        /// <summary>
        /// 填活动卡面。图源沿用旧版口径：先 <c>{活动}_{房间}_card</c>，再 <c>{活动}_card</c>。
        /// </summary>
        /// <remarks>
        /// ⚠️ 活动解析不出来（<c>WNone</c>）时，按 <see cref="ClueCardFeature.GuessWhatCard"/> 决定：
        /// 默认退化为「该房间存在的第一种设备」的卡面（别让那一格空着），
        /// 但**文本不跟着猜** —— 仍是通用文案或原版句式。图片确实取不到时留空。
        /// </remarks>
        private static void FillWhatCard(ClueCardExtra extra, ClueManager.Clue clue)
        {
            if (extra.WhatImage == null || !ClueCardFeature.ShowWhatCard.Value)
            {
                SetImageEnabled(extra.WhatImage, false);
                return;
            }

            // 卡面用 ResolveForCard：它比文本多一条 —— 11037「黑幕切断了电力」映射成电闸
            //（旧版那一格显示的就是破坏电闸的设备图；0.1.18 里 WFusebox_card 仍在）。
            EWhatType what = ClueWhat.ResolveForCard(clue);
            if (what == EWhatType.WNone)
            {
                what = GuessFromRoom(clue.Info.RoomId);
            }

            if (what == EWhatType.WNone)
            {
                SetImageEnabled(extra.WhatImage, false);
                return;
            }

            Sprite sprite = LoadCard(what.ToString(), RoomTypeName(clue.Info.RoomId));
            if (sprite == null)
            {
                SetImageEnabled(extra.WhatImage, false);
                return;
            }

            Image image = extra.WhatImage.GetComponent<Image>();
            if (image == null)
            {
                return;
            }

            image.sprite = sprite;
            image.color = Color.white;
            image.enabled = true;
        }

        /// <summary>
        /// 活动解析不出来时的兜底：这个房间里第一种设备。
        /// </summary>
        /// <remarks>
        /// 为什么敢给：候选集是从**客户端自己的设备表**里按房间反查出来的
        /// （<see cref="RoomDeviceScan.CandidatesOf"/>），所以图上这台设备**确实在那个房间里**，
        /// 只是不一定就是这条线索对应的那一台。房主明确关了下发时（<c>AllowDetail == false</c>）
        /// 一律不给 —— 那是"别补"，不是"补不出来"。
        /// </remarks>
        private static EWhatType GuessFromRoom(int roomId)
        {
            if (ClueCardFeature.GuessWhatCard == null || !ClueCardFeature.GuessWhatCard.Value)
            {
                return EWhatType.WNone;
            }

            if (!RoomState.AllowDetail)
            {
                return EWhatType.WNone;
            }

            List<EWhatType> candidates = RoomDeviceScan.CandidatesOf(roomId);
            if (candidates == null || candidates.Count == 0)
            {
                return EWhatType.WNone;
            }

            if (!_guessedLogged)
            {
                _guessedLogged = true;
                global::ClueDetail.Core.Log.Info("线索卡片：有线索解析不出具体活动，卡面退化为该房间的第一种设备。");
            }

            return candidates[0];
        }

        /// <summary>
        /// 原版命题句依赖 <c>Util.GetPropositionSentence</c> 里
        /// <c>GetPlayerCache(clue.OwnerId).PublicInfo.CharacterId</c> 的裸访问。
        /// 伪证/线索的所有者离房后缓存会缺失，直接调用会让 <c>UI_ClueSubItem.Refresh</c>
        /// 每帧抛空引用。所有者仍在时完全走原版格式；缺失时才尝试记录者，最后才用安全兜底句。
        /// </summary>
        private static string FormatPropositionSafely(ClueManager.Clue clue)
        {
            if (clue?.Info == null)
            {
                return string.Empty;
            }

            try
            {
                if (Managers.Player?.GetPlayerCache(clue.OwnerId) != null)
                {
                    return Util.FormatProposition(clue) ?? string.Empty;
                }

                // 伪证的所有者是提交者，句子的角色名实际取记录者；记录者仍在缓存里时沿用原版格式化。
                int fallbackOwner = clue.Info.PlayerId;
                if (fallbackOwner > 0 && Managers.Player?.GetPlayerCache(fallbackOwner) != null)
                {
                    var surrogate = new ClueManager.Clue
                    {
                        IsStatement = clue.IsStatement,
                        OwnerId = fallbackOwner,
                        Info = clue.Info
                    };
                    return Util.FormatProposition(surrogate) ?? string.Empty;
                }

                LogSentenceFallbackOnce();
            }
            catch (global::System.Exception ex)
            {
                LogSentenceFallbackOnce("原版命题句渲染失败：" + ex.Message);
            }

            return BuildFallbackSentence(clue);
        }

        private static bool _sentenceFallbackLogged;

        private static void LogSentenceFallbackOnce(string detail = null)
        {
            if (_sentenceFallbackLogged)
            {
                return;
            }

            _sentenceFallbackLogged = true;
            string suffix = string.IsNullOrEmpty(detail) ? "所有者玩家缓存缺失" : detail;
            global::ClueDetail.Core.Log.Warn(
                "线索卡片：命题句改用安全兜底（" + suffix + "），不再让平板刷新抛空引用。");
        }

        private static string BuildFallbackSentence(ClueManager.Clue clue)
        {
            try
            {
                string who = Managers.GetText("WhoSomeone");
                if (string.IsNullOrEmpty(who) || who == "WhoSomeone")
                {
                    who = "???";
                }

                string when = Util.FormatTimeSentence(clue.Info.Time);

                string roomType = RoomTypeName(clue.Info.RoomId);
                string where = string.IsNullOrEmpty(roomType) ? string.Empty : Managers.GetText(roomType);

                string activity = ClueWhat.TextOf(ClueWhat.Resolve(clue));
                if (string.IsNullOrEmpty(activity))
                {
                    activity = Localization.GenericActivity;
                }

                return who + " · " + when + " · " + where + (activity ?? string.Empty);
            }
            catch (global::System.Exception)
            {
                // 兜底句只用于「原版格式化已经不可用」的情形；这里再失败也不能让 Refresh 抛出。
                return "???";
            }
        }

        private static void FillSentence(ClueCardExtra extra, ClueManager.Clue clue)
        {
            if (extra.Sentence == null)
            {
                return;
            }

            extra.Sentence.text = FormatPropositionSafely(clue);

            // 照旧版 ClueText 节点（350x100 @ -25.3）的 TMP 设置：m_fontSize=16、
            // m_enableAutoSizing=1（min 5 / max 16）、m_lineSpacing=45、
            // m_HorizontalAlignment=1（Left —— 就是 SentenceAlignment 的默认值）。
            // ⚠️ 不这么做就是沿用模板（房间名文本框）的字号：35 且上限 35，明显偏大。
            // 配置值 ≤ 0 时**也走旧版的 16** —— 老 cfg 里存着上一版的默认 0，
            // 不能让它把字号留在模板的 35 上（实机反馈的「字更大」就是这么来的）。
            float size = ClueCardFeature.SentenceFontSize != null && ClueCardFeature.SentenceFontSize.Value > 0f
                ? ClueCardFeature.SentenceFontSize.Value
                : 16f;
            extra.Sentence.enableAutoSizing = true;
            extra.Sentence.fontSizeMin = Mathf.Min(5f, size);
            extra.Sentence.fontSizeMax = size;
            extra.Sentence.fontSize = size;
            extra.Sentence.lineSpacing = 45f;

            extra.Sentence.alignment = ParseAlignment(ClueCardFeature.SentenceAlignment?.Value);
        }

        private static Sprite LoadCard(string what, string room)
        {
            if (!string.IsNullOrEmpty(room))
            {
                // ⚠️ 「活动_房间」这种组合卡面**大多数不存在**（catalog 里只有一小部分是房间特化的，
                // 例：WShelf_Classroom_card 有、WOperatingDoor_DeconA_card 没有）。
                // 拿不到是常态，所以这里**静默**回退，别拿它刷日志 —— 只有连通用卡面都没有时才值得报。
                Sprite byRoom = Load(what + "_" + room + "_card.sprite", quiet: true);
                if (byRoom != null)
                {
                    return byRoom;
                }
            }

            return Load(what + "_card.sprite", quiet: false);
        }

        private static Sprite Load(string key, bool quiet)
        {
            Sprite sprite = Managers.Resource.Load<Sprite>(key);

            // 预载是按 Addressables 标签整包做的（School / Lobby / Tutorial），
            // 某个键不在预载集合里就会静默拿到 null —— 通用卡面拿不到才记一次，
            // 便于判断是"资源没了"还是"没预载"。
            if (!quiet && sprite == null && MissingSprites.Add(key))
            {
                global::ClueDetail.Core.Log.Warn("活动卡面 " + key + " 没能加载（未预载或资源已删），这一格留空。");
            }

            return sprite;
        }

        private static string RoomTypeName(int roomId)
        {
            Dictionary<int, RoomData> rooms = Managers.Data?.RoomDic;
            RoomData data;
            if (rooms != null && rooms.TryGetValue(roomId, out data) && data != null)
            {
                return global::System.Enum.GetName(typeof(ERoomType), data.Type);
            }

            return null;
        }

        // ══════════════════ 悬浮 ══════════════════

        private static void SetHover(ClueCardExtra extra, bool hovering)
        {
            extra.Hovering = hovering;

            bool showSentence =
                hovering &&
                ClueCardFeature.ShowSentence != null &&
                ClueCardFeature.ShowSentence.Value &&
                extra.Sentence != null &&
                !string.IsNullOrEmpty(extra.Sentence.text);

            for (int i = 0; i < extra.IconNodes.Length; i++)
            {
                if (extra.IconNodes[i] != null)
                {
                    bool wasActive = extra.IconActive == null || i >= extra.IconActive.Length || extra.IconActive[i];
                    extra.IconNodes[i].SetActive(wasActive && !showSentence);
                }
            }

            // 0.2.0 的 GetText(1)/GetText(2)/GetImage(2) 是**名字绑定**的三个节点（ClueWhereImage /
            // ClueWhereText / ClueWhenText），本来就在 IconNodes 里；这里再显式处理一遍是冗余保险
            // （防以后 prefab 把它们挪出 ClueIconParent）。三格状态见 SnapshotCells。
            if (extra.WhereImage != null)
            {
                extra.WhereImage.gameObject.SetActive(extra.WhereImageActive && !showSentence);
            }

            if (extra.WhereText != null)
            {
                extra.WhereText.gameObject.SetActive(extra.WhereTextActive && !showSentence);
            }

            if (extra.WhenText != null)
            {
                extra.WhenText.gameObject.SetActive(extra.WhenTextActive && !showSentence);
            }

            // 原版「角色线索整句」（Clue 节点下的 SpecialSentenceText）不在上面任何一张网里 ——
            // 它才是「整句与原版文字叠字」的真凶（见 OriginalSentenceNodeName 的说明）。
            // 角色线索按普通行渲染时它必须**始终**不出现（不只是悬浮时）。
            HideOriginalSentence(extra, extra.RoleNormalized || showSentence);

            if (extra.Sentence != null)
            {
                extra.Sentence.gameObject.SetActive(showSentence);
            }
        }

        /// <summary>重记原版三格（房间卡 / 房间名 / 时间）此刻的激活状态。</summary>
        /// <remarks>
        /// 为什么不能只在 <see cref="Build"/> 里记一次：同一个 <c>UI_ClueSubItem</c> 实例会在
        /// **角色线索行与普通线索行之间复用**，原版 <c>SetSpecial</c>（0.2.0 :125116）对角色线索会
        /// 把这三格关掉、对普通线索再打开。只记一次 ⇒ 退出悬浮时按错的状态恢复
        /// （正常线索的时间被永久藏掉，或角色线索的四格被错误打开）。
        /// </remarks>
        private static void SnapshotCells(ClueCardExtra extra)
        {
            if (extra.WhereImage != null)
            {
                extra.WhereImageActive = extra.WhereImage.gameObject.activeSelf;
            }

            if (extra.WhereText != null)
            {
                extra.WhereTextActive = extra.WhereText.gameObject.activeSelf;
            }

            if (extra.WhenText != null)
            {
                extra.WhenTextActive = extra.WhenText.gameObject.activeSelf;
            }
        }

        /// <summary>
        /// 角色线索按普通行渲染：把原版 <c>SetSpecial</c> 藏掉的四格恢复，让整句不再出现。
        /// </summary>
        /// <remarks>
        /// 0.2.0 <c>SetSpecial</c>（:125116-125135）对角色线索执行：
        /// <c>GetImage(2)</c>/<c>GetText(1)</c>/<c>GetImage(4)</c>/<c>GetText(2)</c> 全部
        /// <c>SetActive(false)</c>，只留 <c>SpecialSentenceText</c>。这里在 <c>FillText</c> 之后
        /// 反向恢复四格，并按恢复后的状态重记 <see cref="ClueCardExtra.IconActive"/>，
        /// 否则 <see cref="SetHover"/> 会按旧的 false 把它们再关掉。
        /// </remarks>
        private static void NormalizeRoleCells(ClueCardExtra extra)
        {
            HideOriginalSentence(extra, true);

            if (extra.WhereImage != null)
            {
                extra.WhereImage.gameObject.SetActive(true);
            }

            if (extra.WhereText != null)
            {
                extra.WhereText.gameObject.SetActive(true);
            }

            if (extra.LineNode != null)
            {
                extra.LineNode.gameObject.SetActive(true);
            }

            if (extra.WhenText != null)
            {
                extra.WhenText.gameObject.SetActive(true);
            }

            RefreshIconActive(extra);
        }

        /// <summary>按各图标节点此刻的激活状态重记 <see cref="ClueCardExtra.IconActive"/>。</summary>
        private static void RefreshIconActive(ClueCardExtra extra)
        {
            if (extra.IconNodes == null)
            {
                return;
            }

            if (extra.IconActive == null || extra.IconActive.Length != extra.IconNodes.Length)
            {
                extra.IconActive = new bool[extra.IconNodes.Length];
            }

            for (int i = 0; i < extra.IconNodes.Length; i++)
            {
                extra.IconActive[i] = extra.IconNodes[i] != null && extra.IconNodes[i].activeSelf;
            }
        }

        /// <summary>
        /// 悬浮显示整句时，把原版自带的「角色线索整句」压掉；退出悬浮时恢复。
        /// </summary>
        /// <remarks>
        /// 压的是 **TMP_Text 组件的 <c>enabled</c>**，不是 GameObject：
        /// 原版对 <c>SpecialSentenceText</c> 只管 <c>gameObject.SetActive(special)</c>（0.2.0 :125124），
        /// 从不动组件的 enabled ⇒ 我们开关 enabled 不会和原版的状态机打架；
        /// 且节点是**懒创建**的（第一条角色线索才建，:125120），所以每次悬浮都重新扫一遍。
        /// </remarks>
        private static void HideOriginalSentence(ClueCardExtra extra, bool hide)
        {
            if (!hide)
            {
                for (int i = 0; i < extra.HiddenOriginalSentences.Count; i++)
                {
                    TMP_Text text = extra.HiddenOriginalSentences[i];
                    if (text != null)
                    {
                        text.enabled = true;
                    }
                }

                extra.HiddenOriginalSentences.Clear();
                return;
            }

            // 悬浮期间 Apply 会被反复调到（原版每次 FillText 后都会重排），已经压过就不再重复收集。
            if (extra.HiddenOriginalSentences.Count > 0 || extra.Root == null)
            {
                return;
            }

            TMP_Text[] texts = extra.Root.GetComponentsInChildren<TMP_Text>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                TMP_Text text = texts[i];
                if (text == null || text.name != OriginalSentenceNodeName || !text.enabled)
                {
                    continue;
                }

                text.enabled = false;
                extra.HiddenOriginalSentences.Add(text);

                if (!_originalSentenceLogged)
                {
                    _originalSentenceLogged = true;
                    global::ClueDetail.Core.Log.Info(
                        "线索卡片：悬浮时压掉原版角色线索整句（SpecialSentenceText），不再与本模块整句叠字。");
                }
            }
        }

        private static bool _originalSentenceLogged;

        // ══════════════════ 小工具 ══════════════════

        private static void SetX(RectTransform rt, float x)
        {
            if (rt == null)
            {
                return;
            }

            Vector2 pos = rt.anchoredPosition;
            rt.anchoredPosition = new Vector2(x, pos.y);
        }

        private static void SetWidth(RectTransform rt, float width)
        {
            if (rt == null)
            {
                return;
            }

            Vector2 size = rt.sizeDelta;
            rt.sizeDelta = new Vector2(width, size.y);
        }

        private static void SetBox(RectTransform rt, float x, float width, float height)
        {
            if (rt == null)
            {
                return;
            }

            // 锚点固定成中心：这样 anchoredPosition 就是「相对整行中心」的偏移，
            // 配置项的含义不会被 prefab 里的锚点写法左右。
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(x, 0f);
            rt.sizeDelta = new Vector2(width, height);
        }

        private static void SetImageEnabled(GameObject go, bool enabled)
        {
            if (go == null)
            {
                return;
            }

            Image image = go.GetComponent<Image>();
            if (image != null)
            {
                image.enabled = enabled;
            }
        }

        private static void DisableRaycast(GameObject go)
        {
            if (go == null)
            {
                return;
            }

            Graphic[] graphics = go.GetComponentsInChildren<Graphic>(true);
            for (int i = 0; i < graphics.Length; i++)
            {
                graphics[i].raycastTarget = false;
            }
        }

        private static TextAlignmentOptions ParseAlignment(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return TextAlignmentOptions.Left;
            }

            switch (value.Trim().ToLowerInvariant())
            {
                case "center":
                case "centre":
                case "middle":
                    return TextAlignmentOptions.Center;
                case "right":
                    return TextAlignmentOptions.Right;
                default:
                    return TextAlignmentOptions.Left;
            }
        }

        private static Transform FindDeep(Transform root, string name)
        {
            if (root == null)
            {
                return null;
            }

            if (root.name == name)
            {
                return root;
            }

            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindDeep(root.GetChild(i), name);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        private static void WarnOnce(string message)
        {
            if (_warned)
            {
                return;
            }

            _warned = true;
            global::ClueDetail.Core.Log.Warn("线索卡片未能补版式：" + message + "（原版观感保留，不影响其它功能）。");
        }
    }
}
