using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Source-gate ratchet and order verification for required integer argument reading:
    /// 1. Zero tolerance for Source/Tools/Cheats/** against unmanaged raw Value&lt;int&gt;() pattern;
    /// 2. Ratchet for non-cheat tools in Source/Tools/** against the same forbidden pattern;
    /// 3. Per-file execution order gate for 5 cheat tools ensuring ToolArgs.TryGetInt executes before game markers;
    /// 4. Pins for ScanOreTool.cs ensuring TryGetInt executes before new IntVec3( and no 0 fallback GetInt calls remain;
    /// 5. Pinning canonical error string constants from ToolArgs.
    /// </summary>
    public class AuditCheatRawValueGateTests
    {
        private static readonly string RepoDir = FindRepoDir();
        private static readonly string ToolsDir = Path.Combine(RepoDir, "Source", "Tools");
        private static readonly string CheatsDir = Path.Combine(ToolsDir, "Cheats");

        /// <summary>
        /// Forbidden regex covering both dot and null-conditional forms of direct Value&lt;int&gt;() access
        /// across any lowercase identifier key ([a-z_][a-z0-9_]*), ensuring no new integer argument
        /// can bypass the gate via a key name missing from an enumeration.
        /// </summary>
        private static readonly Regex ForbiddenRawValueIntRegex = new Regex(
            @"\[\s*""([a-z_][a-z0-9_]*)""\s*\]\s*\??\.\s*Value\s*<\s*int\s*>\s*\(\s*\)",
            RegexOptions.Compiled);

        /// <summary>
        /// Unified allow-list for required integer argument reading in Source/Tools/** (including Cheats).
        /// Format: "FileName.cs:\"key\"" -> expected exact occurrence count.
        /// Must remain empty so all tools strictly parse required integers via ToolArgs.TryGetInt.
        /// </summary>
        private static readonly Dictionary<string, int> RawValueIntAllowList = new Dictionary<string, int>(StringComparer.Ordinal);

        private static readonly string[] GameMarkers =
        {
            "EnsureGameLoadedAsync(",
            "EnqueueAsync(",
            "new IntVec3(",
            "GenSpawn.Spawn(",
            "pawn.Position",
            "HealthUtility."
        };

        private static readonly string[] LeakedNewtonsoftTexts =
        {
            "\"invalid coordinates:\"",
            "\"invalid pawn_id:\"",
            "\"point must contain x and z\""
        };

        private static string FindRepoDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "Source")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "Defs")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Repo directory not found from " + AppContext.BaseDirectory);
        }

        private static Dictionary<string, List<string>> FindRawValueViolations()
        {
            var results = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var csFiles = Directory.GetFiles(ToolsDir, "*.cs", SearchOption.AllDirectories);

            foreach (var file in csFiles)
            {
                string fileName = Path.GetFileName(file);
                string[] lines = File.ReadAllLines(file);

                for (int i = 0; i < lines.Length; i++)
                {
                    string rawLine = lines[i];
                    string line = rawLine.Trim();

                    // Skip comment lines
                    if (line.StartsWith("//", StringComparison.Ordinal) ||
                        line.StartsWith("*", StringComparison.Ordinal) ||
                        line.StartsWith("/*", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    int commentIdx = line.IndexOf("//", StringComparison.Ordinal);
                    string codeOnly = commentIdx >= 0 ? line.Substring(0, commentIdx) : line;

                    var matches = ForbiddenRawValueIntRegex.Matches(codeOnly);
                    foreach (Match match in matches)
                    {
                        string key = match.Groups[1].Value;
                        string allowKey = $"{fileName}:\"{key}\"";
                        string detail = $"{file}:{i + 1}: {line} (forbidden raw Value<int>() on key \"{key}\")";

                        if (!results.TryGetValue(allowKey, out var list))
                        {
                            list = new List<string>();
                            results[allowKey] = list;
                        }
                        list.Add(detail);
                    }
                }
            }

            return results;
        }

        #region 1. Zero tolerance for Source/Tools/** (including Cheats)

        [Fact]
        public void SourceGate_Tools_AllowList_MustBeEmpty()
        {
            Assert.Empty(RawValueIntAllowList);
        }

        [Fact]
        public void SourceGate_Tools_ExactCounts_MatchRawValueIntAllowList()
        {
            Assert.Empty(RawValueIntAllowList);
            var allOccurrences = FindRawValueViolations();
            var errors = new List<string>();

            // 1. Any pair outside allow list or with more occurrences than expected -> FAIL
            foreach (var kvp in allOccurrences)
            {
                string key = kvp.Key;
                int actualCount = kvp.Value.Count;
                if (!RawValueIntAllowList.TryGetValue(key, out int expectedCount))
                {
                    foreach (var violation in kvp.Value)
                    {
                        errors.Add($"Forbidden pattern outside allow-list: {violation}");
                    }
                }
                else if (actualCount > expectedCount)
                {
                    errors.Add($"Allow-list entry '{key}' exceeded expected count: expected {expectedCount}, found {actualCount}. Details:\n" +
                               string.Join("\n", kvp.Value));
                }
            }

            // 2. Any pair in allow list with fewer occurrences -> FAIL
            foreach (var kvp in RawValueIntAllowList)
            {
                string key = kvp.Key;
                int expectedCount = kvp.Value;
                int actualCount = allOccurrences.TryGetValue(key, out var list) ? list.Count : 0;
                if (actualCount < expectedCount)
                {
                    errors.Add($"Allow-list entry '{key}' found fewer occurrences than expected: expected {expectedCount}, found {actualCount}. Shrink or remove the allow-list entry.");
                }
            }

            Assert.True(
                errors.Count == 0,
                "AuditCheatRawValueGate exact count validation failed:\n" + string.Join("\n", errors));
        }

        [Fact]
        public void SourceGate_Tools_ZeroTolerance_NoForbiddenRawValueIntPattern()
        {
            var offenders = new List<string>();
            var allOccurrences = FindRawValueViolations();

            foreach (var kvp in allOccurrences)
            {
                string allowKey = kvp.Key;
                if (!RawValueIntAllowList.ContainsKey(allowKey))
                {
                    foreach (var violation in kvp.Value)
                    {
                        offenders.Add(violation);
                    }
                }
            }

            Assert.True(
                offenders.Count == 0,
                "Found forbidden [\"key\"].Value<int>() patterns outside allow-list in Source/Tools/**. " +
                "Required integers must be parsed with ToolArgs.TryGetInt. Offenders:\n" +
                string.Join("\n", offenders));
        }

        [Fact]
        public void SourceGate_Tools_AllowList_EveryEntryMustExistInCode()
        {
            Assert.Empty(RawValueIntAllowList);
            var allOccurrences = FindRawValueViolations();
            foreach (var kvp in RawValueIntAllowList)
            {
                string allowed = kvp.Key;
                int expectedCount = kvp.Value;
                Assert.True(
                    allOccurrences.TryGetValue(allowed, out var occurrences) && occurrences.Count == expectedCount,
                    $"Allow-list entry '{allowed}' was not found with exact count {expectedCount} in tools.");
            }

            Assert.Equal(RawValueIntAllowList.Count, allOccurrences.Count);
        }

        #endregion

        #region 2. Second line of defense: Broad identifier.Value<int>() and identifier.Value<float>() gate

        // Why the second line of defense is needed:
        // The first-line regex (ForbiddenRawValueIntRegex) only matches direct indexing on string literals
        // like ["key"].Value<int>(). It cannot detect raw .Value<int>() or .Value<float>() calls made on
        // intermediate local variables, JProperty values, or array elements (e.g. token.Value<int>(),
        // tX1.Value<int>(), prop.Value.Value<int>()).
        // This second line scans all C# source files in Source/Tools/** with broader identifier.Value<T>()
        // regexes, ensuring that no tool bypasses strict parsing helpers (ToolArgs.TryGetInt, ToolArgs.TryGetNumber).

        private static readonly Regex ForbiddenBroadValueIntRegex = new Regex(
            @"\.Value\s*<\s*int\s*>\s*\(\s*\)",
            RegexOptions.Compiled);

        private static readonly Regex ForbiddenBroadValueFloatRegex = new Regex(
            @"\.Value\s*<\s*float\s*>\s*\(\s*\)",
            RegexOptions.Compiled);

        private static readonly Dictionary<string, int> FormAllowList = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            { "ToolArgs.cs:.Value<int>", 15 },
            { "ToolArgs.cs:.Value<float>", 1 }
        };

        private static Dictionary<string, List<string>> FindBroadValueViolations()
        {
            var results = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var csFiles = Directory.GetFiles(ToolsDir, "*.cs", SearchOption.AllDirectories);

            foreach (var file in csFiles)
            {
                string fileName = Path.GetFileName(file);
                string[] lines = File.ReadAllLines(file);

                for (int i = 0; i < lines.Length; i++)
                {
                    string rawLine = lines[i];
                    string line = rawLine.Trim();

                    // Skip comment lines
                    if (line.StartsWith("//", StringComparison.Ordinal) ||
                        line.StartsWith("*", StringComparison.Ordinal) ||
                        line.StartsWith("/*", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    int commentIdx = line.IndexOf("//", StringComparison.Ordinal);
                    string codeOnly = commentIdx >= 0 ? line.Substring(0, commentIdx) : line;

                    var intMatches = ForbiddenBroadValueIntRegex.Matches(codeOnly);
                    foreach (Match match in intMatches)
                    {
                        string allowKey = $"{fileName}:.Value<int>";
                        string detail = $"{file}:{i + 1}: {line} (forbidden raw Value<int>())";
                        if (!results.TryGetValue(allowKey, out var list))
                        {
                            list = new List<string>();
                            results[allowKey] = list;
                        }
                        list.Add(detail);
                    }

                    var floatMatches = ForbiddenBroadValueFloatRegex.Matches(codeOnly);
                    foreach (Match match in floatMatches)
                    {
                        string allowKey = $"{fileName}:.Value<float>";
                        string detail = $"{file}:{i + 1}: {line} (forbidden raw Value<float>())";
                        if (!results.TryGetValue(allowKey, out var list))
                        {
                            list = new List<string>();
                            results[allowKey] = list;
                        }
                        list.Add(detail);
                    }
                }
            }

            return results;
        }

        [Fact]
        public void SecondLine_AllowList_MustContainOnlyToolArgsEntries()
        {
            Assert.Equal(2, FormAllowList.Count);
            foreach (var key in FormAllowList.Keys)
            {
                Assert.StartsWith("ToolArgs.cs:", key, StringComparison.Ordinal);
            }
        }

        [Fact]
        public void SecondLine_ExactCounts_MatchFormAllowList()
        {
            var allOccurrences = FindBroadValueViolations();
            var errors = new List<string>();

            // (1) Any pair outside allow list or with more occurrences than expected -> FAIL
            foreach (var kvp in allOccurrences)
            {
                string key = kvp.Key;
                int actualCount = kvp.Value.Count;
                if (!FormAllowList.TryGetValue(key, out int expectedCount))
                {
                    foreach (var violation in kvp.Value)
                    {
                        errors.Add($"Forbidden pattern outside allow-list: {violation}");
                    }
                }
                else if (actualCount > expectedCount)
                {
                    errors.Add($"Allow-list entry '{key}' exceeded expected count: expected {expectedCount}, found {actualCount}. Details:\n" +
                               string.Join("\n", kvp.Value));
                }
            }

            // (2) Any pair in allow list with fewer occurrences than expected -> FAIL
            foreach (var kvp in FormAllowList)
            {
                string key = kvp.Key;
                int expectedCount = kvp.Value;
                int actualCount = allOccurrences.TryGetValue(key, out var list) ? list.Count : 0;
                if (actualCount < expectedCount)
                {
                    errors.Add($"Allow-list entry '{key}' found fewer occurrences than expected: expected {expectedCount}, found {actualCount}. Shrink or update allow-list entry.");
                }
            }

            Assert.True(
                errors.Count == 0,
                "SecondLine broad value validation failed:\n" + string.Join("\n", errors));
        }

        [Fact]
        public void SecondLine_ZeroTolerance_NoForbiddenPatternOutsideToolArgs()
        {
            var offenders = new List<string>();
            var allOccurrences = FindBroadValueViolations();

            foreach (var kvp in allOccurrences)
            {
                string key = kvp.Key;
                if (!FormAllowList.ContainsKey(key))
                {
                    foreach (var violation in kvp.Value)
                    {
                        offenders.Add(violation);
                    }
                }
            }

            Assert.True(
                offenders.Count == 0,
                "Found forbidden broad .Value<int>() or .Value<float>() patterns outside ToolArgs.cs in Source/Tools/**. Offenders:\n" +
                string.Join("\n", offenders));
        }

        [Fact]
        public void SecondLine_AllowList_EveryEntryMustExistInCode()
        {
            var allOccurrences = FindBroadValueViolations();
            foreach (var kvp in FormAllowList)
            {
                string allowed = kvp.Key;
                int expectedCount = kvp.Value;
                Assert.True(
                    allOccurrences.TryGetValue(allowed, out var occurrences) && occurrences.Count == expectedCount,
                    $"Allow-list entry '{allowed}' was not found with exact count {expectedCount} in tools.");
            }

            Assert.Equal(FormAllowList.Count, allOccurrences.Count);
        }

        [Fact]
        public void TryGetNumber_ValidFloatAndInt_ReturnsTrueWithoutClamping()
        {
            var tokenFloat = new JValue(0.25f);
            Assert.True(ToolArgs.TryGetNumber(tokenFloat, "min_fertility", out float valFloat, out string errFloat));
            Assert.Equal(0.25f, valFloat);
            Assert.Null(errFloat);

            var tokenLarge = new JValue(10.0f);
            Assert.True(ToolArgs.TryGetNumber(tokenLarge, "min_fertility", out float valLarge, out string errLarge));
            Assert.Equal(10.0f, valLarge);
            Assert.Null(errLarge);

            var tokenInt = new JValue(42);
            Assert.True(ToolArgs.TryGetNumber(tokenInt, "num", out float valInt, out string errInt));
            Assert.Equal(42f, valInt);
            Assert.Null(errInt);
        }

        [Fact]
        public void TryGetNumber_NullOrUndefined_ReturnsRequired()
        {
            Assert.False(ToolArgs.TryGetNumber(null, "num", out float val1, out string err1));
            Assert.Equal(0f, val1);
            Assert.Equal("num is required", err1);

            Assert.False(ToolArgs.TryGetNumber(JValue.CreateNull(), "num", out float val2, out string err2));
            Assert.Equal(0f, val2);
            Assert.Equal("num is required", err2);

            Assert.False(ToolArgs.TryGetNumber(JValue.CreateUndefined(), "num", out float val3, out string err3));
            Assert.Equal(0f, val3);
            Assert.Equal("num is required", err3);
        }

        [Theory]
        [InlineData("not_a_number")]
        [InlineData(true)]
        public void TryGetNumber_InvalidTypes_ReturnsMustBeNumber(object input)
        {
            var token = new JValue(input);
            Assert.False(ToolArgs.TryGetNumber(token, "min_fertility", out float val, out string err));
            Assert.Equal(0f, val);
            Assert.Equal("min_fertility must be a number", err);
        }

        [Fact]
        public void TryGetNumber_NaNAndInfinity_ReturnsMustBeNumber()
        {
            var nanToken = new JValue(float.NaN);
            Assert.False(ToolArgs.TryGetNumber(nanToken, "min_fertility", out float valNan, out string errNan));
            Assert.Equal(0f, valNan);
            Assert.Equal("min_fertility must be a number", errNan);

            var infToken = new JValue(float.PositiveInfinity);
            Assert.False(ToolArgs.TryGetNumber(infToken, "min_fertility", out float valInf, out string errInf));
            Assert.Equal(0f, valInf);
            Assert.Equal("min_fertility must be a number", errInf);
        }

        #endregion

        #region 3. Order gate for 5 cheat tools

        [Theory]
        [InlineData("CheatBuildTool.cs", new[] { "x", "z" })]
        [InlineData("SpawnPawnTool.cs", new[] { "x", "z" })]
        [InlineData("SpawnThingTool.cs", new[] { "x", "z" })]
        [InlineData("TeleportPawnTool.cs", new[] { "pawn_id", "x", "z" })]
        [InlineData("HealPawnTool.cs", new[] { "pawn_id" })]
        public void SourceGate_CheatTools_TryGetIntOrderBeforeGameExecution(string fileName, string[] requiredKeys)
        {
            string filePath = Path.Combine(CheatsDir, fileName);
            Assert.True(File.Exists(filePath), $"Cheat tool file must exist: {filePath}");
            string[] lines = File.ReadAllLines(filePath);

            int lastTryGetIntLine = -1;
            foreach (var key in requiredKeys)
            {
                bool keyFound = false;
                for (int i = 0; i < lines.Length; i++)
                {
                    string rawLine = lines[i];
                    string line = rawLine.Trim();
                    if (line.StartsWith("//", StringComparison.Ordinal) ||
                        line.StartsWith("*", StringComparison.Ordinal) ||
                        line.StartsWith("/*", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    int commentIdx = line.IndexOf("//", StringComparison.Ordinal);
                    string codeOnly = commentIdx >= 0 ? line.Substring(0, commentIdx) : line;

                    if (codeOnly.Contains("ToolArgs.TryGetInt") && codeOnly.Contains($"\"{key}\""))
                    {
                        keyFound = true;
                        if (i > lastTryGetIntLine)
                        {
                            lastTryGetIntLine = i;
                        }
                    }
                }

                Assert.True(keyFound, $"{fileName} must call ToolArgs.TryGetInt with required key \"{key}\"");
            }

            int earliestMarkerLine = int.MaxValue;
            string earliestMarkerName = null;
            for (int i = 0; i < lines.Length; i++)
            {
                string rawLine = lines[i];
                string line = rawLine.Trim();
                if (line.StartsWith("//", StringComparison.Ordinal) ||
                    line.StartsWith("*", StringComparison.Ordinal) ||
                    line.StartsWith("/*", StringComparison.Ordinal))
                {
                    continue;
                }

                int commentIdx = line.IndexOf("//", StringComparison.Ordinal);
                string codeOnly = commentIdx >= 0 ? line.Substring(0, commentIdx) : line;

                foreach (var marker in GameMarkers)
                {
                    if (codeOnly.Contains(marker))
                    {
                        if (i < earliestMarkerLine)
                        {
                            earliestMarkerLine = i;
                            earliestMarkerName = marker;
                        }
                    }
                }
            }

            Assert.True(earliestMarkerLine < int.MaxValue, $"{fileName} must contain at least one game marker");
            Assert.True(
                lastTryGetIntLine < earliestMarkerLine,
                $"{fileName}: Last ToolArgs.TryGetInt call (line {lastTryGetIntLine + 1}) must strictly precede earliest game marker '{earliestMarkerName}' (line {earliestMarkerLine + 1})");

            // Verify no leaked Newtonsoft text literals in code
            for (int i = 0; i < lines.Length; i++)
            {
                string rawLine = lines[i];
                string line = rawLine.Trim();
                if (line.StartsWith("//", StringComparison.Ordinal) ||
                    line.StartsWith("*", StringComparison.Ordinal) ||
                    line.StartsWith("/*", StringComparison.Ordinal))
                {
                    continue;
                }

                int commentIdx = line.IndexOf("//", StringComparison.Ordinal);
                string codeOnly = commentIdx >= 0 ? line.Substring(0, commentIdx) : line;

                foreach (var leaked in LeakedNewtonsoftTexts)
                {
                    Assert.False(
                        codeOnly.Contains(leaked),
                        $"{fileName}:{i + 1} contains forbidden leaked Newtonsoft text literal {leaked}: {line}");
                }
            }
        }

        #endregion

        #region 4. Pins for ScanOreTool.cs

        [Fact]
        public void SourceGate_ScanOreTool_TryGetIntBeforeNewIntVec3_AndNoZeroFallback()
        {
            string path = Path.Combine(ToolsDir, "ScanOreTool.cs");
            Assert.True(File.Exists(path), $"Tool file must exist: {path}");
            string[] lines = File.ReadAllLines(path);

            int lastTryGetIntLine = -1;
            string[] requiredKeys = { "x", "z" };
            foreach (var key in requiredKeys)
            {
                bool found = false;
                for (int i = 0; i < lines.Length; i++)
                {
                    string rawLine = lines[i];
                    string line = rawLine.Trim();
                    if (line.StartsWith("//", StringComparison.Ordinal) ||
                        line.StartsWith("*", StringComparison.Ordinal) ||
                        line.StartsWith("/*", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    int commentIdx = line.IndexOf("//", StringComparison.Ordinal);
                    string codeOnly = commentIdx >= 0 ? line.Substring(0, commentIdx) : line;

                    if (codeOnly.Contains("ToolArgs.TryGetInt") && codeOnly.Contains($"\"{key}\""))
                    {
                        found = true;
                        if (i > lastTryGetIntLine)
                        {
                            lastTryGetIntLine = i;
                        }
                    }
                }

                Assert.True(found, $"ScanOreTool.cs must call ToolArgs.TryGetInt with required key \"{key}\"");
            }

            int earliestIntVec3Line = int.MaxValue;
            for (int i = 0; i < lines.Length; i++)
            {
                string rawLine = lines[i];
                string line = rawLine.Trim();
                if (line.StartsWith("//", StringComparison.Ordinal) ||
                    line.StartsWith("*", StringComparison.Ordinal) ||
                    line.StartsWith("/*", StringComparison.Ordinal))
                {
                    continue;
                }

                int commentIdx = line.IndexOf("//", StringComparison.Ordinal);
                string codeOnly = commentIdx >= 0 ? line.Substring(0, commentIdx) : line;

                if (codeOnly.Contains("new IntVec3("))
                {
                    if (i < earliestIntVec3Line)
                    {
                        earliestIntVec3Line = i;
                    }
                }
            }

            Assert.True(earliestIntVec3Line < int.MaxValue, "ScanOreTool.cs must contain new IntVec3(");
            Assert.True(
                lastTryGetIntLine < earliestIntVec3Line,
                $"ScanOreTool.cs: Last ToolArgs.TryGetInt (line {lastTryGetIntLine + 1}) must strictly precede new IntVec3( (line {earliestIntVec3Line + 1})");

            // Must not contain ToolArgs.GetInt with literal 0 fallback for x/z
            var getIntZeroFallbackRegex = new Regex(@"\bGetInt\s*\([^,]+,\s*""(x|z)""\s*,\s*0\b", RegexOptions.Compiled);
            for (int i = 0; i < lines.Length; i++)
            {
                string rawLine = lines[i];
                string line = rawLine.Trim();
                if (line.StartsWith("//", StringComparison.Ordinal) ||
                    line.StartsWith("*", StringComparison.Ordinal) ||
                    line.StartsWith("/*", StringComparison.Ordinal))
                {
                    continue;
                }

                int commentIdx = line.IndexOf("//", StringComparison.Ordinal);
                string codeOnly = commentIdx >= 0 ? line.Substring(0, commentIdx) : line;

                Assert.False(
                    getIntZeroFallbackRegex.IsMatch(codeOnly),
                    $"ScanOreTool.cs:{i + 1} must not contain GetInt with key x/z and 0 fallback: {line}");
            }

            // Preserves textual refusal "provide point with radius or rect"
            string fullText = File.ReadAllText(path);
            Assert.Contains("provide point with radius or rect", fullText);
        }

        #endregion

        #region 5. Canonical text pins

        [Fact]
        public void CanonicalTexts_TryGetInt_MissingKeyX_ReturnsRequired()
        {
            var obj = new JObject();
            bool ok = ToolArgs.TryGetInt(obj, "x", out int val, out string err);
            Assert.False(ok);
            Assert.Equal(0, val);
            Assert.Equal("x is required", err);
        }

        [Fact]
        public void CanonicalTexts_TryGetInt_JsonNullX_ReturnsRequired()
        {
            var obj = new JObject { ["x"] = JValue.CreateNull() };
            bool ok = ToolArgs.TryGetInt(obj, "x", out int val, out string err);
            Assert.False(ok);
            Assert.Equal(0, val);
            Assert.Equal("x is required", err);
        }

        [Fact]
        public void CanonicalTexts_TryGetInt_String12InX_ReturnsMustBeInteger()
        {
            var obj = new JObject { ["x"] = "12" };
            bool ok = ToolArgs.TryGetInt(obj, "x", out int val, out string err);
            Assert.False(ok);
            Assert.Equal(0, val);
            Assert.Equal("x must be an integer", err);
        }

        [Fact]
        public void CanonicalTexts_TryGetInt_BoolTrueInPawnId_ReturnsMustBeInteger()
        {
            var obj = new JObject { ["pawn_id"] = true };
            bool ok = ToolArgs.TryGetInt(obj, "pawn_id", out int val, out string err);
            Assert.False(ok);
            Assert.Equal(0, val);
            Assert.Equal("pawn_id must be an integer", err);
        }

        [Theory]
        [InlineData("x", "x is required", "x must be an integer")]
        [InlineData("z", "z is required", "z must be an integer")]
        [InlineData("pawn_id", "pawn_id is required", "pawn_id must be an integer")]
        [InlineData("zone_id", "zone_id is required", "zone_id must be an integer")]
        [InlineData("project_id", "project_id is required", "project_id must be an integer")]
        public void CanonicalTexts_TryGetInt_RequiredKeys_PinCanonicalTexts(string key, string expectedRequiredErr, string expectedMustBeIntErr)
        {
            var missingObj = new JObject();
            bool missingOk = ToolArgs.TryGetInt(missingObj, key, out int missingVal, out string missingErr);
            Assert.False(missingOk);
            Assert.Equal(0, missingVal);
            Assert.Equal(expectedRequiredErr, missingErr);

            var stringObj = new JObject { [key] = "12" };
            bool stringOk = ToolArgs.TryGetInt(stringObj, key, out int stringVal, out string stringErr);
            Assert.False(stringOk);
            Assert.Equal(0, stringVal);
            Assert.Equal(expectedMustBeIntErr, stringErr);
        }

        [Fact]
        public void CanonicalTexts_RectConstants_PinExactStrings()
        {
            Assert.Equal("rect must be an object with integer x1, z1, x2, z2", ToolArgs.RectMustBeObjectError);
            Assert.Equal("rect requires integer x1, z1, x2, z2", ToolArgs.RectRequiresCoordinatesError);
            Assert.Equal("rect coordinates must be integers", ToolArgs.RectCoordinatesMustBeIntegersError);
        }

        #endregion
    }
}
