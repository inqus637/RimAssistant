using System;
using System.Collections.Generic;
using RimAssistant.Core;
using RimAssistant.Tools;
using UnityEngine;
using Verse;

namespace RimAssistant.UI
{
    /// <summary>
    /// Floating in-game knowledge base editor window.
    /// Provides master-detail view of custom knowledge entries and embedded SoP playbooks.
    /// Operates decoupled from game state (accessible from main menu or active game).
    /// </summary>
    public class Window_KnowledgeEditor : Window
    {
        public const string windowTitle = "KnowledgeEditor";
        public static readonly Vector2 minSize = new Vector2(700f, 500f);
        public static readonly Vector2 initialSize = new Vector2(900f, 700f);
        public bool focusable = true;
        public bool closeX = true;

        public override Vector2 InitialSize => initialSize;

        public Vector2 leftScroll = Vector2.zero;
        public Vector2 rightScroll = Vector2.zero;
        public int _selectedIndex = -1;
        public string _topicBuffer = string.Empty;
        public string _textBuffer = string.Empty;
        public string _errorMessage = null;
        public string _statusMessage = null;
        public bool _isNew = false;
        private bool _confirmRestore = false;

        public Window_KnowledgeEditor()
        {
            optionalTitle = windowTitle;
            doCloseX = true;
            closeX = true;
            resizeable = true;
            draggable = true;
            doWindowBackground = true;
            absorbInputAroundWindow = false;
            preventCameraMotion = false;
            closeOnAccept = false;
            closeOnCancel = true;
            focusWhenOpened = true;
            focusable = true;
            onlyOneOfTypeAllowed = true;
            try
            {
                var resizerField = typeof(Window).GetField("resizer", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (resizerField != null)
                {
                    var resizerObj = resizerField.GetValue(this);
                    if (resizerObj != null)
                    {
                        var minField = resizerObj.GetType().GetField("minWindowSize", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                        minField?.SetValue(resizerObj, minSize);
                    }
                }
            }
            catch
            {
                // Ignore if resizer reflection fails
            }
        }

        /// <summary>
        /// Opens a new Knowledge Editor window or brings the existing instance to focus.
        /// Thread safety contract: Main thread only.
        /// </summary>
        public static void OpenOrFocus()
        {
            if (Find.WindowStack == null)
                return;

            var existing = Find.WindowStack.WindowOfType<Window_KnowledgeEditor>();
            if (existing != null)
            {
                Find.WindowStack.Notify_ClickedInsideWindow(existing);
                Find.WindowStack.Notify_ManuallySetFocus(existing);
            }
            else
            {
                Find.WindowStack.Add(new Window_KnowledgeEditor());
            }
        }

        private sealed class KnowledgeListItem
        {
            public string Topic;
            public bool IsSeed;
            public int CharCount;
            public string Label;
        }

        public override void DoWindowContents(Rect inRect)
        {
            var entries = KnowledgeStore.List();

            var items = new List<KnowledgeListItem>();
            foreach (var entry in entries)
            {
                int ch = entry.Text?.Length ?? 0;
                bool isSeed = string.Equals(entry.Source, "seed", StringComparison.OrdinalIgnoreCase);
                items.Add(new KnowledgeListItem
                {
                    Topic = entry.Topic,
                    IsSeed = isSeed,
                    CharCount = ch,
                    Label = $"{entry.Topic} ({(isSeed ? "built-in" : "custom")}, {ch}ch)"
                });
            }

            // Synchronize selected index with topic buffer if an existing item is selected
            if (!_isNew && !string.IsNullOrEmpty(_topicBuffer))
            {
                int found = items.FindIndex(it => string.Equals(it.Topic, _topicBuffer, StringComparison.OrdinalIgnoreCase));
                if (found >= 0)
                {
                    _selectedIndex = found;
                }
                else if (_selectedIndex >= items.Count)
                {
                    _selectedIndex = items.Count - 1;
                }
            }

            // Select first item on initial open if available
            if (_selectedIndex == -1 && !_isNew && items.Count > 0)
            {
                _selectedIndex = 0;
                var first = items[0];
                _topicBuffer = first.Topic;
                _textBuffer = KnowledgeStore.TryGet(first.Topic, out var e) ? (e.Text ?? string.Empty) : string.Empty;
                _errorMessage = null;
                _statusMessage = null;
            }

            // --- Left column: Topics list (~300 width) ---
            float leftWidth = 300f;
            Rect leftOutRect = new Rect(0f, 0f, leftWidth, inRect.height);
            Widgets.DrawMenuSection(leftOutRect);

            float rowHeight = 28f;
            float totalLeftHeight = items.Count * rowHeight;
            Rect leftScrollOut = leftOutRect.ContractedBy(4f);
            Rect leftViewRect = new Rect(0f, 0f, leftScrollOut.width - 16f, Mathf.Max(totalLeftHeight, leftScrollOut.height));

            Widgets.BeginScrollView(leftScrollOut, ref leftScroll, leftViewRect);
            Text.Font = GameFont.Small;
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                Rect rowRect = new Rect(0f, i * rowHeight, leftViewRect.width, rowHeight);
                bool isSelected = (!_isNew && i == _selectedIndex);

                if (Widgets.ButtonInvisible(rowRect))
                {
                    _selectedIndex = i;
                    _isNew = false;
                    _errorMessage = null;
                    _statusMessage = null;
                    _confirmRestore = false;
                    _topicBuffer = item.Topic;
                    _textBuffer = KnowledgeStore.TryGet(item.Topic, out var e) ? (e.Text ?? string.Empty) : string.Empty;
                }

                if (isSelected)
                {
                    Widgets.DrawHighlightSelected(rowRect);
                }
                Widgets.DrawHighlightIfMouseover(rowRect);

                Color oldColor = GUI.color;
                if (isSelected)
                {
                    GUI.color = Color.white;
                }

                Rect labelRect = new Rect(rowRect.x + 6f, rowRect.y + 4f, rowRect.width - 12f, rowRect.height - 8f);
                Widgets.Label(labelRect, item.Label);
                GUI.color = oldColor;
            }
            Widgets.EndScrollView();

            // --- Right column: Editor (~560 width) ---
            float rightX = leftWidth + 14f;
            float rightWidth = inRect.width - rightX;

            string sectionHeader = _isNew ? "New entry" : "Edit entry";

            float curY = 0f;
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(rightX, curY, rightWidth, 30f), sectionHeader);
            Text.Font = GameFont.Small;
            curY += 34f;

            // Topic field (single-line TextField, fixed width 520)
            Widgets.Label(new Rect(rightX, curY, rightWidth, 22f), "Topic:");
            curY += 22f;

            Rect topicRect = new Rect(rightX, curY, 520f, 26f);
            ClipboardHelper.HandleClipboardEvent(ref _topicBuffer);
            _topicBuffer = GUI.TextField(topicRect, _topicBuffer ?? string.Empty);
            curY += 32f;

            // Text field (multiline TextArea in ScrollView, fixed width 520)
            Widgets.Label(new Rect(rightX, curY, 60f, 22f), "Text:");
            Rect hintRect = new Rect(rightX + 65f, curY + 2f, rightWidth - 65f, 20f);
            Text.Font = GameFont.Tiny;
            Color oldHintCol = GUI.color;
            GUI.color = Color.gray;
            Widgets.Label(hintRect, "Ctrl+C/V/X work in these fields");
            GUI.color = oldHintCol;
            Text.Font = GameFont.Small;
            curY += 22f;

            bool hasMsg = !string.IsNullOrEmpty(_errorMessage) || !string.IsNullOrEmpty(_statusMessage);
            float bottomHeight = 24f + 4f + 32f + 4f + (hasMsg ? 36f : 0f);
            float scrollHeight = Mathf.Max(150f, inRect.height - curY - bottomHeight);

            float textHeight = Mathf.Max(300f, Mathf.CeilToInt(GUI.skin.label.CalcHeight(new GUIContent(_textBuffer ?? string.Empty), 520f))) + 20f;

            Rect textScrollOut = new Rect(rightX, curY, 540f, scrollHeight);
            Rect textScrollView = new Rect(0f, 0f, 520f, textHeight);

            rightScroll = GUI.BeginScrollView(textScrollOut, rightScroll, textScrollView);
            Rect textAreaRect = new Rect(0f, 0f, 520f, textHeight);
            ClipboardHelper.HandleClipboardEvent(ref _textBuffer);
            _textBuffer = GUI.TextArea(textAreaRect, _textBuffer ?? string.Empty);
            GUI.EndScrollView();

            curY += scrollHeight + 6f;

            // Character counter under TextArea
            Rect counterRect = new Rect(rightX, curY, 520f, 22f);
            int curLen = (_textBuffer ?? string.Empty).Length;
            int totChars = KnowledgeStore.TotalChars();
            GUI.Label(counterRect, $"{curLen}/4000 chars, total {totChars}/65536");
            curY += 26f;

            // Buttons row: Save (100x30), New (100x30), Restore defaults (160x30), Delete (100x30) step 10
            float curBtnX = rightX;

            Rect saveBtnRect = new Rect(curBtnX, curY, 100f, 30f);
            curBtnX += 100f + 10f;
            if (Widgets.ButtonText(saveBtnRect, "Save"))
            {
                _statusMessage = null;
                string checkText = (_topicBuffer ?? string.Empty) + " " + (_textBuffer ?? string.Empty);
                string guardErr = KnowledgeGuard.RejectForbiddenWords(checkText);
                if (guardErr != null)
                {
                    _errorMessage = guardErr;
                }
                else
                {
                    string err;
                    string oldPreview;
                    int tick = MainThreadDispatcher.CachedTicksGame;
                    if (KnowledgeStore.TryUpsertPreservingSource(_topicBuffer, _textBuffer, "user", tick, out err, out oldPreview))
                    {
                        _confirmRestore = false;
                        _isNew = false;
                        if (KnowledgeStore.Save())
                        {
                            _errorMessage = null;
                        }
                        else
                        {
                            _errorMessage = "Entry updated in memory, but writing the knowledge file failed.";
                        }
                    }
                    else
                    {
                        _errorMessage = err;
                    }
                }
            }

            Rect newBtnRect = new Rect(curBtnX, curY, 100f, 30f);
            curBtnX += 100f + 10f;
            if (Widgets.ButtonText(newBtnRect, "New"))
            {
                _topicBuffer = string.Empty;
                _textBuffer = string.Empty;
                _errorMessage = null;
                _statusMessage = null;
                _confirmRestore = false;
                _isNew = true;
                _selectedIndex = -1;
            }

            Rect restoreBtnRect = new Rect(curBtnX, curY, 160f, 30f);
            curBtnX += 160f + 10f;
            if (Widgets.ButtonText(restoreBtnRect, _confirmRestore ? "Confirm restore" : "Restore defaults"))
            {
                if (!_confirmRestore)
                {
                    _confirmRestore = true;
                    _errorMessage = null;
                    _statusMessage = "Click 'Confirm restore' to overwrite same-topic entries with factory defaults.";
                }
                else
                {
                    _confirmRestore = false;
                    _errorMessage = null;
                    _statusMessage = null;
                    int n = KnowledgeStore.RestoreFromSeed();
                    if (KnowledgeStore.Save())
                    {
                        _statusMessage = $"Restored {n} built-in topics as editable defaults";
                    }
                    else
                    {
                        _errorMessage = $"Restored {n} topics in memory, but writing the knowledge file failed.";
                    }

                    if (!string.IsNullOrEmpty(_topicBuffer) && KnowledgeStore.TryGet(_topicBuffer, out var refreshed))
                    {
                        _textBuffer = refreshed.Text ?? string.Empty;
                        _isNew = false;
                    }
                    else
                    {
                        _selectedIndex = -1;
                        _isNew = false;
                        _topicBuffer = string.Empty;
                        _textBuffer = string.Empty;
                    }
                }
            }

            Rect deleteBtnRect = new Rect(curBtnX, curY, 100f, 30f);
            if (Widgets.ButtonText(deleteBtnRect, "Delete"))
            {
                _statusMessage = null;
                bool saveFailed = false;
                if (!string.IsNullOrEmpty(_topicBuffer))
                {
                    KnowledgeStore.Delete(_topicBuffer);
                    saveFailed = !KnowledgeStore.Save();
                }
                _topicBuffer = string.Empty;
                _textBuffer = string.Empty;
                _errorMessage = saveFailed ? "Entry deleted in memory, but writing the knowledge file failed." : null;
                _confirmRestore = false;
                _isNew = false;
                _selectedIndex = -1;
            }

            curY += 34f;

            // Error or status message under buttons
            if (!string.IsNullOrEmpty(_errorMessage))
            {
                Color oldCol = GUI.color;
                GUI.color = Color.red;
                Text.Font = GameFont.Small;
                var errStyle = new GUIStyle(GUI.skin.label) { wordWrap = true };
                Rect errRect = new Rect(rightX, curY, 520f, 36f);
                GUI.Label(errRect, _errorMessage, errStyle);
                GUI.color = oldCol;
            }
            else if (!string.IsNullOrEmpty(_statusMessage))
            {
                Color oldCol = GUI.color;
                GUI.color = Color.green;
                Text.Font = GameFont.Small;
                var statusStyle = new GUIStyle(GUI.skin.label) { wordWrap = true };
                Rect statusRect = new Rect(rightX, curY, 520f, 36f);
                GUI.Label(statusRect, _statusMessage, statusStyle);
                GUI.color = oldCol;
            }
        }
    }
}
