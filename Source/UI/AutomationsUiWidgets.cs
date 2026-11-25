using System;
using System.Collections.Generic;
using RimAssistant.Automations;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimAssistant.UI
{
    /// <summary>
    /// CMR-inspired RimWorld UI widgets for MainTabWindow_Automations:
    /// section cards, threshold progress bars, sliders, and scrollable Def checklists with icons & tooltips.
    /// </summary>
    internal static class AutomationsUiWidgets
    {
        private static readonly Color SectionBg = new Color(0.11f, 0.12f, 0.14f, 0.72f);
        private static readonly Color CardBg = new Color(0.14f, 0.16f, 0.19f, 0.85f);
        private static readonly Color CardSelectedBg = new Color(0.18f, 0.28f, 0.39f, 0.92f);
        private static readonly Color BarBg = new Color(0.08f, 0.08f, 0.09f, 0.9f);
        private static readonly Color BarFillMet = new Color(0.27f, 0.62f, 0.36f, 0.92f);
        private static readonly Color BarFillActive = new Color(0.24f, 0.56f, 0.76f, 0.92f);
        private static readonly Color BarFillPaused = new Color(0.45f, 0.45f, 0.45f, 0.75f);
        private static readonly Color BarExpected = new Color(0.24f, 0.56f, 0.76f, 0.35f);

        private static void DrawColoredBox(Rect rect, Color borderColor)
        {
            Color prev = GUI.color;
            GUI.color = borderColor;
            Widgets.DrawBox(rect, 1);
            GUI.color = prev;
        }

        public static void DrawHorizontalProgressBar(
            Rect rect,
            int current,
            int expectedAdditional,
            int target,
            bool active,
            string tooltip)
        {
            Widgets.DrawBoxSolid(rect, BarBg);
            DrawColoredBox(rect, new Color(0.32f, 0.35f, 0.4f, 0.8f));

            Rect inner = rect.ContractedBy(2f);
            if (inner.width > 2f && inner.height > 2f)
            {
                if (target > 0)
                {
                    ProgressBarMetrics m = AutomationsUiHelpers.ComputeProgressMetrics(
                        current, expectedAdditional, target, inner.width);

                    if (m.ExpectedSpan > m.FillSpan)
                    {
                        Rect expRect = new Rect(inner.x, inner.y, m.ExpectedSpan, inner.height);
                        Widgets.DrawBoxSolid(expRect, BarExpected);
                    }

                    if (m.FillSpan > 0f)
                    {
                        Color fillCol = !active
                            ? BarFillPaused
                            : (current >= target ? BarFillMet : BarFillActive);
                        Rect fillRect = new Rect(inner.x, inner.y, m.FillSpan, inner.height);
                        Widgets.DrawBoxSolid(fillRect, fillCol);
                    }

                    float markX = inner.x + m.MarkOffset;
                    Widgets.DrawBoxSolid(new Rect(markX, rect.y, 2f, rect.height), new Color(0.95f, 0.85f, 0.4f, 0.95f));
                }
                else
                {
                    Widgets.DrawBoxSolid(inner, active ? new Color(0.24f, 0.48f, 0.62f, 0.55f) : BarFillPaused);
                }
            }

            if (!string.IsNullOrEmpty(tooltip))
            {
                TooltipHandler.TipRegion(rect, tooltip);
            }
        }

        public static float BeginSectionHeader(float x, float y, float width, string title)
        {
            Text.Font = GameFont.Tiny;
            GUI.color = new Color(0.75f, 0.82f, 0.9f);
            Widgets.Label(new Rect(x + 4f, y, width - 8f, 18f), title.ToUpperInvariant());
            GUI.color = Color.white;
            Text.Font = GameFont.Small;
            return y + 18f;
        }

        public static void DrawSectionBox(Rect rect)
        {
            Widgets.DrawBoxSolid(rect, SectionBg);
            DrawColoredBox(rect, new Color(0.28f, 0.3f, 0.34f, 0.7f));
        }

        public static void DrawRuleCardBackground(Rect rect, bool selected)
        {
            Widgets.DrawBoxSolid(rect, selected ? CardSelectedBg : CardBg);
            Widgets.DrawHighlightIfMouseover(rect);
            DrawColoredBox(rect, selected ? new Color(0.45f, 0.72f, 0.95f, 0.9f) : new Color(0.26f, 0.28f, 0.32f, 0.75f));
        }

        public static bool DrawCompactToggleButton(Rect rect, string label, bool selected, string tooltip = null)
        {
            Color prevBg = GUI.backgroundColor;
            Color prevCol = GUI.color;
            if (selected)
            {
                GUI.backgroundColor = new Color(0.32f, 0.62f, 0.86f);
                GUI.color = new Color(0.85f, 0.96f, 1f);
            }

            Text.Font = GameFont.Tiny;
            bool clicked = Widgets.ButtonText(rect, label);
            Text.Font = GameFont.Small;

            GUI.backgroundColor = prevBg;
            GUI.color = prevCol;

            if (!string.IsNullOrEmpty(tooltip))
            {
                TooltipHandler.TipRegion(rect, tooltip);
            }
            return clicked;
        }

        public static float DrawCheckboxRow(float x, float y, float width, string label, ref bool value, string tooltip = null)
        {
            Rect row = new Rect(x, y, width, 24f);
            Widgets.DrawHighlightIfMouseover(row);
            Widgets.CheckboxLabeled(row, label, ref value);
            if (!string.IsNullOrEmpty(tooltip))
            {
                TooltipHandler.TipRegion(row, tooltip);
            }
            return y + 25f;
        }

        public static float DrawDefChecklistRow(
            float x,
            float y,
            float width,
            ThingDef def,
            bool allowed,
            string extraTooltip,
            Action<bool> onToggle,
            bool showAggressiveIcon = false,
            float aggressiveChance = 0f,
            bool showVeneratedIcon = false)
        {
            const float rowH = 26f;
            Rect row = new Rect(x, y, width, rowH);
            Widgets.DrawHighlightIfMouseover(row);

            float curX = x + 2f;

            // InfoCard button (standard RimWorld API)
            Rect infoRect = new Rect(curX, y + 3f, 20f, 20f);
            Widgets.InfoCardButton(infoRect, def);
            curX += 24f;

            // ThingDef icon
            Rect iconRect = new Rect(curX, y + 2f, 22f, 22f);
            Widgets.DefIcon(iconRect, def);
            curX += 26f;

            // Checkbox on right
            float rightReserve = 28f;
            if (showAggressiveIcon) rightReserve += 22f;
            if (showVeneratedIcon) rightReserve += 22f;

            Rect labelRect = new Rect(curX, y + 3f, Mathf.Max(40f, width - (curX - x) - rightReserve), 22f);
            GUI.color = allowed ? Color.white : new Color(0.6f, 0.6f, 0.6f);
            Widgets.Label(labelRect, def.LabelCap);
            GUI.color = Color.white;

            float iconX = row.xMax - 26f;
            bool checkVal = allowed;
            Widgets.Checkbox(new Vector2(iconX, y + 3f), ref checkVal, 20f);
            if (checkVal != allowed)
            {
                onToggle(checkVal);
            }

            if (showAggressiveIcon)
            {
                iconX -= 22f;
                Rect warnRect = new Rect(iconX, y + 5f, 16f, 16f);
                Color prev = GUI.color;
                GUI.color = !allowed ? Color.gray : (aggressiveChance > 0.25f ? new Color(0.95f, 0.35f, 0.35f) : new Color(0.95f, 0.65f, 0.2f));
                Widgets.Label(warnRect, "!");
                GUI.color = prev;
                TooltipHandler.TipRegion(warnRect, $"Counterattack chance: {aggressiveChance:P0}");
            }

            if (showVeneratedIcon)
            {
                iconX -= 22f;
                Rect venRect = new Rect(iconX, y + 5f, 16f, 16f);
                Color prev = GUI.color;
                GUI.color = allowed ? new Color(0.95f, 0.75f, 0.25f) : Color.gray;
                Widgets.Label(venRect, "★");
                GUI.color = prev;
                TooltipHandler.TipRegion(venRect, "Venerated animal (Ideology)");
            }

            if (Widgets.ButtonInvisible(new Rect(curX, y, Mathf.Max(20f, width - (curX - x) - 28f), rowH)))
            {
                onToggle(!allowed);
            }

            if (!string.IsNullOrEmpty(extraTooltip))
            {
                TooltipHandler.TipRegion(row, extraTooltip);
            }

            return y + rowH;
        }
    }
}
