using System;
using System.Collections.Generic;
using System.Linq;
using RimAssistant.Construction;
using RimAssistant.Core;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    [Collection("NonParallelState")]
    public class ConstructionRefactorOpsTests
    {
        [Fact]
        public void BuildSiteCache_ResetsOnPerWorldStateReset_AndValidatesMapTile()
        {
            BuildSiteCache.ResetWorldState();

            var stored = BuildSiteCache.StoreBatch(100, new[]
            {
                new CachedBuildSite
                {
                    MinX = 10, MinZ = 20, MaxX = 16, MaxZ = 26,
                    Purpose = "room",
                    LocationDesc = "open_ground",
                    PrepWorkCount = 2
                }
            });

            Assert.Single(stored);
            string id = stored[0].SiteId;
            Assert.Equal("site_1", id);

            Assert.True(BuildSiteCache.TryGet(id, 100, out var hit, out var err));
            Assert.Null(err);
            Assert.Equal(10, hit.MinX);

            Assert.False(BuildSiteCache.TryGet(id, 200, out _, out var tileErr));
            Assert.Contains("map tile", tileErr);

            PerWorldState.ResetAll();

            Assert.False(BuildSiteCache.TryGet(id, 100, out _, out var resetErr));
            Assert.Contains("find_build_location", resetErr);
        }

        [Fact]
        public void RoomAttachmentOps_RoofSpan_RequiresBothInnerDimsOver12()
        {
            // 6x20 inner (8x22 outer) -> supported without columns
            Assert.False(RoomAttachmentOps.HasUnsupportedRoofSpan(0, 0, 7, 21, out int iw1, out int ih1, out _));
            Assert.Equal(6, iw1);
            Assert.Equal(20, ih1);

            // 12x12 inner (14x14 outer) -> max supported square without columns
            Assert.False(RoomAttachmentOps.HasUnsupportedRoofSpan(0, 0, 13, 13, out _, out _, out _));

            // 13x13 inner (15x15 outer) -> collapses without column
            Assert.True(RoomAttachmentOps.HasUnsupportedRoofSpan(0, 0, 14, 14, out int iw3, out int ih3, out var cols));
            Assert.Equal(13, iw3);
            Assert.Equal(13, ih3);
            Assert.NotEmpty(cols);
        }

        [Fact]
        public void RoomAttachmentOps_BuildAttachCandidates_ReusesSharedWall()
        {
            // Existing room interior: x=11..15, z=11..15 (walls at 10..16, 10..16)
            var roomCells = new List<(int x, int z)>();
            var existingWalls = new HashSet<long>();
            for (int x = 11; x <= 15; x++)
            {
                for (int z = 11; z <= 15; z++)
                {
                    roomCells.Add((x, z));
                }
            }
            for (int i = 10; i <= 16; i++)
            {
                existingWalls.Add(ShellPlanValidator.Pack(i, 10));
                existingWalls.Add(ShellPlanValidator.Pack(i, 16));
                existingWalls.Add(ShellPlanValidator.Pack(10, i));
                existingWalls.Add(ShellPlanValidator.Pack(16, i));
            }

            var east = RoomAttachmentOps.BuildAttachCandidates(roomCells, existingWalls, "east", 7, 7, 100, 100);
            Assert.NotEmpty(east);
            var best = east[0];
            Assert.Equal(16, best.MinX); // shares x=16 wall!
            Assert.Equal(22, best.MaxX);
            Assert.Equal(7, best.SharedWallTiles);
            Assert.Equal(7, best.ReusedExistingWalls);
        }

        [Fact]
        public void RoomPlacementOps_ReservesInteractionCellsAcrossBatch_AndPlacesCoolerAndVent()
        {
            // Interior 5x5: x=1..5, z=1..5; door at (3, 0), entry cell (3, 1)
            var roomCells = new HashSet<long>();
            var wallNeighbors = new HashSet<long>();
            for (int x = 1; x <= 5; x++)
            {
                for (int z = 1; z <= 5; z++)
                {
                    roomCells.Add(ShellPlanValidator.Pack(x, z));
                    if (x == 1 || x == 5 || z == 1 || z == 5)
                    {
                        wallNeighbors.Add(ShellPlanValidator.Pack(x, z));
                    }
                }
            }

            var doorClearance = new HashSet<long> { ShellPlanValidator.Pack(3, 1) };
            var anchors = new List<(int x, int z)> { (3, 1) };

            var wallSlots = new List<RoomWallSlot>
            {
                // North wall (3, 6): inside=(3, 5), outside=(3, 7) unroofed outdoors -> good for Cooler
                new RoomWallSlot
                {
                    WallX = 3, WallZ = 6,
                    InsideX = 3, InsideZ = 5,
                    OutsideX = 3, OutsideZ = 7,
                    OutsideWalkable = true,
                    OutsideUnroofedOrOutdoors = true,
                    CanPlaceCooler = true,
                    CanPlaceVent = true
                },
                // East wall (6, 3): inside=(5, 3), outside=(7, 3) roofed room -> valid for Vent, NOT Cooler
                new RoomWallSlot
                {
                    WallX = 6, WallZ = 3,
                    InsideX = 5, InsideZ = 3,
                    OutsideX = 7, OutsideZ = 3,
                    OutsideWalkable = true,
                    OutsideUnroofedOrOutdoors = false,
                    CanPlaceCooler = false,
                    CanPlaceVent = true
                }
            };

            var items = new[]
            {
                new RoomItemPlacementSpec
                {
                    DefName = "Bed",
                    Count = 2,
                    SizeX = 1,
                    SizeZ = 2,
                    Rotatable = true,
                    PreferWall = true
                },
                new RoomItemPlacementSpec
                {
                    DefName = "TableSculpting",
                    Count = 1,
                    SizeX = 3,
                    SizeZ = 1,
                    Rotatable = true,
                    HasInteractionCell = true,
                    InteractionOffsetX = 0,
                    InteractionOffsetZ = -1,
                    PreferWall = true
                },
                new RoomItemPlacementSpec
                {
                    DefName = "Cooler",
                    Count = 1,
                    IsCooler = true
                },
                new RoomItemPlacementSpec
                {
                    DefName = "Vent",
                    Count = 1,
                    IsVent = true
                }
            };

            var res = RoomPlacementOps.PlanPlacements(
                roomCells, null, null, doorClearance, wallNeighbors, anchors, wallSlots, items, null);

            Assert.Empty(res.Failures);
            Assert.Equal(5, res.Planned.Count);

            var cooler = res.Planned.Single(p => p.DefName == "Cooler");
            Assert.Equal(3, cooler.X);
            Assert.Equal(6, cooler.Z);
            // Inside is South (0, -1) => Rot4.North (0) puts South=(0,-1) cold side inside!
            Assert.Equal(0, cooler.Rot);
            Assert.True(cooler.ReplacesWall);

            var vent = res.Planned.Single(p => p.DefName == "Vent");
            Assert.Equal(6, vent.X);
            Assert.Equal(3, vent.Z);
            Assert.True(vent.ReplacesWall);
        }

        [Fact]
        public void ColonyBuildingAuditOps_FlagsRealProblemsAndExemptsOutdoorBuildings()
        {
            var snapshots = new List<AuditedBuildingSnapshot>
            {
                new AuditedBuildingSnapshot { DefName = "SolarGenerator", X = 10, Z = 10, IsWorkTable = false, Outdoors = true, HasRoof = false },
                new AuditedBuildingSnapshot { DefName = "Bed", X = 20, Z = 20, RoomId = 1, IsBed = true, Outdoors = true, HasRoof = false },
                new AuditedBuildingSnapshot { DefName = "ElectricStove", X = 30, Z = 30, RoomId = 2, IsWorkTable = true, IsStove = true, Outdoors = false, HasRoof = true, RequiresPower = true, HasPowerNet = false, SwitchIsOn = true },
                new AuditedBuildingSnapshot { DefName = "TableButcher", X = 32, Z = 30, RoomId = 2, IsWorkTable = true, IsButcherTable = true, Outdoors = false, HasRoof = true },
                new AuditedBuildingSnapshot { DefName = "Cooler", X = 40, Z = 40, RoomId = 3, IsCooler = true, CoolerColdSideInClosedRoom = true, CoolerHotSideRoofedAndEnclosed = true }
            };

            var issues = ColonyBuildingAuditOps.Evaluate(snapshots, null);

            Assert.DoesNotContain(issues, i => i.DefName == "SolarGenerator");
            Assert.Contains(issues, i => i.Category == "unroofed_or_outdoor_bed" && i.DefName == "Bed");
            Assert.Contains(issues, i => i.Category == "unpowered_no_grid" && i.DefName == "ElectricStove");
            Assert.Contains(issues, i => i.Category == "stove_and_butcher_same_room" && i.RoomId == 2);
            Assert.Contains(issues, i => i.Category == "cooler_hot_side_trapped" && i.DefName == "Cooler");
        }

        [Fact]
        public void BaseOverviewOps_CompassSectorsAndBudgetSlicing()
        {
            Assert.Equal("N", BaseOverviewOps.ClassifyCompassSector(0, 10));
            Assert.Equal("NE", BaseOverviewOps.ClassifyCompassSector(10, 10));
            Assert.Equal("E", BaseOverviewOps.ClassifyCompassSector(10, 0));
            Assert.Equal("SW", BaseOverviewOps.ClassifyCompassSector(-10, -10));

            var rooms = Enumerable.Range(1, 30).Select(i => new BaseOverviewRoomDto
            {
                RoomId = i,
                Role = "Bedroom",
                CellCount = 25,
                InnerSize = "5x5",
                Enclosed = true,
                TemperatureC = 21.0,
                Beds = 1,
                Furniture = new Dictionary<string, int> { ["Bed"] = 1 },
                FreeAttachSides = new List<string> { "north", "east" }
            });

            var slice = BaseOverviewOps.SliceSection(rooms, BaseOverviewOps.RoomsPayloadChars);
            Assert.True(slice.Chars <= BaseOverviewOps.RoomsPayloadChars);
            Assert.True(slice.Truncated);
            Assert.True(slice.AcceptedCount > 0);
        }

        [Fact]
        public void ConstructionProject_PendingShellCells_RoundtripsThroughJson()
        {
            var proj = new ConstructionProject
            {
                Id = 7,
                MapTile = 42,
                PendingShellCells = new List<PendingShellCell>
                {
                    new PendingShellCell(12, 18, "Wall", "WoodLog", ConstructionRole.Wall),
                    new PendingShellCell(13, 18, "WoodPlankFloor", null, ConstructionRole.Floor)
                }
            };

            string json = Newtonsoft.Json.JsonConvert.SerializeObject(proj);
            var restored = Newtonsoft.Json.JsonConvert.DeserializeObject<ConstructionProject>(json);

            Assert.NotNull(restored);
            Assert.Equal(2, restored.PendingShellCells.Count);
            Assert.Equal("WoodLog", restored.PendingShellCells[0].StuffDefName);
            Assert.Equal(ConstructionRole.Floor, restored.PendingShellCells[1].Role);
        }
    }
}
