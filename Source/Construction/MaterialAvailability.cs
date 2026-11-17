using System;
using System.Collections.Generic;

namespace RimAssistant.Construction
{
    /// <summary>
    /// Counter of materials available for construction, split by placement:
    /// in storage (InStorage) and on the map outside storage (OnGround).
    /// Pure BCL class, no game engine dependencies.
    /// </summary>
    public sealed class MaterialTally
    {
        public Dictionary<string, int> Available;
        public Dictionary<string, int> InStorage;
        public Dictionary<string, int> OnGround;

        public MaterialTally()
        {
            Available = new Dictionary<string, int>(StringComparer.Ordinal);
            InStorage = new Dictionary<string, int>(StringComparer.Ordinal);
            OnGround = new Dictionary<string, int>(StringComparer.Ordinal);
        }

        public int GetAvailable(string defName)
        {
            if (string.IsNullOrEmpty(defName) || Available == null) return 0;
            return Available.TryGetValue(defName, out int val) ? val : 0;
        }

        public int GetInStorage(string defName)
        {
            if (string.IsNullOrEmpty(defName) || InStorage == null) return 0;
            return InStorage.TryGetValue(defName, out int val) ? val : 0;
        }

        public int GetOnGround(string defName)
        {
            if (string.IsNullOrEmpty(defName) || OnGround == null) return 0;
            return OnGround.TryGetValue(defName, out int val) ? val : 0;
        }

        public bool Has(string defName)
        {
            return GetAvailable(defName) != 0 || GetInStorage(defName) != 0 || GetOnGround(defName) != 0;
        }
    }

    /// <summary>
    /// Pure operations and formulas for accounting construction material availability.
    /// </summary>
    public static class MaterialAvailabilityOps
    {
        public const string StuffPlaceholderDef = "stuff";
        public const string StuffOnMapNote = "stuff is on the map outside storage; colonists will haul it (call haul_items to speed it up)";

        public static string FormatHaulPrep(int itemCount)
        {
            return $"haul {itemCount} items (call haul_items)";
        }

        public static string FormatShortage(string defName, int missing)
        {
            return $"materials short: {defName} missing {missing}";
        }

        public static string FormatGroundHint(string defName, int onGround)
        {
            return $"materials on the map outside storage: {defName} {onGround}; call haul_items";
        }

        public static bool CountsTowardAvailability(
            bool spawned,
            bool forbiddenForPlayer,
            bool burning,
            bool blueprintOrFrame,
            bool corpse,
            bool categoryIsItem)
        {
            return spawned && !forbiddenForPlayer && !burning && !blueprintOrFrame && !corpse && categoryIsItem;
        }

        public static bool StuffMatchesBuildable(IReadOnlyList<string> buildableCategoryNames, IReadOnlyList<string> stuffCategoryNames)
        {
            if (buildableCategoryNames == null || stuffCategoryNames == null)
            {
                return false;
            }

            int bCount = buildableCategoryNames.Count;
            int sCount = stuffCategoryNames.Count;
            if (bCount == 0 || sCount == 0)
            {
                return false;
            }

            HashSet<string> validBuildable = null;
            for (int i = 0; i < bCount; i++)
            {
                string b = buildableCategoryNames[i];
                if (!string.IsNullOrEmpty(b))
                {
                    if (validBuildable == null)
                    {
                        validBuildable = new HashSet<string>(StringComparer.Ordinal);
                    }
                    validBuildable.Add(b);
                }
            }

            if (validBuildable == null || validBuildable.Count == 0)
            {
                return false;
            }

            for (int i = 0; i < sCount; i++)
            {
                string s = stuffCategoryNames[i];
                if (!string.IsNullOrEmpty(s) && validBuildable.Contains(s))
                {
                    return true;
                }
            }

            return false;
        }

        public static void Add(MaterialTally tally, string defName, int stackCount, bool inStorage)
        {
            if (tally == null || string.IsNullOrEmpty(defName) || stackCount <= 0)
            {
                return;
            }

            if (tally.Available == null) tally.Available = new Dictionary<string, int>(StringComparer.Ordinal);
            if (tally.InStorage == null) tally.InStorage = new Dictionary<string, int>(StringComparer.Ordinal);
            if (tally.OnGround == null) tally.OnGround = new Dictionary<string, int>(StringComparer.Ordinal);

            tally.Available.TryGetValue(defName, out int curAvail);
            tally.Available[defName] = curAvail + stackCount;

            if (inStorage)
            {
                tally.InStorage.TryGetValue(defName, out int curStorage);
                tally.InStorage[defName] = curStorage + stackCount;
                if (!tally.OnGround.ContainsKey(defName))
                {
                    tally.OnGround[defName] = 0;
                }
            }
            else
            {
                tally.OnGround.TryGetValue(defName, out int curGround);
                tally.OnGround[defName] = curGround + stackCount;
                if (!tally.InStorage.ContainsKey(defName))
                {
                    tally.InStorage[defName] = 0;
                }
            }
        }

        public static void AddOption(MaterialTally tally, string defName, int available, int inStorage, int onGround)
        {
            if (tally == null || string.IsNullOrEmpty(defName))
            {
                return;
            }

            if (tally.Available == null) tally.Available = new Dictionary<string, int>(StringComparer.Ordinal);
            if (tally.InStorage == null) tally.InStorage = new Dictionary<string, int>(StringComparer.Ordinal);
            if (tally.OnGround == null) tally.OnGround = new Dictionary<string, int>(StringComparer.Ordinal);

            int s = Math.Max(0, inStorage);
            int g = Math.Max(0, onGround);
            int sum = s + g;
            int a = (available == sum) ? available : sum;

            tally.InStorage[defName] = s;
            tally.OnGround[defName] = g;
            tally.Available[defName] = a;
        }

        public static bool HoldsInvariant(MaterialTally tally)
        {
            if (tally == null) return false;

            var allKeys = new HashSet<string>(StringComparer.Ordinal);
            if (tally.Available != null)
            {
                foreach (var k in tally.Available.Keys) allKeys.Add(k);
            }
            if (tally.InStorage != null)
            {
                foreach (var k in tally.InStorage.Keys) allKeys.Add(k);
            }
            if (tally.OnGround != null)
            {
                foreach (var k in tally.OnGround.Keys) allKeys.Add(k);
            }

            foreach (var key in allKeys)
            {
                int avail = tally.GetAvailable(key);
                int storage = tally.GetInStorage(key);
                int ground = tally.GetOnGround(key);
                if (storage + ground != avail)
                {
                    return false;
                }
            }

            return true;
        }

        public static void EnsureAligned(MaterialTally tally)
        {
            if (tally == null) return;

            if (tally.Available == null) tally.Available = new Dictionary<string, int>(StringComparer.Ordinal);
            if (tally.InStorage == null) tally.InStorage = new Dictionary<string, int>(StringComparer.Ordinal);
            if (tally.OnGround == null) tally.OnGround = new Dictionary<string, int>(StringComparer.Ordinal);

            var allKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var k in tally.Available.Keys) allKeys.Add(k);
            foreach (var k in tally.InStorage.Keys) allKeys.Add(k);
            foreach (var k in tally.OnGround.Keys) allKeys.Add(k);

            foreach (var key in allKeys)
            {
                if (!tally.Available.ContainsKey(key)) tally.Available[key] = 0;
                if (!tally.InStorage.ContainsKey(key)) tally.InStorage[key] = 0;
                if (!tally.OnGround.ContainsKey(key)) tally.OnGround[key] = 0;
            }
        }

        public static MaterialDecision Decide(string defName, int needed, int inStorage, int onGround)
        {
            int s = Math.Max(0, inStorage);
            int g = Math.Max(0, onGround);
            int have = s + g;
            int n = Math.Max(0, needed);
            int missing = Math.Max(0, n - have);
            bool onlyOnGround = (s == 0 && g > 0);
            bool partlyOnGround = (g > 0 && s < n);
            string shortageText = missing > 0 ? FormatShortage(defName, missing) : null;
            string groundText = (partlyOnGround && missing == 0) ? FormatGroundHint(defName, g) : null;

            return new MaterialDecision
            {
                Have = have,
                Missing = missing,
                OnlyOnGround = onlyOnGround,
                PartlyOnGround = partlyOnGround,
                ShortageText = shortageText,
                GroundText = groundText
            };
        }
    }

    /// <summary>
    /// Material availability decision for a construction entry.
    /// </summary>
    public sealed class MaterialDecision
    {
        public int Have;
        public int Missing;
        public bool OnlyOnGround;
        public bool PartlyOnGround;
        public string ShortageText;
        public string GroundText;
    }
}
