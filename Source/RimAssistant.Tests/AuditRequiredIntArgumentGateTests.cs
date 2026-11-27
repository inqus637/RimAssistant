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
    /// Source-gate ratchet and unit tests for required integer argument parsing in tools:
    /// - Strict TryGetInt helper (no soft conversions, rejects non-integer/null/missing/overflow values);
    /// - TryGetRequiredRectCoordinates helper (strict coordinates x1, z1, x2, z2 without clamping or min/max normalization);
    /// - Ratchet against any IntOr(..., 0) fallback calls on required coordinate/entity identifier keys across Source/Tools;
    /// - Verification of production tool call sites (PlanConstructionProjectTool, PlaceBlueprintTool, PlaceProjectTool, VerifyProjectTool, GetProjectStatusTool);
    /// - Pinning canonical error string constants.
    /// </summary>
    public class AuditRequiredIntArgumentGateTests
    {
        private static readonly string RepoDir = FindRepoDir();
        private static readonly string ToolsDir = Path.Combine(RepoDir, "Source", "Tools");

        /// <summary>
        /// Ratchet: allowed calls to IntOr with forbidden required keys and fallback 0 in Source/Tools.
        /// Format: "FileName.cs:\"key\"".
        /// Must remain empty so required arguments fail fast and explicitly instead of silently falling back to 0.
        /// </summary>
        private static readonly HashSet<string> IntOrZeroAllowList = new HashSet<string>(StringComparer.Ordinal);

        private static readonly string[] ForbiddenRequiredKeys =
        {
            "x", "z", "x1", "z1", "x2", "z2",
            "min_x", "min_z", "max_x", "max_z",
            "project_id", "thing_id", "thing_ids", "pawn_id", "zone_id", "bill_id", "table_id", "id"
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

        #region 1. Unit tests: ToolArgs.TryGetInt

        [Fact]
        public void TryGetInt_Token_WhenNullOrJsonNullOrUndefined_ReturnsFalseAndRequiredError()
        {
            // null JToken
            bool okNull = ToolArgs.TryGetInt((JToken)null, "count", out int valNull, out string errNull);
            Assert.False(okNull);
            Assert.Equal(0, valNull);
            Assert.Equal("count is required", errNull);

            // JTokenType.Null
            var tokenJsonNull = JValue.CreateNull();
            bool okJsonNull = ToolArgs.TryGetInt(tokenJsonNull, "target_id", out int valJsonNull, out string errJsonNull);
            Assert.False(okJsonNull);
            Assert.Equal(0, valJsonNull);
            Assert.Equal("target_id is required", errJsonNull);

            // JTokenType.Undefined
            var tokenUndefined = JValue.CreateUndefined();
            bool okUndefined = ToolArgs.TryGetInt(tokenUndefined, "slot", out int valUndefined, out string errUndefined);
            Assert.False(okUndefined);
            Assert.Equal(0, valUndefined);
            Assert.Equal("slot is required", errUndefined);
        }

        [Fact]
        public void TryGetInt_Args_WhenArgsNullOrKeyNullOrEmpty_ReturnsFalseAndRequiredError()
        {
            // args == null
            bool okNullArgs = ToolArgs.TryGetInt((JObject)null, "x", out int valNullArgs, out string errNullArgs);
            Assert.False(okNullArgs);
            Assert.Equal(0, valNullArgs);
            Assert.Equal("x is required", errNullArgs);

            var obj = new JObject { ["x"] = 10 };

            // key == null
            bool okNullKey = ToolArgs.TryGetInt(obj, null, out int valNullKey, out string errNullKey);
            Assert.False(okNullKey);
            Assert.Equal(0, valNullKey);
            Assert.Equal(" is required", errNullKey);

            // key == ""
            bool okEmptyKey = ToolArgs.TryGetInt(obj, "", out int valEmptyKey, out string errEmptyKey);
            Assert.False(okEmptyKey);
            Assert.Equal(0, valEmptyKey);
            Assert.Equal(" is required", errEmptyKey);
        }

        [Fact]
        public void TryGetInt_Args_WhenKeyMissingOrJsonNull_ReturnsFalseAndRequiredError()
        {
            var obj = JObject.Parse("{\"present\": 10, \"null_val\": null}");

            // Missing key
            bool okMissing = ToolArgs.TryGetInt(obj, "absent", out int valMissing, out string errMissing);
            Assert.False(okMissing);
            Assert.Equal(0, valMissing);
            Assert.Equal("absent is required", errMissing);

            // JSON null
            bool okNull = ToolArgs.TryGetInt(obj, "null_val", out int valNull, out string errNull);
            Assert.False(okNull);
            Assert.Equal(0, valNull);
            Assert.Equal("null_val is required", errNull);
        }

        [Fact]
        public void TryGetInt_WhenStringValue_RejectsWithoutSoftConversion()
        {
            // In contrast to IntOr, TryGetInt refuses soft string conversions ("12" -> fail)
            var strToken = new JValue("12");
            bool okToken = ToolArgs.TryGetInt(strToken, "count", out int valToken, out string errToken);
            Assert.False(okToken);
            Assert.Equal(0, valToken);
            Assert.Equal("count must be an integer", errToken);

            var obj = JObject.Parse("{\"x\": \"12\", \"bad\": \"not_a_number\"}");

            bool okObj12 = ToolArgs.TryGetInt(obj, "x", out int valObj12, out string errObj12);
            Assert.False(okObj12);
            Assert.Equal(0, valObj12);
            Assert.Equal("x must be an integer", errObj12);

            bool okBad = ToolArgs.TryGetInt(obj, "bad", out int valBad, out string errBad);
            Assert.False(okBad);
            Assert.Equal(0, valBad);
            Assert.Equal("bad must be an integer", errBad);
        }

        [Fact]
        public void TryGetInt_WhenNonIntegerTypes_ReturnsFalseAndMustBeIntegerError()
        {
            // double 3.7
            bool okDouble = ToolArgs.TryGetInt(new JValue(3.7), "val", out int valDouble, out string errDouble);
            Assert.False(okDouble);
            Assert.Equal(0, valDouble);
            Assert.Equal("val must be an integer", errDouble);

            // bool true
            bool okBool = ToolArgs.TryGetInt(new JValue(true), "flag", out int valBool, out string errBool);
            Assert.False(okBool);
            Assert.Equal(0, valBool);
            Assert.Equal("flag must be an integer", errBool);

            // JArray
            bool okArray = ToolArgs.TryGetInt(new JArray(1, 2, 3), "list", out int valArray, out string errArray);
            Assert.False(okArray);
            Assert.Equal(0, valArray);
            Assert.Equal("list must be an integer", errArray);

            // JObject
            var jobjToken = new JObject { ["nested"] = 5 };
            bool okObj = ToolArgs.TryGetInt((JToken)jobjToken, "sub", out int valObj, out string errObj);
            Assert.False(okObj);
            Assert.Equal(0, valObj);
            Assert.Equal("sub must be an integer", errObj);

            // JObject nested inside args
            var argsObj = new JObject { ["sub"] = new JObject { ["nested"] = 5 } };
            bool okArgsObj = ToolArgs.TryGetInt(argsObj, "sub", out int valArgsObj, out string errArgsObj);
            Assert.False(okArgsObj);
            Assert.Equal(0, valArgsObj);
            Assert.Equal("sub must be an integer", errArgsObj);
        }

        [Fact]
        public void TryGetInt_WhenIntegerOverflow_ReturnsFalseAndMustBeIntegerError()
        {
            // 3000000000 (overflows signed 32-bit int)
            var tokenPos = new JValue(3000000000L);
            bool okPos = ToolArgs.TryGetInt(tokenPos, "big", out int valPos, out string errPos);
            Assert.False(okPos);
            Assert.Equal(0, valPos);
            Assert.Equal("big must be an integer", errPos);

            // -3000000000 (underflows signed 32-bit int)
            var tokenNeg = new JValue(-3000000000L);
            bool okNeg = ToolArgs.TryGetInt(tokenNeg, "neg", out int valNeg, out string errNeg);
            Assert.False(okNeg);
            Assert.Equal(0, valNeg);
            Assert.Equal("neg must be an integer", errNeg);

            // From parsed JObject
            var parsed = JObject.Parse("{\"huge\": 3000000000, \"tiny\": -3000000000}");
            bool okParsedPos = ToolArgs.TryGetInt(parsed, "huge", out int valPPos, out string errPPos);
            Assert.False(okParsedPos);
            Assert.Equal(0, valPPos);
            Assert.Equal("huge must be an integer", errPPos);

            bool okParsedNeg = ToolArgs.TryGetInt(parsed, "tiny", out int valPNeg, out string errPNeg);
            Assert.False(okParsedNeg);
            Assert.Equal(0, valPNeg);
            Assert.Equal("tiny must be an integer", errPNeg);
        }

        [Fact]
        public void TryGetInt_WhenValidIntegers_ReturnsTrueWithParsedValueAndNullError()
        {
            // Negative
            bool okNeg = ToolArgs.TryGetInt(new JValue(-50), "neg", out int valNeg, out string errNeg);
            Assert.True(okNeg);
            Assert.Equal(-50, valNeg);
            Assert.Null(errNeg);

            // Zero
            bool okZero = ToolArgs.TryGetInt(new JValue(0), "zero", out int valZero, out string errZero);
            Assert.True(okZero);
            Assert.Equal(0, valZero);
            Assert.Null(errZero);

            // Max value
            bool okMax = ToolArgs.TryGetInt(new JValue(int.MaxValue), "max", out int valMax, out string errMax);
            Assert.True(okMax);
            Assert.Equal(int.MaxValue, valMax);
            Assert.Null(errMax);

            // Min value
            bool okMin = ToolArgs.TryGetInt(new JValue(int.MinValue), "min", out int valMin, out string errMin);
            Assert.True(okMin);
            Assert.Equal(int.MinValue, valMin);
            Assert.Null(errMin);

            // From JObject
            var obj = JObject.Parse("{\"score\": 12345, \"zero\": 0, \"neg\": -99}");
            Assert.True(ToolArgs.TryGetInt(obj, "score", out int score, out string scoreErr));
            Assert.Equal(12345, score);
            Assert.Null(scoreErr);

            Assert.True(ToolArgs.TryGetInt(obj, "zero", out int zero, out string zeroErr));
            Assert.Equal(0, zero);
            Assert.Null(zeroErr);

            Assert.True(ToolArgs.TryGetInt(obj, "neg", out int neg, out string negErr));
            Assert.Equal(-99, neg);
            Assert.Null(negErr);
        }

        #endregion

        #region 2. Unit tests: ToolArgs.TryGetRequiredRectCoordinates

        [Fact]
        public void TryGetRequiredRectCoordinates_NestedRect_ReturnsExactValuesWithoutNormalization()
        {
            // x1 > x2 and z1 > z2: preserves raw inverted coordinates without min/max sorting
            var obj = JObject.Parse("{\"rect\": {\"x1\": 120, \"z1\": 150, \"x2\": 100, \"z2\": 80}}");
            bool ok = ToolArgs.TryGetRequiredRectCoordinates(obj, out int x1, out int z1, out int x2, out int z2, out string err);

            Assert.True(ok, err);
            Assert.Null(err);
            Assert.Equal(120, x1);
            Assert.Equal(150, z1);
            Assert.Equal(100, x2);
            Assert.Equal(80, z2);
        }

        [Fact]
        public void TryGetRequiredRectCoordinates_FlatCoordinates_ReturnsTrueWithExactValues()
        {
            var obj = JObject.Parse("{\"x1\": 10, \"z1\": 20, \"x2\": 30, \"z2\": 40}");
            bool ok = ToolArgs.TryGetRequiredRectCoordinates(obj, out int x1, out int z1, out int x2, out int z2, out string err);

            Assert.True(ok, err);
            Assert.Null(err);
            Assert.Equal(10, x1);
            Assert.Equal(20, z1);
            Assert.Equal(30, x2);
            Assert.Equal(40, z2);
        }

        [Fact]
        public void TryGetRequiredRectCoordinates_DefectiveCase_NullCoordinate_ReturnsFalseAndRequiresCoordinatesError()
        {
            // Production bug pattern where LLM sent null in one coordinate
            var obj = JObject.Parse("{\"rect\":{\"x1\":null,\"z1\":120,\"x2\":124,\"z2\":124}}");
            bool ok = ToolArgs.TryGetRequiredRectCoordinates(obj, out int x1, out int z1, out int x2, out int z2, out string err);

            Assert.False(ok);
            Assert.Equal(ToolArgs.RectRequiresCoordinatesError, err);
            Assert.Equal(0, x1);
            Assert.Equal(0, z1);
            Assert.Equal(0, x2);
            Assert.Equal(0, z2);
        }

        [Fact]
        public void TryGetRequiredRectCoordinates_MissingCoordinate_ReturnsFalseAndRequiresCoordinatesError()
        {
            // Missing x2
            var obj = JObject.Parse("{\"rect\":{\"x1\":10,\"z1\":20,\"z2\":40}}");
            bool ok = ToolArgs.TryGetRequiredRectCoordinates(obj, out int x1, out int z1, out int x2, out int z2, out string err);

            Assert.False(ok);
            Assert.Equal(ToolArgs.RectRequiresCoordinatesError, err);
            Assert.Equal(0, x1);
            Assert.Equal(0, z1);
            Assert.Equal(0, x2);
            Assert.Equal(0, z2);
        }

        [Fact]
        public void TryGetRequiredRectCoordinates_StringCoordinate_ReturnsFalseAndCoordinatesMustBeIntegersError()
        {
            var obj = JObject.Parse("{\"rect\":{\"x1\":\"120\",\"z1\":120,\"x2\":124,\"z2\":124}}");
            bool ok = ToolArgs.TryGetRequiredRectCoordinates(obj, out int x1, out int z1, out int x2, out int z2, out string err);

            Assert.False(ok);
            Assert.Equal(ToolArgs.RectCoordinatesMustBeIntegersError, err);
            Assert.Equal(0, x1);
            Assert.Equal(0, z1);
            Assert.Equal(0, x2);
            Assert.Equal(0, z2);
        }

        [Fact]
        public void TryGetRequiredRectCoordinates_WhenRectIsNotObject_ReturnsFalseAndMustBeObjectError()
        {
            // String rect
            var objStr = JObject.Parse("{\"rect\": \"wall\"}");
            bool okStr = ToolArgs.TryGetRequiredRectCoordinates(objStr, out int x1Str, out int z1Str, out int x2Str, out int z2Str, out string errStr);
            Assert.False(okStr);
            Assert.Equal(ToolArgs.RectMustBeObjectError, errStr);
            Assert.Equal(0, x1Str);
            Assert.Equal(0, z1Str);
            Assert.Equal(0, x2Str);
            Assert.Equal(0, z2Str);

            // JArray rect
            var objArr = JObject.Parse("{\"rect\": [10, 20, 30, 40]}");
            bool okArr = ToolArgs.TryGetRequiredRectCoordinates(objArr, out int x1Arr, out int z1Arr, out int x2Arr, out int z2Arr, out string errArr);
            Assert.False(okArr);
            Assert.Equal(ToolArgs.RectMustBeObjectError, errArr);
            Assert.Equal(0, x1Arr);
            Assert.Equal(0, z1Arr);
            Assert.Equal(0, x2Arr);
            Assert.Equal(0, z2Arr);
        }

        [Fact]
        public void TryGetRequiredRectCoordinates_WhenArgsIsNull_ReturnsFalseAndRequiresCoordinatesError()
        {
            bool ok = ToolArgs.TryGetRequiredRectCoordinates(null, out int x1, out int z1, out int x2, out int z2, out string err);
            Assert.False(ok);
            Assert.Equal(ToolArgs.RectRequiresCoordinatesError, err);
            Assert.Equal(0, x1);
            Assert.Equal(0, z1);
            Assert.Equal(0, x2);
            Assert.Equal(0, z2);
        }

        [Fact]
        public void TryGetRequiredRectCoordinates_AliasesMinMax_NotAccepted_ReturnsFalse()
        {
            // Flat min_x/min_z/max_x/max_z without x1/z1/x2/z2 must be rejected
            var flatAliases = JObject.Parse("{\"min_x\": 1, \"min_z\": 2, \"max_x\": 3, \"max_z\": 4}");
            bool okFlat = ToolArgs.TryGetRequiredRectCoordinates(flatAliases, out int fx1, out int fz1, out int fx2, out int fz2, out string errFlat);
            Assert.False(okFlat);
            Assert.Equal(ToolArgs.RectRequiresCoordinatesError, errFlat);
            Assert.Equal(0, fx1);
            Assert.Equal(0, fz1);
            Assert.Equal(0, fx2);
            Assert.Equal(0, fz2);

            // Nested rect with min_x/min_z/max_x/max_z without x1/z1/x2/z2 must also be rejected
            var nestedAliases = JObject.Parse("{\"rect\": {\"min_x\": 1, \"min_z\": 2, \"max_x\": 3, \"max_z\": 4}}");
            bool okNested = ToolArgs.TryGetRequiredRectCoordinates(nestedAliases, out int nx1, out int nz1, out int nx2, out int nz2, out string errNested);
            Assert.False(okNested);
            Assert.Equal(ToolArgs.RectRequiresCoordinatesError, errNested);
            Assert.Equal(0, nx1);
            Assert.Equal(0, nz1);
            Assert.Equal(0, nx2);
            Assert.Equal(0, nz2);
        }

        #endregion

        #region 3. Source-gate ratchet against IntOr(..., 0) on required keys

        [Fact]
        public void SourceGate_NoRequiredIntWithZeroFallbackInTools()
        {
            var offenders = new List<string>();
            var allOccurrences = FindAllIntOrViolations();

            foreach (var kvp in allOccurrences)
            {
                string allowKey = kvp.Key;
                if (!IntOrZeroAllowList.Contains(allowKey))
                {
                    foreach (var violation in kvp.Value)
                    {
                        offenders.Add(violation);
                    }
                }
            }

            Assert.True(
                offenders.Count == 0,
                "Found forbidden ToolArgs.IntOr(..., 0) calls with required keys in Source/Tools. " +
                "Required coordinates and entity IDs must be parsed with ToolArgs.TryGetInt or ToolArgs.TryGetRequiredRectCoordinates. " +
                "Offenders:\n" + string.Join("\n", offenders)
            );
        }

        [Fact]
        public void SourceGate_AllowList_EveryEntryMustExistInCode()
        {
            // Ratchet: every allow-list entry must actually match an existing occurrence in Source/Tools.
            // As violations are eliminated, allow-list entries must be removed, preventing the allow-list from growing.
            var allOccurrences = FindAllIntOrViolations();
            foreach (var allowed in IntOrZeroAllowList)
            {
                Assert.True(
                    allOccurrences.ContainsKey(allowed),
                    $"Allow-list entry '{allowed}' was not found in any tool file in Source/Tools and must be removed to shrink the allow-list."
                );
            }
        }

        private static Dictionary<string, List<string>> FindAllIntOrViolations()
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

                    // Must contain IntOr( and fallback literal 0 in form ', 0)'
                    if (!codeOnly.Contains("IntOr(") || !Regex.IsMatch(codeOnly, @",\s*0\s*\)"))
                    {
                        continue;
                    }

                    // Check for quoted literal of forbidden keys (e.g. "z" strictly quoted so it doesn't match "z1")
                    foreach (var key in ForbiddenRequiredKeys)
                    {
                        string quotedKey = "\"" + key + "\"";
                        if (codeOnly.Contains(quotedKey))
                        {
                            string allowKey = $"{fileName}:{quotedKey}";
                            string detail = $"{file}:{i + 1}: {line} (contains forbidden required key {quotedKey} with fallback 0)";

                            if (!results.TryGetValue(allowKey, out var list))
                            {
                                list = new List<string>();
                                results[allowKey] = list;
                            }
                            list.Add(detail);
                        }
                    }
                }
            }

            return results;
        }

        #endregion

        #region 4. Source-gate on production call sites

        [Theory]
        [InlineData("ManageProjectTool.cs")]
        public void SourceGate_ProjectTools_CallTryGetIntForProjectIdWithoutIntOr(string fileName)
        {
            string path = Path.Combine(ToolsDir, fileName);
            Assert.True(File.Exists(path), $"Tool file must exist: {path}");
            string text = File.ReadAllText(path);

            Assert.Contains("TryGetInt(args, \"project_id\"", text);
            Assert.DoesNotContain("IntOr(", text);
        }

        [Fact]
        public void SourceGate_BuildRoomTool_CallsTryGetValidatedRectBeforeAddProject()
        {
            string path = Path.Combine(ToolsDir, "BuildRoomTool.cs");
            Assert.True(File.Exists(path), $"Tool file must exist: {path}");
            string text = File.ReadAllText(path);

            Assert.Contains("TryGetValidatedRect", text);

            int validatorIdx = text.IndexOf("TryGetValidatedRect", StringComparison.Ordinal);
            int addIdx = text.IndexOf("ConstructionProjectsComponent.Add(", StringComparison.Ordinal);

            Assert.True(validatorIdx >= 0, "TryGetValidatedRect call not found in BuildRoomTool.cs");
            Assert.True(addIdx >= 0, "ConstructionProjectsComponent.Add( call not found in BuildRoomTool.cs");
            Assert.True(validatorIdx < addIdx, "TryGetValidatedRect must be called BEFORE ConstructionProjectsComponent.Add to prevent project creation on invalid bounds");

            Assert.DoesNotContain("IntOr(", text);
        }

        #endregion

        #region 5. Constant pinning

        [Fact]
        public void Constants_RectErrorMessages_PinCanonicalStrings()
        {
            Assert.Equal("rect must be an object with integer x1, z1, x2, z2", ToolArgs.RectMustBeObjectError);
            Assert.Equal("rect requires integer x1, z1, x2, z2", ToolArgs.RectRequiresCoordinatesError);
            Assert.Equal("rect coordinates must be integers", ToolArgs.RectCoordinatesMustBeIntegersError);
        }

        #endregion
    }
}
