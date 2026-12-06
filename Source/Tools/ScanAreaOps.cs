namespace RimAssistant.Tools
{
    /// <summary>
    /// Pure BCL helper for classifying map cells into ASCII symbols and generating
    /// the legend for scan_area. Decoupled from Verse/RimWorld for net8 testability.
    /// </summary>
    public static class ScanAreaOps
    {
        /// <summary>
        /// Classifies a cell state into an ASCII character based on explicit priority:
        /// out-of-bounds ('?') > colonist ('C') > pawn ('P') > building/edifice ('#') >
        /// blueprint/frame ('B') > tree ('T') > water ('~') > impassable ('X') > open ('.').
        /// </summary>
        public static char SymbolFor(
            bool outOfBounds,
            bool hasColonist,
            bool hasPawn,
            bool hasEdifice,
            bool hasBlueprint,
            bool hasTree,
            bool isWater,
            bool isImpassable)
        {
            if (outOfBounds) return '?';
            if (hasColonist) return 'C';
            if (hasPawn) return 'P';
            if (hasEdifice) return '#';
            if (hasBlueprint) return 'B';
            if (hasTree) return 'T';
            if (isWater) return '~';
            if (isImpassable) return 'X';
            return '.';
        }

        /// <summary>
        /// Single source of truth legend listing every symbol that can be produced by <see cref="SymbolFor"/>.
        /// </summary>
        public static string Legend()
        {
            return "?=out_of_bounds C=colonist P=pawn #=building B=blueprint T=tree ~=water X=impassable .=open";
        }
    }
}
