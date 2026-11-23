using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;

namespace RimAssistant.Automations
{
    public sealed class TemplateDef
    {
        public string defName;
        public string name;
        public TriggerDef trigger = new TriggerDef();
        public SourceDef source = new SourceDef();
        public ActionDef action = new ActionDef();
        public int defaultIntervalTicks = 2500;
        public int defaultLimitPerPass = 10;
        public string defaultSortMode = "score";
    }

    public sealed class TemplateParseResult
    {
        public List<TemplateDef> Templates { get; set; } = new List<TemplateDef>();
        public List<string> Errors { get; set; } = new List<string>();
    }

    /// <summary>
    /// Pure BCL parser and repository for automation rule templates.
    /// Has no Verse or RimWorld dependencies so it can be compiled directly into unit tests.
    /// </summary>
    public static class AutomationTemplates
    {
        public static Func<string> TemplatesPathProvider;
        public static Action<string> WarningLogger;

        private static readonly object Lock = new object();
        private static List<TemplateDef> _cachedTemplates;
        private static bool _loaded;

        public static void ResetCache()
        {
            lock (Lock)
            {
                _cachedTemplates = null;
                _loaded = false;
            }
        }

        public static List<TemplateDef> GetLoadedTemplates()
        {
            if (_loaded)
            {
                return _cachedTemplates ?? new List<TemplateDef>();
            }

            lock (Lock)
            {
                if (_loaded)
                {
                    return _cachedTemplates ?? new List<TemplateDef>();
                }

                _cachedTemplates = LoadFromDisk();
                _loaded = true;
                return _cachedTemplates;
            }
        }

        private static List<TemplateDef> LoadFromDisk()
        {
            string path = null;
            try
            {
                path = TemplatesPathProvider != null ? TemplatesPathProvider() : null;
            }
            catch (Exception ex)
            {
                WarningLogger?.Invoke("[RimAssistant] Automations templates: failed to resolve path: " + ex.Message);
            }

            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return new List<TemplateDef>();
            }

            try
            {
                string xml = File.ReadAllText(path, Encoding.UTF8);
                TemplateParseResult result = Parse(xml);
                if (result.Errors != null && result.Errors.Count > 0)
                {
                    foreach (string err in result.Errors)
                    {
                        WarningLogger?.Invoke("[RimAssistant] Automations templates: " + err);
                    }
                }
                return result.Templates ?? new List<TemplateDef>();
            }
            catch (Exception ex)
            {
                WarningLogger?.Invoke("[RimAssistant] Automations templates: failed to read file: " + ex.Message);
                return new List<TemplateDef>();
            }
        }

        public static List<TemplateDef> Parse(string xml, out List<string> errors)
        {
            TemplateParseResult res = Parse(xml);
            errors = res.Errors;
            return res.Templates;
        }

        public static TemplateParseResult Parse(string xml)
        {
            var result = new TemplateParseResult();
            if (string.IsNullOrWhiteSpace(xml))
            {
                return result;
            }

            var doc = new XmlDocument();
            try
            {
                doc.LoadXml(xml);
            }
            catch (Exception ex)
            {
                result.Errors.Add("Failed to parse templates XML: " + ex.Message);
                return result;
            }

            XmlElement root = doc.DocumentElement;
            if (root == null || !string.Equals(root.Name, "AutomationsTemplates", StringComparison.OrdinalIgnoreCase))
            {
                result.Errors.Add("Root element must be <AutomationsTemplates>");
                return result;
            }

            foreach (XmlNode node in root.ChildNodes)
            {
                if (node.NodeType != XmlNodeType.Element || !string.Equals(node.Name, "Template", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                XmlElement templateElem = (XmlElement)node;
                ParseTemplateElement(templateElem, result);
            }

            return result;
        }

        private static void ParseTemplateElement(XmlElement elem, TemplateParseResult result)
        {
            string defName = elem.SelectSingleNode("defName")?.InnerText?.Trim()
                ?? elem.GetAttribute("defName")?.Trim();
            string name = elem.SelectSingleNode("name")?.InnerText?.Trim()
                ?? elem.GetAttribute("name")?.Trim();

            if (string.IsNullOrWhiteSpace(defName))
            {
                result.Errors.Add("Template is missing defName");
                return;
            }

            var template = new TemplateDef
            {
                defName = defName,
                name = !string.IsNullOrWhiteSpace(name) ? name : defName
            };

            XmlElement triggerElem = elem.SelectSingleNode("trigger") as XmlElement;
            if (triggerElem != null)
            {
                string modeStr = triggerElem.GetAttribute("mode");
                if (string.Equals(modeStr, "Always", StringComparison.OrdinalIgnoreCase))
                {
                    template.trigger.mode = PipelineTriggerMode.Always;
                }
                else
                {
                    template.trigger.mode = PipelineTriggerMode.Stock;
                }

                string thingDefName = triggerElem.GetAttribute("thingDefName");
                if (!string.IsNullOrWhiteSpace(thingDefName))
                {
                    template.trigger.thingDefName = thingDefName.Trim();
                }

                string countStr = triggerElem.GetAttribute("count");
                if (int.TryParse(countStr, out int countVal))
                {
                    template.trigger.count = countVal;
                }
            }

            XmlElement sourceElem = elem.SelectSingleNode("source") as XmlElement;
            if (sourceElem != null)
            {
                string selectorType = sourceElem.GetAttribute("selectorType");
                if (!SelectorOps.IsKnownSelector(selectorType))
                {
                    result.Errors.Add($"Template '{defName}' has unknown selectorType '{selectorType}'");
                    return;
                }
                template.source.selectorType = selectorType.Trim();

                string areaRefStr = sourceElem.GetAttribute("areaRef");
                if (string.Equals(areaRefStr, "home", StringComparison.OrdinalIgnoreCase))
                {
                    template.source.areaRef = AutomationAreaRef.Home;
                }
                else if (string.Equals(areaRefStr, "zone", StringComparison.OrdinalIgnoreCase))
                {
                    template.source.areaRef = AutomationAreaRef.Zone;
                }
                else
                {
                    template.source.areaRef = AutomationAreaRef.None;
                }

                string zoneIdStr = sourceElem.GetAttribute("zoneId");
                if (int.TryParse(zoneIdStr, out int zid))
                {
                    template.source.zoneId = zid;
                }

                string wildOnlyStr = sourceElem.GetAttribute("wildOnly");
                if (bool.TryParse(wildOnlyStr, out bool wo))
                {
                    template.source.wildOnly = wo;
                }

                foreach (XmlNode child in sourceElem.ChildNodes)
                {
                    if (child.NodeType == XmlNodeType.Element && string.Equals(child.Name, "defName", StringComparison.OrdinalIgnoreCase))
                    {
                        string dn = child.InnerText?.Trim();
                        if (!string.IsNullOrEmpty(dn))
                        {
                            template.source.defNames.Add(dn);
                        }
                    }
                }
            }
            else
            {
                result.Errors.Add($"Template '{defName}' is missing <source> element");
                return;
            }

            XmlElement actionElem = elem.SelectSingleNode("action") as XmlElement;
            if (actionElem != null)
            {
                string desDefName = actionElem.GetAttribute("designationDefName");
                if (!SelectorOps.IsAllowedAction(desDefName))
                {
                    result.Errors.Add($"Template '{defName}' has unknown or unallowed designationDefName '{desDefName}'");
                    return;
                }
                template.action.designationDefName = desDefName.Trim();

                string cleanupStr = actionElem.GetAttribute("cleanup");
                if (string.Equals(cleanupStr, "None", StringComparison.OrdinalIgnoreCase))
                {
                    template.action.cleanup = CleanupPolicy.None;
                }
                else
                {
                    template.action.cleanup = CleanupPolicy.OwnOnly;
                }
            }
            else
            {
                result.Errors.Add($"Template '{defName}' is missing <action> element");
                return;
            }

            XmlElement defaultsElem = elem.SelectSingleNode("defaults") as XmlElement;
            if (defaultsElem != null)
            {
                string itStr = defaultsElem.GetAttribute("intervalTicks");
                if (int.TryParse(itStr, out int itVal))
                {
                    template.defaultIntervalTicks = itVal;
                }

                string lpStr = defaultsElem.GetAttribute("limitPerPass");
                if (int.TryParse(lpStr, out int lpVal))
                {
                    template.defaultLimitPerPass = lpVal;
                }

                string smStr = defaultsElem.GetAttribute("sortMode");
                if (!string.IsNullOrWhiteSpace(smStr))
                {
                    template.defaultSortMode = smStr.Trim();
                }
            }

            result.Templates.Add(template);
        }

        public static PipelineRule CreateEmptyRule(int nextId, int mapTile = -1)
        {
            return new PipelineRule
            {
                id = nextId,
                name = "New Rule",
                enabled = true,
                dryRun = false,
                intervalTicks = 2500,
                limitPerPass = 10,
                mapTile = mapTile,
                sortMode = "score",
                trigger = new TriggerDef
                {
                    mode = PipelineTriggerMode.Always,
                    thingDefName = null,
                    count = 0
                },
                source = new SourceDef
                {
                    selectorType = "plantsHarvestable",
                    areaRef = AutomationAreaRef.None,
                    zoneId = -1,
                    defNames = new List<string>(),
                    wildOnly = false
                },
                action = new ActionDef
                {
                    designationDefName = "HarvestPlant",
                    cleanup = CleanupPolicy.OwnOnly
                },
                ownThings = new List<OwnThingRecord>(),
                ownCells = new List<OwnCellRecord>()
            };
        }

        public static PipelineRule Materialize(TemplateDef template, int nextId, int mapTile = -1)
        {
            if (template == null)
            {
                return CreateEmptyRule(nextId, mapTile);
            }

            var rule = new PipelineRule
            {
                id = nextId,
                name = !string.IsNullOrWhiteSpace(template.name) ? template.name : (template.defName ?? "Rule"),
                enabled = true,
                dryRun = false,
                intervalTicks = template.defaultIntervalTicks > 0 ? template.defaultIntervalTicks : 2500,
                limitPerPass = template.defaultLimitPerPass > 0 ? template.defaultLimitPerPass : 10,
                mapTile = mapTile,
                sortMode = !string.IsNullOrWhiteSpace(template.defaultSortMode) ? template.defaultSortMode : "score",
                trigger = new TriggerDef
                {
                    mode = template.trigger?.mode ?? PipelineTriggerMode.Stock,
                    thingDefName = template.trigger?.thingDefName,
                    count = template.trigger?.count ?? 0
                },
                source = new SourceDef
                {
                    selectorType = template.source?.selectorType ?? "plantsHarvestable",
                    areaRef = template.source?.areaRef ?? AutomationAreaRef.None,
                    zoneId = template.source?.zoneId ?? -1,
                    areaLabel = template.source?.areaLabel,
                    invertArea = template.source?.invertArea ?? false,
                    radiusCells = template.source?.radiusCells ?? 30,
                    defNames = template.source?.defNames != null ? new List<string>(template.source.defNames) : new List<string>(),
                    wildOnly = template.source?.wildOnly ?? false,
                    skipAggressive = template.source?.skipAggressive ?? false,
                    allowSaplings = template.source?.allowSaplings ?? false,
                    forceFullyMature = template.source?.forceFullyMature ?? false,
                    unforbidCorpses = template.source?.unforbidCorpses ?? true,
                    unforbidAllCorpses = template.source?.unforbidAllCorpses ?? false,
                    unforbidHumanCorpses = template.source?.unforbidHumanCorpses ?? false,
                    huntingResource = template.source?.huntingResource ?? "meat",
                    checkRoofSupport = template.source?.checkRoofSupport ?? true,
                    checkRoofSupportAdvanced = template.source?.checkRoofSupportAdvanced ?? false,
                    mineThickRoofs = template.source?.mineThickRoofs ?? true,
                    checkRoomDivision = template.source?.checkRoomDivision ?? true,
                    controlDeepDrills = template.source?.controlDeepDrills ?? false,
                    deconstructAncientDangerWhenFogged = template.source?.deconstructAncientDangerWhenFogged ?? false
                },
                action = new ActionDef
                {
                    designationDefName = template.action?.designationDefName ?? "HarvestPlant",
                    cleanup = template.action?.cleanup ?? CleanupPolicy.OwnOnly
                },
                ownThings = new List<OwnThingRecord>(),
                ownCells = new List<OwnCellRecord>()
            };

            return rule;
        }
    }
}
