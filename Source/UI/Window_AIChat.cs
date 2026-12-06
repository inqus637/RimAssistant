using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RimAssistant.Agent;
using RimAssistant.Core;
using UnityEngine;
using Verse;

namespace RimAssistant.UI
{
    /// <summary>
    /// Modern RimWorld-native floating AI Chat window for RimAssistant.
    /// Renders message cards with Markdown formatting (headings, tables, lists, code blocks, dividers),
    /// collapsible tool execution pills, Wayland/X11-aware copy & paste controls, and thread management.
    /// Completely decoupled from background agent execution.
    /// </summary>
    public class Window_AIChat : Window
    {
        private const string InputControlName = "RimAssistantChatInput";
        private const string RenameControlName = "RimAssistantChatRename";
        private const float CardPadding = 9f;
        private const float BlockGap = 5f;

        private static readonly Color HeaderBg = new Color(0.10f, 0.12f, 0.15f, 0.95f);
        private static readonly Color PanelBorder = new Color(0.28f, 0.32f, 0.38f, 0.85f);
        private static readonly Color FeedBg = new Color(0.07f, 0.08f, 0.10f, 0.90f);
        private static readonly Color UserCardBg = new Color(0.13f, 0.21f, 0.31f, 0.94f);
        private static readonly Color UserAccent = new Color(0.32f, 0.72f, 0.95f, 0.95f);
        private static readonly Color AssistantCardBg = new Color(0.11f, 0.13f, 0.17f, 0.96f);
        private static readonly Color AssistantAccent = new Color(0.86f, 0.68f, 0.30f, 0.95f);
        private static readonly Color ErrorCardBg = new Color(0.27f, 0.11f, 0.12f, 0.94f);
        private static readonly Color ErrorAccent = new Color(0.95f, 0.38f, 0.38f, 0.95f);
        private static readonly Color ToolPillBg = new Color(0.09f, 0.11f, 0.13f, 0.90f);
        private static readonly Color TableHeaderBg = new Color(0.17f, 0.22f, 0.29f, 0.95f);
        private static readonly Color TableRowEvenBg = new Color(0.13f, 0.15f, 0.19f, 0.78f);
        private static readonly Color TableRowOddBg = new Color(0.10f, 0.12f, 0.15f, 0.78f);
        private static readonly Color CodeBlockBg = new Color(0.06f, 0.07f, 0.09f, 0.98f);
        private static readonly Color ComposerBg = new Color(0.10f, 0.12f, 0.15f, 0.96f);
        private static readonly Color InputFieldBg = new Color(0.06f, 0.07f, 0.09f, 0.98f);
        private static readonly Color HeadingColor = new Color(0.95f, 0.82f, 0.54f);
        private static readonly Color MutedTextColor = new Color(0.68f, 0.72f, 0.78f);

        private Vector2 _scrollPosition = Vector2.zero;
        private Vector2 _convScrollPosition = Vector2.zero;
        private float _lastTotalContentHeight = 0f;
        private bool _wasNearBottom = true;
        private int _lastEntryCount = 0;
        private string _lastViewedConvId = null;
        private string _inputText = string.Empty;
        private bool _showBusyBanner = false;
        private string _bannerMessage = null;

        // UI ergonomics & visibility state
        private bool _showToolMessages = true;
        private readonly HashSet<int> _expandedToolEntries = new HashSet<int>();
        private readonly HashSet<int> _expandedAssistantToolLists = new HashSet<int>();
        private int _selectableEntryIndex = -1;
        private string _selectableCopyBuffer = string.Empty;
        private string _copyToastText = null;
        private float _copyToastUntil = 0f;

        // Conversations panel state
        private bool _showConversationsPanel = false;
        private string _viewingConvId = null;
        private string _selectedConvId = null;
        private bool _isRenaming = false;
        private string _renameBuffer = string.Empty;

        // Markdown parse cache & IMGUI styles (initialized safely during OnGUI)
        private readonly Dictionary<string, List<ChatRenderBlock>> _markdownCache = new Dictionary<string, List<ChatRenderBlock>>();
        private GUIStyle _richSmallStyle;
        private GUIStyle _richTinyStyle;
        private GUIStyle _headingStyle;
        private GUIStyle _codeStyle;
        private GUIStyle _inputStyle;

        public override Vector2 InitialSize => new Vector2(660f, 700f);

        public Window_AIChat()
        {
            doCloseX = true;
            resizeable = true;
            draggable = true;
            doWindowBackground = true;
            absorbInputAroundWindow = false;
            preventCameraMotion = false;
            closeOnAccept = false;
            closeOnCancel = true;
            focusWhenOpened = true;
            onlyOneOfTypeAllowed = true;
            optionalTitle = "RimAssistant AI";
        }

        /// <summary>
        /// Opens a new AI Chat window or focuses an existing one in the window stack.
        /// Thread safety contract: Main thread only.
        /// </summary>
        public static void OpenOrFocus()
        {
            if (Find.WindowStack == null)
                return;

            var existing = Find.WindowStack.WindowOfType<Window_AIChat>();
            if (existing != null)
            {
                Find.WindowStack.Notify_ClickedInsideWindow(existing);
                Find.WindowStack.Notify_ManuallySetFocus(existing);
            }
            else
            {
                Find.WindowStack.Add(new Window_AIChat());
            }
        }

        public override void DoWindowContents(Rect inRect)
        {
            EnsureStyles();

            string activeId = ConversationStore.ActiveId;
            if (string.IsNullOrEmpty(_viewingConvId) || ConversationStore.Get(_viewingConvId) == null)
            {
                _viewingConvId = activeId;
            }
            if (string.IsNullOrEmpty(_selectedConvId) || ConversationStore.Get(_selectedConvId) == null)
            {
                _selectedConvId = _viewingConvId;
            }

            if (_showBusyBanner && !AgentHttpServer.AgentBusy)
            {
                _showBusyBanner = false;
            }

            if (!string.IsNullOrEmpty(_copyToastText) && Time.realtimeSinceStartup > _copyToastUntil)
            {
                _copyToastText = null;
            }

            float curY = 0f;
            float gap = 6f;

            // 1. Header toolbar
            curY = DrawHeaderBar(inRect, curY, activeId) + gap;

            // 2. Collapsible Conversations drawer
            if (_showConversationsPanel)
            {
                curY = DrawConversationsDrawer(inRect, curY, activeId) + gap;
            }

            // 3. Notice when viewing an inactive thread
            bool viewingOther = !string.IsNullOrEmpty(_viewingConvId) && _viewingConvId != activeId;
            if (viewingOther)
            {
                Rect noticeRect = new Rect(0f, curY, inRect.width, 20f);
                Widgets.DrawBoxSolid(noticeRect, new Color(0.24f, 0.20f, 0.10f, 0.75f));
                Color prev = GUI.color;
                GUI.color = new Color(0.95f, 0.85f, 0.45f);
                Text.Font = GameFont.Tiny;
                Widgets.Label(new Rect(noticeRect.x + 8f, noticeRect.y + 2f, noticeRect.width - 16f, 16f),
                    "Viewing an old conversation — new messages go to the active one");
                Text.Font = GameFont.Small;
                GUI.color = prev;
                curY += 24f;
            }

            // 4. Calculate bottom composer height & feed rect
            float inputHeight = 64f;
            float metaHeight = 20f;
            float buttonsHeight = 28f;
            float composerInnerPad = 8f;
            float composerHeight = composerInnerPad + inputHeight + 4f + metaHeight + 4f + buttonsHeight + composerInnerPad;

            float feedHeight = Mathf.Max(80f, inRect.height - curY - composerHeight - gap);
            Rect feedOuterRect = new Rect(0f, curY, inRect.width, feedHeight);

            List<ChatEntry> snapshot = ConversationStore.Snapshot(_viewingConvId, 200);
            DrawMessageFeed(feedOuterRect, snapshot);

            // 5. Bottom Composer
            Rect composerRect = new Rect(0f, feedOuterRect.yMax + gap, inRect.width, composerHeight);
            DrawComposer(composerRect);
        }

        // =========================================================================================
        // 1. HEADER & CONVERSATIONS DRAWER
        // =========================================================================================

        private float DrawHeaderBar(Rect inRect, float y, string activeId)
        {
            float barHeight = 32f;
            Rect barRect = new Rect(0f, y, inRect.width, barHeight);
            Widgets.DrawBoxSolid(barRect, HeaderBg);
            DrawColoredBorder(barRect, PanelBorder);

            bool busy = AgentHttpServer.AgentBusy;
            string rawStatus = AgentLoop.AgentStatus ?? "idle";
            bool showBusyErr = ChatInputOps.ShouldShowBusyBanner(_showBusyBanner, busy);

            // Status indicator dot
            Rect dotRect = new Rect(barRect.x + 10f, barRect.y + 11f, 10f, 10f);
            Color dotColor = showBusyErr || !string.IsNullOrEmpty(_bannerMessage)
                ? ErrorAccent
                : (busy ? new Color(0.35f, 0.78f, 1f) : new Color(0.36f, 0.78f, 0.45f));
            Widgets.DrawBoxSolid(dotRect, dotColor);

            // Right-side compact controls
            float rx = barRect.xMax - 6f;
            float btnH = 24f;
            float btnY = barRect.y + 4f;

            float convBtnW = 104f;
            rx -= convBtnW;
            Rect convBtnRect = new Rect(rx, btnY, convBtnW, btnH);
            string convBtnLabel = _showConversationsPanel ? "Chats ▲" : "Chats ▼";
            if (DrawCompactButton(convBtnRect, convBtnLabel, _showConversationsPanel, "Conversation list and topic switching"))
            {
                _showConversationsPanel = !_showConversationsPanel;
                if (_showConversationsPanel)
                {
                    _selectedConvId = _viewingConvId;
                    _isRenaming = false;
                }
            }

            rx -= 4f;
            float copyChatW = 74f;
            rx -= copyChatW;
            Rect copyChatRect = new Rect(rx, btnY, copyChatW, btnH);
            if (DrawCompactButton(copyChatRect, "Copy chat", false, "Copy the whole conversation to the clipboard"))
            {
                List<ChatEntry> snap = ConversationStore.Snapshot(_viewingConvId, 200);
                CopyToClipboardWithToast(ChatMarkdownOps.FormatConversationForCopy(snap), "Chat copied");
            }

            rx -= 4f;
            float toolsW = 68f;
            rx -= toolsW;
            Rect toolsRect = new Rect(rx, btnY, toolsW, btnH);
            if (DrawCompactButton(toolsRect, _showToolMessages ? "Tools ✓" : "Tools ✕", _showToolMessages, "Show/hide tool steps"))
            {
                _showToolMessages = !_showToolMessages;
            }

            // Status / active thread label on the left
            float statusW = Mathf.Max(60f, rx - (dotRect.xMax + 12f));
            Rect statusRect = new Rect(dotRect.xMax + 8f, barRect.y + 5f, statusW, 22f);
            Conversation viewedConv = ConversationStore.Get(_viewingConvId);
            string convTitle = string.IsNullOrWhiteSpace(viewedConv?.Title) ? "Conversation" : viewedConv.Title;

            Color prev = GUI.color;
            string autoBadge = AutonomousCoordinator.Enabled
                ? $"[Auto #{AutonomousCoordinator.CycleCount}] "
                : string.Empty;
            if (!string.IsNullOrEmpty(_copyToastText))
            {
                GUI.color = new Color(0.55f, 0.92f, 0.62f);
                Widgets.Label(statusRect, _copyToastText);
            }
            else if (showBusyErr)
            {
                GUI.color = ErrorAccent;
                Widgets.Label(statusRect, "Agent is busy — wait for it to finish or press Stop");
            }
            else if (!string.IsNullOrEmpty(_bannerMessage))
            {
                GUI.color = ErrorAccent;
                Widgets.Label(statusRect, $"{rawStatus}: {_bannerMessage}");
            }
            else if (busy)
            {
                GUI.color = new Color(0.58f, 0.86f, 1f);
                Widgets.Label(statusRect, $"{autoBadge}Running ({rawStatus}) · {TruncateLabel(convTitle, 26)}");
            }
            else
            {
                GUI.color = new Color(0.86f, 0.89f, 0.94f);
                Widgets.Label(statusRect, $"{autoBadge}{TruncateLabel(convTitle, 32)} · ready");
            }
            GUI.color = prev;

            return barRect.yMax;
        }

        private float DrawConversationsDrawer(Rect inRect, float y, string activeId)
        {
            float panelHeight = _isRenaming ? 198f : 162f;
            Rect panelRect = new Rect(0f, y, inRect.width, panelHeight);
            Widgets.DrawBoxSolid(panelRect, HeaderBg);
            DrawColoredBorder(panelRect, PanelBorder);

            float innerMargin = 8f;
            float listWidth = panelRect.width - (innerMargin * 2f);
            float listHeight = panelHeight - (_isRenaming ? 76f : 44f);
            Rect listOutRect = new Rect(panelRect.x + innerMargin, panelRect.y + innerMargin, listWidth, listHeight);

            var convList = ConversationStore.List().OrderByDescending(c => c.CreatedUtc).ToList();
            float rowHeight = 25f;
            float totalContentHeight = convList.Count * rowHeight;
            Rect listViewRect = new Rect(0f, 0f, listWidth - 16f, Mathf.Max(totalContentHeight, listHeight));

            Widgets.BeginScrollView(listOutRect, ref _convScrollPosition, listViewRect);
            Text.Font = GameFont.Small;

            for (int i = 0; i < convList.Count; i++)
            {
                var conv = convList[i];
                Rect rowRect = new Rect(0f, i * rowHeight, listViewRect.width, rowHeight - 2f);
                bool isActive = conv.Id == activeId;
                bool isSelected = conv.Id == _selectedConvId;

                Widgets.DrawBoxSolid(rowRect, isSelected
                    ? new Color(0.18f, 0.28f, 0.40f, 0.92f)
                    : (isActive ? new Color(0.13f, 0.20f, 0.17f, 0.85f) : new Color(0.11f, 0.13f, 0.16f, 0.72f)));
                Widgets.DrawHighlightIfMouseover(rowRect);

                if (Widgets.ButtonInvisible(rowRect))
                {
                    _selectedConvId = conv.Id;
                    _viewingConvId = conv.Id;
                    _selectableEntryIndex = -1;
                    if (_isRenaming)
                    {
                        _renameBuffer = conv.Title ?? string.Empty;
                    }
                }

                string dateStr = conv.CreatedUtc.ToLocalTime().ToString("dd.MM HH:mm");
                int msgCount = conv.Messages?.Count ?? 0;
                string titleStr = string.IsNullOrWhiteSpace(conv.Title) ? "New conversation" : conv.Title;
                string prefix = isActive ? "● " : "  ";
                string rowText = $"{prefix}{titleStr}  ({dateStr}, {msgCount})";

                Color oldC = GUI.color;
                GUI.color = isActive ? new Color(0.55f, 0.92f, 0.62f) : (isSelected ? new Color(0.65f, 0.88f, 1f) : Color.white);
                Widgets.Label(new Rect(rowRect.x + 6f, rowRect.y + 1f, rowRect.width - 12f, rowRect.height), rowText);
                GUI.color = oldC;
            }

            Widgets.EndScrollView();

            float btnY = listOutRect.yMax + 6f;
            float btnSpacing = 6f;
            float btnWidth = (listWidth - (btnSpacing * 3f)) / 4f;

            Rect newRect = new Rect(panelRect.x + innerMargin, btnY, btnWidth, 24f);
            Rect switchRect = new Rect(newRect.xMax + btnSpacing, btnY, btnWidth, 24f);
            Rect renameRect = new Rect(switchRect.xMax + btnSpacing, btnY, btnWidth, 24f);
            Rect deleteRect = new Rect(renameRect.xMax + btnSpacing, btnY, btnWidth, 24f);

            if (Widgets.ButtonText(newRect, "+ New"))
            {
                var created = ConversationStore.TryCreate(null, out string err);
                if (created != null)
                {
                    ConversationStore.Select(created.Id);
                    _selectedConvId = created.Id;
                    _viewingConvId = created.Id;
                    _isRenaming = false;
                    _bannerMessage = null;
                    _selectableEntryIndex = -1;
                }
                else
                {
                    _bannerMessage = err;
                }
            }

            if (Widgets.ButtonText(switchRect, "Make active"))
            {
                _bannerMessage = null;
                if (!string.IsNullOrEmpty(_selectedConvId))
                {
                    ConversationStore.Select(_selectedConvId);
                    _viewingConvId = _selectedConvId;
                    _selectableEntryIndex = -1;
                }
            }

            if (Widgets.ButtonText(renameRect, "Rename"))
            {
                _isRenaming = !_isRenaming;
                if (_isRenaming)
                {
                    var c = ConversationStore.Get(_selectedConvId ?? activeId);
                    _renameBuffer = c?.Title ?? string.Empty;
                }
            }

            if (Widgets.ButtonText(deleteRect, "Delete"))
            {
                _bannerMessage = null;
                if (!string.IsNullOrEmpty(_selectedConvId))
                {
                    ConversationStore.Delete(_selectedConvId);
                    _selectedConvId = ConversationStore.ActiveId;
                    _viewingConvId = ConversationStore.ActiveId;
                    _isRenaming = false;
                    _selectableEntryIndex = -1;
                }
            }

            if (_isRenaming)
            {
                float renameY = btnY + 28f;
                Rect renameFieldRect = new Rect(panelRect.x + innerMargin, renameY, listWidth - 94f, 24f);
                Rect okRect = new Rect(renameFieldRect.xMax + 6f, renameY, 42f, 24f);
                Rect cancelRect = new Rect(okRect.xMax + 4f, renameY, 42f, 24f);

                GUI.SetNextControlName(RenameControlName);
                ClipboardHelper.HandleClipboardEvent(ref _renameBuffer, RenameControlName);
                _renameBuffer = Widgets.TextField(renameFieldRect, _renameBuffer ?? string.Empty);

                bool applyRename = false;
                Event rev = Event.current;
                if (rev != null && rev.type == EventType.KeyDown
                    && (rev.keyCode == KeyCode.Return || rev.keyCode == KeyCode.KeypadEnter)
                    && string.Equals(GUI.GetNameOfFocusedControl(), RenameControlName, StringComparison.Ordinal))
                {
                    applyRename = true;
                    rev.Use();
                }

                if (applyRename || Widgets.ButtonText(okRect, "OK"))
                {
                    if (!string.IsNullOrEmpty(_selectedConvId))
                    {
                        ConversationStore.Rename(_selectedConvId, _renameBuffer?.Trim() ?? string.Empty);
                    }
                    _isRenaming = false;
                }

                if (Widgets.ButtonText(cancelRect, "✕"))
                {
                    _isRenaming = false;
                }
            }

            return panelRect.yMax;
        }

        // =========================================================================================
        // 2. MESSAGE FEED (CARDS + MARKDOWN RENDERER)
        // =========================================================================================

        private void DrawMessageFeed(Rect feedOuterRect, List<ChatEntry> snapshot)
        {
            Widgets.DrawBoxSolid(feedOuterRect, FeedBg);
            DrawColoredBorder(feedOuterRect, PanelBorder);

            if (_viewingConvId != _lastViewedConvId)
            {
                _lastViewedConvId = _viewingConvId;
                _lastEntryCount = snapshot.Count;
                _scrollPosition.y = 999999f;
                _wasNearBottom = true;
                _selectableEntryIndex = -1;
            }
            else if (snapshot.Count != _lastEntryCount)
            {
                if (snapshot.Count > _lastEntryCount && _wasNearBottom)
                {
                    _scrollPosition.y = 999999f;
                }
                else if (snapshot.Count < _lastEntryCount)
                {
                    _scrollPosition = Vector2.zero;
                    _selectableEntryIndex = -1;
                }
                _lastEntryCount = snapshot.Count;
            }

            Rect scrollRect = feedOuterRect.ContractedBy(4f);
            float maxScroll = Mathf.Max(0f, _lastTotalContentHeight - scrollRect.height);
            _wasNearBottom = (_scrollPosition.y >= maxScroll - 48f);

            float viewWidth = Mathf.Max(140f, scrollRect.width - 18f);
            Rect viewRect = new Rect(0f, 0f, viewWidth, Mathf.Max(_lastTotalContentHeight, scrollRect.height));

            Widgets.BeginScrollView(scrollRect, ref _scrollPosition, viewRect);
            float msgY = 4f;

            if (snapshot.Count == 0)
            {
                msgY = DrawEmptyWelcomeCard(viewWidth, scrollRect.height - 8f);
            }
            else
            {
                for (int i = 0; i < snapshot.Count; i++)
                {
                    ChatEntry entry = snapshot[i];
                    if (entry == null)
                        continue;

                    string role = entry.Role?.ToLowerInvariant() ?? "system";
                    if (role == "tool" && !_showToolMessages)
                        continue;

                    if (role == "tool")
                    {
                        msgY = DrawToolEntryPill(i, entry, viewWidth, msgY);
                    }
                    else if (role == "user")
                    {
                        msgY = DrawUserCard(i, entry, viewWidth, msgY);
                    }
                    else
                    {
                        msgY = DrawAssistantOrSystemCard(i, entry, role == "assistant", viewWidth, msgY);
                    }

                    msgY += 7f;
                }

                if (AgentHttpServer.AgentBusy)
                {
                    msgY = DrawWorkingIndicatorCard(viewWidth, msgY) + 6f;
                }
            }

            _lastTotalContentHeight = msgY + 4f;
            Widgets.EndScrollView();
        }

        private float DrawEmptyWelcomeCard(float viewWidth, float availableHeight)
        {
            float cardW = Mathf.Min(viewWidth - 16f, 460f);
            float cardX = Mathf.Max(8f, (viewWidth - cardW) * 0.5f);
            float cardH = 186f;
            float cardY = Mathf.Max(16f, (availableHeight - cardH) * 0.35f);

            Rect cardRect = new Rect(cardX, cardY, cardW, cardH);
            Widgets.DrawBoxSolid(cardRect, AssistantCardBg);
            DrawColoredBorder(cardRect, PanelBorder);
            Widgets.DrawBoxSolid(new Rect(cardRect.x, cardRect.y, cardRect.width, 3f), AssistantAccent);

            Text.Font = GameFont.Small;
            GUI.color = HeadingColor;
            Widgets.Label(new Rect(cardRect.x + 14f, cardRect.y + 12f, cardRect.width - 28f, 24f),
                "<b>RimAssistant is ready to help the colony</b>");

            GUI.color = MutedTextColor;
            Text.Font = GameFont.Tiny;
            Widgets.Label(new Rect(cardRect.x + 14f, cardRect.y + 38f, cardRect.width - 28f, 34f),
                "Ask a question or pick a quick start. Enter — send, Shift+Enter — new line.");
            Text.Font = GameFont.Small;
            GUI.color = Color.white;

            string[] starters =
            {
                "Survey the colony, resources and pawns, and name the main problems.",
                "Check food stock, farms and hunting readiness.",
                "Advise what to build or set up next."
            };
            string[] starterLabels =
            {
                "Survey colony and resources",
                "Check food, farms and hunting",
                "What to build or improve next?"
            };

            float sy = cardRect.y + 80f;
            for (int i = 0; i < starters.Length; i++)
            {
                Rect btnRect = new Rect(cardRect.x + 14f, sy, cardRect.width - 28f, 26f);
                if (DrawCompactButton(btnRect, starterLabels[i], false))
                {
                    if (!AgentHttpServer.AgentBusy)
                    {
                        _inputText = starters[i];
                        DoSend();
                    }
                    else
                    {
                        _inputText = starters[i];
                    }
                }
                sy += 31f;
            }

            return cardRect.yMax + 12f;
        }

        private float DrawUserCard(int index, ChatEntry entry, float viewWidth, float y)
        {
            float cardW = Mathf.Min(viewWidth - 20f, Mathf.Max(260f, viewWidth * 0.84f));
            float cardX = viewWidth - cardW;
            float innerW = cardW - (CardPadding * 2f) - 4f;
            string raw = entry.Content ?? string.Empty;

            bool isSelectMode = _selectableEntryIndex == index;
            float headerH = 20f;
            float bodyH = isSelectMode
                ? Mathf.Max(34f, _richSmallStyle.CalcHeight(new GUIContent(raw), innerW - 10f) + 14f)
                : Mathf.Max(22f, MeasureMarkdownBlocksHeight(GetParsedBlocks(raw), innerW));

            float cardH = CardPadding + headerH + 3f + bodyH + CardPadding;
            Rect cardRect = new Rect(cardX, y, cardW, cardH);

            Widgets.DrawBoxSolid(cardRect, UserCardBg);
            DrawColoredBorder(cardRect, new Color(0.28f, 0.45f, 0.62f, 0.9f));
            Widgets.DrawBoxSolid(new Rect(cardRect.x, cardRect.y, 3f, cardRect.height), UserAccent);

            // Header row
            float hx = cardRect.x + CardPadding + 3f;
            float hy = cardRect.y + CardPadding - 2f;
            Text.Font = GameFont.Tiny;
            GUI.color = UserAccent;
            Widgets.Label(new Rect(hx, hy, 120f, headerH), $"<b>You</b> · {entry.Ts.ToLocalTime():HH:mm}");
            GUI.color = Color.white;

            DrawCardCopySelectButtons(cardRect.xMax - CardPadding, hy, index, raw, ref isSelectMode);
            Text.Font = GameFont.Small;

            float bodyX = cardRect.x + CardPadding + 3f;
            float bodyY = cardRect.y + CardPadding + headerH + 2f;
            if (isSelectMode)
            {
                DrawSelectableReadOnlyTextArea(new Rect(bodyX, bodyY, innerW, bodyH), raw);
            }
            else
            {
                DrawMarkdownBlocks(GetParsedBlocks(raw), bodyX, bodyY, innerW, new Color(0.92f, 0.97f, 1f));
            }

            return cardRect.yMax;
        }

        private float DrawAssistantOrSystemCard(int index, ChatEntry entry, bool isAssistant, float viewWidth, float y)
        {
            bool isError = !isAssistant || string.Equals(entry.Status, "error", StringComparison.OrdinalIgnoreCase);
            float cardW = viewWidth - 8f;
            float cardX = 2f;
            float innerW = cardW - (CardPadding * 2f) - 4f;
            string raw = entry.Content ?? string.Empty;

            bool isSelectMode = _selectableEntryIndex == index;
            List<ChatRenderBlock> blocks = isSelectMode ? null : GetParsedBlocks(raw);

            float headerH = 20f;
            float toolsSectionH = 0f;
            bool hasToolCalls = isAssistant && entry.ToolCalls != null && entry.ToolCalls.Count > 0;
            bool toolsExpanded = hasToolCalls && _expandedAssistantToolLists.Contains(index);
            if (hasToolCalls)
            {
                toolsSectionH = 22f + (toolsExpanded ? (entry.ToolCalls.Count * 16f + 6f) : 0f);
            }

            float bodyH = isSelectMode
                ? Mathf.Max(36f, _richSmallStyle.CalcHeight(new GUIContent(raw), innerW - 10f) + 14f)
                : Mathf.Max(22f, MeasureMarkdownBlocksHeight(blocks, innerW));

            float cardH = CardPadding + headerH + (hasToolCalls ? toolsSectionH + 3f : 3f) + bodyH + CardPadding;
            Rect cardRect = new Rect(cardX, y, cardW, cardH);

            Widgets.DrawBoxSolid(cardRect, isError ? ErrorCardBg : AssistantCardBg);
            DrawColoredBorder(cardRect, isError ? new Color(0.65f, 0.25f, 0.25f, 0.9f) : PanelBorder);
            Widgets.DrawBoxSolid(new Rect(cardRect.x, cardRect.y, 3f, cardRect.height), isError ? ErrorAccent : AssistantAccent);

            // Header row
            float hx = cardRect.x + CardPadding + 3f;
            float hy = cardRect.y + CardPadding - 2f;
            Text.Font = GameFont.Tiny;
            GUI.color = isError ? ErrorAccent : AssistantAccent;
            string roleTitle = isAssistant ? (isError ? "RimAssistant · Error" : "RimAssistant") : (entry.Role ?? "system");
            Widgets.Label(new Rect(hx, hy, 220f, headerH), $"<b>{roleTitle}</b> · {entry.Ts.ToLocalTime():HH:mm}");
            GUI.color = Color.white;

            DrawCardCopySelectButtons(cardRect.xMax - CardPadding, hy, index, ChatMarkdownOps.FormatEntryForCopy(entry), ref isSelectMode);
            Text.Font = GameFont.Small;

            float contentY = cardRect.y + CardPadding + headerH + 2f;
            float contentX = cardRect.x + CardPadding + 3f;

            // Optional compact tool_calls summary strip attached to assistant reply
            if (hasToolCalls)
            {
                Rect pillRect = new Rect(contentX, contentY, Mathf.Min(210f, innerW), 20f);
                string arrow = toolsExpanded ? "▼" : "▶";
                if (DrawCompactButton(pillRect, $"{arrow} Agent actions: {entry.ToolCalls.Count}", toolsExpanded))
                {
                    if (toolsExpanded) _expandedAssistantToolLists.Remove(index);
                    else _expandedAssistantToolLists.Add(index);
                }
                contentY += 23f;

                if (toolsExpanded)
                {
                    Rect box = new Rect(contentX, contentY, innerW, entry.ToolCalls.Count * 16f + 4f);
                    Widgets.DrawBoxSolid(box, CodeBlockBg);
                    Text.Font = GameFont.Tiny;
                    GUI.color = MutedTextColor;
                    for (int t = 0; t < entry.ToolCalls.Count; t++)
                    {
                        Widgets.Label(new Rect(box.x + 6f, box.y + 2f + t * 16f, box.width - 12f, 16f),
                            "• " + entry.ToolCalls[t]);
                    }
                    GUI.color = Color.white;
                    Text.Font = GameFont.Small;
                    contentY += box.height + 3f;
                }
            }

            if (isSelectMode)
            {
                DrawSelectableReadOnlyTextArea(new Rect(contentX, contentY, innerW, bodyH), raw);
            }
            else
            {
                DrawMarkdownBlocks(blocks, contentX, contentY, innerW, isError ? new Color(1f, 0.85f, 0.85f) : new Color(0.93f, 0.95f, 0.98f));
            }

            return cardRect.yMax;
        }

        private float DrawToolEntryPill(int index, ChatEntry entry, float viewWidth, float y)
        {
            float cardW = viewWidth - 16f;
            float cardX = 6f;
            bool expanded = _expandedToolEntries.Contains(index);
            bool ok = string.Equals(entry.Status, "ok", StringComparison.OrdinalIgnoreCase);

            string rawContent = entry.Content ?? string.Empty;
            float bodyH = 0f;
            if (expanded)
            {
                bodyH = Mathf.Max(24f, _codeStyle.CalcHeight(new GUIContent(rawContent), cardW - 24f) + 10f);
            }

            float pillH = expanded ? (26f + bodyH + 6f) : 24f;
            Rect pillRect = new Rect(cardX, y, cardW, pillH);
            Widgets.DrawBoxSolid(pillRect, ToolPillBg);
            DrawColoredBorder(pillRect, new Color(0.22f, 0.24f, 0.28f, 0.75f));

            Rect copyBtnRect = new Rect(pillRect.xMax - 46f, pillRect.y + 2f, 42f, 20f);
            if (DrawCompactButton(copyBtnRect, "Copy", false, "Copy tool result"))
            {
                CopyToClipboardWithToast(ChatMarkdownOps.FormatEntryForCopy(entry), "Tool result copied");
            }

            Rect toggleRect = new Rect(pillRect.x + 4f, pillRect.y + 1f, pillRect.width - 54f, 22f);
            Widgets.DrawHighlightIfMouseover(toggleRect);
            if (Widgets.ButtonInvisible(toggleRect))
            {
                if (expanded) _expandedToolEntries.Remove(index);
                else _expandedToolEntries.Add(index);
            }

            Text.Font = GameFont.Tiny;
            Color prev = GUI.color;
            GUI.color = ok ? new Color(0.45f, 0.82f, 0.56f) : ErrorAccent;
            string statusTag = ok ? "OK" : (entry.Status ?? "ERR").ToUpperInvariant();
            string arrow = expanded ? "▼" : "▶";
            string preview = expanded ? string.Empty : " · " + ChatMarkdownOps.FormatSingleLinePreview(rawContent, 56);
            Widgets.Label(new Rect(toggleRect.x + 4f, toggleRect.y + 2f, toggleRect.width - 8f, 18f),
                $"{arrow} <color=#8CD6FF>{entry.Tool}</color> [{statusTag}]<color=#8892A0>{preview}</color>");
            GUI.color = prev;
            Text.Font = GameFont.Small;

            if (expanded)
            {
                Rect bodyBox = new Rect(pillRect.x + 8f, pillRect.y + 25f, pillRect.width - 16f, bodyH);
                Widgets.DrawBoxSolid(bodyBox, CodeBlockBg);
                GUI.Label(bodyBox.ContractedBy(4f), rawContent, _codeStyle);
            }

            return pillRect.yMax;
        }

        private float DrawWorkingIndicatorCard(float viewWidth, float y)
        {
            Rect rect = new Rect(2f, y, viewWidth - 8f, 28f);
            Widgets.DrawBoxSolid(rect, new Color(0.11f, 0.16f, 0.22f, 0.90f));
            DrawColoredBorder(rect, new Color(0.28f, 0.52f, 0.74f, 0.85f));
            Text.Font = GameFont.Tiny;
            GUI.color = new Color(0.62f, 0.88f, 1f);
            int dots = ((int)(Time.realtimeSinceStartup * 2.2f) % 3) + 1;
            string ellipsis = new string('.', dots);
            Widgets.Label(new Rect(rect.x + 10f, rect.y + 5f, rect.width - 20f, 18f),
                $"RimAssistant is running ({AgentLoop.AgentStatus ?? "thinking"}){ellipsis}");
            GUI.color = Color.white;
            Text.Font = GameFont.Small;
            return rect.yMax;
        }

        private void DrawCardCopySelectButtons(float rightEdge, float y, int entryIndex, string copyText, ref bool isSelectMode)
        {
            Rect copyRect = new Rect(rightEdge - 46f, y, 46f, 18f);
            if (DrawCompactButton(copyRect, "Copy", false, "Copy message"))
            {
                CopyToClipboardWithToast(copyText, "Copied to clipboard");
            }

            Rect selectRect = new Rect(copyRect.x - 50f, y, 46f, 18f);
            if (DrawCompactButton(selectRect, isSelectMode ? "View" : "Sel.", isSelectMode,
                isSelectMode ? "Back to pretty view" : "Open as selectable text for Ctrl+C"))
            {
                if (isSelectMode)
                {
                    _selectableEntryIndex = -1;
                    isSelectMode = false;
                }
                else
                {
                    _selectableEntryIndex = entryIndex;
                    _selectableCopyBuffer = copyText ?? string.Empty;
                    isSelectMode = true;
                }
            }
        }

        private void DrawSelectableReadOnlyTextArea(Rect rect, string raw)
        {
            Widgets.DrawBoxSolid(rect, InputFieldBg);
            DrawColoredBorder(rect, PanelBorder);
            if (!string.Equals(_selectableCopyBuffer, raw ?? string.Empty, StringComparison.Ordinal))
            {
                _selectableCopyBuffer = raw ?? string.Empty;
            }
            string copyControl = "RimAssistantMsgCopy";
            GUI.SetNextControlName(copyControl);
            ClipboardHelper.HandleClipboardEvent(ref _selectableCopyBuffer, copyControl);
            GUI.TextArea(rect.ContractedBy(3f), _selectableCopyBuffer, _inputStyle);
        }

        // =========================================================================================
        // 3. MARKDOWN BLOCK MEASUREMENT & DRAWING
        // =========================================================================================

        private List<ChatRenderBlock> GetParsedBlocks(string content)
        {
            string key = content ?? string.Empty;
            if (_markdownCache.TryGetValue(key, out List<ChatRenderBlock> cached))
                return cached;

            if (_markdownCache.Count > 120)
                _markdownCache.Clear();

            List<ChatRenderBlock> parsed = ChatMarkdownOps.ParseBlocks(key);
            _markdownCache[key] = parsed;
            return parsed;
        }

        private float MeasureMarkdownBlocksHeight(List<ChatRenderBlock> blocks, float width)
        {
            if (blocks == null || blocks.Count == 0)
                return 0f;

            float h = 0f;
            for (int i = 0; i < blocks.Count; i++)
            {
                if (i > 0)
                    h += BlockGap;
                h += MeasureSingleBlockHeight(blocks[i], width);
            }
            return h;
        }

        private float MeasureSingleBlockHeight(ChatRenderBlock block, float width)
        {
            switch (block.Kind)
            {
                case ChatBlockKind.Divider:
                    return 7f;
                case ChatBlockKind.Heading:
                    return _headingStyle.CalcHeight(new GUIContent(block.RichText ?? string.Empty), width) + 2f;
                case ChatBlockKind.ListItem:
                    float indentPx = (block.Indent * 14f) + 20f;
                    return _richSmallStyle.CalcHeight(new GUIContent(block.RichText ?? string.Empty), Mathf.Max(40f, width - indentPx));
                case ChatBlockKind.CodeBlock:
                    float codeH = _codeStyle.CalcHeight(new GUIContent(block.PlainText ?? string.Empty), Mathf.Max(40f, width - 16f));
                    return codeH + 26f;
                case ChatBlockKind.Table:
                    return MeasureTableHeight(block, width);
                case ChatBlockKind.Paragraph:
                default:
                    return _richSmallStyle.CalcHeight(new GUIContent(block.RichText ?? string.Empty), width);
            }
        }

        private void DrawMarkdownBlocks(List<ChatRenderBlock> blocks, float x, float y, float width, Color defaultColor)
        {
            if (blocks == null || blocks.Count == 0)
                return;

            float curY = y;
            Color oldColor = GUI.color;

            for (int i = 0; i < blocks.Count; i++)
            {
                ChatRenderBlock block = blocks[i];
                float bh = MeasureSingleBlockHeight(block, width);

                switch (block.Kind)
                {
                    case ChatBlockKind.Divider:
                        Widgets.DrawBoxSolid(new Rect(x, curY + 3f, width, 1f), new Color(0.32f, 0.36f, 0.44f, 0.8f));
                        break;

                    case ChatBlockKind.Heading:
                        GUI.color = HeadingColor;
                        GUI.Label(new Rect(x, curY, width, bh), block.RichText ?? string.Empty, _headingStyle);
                        break;

                    case ChatBlockKind.ListItem:
                        float indentX = x + (block.Indent * 14f);
                        float markerW = 20f;
                        GUI.color = AssistantAccent;
                        GUI.Label(new Rect(indentX, curY, markerW, 20f), block.Marker ?? "•", _richSmallStyle);
                        GUI.color = defaultColor;
                        GUI.Label(new Rect(indentX + markerW, curY, Mathf.Max(40f, width - (block.Indent * 14f) - markerW), bh),
                            block.RichText ?? string.Empty, _richSmallStyle);
                        break;

                    case ChatBlockKind.CodeBlock:
                        Rect codeRect = new Rect(x, curY, width, bh);
                        Widgets.DrawBoxSolid(codeRect, CodeBlockBg);
                        DrawColoredBorder(codeRect, new Color(0.22f, 0.25f, 0.30f, 0.9f));

                        Text.Font = GameFont.Tiny;
                        GUI.color = MutedTextColor;
                        Widgets.Label(new Rect(codeRect.x + 8f, codeRect.y + 3f, codeRect.width - 60f, 18f),
                            string.IsNullOrEmpty(block.Language) ? "code" : block.Language);
                        GUI.color = Color.white;
                        if (DrawCompactButton(new Rect(codeRect.xMax - 48f, codeRect.y + 2f, 44f, 17f), "Copy"))
                        {
                            CopyToClipboardWithToast(block.PlainText ?? string.Empty, "Code copied");
                        }
                        Text.Font = GameFont.Small;

                        GUI.color = new Color(0.84f, 0.92f, 1f);
                        GUI.Label(new Rect(codeRect.x + 8f, codeRect.y + 21f, codeRect.width - 16f, bh - 24f),
                            block.PlainText ?? string.Empty, _codeStyle);
                        break;

                    case ChatBlockKind.Table:
                        DrawTableBlock(block, x, curY, width, defaultColor);
                        break;

                    case ChatBlockKind.Paragraph:
                    default:
                        GUI.color = defaultColor;
                        GUI.Label(new Rect(x, curY, width, bh), block.RichText ?? string.Empty, _richSmallStyle);
                        break;
                }

                curY += bh + BlockGap;
            }

            GUI.color = oldColor;
        }

        private float[] ComputeTableColumnWidths(ChatRenderBlock table, float totalWidth)
        {
            int cols = table.TableRows[0].Length;
            float[] weights = new float[cols];
            float sum = 0f;

            for (int c = 0; c < cols; c++)
            {
                int maxLen = 6;
                for (int r = 0; r < table.TableRows.Count; r++)
                {
                    string cell = table.TableRows[r][c] ?? string.Empty;
                    maxLen = Math.Max(maxLen, Math.Min(42, cell.Length));
                }
                weights[c] = maxLen;
                sum += maxLen;
            }

            float[] widths = new float[cols];
            for (int c = 0; c < cols; c++)
            {
                widths[c] = Mathf.Max(56f, totalWidth * (weights[c] / Math.Max(1f, sum)));
            }

            // Normalize sum back to totalWidth
            float actualSum = widths.Sum();
            if (actualSum > 0.1f)
            {
                for (int c = 0; c < cols; c++)
                {
                    widths[c] = widths[c] * (totalWidth / actualSum);
                }
            }
            return widths;
        }

        private float MeasureTableHeight(ChatRenderBlock table, float width)
        {
            if (table.RichTableRows == null || table.RichTableRows.Count == 0)
                return 0f;

            float[] colWidths = ComputeTableColumnWidths(table, width);
            float totalH = 2f;

            for (int r = 0; r < table.RichTableRows.Count; r++)
            {
                float rowH = 20f;
                string[] row = table.RichTableRows[r];
                for (int c = 0; c < row.Length && c < colWidths.Length; c++)
                {
                    float cellW = Mathf.Max(20f, colWidths[c] - 10f);
                    float ch = _richTinyStyle.CalcHeight(new GUIContent(row[c] ?? string.Empty), cellW) + 8f;
                    if (ch > rowH)
                        rowH = ch;
                }
                totalH += rowH;
            }

            return totalH;
        }

        private void DrawTableBlock(ChatRenderBlock table, float x, float y, float width, Color defaultColor)
        {
            if (table.RichTableRows == null || table.RichTableRows.Count == 0)
                return;

            float[] colWidths = ComputeTableColumnWidths(table, width);
            float rowY = y;
            float fullH = MeasureTableHeight(table, width);

            Rect tableBorder = new Rect(x, y, width, fullH);
            Color prev = GUI.color;

            for (int r = 0; r < table.RichTableRows.Count; r++)
            {
                string[] row = table.RichTableRows[r];
                float rowH = 20f;
                for (int c = 0; c < row.Length && c < colWidths.Length; c++)
                {
                    float cellW = Mathf.Max(20f, colWidths[c] - 10f);
                    float ch = _richTinyStyle.CalcHeight(new GUIContent(row[c] ?? string.Empty), cellW) + 8f;
                    if (ch > rowH)
                        rowH = ch;
                }

                Rect rowRect = new Rect(x, rowY, width, rowH);
                Color bg = (table.HasHeader && r == 0)
                    ? TableHeaderBg
                    : (r % 2 == 0 ? TableRowEvenBg : TableRowOddBg);
                Widgets.DrawBoxSolid(rowRect, bg);

                float cellX = x;
                for (int c = 0; c < colWidths.Length; c++)
                {
                    float cw = colWidths[c];
                    string text = c < row.Length ? (row[c] ?? string.Empty) : string.Empty;
                    GUI.color = (table.HasHeader && r == 0) ? HeadingColor : defaultColor;
                    GUI.Label(new Rect(cellX + 5f, rowY + 4f, Mathf.Max(12f, cw - 10f), rowH - 6f), text, _richTinyStyle);

                    if (c > 0)
                    {
                        Widgets.DrawBoxSolid(new Rect(cellX, rowY, 1f, rowH), new Color(0.24f, 0.28f, 0.34f, 0.7f));
                    }
                    cellX += cw;
                }

                Widgets.DrawBoxSolid(new Rect(x, rowY + rowH - 1f, width, 1f), new Color(0.24f, 0.28f, 0.34f, 0.6f));
                rowY += rowH;
            }

            DrawColoredBorder(tableBorder, new Color(0.28f, 0.33f, 0.40f, 0.85f));
            GUI.color = prev;
        }

        // =========================================================================================
        // 4. COMPOSER FOOTER & SEND LOGIC
        // =========================================================================================

        private void DrawComposer(Rect composerRect)
        {
            Widgets.DrawBoxSolid(composerRect, ComposerBg);
            DrawColoredBorder(composerRect, PanelBorder);

            float pad = 8f;
            float innerW = composerRect.width - (pad * 2f);
            float inputX = composerRect.x + pad;
            float inputY = composerRect.y + pad;
            float inputH = 64f;
            Rect inputBoxRect = new Rect(inputX, inputY, innerW, inputH);

            bool isFocused = string.Equals(GUI.GetNameOfFocusedControl(), InputControlName, StringComparison.Ordinal);
            Widgets.DrawBoxSolid(inputBoxRect, InputFieldBg);
            DrawColoredBorder(inputBoxRect, isFocused ? UserAccent : new Color(0.24f, 0.28f, 0.34f, 0.9f));

            bool enterPressed = false;
            Event ev = Event.current;
            if (ev != null && ev.type == EventType.KeyDown)
            {
                bool isEnter = ev.keyCode == KeyCode.Return || ev.keyCode == KeyCode.KeypadEnter;
                if (ChatInputOps.ShouldSendOnKeyDown(isEnter, ev.shift, _isRenaming))
                {
                    enterPressed = true;
                    ev.Use();
                }
            }

            GUI.SetNextControlName(InputControlName);
            ClipboardHelper.HandleClipboardEvent(ref _inputText, InputControlName);
            _inputText = GUI.TextArea(inputBoxRect.ContractedBy(4f), _inputText ?? string.Empty, _inputStyle);

            if (string.IsNullOrEmpty(_inputText))
            {
                Color prev = GUI.color;
                GUI.color = new Color(0.50f, 0.54f, 0.60f, 0.85f);
                Text.Font = GameFont.Small;
                Widgets.Label(new Rect(inputBoxRect.x + 9f, inputBoxRect.y + 7f, inputBoxRect.width - 18f, 24f),
                    "Type a task for the agent... (Enter — send, Shift+Enter — new line)");
                GUI.color = prev;
            }

            if (enterPressed)
            {
                DoSend();
            }

            // Context budget mini-bar & clipboard hint
            float metaY = inputBoxRect.yMax + 4f;
            float usedK = AgentLoop.LastContextUsed / 1000f;
            int limitK = AgentLoop.LastContextLimit / 1000;
            // LastRequestChars is what actually goes over the wire: the cascade-fitted
            // conversation plus the tool traffic of this run plus the serialized tool schemas.
            float requestK = AgentLoop.LastRequestChars / 1000f;

            float barW = 90f;
            Rect ctxBarRect = new Rect(inputX, metaY + 4f, barW, 10f);
            Widgets.DrawBoxSolid(ctxBarRect, InputFieldBg);
            float fillRatio = limitK > 0 ? Mathf.Clamp01(usedK / limitK) : 0f;
            if (fillRatio > 0f)
            {
                Color barCol = fillRatio > 0.85f ? ErrorAccent : (fillRatio > 0.65f ? AssistantAccent : UserAccent);
                Widgets.DrawBoxSolid(new Rect(ctxBarRect.x + 1f, ctxBarRect.y + 1f, (ctxBarRect.width - 2f) * fillRatio, ctxBarRect.height - 2f), barCol);
            }
            DrawColoredBorder(ctxBarRect, new Color(0.24f, 0.28f, 0.34f, 0.8f));

            Text.Font = GameFont.Tiny;
            Color oldColor = GUI.color;
            GUI.color = MutedTextColor;
            Widgets.Label(new Rect(ctxBarRect.xMax + 8f, metaY + 1f, 220f, 18f),
                $"ctx {usedK:F1}K/{limitK}K → req {requestK:F1}K");

            GUI.color = new Color(0.55f, 0.60f, 0.67f);
            Widgets.Label(new Rect(composerRect.xMax - pad - 190f, metaY + 1f, 190f, 18f),
                "Ctrl+C/V/X/A · Shift+Enter");
            GUI.color = oldColor;
            Text.Font = GameFont.Small;

            // Bottom action buttons row: [Paste] [Copy]  ...  [Clear] [Stop] [Send]
            float btnsY = metaY + 22f;
            float btnH = 28f;

            Rect pasteBtn = new Rect(inputX, btnsY, 82f, btnH);
            if (DrawCompactButton(pasteBtn, "Paste", false, "Paste text from the system clipboard"))
            {
                if (ClipboardHelper.PasteIntoBuffer(ref _inputText, InputControlName))
                {
                    GUI.FocusControl(InputControlName);
                }
                else
                {
                    ShowCopyToast("Clipboard is empty");
                }
            }

            Rect copyDraftBtn = new Rect(pasteBtn.xMax + 6f, btnsY, 64f, btnH);
            if (DrawCompactButton(copyDraftBtn, "Copy", false, "Copy the input field text"))
            {
                CopyToClipboardWithToast(_inputText ?? string.Empty, "Input text copied");
            }

            float rightX = composerRect.xMax - pad;
            float sendW = 112f;
            rightX -= sendW;
            Rect sendRect = new Rect(rightX, btnsY, sendW, btnH);

            rightX -= 6f;
            float stopW = 74f;
            rightX -= stopW;
            Rect stopRect = new Rect(rightX, btnsY, stopW, btnH);

            rightX -= 6f;
            float clearW = 82f;
            rightX -= clearW;
            Rect clearRect = new Rect(rightX, btnsY, clearW, btnH);

            if (Widgets.ButtonText(clearRect, "Clear"))
            {
                string viewId = _viewingConvId ?? ConversationStore.ActiveId;
                ConversationStore.Clear(viewId);
                _scrollPosition = Vector2.zero;
                _selectableEntryIndex = -1;
            }

            float autoX = copyDraftBtn.xMax + 10f;
            float autoMaxW = Mathf.Max(0f, (clearRect.x - 8f) - autoX);
            if (autoMaxW >= 96f)
            {
                bool autoOn = AutonomousCoordinator.Enabled;
                bool autoNext = autoOn;
                Rect autoRect = new Rect(autoX, btnsY + 2f, Mathf.Min(120f, autoMaxW), 24f);
                Color autoPrev = GUI.color;
                GUI.color = autoOn ? new Color(0.55f, 0.92f, 0.62f) : Color.white;
                Widgets.CheckboxLabeled(autoRect, "Autonomous", ref autoNext);
                GUI.color = autoPrev;
                TooltipHandler.TipRegion(
                    autoRect,
                    "Endless autonomous colony monitoring loop. Closing the chat does not stop it; the Stop button does.");
                if (autoNext != autoOn)
                {
                    string targetConvId = _viewingConvId ?? ConversationStore.ActiveId;
                    AutonomousCoordinator.SetEnabled(autoNext, targetConvId);
                }
            }

            Color prevBg = GUI.backgroundColor;
            if (AgentHttpServer.AgentBusy)
            {
                GUI.backgroundColor = new Color(0.85f, 0.34f, 0.34f);
            }
            if (Widgets.ButtonText(stopRect, "Stop"))
            {
                AgentLoop.Cancel("stop_button");
            }
            GUI.backgroundColor = prevBg;

            GUI.backgroundColor = AgentHttpServer.AgentBusy
                ? new Color(0.45f, 0.50f, 0.55f)
                : new Color(0.28f, 0.58f, 0.80f);
            if (Widgets.ButtonText(sendRect, "Send"))
            {
                DoSend();
            }
            GUI.backgroundColor = prevBg;
        }

        private void DoSend()
        {
            string text = _inputText?.Trim();
            if (string.IsNullOrEmpty(text))
                return;

            if (AgentHttpServer.AgentBusy)
            {
                _showBusyBanner = true;
                return;
            }

            _showBusyBanner = false;
            _bannerMessage = null;
            _inputText = string.Empty;
            _wasNearBottom = true;
            _scrollPosition.y = 999999f;

            // Fire-and-forget off the game thread: context assembly + JSON serialization
            // happen on the pool (Zero-TPS); continuation touches only thread-safe
            // ChatBuffer / AgentLog. AgentBusyException = lost acquire race, already
            // signalled by the busy banner — not an error.
            _ = Task.Run(() => AgentLoop.SendMessageAsync(text, CancellationToken.None)).ContinueWith(t =>
            {
                if (t.IsFaulted && t.Exception != null)
                {
                    bool onlyBusy = t.Exception.InnerExceptions.Count > 0 &&
                                    t.Exception.InnerExceptions.All(e => e is AgentBusyException);
                    if (!onlyBusy)
                    {
                        AgentLog.Error("chat_ui", t.Exception.InnerException?.Message ?? t.Exception.Message);
                    }
                }
            }, TaskScheduler.Default);
        }

        // =========================================================================================
        // 5. HELPERS & STYLES
        // =========================================================================================

        private void EnsureStyles()
        {
            if (_richSmallStyle != null)
                return;

            Text.Font = GameFont.Small;
            _richSmallStyle = new GUIStyle(Text.CurFontStyle)
            {
                richText = true,
                wordWrap = true,
                alignment = TextAnchor.UpperLeft,
                padding = new RectOffset(0, 0, 0, 0)
            };
            _richSmallStyle.normal.textColor = Color.white;

            _headingStyle = new GUIStyle(_richSmallStyle)
            {
                fontStyle = FontStyle.Bold
            };

            _inputStyle = new GUIStyle(Text.CurTextAreaStyle)
            {
                wordWrap = true,
                richText = false,
                alignment = TextAnchor.UpperLeft,
                padding = new RectOffset(4, 4, 4, 4)
            };
            _inputStyle.normal.background = null;
            _inputStyle.active.background = null;
            _inputStyle.focused.background = null;
            _inputStyle.hover.background = null;
            _inputStyle.normal.textColor = new Color(0.95f, 0.97f, 1f);

            Text.Font = GameFont.Tiny;
            _richTinyStyle = new GUIStyle(Text.CurFontStyle)
            {
                richText = true,
                wordWrap = true,
                alignment = TextAnchor.UpperLeft,
                padding = new RectOffset(0, 0, 0, 0)
            };
            _richTinyStyle.normal.textColor = Color.white;

            _codeStyle = new GUIStyle(_richTinyStyle)
            {
                richText = false,
                wordWrap = true
            };
            _codeStyle.normal.textColor = Color.white;

            Text.Font = GameFont.Small;
        }

        private void CopyToClipboardWithToast(string text, string toast)
        {
            ClipboardHelper.WriteClipboardText(text ?? string.Empty);
            ShowCopyToast(toast);
        }

        private void ShowCopyToast(string toast)
        {
            _copyToastText = "✓ " + toast;
            _copyToastUntil = Time.realtimeSinceStartup + 2.5f;
        }

        private static bool DrawCompactButton(Rect rect, string label, bool active = false, string tooltip = null)
        {
            Color prevBg = GUI.backgroundColor;
            Color prevCol = GUI.color;
            if (active)
            {
                GUI.backgroundColor = new Color(0.28f, 0.56f, 0.78f);
                GUI.color = new Color(0.90f, 0.97f, 1f);
            }

            GameFont prevFont = Text.Font;
            Text.Font = GameFont.Tiny;
            bool clicked = Widgets.ButtonText(rect, label);
            Text.Font = prevFont;

            GUI.backgroundColor = prevBg;
            GUI.color = prevCol;

            if (!string.IsNullOrEmpty(tooltip))
            {
                TooltipHandler.TipRegion(rect, tooltip);
            }
            return clicked;
        }

        private static void DrawColoredBorder(Rect rect, Color color)
        {
            Color prev = GUI.color;
            GUI.color = color;
            Widgets.DrawBox(rect, 1);
            GUI.color = prev;
        }

        private static string TruncateLabel(string value, int maxChars)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= maxChars)
                return value ?? string.Empty;
            return value.Substring(0, Math.Max(1, maxChars - 1)) + "…";
        }
    }
}
