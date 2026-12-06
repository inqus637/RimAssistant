using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace RimAssistant.Automations
{
    /// <summary>
    /// Pure BCL migration helper from v0 AutomationRule JSON schema to v1 PipelineRule.
    /// Maps legacy Wood, Food, Sow, and Harvest rules to declarative pipeline triggers,
    /// sources, and actions.
    /// </summary>
    public static class AutomationMigration
    {
        // Legacy Russian rule names from pre-English saves, kept for migration.
        public const string WoodName = "\u0417\u0430\u0433\u043e\u0442\u043e\u0432\u043a\u0430 \u0434\u0440\u0435\u0432\u0435\u0441\u0438\u043d\u044b";
        public const string FoodName = "\u0421\u0431\u043e\u0440 \u0435\u0434\u044b";
        public const string SowName = "\u041c\u043e\u043d\u0438\u0442\u043e\u0440\u0438\u043d\u0433 \u043f\u043e\u0441\u0430\u0434\u043e\u043a";
        public const string HarvestName = "\u0421\u0431\u043e\u0440 \u0443\u0440\u043e\u0436\u0430\u044f";

        public static bool IsV0Json(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return false;
            }

            return json.IndexOf("\"kind\"", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static List<PipelineRule> MigrateV0Rules(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return new List<PipelineRule>();
            }

            var result = new List<PipelineRule>();
            JArray array = JArray.Parse(json);
            foreach (JToken token in array)
            {
                if (token is JObject obj)
                {
                    result.Add(MigrateV0Rule(obj));
                }
            }

            return result;
        }

        public static PipelineRule MigrateV0Rule(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            return MigrateV0Rule(JObject.Parse(json));
        }

        public static PipelineRule MigrateV0Rule(JObject obj)
        {
            if (obj == null)
            {
                return null;
            }

            int kind = ParseKind(obj["kind"]);
            int id = obj["id"]?.Value<int>() ?? 0;
            bool enabled = obj["enabled"]?.Value<bool>() ?? true;
            bool dryRun = obj["dryRun"]?.Value<bool>() ?? false;
            string targetDefName = obj["targetDefName"]?.Value<string>();
            int targetCount = obj["targetCount"]?.Value<int>() ?? 100;
            AutomationAreaRef areaRef = ParseAreaRef(obj["areaRef"]);
            int zoneId = obj["zoneId"]?.Value<int>() ?? -1;
            int mapTile = obj["mapTile"]?.Value<int>() ?? -1;
            int intervalTicks = obj["intervalTicks"]?.Value<int>() ?? 2500;
            int limitPerPass = obj["limitPerPass"]?.Value<int>() ?? 10;
            int lastRunTick = obj["lastRunTick"]?.Value<int>() ?? 0;

            List<OwnThingRecord> ownThings = obj["ownThings"]?.ToObject<List<OwnThingRecord>>() ?? new List<OwnThingRecord>();
            List<OwnCellRecord> ownCells = obj["ownCells"]?.ToObject<List<OwnCellRecord>>() ?? new List<OwnCellRecord>();

            return FromLegacy(
                kind,
                id,
                enabled,
                dryRun,
                targetDefName,
                targetCount,
                areaRef,
                zoneId,
                mapTile,
                intervalTicks,
                limitPerPass,
                lastRunTick,
                ownThings,
                ownCells);
        }

        public static PendingRuleProposal MigrateV0Pending(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            JObject obj = JObject.Parse(json);
            int kind = ParseKind(obj["kind"]);
            string targetDefName = obj["targetDefName"]?.Value<string>();
            int targetCount = obj["targetCount"]?.Value<int>() ?? 100;
            AutomationAreaRef areaRef = ParseAreaRef(obj["areaRef"]);
            int zoneId = obj["zoneId"]?.Value<int>() ?? -1;
            int mapTile = obj["mapTile"]?.Value<int>() ?? -1;
            int limitPerPass = obj["limitPerPass"]?.Value<int>() ?? 10;
            int createdTick = obj["createdTick"]?.Value<int>() ?? 0;
            string note = obj["note"]?.Value<string>();

            PipelineRule template = FromLegacy(
                kind,
                id: 0,
                enabled: true,
                dryRun: false,
                targetDefName: targetDefName,
                targetCount: targetCount,
                areaRef: areaRef,
                zoneId: zoneId,
                mapTile: mapTile,
                intervalTicks: 2500,
                limitPerPass: limitPerPass);

            return new PendingRuleProposal
            {
                name = template.name,
                trigger = template.trigger,
                source = template.source,
                action = template.action,
                mapTile = template.mapTile,
                limitPerPass = template.limitPerPass,
                createdTick = createdTick,
                note = note,
                sortMode = template.sortMode
            };
        }

        public static PipelineRule FromLegacy(
            int kind,
            int id = 0,
            bool enabled = true,
            bool dryRun = false,
            string targetDefName = null,
            int targetCount = 100,
            AutomationAreaRef areaRef = AutomationAreaRef.None,
            int zoneId = -1,
            int mapTile = -1,
            int intervalTicks = 2500,
            int limitPerPass = 10,
            int lastRunTick = 0,
            List<OwnThingRecord> ownThings = null,
            List<OwnCellRecord> ownCells = null)
        {
            var rule = new PipelineRule
            {
                id = id,
                enabled = enabled,
                dryRun = dryRun,
                lastRunTick = lastRunTick,
                intervalTicks = intervalTicks,
                limitPerPass = limitPerPass,
                mapTile = mapTile,
                sortMode = "score",
                ownThings = ownThings ?? new List<OwnThingRecord>(),
                ownCells = ownCells ?? new List<OwnCellRecord>()
            };

            rule.source.areaRef = areaRef;
            rule.source.zoneId = zoneId;

            switch (kind)
            {
                case 0: // Wood
                    rule.name = WoodName;
                    rule.source.selectorType = "plantsMature";
                    rule.source.defNames = new List<string>();
                    rule.source.wildOnly = false;
                    rule.action.designationDefName = "CutPlant";
                    rule.action.cleanup = CleanupPolicy.OwnOnly;
                    rule.trigger.mode = PipelineTriggerMode.Stock;
                    rule.trigger.thingDefName = !string.IsNullOrWhiteSpace(targetDefName) ? targetDefName : AutomationKeys.Wood;
                    rule.trigger.count = targetCount;
                    break;

                case 1: // Food
                    rule.name = FoodName;
                    rule.source.selectorType = "plantsHarvestable";
                    rule.source.defNames = new List<string>();
                    rule.source.wildOnly = true;
                    rule.action.designationDefName = "HarvestPlant";
                    rule.action.cleanup = CleanupPolicy.OwnOnly;
                    rule.trigger.mode = PipelineTriggerMode.Stock;
                    rule.trigger.thingDefName = !string.IsNullOrWhiteSpace(targetDefName) ? targetDefName : AutomationKeys.Food;
                    rule.trigger.count = targetCount;
                    break;

                case 2: // Sow
                    rule.name = SowName;
                    rule.source.selectorType = "zoneEmptyCells";
                    rule.source.defNames = !string.IsNullOrWhiteSpace(targetDefName) ? new List<string> { targetDefName } : new List<string>();
                    rule.source.wildOnly = false;
                    rule.action.designationDefName = "Monitor";
                    rule.action.cleanup = CleanupPolicy.None;
                    rule.trigger.mode = PipelineTriggerMode.Stock;
                    rule.trigger.thingDefName = targetDefName;
                    rule.trigger.count = targetCount;
                    break;

                case 3: // Harvest
                default:
                    rule.name = HarvestName;
                    rule.source.selectorType = "plantsHarvestable";
                    rule.source.defNames = !string.IsNullOrWhiteSpace(targetDefName) ? new List<string> { targetDefName } : new List<string>();
                    rule.source.wildOnly = false;
                    rule.action.designationDefName = "HarvestPlant";
                    rule.action.cleanup = CleanupPolicy.OwnOnly;
                    rule.trigger.mode = PipelineTriggerMode.Always;
                    rule.trigger.thingDefName = targetDefName;
                    rule.trigger.count = targetCount;
                    break;
            }

            return rule;
        }

        private static int ParseKind(JToken token)
        {
            if (token == null)
            {
                return 0;
            }

            if (token.Type == JTokenType.Integer)
            {
                return token.Value<int>();
            }

            string s = token.Value<string>();
            if (string.Equals(s, "wood", StringComparison.OrdinalIgnoreCase)) return 0;
            if (string.Equals(s, "food", StringComparison.OrdinalIgnoreCase)) return 1;
            if (string.Equals(s, "sow", StringComparison.OrdinalIgnoreCase)) return 2;
            if (string.Equals(s, "harvest", StringComparison.OrdinalIgnoreCase)) return 3;

            if (int.TryParse(s, out int parsed))
            {
                return parsed;
            }

            return 0;
        }

        public static AutomationAreaRef ParseAreaRef(JToken token)
        {
            if (token == null)
            {
                return AutomationAreaRef.None;
            }

            if (token.Type == JTokenType.Integer)
            {
                return ParseAreaRef(token.Value<int>());
            }

            string s = token.Value<string>();
            return ParseAreaRef(s);
        }

        public static AutomationAreaRef ParseAreaRef(string s)
        {
            if (string.IsNullOrWhiteSpace(s))
            {
                return AutomationAreaRef.None;
            }

            s = s.Trim();
            if (int.TryParse(s, out int intVal))
            {
                return ParseAreaRef(intVal);
            }

            if (string.Equals(s, "none", StringComparison.OrdinalIgnoreCase)) return AutomationAreaRef.None;
            if (string.Equals(s, "home", StringComparison.OrdinalIgnoreCase)) return AutomationAreaRef.Home;
            if (string.Equals(s, "zone", StringComparison.OrdinalIgnoreCase)) return AutomationAreaRef.Zone;
            if (string.Equals(s, "base", StringComparison.OrdinalIgnoreCase)) return AutomationAreaRef.Base;
            // Legacy Russian area keyword aliases from pre-English saves.
            if (string.Equals(s, "\u0431\u0430\u0437\u0430", StringComparison.OrdinalIgnoreCase)) return AutomationAreaRef.Base;
            if (string.Equals(s, "area", StringComparison.OrdinalIgnoreCase)) return AutomationAreaRef.Area;
            if (string.Equals(s, "\u043e\u0431\u043b\u0430\u0441\u0442\u044c", StringComparison.OrdinalIgnoreCase)) return AutomationAreaRef.Area;

            if (Enum.TryParse<AutomationAreaRef>(s, true, out var parsed))
            {
                return parsed;
            }

            return AutomationAreaRef.None;
        }

        public static AutomationAreaRef ParseAreaRef(int val)
        {
            if (val == 3)
            {
                return AutomationAreaRef.Base;
            }

            return (AutomationAreaRef)val;
        }

        /// <summary>
        /// Pure helper for migrating legacy rule map tiles: if the rule already has a non-negative
        /// mapTile, it is kept as-is and needsWarning is false. If ruleMapTile is &lt; 0, it receives
        /// loadMapTile (if non-negative) or remains -1, and needsWarning is true to indicate a warning
        /// must be logged.
        /// </summary>
        public static int ResolveMigratedMapTile(int ruleMapTile, int loadMapTile, out bool needsWarning)
        {
            if (ruleMapTile >= 0)
            {
                needsWarning = false;
                return ruleMapTile;
            }

            needsWarning = true;
            return loadMapTile >= 0 ? loadMapTile : -1;
        }

        /// <summary>
        /// Scans text and extracts top-level JSON objects delimited by '{' and '}'.
        /// Respects string literals and escape sequences within strings.
        /// If the text ends while an object is still open (unclosed '{'), the unclosed segment
        /// is also extracted so downstream parsers can report the syntax error on that element.
        /// </summary>
        public static List<string> ExtractTopLevelObjects(string text)
        {
            var list = new List<string>();
            if (string.IsNullOrWhiteSpace(text))
            {
                return list;
            }

            bool inString = false;
            bool escape = false;
            int depth = 0;
            int startIndex = -1;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];

                if (inString)
                {
                    if (escape)
                    {
                        escape = false;
                    }
                    else if (c == '\\')
                    {
                        escape = true;
                    }
                    else if (c == '"')
                    {
                        inString = false;
                    }
                }
                else
                {
                    if (c == '"')
                    {
                        inString = true;
                    }
                    else if (c == '{')
                    {
                        if (depth == 0)
                        {
                            startIndex = i;
                        }
                        depth++;
                    }
                    else if (c == '}')
                    {
                        if (depth > 0)
                        {
                            depth--;
                            if (depth == 0 && startIndex >= 0)
                            {
                                list.Add(text.Substring(startIndex, i - startIndex + 1));
                                startIndex = -1;
                            }
                        }
                    }
                }
            }

            if (startIndex >= 0 && startIndex < text.Length)
            {
                list.Add(text.Substring(startIndex));
            }

            return list;
        }

        /// <summary>
        /// Tolerant loader for automation rules JSON (v0 or v1).
        /// Parses elements independently so a corrupt or malformed entry does not wipe out
        /// valid rules. Skips invalid or duplicate entries and returns reasons in skipped.
        /// </summary>
        public static bool TryParseRulesTolerant(string json, out List<PipelineRule> rules, out List<string> skipped)
        {
            rules = new List<PipelineRule>();
            skipped = new List<string>();

            if (string.IsNullOrWhiteSpace(json))
            {
                return true;
            }

            bool isV0 = IsV0Json(json);
            var seenIds = new HashSet<int>();
            var parsedObjects = new List<JObject>();
            bool parsedAsArray = false;

            try
            {
                JArray array = JArray.Parse(json);
                parsedAsArray = true;
                for (int i = 0; i < array.Count; i++)
                {
                    JToken token = array[i];
                    if (token is JObject obj)
                    {
                        parsedObjects.Add(obj);
                    }
                    else
                    {
                        skipped.Add($"Array element #{i} is not a JSON object: " + (token?.ToString(Newtonsoft.Json.Formatting.None) ?? "null"));
                    }
                }
            }
            catch (Exception ex)
            {
                parsedAsArray = false;
                skipped.Add("Array document parse failed: " + ex.Message);
            }

            if (!parsedAsArray)
            {
                List<string> rawObjects = ExtractTopLevelObjects(json);
                if (rawObjects.Count == 0)
                {
                    skipped.Add("No valid JSON object structures found in input");
                }
                else
                {
                    for (int i = 0; i < rawObjects.Count; i++)
                    {
                        string raw = rawObjects[i];
                        try
                        {
                            JObject obj = JObject.Parse(raw);
                            parsedObjects.Add(obj);
                        }
                        catch (Exception ex)
                        {
                            skipped.Add($"Failed to parse JSON object #{i}: {ex.Message}");
                        }
                    }
                }
            }

            for (int i = 0; i < parsedObjects.Count; i++)
            {
                JObject obj = parsedObjects[i];
                try
                {
                    PipelineRule rule = isV0 ? MigrateV0Rule(obj) : obj.ToObject<PipelineRule>();
                    if (rule == null)
                    {
                        skipped.Add($"Rule object #{i} deserialized to null");
                        continue;
                    }

                    if (seenIds.Contains(rule.id))
                    {
                        skipped.Add($"Duplicate rule id {rule.id} on rule '{rule.name ?? "unnamed"}'");
                        continue;
                    }

                    seenIds.Add(rule.id);
                    rules.Add(rule);
                }
                catch (Exception ex)
                {
                    skipped.Add($"Failed to deserialize rule #{i}: {ex.Message}");
                }
            }

            return rules.Count > 0 || skipped.Count == 0;
        }
    }
}
