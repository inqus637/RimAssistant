using System;
using System.Collections.Generic;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Pure BCL helper for evaluating hunting readiness across colony pawns.
    /// In RimWorld 1.6, WorkGiver_HunterHunt requires at least one colonist with a hunting weapon.
    /// </summary>
    public static class HuntingReadinessOps
    {
        public const string NotReadyNote = "no colonist has a hunting weapon; hunting designations will not start; consider harvest/growing zones or a butcher bill on existing corpses";

        public static int CountWithWeapon(IReadOnlyList<bool> hasWeapon)
        {
            if (hasWeapon == null)
            {
                return 0;
            }

            int count = 0;
            for (int i = 0; i < hasWeapon.Count; i++)
            {
                if (hasWeapon[i])
                {
                    count++;
                }
            }

            return count;
        }

        public static bool IsReady(int colonistCount, int withWeapon)
        {
            return colonistCount > 0 && withWeapon > 0;
        }

        public static string ReadyNote(int withWeapon)
        {
            return $"{withWeapon} colonists can hunt";
        }
    }
}
