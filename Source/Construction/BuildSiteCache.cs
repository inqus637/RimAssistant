using System;
using System.Collections.Generic;
using RimAssistant.Core;

namespace RimAssistant.Construction
{
    /// <summary>
    /// Cached candidate build site produced by find_build_location and consumed by build_room.
    /// Pure BCL POCO.
    /// </summary>
    public sealed class CachedBuildSite
    {
        public string SiteId { get; set; }
        public int MapTile { get; set; }
        public int MinX { get; set; }
        public int MinZ { get; set; }
        public int MaxX { get; set; }
        public int MaxZ { get; set; }
        public string Purpose { get; set; }
        public string LocationDesc { get; set; }
        public int? AttachRoomId { get; set; }
        public string AttachSide { get; set; }
        public int SharedWallTiles { get; set; }
        public int PrepWorkCount { get; set; }
        public int Generation { get; set; }
    }

    /// <summary>
    /// Per-world cache for build site candidates, registered with PerWorldState so world transitions
    /// (new game, load save, dev/start_colony) invalidate stale site_id references cleanly.
    /// </summary>
    public static class BuildSiteCache
    {
        public const int MaxEntries = 64;

        private static readonly object SyncRoot = new object();
        private static readonly Dictionary<string, CachedBuildSite> Entries =
            new Dictionary<string, CachedBuildSite>(StringComparer.OrdinalIgnoreCase);
        private static readonly Queue<string> InsertionOrder = new Queue<string>();
        private static int _nextCounter;

        static BuildSiteCache()
        {
            PerWorldState.Register(nameof(BuildSiteCache), ResetWorldState);
        }

        public static void ResetWorldState()
        {
            lock (SyncRoot)
            {
                Entries.Clear();
                InsertionOrder.Clear();
                _nextCounter = 0;
            }
        }

        public static List<CachedBuildSite> StoreBatch(int mapTile, IEnumerable<CachedBuildSite> candidates)
        {
            var stored = new List<CachedBuildSite>();
            if (candidates == null)
            {
                return stored;
            }

            lock (SyncRoot)
            {
                int gen = PerWorldState.Generation;
                foreach (var c in candidates)
                {
                    if (c == null) continue;
                    _nextCounter++;
                    string id = $"site_{_nextCounter}";
                    var entry = new CachedBuildSite
                    {
                        SiteId = id,
                        MapTile = mapTile,
                        MinX = Math.Min(c.MinX, c.MaxX),
                        MinZ = Math.Min(c.MinZ, c.MaxZ),
                        MaxX = Math.Max(c.MinX, c.MaxX),
                        MaxZ = Math.Max(c.MinZ, c.MaxZ),
                        Purpose = c.Purpose,
                        LocationDesc = c.LocationDesc,
                        AttachRoomId = c.AttachRoomId,
                        AttachSide = c.AttachSide,
                        SharedWallTiles = c.SharedWallTiles,
                        PrepWorkCount = c.PrepWorkCount,
                        Generation = gen
                    };

                    Entries[id] = entry;
                    InsertionOrder.Enqueue(id);
                    while (Entries.Count > MaxEntries && InsertionOrder.Count > 0)
                    {
                        string oldest = InsertionOrder.Dequeue();
                        Entries.Remove(oldest);
                    }

                    c.SiteId = id;
                    c.Generation = gen;
                    stored.Add(entry);
                }
            }

            return stored;
        }

        public static bool TryGet(string siteId, int currentMapTile, out CachedBuildSite site, out string error)
        {
            site = null;
            error = null;
            if (string.IsNullOrWhiteSpace(siteId))
            {
                error = "site_id is required";
                return false;
            }

            string key = siteId.Trim();
            lock (SyncRoot)
            {
                if (!Entries.TryGetValue(key, out CachedBuildSite found) || found == null)
                {
                    error = $"unknown or expired site_id '{siteId}'; call find_build_location first";
                    return false;
                }

                if (found.Generation != PerWorldState.Generation)
                {
                    Entries.Remove(key);
                    error = $"site_id '{siteId}' belonged to a previous world; call find_build_location again";
                    return false;
                }

                if (found.MapTile != currentMapTile)
                {
                    error = $"site_id '{siteId}' belongs to map tile {found.MapTile}, current tile is {currentMapTile}";
                    return false;
                }

                site = found;
                return true;
            }
        }
    }
}
