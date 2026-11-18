using System;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Pure BCL helper for detecting work priority mode transitions,
    /// formatting mode strings, and generating warning notes when priorities are enabled.
    /// </summary>
    public static class WorkPriorityModeOps
    {
        /// <summary>
        /// Work priorities mode enabled string representation.
        /// </summary>
        public const string ModeOn = "on";

        /// <summary>
        /// Work priorities mode disabled string representation.
        /// </summary>
        public const string ModeOff = "off";

        /// <summary>
        /// Warning note returned when work priorities mode transitions from off to on.
        /// </summary>
        public const string TurnedOnNote = "priorities mode was OFF and has just been turned ON: colonists whose priorities were never set now have priority 0 for every work type and the colony may stop working; set priorities for every colonist or turn the priorities mode off";

        /// <summary>
        /// Returns the string representation ("on" or "off") for the given priorities mode state.
        /// </summary>
        /// <param name="enabled">Whether priorities mode is enabled.</param>
        /// <returns>"on" if enabled, otherwise "off".</returns>
        public static string ModeString(bool enabled)
        {
            return enabled ? ModeOn : ModeOff;
        }

        /// <summary>
        /// Determines whether priorities mode transitioned from disabled (false) to enabled (true).
        /// </summary>
        /// <param name="wasEnabled">Priorities mode state before operation.</param>
        /// <param name="afterEnabled">Priorities mode state after operation.</param>
        /// <returns>True if and only if wasEnabled is false and afterEnabled is true.</returns>
        public static bool TurnedOn(bool wasEnabled, bool afterEnabled)
        {
            return !wasEnabled && afterEnabled;
        }

        /// <summary>
        /// Describes a work priorities mode transition and response payload fields.
        /// </summary>
        public struct ModeTransition
        {
            /// <summary>
            /// True if work priorities mode transitioned from off to on.
            /// </summary>
            public bool TurnedOnFlag;

            /// <summary>
            /// The current mode string ("on" or "off").
            /// </summary>
            public string Mode;

            /// <summary>
            /// Warning note if mode was turned on, otherwise null.
            /// </summary>
            public string Note;
        }

        /// <summary>
        /// Describes the transition of work priorities mode between pre- and post-operation states.
        /// </summary>
        /// <param name="wasEnabled">Whether priorities mode was enabled before operation.</param>
        /// <param name="afterEnabled">Whether priorities mode was enabled after operation.</param>
        /// <returns>A ModeTransition struct with TurnedOnFlag, Mode, and Note.</returns>
        public static ModeTransition Describe(bool wasEnabled, bool afterEnabled)
        {
            bool turnedOn = TurnedOn(wasEnabled, afterEnabled);
            return new ModeTransition
            {
                TurnedOnFlag = turnedOn,
                Mode = ModeString(afterEnabled),
                Note = turnedOn ? TurnedOnNote : null
            };
        }
    }
}
