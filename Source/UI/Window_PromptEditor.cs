using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using RimAssistant.Agent;
using RimAssistant.Core;
using UnityEngine;
using Verse;

namespace RimAssistant.UI
{
    /// <summary>
    /// Floating in-game system prompt editor window.
    /// Provides inspection, editing, and resetting of LLM system prompt override.
    /// Operates decoupled from game state (accessible from main menu or active game).
    /// </summary>
    public class Window_PromptEditor : Window
    {
        public const string windowTitle = "PromptEditor";
        public static readonly Vector2 minSize = new Vector2(700f, 500f);
        public static readonly Vector2 initialSize = new Vector2(900f, 700f);
        public bool focusable = true;
        public bool closeX = true;

        public override Vector2 InitialSize => initialSize;

        private Vector2 _scrollPosition = Vector2.zero;
        private string _buffer = string.Empty;
        private bool _prefilled = false;
        private string _errorMessage = null;
        private string _successMessage = null;

        // Propose improvement state
        private string _hint = string.Empty;
        private bool _proposing = false;
        private Task<LlmResponse> _proposeTask = null;
        private List<PromptChange> _changes = null;
        private string _proposeError = null;
        private bool[] _accepted = null;
        private string _applyMessage = null;
        private Vector2 _changesScroll = Vector2.zero;

        public Window_PromptEditor()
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
        /// Opens a new Prompt Editor window or brings the existing instance to focus.
        /// Thread safety contract: Main thread only.
        /// </summary>
        public static void OpenOrFocus()
        {
            if (Find.WindowStack == null)
                return;

            var existing = Find.WindowStack.WindowOfType<Window_PromptEditor>();
            if (existing != null)
            {
                Find.WindowStack.Notify_ClickedInsideWindow(existing);
                Find.WindowStack.Notify_ManuallySetFocus(existing);
            }
            else
            {
                Find.WindowStack.Add(new Window_PromptEditor());
            }
        }

        public override void DoWindowContents(Rect inRect)
        {
            if (!_prefilled)
            {
                _buffer = AgentLoop.BuildEditableSystemPrompt() ?? string.Empty;
                _prefilled = true;
            }

            // Polling in DoWindowContents (no sync contexts)
            if (_proposing && _proposeTask != null && _proposeTask.IsCompleted)
            {
                _proposing = false;
                if (_proposeTask.IsFaulted)
                {
                    Exception ex = _proposeTask.Exception;
                    while (ex is AggregateException agg && agg.InnerException != null)
                    {
                        ex = agg.InnerException;
                    }
                    _proposeError = ex?.Message ?? "Propose task failed";
                    _errorMessage = "Propose error: " + _proposeError;
                    _successMessage = null;
                }
                else if (_proposeTask.IsCanceled)
                {
                    _proposeError = "Propose task was canceled.";
                    _errorMessage = _proposeError;
                    _successMessage = null;
                }
                else
                {
                    var resp = _proposeTask.Result;
                    var (changes, parseError) = PromptPatch.ParseChanges(resp?.Content);
                    _changes = changes;
                    _proposeError = parseError;
                    if (!string.IsNullOrEmpty(parseError))
                    {
                        _errorMessage = parseError;
                        _successMessage = null;
                    }
                    else if (changes.Count == 0)
                    {
                        _applyMessage = "Model returned no changes.";
                        _successMessage = _applyMessage;
                        _errorMessage = null;
                    }
                    _accepted = new bool[changes.Count];
                    for (int i = 0; i < _accepted.Length; i++)
                    {
                        _accepted[i] = true;
                    }
                }
                _proposeTask = null;
            }

            float curY = 0f;
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0f, curY, inRect.width, 30f), "System prompt editor");
            curY += 32f;

            string usingStatus = PromptOverrideStore.HasOverride ? "Using: custom override" : "Using: built-in v9";
            Widgets.Label(new Rect(0f, curY, inRect.width, 30f), usingStatus);
            Text.Font = GameFont.Small;
            curY += 32f;

            Text.Font = GameFont.Tiny;
            Color oldCol = GUI.color;
            GUI.color = Color.gray;
            Widgets.Label(new Rect(0f, curY, inRect.width, 20f), "Custom override replaces the ENTIRE built-in prompt (including cheat paragraph). You are responsible for the prompt.");
            GUI.color = oldCol;
            Text.Font = GameFont.Small;
            curY += 22f;

            // Hint row ABOVE the main text scroll area
            float proposeBtnWidth = 200f;
            float hintGap = 8f;
            float hintFieldWidth = inRect.width - proposeBtnWidth - hintGap;
            Rect hintFieldRect = new Rect(0f, curY, hintFieldWidth, 22f);
            ClipboardHelper.HandleClipboardEvent(ref _hint);
            _hint = GUI.TextField(hintFieldRect, _hint ?? string.Empty);

            Rect proposeBtnRect = new Rect(hintFieldWidth + hintGap, curY, proposeBtnWidth, 22f);
            string proposeBtnLabel = _proposing ? "thinking…" : "Propose improvement…";
            if (Widgets.ButtonText(proposeBtnRect, proposeBtnLabel))
            {
                if (!_proposing)
                {
                    _proposing = true;
                    _changes = null;
                    _proposeError = null;
                    _applyMessage = null;
                    _errorMessage = null;
                    _successMessage = null;

                    var messages = PromptPatch.BuildMessages(AgentLoop.BuildSystemPrompt() ?? string.Empty, _hint);
                    _proposeTask = Task.Run(async () => await LlmClient.CompleteAsync(messages, null));
                }
            }
            curY += 26f;

            bool showCheatWarning = (_buffer ?? string.Empty).IndexOf("CHEAT MODE IS ACTIVE", StringComparison.Ordinal) >= 0
                && RimAssistant_Mod.Settings?.EnableCheats != true;
            bool hasError = !string.IsNullOrEmpty(_errorMessage);
            bool hasSuccess = !string.IsNullOrEmpty(_successMessage);
            bool hasChanges = _changes != null && _changes.Count > 0;

            float resultsHeight = hasChanges ? 146f : 0f;
            float bottomHeight = 6f + 24f + resultsHeight + 36f + (showCheatWarning ? 24f : 0f) + ((hasError || hasSuccess) ? 26f : 0f);
            float scrollHeight = Mathf.Max(60f, inRect.height - curY - bottomHeight);

            float scrollOutWidth = inRect.width;
            float viewWidth = scrollOutWidth - 20f;
            float textHeight = Mathf.Max(scrollHeight, Mathf.CeilToInt(GUI.skin.label.CalcHeight(new GUIContent(_buffer ?? string.Empty), viewWidth))) + 30f;

            Rect textScrollOut = new Rect(0f, curY, scrollOutWidth, scrollHeight);
            Rect textScrollView = new Rect(0f, 0f, viewWidth, textHeight);

            _scrollPosition = GUI.BeginScrollView(textScrollOut, _scrollPosition, textScrollView);
            Rect textAreaRect = new Rect(0f, 0f, viewWidth, textHeight);
            ClipboardHelper.HandleClipboardEvent(ref _buffer);
            _buffer = GUI.TextArea(textAreaRect, _buffer ?? string.Empty);
            GUI.EndScrollView();

            curY += scrollHeight + 6f;

            int curLen = (_buffer ?? string.Empty).Length;
            int ctxLimit = RimAssistant_Mod.Settings?.ContextLimitKChars ?? 32;
            Rect counterRect = new Rect(0f, curY, 350f, 22f);
            GUI.Label(counterRect, $"{curLen}/20000 chars, context budget: {ctxLimit}K chars");

            Rect hintRect = new Rect(360f, curY, inRect.width - 360f, 22f);
            Text.Font = GameFont.Tiny;
            Color oldColHint = GUI.color;
            GUI.color = Color.gray;
            Widgets.Label(hintRect, "Ctrl+C/V/X work in these fields");
            GUI.color = oldColHint;
            Text.Font = GameFont.Small;

            curY += 24f;

            // Results panel when changes are available
            if (hasChanges)
            {
                float applyBtnWidth = 140f;
                float gap = 8f;
                float listWidth = inRect.width - applyBtnWidth - gap;
                float panelHeight = 140f;

                Rect listOutRect = new Rect(0f, curY, listWidth, panelHeight);
                float itemWidth = listWidth - 20f;
                float rowHeight = 72f;
                float totalListHeight = _changes.Count * rowHeight;
                Rect listViewRect = new Rect(0f, 0f, itemWidth, Mathf.Max(panelHeight, totalListHeight));

                _changesScroll = GUI.BeginScrollView(listOutRect, _changesScroll, listViewRect);

                float itemY = 0f;
                for (int i = 0; i < _changes.Count; i++)
                {
                    var change = _changes[i];
                    bool isFound = !string.IsNullOrEmpty(change.Old) &&
                        (_buffer ?? string.Empty).IndexOf(change.Old, StringComparison.Ordinal) >= 0;

                    string reason = string.IsNullOrWhiteSpace(change.Reason) ? "(no reason)" : change.Reason;
                    if (!isFound)
                    {
                        reason = "(!) " + reason;
                    }

                    if (_accepted != null && i < _accepted.Length)
                    {
                        Rect checkRect = new Rect(0f, itemY, 24f, 20f);
                        _accepted[i] = GUI.Toggle(checkRect, _accepted[i], string.Empty);
                    }

                    Rect reasonRect = new Rect(28f, itemY, itemWidth - 28f, 20f);
                    Color oldReasonCol = GUI.color;
                    if (!isFound)
                    {
                        GUI.color = Color.yellow;
                    }
                    Widgets.Label(reasonRect, reason);
                    GUI.color = oldReasonCol;

                    string oldSnip = FormatSnippet(change.Old);
                    string newSnip = FormatSnippet(change.New);
                    string snippetText = $"- OLD: {oldSnip}\n+ NEW: {newSnip}";

                    Rect snipRect = new Rect(28f, itemY + 20f, itemWidth - 28f, 48f);
                    Text.Font = GameFont.Tiny;
                    Color oldSnipCol = GUI.color;
                    if (!isFound)
                    {
                        GUI.color = Color.yellow;
                    }
                    var snipStyle = new GUIStyle(GUI.skin.label) { wordWrap = true };
                    GUI.Label(snipRect, snippetText, snipStyle);
                    GUI.color = oldSnipCol;
                    Text.Font = GameFont.Small;

                    itemY += rowHeight;
                }

                GUI.EndScrollView();

                Rect applyBtnRect = new Rect(listWidth + gap, curY, applyBtnWidth, 30f);
                if (Widgets.ButtonText(applyBtnRect, "Apply accepted"))
                {
                    var acceptedList = new List<PromptChange>();
                    if (_accepted != null)
                    {
                        for (int i = 0; i < _changes.Count; i++)
                        {
                            if (i < _accepted.Length && _accepted[i])
                            {
                                acceptedList.Add(_changes[i]);
                            }
                        }
                    }

                    int n = acceptedList.Count;
                    var (newText, skipped) = PromptPatch.ApplyChanges(_buffer ?? string.Empty, acceptedList);
                    _buffer = newText;
                    _changes = null;
                    _accepted = null;

                    if (skipped.Count == 0)
                    {
                        _applyMessage = $"Accepted {n} change(s) applied. Press Save to persist.";
                        _successMessage = _applyMessage;
                        _errorMessage = null;
                    }
                    else
                    {
                        _applyMessage = $"Applied {n}, skipped {skipped.Count}: " + string.Join("; ", skipped);
                        _errorMessage = _applyMessage;
                        _successMessage = null;
                    }
                }

                curY += panelHeight + 6f;
            }

            float btnHeight = 30f;
            float saveBtnWidth = 100f;
            float resetBtnWidth = 150f;
            float copyBtnWidth = 130f;
            float btnGap = 10f;
            float btnX = 0f;

            Rect saveBtnRect = new Rect(btnX, curY, saveBtnWidth, btnHeight);
            if (Widgets.ButtonText(saveBtnRect, "Save"))
            {
                if (PromptOverrideStore.Set(_buffer, out string err))
                {
                    _errorMessage = null;
                    _successMessage = "Saved. Applies from the next message.";
                }
                else
                {
                    _errorMessage = err;
                    _successMessage = null;
                }
            }
            btnX += saveBtnWidth + btnGap;

            Rect resetBtnRect = new Rect(btnX, curY, resetBtnWidth, btnHeight);
            if (Widgets.ButtonText(resetBtnRect, "Reset to built-in"))
            {
                bool enableCheats = RimAssistant_Mod.Settings?.EnableCheats == true;
                if (PromptOverrideStore.Clear())
                {
                    _buffer = PromptSource.SelectPrompt(AgentLoop.BuildBuiltinSystemPrompt(), enableCheats, null) ?? string.Empty;
                    _errorMessage = null;
                    _successMessage = "Reset to built-in.";
                }
                else
                {
                    _errorMessage = "Reset failed: could not persist the cleared override.";
                    _successMessage = null;
                }
            }
            btnX += resetBtnWidth + btnGap;

            Rect copyBtnRect = new Rect(btnX, curY, copyBtnWidth, btnHeight);
            if (Widgets.ButtonText(copyBtnRect, "Copy built-in"))
            {
                bool enableCheats = RimAssistant_Mod.Settings?.EnableCheats == true;
                _buffer = PromptSource.SelectPrompt(AgentLoop.BuildBuiltinSystemPrompt(), enableCheats, null) ?? string.Empty;
                _errorMessage = null;
                _successMessage = null;
            }

            curY += btnHeight + 6f;

            if (showCheatWarning)
            {
                Color prevColor = GUI.color;
                GUI.color = Color.yellow;
                var warnStyle = new GUIStyle(GUI.skin.label) { wordWrap = true };
                Rect warnRect = new Rect(0f, curY, inRect.width, 22f);
                GUI.Label(warnRect, "Warning: prompt mentions CHEAT MODE IS ACTIVE but EnableCheats is off.", warnStyle);
                GUI.color = prevColor;
                curY += 24f;
            }

            if (!string.IsNullOrEmpty(_errorMessage))
            {
                Color prevColor = GUI.color;
                GUI.color = Color.red;
                var errStyle = new GUIStyle(GUI.skin.label) { wordWrap = true };
                Rect errRect = new Rect(0f, curY, inRect.width, 24f);
                GUI.Label(errRect, _errorMessage, errStyle);
                GUI.color = prevColor;
                curY += 26f;
            }
            else if (!string.IsNullOrEmpty(_successMessage))
            {
                Color prevColor = GUI.color;
                GUI.color = Color.green;
                var okStyle = new GUIStyle(GUI.skin.label) { wordWrap = true };
                Rect okRect = new Rect(0f, curY, inRect.width, 24f);
                GUI.Label(okRect, _successMessage, okStyle);
                GUI.color = prevColor;
                curY += 26f;
            }
        }

        private static string FormatSnippet(string s)
        {
            if (string.IsNullOrEmpty(s))
                return string.Empty;

            string oneline = s.Replace("\r\n", "\u21b5").Replace("\n", "\u21b5").Replace("\r", "\u21b5");
            return oneline.Length > 80 ? oneline.Substring(0, 80) + "…" : oneline;
        }
    }
}
