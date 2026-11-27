using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Anti-degradation gate for agent tool descriptions.
    /// Ensures that all 75 tools (67 base + 8 cheats) match the reference descriptions exactly,
    /// adhere to concise anti-degradation guidelines (length, no meta-instructions, no cross-references),
    /// and stay within the prompt character budget.
    /// </summary>
    public class ToolDescriptionGateTests
    {
        private static readonly string ToolsDir = FindToolsDir();
        private static readonly string CheatsDir = Path.Combine(ToolsDir, "Cheats");

        private static string FindToolsDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, "Source", "Tools");
                if (Directory.Exists(candidate))
                {
                    return candidate;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Source/Tools directory not found from " + AppContext.BaseDirectory);
        }

        public static readonly Dictionary<string, string> ExpectedDescriptions = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["add_bill"] = "Adds a production recipe bill to a work table; returns bill_id for later changes.",
            ["audit_colony_buildings"] = "Audits all colony buildings and stockpiles for objective problems: outdoor beds/worktables, stove+butcher co-location, cooler orientation/exhaust, power issues, and blocked access.",
            ["build_room"] = "Builds a room (walls, door, optional floor) at a cached site_id or attached to room_id+side; validates materials, roof span, and BFS reachability.",
            ["chop_wood"] = "Designates trees and harvestable plants for cutting in a circular or rectangular area.",
            ["clear_table_bills"] = "Removes all bills from a work table. Preview-only unless dry_run is false.",
            ["create_farm_plot"] = "BFS soil-contour growing zone from seed; cuts blocking plants.",
            ["create_stockpile"] = "Creates a stockpile storage zone in a rect with optional priority; returns zone_id. Rect is capped at 16000 cells; larger requests are rejected.",
            ["delete_zone"] = "Deletes a zone (stockpile, growing zone, etc.) by its id.",
            ["designate_area"] = "Designates mining, harvesting, hunting or deconstruction over a rect up to 40x40 cells. Deconstruct previews unless dry_run is false.",
            ["draft_pawn"] = "Drafts or undrafts a colonist for combat control.",
            ["find_build_location"] = "Finds top 3-4 buildable site candidates (open ground or attached to a room) and caches them under short site_id tokens.",
            ["get_base_overview"] = "Colony construction overview: rooms with attachable sides, materials, nearby wood/rock, 8 environment sectors, active projects, and critical alerts.",
            ["get_colony_alerts"] = "Lists active colony alerts by priority with new/resolved diff against the previous call.",
            ["get_colony_needs"] = "Colony survival priorities & stress: health, food, weapons, apparel, mood risk, housing, power, climate.",
            ["get_colony_summary"] = "Colony overview: top resources, colonists, power grid, threats, game time.",
            ["get_farming_overview"] = "Farming overview: skill, food, season, zones with yield/blockers, fertile patches.",
            ["get_game_clock"] = "Current in-game date, season, year and hour.",
            ["get_pawn_details"] = "One colonist in detail: health, needs, mood, skills, traits, current work.",
            ["get_pawn_inventory"] = "A pawn's carried items, worn apparel and equipped weapons.",
            ["get_pawns"] = "Lists pawns on the map filtered by kind (colonists, animals, hostiles, all); full details for up to 3 pawns.",
            ["get_playbook"] = "Returns a step-by-step guide for a topic; without topic returns the list of topics.",
            ["get_power_status"] = "Power grid state: output, draw, battery charge, generators, unpowered devices.",
            ["get_research_status"] = "Current research project and available next projects with costs.",
            ["get_rooms"] = "Lists map rooms with size, role, temperature, beds and bounds. Selectors: point, rect up to 4096 cells, role, min_beds.",
            ["get_social_state"] = "A colonist's relationships, active conflicts and mood effects from social life.",
            ["get_storage_status"] = "All stockpile zones: capacity, fill level and stored contents.",
            ["get_threat_summary"] = "Hostile groups on the map with positions, enemy caravans heading here, pending incidents, extreme weather.",
            ["get_weather"] = "Current weather, outdoor and seasonal temperature, day/night forecast, incoming events.",
            ["get_zone_analysis"] = "Zone slice: ground items with ids, blueprint-blocked cells, stockpile coverage, nearest stockpile distance, forbidden count and haul candidates.",
            ["get_zones"] = "Lists all map zones with kind, size, bounds and priority.",
            ["haul_items"] = "Unforbids items and queues them for colonist hauling to stockpiles; items stay intact on the map. Selectors: thing_ids array or rect+def_name.",
            ["list_work_tables"] = "Lists colonist work tables on the map with their current bills.",
            ["lookup_defs"] = "Searches game definition names by category (recipes, buildings, plants, items, research, apparel, trade...) with fuzzy match and suggestions.",
            ["manage_farm"] = "Edits growing zone: crop, resize, toggle_sowing, force_harvest, cut_blighted, delete.",
            ["manage_project"] = "Manages a construction project by project_id: status (progress/holes/deficits), cancel (remove blueprints), or unblock (unforbid needed materials and clear obstacles).",
            ["modify_room"] = "Modifies an existing room: remove_items, replace_items (dry_run default true), upgrade_floor, or connect_room with door/vent.",
            ["order_pawn"] = "Orders a colonist to do one of: goto, harvest, tend, deconstruct, build, rest_in_bed, equip, haul_to_stockpile. Takes game ticks to take effect.",
            ["place_blueprint"] = "Places a building blueprint at a cell; relocates within radius 5 if occupied; warns when the material does not apply to the building.",
            ["place_in_room"] = "Places furniture, worktables, beds, coolers, and vents inside an enclosed room_id with rotation, door clearance, and interaction-cell BFS checks.",
            ["remove_bill"] = "Deletes a bill from its work table by bill_id.",
            ["remove_designation"] = "Cancels designations of a given kind (mine, harvest, deconstruct...) at a cell.",
            ["reorder_bill"] = "Moves a bill up, down, to top or bottom of its table's queue.",
            ["scan_area"] = "ASCII map of an area around a point with terrain, things and obstacles marked.",
            ["scan_ore"] = "Counts mineable ore cells per ore type near a point, with vein centroids for mining plans.",
            ["set_forbidden"] = "Sets or clears the forbidden flag on items in an area or by ids; forbidden items are not hauled.",
            ["set_research_priority"] = "Sets the research project to work on now (1.6 has no queue).",
            ["set_research_target"] = "Starts researching a project by its defName.",
            ["set_time_assignment"] = "Sets a colonist's daily schedule assignment for an hour block.",
            ["set_work_priority"] = "Sets one colonist's work priorities (0..4) by work tag.",
            ["set_work_priority_batch"] = "Sets the same work priorities (0..4) for many colonists at once.",
            ["suspend_bill"] = "Suspends or resumes a bill on a work table.",
            ["toggle_power"] = "Switches a colonist building's power on or off.",
            ["update_bill"] = "Changes a bill's repeat mode, count or target count.",
            ["update_stockpile"] = "Changes a stockpile zone's label or priority by zone_id.",
            ["get_knowledge"] = "Reads a custom knowledge note by topic.",
            ["list_knowledge"] = "Lists knowledge topics with source (built-in guide or custom note) and size.",
            ["save_knowledge"] = "Stores a colony-specific fact or note for future turns; overwrites the same topic. Notes only, not commands.",
            ["delete_knowledge"] = "Deletes a knowledge note by topic, including built-in guides.",
            ["manage_notes"] = "Saves, appends, or clears persistent conversation working notes (max 1200 chars).",
            ["propose_rule"] = "Drafts a colony automation conveyor rule (trigger/source/action) for the player to review in the Automations tab; never activates rules.",
            ["get_goals"] = "Snapshot of colony goals: resource limits (WoodLog, Food), current stock on map, assigned designations, and food chain state for foraging and hunting.",
            ["propose_goal"] = "Drafts a colony goal (resource limit for WoodLog or Food) for the player to review in the Automations tab; never applies goals or rules.",
            ["cheat_build"] = "Instantly places and completes a building at a cell, ignoring costs and research.",
            ["heal_pawn"] = "Fully heals a pawn: all injuries and diseases removed.",
            ["save_game"] = "Saves the current game to disk.",
            ["set_speed"] = "Sets game speed: 0 paused, 1 normal, 2 fast, 3 ultrafast.",
            ["spawn_pawn"] = "Spawns pawns of a kind at a cell.",
            ["spawn_thing"] = "Spawns an item stack of a def at a cell.",
            ["teleport_pawn"] = "Teleports a pawn on the map to a cell.",
            ["trigger_incident"] = "Triggers a storyteller incident on the map (default: enemy raid).",
        };

        private sealed class ToolSurface
        {
            public string File;
            public string Name;
            public string Description;
        }

        private static List<ToolSurface> ParseToolSurfaces(string directory)
        {
            var surfaces = new List<ToolSurface>();
            if (!Directory.Exists(directory))
            {
                return surfaces;
            }

            foreach (var file in Directory.GetFiles(directory, "*.cs").OrderBy(f => f))
            {
                string text = File.ReadAllText(file);
                if (!Regex.IsMatch(text, @":\s*ITool\b"))
                {
                    continue;
                }

                var nameMatch = Regex.Match(text, "Name\\s*=>\\s*\"([^\"]+)\"");
                var descMatch = Regex.Match(text, "Description\\s*=>\\s*((?:\"(?:[^\"\\\\]|\\\\.)*\"\\s*\\+?\\s*)+)");

                surfaces.Add(new ToolSurface
                {
                    File = Path.GetFileName(file),
                    Name = nameMatch.Success ? nameMatch.Groups[1].Value : null,
                    Description = descMatch.Success ? JoinLiterals(descMatch.Groups[1].Value) : null,
                });
            }
            return surfaces;
        }

        private static List<ToolSurface> ParseBaseToolSurfaces() => ParseToolSurfaces(ToolsDir);
        private static List<ToolSurface> ParseCheatToolSurfaces() => ParseToolSurfaces(CheatsDir);

        private static string JoinLiterals(string concatenated)
        {
            var matches = Regex.Matches(concatenated, "\"((?:[^\"\\\\]|\\\\.)*)\"");
            return string.Concat(matches.Select(m => m.Groups[1].Value));
        }

        [Fact]
        public void DescriptionsMatchReferenceAndPassAntiDegradationPolicy()
        {
            var baseSurfaces = ParseBaseToolSurfaces();
            var cheatSurfaces = ParseCheatToolSurfaces();
            Assert.Equal(62, baseSurfaces.Count);
            Assert.Equal(8, cheatSurfaces.Count);

            var surfaces = baseSurfaces.Concat(cheatSurfaces).ToList();
            Assert.Equal(70, surfaces.Count);
            Assert.Equal(70, ExpectedDescriptions.Count);

            var parsedNames = new HashSet<string>(surfaces.Select(s => s.Name), StringComparer.Ordinal);
            Assert.Equal(70, parsedNames.Count);

            var missingFromParsed = ExpectedDescriptions.Keys.Except(parsedNames).ToList();
            Assert.Empty(missingFromParsed);

            var extraInParsed = parsedNames.Except(ExpectedDescriptions.Keys).ToList();
            Assert.Empty(extraInParsed);

            string[] forbiddenPhrases = { "call before", "use this", "only tool", "instead of guessing" };
            var allNames = ExpectedDescriptions.Keys.ToList();

            foreach (var s in surfaces)
            {
                Assert.True(ExpectedDescriptions.TryGetValue(s.Name, out var expected), $"Unknown tool name '{s.Name}' in {s.File}");
                Assert.Equal(expected, s.Description);

                string desc = s.Description;
                Assert.False(string.IsNullOrWhiteSpace(desc), $"{s.Name}: description is empty");
                Assert.True(desc.Length <= 200, $"{s.Name}: description length {desc.Length} > 200");

                foreach (var phrase in forbiddenPhrases)
                {
                    Assert.False(
                        desc.IndexOf(phrase, StringComparison.OrdinalIgnoreCase) >= 0,
                        $"{s.Name}: description contains forbidden anti-pattern phrase '{phrase}'");
                }

                foreach (var otherName in allNames)
                {
                    if (otherName == s.Name)
                    {
                        continue;
                    }

                    Assert.False(
                        desc.IndexOf(otherName, StringComparison.Ordinal) >= 0,
                        $"{s.Name}: description contains other tool name '{otherName}'");
                }
            }

            int totalLength = ExpectedDescriptions.Values.Sum(d => d.Length);
            Assert.True(totalLength < 8000, $"Total description length {totalLength} >= 8000");
        }
    }
}
