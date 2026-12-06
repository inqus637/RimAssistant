using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RimAssistant.Automations;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Guard + behaviour tests for the automation trigger-key vocabulary (P0: food automation
    /// was keyed to the ThingDef "Meal", which does not exist in RimWorld 1.6, so every food
    /// rule computed stockBase = 0 and never cleaned up on overfulfill).
    /// Fact-check sources (read-only, RimWorld 1.6.4871,
    /// /mnt/storag/SteamLibrary/steamapps/common/RimWorld/Data/Core/Defs):
    ///   ThingDefs_Items/Items_Food.xml          — MealSurvivalPack, MealNutrientPaste, MealSimple,
    ///                                              MealFine(_Veg/_Meat), MealLavish(_Veg/_Meat),
    ///                                              Kibble, Pemmican; no "Meal".
    ///   ThingDefs_Items/Items_Resource_Stuff.xml — WoodLog, Steel.
    ///   ThingDefs_Items/Items_Resource_RawPlant.xml — RawPotatoes, RawCorn, RawRice.
    ///   NeedDefs/Needs.xml                       — the only &lt;defName&gt;Food&lt;/defName&gt; in Core
    ///                                              is a NeedDef, so no ThingDef "Food" either:
    ///                                              "Food" stays a virtual aggregate key.
    /// </summary>
    public class FoodStockKeyGuardTests
    {
        private static readonly string RepoDir = FindRepoDir();
        private static readonly string SourceDir = Path.Combine(RepoDir, "Source");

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

        /// <summary>Real 1.6 ThingDefs referenced by defaults, templates and the Automations tab UI.</summary>
        private static readonly HashSet<string> VerifiedRealDefs = new HashSet<string>(StringComparer.Ordinal)
        {
            "WoodLog",            // ThingDefs_Items/Items_Resource_Stuff.xml
            "Steel",              // ThingDefs_Items/Items_Resource_Stuff.xml
            "MealSimple",         // ThingDefs_Items/Items_Food.xml
            "MealFine",           // ThingDefs_Items/Items_Food.xml
            "MealLavish",         // ThingDefs_Items/Items_Food.xml
            "MealNutrientPaste",  // ThingDefs_Items/Items_Food.xml
            "MealSurvivalPack",   // ThingDefs_Items/Items_Food.xml
            "Kibble",             // ThingDefs_Items/Items_Food.xml
            "Pemmican",           // ThingDefs_Items/Items_Food.xml
            "RawPotatoes",        // ThingDefs_Items/Items_Resource_RawPlant.xml
            "RawCorn",            // ThingDefs_Items/Items_Resource_RawPlant.xml
            "RawRice",            // ThingDefs_Items/Items_Resource_RawPlant.xml
        };

        private static List<TemplateDef> ActualTemplates()
        {
            string path = Path.Combine(RepoDir, "Templates", "automations_templates.xml");
            Assert.True(File.Exists(path), "automations_templates.xml must exist at " + path);
            TemplateParseResult parsed = AutomationTemplates.Parse(File.ReadAllText(path));
            Assert.Empty(parsed.Errors);
            return parsed.Templates;
        }

        /// <summary>
        /// The dead key must not come back as a live default in any of the three places that
        /// used to ship it.
        /// </summary>
        [Fact]
        public void Zhivye_Defty_i_Shablony_Ne_Soderzhat_Mezhutnyj_Kljuch_Meal()
        {
            string compPath = Path.Combine(SourceDir, "Automations", "AutomationsComponent.cs");
            string migrationPath = Path.Combine(SourceDir, "Automations", "AutomationMigration.cs");
            string templatesPath = Path.Combine(RepoDir, "Templates", "automations_templates.xml");

            foreach (string path in new[] { compPath, migrationPath, templatesPath })
            {
                Assert.True(File.Exists(path), "production file must exist at " + path);
                string content = File.ReadAllText(path);
                Assert.False(content.Contains("Meal"),
                    $"'Meal' must not appear in {Path.GetFileName(path)}: RimWorld 1.6 has no such ThingDef " +
                    "(Data/Core/Defs/ThingDefs_Items/Items_Food.xml), the aggregate food key is 'Food'.");
            }
        }

        /// <summary>
        /// The only place the dead literal may survive is the documented legacy-alias table,
        /// so saved rules from pre-fix builds get repaired on load instead of silently
        /// reporting an empty stock.
        /// </summary>
        [Fact]
        public void Literal_Meal_Zhivet_Tolko_Kak_LegacyAlias_v_AutomationKeys()
        {
            string testsDir = Path.Combine(SourceDir, "RimAssistant.Tests");
            string[] csFiles = Directory.GetFiles(SourceDir, "*.cs", SearchOption.AllDirectories);
            Assert.NotEmpty(csFiles);

            List<string> offenders = new List<string>();
            foreach (string file in csFiles)
            {
                if (file.StartsWith(testsDir, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (File.ReadAllText(file).Contains("\"Meal\""))
                {
                    offenders.Add(Path.GetFileName(file));
                }
            }

            Assert.Equal(new[] { "AutomationKeys.cs" }, offenders);
            Assert.Equal("Meal", AutomationKeys.LegacyMeal);
            Assert.DoesNotContain(AutomationKeys.LegacyMeal, VerifiedRealDefs);
        }

        /// <summary>
        /// Every trigger key shipped by defaults/templates is either the virtual aggregate key
        /// or a ThingDef defName verified against the 1.6 Core XML.
        /// </summary>
        [Fact]
        public void Kazhdyj_TriggerKey_iz_Shablonov_virtualnyj_ili_realnyj_Def16()
        {
            foreach (TemplateDef t in ActualTemplates())
            {
                string key = t.trigger.thingDefName;
                if (string.IsNullOrWhiteSpace(key))
                {
                    continue; // always-mode / no threshold template
                }

                Assert.True(GoalOps.IsFoodResource(key) || VerifiedRealDefs.Contains(key),
                    $"Template '{t.defName}' trigger key '{key}' is neither the virtual food key " +
                    "nor a ThingDef verified in Data/Core/Defs.");
            }

            Assert.True(GoalOps.IsFoodResource(AutomationKeys.Food), "AutomationKeys.Food must be the virtual key");
            Assert.True(VerifiedRealDefs.Contains(AutomationKeys.Wood), "AutomationKeys.Wood must be a real def");

            // The Automations tab def picker is another production source of trigger keys.
            string uiPath = Path.Combine(SourceDir, "UI", "MainTabWindow_Automations.cs");
            string ui = File.ReadAllText(uiPath);
            int picker = ui.IndexOf("PopularDefNames = new[] {", StringComparison.Ordinal);
            Assert.True(picker >= 0, "the Automations tab must keep its def picker");
            int pickerEnd = ui.IndexOf('}', picker);
            string pickerBody = ui.Substring(picker, pickerEnd - picker);
            foreach (string name in System.Text.RegularExpressions.Regex.Matches(pickerBody, "\"([A-Za-z_]+)\"")
                         .Cast<System.Text.RegularExpressions.Match>()
                         .Select(m => m.Groups[1].Value))
            {
                Assert.True(VerifiedRealDefs.Contains(name),
                    $"UI def picker offers '{name}', which is not verified in Data/Core/Defs.");
            }
        }

        /// <summary>
        /// Component defaults must be derived from the shared key vocabulary, so the selector
        /// fallback for plantsHarvestable can no longer point at a non-existent def.
        /// </summary>
        [Fact]
        public void Component_Defty_iz_Vocabulary_a_ne_Literali()
        {
            string compPath = Path.Combine(SourceDir, "Automations", "AutomationsComponent.cs");
            string content = File.ReadAllText(compPath);

            Assert.Contains("DefaultWoodDef = AutomationKeys.Wood", content);
            Assert.Contains("DefaultFoodDef = AutomationKeys.Food", content);

            string migration = File.ReadAllText(Path.Combine(SourceDir, "Automations", "AutomationMigration.cs"));
            Assert.Contains(": AutomationKeys.Food;", migration);
            Assert.Contains(": AutomationKeys.Wood;", migration);
        }

        /// <summary>
        /// The virtual key must be resolved before any DefDatabase lookup — otherwise a mod that
        /// adds a ThingDef named "Food" would shadow the aggregate counter again.
        /// </summary>
        [Fact]
        public void Uchet_Zapasa_SnAchala_Virtualnyj_Kljuch_Potom_DefDatabase()
        {
            string compPath = Path.Combine(SourceDir, "Automations", "AutomationsComponent.cs");
            string content = File.ReadAllText(compPath);

            Assert.Equal(2, content.Split(new[] { "int stockBase = 0;" }, StringSplitOptions.None).Length - 1);

            int idx = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                int block = content.IndexOf("int stockBase = 0;", idx, StringComparison.Ordinal);
                int foodCheck = content.IndexOf("GoalOps.IsFoodResource(rule.trigger?.thingDefName)", block, StringComparison.Ordinal);
                int defResolve = content.IndexOf("ResolveTargetDef(rule.trigger?.thingDefName", block, StringComparison.Ordinal);
                Assert.True(foodCheck > block && defResolve > block, "stock accounting block must contain both branches");
                Assert.True(foodCheck < defResolve, "virtual food key must be checked before DefDatabase resolution");
                idx = defResolve;
            }
        }

        /// <summary>
        /// Stock accounting for the virtual key is the aggregate edible stock, not 0:
        /// meals + raw food count, rotten/growing/wood do not.
        /// </summary>
        [Fact]
        public void StockPoVirtualnomu_Kljuchu_Raven_Skladsku_Eedi_A_Ne_Nulju()
        {
            List<GoalOps.GoalThingSample> samples = EdibleStockSamples();

            int foodStock = GoalOps.CountStockByTrigger(samples, AutomationKeys.Food);

            Assert.Equal(90, foodStock);
            Assert.True(foodStock > 0, "a rule keyed to the virtual food key must see the real stock");

            // The old key resolved to nothing: no ThingDef "Meal" -> ThingsMatching stayed empty
            // and the food branch never ran (IsFoodResource("Meal") == false).
            Assert.Equal(0, GoalOps.CountStockByTrigger(samples, AutomationKeys.LegacyMeal));

            // A concrete def key counts only that def — and, exactly like the game-side
            // listerThings loop (Spawned && !IsBurning), it includes rotten stacks of that def.
            Assert.Equal(100, GoalOps.CountStockByTrigger(samples, "MealSimple"));
        }

        /// <summary>
        /// Consequence that was broken: overfulfill cleanup of the rule's own designations
        /// only fires when the stock is visible and strictly above the target.
        /// </summary>
        [Fact]
        public void OverfulfillChistka_Ozhivaetsja_Kogda_Sklad_Eedi_Viden()
        {
            TemplateDef food = ActualTemplates().First(t => t.defName == "food_stock");
            int target = food.trigger.count; // 300

            int visibleStock = GoalOps.CountStockByTrigger(OverfulfilledStockSamples(), food.trigger.thingDefName);
            Assert.Equal(310, visibleStock);
            Assert.True(visibleStock > target, "fixture must model an overfulfilled food stock");
            Assert.True(AutomationOps.ShouldRemoveAllOwn(visibleStock, target));

            int blindStock = GoalOps.CountStockByTrigger(OverfulfilledStockSamples(), AutomationKeys.LegacyMeal);
            Assert.False(AutomationOps.ShouldRemoveAllOwn(blindStock, target),
                "with the dead key the stock looked empty, so cleanup could never fire");
        }

        /// <summary>
        /// v0 Food rules without an explicit target def migrate to the virtual key.
        /// </summary>
        [Fact]
        public void MigrateV0_Food_Bez_TargetDefa_Daet_Virtualnyj_Kljuch()
        {
            PipelineRule rule = AutomationMigration.MigrateV0Rule("{\"id\":7,\"kind\":1,\"targetCount\":250}");

            Assert.NotNull(rule);
            Assert.Equal(AutomationKeys.Food, rule.trigger.thingDefName);
            Assert.True(GoalOps.IsFoodResource(rule.trigger.thingDefName));

            // An explicit legacy target def is still honoured.
            PipelineRule explicitDef = AutomationMigration.MigrateV0Rule(
                "{\"id\":8,\"kind\":1,\"targetDefName\":\"MealSimple\",\"targetCount\":50}");
            Assert.Equal("MealSimple", explicitDef.trigger.thingDefName);
        }

        /// <summary>
        /// Rules saved by pre-fix builds carry the dead key in the save file; on load they are
        /// normalized to the virtual key (AutomationsComponent.NormalizeRule).
        /// </summary>
        [Fact]
        public void NormalizeTriggerKey_Chinitsya_Spasennye_Pravila_LegacyMeal()
        {
            Assert.Equal(AutomationKeys.Food, AutomationKeys.NormalizeTriggerKey(AutomationKeys.LegacyMeal));
            Assert.Equal(AutomationKeys.Food, AutomationKeys.NormalizeTriggerKey(" meal "));
            Assert.Equal(AutomationKeys.Wood, AutomationKeys.NormalizeTriggerKey("  WoodLog "));
            Assert.Equal("MealSimple", AutomationKeys.NormalizeTriggerKey("MealSimple"));
            Assert.Null(AutomationKeys.NormalizeTriggerKey("   "));
            Assert.Null(AutomationKeys.NormalizeTriggerKey(null));
        }

        [Fact]
        public void Component_Normalizuet_TriggerKey_Pri_Zagruzke_Spasenija()
        {
            string compPath = Path.Combine(SourceDir, "Automations", "AutomationsComponent.cs");
            string content = File.ReadAllText(compPath);

            int normalize = content.IndexOf("private static void NormalizeRule(PipelineRule rule)", StringComparison.Ordinal);
            int use = content.IndexOf("AutomationKeys.NormalizeTriggerKey(rule.trigger.thingDefName)", normalize, StringComparison.Ordinal);
            Assert.True(use > normalize, "NormalizeRule must repair the trigger key of every loaded rule");
        }

        /// <summary>Same composition as <see cref="EdibleStockSamples"/> but 310 edible units.</summary>
        private static List<GoalOps.GoalThingSample> OverfulfilledStockSamples()
        {
            List<GoalOps.GoalThingSample> samples = EdibleStockSamples();
            samples.Add(new GoalOps.GoalThingSample { DefName = "RawRice", IsFood = true, Count = 220, Spawned = true });
            return samples;
        }

        private static List<GoalOps.GoalThingSample> EdibleStockSamples()
        {
            return new List<GoalOps.GoalThingSample>
            {
                new GoalOps.GoalThingSample { DefName = "MealSimple", IsFood = true, Count = 40, Spawned = true },
                new GoalOps.GoalThingSample { DefName = "MealFine", IsFood = true, Count = 20, Spawned = true },
                new GoalOps.GoalThingSample { DefName = "RawPotatoes", IsFood = true, Count = 30, Spawned = true },
                new GoalOps.GoalThingSample { DefName = "MealSimple", IsFood = true, Rotten = true, Count = 60, Spawned = true },
                new GoalOps.GoalThingSample { DefName = "Plant_Potato", IsFood = true, Plant = true, Count = 50, Spawned = true },
                new GoalOps.GoalThingSample { DefName = "MealFine", IsFood = true, Count = 15, Spawned = false },
                new GoalOps.GoalThingSample { DefName = "WoodLog", IsFood = false, Count = 500, Spawned = true },
            };
        }
    }
}
