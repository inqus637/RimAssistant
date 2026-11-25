using System;
using System.Collections.Generic;
using RimAssistant.Automations;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimAssistant.UI
{
    /// <summary>
    /// CMR-inspired Colony Automations tab window.
    /// Organizes automations into domain tabs (Overview, Hunting, Forestry, Foraging, Mining &amp; Resources, All Rules),
    /// with scrollable rule lists, progress bars, section cards, and Def checklists with icons.
    /// </summary>
    public class MainTabWindow_Automations : RimWorld.MainTabWindow
    {
        private AutomationsTabKind _currentTab = AutomationsTabKind.Overview;
        private int _selectedId = -1;
        private string _searchQuery = string.Empty;
        private string _lastSearchQuery;
        private string _lastSearchSelector;
        private List<ThingDef> _cachedSearchResults = new List<ThingDef>();

        private string _defFilterQuery = string.Empty;
        private bool _lockChecklistToMap = true;
        private bool _showTemplatePicker;
        private AutomationPreviewResult _lastPreview;
        private string _validationError;

        // Scroll positions
        private Vector2 _overviewScroll;
        private Vector2 _logScroll;
        private Vector2 _ruleListScroll;
        private Vector2 _optionsScroll;
        private Vector2 _checklistScroll;
        private Vector2 _previewScroll;

        // Cached dynamic heights for scrollable panels
        private float _optionsContentHeight = 680f;
        private float _checklistContentHeight = 400f;
        private float _overviewContentHeight = 420f;

        // Numeric field buffers for selected rule
        private int _bufferOwnerId = -1;
        private string _targetCountBuf = string.Empty;
        private string _intervalTicksBuf = string.Empty;
        private string _limitPerPassBuf = string.Empty;
        private string _radiusCellsBuf = string.Empty;

        // Cached candidate defs for right-hand checklist
        private AutomationsTabKind _checklistCacheTab;
        private string _checklistCacheSelector;
        private int _checklistCacheTile = -1;
        private bool _checklistCacheLocked;
        private int _checklistCacheTick = -1;
        private readonly List<ThingDef> _cachedChecklistDefs = new List<ThingDef>();

        private static readonly string[] PopularDefNames = new[] { "WoodLog", "MealSimple", "RawPotatoes", "RawCorn", "RawRice", "Steel" };

        public override void DoWindowContents(Rect inRect)
        {
            var comp = AutomationsComponent.Get();
            if (comp == null)
            {
                Text.Font = GameFont.Small;
                GUI.color = Color.white;
                Widgets.Label(inRect, "Open a colony to manage automations.");
                return;
            }

            float curY = 0f;

            // --- 1. Top bar: Master switch, category tabs, and designation summary ---
            curY = DrawTopBar(inRect, comp, curY);

            // --- 2. Pending AI drafts banner ---
            curY = DrawDraftBanners(inRect, comp, curY);

            // --- 3. Tab Content ---
            Rect contentRect = new Rect(0f, curY + 4f, inRect.width, Mathf.Max(120f, inRect.height - curY - 4f));
            if (_currentTab == AutomationsTabKind.Overview)
            {
                DrawOverviewTab(contentRect, comp);
            }
            else
            {
                DrawDomainTab(contentRect, comp, _currentTab);
            }

            Text.Anchor = TextAnchor.UpperLeft;
            Text.Font = GameFont.Small;
            GUI.color = Color.white;
        }

        private float DrawTopBar(Rect inRect, AutomationsComponent comp, float curY)
        {
            // Master switch (must precede + rule buttons)
            Rect masterRect = new Rect(0f, curY + 2f, 140f, 24f);
            Widgets.CheckboxLabeled(masterRect, "Automations", ref comp.colonyEnabled);

            // Category tabs (CMR-style top tab strip)
            float tabsX = 150f;
            float rightReserve = 165f;
            float availTabsW = Mathf.Max(300f, inRect.width - tabsX - rightReserve);

            var tabs = new (AutomationsTabKind Kind, string Label)[]
            {
                (AutomationsTabKind.Overview, "Overview"),
                (AutomationsTabKind.Hunting, "Hunting"),
                (AutomationsTabKind.Forestry, "Forestry"),
                (AutomationsTabKind.Foraging, "Foraging"),
                (AutomationsTabKind.Mining, "Mining"),
                (AutomationsTabKind.AllRules, "All Rules")
            };

            float tabGap = 4f;
            float tabW = Mathf.Min(115f, (availTabsW - (tabs.Length - 1) * tabGap) / tabs.Length);
            for (int i = 0; i < tabs.Length; i++)
            {
                Rect tabRect = new Rect(tabsX + i * (tabW + tabGap), curY, tabW, 28f);
                bool active = _currentTab == tabs[i].Kind;
                if (AutomationsUiWidgets.DrawCompactToggleButton(tabRect, tabs[i].Label, active))
                {
                    if (_currentTab != tabs[i].Kind)
                    {
                        _currentTab = tabs[i].Kind;
                        _showTemplatePicker = false;
                        _lastPreview = null;
                        EnsureSelectionForTab(comp, _currentTab);
                    }
                }
            }

            // Right badge: owned designations count
            Rect designatedRect = new Rect(inRect.width - 155f, curY + 4f, 155f, 22f);
            Text.Anchor = TextAnchor.MiddleRight;
            GUI.color = new Color(0.75f, 0.82f, 0.9f);
            Widgets.Label(designatedRect, $"Designated: {comp.OwnedDesignationCount()}");
            GUI.color = Color.white;
            Text.Anchor = TextAnchor.UpperLeft;

            curY += 32f;
            Widgets.DrawLineHorizontal(0f, curY, inRect.width);
            return curY + 4f;
        }

        private float DrawDraftBanners(Rect inRect, AutomationsComponent comp, float curY)
        {
            if (comp.pending != null)
            {
                Rect bannerRect = new Rect(0f, curY, inRect.width, 32f);
                Widgets.DrawBoxSolid(bannerRect, new Color(0.35f, 0.3f, 0.05f, 0.65f));
                Widgets.DrawBox(bannerRect, 1);

                string targetName = GetThingDefDisplayLabel(comp.pending.trigger?.thingDefName);
                string pendingText = $"Agent draft: {comp.pending.name ?? comp.pending.source?.selectorType} · target {targetName} · stock {comp.pending.trigger?.count ?? 0}";
                Rect pLabelRect = new Rect(bannerRect.x + 8f, bannerRect.y + 4f, bannerRect.width - 200f, 24f);
                Color prevC = GUI.color;
                GUI.color = Color.yellow;
                Widgets.Label(pLabelRect, pendingText);
                GUI.color = prevC;

                Rect acceptRect = new Rect(bannerRect.width - 180f, bannerRect.y + 3f, 80f, 26f);
                if (Widgets.ButtonText(acceptRect, "Accept"))
                {
                    PipelineRule approved = comp.ApprovePending();
                    if (approved != null)
                    {
                        _currentTab = AutomationsUiHelpers.TabForSelector(approved.source?.selectorType);
                        _selectedId = approved.id;
                        _lastPreview = null;
                    }
                }

                Rect declineRect = new Rect(bannerRect.width - 90f, bannerRect.y + 3f, 80f, 26f);
                if (Widgets.ButtonText(declineRect, "Decline"))
                {
                    comp.RejectPending();
                }

                curY += 35f;
            }

            if (comp.pendingGoal != null)
            {
                Rect bannerRect = new Rect(0f, curY, inRect.width, 32f);
                Widgets.DrawBoxSolid(bannerRect, new Color(0.35f, 0.3f, 0.05f, 0.65f));
                Widgets.DrawBox(bannerRect, 1);

                string pendingGoalText = $"Agent draft: goal {comp.pendingGoal.resource} ≥ {comp.pendingGoal.target}";
                Rect pLabelRect = new Rect(bannerRect.x + 8f, bannerRect.y + 4f, bannerRect.width - 200f, 24f);
                Color prevC = GUI.color;
                GUI.color = Color.yellow;
                Widgets.Label(pLabelRect, pendingGoalText);
                GUI.color = prevC;

                Rect acceptRect = new Rect(bannerRect.width - 180f, bannerRect.y + 3f, 80f, 26f);
                if (Widgets.ButtonText(acceptRect, "Accept"))
                {
                    comp.ApprovePendingGoal();
                }

                Rect declineRect = new Rect(bannerRect.width - 90f, bannerRect.y + 3f, 80f, 26f);
                if (Widgets.ButtonText(declineRect, "Decline"))
                {
                    comp.RejectPendingGoal();
                }

                curY += 35f;
            }

            return curY;
        }

        // =========================================================================================
        // OVERVIEW TAB (Colony Goals + Active Rules Summary + Decision Log)
        // =========================================================================================

        private void DrawOverviewTab(Rect rect, AutomationsComponent comp)
        {
            float leftW = Mathf.Floor(rect.width * 0.56f);
            float rightX = leftW + 10f;
            float rightW = rect.width - rightX;

            Rect leftPanel = new Rect(rect.x, rect.y, leftW, rect.height);
            Rect rightPanel = new Rect(rect.x + rightX, rect.y, rightW, rect.height);

            Widgets.DrawMenuSection(leftPanel);
            Widgets.DrawMenuSection(rightPanel);

            // Left: Goals + Active Rules Summary (Scrollable)
            Rect outLeft = leftPanel.ContractedBy(8f);
            Rect viewLeft = new Rect(0f, 0f, outLeft.width - 16f, Mathf.Max(outLeft.height, _overviewContentHeight));
            Widgets.BeginScrollView(outLeft, ref _overviewScroll, viewLeft);

            float y = 0f;
            y = AutomationsUiWidgets.BeginSectionHeader(0f, y, viewLeft.width, "Colony summary and quick start");
            y = DrawColonyStockBanner(comp, viewLeft.width, y);

            y += 10f;
            y = AutomationsUiWidgets.BeginSectionHeader(0f, y, viewLeft.width, "Custom automation rules");
            y = DrawActiveRulesOverview(comp, viewLeft.width, y);

            _overviewContentHeight = y + 8f;
            Widgets.EndScrollView();

            // Right: Decision Log (Scrollable)
            Rect outRight = rightPanel.ContractedBy(8f);
            float ry = 0f;
            ry = AutomationsUiWidgets.BeginSectionHeader(outRight.x, outRight.y, outRight.width, "Decision log");

            List<string> logs = comp.decisionLog;
            int logCount = logs != null ? logs.Count : 0;
            Rect logArea = new Rect(outRight.x, ry + 2f, outRight.width, outRight.yMax - ry - 4f);

            if (logCount == 0)
            {
                GUI.color = Color.gray;
                Widgets.Label(logArea, "Empty for now");
                GUI.color = Color.white;
            }
            else
            {
                int showCount = Mathf.Min(40, logCount);
                float rowH = 24f;
                Rect logView = new Rect(0f, 0f, logArea.width - 16f, Mathf.Max(logArea.height, showCount * (rowH + 2f)));
                Widgets.BeginScrollView(logArea, ref _logScroll, logView);

                Text.Font = GameFont.Tiny;
                for (int i = 0; i < showCount; i++)
                {
                    string logText = logs[logCount - 1 - i];
                    Rect logCardRect = new Rect(0f, i * (rowH + 2f), logView.width, rowH);
                    Widgets.DrawBoxSolid(logCardRect, new Color(0.14f, 0.15f, 0.17f, 0.7f));
                    Widgets.DrawHighlightIfMouseover(logCardRect);
                    GUI.color = new Color(0.86f, 0.88f, 0.9f);
                    Widgets.Label(logCardRect.ContractedBy(4f, 2f), logText);
                    GUI.color = Color.white;

                    if (Widgets.ButtonInvisible(logCardRect))
                    {
                        SelectRuleFromLog(logText, comp);
                    }
                }
                Text.Font = GameFont.Small;
                Widgets.EndScrollView();
            }
        }

        private float DrawColonyStockBanner(AutomationsComponent comp, float width, float y)
        {
            Map currentMap = Find.CurrentMap;
            int woodStock = comp.GetWoodStock(currentMap);
            int foodStock = comp.GetFoodStock(currentMap);
            int foodCarcasses = comp.GetWildCorpseCount(currentMap);

            Rect card = new Rect(0f, y, width, 62f);
            AutomationsUiWidgets.DrawSectionBox(card);

            Widgets.Label(new Rect(10f, y + 6f, width - 20f, 22f),
                $"Map stock: Wood {woodStock} · Food {foodStock} · Fresh carcasses {foodCarcasses}");

            float bw = (width - 28f) / 4f;
            float by = y + 32f;
            if (Widgets.ButtonText(new Rect(8f, by, bw, 24f), "+ Hunting"))
            {
                _currentTab = AutomationsTabKind.Hunting;
                AddPresetRule(comp, AutomationsTabKind.Hunting, null);
            }
            if (Widgets.ButtonText(new Rect(8f + (bw + 4f), by, bw, 24f), "+ Forestry"))
            {
                _currentTab = AutomationsTabKind.Forestry;
                AddPresetRule(comp, AutomationsTabKind.Forestry, null);
            }
            if (Widgets.ButtonText(new Rect(8f + 2 * (bw + 4f), by, bw, 24f), "+ Foraging"))
            {
                _currentTab = AutomationsTabKind.Foraging;
                AddPresetRule(comp, AutomationsTabKind.Foraging, null);
            }
            if (Widgets.ButtonText(new Rect(8f + 3 * (bw + 4f), by, bw, 24f), "+ Mining"))
            {
                _currentTab = AutomationsTabKind.Mining;
                AddPresetRule(comp, AutomationsTabKind.Mining, null);
            }

            return y + 66f;
        }

        private float DrawActiveRulesOverview(AutomationsComponent comp, float width, float y)
        {
            Map map = Find.CurrentMap;
            List<PipelineRule> rules = comp.rules ?? new List<PipelineRule>();
            if (rules.Count == 0)
            {
                GUI.color = Color.gray;
                Widgets.Label(new Rect(0f, y, width, 22f), "No rules yet. Open the Hunting, Forestry, Foraging or Mining tab to create one.");
                GUI.color = Color.white;
                return y + 26f;
            }

            for (int i = 0; i < rules.Count; i++)
            {
                PipelineRule r = rules[i];
                if (r == null) continue;

                Rect card = new Rect(0f, y, width, 44f);
                AutomationsUiWidgets.DrawRuleCardBackground(card, _selectedId == r.id);

                int stock = comp.GetRuleDisplayStock(r, map);
                int target = r.trigger?.mode == PipelineTriggerMode.Always ? 0 : (r.trigger?.count ?? 0);

                Text.Font = GameFont.Small;
                string title = !string.IsNullOrWhiteSpace(r.name) ? r.name : r.source?.selectorType ?? $"Rule #{r.id}";
                Widgets.Label(new Rect(card.x + 8f, card.y + 4f, width * 0.48f, 20f), title);

                Text.Font = GameFont.Tiny;
                GUI.color = r.enabled ? new Color(0.65f, 0.85f, 0.7f) : Color.gray;
                string stateStr = r.enabled ? (string.IsNullOrEmpty(r.lastPassSummary) ? "idle" : r.lastPassSummary) : "paused";
                Widgets.Label(new Rect(card.x + 8f, card.y + 23f, width * 0.52f, 16f), stateStr);
                GUI.color = Color.white;

                AutomationsUiWidgets.DrawHorizontalProgressBar(
                    new Rect(card.x + width * 0.56f, card.y + 14f, width * 0.42f - 8f, 14f),
                    stock,
                    0,
                    target,
                    r.enabled,
                    target > 0 ? $"{stock} / {target}" : "No threshold (always)");
                Text.Font = GameFont.Small;

                if (Widgets.ButtonInvisible(card))
                {
                    _currentTab = AutomationsUiHelpers.TabForSelector(r.source?.selectorType);
                    _selectedId = r.id;
                    _lastPreview = null;
                }

                y += 48f;
            }

            return y;
        }

        // =========================================================================================
        // DOMAIN TABS (Hunting / Forestry / Foraging / Mining / All Rules — CMR 2-Pane Layout)
        // =========================================================================================

        private void DrawDomainTab(Rect rect, AutomationsComponent comp, AutomationsTabKind tab)
        {
            const float leftWidth = 270f;
            const float gap = 8f;

            Rect leftCol = new Rect(rect.x, rect.y, leftWidth, rect.height);
            Rect mainArea = new Rect(leftCol.xMax + gap, rect.y, Mathf.Max(200f, rect.width - leftWidth - gap), rect.height);

            // 1. Left column: "+ Rule" button(s) + scrollable job cards
            DrawRuleListColumn(leftCol, comp, tab);

            // 2. Right area: MenuSection containing Options (56%) + Target Checklist / Preview (44%)
            Widgets.DrawMenuSection(mainArea);
            Rect innerMain = mainArea.ContractedBy(8f);

            PipelineRule selected = ResolveSelectedRule(comp, tab);
            if (selected == null)
            {
                GUI.color = Color.gray;
                Widgets.Label(innerMain, "Select a rule on the left or press \"+ Rule\" to create a new one.");
                GUI.color = Color.white;
                return;
            }

            SyncNumericBuffersIfNeeded(selected);

            bool showChecklist = tab != AutomationsTabKind.AllRules
                && !string.Equals(selected.source?.selectorType, "zoneEmptyCells", StringComparison.OrdinalIgnoreCase);

            float optionsW = showChecklist ? Mathf.Floor(innerMain.width * 0.56f) : Mathf.Floor(innerMain.width * 0.62f);
            float rightColX = innerMain.x + optionsW + 10f;
            float rightColW = innerMain.xMax - rightColX;

            Rect optionsRect = new Rect(innerMain.x, innerMain.y, optionsW, innerMain.height);
            Rect rightColRect = new Rect(rightColX, innerMain.y, rightColW, innerMain.height);

            DrawOptionsColumn(optionsRect, comp, selected, tab);

            if (showChecklist)
            {
                DrawChecklistColumn(rightColRect, selected, tab);
            }
            else
            {
                DrawPreviewPane(rightColRect);
            }
        }

        private void DrawRuleListColumn(Rect leftCol, AutomationsComponent comp, AutomationsTabKind tab)
        {
            float topY = leftCol.y;

            // Creation buttons at top of left column
            if (tab == AutomationsTabKind.Forestry)
            {
                if (Widgets.ButtonText(new Rect(leftCol.x, topY, 132f, 28f), "+ Woodcut"))
                {
                    AddPresetRule(comp, tab, null);
                }
                if (Widgets.ButtonText(new Rect(leftCol.x + 136f, topY, 134f, 28f), "+ Clear"))
                {
                    AddPresetRule(comp, tab, "clear");
                }
                topY += 32f;
            }
            else if (tab == AutomationsTabKind.Mining)
            {
                if (Widgets.ButtonText(new Rect(leftCol.x, topY, 88f, 28f), "+ Ore"))
                {
                    AddPresetRule(comp, tab, null);
                }
                if (Widgets.ButtonText(new Rect(leftCol.x + 91f, topY, 88f, 28f), "+ Chunks"))
                {
                    AddPresetRule(comp, tab, "chunks");
                }
                if (Widgets.ButtonText(new Rect(leftCol.x + 182f, topY, 88f, 28f), "+ Ruins"))
                {
                    AddPresetRule(comp, tab, "ruins");
                }
                topY += 32f;
            }
            else if (tab == AutomationsTabKind.AllRules)
            {
                if (Widgets.ButtonText(new Rect(leftCol.x, topY, leftCol.width, 28f), _showTemplatePicker ? "Cancel" : "+ Rule"))
                {
                    _showTemplatePicker = !_showTemplatePicker;
                }
                topY += 32f;
            }
            else
            {
                if (Widgets.ButtonText(new Rect(leftCol.x, topY, leftCol.width, 28f), "+ New Rule"))
                {
                    AddPresetRule(comp, tab, null);
                }
                topY += 32f;
            }

            if (tab == AutomationsTabKind.AllRules && _showTemplatePicker)
            {
                topY = DrawTemplatePicker(leftCol.x, topY, leftCol.width, comp);
            }

            // Scrollable rule list inside MenuSection
            Rect listBox = new Rect(leftCol.x, topY, leftCol.width, Mathf.Max(60f, leftCol.yMax - topY));
            Widgets.DrawMenuSection(listBox);
            Rect outRect = listBox.ContractedBy(5f);

            List<PipelineRule> visibleRules = GetRulesForTab(comp, tab);
            float cardH = 68f;
            float gap = 4f;
            Rect viewRect = new Rect(0f, 0f, outRect.width - 16f, Mathf.Max(outRect.height, visibleRules.Count * (cardH + gap)));

            Widgets.BeginScrollView(outRect, ref _ruleListScroll, viewRect);

            if (visibleRules.Count == 0)
            {
                GUI.color = Color.gray;
                Widgets.Label(new Rect(4f, 4f, viewRect.width - 8f, 40f), "No rules yet.");
                GUI.color = Color.white;
            }

            Map map = Find.CurrentMap;
            for (int i = 0; i < visibleRules.Count; i++)
            {
                PipelineRule rule = visibleRules[i];
                Rect cardRect = new Rect(0f, i * (cardH + gap), viewRect.width, cardH);
                bool isSelected = _selectedId == rule.id;
                AutomationsUiWidgets.DrawRuleCardBackground(cardRect, isSelected);

                Widgets.Checkbox(new Vector2(cardRect.x + 5f, cardRect.y + 6f), ref rule.enabled, 18f);

                string title = !string.IsNullOrWhiteSpace(rule.name) ? rule.name : (rule.source?.selectorType ?? $"Rule #{rule.id}");
                Rect titleRect = new Rect(cardRect.x + 28f, cardRect.y + 4f, cardRect.width - 86f, 20f);
                Widgets.Label(titleRect, title);

                Text.Font = GameFont.Tiny;
                if (Widgets.ButtonText(new Rect(cardRect.xMax - 52f, cardRect.y + 4f, 23f, 20f), "▶"))
                {
                    if (RuleValidation.Validate(rule.source?.selectorType, rule.action?.designationDefName, out _))
                    {
                        comp.RunRuleNow(rule.id);
                    }
                }
                if (Widgets.ButtonText(new Rect(cardRect.xMax - 27f, cardRect.y + 4f, 23f, 20f), "×"))
                {
                    comp.DeleteRule(rule.id);
                    if (_selectedId == rule.id)
                    {
                        _selectedId = -1;
                        _lastPreview = null;
                    }
                    Text.Font = GameFont.Small;
                    break;
                }

                // Progress bar + status
                int stock = comp.GetRuleDisplayStock(rule, map);
                int target = rule.trigger?.mode == PipelineTriggerMode.Always ? 0 : (rule.trigger?.count ?? 0);
                AutomationsUiWidgets.DrawHorizontalProgressBar(
                    new Rect(cardRect.x + 6f, cardRect.y + 28f, cardRect.width - 12f, 12f),
                    stock,
                    0,
                    target,
                    rule.enabled,
                    target > 0 ? $"Stock: {stock} / {target}" : "No threshold (always)");

                GUI.color = rule.dryRun ? Color.yellow : new Color(0.75f, 0.8f, 0.85f);
                string sub = rule.dryRun
                    ? "preview · " + FormatRuleSummary(rule, map)
                    : (!string.IsNullOrEmpty(rule.lastPassSummary) ? rule.lastPassSummary : FormatRuleSummary(rule, map));
                Widgets.Label(new Rect(cardRect.x + 6f, cardRect.y + 44f, cardRect.width - 12f, 18f), sub);
                GUI.color = Color.white;
                Text.Font = GameFont.Small;

                if (Widgets.ButtonInvisible(new Rect(cardRect.x + 25f, cardRect.y, cardRect.width - 82f, cardH)))
                {
                    _selectedId = rule.id;
                    _lastPreview = null;
                }
            }

            Widgets.EndScrollView();
        }

        private float DrawTemplatePicker(float x, float y, float width, AutomationsComponent comp)
        {
            List<TemplateDef> templates = AutomationTemplates.GetLoadedTemplates();
            int templateCount = templates != null ? templates.Count : 0;
            float btnH = 22f;
            float gapH = 2f;
            float pickerH = (1 + templateCount) * (btnH + gapH) + 6f;

            Rect pickerRect = new Rect(x, y, width, pickerH);
            AutomationsUiWidgets.DrawSectionBox(pickerRect);

            if (Widgets.ButtonText(new Rect(pickerRect.x + 3f, pickerRect.y + 3f, pickerRect.width - 6f, btnH), "Custom rule (blank)"))
            {
                PipelineRule newRule = AutomationTemplates.CreateEmptyRule(comp.NextRuleId(), Find.CurrentMap?.Tile ?? -1);
                if (RuleValidation.Validate(newRule?.source?.selectorType, newRule?.action?.designationDefName, out string createError))
                {
                    _validationError = null;
                    comp.rules = comp.rules ?? new List<PipelineRule>();
                    comp.rules.Add(newRule);
                    _selectedId = newRule.id;
                    _lastPreview = null;
                    _showTemplatePicker = false;
                }
                else
                {
                    _validationError = createError;
                }
            }

            if (templates != null)
            {
                for (int t = 0; t < templates.Count; t++)
                {
                    TemplateDef tmpl = templates[t];
                    Rect tmplRect = new Rect(pickerRect.x + 3f, pickerRect.y + 3f + (t + 1) * (btnH + gapH), pickerRect.width - 6f, btnH);
                    string label = !string.IsNullOrWhiteSpace(tmpl.name) ? tmpl.name : tmpl.defName;
                    if (Widgets.ButtonText(tmplRect, label))
                    {
                        PipelineRule newRule = AutomationTemplates.Materialize(tmpl, comp.NextRuleId(), Find.CurrentMap?.Tile ?? -1);
                        if (RuleValidation.Validate(newRule?.source?.selectorType, newRule?.action?.designationDefName, out string templateError))
                        {
                            _validationError = null;
                            comp.rules = comp.rules ?? new List<PipelineRule>();
                            comp.rules.Add(newRule);
                            _selectedId = newRule.id;
                            _lastPreview = null;
                            _showTemplatePicker = false;
                        }
                        else
                        {
                            _validationError = templateError;
                        }
                    }
                }
            }

            return y + pickerH + 4f;
        }

        private void DrawOptionsColumn(Rect rect, AutomationsComponent comp, PipelineRule rule, AutomationsTabKind tab)
        {
            Rect viewRect = new Rect(0f, 0f, rect.width - 16f, Mathf.Max(rect.height, _optionsContentHeight));
            Widgets.BeginScrollView(rect, ref _optionsScroll, viewRect);

            float w = viewRect.width;
            float y = 0f;

            // --- Header: Name & flags ---
            Rect nameBox = new Rect(0f, y, w, 62f);
            AutomationsUiWidgets.DrawSectionBox(nameBox);
            Widgets.Label(new Rect(8f, y + 6f, 45f, 22f), "Name:");
            rule.name = GUI.TextField(new Rect(55f, y + 5f, w - 65f, 22f), rule.name ?? string.Empty);
            Widgets.CheckboxLabeled(new Rect(8f, y + 32f, 120f, 22f), "Enabled", ref rule.enabled);
            Widgets.CheckboxLabeled(new Rect(140f, y + 32f, w - 150f, 22f), "Dry run (no in-game orders)", ref rule.dryRun);
            y += 68f;

            // --- Section: Trigger & Target Threshold ---
            y = AutomationsUiWidgets.BeginSectionHeader(0f, y, w, "Threshold and target");
            y = DrawThresholdSection(w, y, comp, rule, tab);

            // --- Section: Domain-specific CMR options ---
            y = AutomationsUiWidgets.BeginSectionHeader(0f, y, w, "Domain options");
            y = DrawDomainSpecificOptions(w, y, rule, tab);

            // --- Section: Area, Schedule & Cleanup ---
            y = AutomationsUiWidgets.BeginSectionHeader(0f, y, w, "Area and schedule");
            y = DrawAreaAndScheduleSection(w, y, rule);

            // --- Action bar + Validation ---
            if (!RuleValidation.Validate(rule.source?.selectorType, rule.action?.designationDefName, out string err))
            {
                _validationError = err;
            }
            else
            {
                _validationError = null;
            }

            // Buttons "Run Now" and "Preview"
            Rect runNowRect = new Rect(0f, y, 150f, 28f);
            if (Widgets.ButtonText(runNowRect, "Run Now"))
            {
                if (string.IsNullOrEmpty(_validationError))
                {
                    comp.RunRuleNow(rule.id);
                }
            }

            Rect previewRect = new Rect(158f, y, 165f, 28f);
            if (Widgets.ButtonText(previewRect, "Test (preview)"))
            {
                if (string.IsNullOrEmpty(_validationError))
                {
                    _lastPreview = comp.PreviewPass(rule, Find.CurrentMap);
                }
            }
            y += 32f;

            if (!string.IsNullOrEmpty(_validationError))
            {
                Color oldColor = GUI.color;
                GUI.color = Color.yellow;
                Text.Font = GameFont.Tiny;
                Vector2 errSize = Text.CalcSize(_validationError);
                float errHeight = Mathf.Max(18f, Mathf.Ceil(errSize.x / w) * errSize.y);
                Widgets.Label(new Rect(0f, y, w, errHeight), _validationError);
                GUI.color = oldColor;
                Text.Font = GameFont.Small;
                y += errHeight + 4f;
            }

            // // --- 6. Right sub-column (inline preview for domain tabs)
            if (tab != AutomationsTabKind.AllRules && _lastPreview != null)
            {
                y += 4f;
                y = DrawInlinePreviewBox(0f, y, w);
            }

            _optionsContentHeight = y + 10f;
            Widgets.EndScrollView();
        }

        private float DrawThresholdSection(float w, float y, AutomationsComponent comp, PipelineRule rule, AutomationsTabKind tab)
        {
            string key = "thr_" + tab + "_" + rule.id + "_" + (int)rule.trigger.mode;
            float prevH = _sectionHeights.TryGetValue(key, out float h) ? h : 140f;
            AutomationsUiWidgets.DrawSectionBox(new Rect(0f, y, w, prevH));

            float boxStart = y;
            float innerY = y + 6f;
            float innerW = w - 16f;

            // Mode toggle: Stock vs Always
            bool isStock = rule.trigger.mode == PipelineTriggerMode.Stock;
            if (AutomationsUiWidgets.DrawCompactToggleButton(new Rect(8f, innerY, 125f, 22f), "By stock", isStock))
            {
                rule.trigger.mode = PipelineTriggerMode.Stock;
            }
            if (AutomationsUiWidgets.DrawCompactToggleButton(new Rect(138f, innerY, 125f, 22f), "Always (no threshold)", !isStock))
            {
                rule.trigger.mode = PipelineTriggerMode.Always;
            }
            innerY += 28f;

            if (rule.trigger.mode == PipelineTriggerMode.Stock)
            {
                Map map = Find.CurrentMap;
                int stock = comp.GetRuleDisplayStock(rule, map);
                int target = rule.trigger.count;

                // Progress bar + current/target label
                string targetLabel = GetThingDefDisplayLabel(rule.trigger.thingDefName);
                Widgets.Label(new Rect(8f, innerY, innerW - 75f, 20f), $"Target: {targetLabel} ({stock} / {target})");

                _targetCountBuf = GUI.TextField(new Rect(w - 72f, innerY, 64f, 22f), _targetCountBuf);
                if (int.TryParse(_targetCountBuf, out int tc) && tc >= 0 && tc <= 100000)
                {
                    rule.trigger.count = tc;
                }
                innerY += 24f;

                AutomationsUiWidgets.DrawHorizontalProgressBar(
                    new Rect(8f, innerY, innerW, 14f),
                    stock,
                    0,
                    target,
                    rule.enabled,
                    $"On stockpiles/map: {stock}, target: {target}");
                innerY += 18f;

                // CMR-style slider (0..2000)
                float sliderVal = Widgets.HorizontalSlider(
                    new Rect(8f, innerY, innerW, 18f),
                    Mathf.Clamp(rule.trigger.count, 0, 2000),
                    0f,
                    2000f);
                int rounded = Mathf.RoundToInt(sliderVal / 10f) * 10;
                if (rounded != Mathf.Clamp(rule.trigger.count, 0, 2000) && Math.Abs(sliderVal - rule.trigger.count) >= 5f)
                {
                    rule.trigger.count = rounded;
                    _targetCountBuf = rounded.ToString();
                }
                innerY += 22f;

                innerY = AutomationsUiWidgets.DrawCheckboxRow(8f, innerY, innerW, "Count resources across the whole map", ref rule.trigger.countAllOnMap);

                // Target resource quick presets + search
                if (tab == AutomationsTabKind.AllRules || tab == AutomationsTabKind.Mining || tab == AutomationsTabKind.Foraging)
                {
                    Widgets.Label(new Rect(8f, innerY, 55f, 20f), "Search:");
                    _searchQuery = GUI.TextField(new Rect(65f, innerY, innerW - 65f, 20f), _searchQuery ?? string.Empty);
                    innerY += 24f;

                    string curSel = rule.source?.selectorType;
                    if (_searchQuery != _lastSearchQuery || curSel != _lastSearchSelector)
                    {
                        _cachedSearchResults = SearchDefs(_searchQuery, curSel);
                        _lastSearchQuery = _searchQuery;
                        _lastSearchSelector = curSel;
                    }

                    int candCount = Mathf.Min(6, _cachedSearchResults.Count);
                    float pillW = (innerW - 8f) / 3f;
                    for (int i = 0; i < candCount; i++)
                    {
                        ThingDef cand = _cachedSearchResults[i];
                        int col = i % 3;
                        int row = i / 3;
                        Rect pill = new Rect(8f + col * (pillW + 4f), innerY + row * 22f, pillW, 20f);
                        bool sel = string.Equals(rule.trigger.thingDefName, cand.defName, StringComparison.OrdinalIgnoreCase);
                        if (AutomationsUiWidgets.DrawCompactToggleButton(pill, cand.LabelCap.ToString(), sel))
                        {
                            rule.trigger.thingDefName = cand.defName;
                        }
                    }
                    if (candCount > 0)
                    {
                        innerY += ((candCount + 2) / 3) * 22f + 2f;
                    }
                }
            }

            float height = (innerY + 4f) - boxStart;
            _sectionHeights[key] = height;
            return boxStart + height + 6f;
        }

        private readonly Dictionary<string, float> _sectionHeights = new Dictionary<string, float>();

        private float DrawDomainSpecificOptions(float w, float y, PipelineRule rule, AutomationsTabKind tab)
        {
            string key = "dom_" + tab + "_" + rule.id;
            float prevH = _sectionHeights.TryGetValue(key, out float h) ? h : 90f;
            AutomationsUiWidgets.DrawSectionBox(new Rect(0f, y, w, prevH));

            float innerY = y + 6f;
            float innerW = w - 16f;

            if (tab == AutomationsTabKind.Hunting)
            {
                bool isMeat = !string.Equals(rule.source.huntingResource, "leather", StringComparison.OrdinalIgnoreCase);
                if (AutomationsUiWidgets.DrawCompactToggleButton(new Rect(8f, innerY, 120f, 22f), "Resource: Meat", isMeat))
                {
                    rule.source.huntingResource = "meat";
                }
                if (AutomationsUiWidgets.DrawCompactToggleButton(new Rect(134f, innerY, 120f, 22f), "Resource: Leather", !isMeat))
                {
                    rule.source.huntingResource = "leather";
                }
                innerY += 26f;

                innerY = AutomationsUiWidgets.DrawCheckboxRow(8f, innerY, innerW, "Unforbid fresh corpses (off stockpile)", ref rule.source.unforbidCorpses);
                if (rule.source.unforbidCorpses)
                {
                    innerY = AutomationsUiWidgets.DrawCheckboxRow(20f, innerY, innerW - 12f, "Also corpses of unselected animals", ref rule.source.unforbidAllCorpses);
                    innerY = AutomationsUiWidgets.DrawCheckboxRow(20f, innerY, innerW - 12f, "Include humanoid corpses", ref rule.source.unforbidHumanCorpses);
                }
                innerY = AutomationsUiWidgets.DrawCheckboxRow(8f, innerY, innerW, "Skip aggressive predators/dangerous animals", ref rule.source.skipAggressive);
            }
            else if (tab == AutomationsTabKind.Forestry)
            {
                bool isClear = string.Equals(rule.source.selectorType, "plantsClearArea", StringComparison.OrdinalIgnoreCase);
                if (AutomationsUiWidgets.DrawCompactToggleButton(new Rect(8f, innerY, 145f, 22f), "Woodcut", !isClear))
                {
                    rule.source.selectorType = "plantsMature";
                    rule.action.designationDefName = "CutPlant";
                }
                if (AutomationsUiWidgets.DrawCompactToggleButton(new Rect(159f, innerY, 145f, 22f), "Clear area", isClear))
                {
                    rule.source.selectorType = "plantsClearArea";
                    rule.action.designationDefName = "CutPlant";
                }
                innerY += 26f;

                if (!isClear)
                {
                    innerY = AutomationsUiWidgets.DrawCheckboxRow(8f, innerY, innerW, "Chop immature trees (saplings with wood)", ref rule.source.allowSaplings);
                }
                else
                {
                    GUI.color = new Color(0.75f, 0.85f, 0.9f);
                    Text.Font = GameFont.Tiny;
                    Widgets.Label(new Rect(8f, innerY, innerW, 20f), "Grow beds and pots in the selected area are excluded automatically.");
                    Text.Font = GameFont.Small;
                    GUI.color = Color.white;
                    innerY += 22f;
                }
            }
            else if (tab == AutomationsTabKind.Foraging)
            {
                innerY = AutomationsUiWidgets.DrawCheckboxRow(8f, innerY, innerW, "Only fully mature plants", ref rule.source.forceFullyMature);
                innerY = AutomationsUiWidgets.DrawCheckboxRow(8f, innerY, innerW, "Only wild plants (off grow beds)", ref rule.source.wildOnly);
            }
            else if (tab == AutomationsTabKind.Mining)
            {
                bool isMine = string.Equals(rule.source.selectorType, "oreVeins", StringComparison.OrdinalIgnoreCase);
                bool isChunks = string.Equals(rule.source.selectorType, "stoneChunks", StringComparison.OrdinalIgnoreCase);
                bool isRuins = string.Equals(rule.source.selectorType, "deconstructRuins", StringComparison.OrdinalIgnoreCase);

                float bw = (innerW - 8f) / 3f;
                if (AutomationsUiWidgets.DrawCompactToggleButton(new Rect(8f, innerY, bw, 22f), "Ore veins", isMine))
                {
                    rule.source.selectorType = "oreVeins";
                    rule.action.designationDefName = "Mine";
                }
                if (AutomationsUiWidgets.DrawCompactToggleButton(new Rect(8f + bw + 4f, innerY, bw, 22f), "Chunks", isChunks))
                {
                    rule.source.selectorType = "stoneChunks";
                    rule.action.designationDefName = "Haul";
                }
                if (AutomationsUiWidgets.DrawCompactToggleButton(new Rect(8f + 2 * (bw + 4f), innerY, bw, 22f), "Ruins", isRuins))
                {
                    rule.source.selectorType = "deconstructRuins";
                    rule.action.designationDefName = "Deconstruct";
                }
                innerY += 26f;

                if (isMine || isRuins)
                {
                    innerY = AutomationsUiWidgets.DrawCheckboxRow(8f, innerY, innerW, "Roof collapse protection (5×5 supports)", ref rule.source.checkRoofSupport);
                    if (isMine && rule.source.checkRoofSupport)
                    {
                        innerY = AutomationsUiWidgets.DrawCheckboxRow(20f, innerY, innerW - 12f, "Precise roof collapse radius check", ref rule.source.checkRoofSupportAdvanced);
                    }
                    innerY = AutomationsUiWidgets.DrawCheckboxRow(8f, innerY, innerW, "Don't split enclosed rooms", ref rule.source.checkRoomDivision);
                }

                if (isMine)
                {
                    innerY = AutomationsUiWidgets.DrawCheckboxRow(8f, innerY, innerW, "Mine under thick rock roofs", ref rule.source.mineThickRoofs);
                    innerY = AutomationsUiWidgets.DrawCheckboxRow(8f, innerY, innerW, "Control deep drills (on/off)", ref rule.source.controlDeepDrills);
                }
                else if (isRuins)
                {
                    innerY = AutomationsUiWidgets.DrawCheckboxRow(8f, innerY, innerW, "Deconstruct ancient danger when fogged", ref rule.source.deconstructAncientDangerWhenFogged);
                }
            }
            else
            {
                // Generic selector/action picker for AllRules tab
                string[] selectorTypes = new[]
                {
                    "plantsMature", "plantsClearArea", "plantsHarvestable", "zoneEmptyCells",
                    "oreVeins", "stoneChunks", "deconstructRuins", "animalsWild"
                };
                string[] selectorLabels = new[]
                {
                    "Trees (chop)", "Clearing", "Wild plants (gather)", "Sowings (monitor)",
                    "Ore veins", "Chunks", "Ruins", "Wild animals"
                };

                float sw = (innerW - 4f) / 2f;
                for (int i = 0; i < selectorTypes.Length; i++)
                {
                    int col = i % 2;
                    int row = i / 2;
                    Rect selRect = new Rect(8f + col * (sw + 4f), innerY + row * 22f, sw, 20f);
                    bool sel = string.Equals(rule.source?.selectorType, selectorTypes[i], StringComparison.OrdinalIgnoreCase);
                    if (AutomationsUiWidgets.DrawCompactToggleButton(selRect, selectorLabels[i], sel))
                    {
                        rule.source.selectorType = selectorTypes[i];
                        ApplyDefaultActionForSelector(rule, selectorTypes[i]);
                    }
                }
                innerY += ((selectorTypes.Length + 1) / 2) * 22f + 4f;

                string[] actionDefs = new[] { "CutPlant", "HarvestPlant", "Mine", "Haul", "Deconstruct", "Hunt", "Monitor" };
                string[] actionLabels = new[] { "Chop", "Harvest", "Mine", "Haul", "Deconstruct", "Hunt", "Monitor" };
                float aw = (innerW - 12f) / 4f;
                for (int i = 0; i < actionDefs.Length; i++)
                {
                    int col = i % 4;
                    int row = i / 4;
                    Rect actRect = new Rect(8f + col * (aw + 4f), innerY + row * 22f, aw, 20f);
                    bool sel = string.Equals(rule.action?.designationDefName, actionDefs[i], StringComparison.OrdinalIgnoreCase);
                    if (AutomationsUiWidgets.DrawCompactToggleButton(actRect, actionLabels[i], sel))
                    {
                        rule.action.designationDefName = actionDefs[i];
                    }
                }
                innerY += ((actionDefs.Length + 3) / 4) * 22f + 2f;
            }

            float actualH = (innerY + 4f) - y;
            _sectionHeights[key] = actualH;
            return y + actualH + 6f;
        }

        private float DrawAreaAndScheduleSection(float w, float y, PipelineRule rule)
        {
            string key = "area_" + rule.id;
            float prevH = _sectionHeights.TryGetValue(key, out float h) ? h : 170f;
            AutomationsUiWidgets.DrawSectionBox(new Rect(0f, y, w, prevH));

            float innerY = y + 6f;
            float innerW = w - 16f;

            // Area buttons
            var areaModes = new (AutomationAreaRef Ref, string Label)[]
            {
                (AutomationAreaRef.None, "Anywhere"),
                (AutomationAreaRef.Home, "Home"),
                (AutomationAreaRef.Base, "Base"),
                (AutomationAreaRef.Area, "Area"),
                (AutomationAreaRef.Zone, "Zone")
            };

            float abw = (innerW - 16f) / 5f;
            for (int i = 0; i < areaModes.Length; i++)
            {
                Rect abRect = new Rect(8f + i * (abw + 4f), innerY, abw, 22f);
                bool sel = rule.source.areaRef == areaModes[i].Ref;
                if (AutomationsUiWidgets.DrawCompactToggleButton(abRect, areaModes[i].Label, sel))
                {
                    rule.source.areaRef = areaModes[i].Ref;
                    if (areaModes[i].Ref == AutomationAreaRef.Base && string.IsNullOrEmpty(_radiusCellsBuf))
                    {
                        _radiusCellsBuf = rule.source.radiusCells.ToString();
                    }
                }
            }
            innerY += 26f;

            if (rule.source.areaRef != AutomationAreaRef.None)
            {
                innerY = AutomationsUiWidgets.DrawCheckboxRow(8f, innerY, innerW, "Invert area (work outside it)", ref rule.source.invertArea);
            }

            if (rule.source.areaRef == AutomationAreaRef.Base)
            {
                Widgets.Label(new Rect(8f, innerY + 1f, 130f, 20f), "Base radius, cells:");
                _radiusCellsBuf = GUI.TextField(new Rect(142f, innerY, 60f, 20f), _radiusCellsBuf);
                if (int.TryParse(_radiusCellsBuf, out int rCells))
                {
                    rule.source.radiusCells = Mathf.Clamp(rCells, 0, 200);
                }
                innerY += 24f;
            }
            else if (rule.source.areaRef == AutomationAreaRef.Area)
            {
                List<Area> allAreas = Find.CurrentMap?.areaManager?.AllAreas;
                var allowedAreas = new List<Area>();
                if (allAreas != null)
                {
                    for (int i = 0; i < allAreas.Count; i++)
                    {
                        if (allAreas[i] != null && allAreas[i].AssignableAsAllowed())
                        {
                            allowedAreas.Add(allAreas[i]);
                        }
                    }
                }

                if (allowedAreas.Count == 0)
                {
                    GUI.color = Color.gray;
                    Widgets.Label(new Rect(8f, innerY, innerW, 20f), "No custom areas (create them in the Areas menu).");
                    GUI.color = Color.white;
                    innerY += 22f;
                }
                else
                {
                    float aw = (innerW - 8f) / 3f;
                    int showA = Mathf.Min(6, allowedAreas.Count);
                    for (int i = 0; i < showA; i++)
                    {
                        Area a = allowedAreas[i];
                        Rect ar = new Rect(8f + (i % 3) * (aw + 4f), innerY + (i / 3) * 22f, aw, 20f);
                        bool sel = string.Equals(rule.source.areaLabel, a.Label, StringComparison.Ordinal);
                        if (AutomationsUiWidgets.DrawCompactToggleButton(ar, a.Label, sel))
                        {
                            rule.source.areaLabel = a.Label;
                        }
                    }
                    innerY += ((showA + 2) / 3) * 22f + 2f;
                }
            }
            else if (rule.source.areaRef == AutomationAreaRef.Zone)
            {
                List<Zone> mapZones = Find.CurrentMap?.zoneManager?.AllZones;
                var entries = new List<ZoneLabelEntry>();
                if (mapZones != null)
                {
                    for (int i = 0; i < mapZones.Count; i++)
                    {
                        if (mapZones[i] != null)
                        {
                            entries.Add(new ZoneLabelEntry(mapZones[i].ID, mapZones[i].label));
                        }
                    }
                }

                List<ZoneLabelEntry> visibleZones = ZoneLabelOps.Snapshot(entries, 6);
                if (visibleZones.Count == 0)
                {
                    GUI.color = Color.gray;
                    Widgets.Label(new Rect(8f, innerY, innerW, 20f), "No zones on the map");
                    GUI.color = Color.white;
                    innerY += 22f;
                }
                else
                {
                    float zw = (innerW - 8f) / 3f;
                    for (int z = 0; z < visibleZones.Count; z++)
                    {
                        ZoneLabelEntry zone = visibleZones[z];
                        Rect zRect = new Rect(8f + (z % 3) * (zw + 4f), innerY + (z / 3) * 22f, zw, 20f);
                        bool sel = rule.source.zoneId == zone.id;
                        if (AutomationsUiWidgets.DrawCompactToggleButton(zRect, zone.label, sel))
                        {
                            rule.source.zoneId = zone.id;
                        }
                    }
                    innerY += ((visibleZones.Count + 2) / 3) * 22f + 2f;
                }
            }

            // Cleanup policy (strictly OwnOnly or None — CleanupPolicySemanticsTests)
            Widgets.Label(new Rect(8f, innerY + 1f, 65f, 20f), "Cleanup:");
            bool isOwnOnly = rule.action?.cleanup == CleanupPolicy.OwnOnly;
            if (AutomationsUiWidgets.DrawCompactToggleButton(new Rect(76f, innerY, 105f, 20f), "clean own", isOwnOnly))
            {
                rule.action.cleanup = CleanupPolicy.OwnOnly;
            }
            if (AutomationsUiWidgets.DrawCompactToggleButton(new Rect(185f, innerY, 105f, 20f), "don't touch", !isOwnOnly))
            {
                rule.action.cleanup = CleanupPolicy.None;
            }
            innerY += 24f;

            // Limit & Interval
            Widgets.Label(new Rect(8f, innerY + 1f, 80f, 20f), "≤ per pass:");
            _limitPerPassBuf = GUI.TextField(new Rect(90f, innerY, 48f, 20f), _limitPerPassBuf);
            if (int.TryParse(_limitPerPassBuf, out int lp) && lp >= 1 && lp <= 5000)
            {
                rule.limitPerPass = lp;
            }

            Widgets.Label(new Rect(148f, innerY + 1f, 65f, 20f), "Interval:");
            if (AutomationsUiWidgets.DrawCompactToggleButton(new Rect(215f, innerY, 42f, 20f), "1 h", rule.intervalTicks == 2500))
            {
                rule.intervalTicks = 2500;
                _intervalTicksBuf = "2500";
            }
            if (AutomationsUiWidgets.DrawCompactToggleButton(new Rect(260f, innerY, 42f, 20f), "6 h", rule.intervalTicks == 15000))
            {
                rule.intervalTicks = 15000;
                _intervalTicksBuf = "15000";
            }
            if (AutomationsUiWidgets.DrawCompactToggleButton(new Rect(305f, innerY, 48f, 20f), "day", rule.intervalTicks == 60000))
            {
                rule.intervalTicks = 60000;
                _intervalTicksBuf = "60000";
            }
            _intervalTicksBuf = GUI.TextField(new Rect(357f, innerY, Mathf.Max(48f, w - 365f), 20f), _intervalTicksBuf);
            if (int.TryParse(_intervalTicksBuf, out int it) && it >= 250 && it <= 600000)
            {
                rule.intervalTicks = it;
            }
            innerY += 24f;

            // Sort mode
            Widgets.Label(new Rect(8f, innerY + 1f, 80f, 20f), "Sort:");
            string curSort = rule.sortMode ?? "score";
            var sorts = new (string Id, string Label)[]
            {
                ("score", "value/dist"),
                ("distance", "nearest"),
                ("yield", "yield"),
                ("hunt", "safer")
            };
            float sortW = (innerW - 94f) / 4f;
            for (int i = 0; i < sorts.Length; i++)
            {
                Rect sr = new Rect(90f + i * (sortW + 3f), innerY, sortW, 20f);
                if (AutomationsUiWidgets.DrawCompactToggleButton(sr, sorts[i].Label, curSort == sorts[i].Id))
                {
                    rule.sortMode = sorts[i].Id;
                }
            }
            innerY += 24f;

            float actualH = (innerY + 4f) - y;
            _sectionHeights[key] = actualH;
            return y + actualH + 6f;
        }

        private void DrawChecklistColumn(Rect rect, PipelineRule rule, AutomationsTabKind tab)
        {
            float y = rect.y;
            float w = rect.width;

            string title = tab == AutomationsTabKind.Hunting ? "Allowed animals"
                : tab == AutomationsTabKind.Forestry ? "Allowed trees and plants"
                : tab == AutomationsTabKind.Foraging ? "Allowed wild plants"
                : string.Equals(rule.source?.selectorType, "deconstructRuins", StringComparison.OrdinalIgnoreCase) ? "Structures to deconstruct"
                : "Minerals and rocks";

            y = AutomationsUiWidgets.BeginSectionHeader(rect.x, y, w, title);

            // Top controls: Lock to map + Search + All / Clear
            Rect lockBtn = new Rect(rect.x, y, 88f, 22f);
            if (AutomationsUiWidgets.DrawCompactToggleButton(lockBtn, _lockChecklistToMap ? "On map" : "All in game", _lockChecklistToMap, "Toggle: only defs on the current map, or the whole game database"))
            {
                _lockChecklistToMap = !_lockChecklistToMap;
                _checklistCacheTick = -1;
            }

            _defFilterQuery = GUI.TextField(new Rect(rect.x + 92f, y, Mathf.Max(60f, w - 92f), 22f), _defFilterQuery ?? string.Empty);
            y += 26f;

            List<ThingDef> candidates = GetChecklistDefs(tab, rule.source?.selectorType, Find.CurrentMap);
            var filtered = new List<ThingDef>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                ThingDef d = candidates[i];
                if (string.IsNullOrWhiteSpace(_defFilterQuery)
                    || (!string.IsNullOrEmpty(d.label) && d.label.IndexOf(_defFilterQuery, StringComparison.OrdinalIgnoreCase) >= 0)
                    || d.defName.IndexOf(_defFilterQuery, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    filtered.Add(d);
                }
            }

            // Shortcut row: All / Unselect all / (Non-aggressive for hunting)
            float scW = tab == AutomationsTabKind.Hunting ? (w - 8f) / 3f : (w - 4f) / 2f;
            if (AutomationsUiWidgets.DrawCompactToggleButton(new Rect(rect.x, y, scW, 20f), "Select all", rule.source.defNames.Count == 0))
            {
                rule.source.defNames.Clear();
            }
            if (AutomationsUiWidgets.DrawCompactToggleButton(new Rect(rect.x + scW + 4f, y, scW, 20f), "Unselect all", rule.source.defNames.Count == 1 && rule.source.defNames[0] == "__none__"))
            {
                rule.source.defNames.Clear();
                rule.source.defNames.Add("__none__");
            }
            if (tab == AutomationsTabKind.Hunting)
            {
                if (AutomationsUiWidgets.DrawCompactToggleButton(new Rect(rect.x + 2 * (scW + 4f), y, scW, 20f), "Non-aggressive", false))
                {
                    rule.source.defNames.Clear();
                    for (int i = 0; i < candidates.Count; i++)
                    {
                        ThingDef d = candidates[i];
                        if (d.race != null && !d.race.predator && d.race.manhunterOnDamageChance <= 0.01f)
                        {
                            rule.source.defNames.Add(d.defName);
                        }
                    }
                    if (rule.source.defNames.Count == 0) rule.source.defNames.Add("__none__");
                }
            }
            y += 24f;

            // Scrollable checklist box
            Rect box = new Rect(rect.x, y, w, Mathf.Max(60f, rect.yMax - y));
            AutomationsUiWidgets.DrawSectionBox(box);
            Rect outRect = box.ContractedBy(4f);
            Rect viewRect = new Rect(0f, 0f, outRect.width - 16f, Mathf.Max(outRect.height, _checklistContentHeight));

            var allCandidateNames = new List<string>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                allCandidateNames.Add(candidates[i].defName);
            }

            Widgets.BeginScrollView(outRect, ref _checklistScroll, viewRect);

            float rowY = 0f;
            const float rowH = 26f;
            Map map = Find.CurrentMap;

            for (int i = 0; i < filtered.Count; i++)
            {
                // Viewport culling (adapted from CMR Widgets_Section.CanCull)
                if (rowY + rowH < _checklistScroll.y || rowY > _checklistScroll.y + outRect.height)
                {
                    rowY += rowH;
                    continue;
                }

                ThingDef def = filtered[i];
                bool allowed = AutomationsUiHelpers.IsDefAllowed(rule.source.defNames, def.defName);
                string tip = BuildChecklistTooltip(def, rule);

                bool showAggr = false;
                float aggrChance = 0f;
                bool showVen = false;
                if (tab == AutomationsTabKind.Hunting && def.race != null)
                {
                    aggrChance = def.race.manhunterOnDamageChance;
                    showAggr = aggrChance >= 0.1f || def.race.predator;
                    showVen = IsVeneratedOnMap(map, def);
                }

                rowY = AutomationsUiWidgets.DrawDefChecklistRow(
                    0f,
                    rowY,
                    viewRect.width,
                    def,
                    allowed,
                    tip,
                    newAllow => AutomationsUiHelpers.SetDefAllowed(rule.source.defNames, allCandidateNames, def.defName, newAllow),
                    showAggr,
                    aggrChance,
                    showVen);
            }

            _checklistContentHeight = rowY + 4f;
            Widgets.EndScrollView();
        }

        private float DrawInlinePreviewBox(float x, float y, float w)
        {
            const float h = 150f;
            Rect box = new Rect(x, y, w, h);
            AutomationsUiWidgets.DrawSectionBox(box);

            GUI.color = Color.cyan;
            Text.Font = GameFont.Tiny;
            Widgets.Label(new Rect(x + 8f, y + 6f, w - 16f, 20f), _lastPreview.summary ?? string.Empty);
            GUI.color = Color.white;

            Rect outRect = new Rect(x + 6f, y + 28f, w - 12f, h - 34f);
            Rect viewRect = new Rect(0f, 0f, outRect.width - 16f, Mathf.Max(outRect.height, _lastPreview.lines.Count * 17f));
            Widgets.BeginScrollView(outRect, ref _previewScroll, viewRect);
            for (int i = 0; i < _lastPreview.lines.Count; i++)
            {
                Widgets.Label(new Rect(2f, i * 17f, viewRect.width - 4f, 17f), _lastPreview.lines[i]);
            }
            Widgets.EndScrollView();
            Text.Font = GameFont.Small;

            return y + h + 4f;
        }

        private void DrawPreviewPane(Rect rect)
        {
            float y = AutomationsUiWidgets.BeginSectionHeader(rect.x, rect.y, rect.width, "Preview");
            Rect box = new Rect(rect.x, y, rect.width, Mathf.Max(60f, rect.yMax - y));
            AutomationsUiWidgets.DrawSectionBox(box);

            if (_lastPreview == null)
            {
                GUI.color = Color.gray;
                Widgets.Label(box.ContractedBy(8f), "Press \"Preview\" to calculate designations without making in-game changes.");
                GUI.color = Color.white;
                return;
            }

            GUI.color = Color.cyan;
            Widgets.Label(new Rect(box.x + 8f, box.y + 6f, box.width - 16f, 36f), _lastPreview.summary ?? string.Empty);
            GUI.color = Color.white;

            Rect outRect = new Rect(box.x + 6f, box.y + 44f, box.width - 12f, Mathf.Max(20f, box.height - 50f));
            Rect viewRect = new Rect(0f, 0f, outRect.width - 16f, Mathf.Max(outRect.height, _lastPreview.lines.Count * 17f));
            Text.Font = GameFont.Tiny;
            Widgets.BeginScrollView(outRect, ref _previewScroll, viewRect);
            for (int i = 0; i < _lastPreview.lines.Count; i++)
            {
                Widgets.Label(new Rect(2f, i * 17f, viewRect.width - 4f, 17f), _lastPreview.lines[i]);
            }
            Widgets.EndScrollView();
            Text.Font = GameFont.Small;
        }

        // =========================================================================================
        // HELPERS & CACHED CHECKLIST DATA
        // =========================================================================================

        private List<ThingDef> GetChecklistDefs(AutomationsTabKind tab, string selectorType, Map map)
        {
            int tile = map?.Tile ?? -1;
            int nowTick = Find.TickManager?.TicksGame ?? 0;

            if (_checklistCacheTab == tab
                && _checklistCacheSelector == selectorType
                && _checklistCacheTile == tile
                && _checklistCacheLocked == _lockChecklistToMap
                && _checklistCacheTick >= 0
                && !AutomationOps.ShouldRefreshStockCache(nowTick, _checklistCacheTick, 600))
            {
                return _cachedChecklistDefs;
            }

            _checklistCacheTab = tab;
            _checklistCacheSelector = selectorType;
            _checklistCacheTile = tile;
            _checklistCacheLocked = _lockChecklistToMap;
            _checklistCacheTick = nowTick;
            _cachedChecklistDefs.Clear();

            var seen = new HashSet<ThingDef>();

            if (tab == AutomationsTabKind.Hunting)
            {
                if (_lockChecklistToMap && map != null)
                {
                    if (map.Biome?.AllWildAnimals != null)
                    {
                        foreach (PawnKindDef pk in map.Biome.AllWildAnimals)
                        {
                            if (pk?.race != null && pk.RaceProps != null && pk.RaceProps.Animal) seen.Add(pk.race);
                        }
                    }
                    if (map.mapPawns?.AllPawnsSpawned != null)
                    {
                        foreach (Pawn p in map.mapPawns.AllPawnsSpawned)
                        {
                            if (p?.def != null && p.RaceProps != null && p.RaceProps.Animal && p.Faction == null && !map.fogGrid.IsFogged(p.Position))
                            {
                                seen.Add(p.def);
                            }
                        }
                    }
                }
                else
                {
                    foreach (ThingDef td in DefDatabase<ThingDef>.AllDefsListForReading)
                    {
                        if (td.race != null && td.race.Animal) seen.Add(td);
                    }
                }
            }
            else if (tab == AutomationsTabKind.Forestry || tab == AutomationsTabKind.Foraging)
            {
                bool clearArea = string.Equals(selectorType, "plantsClearArea", StringComparison.OrdinalIgnoreCase);
                bool forestry = tab == AutomationsTabKind.Forestry;

                IEnumerable<ThingDef> pool = (_lockChecklistToMap && map?.Biome?.AllWildPlants != null)
                    ? map.Biome.AllWildPlants
                    : (IEnumerable<ThingDef>)DefDatabase<ThingDef>.AllDefsListForReading;

                foreach (ThingDef td in pool)
                {
                    if (td?.plant == null) continue;
                    if (forestry)
                    {
                        bool harvestsWood = td.plant.harvestedThingDef == ThingDefOf.WoodLog;
                        if (CmrGatheringOps.IsValidForestryPlantDef(clearArea, td.plant.harvestTag, harvestsWood, td.plant.harvestYield))
                        {
                            seen.Add(td);
                        }
                    }
                    else
                    {
                        if (td.plant.harvestYield > 0f && td.plant.harvestedThingDef != null && td.plant.harvestTag != "Wood")
                        {
                            seen.Add(td);
                        }
                    }
                }
            }
            else if (tab == AutomationsTabKind.Mining)
            {
                bool isRuins = string.Equals(selectorType, "deconstructRuins", StringComparison.OrdinalIgnoreCase);
                bool isChunks = string.Equals(selectorType, "stoneChunks", StringComparison.OrdinalIgnoreCase);

                foreach (ThingDef td in DefDatabase<ThingDef>.AllDefsListForReading)
                {
                    if (isRuins)
                    {
                        if (td.building != null && td.building.IsDeconstructible && td.resourcesFractionWhenDeconstructed > 0f
                            && (!td.costList.NullOrEmpty() || td.MadeFromStuff))
                        {
                            seen.Add(td);
                        }
                    }
                    else if (isChunks)
                    {
                        if (td.IsWithinCategory(ThingCategoryDefOf.Chunks))
                        {
                            seen.Add(td);
                        }
                    }
                    else
                    {
                        if (td.building != null && td.building.isNaturalRock && td.building.mineableThing != null)
                        {
                            seen.Add(td);
                        }
                    }
                }
            }

            _cachedChecklistDefs.AddRange(seen);
            _cachedChecklistDefs.Sort((a, b) => string.Compare(a.label ?? a.defName, b.label ?? b.defName, StringComparison.CurrentCultureIgnoreCase));
            return _cachedChecklistDefs;
        }

        private static string BuildChecklistTooltip(ThingDef def, PipelineRule rule)
        {
            if (def == null) return string.Empty;
            if (def.race != null && def.race.Animal)
            {
                int meat = (int)def.GetStatValueAbstract(StatDefOf.MeatAmount);
                int leather = (int)def.GetStatValueAbstract(StatDefOf.LeatherAmount);
                return $"{def.LabelCap}\nMeat: ~{meat} · Leather: ~{leather}\n{def.description}";
            }

            if (def.plant != null)
            {
                string harvest = def.plant.harvestedThingDef != null
                    ? $"{def.plant.harvestedThingDef.LabelCap} ×{def.plant.harvestYield:0}"
                    : "no harvest";
                return $"{def.LabelCap}\nYield: {harvest}\n{def.description}";
            }

            if (def.building?.mineableThing != null)
            {
                return $"{def.LabelCap}\nDrops: {def.building.mineableThing.LabelCap} ×{def.building.mineableYield:0} ({def.building.mineableDropChance:P0})\n{def.description}";
            }

            return $"{def.LabelCap}\n{def.description}";
        }

        private static bool IsVeneratedOnMap(Map map, ThingDef animalDef)
        {
            if (!ModsConfig.IdeologyActive || map?.mapPawns?.FreeColonistsSpawned == null || animalDef == null)
            {
                return false;
            }

            List<Pawn> colonists = map.mapPawns.FreeColonistsSpawned;
            for (int i = 0; i < colonists.Count; i++)
            {
                if (colonists[i]?.Ideo != null && colonists[i].Ideo.IsVeneratedAnimal(animalDef))
                {
                    return true;
                }
            }
            return false;
        }

        private List<PipelineRule> GetRulesForTab(AutomationsComponent comp, AutomationsTabKind tab)
        {
            var list = new List<PipelineRule>();
            if (comp.rules == null) return list;

            for (int i = 0; i < comp.rules.Count; i++)
            {
                PipelineRule r = comp.rules[i];
                if (r == null) continue;
                if (tab != AutomationsTabKind.AllRules && r.goalId >= 0) continue;
                if (AutomationsUiHelpers.RuleMatchesTab(r, tab))
                {
                    list.Add(r);
                }
            }
            return list;
        }

        private PipelineRule ResolveSelectedRule(AutomationsComponent comp, AutomationsTabKind tab)
        {
            if (_selectedId >= 0)
            {
                PipelineRule found = comp.FindRule(_selectedId);
                if (found != null && AutomationsUiHelpers.RuleMatchesTab(found, tab))
                {
                    return found;
                }
            }

            List<PipelineRule> tabRules = GetRulesForTab(comp, tab);
            if (tabRules.Count > 0)
            {
                _selectedId = tabRules[0].id;
                return tabRules[0];
            }

            _selectedId = -1;
            return null;
        }

        private void EnsureSelectionForTab(AutomationsComponent comp, AutomationsTabKind tab)
        {
            if (tab == AutomationsTabKind.Overview) return;
            List<PipelineRule> tabRules = GetRulesForTab(comp, tab);
            _selectedId = tabRules.Count > 0 ? tabRules[0].id : -1;
        }

        private void AddPresetRule(AutomationsComponent comp, AutomationsTabKind tab, string preset)
        {
            PipelineRule newRule = AutomationsUiHelpers.CreateDefaultRuleForTab(tab, comp.NextRuleId(), Find.CurrentMap?.Tile ?? -1, preset);
            if (RuleValidation.Validate(newRule?.source?.selectorType, newRule?.action?.designationDefName, out string err))
            {
                _validationError = null;
                comp.rules = comp.rules ?? new List<PipelineRule>();
                comp.rules.Add(newRule);
                _selectedId = newRule.id;
                _lastPreview = null;
            }
            else
            {
                _validationError = err;
            }
        }

        private void SyncNumericBuffersIfNeeded(PipelineRule selectedRule)
        {
            if (_bufferOwnerId != selectedRule.id)
            {
                _bufferOwnerId = selectedRule.id;
                _targetCountBuf = (selectedRule.trigger?.count ?? 0).ToString();
                _intervalTicksBuf = selectedRule.intervalTicks.ToString();
                _limitPerPassBuf = selectedRule.limitPerPass.ToString();
                _radiusCellsBuf = (selectedRule.source?.radiusCells ?? 30).ToString();
                _searchQuery = string.Empty;
                _lastSearchQuery = null;
            }
        }

        private static string FormatRuleSummary(PipelineRule rule, Map map)
        {
            if (rule == null) return "—";

            string trigStr = rule.trigger?.mode == PipelineTriggerMode.Always
                ? "always"
                : ("≥ " + (rule.trigger?.count ?? 0));

            string areaStr = "anywhere";
            if (rule.source?.areaRef == AutomationAreaRef.Home)
            {
                areaStr = "home";
            }
            else if (rule.source?.areaRef == AutomationAreaRef.Base)
            {
                areaStr = "base (" + (rule.source?.radiusCells ?? 30) + " cells)";
            }
            else if (rule.source?.areaRef == AutomationAreaRef.Area)
            {
                areaStr = !string.IsNullOrEmpty(rule.source?.areaLabel) ? rule.source.areaLabel : "area";
            }
            else if (rule.source?.areaRef == AutomationAreaRef.Zone)
            {
                Zone z = null;
                if (map?.zoneManager?.AllZones != null)
                {
                    for (int i = 0; i < map.zoneManager.AllZones.Count; i++)
                    {
                        if (map.zoneManager.AllZones[i].ID == rule.source.zoneId)
                        {
                            z = map.zoneManager.AllZones[i];
                            break;
                        }
                    }
                }
                areaStr = z != null ? z.label : ("zone #" + rule.source.zoneId);
            }

            return trigStr + " · " + areaStr + " · ≤" + rule.limitPerPass;
        }

        private static void ApplyDefaultActionForSelector(PipelineRule rule, string selectorType)
        {
            if (rule == null) return;
            if (selectorType == "plantsMature" || selectorType == "plantsClearArea")
            {
                rule.action.designationDefName = "CutPlant";
            }
            else if (selectorType == "plantsHarvestable")
            {
                rule.action.designationDefName = "HarvestPlant";
            }
            else if (selectorType == "zoneEmptyCells")
            {
                rule.action.designationDefName = "Monitor";
            }
            else if (selectorType == "oreVeins")
            {
                rule.action.designationDefName = "Mine";
            }
            else if (selectorType == "stoneChunks")
            {
                rule.action.designationDefName = "Haul";
            }
            else if (selectorType == "deconstructRuins")
            {
                rule.action.designationDefName = "Deconstruct";
            }
            else if (selectorType == "animalsWild")
            {
                rule.action.designationDefName = "Hunt";
            }
        }

        private static string GetThingDefDisplayLabel(string defName)
        {
            if (string.IsNullOrWhiteSpace(defName)) return "(not set)";
            if (GoalOps.IsFoodResource(defName)) return "Food (all)";
            ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(defName.Trim());
            return def != null ? def.LabelCap.ToString() : defName;
        }

        private static List<ThingDef> SearchDefs(string query, string curSelector)
        {
            var list = new List<ThingDef>();
            List<ThingDef> all = DefDatabase<ThingDef>.AllDefsListForReading;
            if (all == null) return list;

            if (string.IsNullOrWhiteSpace(query))
            {
                for (int i = 0; i < PopularDefNames.Length; i++)
                {
                    ThingDef d = DefDatabase<ThingDef>.GetNamedSilentFail(PopularDefNames[i]);
                    if (d != null)
                    {
                        list.Add(d);
                    }
                }
                return list;
            }

            for (int i = 0; i < all.Count && list.Count < 6; i++)
            {
                ThingDef d = all[i];
                if (d == null || !IsDefSelectable(d, curSelector)) continue;

                string label = d.label;
                if ((!string.IsNullOrEmpty(label) && label.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                    || (d.defName != null && d.defName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    list.Add(d);
                }
            }
            return list;
        }

        private static bool IsDefSelectable(ThingDef def, string selectorType)
        {
            if (def == null) return false;
            if (selectorType == "zoneEmptyCells")
            {
                return def.plant != null && def.plant.Sowable;
            }
            return def.category == ThingCategory.Item;
        }

        private void SelectRuleFromLog(string logText, AutomationsComponent comp)
        {
            if (string.IsNullOrWhiteSpace(logText) || comp.rules == null) return;
            for (int i = 0; i < comp.rules.Count; i++)
            {
                PipelineRule r = comp.rules[i];
                if (r == null) continue;
                bool matchName = !string.IsNullOrEmpty(r.name) && logText.IndexOf(r.name, StringComparison.OrdinalIgnoreCase) >= 0;
                bool matchSel = !string.IsNullOrEmpty(r.source?.selectorType) && logText.IndexOf(r.source.selectorType, StringComparison.OrdinalIgnoreCase) >= 0;
                if (matchName || matchSel)
                {
                    _currentTab = AutomationsUiHelpers.TabForSelector(r.source?.selectorType);
                    _selectedId = r.id;
                    _lastPreview = null;
                    return;
                }
            }
        }
    }
}
