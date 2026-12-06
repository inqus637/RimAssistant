using System;
using System.Collections.Generic;
using System.Linq;
using RimAssistant.Agent;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Size reconciliation: the same ToolPayloadBudget the tools call, run on synthetic elements whose
    /// lengths equal the live measurements of builds 2026-11-06/08 (one market record ~590 chars, one pawn
    /// ~159, zone item ~113, blocked cell ~45, haul candidate ~80), against the budget constants read from
    /// the tool sources. Live "before" numbers: get_world_markets 15 settlements / 8869 chars in the array;
    /// get_pawns 48 pawns / 7636 chars; both were cut blind by ToolResultBudget at 6000.
    /// A "pad" string field is used only to hit the measured total length of a real record; the field names,
    /// nesting and separators are the real ones. These asserts make live acceptance a reconciliation.
    /// </summary>
    public class ToolPayloadBudgetSizeEstimateTests
    {
        private const string PadOpen = ",\"pad\":\"";

        private static string FillTo(string jsonPrefix, int totalLength)
        {
            Assert.EndsWith(PadOpen, jsonPrefix, StringComparison.Ordinal);
            int pad = totalLength - jsonPrefix.Length - 2;
            Assert.True(pad >= 0, $"target length {totalLength} is below the record frame {jsonPrefix.Length + 2}");
            return jsonPrefix + new string('x', pad) + "\"}";
        }

        /// <summary>Closes the record without padding: its own natural JSON length.</summary>
        private static string Natural(string jsonPrefix)
        {
            Assert.EndsWith(PadOpen, jsonPrefix, StringComparison.Ordinal);
            return jsonPrefix.Substring(0, jsonPrefix.Length - PadOpen.Length) + "}";
        }

        private const string MarketPrefix =
            "{\"name\":\"Silverton\",\"faction\":\"Pirate Boi Gang\",\"relation\":\"hostile\",\"goodwill\":-75," +
            "\"trader_kind\":\"Market_OutlanderStatic\",\"orbital\":false,\"tile\":123,\"distance_tiles\":12.5," +
            "\"can_trade_now\":true,\"sells\":[\"Steel x45 (~2.0 silver)\",\"Steel x12 (~2.0 silver)\"," +
            "\"Medital x3 (~88.0 silver)\",\"Gold x1 (~49.0 silver)\",\"Neurolena x3 (~118.0 silver)\"," +
            "\"Components x8 (~5.9 silver)\"],\"buys\":[\"Leather\",\"Slaves\",\"Textiles\",\"Drugs\"," +
            "\"HumanlikePets\",\"Weapons\",\"Apparel\",\"Furniture\"],\"pad\":\"";

        private const string PawnPrefix =
            "{\"id\":1001,\"name\":\"Fiona\",\"kind\":\"Cowboy\",\"race\":\"Human\",\"faction\":\"OutlanderCivil\"," +
            "\"x\":128,\"z\":97,\"downed\":false,\"drafted\":false,\"prisoner\":false,\"pad\":\"";

        private const string ZoneItemPrefix =
            "{\"thing_id\":1234567890,\"def_name\":\"MealSurvivalPack\",\"count\":12,\"stack_size\":75," +
            "\"forbidden\":false,\"x\":101,\"z\":98,\"pad\":\"";

        private const string BlockedCellPrefix =
            "{\"x\":101,\"z\":98,\"occupied_by\":\"ErgonomicBed\",\"pad\":\"";

        private const string HaulCandidatePrefix =
            "{\"thing_id\":1234567890,\"def_name\":\"Steel\",\"count\":45,\"distance_to_stockpile\":12,\"pad\":\"";

        private const string ResearchAvailablePrefix =
            "{\"def_name\":\"Electricity\",\"label\":\"electricity\",\"tech_level\":\"Industrial\"," +
            "\"base_cost\":1600,\"can_start_now\":true,\"pad\":\"";

        private const string ResearchFinishedPrefix =
            "{\"def_name\":\"Gunsmithing\",\"label\":\"gunsmithing\",\"tech_level\":\"Industrial\",\"pad\":\"";

        private static List<string> Records(string prefix, int recordLength, int count)
        {
            string record = recordLength > 0 ? FillTo(prefix, recordLength) : Natural(prefix);
            return Enumerable.Range(0, count).Select(_ => record).ToList();
        }

        [Fact]
        public void PawnRecords_LiveShape_ThirtyOfFortyEightFitTheToolBudget()
        {
            string source = ToolPayloadConstants.ToolSource("GetPawnsTool.cs");
            int effective = ToolPayloadConstants.EffectiveArrayBudget(source);
            var consts = ToolPayloadConstants.ReadIntConstants(source);
            Assert.Equal(5200, consts["MaxResponsePayloadChars"]);
            Assert.Equal(4950, effective);

            var records = Records(PawnPrefix, 159, 48);
            Assert.Equal(159, records[0].Length);

            var slice = ToolPayloadBudget.SelectSerializedPrefix(records, effective);

            // Live before: 48 pawns = 7636 chars in the array (limit=50 and limit=100 both returned that).
            Assert.Equal(48, slice.TotalCount);
            Assert.Equal(30, slice.AcceptedCount);
            Assert.Equal(18, slice.Dropped);
            Assert.Equal(4801, slice.Chars);
            Assert.True(slice.Truncated);
            Assert.True(slice.FitsBudget);

            Assert.True(
                slice.Chars + consts["EnvelopeReserveChars"] < ToolResultBudget.MaxToolResultChars,
                $"array {slice.Chars} + reserve {consts["EnvelopeReserveChars"]} must stay under {ToolResultBudget.MaxToolResultChars}");

            // A 31st pawn would need 4801 + 1 + 159 = 4961 chars, above the 4950 array budget.
            Assert.True(slice.Chars + 1 + 159 > effective);
        }

        [Fact]
        public void ZoneLists_LiveShape_EveryListKeepsANonEmptyPrefixInsideTheToolBudget()
        {
            string source = ToolPayloadConstants.ToolSource("GetZoneAnalysisTool.cs");
            var consts = ToolPayloadConstants.ReadIntConstants(source);
            int effective = ToolPayloadConstants.EffectiveArrayBudget(source);
            Assert.Equal(4200, effective);

            var itemRecords = Records(ZoneItemPrefix, 0, 40);
            var blockedRecords = Records(BlockedCellPrefix, 0, 20);
            var haulRecords = Records(HaulCandidatePrefix, 0, 20);
            var unhaulableRecords = Records(HaulCandidatePrefix, 0, 10);

            // Natural JSON length of one record of each live shape, no padding invented.
            Assert.Equal(113, itemRecords[0].Length);
            Assert.Equal(45, blockedRecords[0].Length);
            Assert.Equal(80, haulRecords[0].Length);

            var items = ToolPayloadBudget.SelectSerializedPrefix(itemRecords, consts["ItemsPayloadChars"]);
            var blocked = ToolPayloadBudget.SelectSerializedPrefix(blockedRecords, consts["BlockedCellsPayloadChars"]);
            var hauling = ToolPayloadBudget.SelectSerializedPrefix(haulRecords, consts["NeedsHaulingPayloadChars"]);
            var unhaulable = ToolPayloadBudget.SelectSerializedPrefix(unhaulableRecords, consts["UnhaulablePayloadChars"]);

            Assert.Equal(1600, consts["ItemsPayloadChars"]);
            Assert.Equal(900, consts["BlockedCellsPayloadChars"]);
            Assert.Equal(1000, consts["NeedsHaulingPayloadChars"]);
            Assert.Equal(700, consts["UnhaulablePayloadChars"]);

            Assert.Equal(40, items.TotalCount);
            Assert.Equal(14, items.AcceptedCount);
            Assert.Equal(1597, items.Chars);

            Assert.Equal(20, blocked.TotalCount);
            Assert.Equal(19, blocked.AcceptedCount);
            Assert.Equal(875, blocked.Chars);

            Assert.Equal(20, hauling.TotalCount);
            Assert.Equal(12, hauling.AcceptedCount);
            Assert.Equal(973, hauling.Chars);

            Assert.Equal(10, unhaulable.TotalCount);
            Assert.Equal(8, unhaulable.AcceptedCount);
            Assert.Equal(649, unhaulable.Chars);

            int listsTotal = items.Chars + blocked.Chars + hauling.Chars + unhaulable.Chars;
            Assert.True(listsTotal <= effective, $"four lists emitted {listsTotal} chars, budget is {effective}");

            // Body stays under the untouched 6000 ceiling even in the worst-case zone scan.
            Assert.True(
                listsTotal + consts["EnvelopeReserveChars"] < ToolResultBudget.MaxToolResultChars,
                $"lists {listsTotal} + reserve {consts["EnvelopeReserveChars"]} must stay under {ToolResultBudget.MaxToolResultChars}");
        }

        [Fact]
        public void EmptyColonyShape_LiveMeasurement_StaysFarBelowTheBudgets()
        {
            // Live: get_zone_analysis on a whole empty colony map = 710 chars: nothing is cut by the budgets.
            string source = ToolPayloadConstants.ToolSource("GetZoneAnalysisTool.cs");
            var consts = ToolPayloadConstants.ReadIntConstants(source);

            var slice = ToolPayloadBudget.SelectSerializedPrefix(new List<string>(), consts["ItemsPayloadChars"]);
            Assert.Equal(0, slice.AcceptedCount);
            Assert.Equal(2, slice.Chars);
            Assert.False(slice.Truncated);
            Assert.True(710 < consts["MaxResponsePayloadChars"]);
        }

        [Fact]
        public void ResearchAvailableRecords_LiveShape_TwelveOrMoreFitTheToolBudget()
        {
            string source = ToolPayloadConstants.ToolSource("GetResearchStatusTool.cs");
            var consts = ToolPayloadConstants.ReadIntConstants(source);
            int availableBudget = consts["AvailablePayloadChars"];
            Assert.Equal(2400, availableBudget);

            var records = Records(ResearchAvailablePrefix, 0, 40);
            Assert.True(records[0].Length >= 90 && records[0].Length <= 115);

            var slice = ToolPayloadBudget.SelectSerializedPrefix(records, availableBudget);

            Assert.Equal(40, slice.TotalCount);
            Assert.True(slice.AcceptedCount >= 12, $"At least 12 available research projects must fit, got {slice.AcceptedCount}");
            Assert.True(slice.Truncated);
            Assert.True(slice.FitsBudget);
            Assert.True(slice.Chars <= availableBudget);
        }

        [Fact]
        public void ResearchFinishedRecords_LiveShape_TwelveOrMoreFitTheToolBudget()
        {
            string source = ToolPayloadConstants.ToolSource("GetResearchStatusTool.cs");
            var consts = ToolPayloadConstants.ReadIntConstants(source);
            int finishedBudget = consts["FinishedPayloadChars"];
            Assert.Equal(1600, finishedBudget);

            var records = Records(ResearchFinishedPrefix, 0, 40);
            Assert.True(records[0].Length >= 65 && records[0].Length <= 85);

            var slice = ToolPayloadBudget.SelectSerializedPrefix(records, finishedBudget);

            Assert.Equal(40, slice.TotalCount);
            Assert.True(slice.AcceptedCount >= 12, $"At least 12 finished research projects must fit, got {slice.AcceptedCount}");
            Assert.True(slice.Truncated);
            Assert.True(slice.FitsBudget);
            Assert.True(slice.Chars <= finishedBudget);
        }


        [Fact]
        public void BaseOverviewAndAuditTools_BudgetConstantsFitWithinMaxPayload()
        {
            string overviewSource = ToolPayloadConstants.ToolSource("GetBaseOverviewTool.cs");
            var overviewConsts = ToolPayloadConstants.ReadIntConstants(overviewSource);
            int maxOverview = overviewConsts["MaxResponsePayloadChars"];
            int sumOverview = overviewConsts["EnvelopeReserveChars"]
                              + overviewConsts["RoomsPayloadChars"]
                              + overviewConsts["SectorsPayloadChars"]
                              + overviewConsts["ProjectsPayloadChars"]
                              + overviewConsts["AlertsPayloadChars"];
            Assert.Equal(5200, maxOverview);
            Assert.True(sumOverview <= maxOverview, $"GetBaseOverviewTool section budgets ({sumOverview}) exceed {maxOverview}");

            string auditSource = ToolPayloadConstants.ToolSource("AuditColonyBuildingsTool.cs");
            var auditConsts = ToolPayloadConstants.ReadIntConstants(auditSource);
            Assert.Equal(5200, auditConsts["MaxResponsePayloadChars"]);
            Assert.True(auditConsts["IssuesPayloadChars"] < auditConsts["MaxResponsePayloadChars"]);
        }
    }
}
