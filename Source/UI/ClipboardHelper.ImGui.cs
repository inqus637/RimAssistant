using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using Verse;

namespace RimAssistant.UI
{
    public static partial class ClipboardHelper
    {
        private static int _lastHandledFrame = -1;
        private static ClipboardShortcut _lastHandledAction = ClipboardShortcut.None;
        private static volatile Task _lastWriteTask;

        private static readonly bool IsWaylandSession =
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"))
            || string.Equals(Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"), "wayland", StringComparison.OrdinalIgnoreCase);

        private static readonly string WlCopyPath = FindExecutable("/usr/bin/wl-copy", "/usr/local/bin/wl-copy");
        private static readonly string WlPastePath = FindExecutable("/usr/bin/wl-paste", "/usr/local/bin/wl-paste");
        private static readonly string XclipPath = FindExecutable("/usr/bin/xclip", "/usr/local/bin/xclip");
        private static readonly string XselPath = FindExecutable("/usr/bin/xsel", "/usr/local/bin/xsel");

        /// <summary>
        /// Reads text from the system clipboard, using wl-paste on Wayland / xclip / xsel on Linux
        /// when available and falling back to Unity's GUIUtility.systemCopyBuffer.
        /// </summary>
        public static string ReadClipboardText()
        {
            Task pendingWrite = _lastWriteTask;
            if (pendingWrite != null && !pendingWrite.IsCompleted)
            {
                try { pendingWrite.Wait(150); } catch { }
            }

            if (IsWaylandSession && WlPastePath != null)
            {
                if (TryRunProcessRead(WlPastePath, "--no-newline --type text/plain;charset=utf-8", 250, out string utf8))
                    return utf8;
                if (TryRunProcessRead(WlPastePath, "--no-newline --type text/plain", 250, out string plain))
                    return plain;
            }

            string unityClip = GUIUtility.systemCopyBuffer;
            if (!string.IsNullOrEmpty(unityClip))
                return unityClip;

            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
            {
                if (XclipPath != null && TryRunProcessRead(XclipPath, "-o -selection clipboard", 250, out string xclipOut))
                    return xclipOut;
                if (XselPath != null && TryRunProcessRead(XselPath, "-ob", 250, out string xselOut))
                    return xselOut;
            }

            return unityClip ?? string.Empty;
        }

        /// <summary>
        /// Writes text to Unity's systemCopyBuffer and mirrors it to Wayland (wl-copy) or X11 (xclip/xsel).
        /// </summary>
        public static void WriteClipboardText(string value)
        {
            string normalized = value ?? string.Empty;
            GUIUtility.systemCopyBuffer = normalized;

            if (IsWaylandSession && WlCopyPath != null)
            {
                WriteExternalClipboardAsync(WlCopyPath, normalized.Length == 0 ? "--clear" : string.Empty, normalized);
                return;
            }

            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
            {
                if (XclipPath != null)
                {
                    WriteExternalClipboardAsync(XclipPath, "-selection clipboard", normalized);
                }
                else if (XselPath != null)
                {
                    WriteExternalClipboardAsync(XselPath, "-ib", normalized);
                }
            }
        }

        /// <summary>
        /// Intercepts Ctrl+C/V/X/A, Shift+Insert, and IMGUI ValidateCommand/ExecuteCommand events
        /// for the currently focused IMGUI text field.
        /// Must be called immediately before drawing the corresponding text control.
        /// </summary>
        public static bool HandleClipboardEvent(ref string text)
        {
            return HandleClipboardEvent(ref text, null);
        }

        /// <summary>
        /// Intercepts clipboard/select-all events for a text field. When <paramref name="expectedControlName"/>
        /// is non-empty and matches GUI.GetNameOfFocusedControl(), allows editing even if TextEditor text lagged.
        /// </summary>
        public static bool HandleClipboardEvent(ref string text, string expectedControlName)
        {
            Event e = Event.current;
            if (e == null)
                return false;

            ClipboardShortcut shortcut = ClipboardShortcut.None;
            bool isExecuteCommand = false;
            bool isValidateCommand = false;

            if (e.type == EventType.ValidateCommand || e.type == EventType.ExecuteCommand)
            {
                shortcut = MapCommandName(e.commandName);
                if (shortcut == ClipboardShortcut.None)
                    return false;
                isValidateCommand = e.type == EventType.ValidateCommand;
                isExecuteCommand = e.type == EventType.ExecuteCommand;
            }
            else if (e.type == EventType.KeyDown)
            {
                // Linux: Unity does not reliably set EventModifiers.Control on KeyDown events
                // (Verse.UnityGUIBugsFixer patches the same class of bug for Shift). Detect the
                // held key ourselves and patch the modifier IN PLACE, so Unity's native
                // TextEditor.HandleKeyEvent also works for any focused field when we decline.
                bool ctrl = (e.modifiers & (EventModifiers.Control | EventModifiers.Command)) != 0
                    || e.control || e.command
                    || Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
                bool shift = (e.modifiers & EventModifiers.Shift) != 0
                    || e.shift
                    || Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

                if (RimAssistant_Mod.Settings?.EnableDevTools == true
                    && (e.keyCode == KeyCode.C || e.keyCode == KeyCode.V || e.keyCode == KeyCode.X || e.keyCode == KeyCode.A
                        || e.character == 'c' || e.character == 'v' || e.character == 'x'
                        || e.character == '\u0441' || e.character == '\u043c' || e.character == '\u0447'
                        || e.character == '\u0003' || e.character == '\u0016' || e.character == '\u0018'))
                {
                    Log.Message($"[RimAssistant clipboard] key keyCode={e.keyCode} char={(int)e.character} " +
                                $"mods={e.modifiers} ctrlDetected={ctrl} kbControl={GUIUtility.keyboardControl}");
                }

                shortcut = ResolveShortcut(ctrl, shift, e.keyCode.ToString(), e.character);
                if (shortcut == ClipboardShortcut.None)
                    return false;

                // X11/Wayland may emit a secondary KeyCode.None character KeyDown in the same frame after we already acted.
                if (e.keyCode == KeyCode.None
                    && Time.frameCount == _lastHandledFrame
                    && shortcut == _lastHandledAction)
                {
                    e.Use();
                    return true;
                }

                if (ctrl && (e.modifiers & EventModifiers.Control) == 0)
                    e.modifiers |= EventModifiers.Control;
            }
            else
            {
                return false;
            }

            if (!TryResolveFocusedEditor(text, expectedControlName, out TextEditor ed))
                return false;

            if (isValidateCommand)
            {
                e.Use();
                return true;
            }

            string edRaw = ed.text ?? string.Empty;
            string textNorm = NormalizeLineEndings(text);
            string cur = edRaw.Length > 0 ? edRaw : textNorm;

            int s0 = Math.Min(ed.cursorIndex, ed.selectIndex);
            int s1 = Math.Max(ed.cursorIndex, ed.selectIndex);
            s0 = Math.Max(0, Math.Min(s0, cur.Length));
            s1 = Math.Max(0, Math.Min(s1, cur.Length));

            if (shortcut == ClipboardShortcut.SelectAll)
            {
                ed.text = cur;
                ed.cursorIndex = cur.Length;
                ed.selectIndex = 0;
                e.Use();
                RecordHandled(shortcut);
                DebugLog($"select_all applied ({cur.Length} chars)");
                return true;
            }

            string t;
            int caret;

            if (shortcut == ClipboardShortcut.Paste)
            {
                string clip = ReadClipboardText();
                if (string.IsNullOrEmpty(clip))
                {
                    // Even on empty clipboard, consume KeyDown so 'v' or its Cyrillic-layout equivalent doesn't get typed if Ctrl was held.
                    if (!isExecuteCommand)
                        e.Use();
                    DebugLog("paste skipped: clipboard empty");
                    return false;
                }

                (t, caret) = ApplyPaste(cur, s0, s1, clip);
            }
            else if (shortcut == ClipboardShortcut.Copy)
            {
                string copied;
                (copied, t, caret) = ApplyCopyCut(cur, s0, s1, false);
                WriteClipboardText(copied);
            }
            else
            {
                string copied;
                (copied, t, caret) = ApplyCopyCut(cur, s0, s1, true);
                if (!string.IsNullOrEmpty(copied))
                {
                    WriteClipboardText(copied);
                }
            }

            ed.text = t;
            ed.cursorIndex = caret;
            ed.selectIndex = caret;
            text = NormalizeLineEndings(t);
            e.Use();
            RecordHandled(shortcut);
            DebugLog($"{shortcut} applied ({t.Length} chars)");
            return true;
        }

        private static bool TryResolveFocusedEditor(string text, string expectedControlName, out TextEditor ed)
        {
            ed = null;
            int kc = GUIUtility.keyboardControl;
            bool namedFocus = !string.IsNullOrEmpty(expectedControlName)
                && string.Equals(GUI.GetNameOfFocusedControl(), expectedControlName, StringComparison.Ordinal);

            if (kc == 0 && !namedFocus)
            {
                DebugLog("no focused control (keyboardControl=0)");
                return false;
            }

            ed = kc != 0 ? GUIUtility.GetStateObject(typeof(TextEditor), kc) as TextEditor : null;
            if (ed == null)
            {
                DebugLog("no TextEditor for control " + kc);
                return false;
            }

            if (namedFocus)
                return true;

            string textNorm = NormalizeLineEndings(text);
            string edNorm = NormalizeLineEndings(ed.text);
            if (edNorm.Length > 0 && !string.Equals(edNorm, textNorm, StringComparison.Ordinal))
            {
                DebugLog($"guard mismatch: editor {edNorm.Length} chars vs field {textNorm.Length} chars");
                return false;
            }

            return true;
        }

        private static ClipboardShortcut MapCommandName(string commandName)
        {
            if (string.Equals(commandName, "Paste", StringComparison.OrdinalIgnoreCase))
                return ClipboardShortcut.Paste;
            if (string.Equals(commandName, "Copy", StringComparison.OrdinalIgnoreCase))
                return ClipboardShortcut.Copy;
            if (string.Equals(commandName, "Cut", StringComparison.OrdinalIgnoreCase))
                return ClipboardShortcut.Cut;
            if (string.Equals(commandName, "SelectAll", StringComparison.OrdinalIgnoreCase))
                return ClipboardShortcut.SelectAll;
            return ClipboardShortcut.None;
        }

        private static void RecordHandled(ClipboardShortcut shortcut)
        {
            _lastHandledFrame = Time.frameCount;
            _lastHandledAction = shortcut;
        }

        private static string FindExecutable(params string[] candidates)
        {
            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i]))
                    return candidates[i];
            }
            return null;
        }

        private static bool TryRunProcessRead(string exePath, string args, int timeoutMs, out string stdout)
        {
            stdout = null;
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = args ?? string.Empty,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    CreateNoWindow = true
                };

                using var proc = Process.Start(psi);
                if (proc == null)
                    return false;

                string output = proc.StandardOutput.ReadToEnd();
                if (!proc.WaitForExit(timeoutMs))
                {
                    try { proc.Kill(); } catch { }
                    return false;
                }

                if (proc.ExitCode != 0)
                    return false;

                stdout = output;
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Pastes clipboard text into <paramref name="text"/> at the focused editor's caret (or appends if unfocused).
        /// Used by explicit UI Paste buttons.
        /// </summary>
        public static bool PasteIntoBuffer(ref string text, string expectedControlName = null)
        {
            string clip = ReadClipboardText();
            if (string.IsNullOrEmpty(clip))
                return false;

            if (TryResolveFocusedEditor(text, expectedControlName, out TextEditor ed))
            {
                string cur = !string.IsNullOrEmpty(ed.text) ? ed.text : NormalizeLineEndings(text);
                int s0 = Math.Max(0, Math.Min(Math.Min(ed.cursorIndex, ed.selectIndex), cur.Length));
                int s1 = Math.Max(0, Math.Min(Math.Max(ed.cursorIndex, ed.selectIndex), cur.Length));
                (string updated, int caret) = ApplyPaste(cur, s0, s1, clip);
                ed.text = updated;
                ed.cursorIndex = caret;
                ed.selectIndex = caret;
                text = NormalizeLineEndings(updated);
                return true;
            }

            string existing = NormalizeLineEndings(text);
            (string appended, _) = ApplyPaste(existing, existing.Length, existing.Length, clip);
            text = NormalizeLineEndings(appended);
            return true;
        }

        private static void WriteExternalClipboardAsync(string exePath, string args, string content)
        {
            _lastWriteTask = Task.Run(() =>
            {
                try
                {
                    bool sendStdin = string.IsNullOrEmpty(args) || !args.Contains("--clear");
                    var psi = new ProcessStartInfo
                    {
                        FileName = exePath,
                        Arguments = args ?? string.Empty,
                        UseShellExecute = false,
                        RedirectStandardInput = sendStdin,
                        RedirectStandardOutput = false,
                        RedirectStandardError = false,
                        CreateNoWindow = true
                    };

                    using var proc = Process.Start(psi);
                    if (proc == null)
                        return;

                    if (sendStdin)
                    {
                        byte[] utf8 = Encoding.UTF8.GetBytes(content ?? string.Empty);
                        proc.StandardInput.BaseStream.Write(utf8, 0, utf8.Length);
                        proc.StandardInput.BaseStream.Flush();
                        proc.StandardInput.Close();
                    }

                    proc.WaitForExit(400);
                }
                catch
                {
                    // GUIUtility.systemCopyBuffer already holds the copied string.
                }
            });
        }

        private static void DebugLog(string msg)
        {
            if (RimAssistant_Mod.Settings?.EnableDevTools == true)
            {
                Log.Message("[RimAssistant clipboard] " + msg);
            }
        }
    }
}
