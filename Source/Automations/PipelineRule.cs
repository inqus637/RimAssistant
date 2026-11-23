using System.Collections.Generic;
using Newtonsoft.Json;

namespace RimAssistant.Automations
{
    public enum PipelineTriggerMode
    {
        Stock = 0,
        Always = 1
    }

    public enum CleanupPolicy
    {
        OwnOnly = 0,
        None = 1
    }

    public enum AutomationAreaRef
    {
        None = 0,
        Home = 1,
        Zone = 2,
        Base = 3,
        Area = 4
    }

    public sealed class OwnThingRecord
    {
        public int thingId;
        public int mapTile;
    }

    public sealed class OwnCellRecord
    {
        public int mapTile;
        public int x;
        public int z;
    }

    public sealed class TriggerDef
    {
        public PipelineTriggerMode mode = PipelineTriggerMode.Stock;
        public string thingDefName;
        public int count = 100;
        public bool countAllOnMap = true;
    }

    public sealed class SourceDef
    {
        public string selectorType;
        public AutomationAreaRef areaRef = AutomationAreaRef.None;
        public int zoneId = -1;
        public string areaLabel;
        public bool invertArea;
        public int radiusCells = 30;
        public List<string> defNames = new List<string>();
        public bool wildOnly;
        public bool skipAggressive = false;

        // Forestry & Foraging options (CMR)
        public bool allowSaplings;
        public bool forceFullyMature;

        // Hunting options (CMR)
        public bool unforbidCorpses = true;
        public bool unforbidAllCorpses;
        public bool unforbidHumanCorpses;
        public string huntingResource = "meat";

        // Mining & Resource gathering options (CMR)
        public bool checkRoofSupport = true;
        public bool checkRoofSupportAdvanced;
        public bool mineThickRoofs = true;
        public bool checkRoomDivision = true;
        public bool controlDeepDrills;
        public bool deconstructAncientDangerWhenFogged;
    }

    public sealed class ActionDef
    {
        public string designationDefName;
        public CleanupPolicy cleanup = CleanupPolicy.OwnOnly;
    }

    public sealed class PipelineRule
    {
        public int id;
        public string name;
        public bool enabled = true;
        public bool dryRun;
        public int lastRunTick;
        public int intervalTicks = 2500;
        public int limitPerPass = 10;
        public int mapTile = -1;
        public string sortMode = "score";
        public int goalId = -1;
        public int priority;

        [JsonIgnore]
        public string lastPassSummary;

        public TriggerDef trigger = new TriggerDef();
        public SourceDef source = new SourceDef();
        public ActionDef action = new ActionDef();

        public List<OwnThingRecord> ownThings = new List<OwnThingRecord>();
        public List<OwnCellRecord> ownCells = new List<OwnCellRecord>();
    }

    public sealed class PendingRuleProposal
    {
        public string name;
        public TriggerDef trigger = new TriggerDef();
        public SourceDef source = new SourceDef();
        public ActionDef action = new ActionDef();
        public int mapTile = -1;
        public int limitPerPass = 10;
        public int createdTick;
        public string note;
        public string sortMode = "score";
    }
}
