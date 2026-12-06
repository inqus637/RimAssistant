using System;

namespace RimAssistant.Automations
{
    /// <summary>
    /// Pure BCL validation helper for colony automation rules (selector and action pairs).
    /// Acts as the single source of truth for the HTTP API, the propose_rule tool,
    /// and the Automations UI tab, ensuring that the UI never allows creating or
    /// executing a rule with a dead/unknown selector or forbidden action that would
    /// otherwise silently fail to execute at runtime.
    /// Has no Verse, RimWorld, or UnityEngine dependencies so it can be compiled directly
    /// into the net8.0 test suite.
    /// </summary>
    public static class RuleValidation
    {
        /// <summary>
        /// Validates and resolves the selector type to its canonical casing from SelectorOps.KnownSelectors.
        /// </summary>
        public static bool TryResolveSelector(string selectorType, out string canonicalSelector, out string error)
        {
            if (string.IsNullOrWhiteSpace(selectorType))
            {
                canonicalSelector = null;
                error = "source.selector is required: must be one of " + string.Join(", ", SelectorOps.KnownSelectors);
                return false;
            }

            string trimmed = selectorType.Trim();
            foreach (var s in SelectorOps.KnownSelectors)
            {
                if (string.Equals(s, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    canonicalSelector = s;
                    error = null;
                    return true;
                }
            }

            canonicalSelector = null;
            error = $"invalid selector '{selectorType}': must be one of {string.Join(", ", SelectorOps.KnownSelectors)}";
            return false;
        }

        /// <summary>
        /// Validates and resolves the action designation to its canonical casing from SelectorOps.AllowedActions.
        /// </summary>
        public static bool TryResolveAction(string designationDefName, out string canonicalAction, out string error)
        {
            if (string.IsNullOrWhiteSpace(designationDefName))
            {
                canonicalAction = null;
                error = "action.designation is required: must be one of " + string.Join(", ", SelectorOps.AllowedActions);
                return false;
            }

            string trimmed = designationDefName.Trim();
            foreach (var a in SelectorOps.AllowedActions)
            {
                if (string.Equals(a, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    canonicalAction = a;
                    error = null;
                    return true;
                }
            }

            canonicalAction = null;
            error = $"invalid designation '{designationDefName}': must be one of {string.Join(", ", SelectorOps.AllowedActions)}";
            return false;
        }

        /// <summary>
        /// Validates both selector and action in sequence (selector first, then action).
        /// </summary>
        public static bool Validate(string selectorType, string designationDefName, out string error)
        {
            if (!TryResolveSelector(selectorType, out _, out error))
            {
                return false;
            }

            if (!TryResolveAction(designationDefName, out _, out error))
            {
                return false;
            }

            error = null;
            return true;
        }

        /// <summary>
        /// Boolean predicate checking whether the given selector and action pair is valid.
        /// </summary>
        public static bool IsValid(string selectorType, string designationDefName)
        {
            return Validate(selectorType, designationDefName, out _);
        }
    }
}
