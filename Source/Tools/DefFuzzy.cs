using System;
using System.Collections.Generic;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Pure BCL fuzzy search helper for defName resolution and suggestions.
    /// Does not depend on RimWorld, Verse, or UnityEngine assemblies.
    /// </summary>
    public static class DefFuzzy
    {
        /// <summary>
        /// Returns top matching candidate names for the given query based on exact, suffix, and Levenshtein similarity.
        /// </summary>
        /// <param name="query">The search query string.</param>
        /// <param name="candidates">The collection of candidate strings.</param>
        /// <param name="count">The maximum number of matches to return (default 3).</param>
        /// <returns>A list of up to <paramref name="count"/> best matching candidates, or an empty list if none match.</returns>
        public static List<string> TopMatches(string query, IEnumerable<string> candidates, int count = 3)
        {
            if (string.IsNullOrWhiteSpace(query) || candidates == null || count < 1)
            {
                return new List<string>();
            }

            query = query.Trim();
            if (query.Length == 0)
            {
                return new List<string>();
            }

            // Guard against excessively large strings without throwing
            if (query.Length > 256)
            {
                query = query.Substring(0, 256);
            }

            var queryTokens = SplitQueryTokens(query);

            var strongMatches = new List<(string Candidate, double Score)>();
            var containmentMatches = new List<(string Candidate, double Score)>();
            var fuzzyMatches = new List<(string Candidate, double Score)>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (var candidate in candidates)
            {
                if (string.IsNullOrWhiteSpace(candidate))
                {
                    continue;
                }

                if (!seen.Add(candidate))
                {
                    continue;
                }

                int lev = ComputeLevenshtein(query, candidate);
                int maxLen = Math.Max(query.Length, candidate.Length);
                double score = maxLen == 0 ? 1.0 : 1.0 - ((double)lev / maxLen);

                if (string.Equals(candidate, query, StringComparison.OrdinalIgnoreCase) ||
                    candidate.EndsWith(query, StringComparison.OrdinalIgnoreCase))
                {
                    strongMatches.Add((candidate, score));
                }
                else if (IsContainmentMatch(candidate, query, queryTokens))
                {
                    containmentMatches.Add((candidate, score));
                }
                else if (score >= 0.34)
                {
                    fuzzyMatches.Add((candidate, score));
                }
            }

            int CompareItems((string Candidate, double Score) a, (string Candidate, double Score) b)
            {
                // 1. Descending by score
                int scoreCmp = b.Score.CompareTo(a.Score);
                if (scoreCmp != 0)
                {
                    return scoreCmp;
                }

                // 2. Ascending by name length
                int lenCmp = a.Candidate.Length.CompareTo(b.Candidate.Length);
                if (lenCmp != 0)
                {
                    return lenCmp;
                }

                // 3. Ascending by name Ordinal
                return string.Compare(a.Candidate, b.Candidate, StringComparison.Ordinal);
            }

            strongMatches.Sort(CompareItems);
            containmentMatches.Sort(CompareItems);
            fuzzyMatches.Sort(CompareItems);

            var result = new List<string>(count);

            foreach (var item in strongMatches)
            {
                result.Add(item.Candidate);
                if (result.Count >= count)
                {
                    return result;
                }
            }

            foreach (var item in containmentMatches)
            {
                result.Add(item.Candidate);
                if (result.Count >= count)
                {
                    return result;
                }
            }

            if (containmentMatches.Count == 0)
            {
                foreach (var item in fuzzyMatches)
                {
                    result.Add(item.Candidate);
                    if (result.Count >= count)
                    {
                        return result;
                    }
                }
            }

            return result;
        }

        private static bool IsContainmentMatch(string candidate, string query, List<string> queryTokens)
        {
            if (candidate.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            var words = SplitWords(candidate);
            return MatchesWords(words, queryTokens);
        }

        private static List<string> SplitWords(string s)
        {
            var words = new List<string>();
            if (string.IsNullOrEmpty(s))
            {
                return words;
            }

            int start = -1;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '_' || c == '-' || c == ' ')
                {
                    if (start >= 0)
                    {
                        words.Add(s.Substring(start, i - start));
                        start = -1;
                    }
                    continue;
                }

                if (start < 0)
                {
                    start = i;
                    continue;
                }

                char prev = s[i - 1];
                bool isLowerToUpper = char.IsLower(prev) && char.IsUpper(c);
                bool isUpperSequenceBeforeLower = char.IsUpper(prev) && char.IsUpper(c) && (i + 1 < s.Length) && char.IsLower(s[i + 1]);

                if (isLowerToUpper || isUpperSequenceBeforeLower)
                {
                    words.Add(s.Substring(start, i - start));
                    start = i;
                }
            }

            if (start >= 0)
            {
                words.Add(s.Substring(start, s.Length - start));
            }

            return words;
        }

        private static List<string> SplitQueryTokens(string query)
        {
            var tokens = new List<string>();
            if (string.IsNullOrEmpty(query))
            {
                return tokens;
            }

            int start = -1;
            for (int i = 0; i < query.Length; i++)
            {
                char c = query[i];
                if (c == '_' || c == '-' || c == ' ')
                {
                    if (start >= 0)
                    {
                        tokens.Add(query.Substring(start, i - start));
                        start = -1;
                    }
                    continue;
                }

                if (start < 0)
                {
                    start = i;
                }
            }

            if (start >= 0)
            {
                tokens.Add(query.Substring(start, query.Length - start));
            }

            return tokens;
        }

        private static bool MatchesWords(List<string> candidateWords, List<string> queryTokens)
        {
            if (candidateWords.Count == 0 || queryTokens.Count == 0)
            {
                return false;
            }

            for (int i = 0; i < queryTokens.Count; i++)
            {
                string token = queryTokens[i];
                bool matched = false;
                for (int j = 0; j < candidateWords.Count; j++)
                {
                    if (string.Equals(candidateWords[j], token, StringComparison.OrdinalIgnoreCase))
                    {
                        matched = true;
                        break;
                    }
                }

                if (!matched)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Computes case-insensitive Levenshtein distance between two strings using O(n*m) dynamic programming.
        /// </summary>
        /// <param name="s">First string.</param>
        /// <param name="t">Second string.</param>
        /// <returns>Levenshtein edit distance.</returns>
        private static int ComputeLevenshtein(string s, string t)
        {
            if (string.Equals(s, t, StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }

            int n = s.Length;
            int m = t.Length;

            if (n == 0) return m;
            if (m == 0) return n;

            int[] v0 = new int[m + 1];
            int[] v1 = new int[m + 1];

            for (int j = 0; j <= m; j++)
            {
                v0[j] = j;
            }

            for (int i = 0; i < n; i++)
            {
                v1[0] = i + 1;
                char sChar = char.ToLowerInvariant(s[i]);

                for (int j = 0; j < m; j++)
                {
                    char tChar = char.ToLowerInvariant(t[j]);
                    int cost = (sChar == tChar) ? 0 : 1;
                    v1[j + 1] = Math.Min(v1[j] + 1, Math.Min(v0[j + 1] + 1, v0[j] + cost));
                }

                for (int j = 0; j <= m; j++)
                {
                    v0[j] = v1[j];
                }
            }

            return v0[m];
        }
    }
}
