using System;
using System.Collections.Generic;
using System.Linq;

namespace RimAssistant.Construction
{
    /// <summary>
    /// Cell surface or passability type for build site assessment.
    /// </summary>
    public enum SiteCellKind
    {
        /// <summary>Flat passable surface (soil, sand, gravel).</summary>
        Flat,
        /// <summary>Slope or uneven terrain.</summary>
        Slope,
        /// <summary>Solid rock / unexcavated rock layer.</summary>
        Rock,
        /// <summary>Cave / natural cavity in a hill.</summary>
        Cave,
        /// <summary>Water body (shallow or deep water, swamp).</summary>
        Water,
        /// <summary>Unknown or unrecognized surface type.</summary>
        Unknown
    }

    /// <summary>
    /// Category of obstacle or object on the assessed site.
    /// </summary>
    public enum ObstacleKind
    {
        /// <summary>Tree (requires chopping).</summary>
        Tree,
        /// <summary>Plant or shrubbery (requires clearing).</summary>
        Plant,
        /// <summary>Construction debris / rubble on the floor.</summary>
        Rubble,
        /// <summary>Stone chunk / rock fragment (requires hauling).</summary>
        RockChunk,
        /// <summary>Existing wall.</summary>
        Wall,
        /// <summary>Existing door.</summary>
        Door,
        /// <summary>Own colony building (structure, workbench, furniture).</summary>
        BuildingOwn,
        /// <summary>Faction or neutral building / ruins.</summary>
        BuildingOther,
        /// <summary>Item on the ground (requires hauling to a stockpile).</summary>
        Item,
        /// <summary>Cell occupied by another colony zone.</summary>
        ZoneOtherCell,
        /// <summary>Conflict with an existing colony zone.</summary>
        ZoneOverlap
    }

    /// <summary>
    /// Snapshot of one site cell's parameters.
    /// </summary>
    public sealed class SiteCellSample
    {
        /// <summary>X coordinate on the map.</summary>
        public int X;
        /// <summary>Z coordinate on the map.</summary>
        public int Z;
        /// <summary>Cell surface type.</summary>
        public SiteCellKind Kind;
        /// <summary>Whether a roof covers the cell.</summary>
        public bool Roofed;
        /// <summary>Whether a road / paved surface is present.</summary>
        public bool Road;
        /// <summary>Whether the soil fertility value is known.</summary>
        public bool FertilityKnown;
        /// <summary>Soil fertility (0.0..2.0).</summary>
        public double Fertility;
    }

    /// <summary>
    /// Obstacle or object on a site cell.
    /// </summary>
    public sealed class SiteObstacle
    {
        /// <summary>X coordinate on the map.</summary>
        public int X;
        /// <summary>Z coordinate on the map.</summary>
        public int Z;
        /// <summary>Obstacle category.</summary>
        public ObstacleKind Kind;
        /// <summary>Object defName identifier (e.g. "Plant_TreeOak").</summary>
        public string DefName;
        /// <summary>Number of conflicting cells (for zone conflicts).</summary>
        public int Cells;
    }

    /// <summary>
    /// An already existing wall or door cell at the site boundary.
    /// </summary>
    public sealed class SharedWallCell
    {
        /// <summary>X coordinate on the map.</summary>
        public int X;
        /// <summary>Z coordinate on the map.</summary>
        public int Z;
        /// <summary>defName identifier of the existing wall/door.</summary>
        public string DefName;
        /// <summary>Whether the wall's outer side has an adjacent building or roof.</summary>
        public bool OutsideIsBuiltOrRoofed;
    }

    /// <summary>
    /// One material cost entry (a concrete defName and the amount per 1 cell/object).
    /// </summary>
    public sealed class CostEntry
    {
        /// <summary>Material identifier (e.g. "Steel").</summary>
        public string DefName;
        /// <summary>Material amount per 1 cell or 1 building.</summary>
        public int Count;
    }

    /// <summary>
    /// Building cost specification (wall, floor, door): fixed materials + stuff.
    /// </summary>
    public sealed class DefCostSpec
    {
        /// <summary>Building identifier (e.g. "Wall", "Concrete", "Door").</summary>
        public string DefName;
        /// <summary>List of fixed materials from costList.</summary>
        public List<CostEntry> Fixed;
        /// <summary>Stuff material amount per 1 cell (0 if the def is not stuffable).</summary>
        public int StuffCount;
        /// <summary>Stuff categories (e.g. ["Woody", "Metallic", "Stony"]).</summary>
        public List<string> StuffCategories;
        /// <summary>List of required research defNames in def order.</summary>
        public List<string> ResearchPrerequisites;
        /// <summary>Whether all research required for the building is completed.</summary>
        public bool ResearchReady = true;
    }

    /// <summary>
    /// Availability of a stuff material in storage for a matching category.
    /// </summary>
    public sealed class StuffOption
    {
        /// <summary>Material identifier (e.g. "WoodLog").</summary>
        public string DefName;
        /// <summary>Available material amount in storage.</summary>
        public int Available;
        /// <summary>Material amount in storage.</summary>
        public int InStorage;
        /// <summary>Material amount on the ground outside storage.</summary>
        public int OnGround;
    }

    /// <summary>
    /// Input data for the pure build site assessment.
    /// </summary>
    public sealed class SiteAssessmentInput
    {
        /// <summary>Minimum X coordinate of the rectangle (before normalization).</summary>
        public int MinX;
        /// <summary>Minimum Z coordinate of the rectangle (before normalization).</summary>
        public int MinZ;
        /// <summary>Maximum X coordinate of the rectangle (before normalization).</summary>
        public int MaxX;
        /// <summary>Maximum Z coordinate of the rectangle (before normalization).</summary>
        public int MaxZ;
        /// <summary>Site purpose: "structure" | "growing" | "outdoor_power" | "storage".</summary>
        public string Purpose;
        /// <summary>Cell snapshots on the site.</summary>
        public List<SiteCellSample> Cells;
        /// <summary>Obstacles detected on the site.</summary>
        public List<SiteObstacle> Obstacles;
        /// <summary>Already standing walls/doors on the perimeter cells.</summary>
        public List<SharedWallCell> SharedWalls;
        /// <summary>Wall cost specification (null if no walls are planned).</summary>
        public DefCostSpec Wall;
        /// <summary>Floor cost specification (null if no floor is planned).</summary>
        public DefCostSpec Floor;
        /// <summary>Door cost specification (null if no doors are planned).</summary>
        public DefCostSpec Door;
        /// <summary>Number of planned doors (0 is allowed).</summary>
        public int DoorCount;
        /// <summary>Stuff material options for walls.</summary>
        public List<StuffOption> WallStuffOptions;
        /// <summary>Stuff material options for floors.</summary>
        public List<StuffOption> FloorStuffOptions;
        /// <summary>Stuff material options for doors.</summary>
        public List<StuffOption> DoorStuffOptions;
        /// <summary>Materials available in storage by defName (for fixed costList).</summary>
        public Dictionary<string, int> Available;
    }

    /// <summary>
    /// One computed material consumption entry.
    /// </summary>
    public sealed class CostPosition
    {
        /// <summary>Building role: "wall" | "floor" | "door".</summary>
        public string Role;
        /// <summary>Building identifier (e.g. "Wall").</summary>
        public string DefName;
        /// <summary>Consumed material identifier (e.g. "Steel" or the chosen stuff).</summary>
        public string ItemDefName;
        /// <summary>Number of applied units (cells or doors).</summary>
        public int Cells;
        /// <summary>Material cost per one unit (cell/door).</summary>
        public int PerCell;
        /// <summary>Total required amount (Cells * PerCell).</summary>
        public int Needed;
        /// <summary>Material amount currently available in storage.</summary>
        public int Have;
        /// <summary>Missing amount (max(0, Needed - Have)).</summary>
        public int Missing;
        /// <summary>Explanatory note for the entry (or null).</summary>
        public string Note;
    }

    /// <summary>
    /// Build site assessment result.
    /// </summary>
    public sealed class SiteAssessmentResult
    {
        /// <summary>Suitability verdict: "ok" | "ok_with_prep" | "not_suitable".</summary>
        public string Verdict;
        /// <summary>Unsuitability reasons (only for "not_suitable", in strict order).</summary>
        public List<string> Reasons;
        /// <summary>List of preparatory works (in fixed order).</summary>
        public List<string> PrepWork;
        /// <summary>Informational notes (deficit, material mismatch, etc.).</summary>
        public List<string> Notes;
        /// <summary>Terrain statistics (total, flat, slope, rock, cave, water, road, roofed, open_sky, unknown).</summary>
        public Dictionary<string, int> Terrain;
        /// <summary>Site occupancy statistics by obstacle type.</summary>
        public Dictionary<string, int> Occupancy;
        /// <summary>Unique obstacle defNames by category (ordinal sort).</summary>
        public Dictionary<string, string[]> OccupancyDefNames;
        /// <summary>Information about existing walls on the site.</summary>
        public Dictionary<string, int> ExistingWalls;
        /// <summary>Geometry and construction volume summary.</summary>
        public Dictionary<string, int> Cost;
        /// <summary>Cost breakdown across all material entries.</summary>
        public List<CostPosition> Positions;
        /// <summary>Whether the involved materials are available in storage.</summary>
        public Dictionary<string, int> MaterialsAvailable;
        /// <summary>Amount of involved materials in storage.</summary>
        public Dictionary<string, int> MaterialsInStorage;
        /// <summary>Amount of involved materials on the ground outside storage.</summary>
        public Dictionary<string, int> MaterialsOnGround;
        /// <summary>List of entries with material deficit (Missing > 0).</summary>
        public List<CostPosition> Deficit;
        /// <summary>List of defNames blocked by research, in wall -> floor -> door order.</summary>
        public List<string> ResearchBlockedDefs;
        /// <summary>Average soil fertility (0 if unknown).</summary>
        public double FertilityAvg;
        /// <summary>Whether fertility data was available for at least one site cell.</summary>
        public bool FertilityKnown;
    }

    /// <summary>
    /// Input building/terrain descriptor for filtering defs that are buildable right now.
    /// </summary>
    public sealed class DefBuildableNowInput
    {
        /// <summary>defName identifier.</summary>
        public string DefName;
        /// <summary>Whether the building has a cost (costList or costStuffCount > 0).</summary>
        public bool HasCost;
        /// <summary>List of required research defNames.</summary>
        public List<string> ResearchPrerequisites;
        /// <summary>Whether all required research is completed.</summary>
        public bool ResearchReady;
    }

    /// <summary>
    /// Wall material resolution result (building-def vs stuff-def).
    /// </summary>
    public sealed class WallMaterialResolution
    {
        /// <summary>Wall building def identifier (e.g. "Wall").</summary>
        public string WallDefName;
        /// <summary>Chosen stuff material identifier (e.g. "WoodLog") or null if the building-def has no stuff.</summary>
        public string StuffDefName;
        /// <summary>Error text for an invalid material, or null on success.</summary>
        public string Error;
    }

    /// <summary>
    /// Pure (BCL-only, no Verse/RimWorld) build site assessment core.
    /// Computes geometry, cell classification, prep work, material volumes and the verdict.
    /// </summary>
    public static class BuildSiteAssessment
    {
        /// <summary>Maximum allowed share of rocky cells for building a structure (0.25 = 25%).</summary>
        public const double MaxRockShareForStructure = TerrainSuitability.MaxRockShareForStructure;

        /// <summary>Minimum allowed average fertility for a growing zone (0.25).</summary>
        public const double MinFertilityForGrowing = 0.25;

        /// <summary>Minimum building side size to have interior cells (3x3).</summary>
        public const int MinStructureInteriorSide = 3;

        /// <summary>
        /// Performs a full deterministic build site assessment.
        /// Never throws exceptions for any input data.
        /// </summary>
        /// <param name="input">Site assessment input data.</param>
        /// <returns>Assessment result with verdict, cost estimate, prep work and notes.</returns>
        public static SiteAssessmentResult AssessSite(SiteAssessmentInput input)
        {
            if (input == null || input.Cells == null || input.Cells.Count == 0)
            {
                return CreateEmptyResult();
            }

            int minX = Math.Min(input.MinX, input.MaxX);
            int maxX = Math.Max(input.MinX, input.MaxX);
            int minZ = Math.Min(input.MinZ, input.MaxZ);
            int maxZ = Math.Max(input.MinZ, input.MaxZ);

            int rectW = maxX - minX + 1;
            int rectH = maxZ - minZ + 1;
            int cellsTotal = rectW * rectH;

            int perimeterCells;
            if (rectW == 1 || rectH == 1)
            {
                perimeterCells = cellsTotal;
            }
            else
            {
                perimeterCells = 2 * (rectW + rectH) - 4;
            }

            int interiorCells;
            if (rectW <= 2 || rectH <= 2)
            {
                interiorCells = 0;
            }
            else
            {
                interiorCells = (rectW - 2) * (rectH - 2);
            }

            var notes = new List<string>();

            // Parsing existing walls
            var perimeterSharedCoords = new HashSet<long>();
            var interiorSharedCoords = new HashSet<long>();

            if (input.SharedWalls != null)
            {
                foreach (var shared in input.SharedWalls)
                {
                    if (shared == null) continue;
                    int x = shared.X;
                    int z = shared.Z;
                    if (x < minX || x > maxX || z < minZ || z > maxZ)
                    {
                        continue;
                    }

                    long key = PackCoord(x, z);
                    bool isPerimeter = (rectW == 1 || rectH == 1) || (x == minX || x == maxX || z == minZ || z == maxZ);
                    if (isPerimeter)
                    {
                        if (perimeterSharedCoords.Add(key))
                        {
                            if (shared.OutsideIsBuiltOrRoofed)
                            {
                                notes.Add($"shared wall at ({x},{z}) borders built/roofed area; may merge rooms into one");
                            }

                            if (input.Wall != null && !string.IsNullOrEmpty(input.Wall.DefName) &&
                                !string.IsNullOrEmpty(shared.DefName) &&
                                !string.Equals(shared.DefName, input.Wall.DefName, StringComparison.Ordinal))
                            {
                                notes.Add($"existing wall '{shared.DefName}' at perimeter kept; wall material {input.Wall.DefName} may not match");
                            }
                        }
                    }
                    else
                    {
                        interiorSharedCoords.Add(key);
                    }
                }
            }

            int sharedWallCells = perimeterSharedCoords.Count;
            int floorCells = interiorCells;
            int interiorExistingWalls = interiorSharedCoords.Count;

            var existingWalls = new Dictionary<string, int>
            {
                { "shared_wall_cells", sharedWallCells },
                { "perimeter_cells", perimeterCells },
                { "interior_existing_walls", interiorExistingWalls }
            };

            // Parsing terrain cells
            var terrain = CreateEmptyTerrain();
            int outsideRectCount = 0;
            int fertilityKnownCount = 0;
            double fertilitySum = 0.0;

            var insideCells = new List<SiteCellSample>();
            if (input.Cells != null)
            {
                foreach (var cell in input.Cells)
                {
                    if (cell == null) continue;
                    if (cell.X < minX || cell.X > maxX || cell.Z < minZ || cell.Z > maxZ)
                    {
                        outsideRectCount++;
                        continue;
                    }

                    insideCells.Add(cell);

                    if (cell.FertilityKnown)
                    {
                        fertilityKnownCount++;
                        fertilitySum += cell.Fertility;
                    }
                }
            }

            var terrainCounts = TerrainSuitability.Count(insideCells);
            terrain["total"] = terrainCounts.Total;
            terrain["flat"] = terrainCounts.Flat;
            terrain["slope"] = terrainCounts.Slope;
            terrain["rock"] = terrainCounts.Rock;
            terrain["cave"] = terrainCounts.Cave;
            terrain["water"] = terrainCounts.Water;
            terrain["unknown"] = terrainCounts.Unknown;
            terrain["road"] = terrainCounts.Road;
            terrain["roofed"] = terrainCounts.Roofed;
            terrain["open_sky"] = terrainCounts.Total - terrainCounts.Roofed;

            if (outsideRectCount > 0)
            {
                notes.Add($"cells outside rect: {outsideRectCount}");
            }

            if (input.Cells.Count != cellsTotal)
            {
                notes.Add($"cells sampled {input.Cells.Count} != rect area {cellsTotal}");
            }

            bool fertilityKnown = fertilityKnownCount > 0;
            double fertilityAvg = fertilityKnown ? (fertilitySum / fertilityKnownCount) : 0.0;

            // Parsing obstacles
            var occupancy = CreateEmptyOccupancy();
            var treesDefs = new HashSet<string>(StringComparer.Ordinal);
            var plantsDefs = new HashSet<string>(StringComparer.Ordinal);
            var rubbleDefs = new HashSet<string>(StringComparer.Ordinal);
            var itemsDefs = new HashSet<string>(StringComparer.Ordinal);
            var buildingsOwnDefs = new HashSet<string>(StringComparer.Ordinal);
            var buildingsOtherDefs = new HashSet<string>(StringComparer.Ordinal);

            // Interior wall/building cells that require deconstruction
            var interiorDeconstructCells = new HashSet<long>();
            foreach (long key in interiorSharedCoords)
            {
                interiorDeconstructCells.Add(key);
                occupancy["walls"]++;
            }

            if (input.Obstacles != null)
            {
                foreach (var obs in input.Obstacles)
                {
                    if (obs == null) continue;
                    if (obs.X < minX || obs.X > maxX || obs.Z < minZ || obs.Z > maxZ)
                    {
                        continue;
                    }

                    bool isInterior = (rectW > 2 && rectH > 2) &&
                                      (obs.X > minX && obs.X < maxX && obs.Z > minZ && obs.Z < maxZ);

                    switch (obs.Kind)
                    {
                        case ObstacleKind.Tree:
                            occupancy["trees"]++;
                            if (!string.IsNullOrEmpty(obs.DefName)) treesDefs.Add(obs.DefName);
                            break;
                        case ObstacleKind.Plant:
                            occupancy["plants"]++;
                            if (!string.IsNullOrEmpty(obs.DefName)) plantsDefs.Add(obs.DefName);
                            break;
                        case ObstacleKind.Rubble:
                            occupancy["rubble"]++;
                            if (!string.IsNullOrEmpty(obs.DefName)) rubbleDefs.Add(obs.DefName);
                            break;
                        case ObstacleKind.RockChunk:
                            occupancy["rock_chunks"]++;
                            break;
                        case ObstacleKind.Wall:
                            occupancy["walls"]++;
                            if (isInterior) interiorDeconstructCells.Add(PackCoord(obs.X, obs.Z));
                            break;
                        case ObstacleKind.Door:
                            occupancy["doors"]++;
                            if (isInterior) interiorDeconstructCells.Add(PackCoord(obs.X, obs.Z));
                            break;
                        case ObstacleKind.BuildingOwn:
                            occupancy["buildings_own"]++;
                            if (!string.IsNullOrEmpty(obs.DefName)) buildingsOwnDefs.Add(obs.DefName);
                            if (isInterior) interiorDeconstructCells.Add(PackCoord(obs.X, obs.Z));
                            break;
                        case ObstacleKind.BuildingOther:
                            occupancy["buildings_other"]++;
                            if (!string.IsNullOrEmpty(obs.DefName)) buildingsOtherDefs.Add(obs.DefName);
                            if (isInterior) interiorDeconstructCells.Add(PackCoord(obs.X, obs.Z));
                            break;
                        case ObstacleKind.Item:
                            occupancy["items"]++;
                            if (!string.IsNullOrEmpty(obs.DefName)) itemsDefs.Add(obs.DefName);
                            break;
                        case ObstacleKind.ZoneOtherCell:
                            occupancy["zone_other_cells"]++;
                            break;
                    }
                }
            }

            var occupancyDefNames = new Dictionary<string, string[]>
            {
                { "trees", ToSortedArray(treesDefs) },
                { "plants", ToSortedArray(plantsDefs) },
                { "rubble", ToSortedArray(rubbleDefs) },
                { "items", ToSortedArray(itemsDefs) },
                { "buildings_own", ToSortedArray(buildingsOwnDefs) },
                { "buildings_other", ToSortedArray(buildingsOtherDefs) }
            };

            // Research blocks: wall -> floor -> door
            var researchBlockedDefs = new List<string>();
            var researchReasons = new List<string>();
            var researchPrep = new List<string>();
            var seenResearchPrereqs = new HashSet<string>(StringComparer.Ordinal);

            var specsToCheck = new (string role, DefCostSpec spec)[]
            {
                ("wall", input.Wall),
                ("floor", input.Floor),
                ("door", input.Door)
            };

            foreach (var (role, spec) in specsToCheck)
            {
                if (spec != null && !spec.ResearchReady && spec.ResearchPrerequisites != null && spec.ResearchPrerequisites.Count > 0)
                {
                    researchBlockedDefs.Add(spec.DefName);
                    string prereqsList = string.Join(", ", spec.ResearchPrerequisites.Where(p => !string.IsNullOrEmpty(p)));
                    researchReasons.Add($"{role} '{spec.DefName}' requires {prereqsList} (not researched)");

                    foreach (var prereq in spec.ResearchPrerequisites)
                    {
                        if (!string.IsNullOrEmpty(prereq) && seenResearchPrereqs.Add(prereq))
                        {
                            researchPrep.Add($"research {prereq} (call set_research_target)");
                        }
                    }
                }
            }

            // Doors and wall validation for doors
            int actualDoors = 0;
            if (input.DoorCount > 0)
            {
                if (input.Wall == null)
                {
                    actualDoors = 0;
                    notes.Add("doors need walls");
                }
                else if (input.Door == null)
                {
                    actualDoors = 0;
                    notes.Add("doors requested without door def");
                }
                else
                {
                    actualDoors = input.DoorCount;
                }
            }

            // A door cell is not a wall cell (ShellPlanValidator rule: assignedDoorCoords.Contains -> continue),
            // so actualDoors are subtracted from the perimeter alongside already existing walls (sharedWallCells).
            int wallCellsToBuild = Math.Max(0, perimeterCells - sharedWallCells - actualDoors);

            var cost = new Dictionary<string, int>
            {
                { "rect_w", rectW },
                { "rect_h", rectH },
                { "cells_total", cellsTotal },
                { "perimeter_cells", perimeterCells },
                { "interior_cells", interiorCells },
                { "shared_wall_cells", sharedWallCells },
                { "wall_cells_to_build", wallCellsToBuild },
                { "floor_cells", floorCells },
                { "doors", actualDoors }
            };

            // Computing cost and material deficit
            var positions = new List<CostPosition>();
            var tally = new MaterialTally();

            // 1. Walls
            if (input.Wall != null)
            {
                AppendPositions(positions, "wall", input.Wall, wallCellsToBuild, input.WallStuffOptions, input.Available, notes, tally);
            }

            // 2. Floor
            if (input.Floor != null)
            {
                AppendPositions(positions, "floor", input.Floor, floorCells, input.FloorStuffOptions, input.Available, notes, tally);
            }

            // 3. Doors
            if (input.Door != null && actualDoors > 0)
            {
                AppendPositions(positions, "door", input.Door, actualDoors, input.DoorStuffOptions, input.Available, notes, tally);
            }

            // Building preparatory works in strict order:
            // research, trees, plants, rubble, rock, walls, items, [ground stuff haul], zones
            var prepWork = new List<string>();
            prepWork.AddRange(researchPrep);

            if (occupancy["trees"] > 0)
            {
                prepWork.Add($"chop {occupancy["trees"]} trees (call chop_wood)");
            }

            if (occupancy.TryGetValue("impassable_plants", out int impPlants) && impPlants > 0)
            {
                prepWork.Add($"clear {impPlants} impassable plants (call designate_area)");
            }

            if (occupancy["rubble"] > 0)
            {
                prepWork.Add($"clear {occupancy["rubble"]} rubble");
            }

            if (terrain["rock"] > 0)
            {
                prepWork.Add($"mine {terrain["rock"]} rock cells (call designate_area)");
            }

            if (interiorDeconstructCells.Count > 0)
            {
                prepWork.Add($"deconstruct {interiorDeconstructCells.Count} walls (designate_area dry_run)");
            }

            int itemsToHaul = occupancy["items"] + occupancy["rock_chunks"];
            if (itemsToHaul > 0)
            {
                prepWork.Add($"haul {itemsToHaul} items (call haul_items)");
            }

            bool hasHaulPrep = prepWork.Any(p => p.StartsWith("haul ", StringComparison.Ordinal));
            if (!hasHaulPrep)
            {
                foreach (var pos in positions)
                {
                    if (string.IsNullOrEmpty(pos.ItemDefName) || string.Equals(pos.ItemDefName, MaterialAvailabilityOps.StuffPlaceholderDef, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    int inStorage = tally.GetInStorage(pos.ItemDefName);
                    int onGround = tally.GetOnGround(pos.ItemDefName);
                    if (inStorage == 0 && onGround > 0)
                    {
                        prepWork.Add(MaterialAvailabilityOps.FormatHaulPrep(onGround));
                        break;
                    }
                }
            }

            if (occupancy["zone_other_cells"] > 0)
            {
                prepWork.Add($"clear {occupancy["zone_other_cells"]} cells in other zone (delete_zone or shift rect)");
            }

            var materialsAvailable = new Dictionary<string, int>(StringComparer.Ordinal);
            var materialsInStorage = new Dictionary<string, int>(StringComparer.Ordinal);
            var materialsOnGround = new Dictionary<string, int>(StringComparer.Ordinal);
            var deficit = new List<CostPosition>();

            foreach (var pos in positions)
            {
                if (!string.IsNullOrEmpty(pos.ItemDefName))
                {
                    string def = pos.ItemDefName;
                    if (tally.GetAvailable(def) == 0 && pos.Have > 0)
                    {
                        MaterialAvailabilityOps.AddOption(tally, def, pos.Have, pos.Have, 0);
                    }
                    int avail = tally.GetAvailable(def);
                    if (avail != 0)
                    {
                        materialsAvailable[def] = avail;
                        materialsInStorage[def] = tally.GetInStorage(def);
                        materialsOnGround[def] = tally.GetOnGround(def);
                    }
                }

                if (pos.Missing > 0)
                {
                    deficit.Add(pos);
                    notes.Add(MaterialAvailabilityOps.FormatShortage(pos.ItemDefName, pos.Missing));
                }
            }

            // Verdict
            string rawPurpose = input.Purpose;
            string purpose = string.IsNullOrEmpty(rawPurpose) ? "structure" : rawPurpose;

            var reasons = new List<string>();
            reasons.AddRange(researchReasons);

            // 1. water & rock reasons via shared TerrainSuitability
            reasons.AddRange(TerrainSuitability.TerrainReasons(terrainCounts, cellsTotal, purpose));

            // 3. no interior cells: structure needs at least 3x3
            if (string.Equals(purpose, "structure", StringComparison.Ordinal) && interiorCells == 0)
            {
                reasons.Add("no interior cells: structure needs at least 3x3");
            }

            // 4. fertility too low: avg X < 0.25
            if (string.Equals(purpose, "growing", StringComparison.Ordinal) && fertilityKnown && fertilityAvg < MinFertilityForGrowing)
            {
                string avgFormatted = fertilityAvg.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
                reasons.Add($"fertility too low: avg {avgFormatted} < 0.25");
            }

            // 5. growing zone overlap: N cells
            if (string.Equals(purpose, "growing", StringComparison.Ordinal) && occupancy["zone_other_cells"] > 0)
            {
                reasons.Add($"growing zone overlap: {occupancy["zone_other_cells"]} cells");
            }

            // 6. unknown purpose '{p}'
            if (!string.IsNullOrEmpty(rawPurpose) &&
                !string.Equals(rawPurpose, "structure", StringComparison.Ordinal) &&
                !string.Equals(rawPurpose, "growing", StringComparison.Ordinal) &&
                !string.Equals(rawPurpose, "outdoor_power", StringComparison.Ordinal) &&
                !string.Equals(rawPurpose, "storage", StringComparison.Ordinal))
            {
                reasons.Add($"unknown purpose '{rawPurpose}'");
            }

            // If requested material is research-locked, verdict is not_suitable (the order cannot be built as requested, ok_with_prep would be misleading)
            string verdict;
            if (reasons.Count > 0)
            {
                verdict = "not_suitable";
            }
            else if (prepWork.Count > 0)
            {
                verdict = "ok_with_prep";
            }
            else
            {
                verdict = "ok";
            }

            return new SiteAssessmentResult
            {
                Verdict = verdict,
                Reasons = reasons,
                PrepWork = prepWork,
                Notes = notes,
                Terrain = terrain,
                Occupancy = occupancy,
                OccupancyDefNames = occupancyDefNames,
                ExistingWalls = existingWalls,
                Cost = cost,
                Positions = positions,
                MaterialsAvailable = materialsAvailable,
                MaterialsInStorage = materialsInStorage,
                MaterialsOnGround = materialsOnGround,
                Deficit = deficit,
                ResearchBlockedDefs = researchBlockedDefs,
                FertilityAvg = fertilityAvg,
                FertilityKnown = fertilityKnown
            };
        }

        private static void AppendPositions(
            List<CostPosition> positions,
            string role,
            DefCostSpec spec,
            int units,
            List<StuffOption> stuffOptions,
            Dictionary<string, int> available,
            List<string> notes,
            MaterialTally tally)
        {
            if (spec == null) return;

            // 1. Fixed entries (costList)
            if (spec.Fixed != null)
            {
                foreach (var fixedEntry in spec.Fixed)
                {
                    if (fixedEntry == null || string.IsNullOrEmpty(fixedEntry.DefName)) continue;

                    int needed = units * fixedEntry.Count;
                    int have = 0;
                    if (available != null && available.TryGetValue(fixedEntry.DefName, out int avail))
                    {
                        have = avail;
                    }

                    int missing = Math.Max(0, needed - have);

                    positions.Add(new CostPosition
                    {
                        Role = role,
                        DefName = spec.DefName,
                        ItemDefName = fixedEntry.DefName,
                        Cells = units,
                        PerCell = fixedEntry.Count,
                        Needed = needed,
                        Have = have,
                        Missing = missing,
                        Note = null
                    });

                    if (tally != null)
                    {
                        MaterialAvailabilityOps.AddOption(tally, fixedEntry.DefName, have, have, 0);
                    }
                }
            }

            // 2. Stuff entry
            if (spec.StuffCount > 0)
            {
                int needed = units * spec.StuffCount;
                StuffOption best = PickBestStuff(stuffOptions);

                if (best == null)
                {
                    positions.Add(new CostPosition
                    {
                        Role = role,
                        DefName = spec.DefName,
                        ItemDefName = MaterialAvailabilityOps.StuffPlaceholderDef,
                        Cells = units,
                        PerCell = spec.StuffCount,
                        Needed = needed,
                        Have = 0,
                        Missing = needed,
                        Note = "no stuff options available on map"
                    });
                    notes.Add($"no {role} stuff available on map");

                    if (tally != null)
                    {
                        MaterialAvailabilityOps.AddOption(tally, MaterialAvailabilityOps.StuffPlaceholderDef, 0, 0, 0);
                    }
                }
                else
                {
                    int inStorage = best.InStorage;
                    int onGround = best.OnGround;
                    int have;
                    if (inStorage != 0 || onGround != 0)
                    {
                        if (tally != null)
                        {
                            MaterialAvailabilityOps.AddOption(tally, best.DefName, best.Available, inStorage, onGround);
                        }
                        have = inStorage + onGround;
                    }
                    else
                    {
                        have = best.Available;
                        inStorage = best.Available;
                        onGround = 0;
                        if (tally != null)
                        {
                            MaterialAvailabilityOps.AddOption(tally, best.DefName, have, inStorage, onGround);
                        }
                    }
                    int missing = Math.Max(0, needed - have);

                    string categoriesStr = (spec.StuffCategories != null && spec.StuffCategories.Count > 0)
                        ? string.Join(", ", spec.StuffCategories)
                        : null;

                    string note = categoriesStr != null
                        ? $"stuff categories: {categoriesStr}; chosen {best.DefName}"
                        : $"chosen {best.DefName}";

                    if (inStorage == 0 && onGround > 0)
                    {
                        note = string.IsNullOrEmpty(note)
                            ? MaterialAvailabilityOps.StuffOnMapNote
                            : $"{note}; {MaterialAvailabilityOps.StuffOnMapNote}";
                    }

                    positions.Add(new CostPosition
                    {
                        Role = role,
                        DefName = spec.DefName,
                        ItemDefName = best.DefName,
                        Cells = units,
                        PerCell = spec.StuffCount,
                        Needed = needed,
                        Have = have,
                        Missing = missing,
                        Note = note
                    });
                }
            }
        }

        private static int GetEffectiveAvailable(StuffOption opt)
        {
            if (opt == null) return 0;
            if (opt.InStorage != 0 || opt.OnGround != 0)
            {
                return opt.InStorage + opt.OnGround;
            }
            return opt.Available;
        }

        private static StuffOption PickBestStuff(List<StuffOption> options)
        {
            if (options == null || options.Count == 0) return null;

            StuffOption best = null;
            int bestAvail = -1;
            foreach (var opt in options)
            {
                if (opt == null || string.IsNullOrEmpty(opt.DefName)) continue;

                int optAvail = GetEffectiveAvailable(opt);
                if (best == null)
                {
                    best = opt;
                    bestAvail = optAvail;
                }
                else if (optAvail > bestAvail)
                {
                    best = opt;
                    bestAvail = optAvail;
                }
                else if (optAvail == bestAvail && string.Compare(opt.DefName, best.DefName, StringComparison.Ordinal) < 0)
                {
                    best = opt;
                    bestAvail = optAvail;
                }
            }

            return best;
        }

        private static long PackCoord(int x, int z)
        {
            return ((long)x << 32) ^ (uint)z;
        }

        private static string[] ToSortedArray(HashSet<string> set)
        {
            if (set == null || set.Count == 0) return new string[0];
            var list = set.ToList();
            list.Sort(StringComparer.Ordinal);
            return list.ToArray();
        }

        private static Dictionary<string, int> CreateEmptyTerrain()
        {
            return new Dictionary<string, int>
            {
                { "total", 0 },
                { "flat", 0 },
                { "slope", 0 },
                { "rock", 0 },
                { "cave", 0 },
                { "water", 0 },
                { "road", 0 },
                { "roofed", 0 },
                { "open_sky", 0 },
                { "unknown", 0 }
            };
        }

        private static Dictionary<string, int> CreateEmptyOccupancy()
        {
            return new Dictionary<string, int>
            {
                { "trees", 0 },
                { "plants", 0 },
                { "rubble", 0 },
                { "rock_chunks", 0 },
                { "walls", 0 },
                { "doors", 0 },
                { "buildings_own", 0 },
                { "buildings_other", 0 },
                { "items", 0 },
                { "zone_other_cells", 0 }
            };
        }

        private static Dictionary<string, string[]> CreateEmptyOccupancyDefNames()
        {
            return new Dictionary<string, string[]>
            {
                { "trees", new string[0] },
                { "plants", new string[0] },
                { "rubble", new string[0] },
                { "items", new string[0] },
                { "buildings_own", new string[0] },
                { "buildings_other", new string[0] }
            };
        }

        private static Dictionary<string, int> CreateEmptyExistingWalls()
        {
            return new Dictionary<string, int>
            {
                { "shared_wall_cells", 0 },
                { "perimeter_cells", 0 },
                { "interior_existing_walls", 0 }
            };
        }

        private static Dictionary<string, int> CreateEmptyCost()
        {
            return new Dictionary<string, int>
            {
                { "rect_w", 0 },
                { "rect_h", 0 },
                { "cells_total", 0 },
                { "perimeter_cells", 0 },
                { "interior_cells", 0 },
                { "shared_wall_cells", 0 },
                { "wall_cells_to_build", 0 },
                { "floor_cells", 0 },
                { "doors", 0 }
            };
        }

        /// <summary>
        /// Classifies a plant on a cell for building site / order_build purposes.
        /// Returns "tree" if it's a living tree (blocks, chopped via chop_wood),
        /// "impassable_plant" if it's an impassable plant (blocks, cleared via designate_area),
        /// or null if it's a non-blocking plant (grass, bush, flower, stump) or no plant.
        /// </summary>
        public static string ClassifyPlantCell(bool hasPlant, bool isTree, bool isStump, bool impassablePassability)
        {
            if (!hasPlant) return null;
            if (isTree && !isStump) return "tree";
            if (impassablePassability) return "impassable_plant";
            return null;
        }

        private static SiteAssessmentResult CreateEmptyResult()
        {
            return new SiteAssessmentResult
            {
                Verdict = "not_suitable",
                Reasons = new List<string> { "no cells in site" },
                PrepWork = new List<string>(),
                Notes = new List<string>(),
                Terrain = CreateEmptyTerrain(),
                Occupancy = CreateEmptyOccupancy(),
                OccupancyDefNames = CreateEmptyOccupancyDefNames(),
                ExistingWalls = CreateEmptyExistingWalls(),
                Cost = CreateEmptyCost(),
                Positions = new List<CostPosition>(),
                MaterialsAvailable = new Dictionary<string, int>(StringComparer.Ordinal),
                MaterialsInStorage = new Dictionary<string, int>(StringComparer.Ordinal),
                MaterialsOnGround = new Dictionary<string, int>(StringComparer.Ordinal),
                Deficit = new List<CostPosition>(),
                ResearchBlockedDefs = new List<string>(),
                FertilityAvg = 0.0,
                FertilityKnown = false
            };
        }

        private static readonly Dictionary<string, string> KnownStuffCategories = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "WoodLog", "Woody" },
            { "Steel", "Metallic" },
            { "Plasteel", "Metallic" },
            { "Uranium", "Metallic" },
            { "Gold", "Precious" },
            { "Silver", "Precious" },
            { "BlocksGranite", "Stony" },
            { "BlocksLimestone", "Stony" },
            { "BlocksMarble", "Stony" },
            { "BlocksSandstone", "Stony" },
            { "BlocksSlate", "Stony" },
            { "StoneBlocks", "Stony" }
        };

        /// <summary>
        /// Unified wall material resolution: accepts a stuff-def (WoodLog/Steel/Blocks)
        /// or a building-def (Wall/Fence). For a stuff-def it checks membership in the wall categories.
        /// </summary>
        public static WallMaterialResolution ResolveWallMaterial(
            string requestedDefName,
            bool requestedIsStuff,
            string requestedWallDefName,
            List<string> wallStuffCategories,
            string defaultWallDefName)
        {
            string wallDef = string.IsNullOrEmpty(requestedWallDefName)
                ? (defaultWallDefName ?? "Wall")
                : requestedWallDefName;

            if (string.IsNullOrWhiteSpace(requestedDefName))
            {
                return new WallMaterialResolution
                {
                    WallDefName = wallDef,
                    StuffDefName = null,
                    Error = null
                };
            }

            if (!requestedIsStuff)
            {
                return new WallMaterialResolution
                {
                    WallDefName = requestedDefName,
                    StuffDefName = null,
                    Error = null
                };
            }

            // requestedIsStuff == true
            string stuffCat = null;
            if (KnownStuffCategories.TryGetValue(requestedDefName, out string knownCat))
            {
                stuffCat = knownCat;
            }
            else if (wallStuffCategories != null && wallStuffCategories.Any(c => string.Equals(c, requestedDefName, StringComparison.OrdinalIgnoreCase)))
            {
                stuffCat = requestedDefName;
            }

            bool valid = false;
            if (stuffCat != null && wallStuffCategories != null)
            {
                valid = wallStuffCategories.Any(c => string.Equals(c, stuffCat, StringComparison.OrdinalIgnoreCase));
            }

            if (!valid)
            {
                string catsStr = (wallStuffCategories != null && wallStuffCategories.Count > 0)
                    ? string.Join(", ", wallStuffCategories)
                    : "";
                return new WallMaterialResolution
                {
                    WallDefName = wallDef,
                    StuffDefName = null,
                    Error = $"{requestedDefName} is not a valid wall material; wall '{wallDef}' accepts: {catsStr}"
                };
            }

            return new WallMaterialResolution
            {
                WallDefName = wallDef,
                StuffDefName = requestedDefName,
                Error = null
            };
        }

        /// <summary>
        /// Returns the list of defNames that are buildable right now:
        /// HasCost == true AND (ResearchPrerequisites empty OR ResearchReady == true).
        /// Deduplication, StringComparer.Ordinal sort. Does not throw exceptions.
        /// </summary>
        public static List<string> CollectBuildableNow(List<DefBuildableNowInput> defs)
        {
            if (defs == null || defs.Count == 0)
            {
                return new List<string>();
            }

            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var def in defs)
            {
                if (def == null || string.IsNullOrEmpty(def.DefName)) continue;
                bool noPrereqs = def.ResearchPrerequisites == null || def.ResearchPrerequisites.Count == 0;
                if (def.HasCost && (noPrereqs || def.ResearchReady))
                {
                    set.Add(def.DefName);
                }
            }

            var result = set.ToList();
            result.Sort(StringComparer.Ordinal);
            return result;
        }

        /// <summary>
        /// Picks the first floor candidate for which hasMaterials returned true.
        /// If none passes the material check or the list is empty, returns null.
        /// Pure BCL helper for automatic floor picking.
        /// </summary>
        public static T PickAffordableFloor<T>(IReadOnlyList<T> candidates, Func<T, bool> hasMaterials) where T : class
        {
            if (candidates == null || candidates.Count == 0 || hasMaterials == null)
            {
                return null;
            }

            for (int i = 0; i < candidates.Count; i++)
            {
                var candidate = candidates[i];
                if (candidate != null && hasMaterials(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }

        /// <summary>
        /// Overload for IReadOnlyList&lt;string&gt;.
        /// </summary>
        public static string PickAffordableFloor(IReadOnlyList<string> candidatesByDefName, Func<string, bool> hasMaterials)
        {
            return PickAffordableFloor<string>(candidatesByDefName, hasMaterials);
        }
    }
}
