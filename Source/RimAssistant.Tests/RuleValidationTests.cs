using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using RimAssistant.Automations;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Unit tests for <see cref="RuleValidation"/> — the single source of truth for the
    /// "selector + action" pair of a colony automation rule, shared by the HTTP API
    /// (POST /api/v1/automations), the propose_rule tool and the Automations tab UI.
    /// The error strings below are pinned verbatim because they are part of the public API contract.
    /// </summary>
    public class RuleValidationTests
    {
        private const string SelectorList = "plantsHarvestable, plantsMature, plantsClearArea, zoneEmptyCells, oreVeins, stoneChunks, deconstructRuins, animalsWild";
        private const string ActionList = "CutPlant, HarvestPlant, Mine, Haul, Deconstruct, Monitor, Hunt";

        // ------------------------------------------------------------------ valid pairs

        [Theory]
        [InlineData("plantsHarvestable", "HarvestPlant")]
        [InlineData("plantsMature", "CutPlant")]
        [InlineData("plantsClearArea", "CutPlant")]
        [InlineData("zoneEmptyCells", "Monitor")]
        [InlineData("oreVeins", "Mine")]
        [InlineData("stoneChunks", "Haul")]
        [InlineData("deconstructRuins", "Deconstruct")]
        [InlineData("animalsWild", "Hunt")]
        [InlineData("plantsMature", "HarvestPlant")]
        [InlineData("plantsHarvestable", "Monitor")]
        public void Validate_KnownSelectorWithAllowedAction_Passes(string selector, string action)
        {
            Assert.True(RuleValidation.Validate(selector, action, out string error));
            Assert.Null(error);
            Assert.True(RuleValidation.IsValid(selector, action));
        }

        [Fact]
        public void Validate_IsWhitelistOnBothHalves_NotASelectorActionMatrix()
        {
            // The engine (AutomationsComponent.RunPass) gates the action against the action
            // whitelist and the selector against the selector registry, independently of each other.
            // The validator must not invent a stricter pair matrix, otherwise UI and API would
            // reject rules that the engine would happily run.
            foreach (string selector in SelectorOps.KnownSelectors)
            {
                foreach (string action in SelectorOps.AllowedActions)
                {
                    Assert.True(RuleValidation.IsValid(selector, action),
                        $"{selector} + {action} must stay valid: SelectorOps/SelectorRegistry both accept it");
                }
            }
        }

        [Fact]
        public void Validate_AgreeWithSelectorOpsPredicates_OnKnownAndDeadInput()
        {
            string[] deadSelectors = { "", "   ", null, "plants", "plantsHarvest", "zone_full", "animalsTame" };
            string[] deadActions = { "", "   ", null, "KillPawn", "Sow", "SmeltOre", "draft_pawn" };

            foreach (string selector in deadSelectors)
            {
                Assert.Equal(SelectorOps.IsKnownSelector(selector), RuleValidation.IsValid(selector, "CutPlant"));
            }

            foreach (string action in deadActions)
            {
                Assert.Equal(SelectorOps.IsAllowedAction(action), RuleValidation.IsValid("plantsMature", action));
            }
        }

        // ------------------------------------------------------------------ dead selector

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void Validate_MissingSelector_RejectedWithRequiredText(string selector)
        {
            Assert.False(RuleValidation.Validate(selector, "CutPlant", out string error));
            Assert.Equal($"source.selector is required: must be one of {SelectorList}", error);
        }

        [Theory]
        [InlineData("plantsHarvest")]
        [InlineData("plants")]
        [InlineData("bogusSelector")]
        [InlineData("KillPawn")]
        public void Validate_DeadSelector_RejectedWithNotAllowedText(string selector)
        {
            Assert.False(RuleValidation.Validate(selector, "CutPlant", out string error));
            Assert.Equal($"invalid selector '{selector}': must be one of {SelectorList}", error);
        }

        // ------------------------------------------------------------------ forbidden action

        [Theory]
        [InlineData("KillPawn")]
        [InlineData("killpawn")]
        [InlineData("Sow")]
        [InlineData("SmeltOre")]
        [InlineData("draft_pawn")]
        [InlineData("health")]
        public void Validate_ForbiddenAction_RejectedWithNotAllowedText(string action)
        {
            Assert.False(RuleValidation.Validate("plantsMature", action, out string error));
            Assert.Equal($"invalid designation '{action}': must be one of {ActionList}", error);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("  \t ")]
        public void Validate_MissingAction_RejectedWithRequiredText(string action)
        {
            Assert.False(RuleValidation.Validate("plantsMature", action, out string error));
            Assert.Equal($"action.designation is required: must be one of {ActionList}", error);
        }

        // ------------------------------------------------------------------ canonicalization & order

        [Theory]
        [InlineData("PLANTSMATURE", "plantsMature")]
        [InlineData(" plantsHarvestable ", "plantsHarvestable")]
        [InlineData("ANIMALSWILD", "animalsWild")]
        public void TryResolveSelector_ReturnsCanonicalSpelling(string input, string expected)
        {
            Assert.True(RuleValidation.TryResolveSelector(input, out string canonical, out string error));
            Assert.Null(error);
            Assert.Equal(expected, canonical);
        }

        [Theory]
        [InlineData("cutplant", "CutPlant")]
        [InlineData(" HARVESTPLANT ", "HarvestPlant")]
        [InlineData("hunt", "Hunt")]
        public void TryResolveAction_ReturnsCanonicalSpelling(string input, string expected)
        {
            Assert.True(RuleValidation.TryResolveAction(input, out string canonical, out string error));
            Assert.Null(error);
            Assert.Equal(expected, canonical);
        }

        [Fact]
        public void TryResolve_DeadInput_ReportsNullCanonical()
        {
            Assert.False(RuleValidation.TryResolveSelector("nope", out string selector, out _));
            Assert.Null(selector);

            Assert.False(RuleValidation.TryResolveAction("KillPawn", out string action, out _));
            Assert.Null(action);
        }

        [Fact]
        public void Validate_ReportsSelectorProblemBeforeActionProblem()
        {
            Assert.False(RuleValidation.Validate("nope", "KillPawn", out string error));
            Assert.StartsWith("invalid selector 'nope'", error);
        }

        // ------------------------------------------------------------------ parity with the API boundary

        private static JObject Payload(string selector, string designation)
        {
            return new JObject
            {
                ["trigger"] = new JObject { ["mode"] = "stock", ["count"] = 100 },
                ["source"] = new JObject { ["selector"] = selector },
                ["action"] = new JObject { ["designation"] = designation },
            };
        }

        [Theory]
        [InlineData("nope", "CutPlant")]
        [InlineData("", "CutPlant")]
        [InlineData("plantsMature", "KillPawn")]
        [InlineData("plantsMature", "")]
        public void ApiBoundary_And_Validator_ReturnTheSameErrorText(string selector, string designation)
        {
            bool apiOk = AutomationOps.TryParsePipelineProposal(Payload(selector, designation), out var proposal, out string apiError);
            bool uiOk = RuleValidation.Validate(selector, designation, out string uiError);

            Assert.False(apiOk);
            Assert.Null(proposal);
            Assert.False(uiOk);
            Assert.Equal(apiError, uiError);
        }

        [Fact]
        public void ApiBoundary_And_Validator_AgreeOnValidPair()
        {
            bool apiOk = AutomationOps.TryParsePipelineProposal(Payload("ANIMALSWILD", "hunt"), out var proposal, out string apiError);
            Assert.True(apiOk, apiError);
            Assert.Equal("animalsWild", proposal.source.selectorType);
            Assert.Equal("Hunt", proposal.action.designationDefName);
            Assert.True(RuleValidation.IsValid("ANIMALSWILD", "hunt"));
        }
    }

    /// <summary>
    /// Source gates: the API path and the Automations tab must both go through RuleValidation
    /// instead of keeping their own copy of the whitelist.
    /// </summary>
    public class RuleValidationSourceGateTests
    {
        private static readonly string RepoDir = FindRepoDir();
        private static readonly string SourceDir = Path.Combine(RepoDir, "Source");

        private static string FindRepoDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "Source")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "Defs")))
                {
                    return dir.FullName;
                }

                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Repo directory not found from " + AppContext.BaseDirectory);
        }

        [Fact]
        public void RuleValidation_IsPureHelper_AndLinkedIntoTestAssembly()
        {
            string path = Path.Combine(SourceDir, "Automations", "RuleValidation.cs");
            Assert.True(File.Exists(path), "RuleValidation.cs must exist at " + path);

            string content = File.ReadAllText(path);
            Assert.DoesNotContain("using Verse;", content);
            Assert.DoesNotContain("using RimWorld;", content);
            Assert.DoesNotContain("using UnityEngine;", content);

            string csproj = File.ReadAllText(Path.Combine(SourceDir, "RimAssistant.Tests", "RimAssistant.Tests.csproj"));
            Assert.Contains("<Compile Include=\"../Automations/RuleValidation.cs\"", csproj);
        }

        [Fact]
        public void AutomationOps_DelegatesSelectorAndActionValidation_ToRuleValidation()
        {
            string content = File.ReadAllText(Path.Combine(SourceDir, "Automations", "AutomationOps.cs"));

            Assert.Contains("RuleValidation.TryResolveSelector(", content);
            Assert.Contains("RuleValidation.TryResolveAction(", content);

            // no leftover copy of the whitelist walk inside the parser
            Assert.DoesNotContain("foreach (var s in SelectorOps.KnownSelectors)", content);
            Assert.DoesNotContain("foreach (var a in SelectorOps.AllowedActions)", content);
        }

        [Fact]
        public void AutomationsTab_UsesRuleValidation_ForCreateAndForRunPreview()
        {
            string content = File.ReadAllText(Path.Combine(SourceDir, "UI", "MainTabWindow_Automations.cs"));

            // create-from-blank, create-from-template, and the selected-rule editor
            int calls = CountOccurrences(content, "RuleValidation.Validate(");
            Assert.True(calls >= 3, $"expected >= 3 RuleValidation.Validate call sites in the Automations tab, found {calls}");

            // the action buttons must be gated by the same verdict
            int buttonsAt = content.IndexOf("Buttons \"Run Now\"", StringComparison.Ordinal);
            Assert.True(buttonsAt >= 0, "run/preview button block not found in the Automations tab source");
            string buttonsRegion = content.Substring(buttonsAt, content.IndexOf("// --- 6. Right sub-column", buttonsAt, StringComparison.Ordinal) - buttonsAt);

            Assert.Contains("comp.RunRuleNow(", buttonsRegion);
            Assert.Contains("comp.PreviewPass(", buttonsRegion);
            Assert.Contains("string.IsNullOrEmpty(_validationError)", buttonsRegion);
            Assert.Contains("GUI.color = Color.yellow", buttonsRegion);
            Assert.Contains("Widgets.Label", buttonsRegion);
            Assert.True(buttonsRegion.IndexOf("string.IsNullOrEmpty(_validationError)", StringComparison.Ordinal)
                      < buttonsRegion.IndexOf("comp.RunRuleNow(", StringComparison.Ordinal),
                "RunRuleNow must be called only inside the validation guard");
            Assert.True(buttonsRegion.IndexOf("string.IsNullOrEmpty(_validationError)", StringComparison.Ordinal)
                      < buttonsRegion.IndexOf("comp.PreviewPass(", StringComparison.Ordinal),
                "PreviewPass must be called only inside the validation guard");
        }

        private static int CountOccurrences(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                count++;
                at += needle.Length;
            }

            return count;
        }
    }
}
