using System;
using System.Collections.Generic;

namespace RimAssistant.Agent
{
    /// <summary>
    /// Pure BCL helper that trims one JSON array inside a tool response so that the array text
    /// fits a character budget decided by the tool itself.
    ///
    /// Why this exists: ToolResultBudget.TruncateForRequest (MaxToolResultChars = 6000) is the last
    /// line of defense and cuts the serialized body blindly in the middle of an array, which leaves
    /// the model with a half record and no counters. Tools that own large arrays (markets, pawns,
    /// zone lists) must instead drop WHOLE elements by their own budget and report honest counters
    /// (returned / total / dropped), so the model knows that the list is a prefix, not the world.
    ///
    /// Contract:
    /// - The accepted elements are always a PREFIX of the input, in input order. Elements are never
    ///   cut in half and never reordered, so the result is deterministic for the same input.
    /// - The measured length is the length of the final JSON array text: "[" + element + "," + ... + "]".
    ///   Element length is taken from the caller-supplied projector, i.e. from the actual serialized
    ///   JSON representation of the element, not from a guess.
    /// - reserveChars subtracts a safety margin (envelope keys, counters, note text) from budgetChars
    ///   before filling, so the caller can budget the whole response body instead of guessing the array.
    /// - Zero accepted elements is a valid result (empty input, or no room for brackets plus an
    ///   element) and never throws.
    /// - The single exception to "result fits the budget": when the very first element is already
    ///   larger than the effective budget, exactly that one element is accepted. Returning nothing at
    ///   all for a non-empty non-trivial query would hide the data shape entirely; the caller still
    ///   sees Truncated/Dropped counters plus FitsBudget == false.
    /// - Never throws on any input: null sequence, null projector and null elements are handled.
    ///
    /// This file is deliberately dependency-free: System and System.Collections.Generic only,
    /// no game types, so it is linked into the pure unit-test project.
    /// </summary>
    public static class ToolPayloadBudget
    {
        /// <summary>Length of "[]" - the array text when nothing is accepted.</summary>
        public const int EmptyArrayChars = 2;

        /// <summary>Length of the "," separator inserted between accepted elements.</summary>
        public const int ElementSeparatorChars = 1;

        /// <summary>
        /// Outcome of one budget pass. Counters are exact: TotalCount counts every input element,
        /// Chars is the exact length of the JSON array text that would be emitted for Items.
        /// </summary>
        public sealed class Slice<T>
        {
            /// <summary>Accepted elements (a prefix of the input, original objects, input order).</summary>
            public List<T> Items = new List<T>();

            /// <summary>Serialized JSON representation of each accepted element, same order as Items.</summary>
            public List<string> Json = new List<string>();

            public int AcceptedCount;
            public int TotalCount;

            /// <summary>Exact length of the JSON array text for Items, brackets and separators included.</summary>
            public int Chars;

            /// <summary>Budget as requested by the caller.</summary>
            public int BudgetChars;

            /// <summary>Budget after reserveChars was subtracted; filling stops when this is reached.</summary>
            public int EffectiveBudgetChars;

            /// <summary>True while Chars does not exceed EffectiveBudgetChars.</summary>
            public bool FitsBudget = true;

            /// <summary>True when at least one input element was not accepted.</summary>
            public bool Truncated;

            /// <summary>True when the first element alone exceeded the budget and was accepted anyway.</summary>
            public bool AcceptedOversizedElement;

            /// <summary>How many input elements were dropped by the budget.</summary>
            public int Dropped
            {
                get { return TotalCount - AcceptedCount; }
            }
        }

        /// <summary>
        /// Convenience form for elements that are already serialized JSON strings.
        /// </summary>
        public static Slice<string> SelectSerializedPrefix(IEnumerable<string> jsonElements, int budgetChars, int reserveChars = 0)
        {
            return SelectPrefix<string>(jsonElements, element => element, budgetChars, reserveChars);
        }

        /// <summary>
        /// Greedily accepts a prefix of <paramref name="items"/> while the JSON array text stays
        /// within budgetChars - reserveChars. The first element is accepted even when it does not
        /// fit, unless the effective budget leaves no room for brackets at all.
        /// </summary>
        /// <param name="items">Elements in the order they must be emitted (may be null).</param>
        /// <param name="toJson">Projector returning the final JSON representation of one element (may be null: falls back to a textual form, never to an empty guess).</param>
        /// <param name="budgetChars">Total budget for the array text.</param>
        /// <param name="reserveChars">Margin carved out of budgetChars for envelope keys and counters.</param>
        public static Slice<T> SelectPrefix<T>(IEnumerable<T> items, Func<T, string> toJson, int budgetChars, int reserveChars = 0)
        {
            var slice = new Slice<T>
            {
                BudgetChars = budgetChars
            };

            int reserved = reserveChars > 0 ? reserveChars : 0;
            int effective = budgetChars - reserved;
            slice.EffectiveBudgetChars = effective;
            slice.Chars = EmptyArrayChars;
            slice.FitsBudget = slice.Chars <= effective;

            if (items == null)
            {
                return slice;
            }

            Func<T, string> projector = toJson;
            if (projector == null)
            {
                projector = item => item == null ? "null" : item.ToString() ?? "null";
            }

            bool accepting = true;

            foreach (T item in items)
            {
                slice.TotalCount++;

                if (!accepting)
                {
                    continue;
                }

                string json = projector(item);
                if (json == null)
                {
                    json = "null";
                }

                int separator = slice.AcceptedCount > 0 ? ElementSeparatorChars : 0;
                int candidate = slice.Chars + separator + json.Length;

                if (candidate <= effective)
                {
                    Accept(slice, item, json, candidate);
                    continue;
                }

                if (slice.AcceptedCount == 0 && effective > EmptyArrayChars)
                {
                    // One element only: an honest, oversized record beats an empty array with no shape.
                    Accept(slice, item, json, candidate);
                    slice.AcceptedOversizedElement = true;
                    slice.FitsBudget = false;
                    accepting = false;
                    continue;
                }

                accepting = false;
            }

            slice.Truncated = slice.AcceptedCount < slice.TotalCount;
            return slice;
        }

        private static void Accept<T>(Slice<T> slice, T item, string json, int candidateChars)
        {
            slice.Items.Add(item);
            slice.Json.Add(json);
            slice.AcceptedCount++;
            slice.Chars = candidateChars;
            slice.FitsBudget = slice.FitsBudget && candidateChars <= slice.EffectiveBudgetChars;
        }
    }
}
