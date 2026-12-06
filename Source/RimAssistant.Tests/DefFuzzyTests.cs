using System;
using System.Collections.Generic;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Unit tests for the pure-BCL DefFuzzy helper (linked directly into the test
    /// project; no Verse involved). Guards the did_you_mean suggestion semantics.
    /// </summary>
    public class DefFuzzyTests
    {
        private static readonly string[] Candidates =
        {
            "Autodoors", "Autopen", "Autocannon", "ElectricSmithing",
            "Make_BoltScrew", "Make_BoltRifle", "Stonecutting", "Tailoring",
        };

        [Fact]
        public void ExactMatchComesFirst()
        {
            var result = DefFuzzy.TopMatches("Tailoring", Candidates, 3);
            Assert.NotEmpty(result);
            Assert.Equal("Tailoring", result[0]);
        }

        [Fact]
        public void SuffixMatchBeatsFuzzyNoise()
        {
            // "BoltScre" is a broken def; the suffix candidate must lead.
            var result = DefFuzzy.TopMatches("BoltScre", Candidates, 3);
            Assert.NotEmpty(result);
            Assert.Equal("Make_BoltScrew", result[0]);
        }

        [Fact]
        public void NearMissSuggestsTheClosestDef()
        {
            // "Autodor" (missing trailing s) must suggest Autodoors first.
            var result = DefFuzzy.TopMatches("Autodor", Candidates, 3);
            Assert.NotEmpty(result);
            Assert.Equal("Autodoors", result[0]);
        }

        [Fact]
        public void CaseInsensitiveMatching()
        {
            var result = DefFuzzy.TopMatches("autodoors", Candidates, 1);
            Assert.Equal(new[] { "Autodoors" }, result);
        }

        [Fact]
        public void RespectsCountLimit()
        {
            var result = DefFuzzy.TopMatches("auto", Candidates, 2);
            Assert.True(result.Count <= 2);
            Assert.Contains("Autodoors", result);
        }

        [Fact]
        public void GarbageQueryReturnsEmpty()
        {
            var result = DefFuzzy.TopMatches("zzzzqqqqxxxxvvvvwwww", Candidates, 3);
            Assert.Empty(result);
        }

        [Fact]
        public void NullAndEmptyInputsDoNotThrow()
        {
            Assert.Empty(DefFuzzy.TopMatches(null, Candidates));
            Assert.Empty(DefFuzzy.TopMatches("   ", Candidates));
            Assert.Empty(DefFuzzy.TopMatches("auto", null));
            Assert.Empty(DefFuzzy.TopMatches("auto", Candidates, 0));
            Assert.Empty(DefFuzzy.TopMatches("auto", new List<string>()));
        }

        [Fact]
        public void VeryLongQueryDoesNotThrow()
        {
            var longQuery = new string('a', 5000);
            Assert.Empty(DefFuzzy.TopMatches(longQuery, Candidates, 3));
        }

        [Fact]
        public void DeterministicOrderForEqualScores()
        {
            var candidates = new[] { "Zeta", "Alpha", "Beta" };
            var first = DefFuzzy.TopMatches("eta", candidates, 3);
            var second = DefFuzzy.TopMatches("eta", candidates, 3);
            Assert.Equal(first, second);
        }

        [Fact]
        public void QueryMatchesPrefixAndSuffixContainment()
        {
            Assert.Equal(new[] { "TableButcher", "ButcherSpot" }, DefFuzzy.TopMatches("butcher", new[] { "TableButcher", "ButcherSpot", "PodLauncher", "Armchair" }, 4));
        }

        [Fact]
        public void MultiTokenQueryMatchesCandidateWords()
        {
            var candidates = new[] { "TableButcher", "ButcherSpot", "PodLauncher", "Armchair" };
            var result = DefFuzzy.TopMatches("butcher spot", candidates, 4);
            Assert.NotEmpty(result);
            Assert.Equal("ButcherSpot", result[0]);
        }

        [Fact]
        public void SingleTokenSpotMatchesSuffix()
        {
            var candidates = new[] { "TableButcher", "ButcherSpot", "PodLauncher", "Armchair" };
            var result = DefFuzzy.TopMatches("spot", candidates, 4);
            Assert.Contains("ButcherSpot", result);
            Assert.Equal("ButcherSpot", result[0]);
        }

        [Fact]
        public void UppercaseQueryPreservesContainmentRanking()
        {
            var candidates = new[] { "TableButcher", "ButcherSpot", "PodLauncher", "Armchair" };
            var result = DefFuzzy.TopMatches("BUTCHER", candidates, 4);
            Assert.Equal(new[] { "TableButcher", "ButcherSpot" }, result);
        }

        [Fact]
        public void ContainmentLayerSuppressesFuzzyNoise()
        {
            var candidates = new[] { "TableButcher", "ButcherSpot", "PodLauncher", "Armchair" };
            var result = DefFuzzy.TopMatches("butcher", candidates, 4);
            Assert.Equal(2, result.Count);
            Assert.DoesNotContain("PodLauncher", result);
        }

        [Fact]
        public void FuzzyLayerActiveWhenContainmentIsEmpty()
        {
            var result = DefFuzzy.TopMatches("autodir", Candidates, 3);
            Assert.NotEmpty(result);
            Assert.Equal("Autodoors", result[0]);
        }

        [Fact]
        public void DeterministicOrderForEqualScoresInContainmentBucket()
        {
            var candidates = new[] { "PreMidPostB", "PreMidPostA" };
            var first = DefFuzzy.TopMatches("Mid", candidates, 2);
            var second = DefFuzzy.TopMatches("Mid", candidates, 2);
            Assert.Equal(first, second);
        }
    }
}
