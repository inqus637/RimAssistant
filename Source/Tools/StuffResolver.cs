using System;

namespace RimAssistant.Tools
{
    public static class StuffResolver
    {
        /// <summary>
        /// Returns (resolvedStuffName, warning). Pure BCL, unit-testable.
        /// </summary>
        public static (string Stuff, string Warning) Resolve(string defName, bool madeFromStuff, string requestedStuffName)
        {
            if (string.IsNullOrWhiteSpace(requestedStuffName))
            {
                return (null, null);
            }

            if (madeFromStuff)
            {
                return (requestedStuffName, null);
            }

            return (null, $"stuff_ignored: {defName} is not madeFromStuff");
        }
    }
}
