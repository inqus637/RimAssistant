using System;
using System.IO;
using System.Linq;
using RimAssistant.Construction;
using Xunit;

namespace RimAssistant.Tests
{
    public class MaterialAvailabilityTests
    {
        private static readonly string RepoDir = FindRepoDir();
        private static readonly string SourcePath = Path.Combine(RepoDir, "Source", "Construction", "MaterialAvailability.cs");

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
        public void MaterialOnGround_AddAndDecide()
        {
            var tally = new MaterialTally();
            MaterialAvailabilityOps.Add(tally, "WoodLog", 75, inStorage: false);

            Assert.Equal(75, tally.Available["WoodLog"]);
            Assert.Equal(0, tally.InStorage["WoodLog"]);
            Assert.Equal(75, tally.OnGround["WoodLog"]);
            Assert.True(MaterialAvailabilityOps.HoldsInvariant(tally));
            Assert.True(tally.Has("WoodLog"));

            var decision = MaterialAvailabilityOps.Decide("WoodLog", 80, tally.GetInStorage("WoodLog"), tally.GetOnGround("WoodLog"));
            Assert.Equal(75, decision.Have);
            Assert.Equal(5, decision.Missing);
            Assert.Equal("materials short: WoodLog missing 5", decision.ShortageText);
            Assert.True(decision.OnlyOnGround);
        }

        [Fact]
        public void MaterialInStorage_Decide()
        {
            var tally = new MaterialTally();
            MaterialAvailabilityOps.Add(tally, "WoodLog", 75, inStorage: true);

            Assert.Equal(75, tally.Available["WoodLog"]);
            Assert.Equal(75, tally.InStorage["WoodLog"]);
            Assert.Equal(0, tally.OnGround["WoodLog"]);
            Assert.True(MaterialAvailabilityOps.HoldsInvariant(tally));

            var decision = MaterialAvailabilityOps.Decide("WoodLog", 50, tally.GetInStorage("WoodLog"), tally.GetOnGround("WoodLog"));
            Assert.Equal(75, decision.Have);
            Assert.Equal(0, decision.Missing);
            Assert.Null(decision.ShortageText);
            Assert.Null(decision.GroundText);
            Assert.False(decision.OnlyOnGround);
            Assert.False(decision.PartlyOnGround);
        }

        [Fact]
        public void MaterialNowhere_Decide()
        {
            var tally = new MaterialTally();
            Assert.Equal(0, tally.GetAvailable("WoodLog"));
            Assert.Equal(0, tally.GetInStorage("WoodLog"));
            Assert.Equal(0, tally.GetOnGround("WoodLog"));
            Assert.False(tally.Has("WoodLog"));

            var decision = MaterialAvailabilityOps.Decide("WoodLog", 115, 0, 0);
            Assert.Equal(0, decision.Have);
            Assert.Equal(115, decision.Missing);
            Assert.Equal("materials short: WoodLog missing 115", decision.ShortageText);
            Assert.False(decision.OnlyOnGround);
        }

        [Fact]
        public void DeficitCalculatedFromFullSum()
        {
            // inStorage 20 + onGround 100, needed 115 -> Have==120, Missing==0, ShortageText==null, GroundText!=null (the material is partly on the ground and there is enough of it)
            var decision = MaterialAvailabilityOps.Decide("WoodLog", 115, inStorage: 20, onGround: 100);
            Assert.Equal(120, decision.Have);
            Assert.Equal(0, decision.Missing);
            Assert.Null(decision.ShortageText);
            Assert.NotNull(decision.GroundText);
            Assert.Equal("materials on the map outside storage: WoodLog 100; call haul_items", decision.GroundText);
            Assert.False(decision.OnlyOnGround);
            Assert.True(decision.PartlyOnGround);
        }

        [Fact]
        public void CountsTowardAvailability_Flags()
        {
            Assert.True(MaterialAvailabilityOps.CountsTowardAvailability(
                spawned: true,
                forbiddenForPlayer: false,
                burning: false,
                blueprintOrFrame: false,
                corpse: false,
                categoryIsItem: true));

            Assert.False(MaterialAvailabilityOps.CountsTowardAvailability(
                spawned: true,
                forbiddenForPlayer: true,
                burning: false,
                blueprintOrFrame: false,
                corpse: false,
                categoryIsItem: true));

            Assert.False(MaterialAvailabilityOps.CountsTowardAvailability(
                spawned: false,
                forbiddenForPlayer: false,
                burning: false,
                blueprintOrFrame: false,
                corpse: false,
                categoryIsItem: true));

            Assert.False(MaterialAvailabilityOps.CountsTowardAvailability(
                spawned: true,
                forbiddenForPlayer: false,
                burning: true,
                blueprintOrFrame: false,
                corpse: false,
                categoryIsItem: true));

            Assert.False(MaterialAvailabilityOps.CountsTowardAvailability(
                spawned: true,
                forbiddenForPlayer: false,
                burning: false,
                blueprintOrFrame: true,
                corpse: false,
                categoryIsItem: true));

            Assert.False(MaterialAvailabilityOps.CountsTowardAvailability(
                spawned: true,
                forbiddenForPlayer: false,
                burning: false,
                blueprintOrFrame: false,
                corpse: true,
                categoryIsItem: true));

            Assert.False(MaterialAvailabilityOps.CountsTowardAvailability(
                spawned: true,
                forbiddenForPlayer: false,
                burning: false,
                blueprintOrFrame: false,
                corpse: false,
                categoryIsItem: false));
        }

        [Fact]
        public void FormattingFunctions_ReturnExpectedStrings()
        {
            Assert.Equal("haul 7 items (call haul_items)", MaterialAvailabilityOps.FormatHaulPrep(7));
            Assert.Equal("materials short: Steel missing 10", MaterialAvailabilityOps.FormatShortage("Steel", 10));
            Assert.Equal("materials on the map outside storage: WoodLog 40; call haul_items", MaterialAvailabilityOps.FormatGroundHint("WoodLog", 40));
            Assert.Equal("stuff", MaterialAvailabilityOps.StuffPlaceholderDef);
            Assert.Equal("stuff is on the map outside storage; colonists will haul it (call haul_items to speed it up)", MaterialAvailabilityOps.StuffOnMapNote);
        }

        [Fact]
        public void Add_IgnoresNullOrEmptyDefAndNonPositiveStackCount()
        {
            var tally = new MaterialTally();
            MaterialAvailabilityOps.Add(tally, null, 10, true);
            MaterialAvailabilityOps.Add(tally, "", 10, true);
            MaterialAvailabilityOps.Add(tally, "WoodLog", 0, true);
            MaterialAvailabilityOps.Add(tally, "WoodLog", -5, true);

            Assert.False(tally.Has("WoodLog"));
            Assert.Empty(tally.Available);
            Assert.Empty(tally.InStorage);
            Assert.Empty(tally.OnGround);
        }

        [Fact]
        public void EnsureAligned_CreatesMissingKeysWithZero()
        {
            var tally = new MaterialTally();
            tally.Available["Steel"] = 10;
            tally.InStorage["WoodLog"] = 20;
            tally.OnGround["Plasteel"] = 30;

            MaterialAvailabilityOps.EnsureAligned(tally);

            Assert.Equal(0, tally.InStorage["Steel"]);
            Assert.Equal(0, tally.OnGround["Steel"]);

            Assert.Equal(0, tally.Available["WoodLog"]);
            Assert.Equal(0, tally.OnGround["WoodLog"]);

            Assert.Equal(0, tally.Available["Plasteel"]);
            Assert.Equal(0, tally.InStorage["Plasteel"]);
        }

        [Fact]
        public void AddOption_InconsistentNumbers_PreservesInvariant()
        {
            var tally = new MaterialTally();
            // Given available 50 != inStorage(20) + onGround(100) = 120 -> available becomes 120
            MaterialAvailabilityOps.AddOption(tally, "WoodLog", available: 50, inStorage: 20, onGround: 100);

            Assert.Equal(120, tally.GetAvailable("WoodLog"));
            Assert.Equal(20, tally.GetInStorage("WoodLog"));
            Assert.Equal(100, tally.GetOnGround("WoodLog"));
            Assert.True(MaterialAvailabilityOps.HoldsInvariant(tally));
        }

        [Fact]
        public void SourceGate_MaterialAvailability_ContainsOnlyAllowedUsingsAndNoForbiddenTokens()
        {
            Assert.True(File.Exists(SourcePath), "MaterialAvailability.cs must exist at " + SourcePath);
            string source = File.ReadAllText(SourcePath);

            var lines = source.Split('\n');
            var usingLines = lines
                .Select(l => l.Trim())
                .Where(l => l.StartsWith("using ") && l.EndsWith(";"))
                .ToList();

            var allowedUsings = new[]
            {
                "using System;",
                "using System.Collections.Generic;"
            };

            Assert.NotEmpty(usingLines);
            foreach (var u in usingLines)
            {
                Assert.Contains(u, allowedUsings);
            }

            Assert.DoesNotContain("Verse", source);
            Assert.DoesNotContain("RimWorld", source);
            Assert.DoesNotContain("Newtonsoft", source);
            Assert.DoesNotContain("StoreUtility", source);
        }

        [Fact]
        public void StuffMatchesBuildable_MatchingCategories_ReturnsTrue()
        {
            Assert.True(MaterialAvailabilityOps.StuffMatchesBuildable(
                new[] { "Metallic", "Woody", "Stony" },
                new[] { "Woody" }));
        }

        [Fact]
        public void StuffMatchesBuildable_DisjointCategories_ReturnsFalse()
        {
            Assert.False(MaterialAvailabilityOps.StuffMatchesBuildable(
                new[] { "Metallic", "Woody", "Stony" },
                new[] { "Fabric" }));
        }

        [Fact]
        public void StuffMatchesBuildable_NullOrEmptyInputs_ReturnsFalse()
        {
            var valid = new[] { "Woody" };
            var nullElements = new string[] { null, "" };

            // null list
            Assert.False(MaterialAvailabilityOps.StuffMatchesBuildable(null, valid));
            Assert.False(MaterialAvailabilityOps.StuffMatchesBuildable(valid, null));
            Assert.False(MaterialAvailabilityOps.StuffMatchesBuildable(null, null));

            // empty list
            Assert.False(MaterialAvailabilityOps.StuffMatchesBuildable(new string[0], valid));
            Assert.False(MaterialAvailabilityOps.StuffMatchesBuildable(valid, new string[0]));
            Assert.False(MaterialAvailabilityOps.StuffMatchesBuildable(new string[0], new string[0]));

            // list with only null or empty strings
            Assert.False(MaterialAvailabilityOps.StuffMatchesBuildable(nullElements, valid));
            Assert.False(MaterialAvailabilityOps.StuffMatchesBuildable(valid, nullElements));
            Assert.False(MaterialAvailabilityOps.StuffMatchesBuildable(nullElements, nullElements));
        }

        [Fact]
        public void StuffMatchesBuildable_DuplicatesOrderAndExtraCategories_ReturnsTrue()
        {
            var buildable = new[] { "Woody", "Stony", "Woody", "Metallic" };
            var stuff = new[] { "Fabric", "Woody", "Leathery", "Woody" };

            Assert.True(MaterialAvailabilityOps.StuffMatchesBuildable(buildable, stuff));
        }

        [Fact]
        public void StuffMatchesBuildable_CaseSensitive_ReturnsFalse()
        {
            Assert.False(MaterialAvailabilityOps.StuffMatchesBuildable(
                new[] { "Woody" },
                new[] { "woody" }));
        }

        // Data/Core/Defs/ThingDefs_Items/Items_Resource_Stuff.xml — material things have their categories only in stuffProps/categories (WoodLog: Woody, Steel/Plasteel/Silver/Gold/Uranium: Metallic, Jade: Stony, Cloth/Synthread/DevilstrandCloth/Hyperweave: Fabric); these defs have empty stuffCategories;
        // Data/Core/Defs/ThingDefs_Misc/Various_Stone.xml:44 — the abstract ThingDef Name="StoneBlocksBase" Abstract="True" with stuffProps/categories = Stony, heirs: BlocksSandstone (:183), BlocksGranite (:292), BlocksLimestone (:398), BlocksSlate (:504), BlocksMarble (:611); in 1.6 there is no def named StoneBlocksGranite among the things;
        // Data/Core/Defs/ThingDefs_Buildings/Buildings_Structure.xml — Wall: costStuffCount 5, stuffCategories Metallic/Woody/Stony.
        [Fact]
        public void StuffMatchesBuildable_CoreDefsFacts_WallVersusResources()
        {
            var wallCategories = new[] { "Metallic", "Woody", "Stony" };
            var woodLogCategories = new[] { "Woody" };
            var steelCategories = new[] { "Metallic" };
            var blocksGraniteCategories = new[] { "Stony" };
            var clothCategories = new[] { "Fabric" };

            Assert.True(MaterialAvailabilityOps.StuffMatchesBuildable(wallCategories, woodLogCategories));
            Assert.True(MaterialAvailabilityOps.StuffMatchesBuildable(wallCategories, steelCategories));
            Assert.True(MaterialAvailabilityOps.StuffMatchesBuildable(wallCategories, blocksGraniteCategories));
            Assert.False(MaterialAvailabilityOps.StuffMatchesBuildable(wallCategories, clothCategories));
        }
    }
}
