using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using RimAssistant.Automations;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Semantics of <see cref="CleanupPolicy"/> for the designation-cleanup gate
    /// <see cref="AutomationOps.ShouldCleanRuleDesignations(bool, CleanupPolicy)"/>.
    ///
    /// Honest contract, pinned here deliberately:
    /// - dryRun (preview) passes NEVER clean designations, whatever the policy value is;
    /// - the only policy that cleans is OwnOnly, and it only ever prunes the rule's OWN records
    ///   (rule.ownThings / rule.ownCells) — foreign designations are never enumerated
    ///   (see AutomationsComponent_ContainsRequiredPersistenceAndNoForeignDesignations);
    /// - None never cleans;
    /// - there is NO "Always" and NO "Never" member in this enum. The policy surface at every
    ///   boundary (JSON API, propose_rule tool, XML templates, Automations tab UI, save round-trip)
    ///   is exactly own_only / none, and unknown or out-of-range values never clean.
    ///
    /// This file is a ratchet: adding a new CleanupPolicy member makes
    /// <see cref="CleanupPolicy_DeclaredMembers_AreOwnOnlyAndNone"/> and
    /// <see cref="ShouldCleanRuleDesignations_DeclaredSurface_OnlyOwnOnlyCleansInLivePass"/> fail on
    /// purpose, forcing the author to state the new semantics and to wire the member into ALL the
    /// boundaries listed in the failure message before the test is updated.
    /// </summary>
    public class CleanupPolicySemanticsTests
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

        private const string AddMemberHint =
            "A new CleanupPolicy member must be given explicit semantics and wired into every boundary "
          + "before this pin is updated: AutomationOps.TryParsePipelineProposal (cleanup parsing), "
          + "AutomationTemplates XML cleanup attribute, AutomationMigration, MainTabWindow_Automations "
          + "cleanup buttons, and the /api/v1/automations snapshot ternary in AgentHttpServer "
          + "(it maps anything that is not None to \"own_only\").";

        // ------------------------------------------------------------------ enum surface

        [Fact]
        public void CleanupPolicy_DeclaredMembers_AreOwnOnlyAndNone()
        {
            string declared = string.Join(", ",
                Enum.GetNames(typeof(CleanupPolicy)).OrderBy(n => n, StringComparer.Ordinal));

            Assert.True(declared == "None, OwnOnly",
                $"CleanupPolicy declares '{declared}', expected 'None, OwnOnly'. " + AddMemberHint);
        }

        [Theory]
        [InlineData("Always")]
        [InlineData("Never")]
        public void CleanupPolicy_HasNoAlwaysAndNoNever_MemberAbsentByName(string memberName)
        {
            Assert.DoesNotContain(memberName, Enum.GetNames(typeof(CleanupPolicy)));
        }

        // ------------------------------------------------------------------ predicate truth table

        [Fact]
        public void ShouldCleanRuleDesignations_DeclaredSurface_OnlyOwnOnlyCleansInLivePass()
        {
            var offenders = new List<string>();

            foreach (CleanupPolicy policy in Enum.GetValues(typeof(CleanupPolicy)))
            {
                bool expectedLive = policy == CleanupPolicy.OwnOnly;

                bool live = AutomationOps.ShouldCleanRuleDesignations(false, policy);
                bool dryRun = AutomationOps.ShouldCleanRuleDesignations(true, policy);
                bool liveNullable = AutomationOps.ShouldCleanRuleDesignations(false, (CleanupPolicy?)policy);
                bool dryRunNullable = AutomationOps.ShouldCleanRuleDesignations(true, (CleanupPolicy?)policy);

                if (live != expectedLive)
                {
                    offenders.Add($"{policy}: live cleanup = {live}, expected {expectedLive}");
                }

                if (dryRun)
                {
                    offenders.Add($"{policy}: dryRun pass would clean — preview must stay immutable");
                }

                if (liveNullable != live || dryRunNullable != dryRun)
                {
                    offenders.Add($"{policy}: nullable overload disagrees with the value overload");
                }
            }

            Assert.True(offenders.Count == 0,
                string.Join("; ", offenders) + ". " + AddMemberHint);
        }

        [Theory]
        [InlineData((CleanupPolicy)2)]
        [InlineData((CleanupPolicy)3)]
        [InlineData((CleanupPolicy)(-1))]
        [InlineData((CleanupPolicy)99)]
        public void ShouldCleanRuleDesignations_UndeclaredPolicyValue_NeverCleans(CleanupPolicy policy)
        {
            // A hypothetical "Always"/"Never"-like value (or garbage from a hand-edited save) must
            // never silently start removing designations: the gate is an allow-list on OwnOnly.
            Assert.False(AutomationOps.ShouldCleanRuleDesignations(false, policy));
            Assert.False(AutomationOps.ShouldCleanRuleDesignations(true, policy));
            Assert.False(AutomationOps.ShouldCleanRuleDesignations(false, (CleanupPolicy?)policy));
            Assert.False(AutomationOps.ShouldCleanRuleDesignations(true, (CleanupPolicy?)policy));
        }

        [Theory]
        [InlineData(true, CleanupPolicy.OwnOnly)]
        [InlineData(true, CleanupPolicy.None)]
        public void ShouldCleanRuleDesignations_DryRunNeverCleans(bool dryRun, CleanupPolicy policy)
        {
            Assert.True(dryRun, "guard: this theory is about dryRun passes");
            Assert.False(AutomationOps.ShouldCleanRuleDesignations(dryRun, policy));
            Assert.False(AutomationOps.ShouldCleanRuleDesignations(dryRun, (CleanupPolicy?)policy));
        }

        // ------------------------------------------------------------------ API/tool boundary

        private static JObject ProposalWithCleanup(string cleanup)
        {
            return JObject.Parse(@"{
                ""trigger"": { ""mode"": ""stock"", ""count"": 100 },
                ""source"": { ""selector"": ""plantsMature"" },
                ""action"": { ""designation"": ""CutPlant"", ""cleanup"": """ + cleanup + @""" }
            }");
        }

        [Theory]
        [InlineData("own_only", CleanupPolicy.OwnOnly)]
        [InlineData("none", CleanupPolicy.None)]
        [InlineData("OWN_ONLY", CleanupPolicy.OwnOnly)]
        [InlineData("None", CleanupPolicy.None)]
        public void TryParsePipelineProposal_AcceptsOnlyTheTwoDeclaredCleanupValues(string cleanup, CleanupPolicy expected)
        {
            bool ok = AutomationOps.TryParsePipelineProposal(ProposalWithCleanup(cleanup), out var proposal, out string error);

            Assert.True(ok, error);
            Assert.Equal(expected, proposal.action.cleanup);
        }

        [Theory]
        [InlineData("always")]
        [InlineData("Always")]
        [InlineData("never")]
        [InlineData("Never")]
        [InlineData("all")]
        [InlineData("own")]
        public void TryParsePipelineProposal_CleanupOutsideOwnOnlyNone_RejectedWithFixedText(string cleanup)
        {
            bool ok = AutomationOps.TryParsePipelineProposal(ProposalWithCleanup(cleanup), out var proposal, out string error);

            Assert.False(ok);
            Assert.Null(proposal);
            string canonical = cleanup.Trim().ToLowerInvariant();
            Assert.Equal($"invalid cleanup '{canonical}': must be one of own_only, none", error);
        }

        [Fact]
        public void TryParsePipelineProposal_OmittedCleanup_DefaultsToOwnOnly()
        {
            var json = JObject.Parse(@"{
                ""trigger"": { ""mode"": ""stock"", ""count"": 100 },
                ""source"": { ""selector"": ""plantsMature"" },
                ""action"": { ""designation"": ""CutPlant"" }
            }");

            bool ok = AutomationOps.TryParsePipelineProposal(json, out var proposal, out string error);

            Assert.True(ok, error);
            Assert.Equal(CleanupPolicy.OwnOnly, proposal.action.cleanup);
        }

        // ------------------------------------------------------------------ production source gates

        [Fact]
        public void ProdCode_ReferencesNoCleanupPolicyMemberBeyondOwnOnlyAndNone()
        {
            var files = new List<string>
            {
                Path.Combine(SourceDir, "Automations", "PipelineRule.cs"),
                Path.Combine(SourceDir, "Automations", "AutomationOps.cs"),
                Path.Combine(SourceDir, "Automations", "AutomationTemplates.cs"),
                Path.Combine(SourceDir, "Automations", "AutomationMigration.cs"),
                Path.Combine(SourceDir, "Automations", "AutomationsComponent.cs"),
                Path.Combine(SourceDir, "Automations", "GoalOps.cs"),
                Path.Combine(SourceDir, "UI", "MainTabWindow_Automations.cs"),
                Path.Combine(SourceDir, "Core", "AgentHttpServer.cs"),
            };

            var offenders = new List<string>();
            foreach (string file in files)
            {
                Assert.True(File.Exists(file), "missing source file " + file);
                foreach (Match m in Regex.Matches(File.ReadAllText(file), @"CleanupPolicy\.(\w+)"))
                {
                    string member = m.Groups[1].Value;
                    if (member != nameof(CleanupPolicy.OwnOnly) && member != nameof(CleanupPolicy.None))
                    {
                        offenders.Add($"{Path.GetFileName(file)}: CleanupPolicy.{member}");
                    }
                }
            }

            Assert.True(offenders.Count == 0,
                "prod code references undeclared cleanup policies: " + string.Join(", ", offenders) + ". " + AddMemberHint);
        }

        [Fact]
        public void CleanupEngine_CleansOnlyOwnRecords_AndNeverEnumeratesForeignDesignations()
        {
            string comp = File.ReadAllText(Path.Combine(SourceDir, "Automations", "AutomationsComponent.cs"));

            // Every designation-manager access is a point lookup, never an enumeration of the map's
            // designation list — so an "Always" policy cannot be smuggled in as foreign cleanup.
            int lookups = CountOccurrences(comp, "designationManager.DesignationOn(")
                        + CountOccurrences(comp, "designationManager.DesignationAt(");
            int total = CountOccurrences(comp, "designationManager.");
            Assert.True(lookups == total,
                $"designationManager is used {total} times but only {lookups} are DesignationOn/DesignationAt lookups");

            Assert.DoesNotContain("AllDesignations", comp);
            Assert.DoesNotContain("RemoveAllDesignations", comp);

            string cleanBody = MethodBody(comp, "private static void CleanRuleDesignations");
            Assert.Contains("rule.dryRun", cleanBody);       // belt-and-braces: preview never cleans
            Assert.Contains("rule.ownThings", cleanBody);    // own things only
            Assert.Contains("rule.ownCells", cleanBody);     // own cells only
            Assert.Contains("CleanOwnThingDesignations", cleanBody);
            Assert.Contains("CleanOwnCellDesignations", cleanBody);
        }

        [Fact]
        public void AutomationsTab_OffersOnlyOwnOnlyAndNoneCleanupChoices()
        {
            string ui = File.ReadAllText(Path.Combine(SourceDir, "UI", "MainTabWindow_Automations.cs"));

            Assert.Contains("CleanupPolicy.OwnOnly", ui);
            Assert.Contains("CleanupPolicy.None", ui);
            Assert.DoesNotContain("CleanupPolicy.Always", ui);
            Assert.DoesNotContain("CleanupPolicy.Never", ui);
            Assert.Contains("clean own", ui);
            Assert.Contains("don't touch", ui);
        }

        [Fact]
        public void AutomationsSnapshot_MapsCleanupByNoneTernary_AndMustStayInSync()
        {
            string server = File.ReadAllText(Path.Combine(SourceDir, "Core", "AgentHttpServer.cs"));

            // The snapshot collapses every non-None value to "own_only". If a third policy is ever
            // added, this mapping reports it dishonestly — hence the pin.
            int ternaries = CountOccurrences(server, "== CleanupPolicy.None ? \"none\" : \"own_only\"");
            Assert.True(ternaries >= 2,
                $"expected pending+rule cleanup mapping in /api/v1/automations snapshot, found {ternaries}. " + AddMemberHint);
        }

        // ------------------------------------------------------------------ helpers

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

        /// <summary>Returns the brace-balanced body of the first method matching the signature.</summary>
        private static string MethodBody(string text, string signature)
        {
            int at = text.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, "method not found in source: " + signature);

            int open = text.IndexOf('{', at);
            int depth = 0;
            for (int i = open; i < text.Length; i++)
            {
                if (text[i] == '{') depth++;
                else if (text[i] == '}' && --depth == 0)
                {
                    return text.Substring(open, i - open + 1);
                }
            }

            throw new InvalidDataException("unbalanced method body for " + signature);
        }
    }
}
