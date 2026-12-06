using System;
using RimAssistant.Construction;
using RimWorld;
using Verse;

namespace RimAssistant.Tools
{
    public static class MaterialInventoryScanner
    {
        public static MaterialTally Collect(Map map)
        {
            var tally = new MaterialTally();
            if (map?.listerThings?.AllThings == null)
            {
                MaterialAvailabilityOps.EnsureAligned(tally);
                return tally;
            }

            var allThings = map.listerThings.AllThings;
            for (int i = 0; i < allThings.Count; i++)
            {
                var t = allThings[i];
                if (t == null) continue;

                bool spawned = t.Spawned;
                bool forbiddenForPlayer = t.IsForbidden(Faction.OfPlayer);
                bool burning = t.IsBurning();
                bool blueprintOrFrame = t is Blueprint || t is Frame;
                bool corpse = t.def != null && t.def.IsCorpse;
                bool categoryIsItem = t.def != null && t.def.category == ThingCategory.Item;

                if (!MaterialAvailabilityOps.CountsTowardAvailability(spawned, forbiddenForPlayer, burning, blueprintOrFrame, corpse, categoryIsItem))
                {
                    continue;
                }

                // The storage-membership check serves EXCLUSIVELY for the breakdown (inStorage / onGround),
                // and NOT for the availability filter: availability is computed as the full sum (storage + ground).
                bool inStorage = StoreUtility.IsInAnyStorage(t);
                MaterialAvailabilityOps.Add(tally, t.def.defName, t.stackCount, inStorage);
            }

            MaterialAvailabilityOps.EnsureAligned(tally);
            return tally;
        }
    }
}
