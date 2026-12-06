using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;
using RimWorld;
using Verse;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Tool to look up game definitions by category with optional fuzzy query and suggestions.
    /// </summary>
    public class LookupDefsTool : ITool
    {
        public string Name => "lookup_defs";

        public string Description => "Searches game definition names by category (recipes, buildings, plants, items, research, apparel, trade...) with fuzzy match and suggestions.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                category = new
                {
                    type = "string",
                    description = "Def category",
                    @enum = new[] { "recipes", "buildings", "plants", "items", "animals", "worktags", "research", "apparel", "trade" }
                },
                query = new
                {
                    type = "string",
                    description = "Fuzzy filter: defName/label"
                },
                limit = new
                {
                    type = "integer",
                    description = "Max defs (1..60)",
                    @default = 20
                },
                only_unlocked_by_research = new
                {
                    type = "boolean",
                    description = "Filter unlocked defs by research"
                }
            },
            required = new[] { "category" }
        };

        private static readonly HashSet<string> AllowedCategories = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "recipes", "buildings", "plants", "items", "animals", "worktags", "research", "apparel", "trade"
        };

        private sealed class DefEntry
        {
            public string DefName { get; set; }
            public string Label { get; set; }
            public object Dto { get; set; }
        }

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "category", "query", "limit", "only_unlocked_by_research");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            bool onlyUnlocked = ToolArgs.GetBool(args, "only_unlocked_by_research", false);

            string rawCategory = args?["category"]?.ToString();
            string category = string.IsNullOrWhiteSpace(rawCategory) ? "" : rawCategory.Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(category) || !AllowedCategories.Contains(category))
            {
                return JsonConvert.SerializeObject(new
                {
                    error = $"unknown category '{rawCategory}'; allowed: recipes, buildings, plants, items, animals, worktags, research, apparel, trade"
                });
            }

            string rawQuery = args?["query"]?.ToString();
            string query = string.IsNullOrWhiteSpace(rawQuery) ? null : rawQuery.Trim();
            int limit = ToolArgs.GetInt(args, "limit", 20, 1, 60);

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                List<DefEntry> entries;

                switch (category)
                {
                    case "recipes":
                        entries = DefDatabase<RecipeDef>.AllDefs
                            .Where(r => !onlyUnlocked || r.AvailableNow)
                            .OrderBy(r => r.defName, StringComparer.Ordinal)
                            .Select(r => new DefEntry
                            {
                                DefName = r.defName,
                                Label = r.label,
                                Dto = new
                                {
                                    def_name = r.defName,
                                    label = r.label,
                                    ingredients = r.ingredients?.Select(ing => (object)new
                                    {
                                        @def = (ing != null && ing.IsFixedIngredient) ? ing.FixedIngredient?.defName : ing?.filter?.Summary,
                                        count = ing != null ? ing.CountFor(r) : 0f
                                    }).ToList() ?? new List<object>(),
                                    work_table = r.AllRecipeUsers?.FirstOrDefault()?.defName,
                                    products = r.products?.Where(p => p?.thingDef != null).Select(p => p.thingDef.defName).ToList() ?? new List<string>()
                                }
                            }).ToList();
                        break;

                    case "buildings":
                        entries = DefDatabase<ThingDef>.AllDefs
                            // Free architecture-menu buildings (AnimalSleepingSpot, Grave, MarriageSpot, PartySpot, CaravanPackingSpot, CraftingSpot, ButcherSpot)
                            // must be found via lookup_defs category=buildings — otherwise the agent won't learn about the free CraftingSpot/ButcherSpot (starting routes to food and production).
                            .Where(d => d != null && d.category == ThingCategory.Building && d.building != null && !d.building.isNaturalRock && (d.costList != null || d.costStuffCount > 0 || d.designationCategory != null))
                            .Where(d => !onlyUnlocked || d.IsResearchFinished)
                            .OrderBy(d => d.defName, StringComparer.Ordinal)
                            .Select(d => new DefEntry
                            {
                                DefName = d.defName,
                                Label = d.label,
                                Dto = new
                                {
                                    def_name = d.defName,
                                    label = d.label,
                                    cost = d.costList?.Select(c => (object)new
                                    {
                                        @def = c?.thingDef?.defName,
                                        count = c?.count ?? 0
                                    }).ToList() ?? new List<object>(),
                                    size = $"{d.size.x},{d.size.z}",
                                    research = d.researchPrerequisites?.FirstOrDefault()?.defName
                                }
                            }).ToList();
                        break;

                    case "plants":
                        entries = DefDatabase<ThingDef>.AllDefs
                            .Where(d => d != null && d.category == ThingCategory.Plant && d.plant != null)
                            .Where(d => !onlyUnlocked || (Find.CurrentMap != null ? Command_SetPlantToGrow.IsPlantAvailable(d, Find.CurrentMap) : (d.plant.sowResearchPrerequisites == null || d.plant.sowResearchPrerequisites.All(r => r != null && r.IsFinished))))
                            .OrderBy(d => d.defName, StringComparer.Ordinal)
                            .Select(d => new DefEntry
                            {
                                DefName = d.defName,
                                Label = d.label,
                                Dto = new
                                {
                                    def_name = d.defName,
                                    label = d.label,
                                    sowable = d.plant.Sowable,
                                    sow_min_skill = d.plant.sowMinSkill,
                                    fertility_min = d.plant.fertilityMin,
                                    fertility_sensitivity = d.plant.fertilitySensitivity,
                                    grow_days = d.plant.growDays,
                                    harvest_yield = d.plant.harvestYield,
                                    harvest_min_growth = d.plant.harvestMinGrowth,
                                    harvest_tag = d.plant.harvestTag,
                                    sow_tags = d.plant.sowTags ?? new List<string>(),
                                    tree = d.plant.IsTree,
                                    research = d.plant.sowResearchPrerequisites?.Select(r => r?.defName).Where(n => !string.IsNullOrEmpty(n)).ToList() ?? new List<string>()
                                }
                            }).ToList();
                        break;

                    case "items":
                        entries = DefDatabase<ThingDef>.AllDefs
                            .Where(d => d != null && d.category == ThingCategory.Item)
                            .OrderBy(d => d.defName, StringComparer.Ordinal)
                            .Select(d => new DefEntry
                            {
                                DefName = d.defName,
                                Label = d.label,
                                Dto = new
                                {
                                    def_name = d.defName,
                                    label = d.label,
                                    stack = d.stackLimit
                                }
                            }).ToList();
                        break;

                    case "animals":
                        entries = DefDatabase<ThingDef>.AllDefs
                            .Where(d => d != null && d.category == ThingCategory.Pawn && d.race != null && d.race.Animal)
                            .OrderBy(d => d.defName, StringComparer.Ordinal)
                            .Select(d => new DefEntry
                            {
                                DefName = d.defName,
                                Label = d.label,
                                Dto = new
                                {
                                    def_name = d.defName,
                                    label = d.label,
                                    pack = d.race.packAnimal,
                                    herd = d.race.herdAnimal
                                }
                            }).ToList();
                        break;

                    case "worktags":
                        entries = DefDatabase<WorkTypeDef>.AllDefs
                            .OrderBy(w => w.defName, StringComparer.Ordinal)
                            .Select(w => new DefEntry
                            {
                                DefName = w.defName,
                                Label = w.labelShort ?? w.defName,
                                Dto = new
                                {
                                    def_name = w.defName,
                                    label = w.labelShort ?? w.defName,
                                    pawn_label = w.pawnLabel
                                }
                            }).ToList();
                        break;

                    case "research":
                        entries = DefDatabase<ResearchProjectDef>.AllDefs
                            .OrderBy(r => r.defName, StringComparer.Ordinal)
                            .Select(r => new DefEntry
                            {
                                DefName = r.defName,
                                Label = r.label,
                                Dto = new
                                {
                                    def_name = r.defName,
                                    label = r.label,
                                    tech_level = r.techLevel.ToString(),
                                    cost = r.baseCost,
                                    prerequisites = r.prerequisites?.Select(p => p.defName).ToList() ?? new List<string>()
                                }
                            }).ToList();
                        break;

                    case "apparel":
                        entries = DefDatabase<ThingDef>.AllDefs
                            .Where(d => d != null && d.apparel != null)
                            .OrderBy(d => d.defName, StringComparer.Ordinal)
                            .Select(d =>
                            {
                                var groups = d.apparel.bodyPartGroups?.Select(g => g.defName).ToList() ?? new List<string>();
                                var layers = d.apparel.layers?.Select(l => l.defName).ToList() ?? new List<string>();
                                return new DefEntry
                                {
                                    DefName = d.defName,
                                    Label = d.label,
                                    Dto = new
                                    {
                                        def_name = d.defName,
                                        label = d.label,
                                        parts = groups,
                                        body_part_groups = groups,
                                        layers = layers
                                    }
                                };
                            }).ToList();
                        break;

                    case "trade":
                        entries = DefDatabase<ThingDef>.AllDefs
                            .Where(d => d != null && d.category == ThingCategory.Item && d.tradeability != Tradeability.None)
                            .OrderBy(d => d.defName, StringComparer.Ordinal)
                            .Select(d => new DefEntry
                            {
                                DefName = d.defName,
                                Label = d.label,
                                Dto = new
                                {
                                    def_name = d.defName,
                                    label = d.label,
                                    tradeability = d.tradeability.ToString()
                                }
                            }).ToList();
                        break;

                    default:
                        entries = new List<DefEntry>();
                        break;
                }

                var allDefNames = entries.Select(e => e.DefName).ToList();

                List<object> resultDefs;
                List<string> didYouMean = null;

                if (string.IsNullOrWhiteSpace(query))
                {
                    resultDefs = entries.Take(limit).Select(e => e.Dto).ToList();
                }
                else
                {
                    var nameToEntries = new Dictionary<string, List<DefEntry>>(StringComparer.OrdinalIgnoreCase);
                    var candidateNames = new List<string>();

                    foreach (var entry in entries)
                    {
                        if (!string.IsNullOrEmpty(entry.DefName))
                        {
                            if (!nameToEntries.TryGetValue(entry.DefName, out var list))
                            {
                                list = new List<DefEntry>();
                                nameToEntries[entry.DefName] = list;
                                candidateNames.Add(entry.DefName);
                            }
                            list.Add(entry);
                        }

                        if (!string.IsNullOrEmpty(entry.Label))
                        {
                            if (!nameToEntries.TryGetValue(entry.Label, out var list))
                            {
                                list = new List<DefEntry>();
                                nameToEntries[entry.Label] = list;
                                candidateNames.Add(entry.Label);
                            }
                            list.Add(entry);
                        }
                    }

                    var matchedNames = DefFuzzy.TopMatches(query, candidateNames, limit * 2);
                    var matchedDefs = new List<object>();
                    var seenDefNames = new HashSet<string>(StringComparer.Ordinal);

                    foreach (var name in matchedNames)
                    {
                        if (nameToEntries.TryGetValue(name, out var list))
                        {
                            foreach (var entry in list)
                            {
                                if (seenDefNames.Add(entry.DefName))
                                {
                                    matchedDefs.Add(entry.Dto);
                                    if (matchedDefs.Count >= limit)
                                    {
                                        break;
                                    }
                                }
                            }
                        }
                        if (matchedDefs.Count >= limit)
                        {
                            break;
                        }
                    }

                    if (matchedDefs.Count == 0)
                    {
                        resultDefs = new List<object>();
                        didYouMean = DefFuzzy.TopMatches(query, allDefNames, 3);
                    }
                    else
                    {
                        resultDefs = matchedDefs;
                    }
                }

                if (didYouMean != null)
                {
                    return JsonConvert.SerializeObject(new
                    {
                        category = category,
                        query = query,
                        count = 0,
                        limit = limit,
                        defs = resultDefs,
                        did_you_mean = didYouMean
                    });
                }

                return JsonConvert.SerializeObject(new
                {
                    category = category,
                    query = query,
                    count = resultDefs.Count,
                    limit = limit,
                    defs = resultDefs
                });
            }).ConfigureAwait(false);
        }
    }
}
