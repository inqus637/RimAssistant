using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace RimAssistant.Automations
{
    public delegate void ActionExecutor(PipelineRule rule, Map map, SelectorTarget target);

    /// <summary>
    /// Whitelist-enforced registry of designation actions for the Automations pipeline.
    /// Supports safe resource/food gathering designations:
    /// CutPlant, HarvestPlant, Mine, Haul, Deconstruct, Hunt, and Monitor.
    /// </summary>
    public static class ActionRegistry
    {
        private static readonly Dictionary<string, ActionExecutor> _actions =
            new Dictionary<string, ActionExecutor>(StringComparer.OrdinalIgnoreCase);

        static ActionRegistry()
        {
            Register("CutPlant", ExecuteCutPlant);
            Register("HarvestPlant", ExecuteHarvestPlant);
            Register("Mine", ExecuteMine);
            Register("Haul", ExecuteHaul);
            Register("Deconstruct", ExecuteDeconstruct);
            Register("Monitor", ExecuteMonitor);
            Register("Hunt", ExecuteHunt);
        }

        public static void Register(string actionName, ActionExecutor executor)
        {
            if (!string.IsNullOrEmpty(actionName) && executor != null)
            {
                _actions[actionName] = executor;
            }
        }

        public static bool Execute(string actionName, PipelineRule rule, Map map, SelectorTarget target)
        {
            if (!SelectorOps.IsAllowedAction(actionName))
            {
                Log.Warning("[RimAssistant] Denied action execution: unknown or unsafe designation '" + actionName + "'");
                return false;
            }

            if (_actions.TryGetValue(actionName, out ActionExecutor executor))
            {
                executor(rule, map, target);
                return true;
            }

            Log.Warning("[RimAssistant] Missing action executor for whitelisted action '" + actionName + "'");
            return false;
        }

        public static DesignationDef GetDesignationDef(string actionName)
        {
            string desName = SelectorOps.DesignationNameForAction(actionName);
            if (desName == null)
            {
                if (!string.IsNullOrEmpty(actionName) && !string.Equals(actionName, "Monitor", StringComparison.OrdinalIgnoreCase))
                {
                    Log.Warning("[RimAssistant] Unknown action designation: '" + actionName + "'");
                }
                return null;
            }

            switch (desName)
            {
                case "CutPlant":
                    return DesignationDefOf.CutPlant;
                case "HarvestPlant":
                    return DesignationDefOf.HarvestPlant;
                case "Mine":
                    return DesignationDefOf.Mine;
                case "Haul":
                    return DesignationDefOf.Haul;
                case "Deconstruct":
                    return DesignationDefOf.Deconstruct;
                case "Hunt":
                    return DesignationDefOf.Hunt;
                default:
                    return null;
            }
        }

        private static void AddThingDesignation(PipelineRule rule, Map map, Thing thing, DesignationDef desDef)
        {
            if (thing == null || !thing.Spawned || map.designationManager.DesignationOn(thing, desDef) != null)
            {
                return;
            }

            map.designationManager.AddDesignation(new Designation(thing, desDef));
            rule.ownThings.Add(new OwnThingRecord { thingId = thing.thingIDNumber, mapTile = map.Tile });
        }

        private static void ExecuteCutPlant(PipelineRule rule, Map map, SelectorTarget target)
        {
            if (target?.Thing is Plant plant)
            {
                AddThingDesignation(rule, map, plant, DesignationDefOf.CutPlant);
            }
        }

        private static void ExecuteHarvestPlant(PipelineRule rule, Map map, SelectorTarget target)
        {
            if (target?.Thing is Plant plant)
            {
                AddThingDesignation(rule, map, plant, DesignationDefOf.HarvestPlant);
            }
        }

        private static void ExecuteMine(PipelineRule rule, Map map, SelectorTarget target)
        {
            if (target != null && target.Cell.InBounds(map) && map.designationManager.DesignationAt(target.Cell, DesignationDefOf.Mine) == null)
            {
                map.designationManager.AddDesignation(new Designation(target.Cell, DesignationDefOf.Mine));
                rule.ownCells.Add(new OwnCellRecord { x = target.Cell.x, z = target.Cell.z, mapTile = map.Tile });
            }
        }

        private static void ExecuteHaul(PipelineRule rule, Map map, SelectorTarget target)
        {
            AddThingDesignation(rule, map, target?.Thing, DesignationDefOf.Haul);
        }

        private static void ExecuteDeconstruct(PipelineRule rule, Map map, SelectorTarget target)
        {
            if (target?.Thing is Building building)
            {
                AddThingDesignation(rule, map, building, DesignationDefOf.Deconstruct);
            }
        }

        private static void ExecuteMonitor(PipelineRule rule, Map map, SelectorTarget target)
        {
            // no-op: occupancy log only
        }

        private static void ExecuteHunt(PipelineRule rule, Map map, SelectorTarget target)
        {
            if (target?.Thing is Pawn pawn)
            {
                AddThingDesignation(rule, map, pawn, DesignationDefOf.Hunt);
            }
        }
    }
}
