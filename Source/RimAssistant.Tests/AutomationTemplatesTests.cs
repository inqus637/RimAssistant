using System;
using System.Collections.Generic;
using System.IO;
using RimAssistant.Automations;
using Xunit;

namespace RimAssistant.Tests
{
    public class AutomationTemplatesTests
    {
        private static readonly string RepoDir = FindRepoDir();

        private static string FindRepoDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "Source")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "Templates")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Repo directory not found from " + AppContext.BaseDirectory);
        }

        [Fact]
        public void Parse_ValidXml_ReturnsExpectedTemplates()
        {
            string xml = @"<?xml version=""1.0"" encoding=""utf-8""?>
<AutomationsTemplates>
  <Template>
    <defName>custom_wood</defName>
    <name>Wood Stock</name>
    <trigger mode=""Stock"" thingDefName=""WoodLog"" count=""250"" />
    <source selectorType=""plantsMature"" areaRef=""home"" zoneId=""-1"" wildOnly=""false"">
      <defName>Plant_TreeOak</defName>
      <defName>Plant_TreePine</defName>
    </source>
    <action designationDefName=""CutPlant"" cleanup=""OwnOnly"" />
    <defaults intervalTicks=""3000"" limitPerPass=""15"" sortMode=""yield"" />
  </Template>
  <Template>
    <defName>custom_mine</defName>
    <name>Mine All</name>
    <trigger mode=""Always"" count=""0"" />
    <source selectorType=""oreVeins"" areaRef=""none"" zoneId=""-1"" wildOnly=""false"" />
    <action designationDefName=""Mine"" cleanup=""OwnOnly"" />
    <defaults intervalTicks=""2500"" limitPerPass=""8"" sortMode=""distance"" />
  </Template>
</AutomationsTemplates>";

            TemplateParseResult result = AutomationTemplates.Parse(xml);

            Assert.Empty(result.Errors);
            Assert.Equal(2, result.Templates.Count);

            TemplateDef t1 = result.Templates[0];
            Assert.Equal("custom_wood", t1.defName);
            Assert.Equal("Wood Stock", t1.name);
            Assert.Equal(PipelineTriggerMode.Stock, t1.trigger.mode);
            Assert.Equal("WoodLog", t1.trigger.thingDefName);
            Assert.Equal(250, t1.trigger.count);
            Assert.Equal("plantsMature", t1.source.selectorType);
            Assert.Equal(AutomationAreaRef.Home, t1.source.areaRef);
            Assert.False(t1.source.wildOnly);
            Assert.Equal(new[] { "Plant_TreeOak", "Plant_TreePine" }, t1.source.defNames);
            Assert.Equal("CutPlant", t1.action.designationDefName);
            Assert.Equal(CleanupPolicy.OwnOnly, t1.action.cleanup);
            Assert.Equal(3000, t1.defaultIntervalTicks);
            Assert.Equal(15, t1.defaultLimitPerPass);
            Assert.Equal("yield", t1.defaultSortMode);

            TemplateDef t2 = result.Templates[1];
            Assert.Equal("custom_mine", t2.defName);
            Assert.Equal(PipelineTriggerMode.Always, t2.trigger.mode);
            Assert.Equal("oreVeins", t2.source.selectorType);
            Assert.Equal(AutomationAreaRef.None, t2.source.areaRef);
            Assert.Equal("Mine", t2.action.designationDefName);
            Assert.Equal(8, t2.defaultLimitPerPass);
            Assert.Equal("distance", t2.defaultSortMode);
        }

        [Fact]
        public void Parse_ActualTemplatesFile_ParsesFiveDefaultTemplates()
        {
            string path = Path.Combine(RepoDir, "Templates", "automations_templates.xml");
            Assert.True(File.Exists(path), "automations_templates.xml must exist at " + path);

            string xml = File.ReadAllText(path);
            TemplateParseResult result = AutomationTemplates.Parse(xml);

            Assert.Empty(result.Errors);
            Assert.Equal(5, result.Templates.Count);

            foreach (var t in result.Templates)
            {
                Assert.False(string.IsNullOrWhiteSpace(t.name));
                Assert.Matches(@"[A-Za-z]{2,}", t.name);
            }

            var byDefName = new Dictionary<string, TemplateDef>();
            foreach (var t in result.Templates)
            {
                byDefName[t.defName] = t;
            }

            Assert.True(byDefName.ContainsKey("wood_stock"));
            Assert.True(byDefName.ContainsKey("food_stock"));
            Assert.True(byDefName.ContainsKey("harvest_now"));
            Assert.True(byDefName.ContainsKey("sow_monitor"));
            Assert.True(byDefName.ContainsKey("ore_mine"));

            // wood_stock: plantsMature/CutPlant/Stock WoodLog 200
            TemplateDef wood = byDefName["wood_stock"];
            Assert.Equal("Firewood: stock ≥ 200", wood.name);
            Assert.Equal("plantsMature", wood.source.selectorType);
            Assert.Equal("CutPlant", wood.action.designationDefName);
            Assert.Equal(PipelineTriggerMode.Stock, wood.trigger.mode);
            Assert.Equal("WoodLog", wood.trigger.thingDefName);
            Assert.Equal(200, wood.trigger.count);

            // food_stock: plantsHarvestable wildOnly=true/HarvestPlant/Stock <virtual Food key> 300
            TemplateDef food = byDefName["food_stock"];
            Assert.Equal("Food: stock ≥ 300", food.name);
            Assert.Equal("plantsHarvestable", food.source.selectorType);
            Assert.True(food.source.wildOnly);
            Assert.Equal("HarvestPlant", food.action.designationDefName);
            Assert.Equal(PipelineTriggerMode.Stock, food.trigger.mode);
            Assert.Equal(AutomationKeys.Food, food.trigger.thingDefName);
            Assert.Equal(300, food.trigger.count);
            Assert.True(GoalOps.IsFoodResource(food.trigger.thingDefName),
                "food_stock must trigger on the virtual aggregate food key, not on a single ThingDef");

            // harvest_now: plantsHarvestable wildOnly=false/HarvestPlant/Always
            TemplateDef harvest = byDefName["harvest_now"];
            Assert.Equal("Harvest (now)", harvest.name);
            Assert.Equal("plantsHarvestable", harvest.source.selectorType);
            Assert.False(harvest.source.wildOnly);
            Assert.Equal("HarvestPlant", harvest.action.designationDefName);
            Assert.Equal(PipelineTriggerMode.Always, harvest.trigger.mode);

            // sow_monitor: zoneEmptyCells/Monitor/Stock count=100 cleanup=None
            TemplateDef sow = byDefName["sow_monitor"];
            Assert.Equal("Sowings: monitor", sow.name);
            Assert.Equal("zoneEmptyCells", sow.source.selectorType);
            Assert.Equal("Monitor", sow.action.designationDefName);
            Assert.Equal(CleanupPolicy.None, sow.action.cleanup);
            Assert.Equal(PipelineTriggerMode.Stock, sow.trigger.mode);
            Assert.Equal(100, sow.trigger.count);

            // ore_mine: oreVeins/Mine/Always limit=10
            TemplateDef ore = byDefName["ore_mine"];
            Assert.Equal("Ore Mining", ore.name);
            Assert.Equal("oreVeins", ore.source.selectorType);
            Assert.Equal("Mine", ore.action.designationDefName);
            Assert.Equal(PipelineTriggerMode.Always, ore.trigger.mode);
            Assert.Equal(10, ore.defaultLimitPerPass);
            Assert.Equal("distance", ore.defaultSortMode);
        }

        [Fact]
        public void Parse_MalformedXml_ReturnsZeroTemplatesAndErrorMessageWithoutException()
        {
            string brokenXml = "<AutomationsTemplates><Template><defName>broken";
            TemplateParseResult result = AutomationTemplates.Parse(brokenXml);

            Assert.Empty(result.Templates);
            Assert.NotEmpty(result.Errors);
            Assert.Contains(result.Errors, e => e.IndexOf("Failed to parse", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        [Fact]
        public void Parse_UnclosedTemplateXml_ReturnsZeroTemplatesAndErrorWithoutException()
        {
            string unclosedXml = "<AutomationsTemplates><Template>";
            TemplateParseResult result = AutomationTemplates.Parse(unclosedXml);

            Assert.Empty(result.Templates);
            Assert.NotEmpty(result.Errors);
            Assert.True(result.Errors.Count >= 1);
            Assert.Contains(result.Errors, e => e.IndexOf("Failed to parse", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        [Fact]
        public void Parse_InvalidRootElement_ReturnsZeroTemplatesAndError()
        {
            string xml = @"<WrongRoot><Template><defName>test</defName></Template></WrongRoot>";
            TemplateParseResult result = AutomationTemplates.Parse(xml);

            Assert.Empty(result.Templates);
            Assert.Single(result.Errors);
            Assert.Contains("AutomationsTemplates", result.Errors[0]);
        }

        [Fact]
        public void Parse_UnknownSelectorType_SkipsTemplateAndRecordsError()
        {
            string xml = @"<AutomationsTemplates>
  <Template>
    <defName>bad_selector</defName>
    <name>Bad Selector</name>
    <source selectorType=""unknownType"" />
    <action designationDefName=""CutPlant"" />
  </Template>
  <Template>
    <defName>good_selector</defName>
    <name>Good Selector</name>
    <source selectorType=""plantsMature"" />
    <action designationDefName=""CutPlant"" />
  </Template>
</AutomationsTemplates>";

            TemplateParseResult result = AutomationTemplates.Parse(xml);

            Assert.Single(result.Templates);
            Assert.Equal("good_selector", result.Templates[0].defName);
            Assert.NotEmpty(result.Errors);
            Assert.Contains(result.Errors, e => e.Contains("unknownType"));
        }

        [Fact]
        public void Parse_UnknownAction_SkipsTemplateAndRecordsError()
        {
            string xml = @"<AutomationsTemplates>
  <Template>
    <defName>bad_action</defName>
    <name>Bad Action</name>
    <source selectorType=""plantsMature"" />
    <action designationDefName=""DangerousKillAction"" />
  </Template>
</AutomationsTemplates>";

            TemplateParseResult result = AutomationTemplates.Parse(xml);

            Assert.Empty(result.Templates);
            Assert.NotEmpty(result.Errors);
            Assert.Contains(result.Errors, e => e.Contains("DangerousKillAction"));
        }

        [Fact]
        public void Materialize_AppliesDefaultsAndClearsOwnRecords()
        {
            var template = new TemplateDef
            {
                defName = "test_template",
                name = "Test Template",
                defaultIntervalTicks = 5000,
                defaultLimitPerPass = 25,
                defaultSortMode = "yield",
                trigger = new TriggerDef
                {
                    mode = PipelineTriggerMode.Stock,
                    thingDefName = "WoodLog",
                    count = 400
                },
                source = new SourceDef
                {
                    selectorType = "plantsMature",
                    areaRef = AutomationAreaRef.Home,
                    zoneId = 3,
                    wildOnly = false,
                    defNames = new List<string> { "TreeBirch" }
                },
                action = new ActionDef
                {
                    designationDefName = "CutPlant",
                    cleanup = CleanupPolicy.OwnOnly
                }
            };

            PipelineRule rule = AutomationTemplates.Materialize(template, 42, 5);

            Assert.NotNull(rule);
            Assert.Equal(42, rule.id);
            Assert.Equal(5, rule.mapTile);
            Assert.Equal("Test Template", rule.name);
            Assert.True(rule.enabled);
            Assert.False(rule.dryRun);
            Assert.Equal(5000, rule.intervalTicks);
            Assert.Equal(25, rule.limitPerPass);
            Assert.Equal("yield", rule.sortMode);

            Assert.Equal(PipelineTriggerMode.Stock, rule.trigger.mode);
            Assert.Equal("WoodLog", rule.trigger.thingDefName);
            Assert.Equal(400, rule.trigger.count);

            Assert.Equal("plantsMature", rule.source.selectorType);
            Assert.Equal(AutomationAreaRef.Home, rule.source.areaRef);
            Assert.Equal(3, rule.source.zoneId);
            Assert.False(rule.source.wildOnly);
            Assert.Single(rule.source.defNames);
            Assert.Equal("TreeBirch", rule.source.defNames[0]);

            Assert.Equal("CutPlant", rule.action.designationDefName);
            Assert.Equal(CleanupPolicy.OwnOnly, rule.action.cleanup);

            Assert.NotNull(rule.ownThings);
            Assert.Empty(rule.ownThings);
            Assert.NotNull(rule.ownCells);
            Assert.Empty(rule.ownCells);
        }

        [Fact]
        public void CreateEmptyRule_ReturnsSafePrototype()
        {
            PipelineRule rule = AutomationTemplates.CreateEmptyRule(15, 0);

            Assert.NotNull(rule);
            Assert.Equal(15, rule.id);
            Assert.Equal(0, rule.mapTile);
            Assert.Equal("New Rule", rule.name);
            Assert.True(rule.enabled);
            Assert.False(rule.dryRun);
            Assert.Equal(2500, rule.intervalTicks);
            Assert.Equal(10, rule.limitPerPass);
            Assert.Equal("score", rule.sortMode);

            Assert.Equal(PipelineTriggerMode.Always, rule.trigger.mode);
            Assert.Equal("plantsHarvestable", rule.source.selectorType);
            Assert.Equal("HarvestPlant", rule.action.designationDefName);
            Assert.Equal(CleanupPolicy.OwnOnly, rule.action.cleanup);
            Assert.Empty(rule.ownThings);
            Assert.Empty(rule.ownCells);
        }

        [Fact]
        public void GetLoadedTemplates_WhenFileDoesNotExist_ReturnsEmptyListSilently()
        {
            AutomationTemplates.ResetCache();
            AutomationTemplates.TemplatesPathProvider = () => "/non/existent/path/automations_templates.xml";
            List<string> warnings = new List<string>();
            AutomationTemplates.WarningLogger = warnings.Add;

            List<TemplateDef> templates = AutomationTemplates.GetLoadedTemplates();

            Assert.NotNull(templates);
            Assert.Empty(templates);
            Assert.Empty(warnings);
        }
    }
}
