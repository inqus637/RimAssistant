using System;
using System.Collections.Generic;
using System.Linq;

namespace RimAssistant.Construction
{
    public enum ConstructionStage
    {
        Draft,
        MaterialsOk,
        Placed,
        Building,
        Built,
        Verified
    }

    public enum ConstructionRole
    {
        Wall,
        Door,
        Floor,
        Furniture
    }

    public class ProjectRect
    {
        public int MinX { get; set; }
        public int MinZ { get; set; }
        public int MaxX { get; set; }
        public int MaxZ { get; set; }

        public ProjectRect() { }

        public ProjectRect(int minX, int minZ, int maxX, int maxZ)
        {
            MinX = Math.Min(minX, maxX);
            MinZ = Math.Min(minZ, maxZ);
            MaxX = Math.Max(minX, maxX);
            MaxZ = Math.Max(minZ, maxZ);
        }
    }

    public class ProjectItem
    {
        public string DefName { get; set; }
        public ConstructionRole Role { get; set; }
        public int Count { get; set; }
        public int? X { get; set; }
        public int? Z { get; set; }

        public ProjectItem() { }

        public ProjectItem(string defName, ConstructionRole role, int count, int? x = null, int? z = null)
        {
            DefName = defName;
            Role = role;
            Count = count;
            X = x;
            Z = z;
        }
    }

    public class ProjectCell
    {
        public int X { get; set; }
        public int Z { get; set; }
        public string DefName { get; set; }
        public ConstructionRole Role { get; set; }

        public ProjectCell() { }

        public ProjectCell(int x, int z, string defName, ConstructionRole role)
        {
            X = x;
            Z = z;
            DefName = defName;
            Role = role;
        }
    }

    public class PendingFurnitureItem
    {
        public int X { get; set; }
        public int Z { get; set; }
        public string DefName { get; set; }
        public string Reason { get; set; }

        public PendingFurnitureItem() { }

        public PendingFurnitureItem(int x, int z, string defName, string reason)
        {
            X = x;
            Z = z;
            DefName = defName;
            Reason = reason;
        }
    }

    public class PendingShellCell
    {
        public int X { get; set; }
        public int Z { get; set; }
        public string DefName { get; set; }
        public string StuffDefName { get; set; }
        public ConstructionRole Role { get; set; }

        public PendingShellCell() { }

        public PendingShellCell(int x, int z, string defName, string stuffDefName, ConstructionRole role)
        {
            X = x;
            Z = z;
            DefName = defName;
            StuffDefName = stuffDefName;
            Role = role;
        }
    }

    /// <summary>
    /// Pure POCO representing a planned or active construction project.
    /// Completely decoupled from Unity and Verse for net8 serialization and testing.
    /// </summary>
    public class ConstructionProject
    {
        public int Id { get; set; }
        public ConstructionStage Stage { get; set; } = ConstructionStage.Draft;
        public int MapTile { get; set; } = -1;
        public ProjectRect Rect { get; set; } = new ProjectRect();
        public List<ProjectItem> Items { get; set; } = new List<ProjectItem>();
        public List<ProjectCell> Cells { get; set; } = new List<ProjectCell>();
        public List<string> StageErrors { get; set; } = new List<string>();
        public List<PendingFurnitureItem> PendingFurniture { get; set; } = new List<PendingFurnitureItem>();
        public List<PendingShellCell> PendingShellCells { get; set; } = new List<PendingShellCell>();
        public int CreatedTick { get; set; }

        public ConstructionProject() { }

        public List<ProjectCell> GetCellsByRole(ConstructionRole role)
        {
            if (Cells == null) return new List<ProjectCell>();
            return Cells.Where(c => c.Role == role).ToList();
        }

        public bool CanTransitionTo(ConstructionStage newStage)
        {
            switch (newStage)
            {
                case ConstructionStage.Draft:
                    return true;
                case ConstructionStage.MaterialsOk:
                    return Stage == ConstructionStage.Draft || Stage == ConstructionStage.MaterialsOk;
                case ConstructionStage.Placed:
                    return Stage == ConstructionStage.MaterialsOk || Stage == ConstructionStage.Draft || Stage == ConstructionStage.Placed;
                case ConstructionStage.Building:
                    return Stage == ConstructionStage.Placed || Stage == ConstructionStage.Building;
                case ConstructionStage.Built:
                    return Stage == ConstructionStage.Building || Stage == ConstructionStage.Placed || Stage == ConstructionStage.Built;
                case ConstructionStage.Verified:
                    return Stage == ConstructionStage.Built || Stage == ConstructionStage.Verified;
                default:
                    return false;
            }
        }

        public bool TryTransitionTo(ConstructionStage newStage, out string error)
        {
            if (StageErrors != null && StageErrors.Count > 0 && (newStage == ConstructionStage.Built || newStage == ConstructionStage.Verified))
            {
                error = "Cannot transition to " + newStage + " with active stage errors";
                return false;
            }

            if (!CanTransitionTo(newStage))
            {
                error = $"Invalid stage transition from {Stage} to {newStage}";
                return false;
            }

            Stage = newStage;
            error = null;
            return true;
        }

        public void SetStage(ConstructionStage newStage)
        {
            Stage = newStage;
        }
    }
}
