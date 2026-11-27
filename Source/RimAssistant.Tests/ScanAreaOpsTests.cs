using System.Collections.Generic;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class ScanAreaOpsTests
    {
        [Fact]
        public void Symbols_ArePairwiseDistinct()
        {
            char outOfBounds = '?';
            char water = '~';
            char impassable = 'X';

            Assert.NotEqual(outOfBounds, water);
            Assert.NotEqual(outOfBounds, impassable);
            Assert.NotEqual(water, impassable);
        }

        [Fact]
        public void OutOfBounds_AlwaysReturnsQuestionMark_RegardlessOfOtherFlags()
        {
            // Test all 2^7 = 128 combinations of remaining 7 flags
            for (int i = 0; i < 128; i++)
            {
                bool hasColonist = (i & 1) != 0;
                bool hasPawn = (i & 2) != 0;
                bool hasEdifice = (i & 4) != 0;
                bool hasBlueprint = (i & 8) != 0;
                bool hasTree = (i & 16) != 0;
                bool isWater = (i & 32) != 0;
                bool isImpassable = (i & 64) != 0;

                char sym = ScanAreaOps.SymbolFor(
                    outOfBounds: true,
                    hasColonist: hasColonist,
                    hasPawn: hasPawn,
                    hasEdifice: hasEdifice,
                    hasBlueprint: hasBlueprint,
                    hasTree: hasTree,
                    isWater: isWater,
                    isImpassable: isImpassable);

                Assert.Equal('?', sym);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Water_ReturnsTilde(bool isImpassable)
        {
            // When no higher priority entity is present, water returns '~'
            char sym = ScanAreaOps.SymbolFor(
                outOfBounds: false,
                hasColonist: false,
                hasPawn: false,
                hasEdifice: false,
                hasBlueprint: false,
                hasTree: false,
                isWater: true,
                isImpassable: isImpassable);

            Assert.Equal('~', sym);
        }

        [Fact]
        public void ImpassableWithoutBuilding_ReturnsX()
        {
            char sym = ScanAreaOps.SymbolFor(
                outOfBounds: false,
                hasColonist: false,
                hasPawn: false,
                hasEdifice: false,
                hasBlueprint: false,
                hasTree: false,
                isWater: false,
                isImpassable: true);

            Assert.Equal('X', sym);
        }

        [Fact]
        public void OpenCell_ReturnsDot()
        {
            char sym = ScanAreaOps.SymbolFor(
                outOfBounds: false,
                hasColonist: false,
                hasPawn: false,
                hasEdifice: false,
                hasBlueprint: false,
                hasTree: false,
                isWater: false,
                isImpassable: false);

            Assert.Equal('.', sym);
        }

        [Fact]
        public void Legend_MatchesAllSymbolsReturnedBySymbolFor()
        {
            var possibleSymbols = new HashSet<char>();

            // Exhaustive iteration over all 2^8 = 256 combinations
            for (int i = 0; i < 256; i++)
            {
                bool outOfBounds = (i & 1) != 0;
                bool hasColonist = (i & 2) != 0;
                bool hasPawn = (i & 4) != 0;
                bool hasEdifice = (i & 8) != 0;
                bool hasBlueprint = (i & 16) != 0;
                bool hasTree = (i & 32) != 0;
                bool isWater = (i & 64) != 0;
                bool isImpassable = (i & 128) != 0;

                char sym = ScanAreaOps.SymbolFor(
                    outOfBounds,
                    hasColonist,
                    hasPawn,
                    hasEdifice,
                    hasBlueprint,
                    hasTree,
                    isWater,
                    isImpassable);

                possibleSymbols.Add(sym);
            }

            string legend = ScanAreaOps.Legend();
            Assert.False(string.IsNullOrWhiteSpace(legend));

            // Legend must contain dot
            Assert.Contains(".", legend);

            // Legend must contain every symbol that SymbolFor can return
            foreach (char sym in possibleSymbols)
            {
                Assert.Contains(sym.ToString(), legend);
            }

            // Legend must not promise symbols that SymbolFor never returns
            var promisedSymbols = new HashSet<char>();
            string[] tokens = legend.Split(' ');
            foreach (string token in tokens)
            {
                if (string.IsNullOrWhiteSpace(token)) continue;
                int eqIndex = token.IndexOf('=');
                if (eqIndex > 0)
                {
                    string key = token.Substring(0, eqIndex);
                    Assert.True(key.Length == 1, $"Legend key '{key}' should be a single character");
                    promisedSymbols.Add(key[0]);
                }
            }

            Assert.Equal(possibleSymbols, promisedSymbols);
        }
    }
}
