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
    /// Tool providing a colonist's inventory, worn apparel, and equipped items.
    /// </summary>
    public class GetPawnInventoryTool : ITool
    {
        public string Name => "get_pawn_inventory";

        public string Description => "A pawn's carried items, worn apparel and equipped weapons.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                pawn_id = new
                {
                    type = "integer",
                    description = "Pawn thingIDNumber"
                }
            },
            required = new[] { "pawn_id" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "pawn_id");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (!ToolArgs.TryGetInt(args, "pawn_id", out int pawnId, out string pawnIdErr))
            {
                return JsonConvert.SerializeObject(new { error = pawnIdErr });
            }

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                var pawn = map.mapPawns?.AllPawnsSpawned?.FirstOrDefault(p => p != null && p.thingIDNumber == pawnId);
                if (pawn == null)
                {
                    return JsonConvert.SerializeObject(new { error = $"pawn {pawnId} not found" });
                }

                bool isColonist = pawn.RaceProps?.Humanlike == true && (pawn.IsColonist || pawn.Faction == Faction.OfPlayer);
                if (!isColonist)
                {
                    return JsonConvert.SerializeObject(new { error = $"pawn {pawnId} is not a colonist" });
                }

                var inventoryList = new List<string>();
                if (pawn.inventory?.innerContainer != null)
                {
                    foreach (var item in pawn.inventory.innerContainer)
                    {
                        if (item != null)
                        {
                            inventoryList.Add(FormatEntry(item, true));
                        }
                    }
                }

                var wornList = new List<string>();
                bool hasTattered = false;
                bool hasTainted = false;
                if (pawn.apparel?.WornApparel != null)
                {
                    foreach (var item in pawn.apparel.WornApparel)
                    {
                        if (item != null)
                        {
                            wornList.Add(FormatEntry(item, false));
                            if (item.MaxHitPoints > 0 && (float)item.HitPoints / item.MaxHitPoints < 0.5f)
                            {
                                hasTattered = true;
                            }
                            if (item.WornByCorpse)
                            {
                                hasTainted = true;
                            }
                        }
                    }
                }

                var equipmentList = new List<string>();
                if (pawn.equipment?.AllEquipmentListForReading != null)
                {
                    foreach (var item in pawn.equipment.AllEquipmentListForReading)
                    {
                        if (item != null)
                        {
                            equipmentList.Add(FormatEntry(item, false));
                        }
                    }
                }

                bool violentCapable = !pawn.WorkTagIsDisabled(WorkTags.Violent);
                double comfyTempMin = Math.Round((double)pawn.GetStatValue(StatDefOf.ComfyTemperatureMin), 1);
                double comfyTempMax = Math.Round((double)pawn.GetStatValue(StatDefOf.ComfyTemperatureMax), 1);

                return JsonConvert.SerializeObject(new
                {
                    pawn_id = pawnId,
                    violent_capable = violentCapable,
                    comfy_temp_min = comfyTempMin,
                    comfy_temp_max = comfyTempMax,
                    has_tattered = hasTattered,
                    has_tainted = hasTainted,
                    inventory = inventoryList,
                    worn = wornList,
                    equipment = equipmentList,
                    counts = new
                    {
                        inventory = inventoryList.Count,
                        worn = wornList.Count,
                        equipment = equipmentList.Count,
                        total = inventoryList.Count + wornList.Count + equipmentList.Count
                    },
                    inventory_count = inventoryList.Count,
                    worn_count = wornList.Count,
                    equipment_count = equipmentList.Count
                });
            }).ConfigureAwait(false);
        }

        private static string FormatEntry(Thing thing, bool includeStackCount)
        {
            if (thing == null) return "";
            string defName = thing.def?.defName ?? "unknown";
            string quality = "";
            if (QualityUtility.TryGetQuality(thing, out var qc) && qc != QualityCategory.Normal)
            {
                quality = $" ({qc.GetLabelShort()})";
            }

            if (includeStackCount)
            {
                return $"{defName} x{thing.stackCount}{quality}";
            }
            return $"{defName}{quality}";
        }
    }
}
