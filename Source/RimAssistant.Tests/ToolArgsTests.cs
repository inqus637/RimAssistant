using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class ToolArgsTests
    {
        [Fact]
        public void GetInt_MissingOrNull_ReturnsFallback()
        {
            var args = new JObject
            {
                ["other"] = 123,
                ["null_prop"] = null
            };

            // Missing property
            Assert.Equal(10, ToolArgs.GetInt(args, "radius", 10, 1, 100));

            // Null property
            Assert.Equal(10, ToolArgs.GetInt(args, "null_prop", 10, 1, 100));

            // Null JObject
            Assert.Equal(10, ToolArgs.GetInt(null, "radius", 10, 1, 100));

            // Null or empty key
            Assert.Equal(10, ToolArgs.GetInt(args, null, 10, 1, 100));
            Assert.Equal(10, ToolArgs.GetInt(args, "", 10, 1, 100));

            // Non-integer string value
            var argsBadType = new JObject { ["radius"] = "not_a_number" };
            Assert.Equal(10, ToolArgs.GetInt(argsBadType, "radius", 10, 1, 100));
        }

        [Fact]
        public void GetInt_Clamping_ClampsBelowMinAndAboveMax()
        {
            var argsBelow = new JObject { ["radius"] = -10 };
            Assert.Equal(1, ToolArgs.GetInt(argsBelow, "radius", 10, 1, 100));

            var argsZero = new JObject { ["radius"] = 0 };
            Assert.Equal(1, ToolArgs.GetInt(argsZero, "radius", 10, 1, 100));

            var argsAbove = new JObject { ["radius"] = 250 };
            Assert.Equal(100, ToolArgs.GetInt(argsAbove, "radius", 10, 1, 100));

            var argsValid = new JObject { ["radius"] = 25 };
            Assert.Equal(25, ToolArgs.GetInt(argsValid, "radius", 10, 1, 100));
        }

        [Fact]
        public void GetInt_FallbackClampedIfOutsideRange()
        {
            // If fallback itself is outside [min, max], it gets clamped to valid bounds
            var args = new JObject();
            Assert.Equal(1, ToolArgs.GetInt(args, "radius", -50, 1, 100));
            Assert.Equal(100, ToolArgs.GetInt(args, "radius", 500, 1, 100));
        }

        [Fact]
        public void TryGetRect_Complete_ReturnsTrueWithValues()
        {
            // Complete with nested "rect" object
            var nestedArgs = JObject.Parse(@"{
                ""rect"": {
                    ""min_x"": 10,
                    ""min_z"": 20,
                    ""max_x"": 30,
                    ""max_z"": 40
                }
            }");

            bool nestedOk = ToolArgs.TryGetRect(nestedArgs, out int minX, out int minZ, out int maxX, out int maxZ);
            Assert.True(nestedOk);
            Assert.Equal(10, minX);
            Assert.Equal(20, minZ);
            Assert.Equal(30, maxX);
            Assert.Equal(40, maxZ);

            // Complete with flat properties on root args
            var flatArgs = JObject.Parse(@"{
                ""min_x"": 5,
                ""min_z"": 15,
                ""max_x"": 25,
                ""max_z"": 35
            }");

            bool flatOk = ToolArgs.TryGetRect(flatArgs, out minX, out minZ, out maxX, out maxZ);
            Assert.True(flatOk);
            Assert.Equal(5, minX);
            Assert.Equal(15, minZ);
            Assert.Equal(25, maxX);
            Assert.Equal(35, maxZ);
        }

        [Fact]
        public void TryGetRect_PartialOrMissing_ReturnsFalseAndZeroOutputs()
        {
            // Null args
            Assert.False(ToolArgs.TryGetRect(null, out int x1, out int z1, out int x2, out int z2));
            Assert.Equal(0, x1);
            Assert.Equal(0, z1);
            Assert.Equal(0, x2);
            Assert.Equal(0, z2);

            // Missing max_z in nested rect
            var partialNested = JObject.Parse(@"{
                ""rect"": {
                    ""min_x"": 10,
                    ""min_z"": 20,
                    ""max_x"": 30
                }
            }");
            Assert.False(ToolArgs.TryGetRect(partialNested, out x1, out z1, out x2, out z2));

            // Missing min_x in flat
            var partialFlat = JObject.Parse(@"{
                ""min_z"": 20,
                ""max_x"": 30,
                ""max_z"": 40
            }");
            Assert.False(ToolArgs.TryGetRect(partialFlat, out x1, out z1, out x2, out z2));

            // Non-integer values
            var badTypes = JObject.Parse(@"{
                ""rect"": {
                    ""min_x"": ""not_int"",
                    ""min_z"": 20,
                    ""max_x"": 30,
                    ""max_z"": 40
                }
            }");
            Assert.False(ToolArgs.TryGetRect(badTypes, out x1, out z1, out x2, out z2));

            // Empty object
            Assert.False(ToolArgs.TryGetRect(new JObject(), out x1, out z1, out x2, out z2));

            // Rect is not an object (e.g. primitive or array)
            var invalidRectType = JObject.Parse(@"{ ""rect"": ""invalid_string"" }");
            Assert.False(ToolArgs.TryGetRect(invalidRectType, out x1, out z1, out x2, out z2));
        }

        [Fact]
        public void RejectExtra_NullOrEmptyArgs_ReturnsNull()
        {
            Assert.Null(ToolArgs.RejectExtra(null, "foo", "bar"));
            Assert.Null(ToolArgs.RejectExtra(new JObject(), "foo", "bar"));
            Assert.Null(ToolArgs.RejectExtra(new JObject()));
            Assert.Null(ToolArgs.RejectExtra(null));
        }

        [Fact]
        public void RejectExtra_AllPropertiesAllowed_ReturnsNull()
        {
            var args = new JObject
            {
                ["point_a"] = new JObject { ["x"] = 1, ["z"] = 2 },
                ["point_b"] = new JObject { ["x"] = 5, ["z"] = 6 },
                ["priority"] = 1
            };

            Assert.Null(ToolArgs.RejectExtra(args, "point_a", "point_b", "priority"));
            Assert.Null(ToolArgs.RejectExtra(args, "point_a", "point_b", "priority", "other"));
        }

        [Fact]
        public void RejectExtra_UnexpectedProperties_ReturnsFormattedError()
        {
            var args = new JObject
            {
                ["point_a"] = new JObject(),
                ["extra1"] = 10,
                ["extra2"] = "test"
            };

            string err = ToolArgs.RejectExtra(args, "point_a", "point_b");
            Assert.Equal("unexpected argument(s): extra1, extra2; allowed: point_a, point_b", err);
        }

        [Fact]
        public void RejectExtra_CaseSensitiveComparison()
        {
            var args = new JObject
            {
                ["Point_A"] = 10
            };

            string err = ToolArgs.RejectExtra(args, "point_a");
            Assert.Equal("unexpected argument(s): Point_A; allowed: point_a", err);
        }

        [Fact]
        public void RejectExtra_NullAllowed_RejectsAllProperties()
        {
            var args = new JObject
            {
                ["foo"] = 1
            };

            string err = ToolArgs.RejectExtra(args, null);
            Assert.Equal("unexpected argument(s): foo; allowed: ", err);
        }

        [Fact]
        public void GetBool_MissingOrNullArgs_ReturnsFallback()
        {
            Assert.True(ToolArgs.GetBool(null, "dry_run", true));
            Assert.False(ToolArgs.GetBool(null, "dry_run", false));
            Assert.True(ToolArgs.GetBool(new JObject(), "dry_run", true));
            Assert.True(ToolArgs.GetBool(new JObject { ["other"] = 1 }, "dry_run", true));
        }

        [Fact]
        public void GetBool_BooleanValue_ReturnsValue()
        {
            var args = new JObject { ["dry_run"] = true };
            Assert.True(ToolArgs.GetBool(args, "dry_run", false));

            args["dry_run"] = false;
            Assert.False(ToolArgs.GetBool(args, "dry_run", true));
        }

        [Fact]
        public void GetBool_NonBooleanValue_ReturnsFallback_NeverThrows()
        {
            // string / number / null must fail closed to the fallback, not throw
            // (raw Value<bool>() on a string used to surface as a tool exception).
            Assert.True(ToolArgs.GetBool(new JObject { ["dry_run"] = "yes" }, "dry_run", true));
            Assert.False(ToolArgs.GetBool(new JObject { ["dry_run"] = "yes" }, "dry_run", false));
            Assert.True(ToolArgs.GetBool(new JObject { ["dry_run"] = 1 }, "dry_run", true));
            Assert.True(ToolArgs.GetBool(new JObject { ["dry_run"] = null }, "dry_run", true));
        }

        [Fact]
        public void TryGetString_MissingOrNull_ReturnsNullWithoutError()
        {
            var args = new JObject { ["other"] = 123, ["null_prop"] = null };

            // Missing token from object
            Assert.True(ToolArgs.TryGetString(args["missing"], "near", out string val1, out string err1));
            Assert.Null(val1);
            Assert.Null(err1);

            // Directly null JToken reference
            Assert.True(ToolArgs.TryGetString(null, "near", out string val2, out string err2));
            Assert.Null(val2);
            Assert.Null(err2);

            // JTokenType.Null
            Assert.True(ToolArgs.TryGetString(args["null_prop"], "near", out string val3, out string err3));
            Assert.Null(val3);
            Assert.Null(err3);
        }

        [Fact]
        public void TryGetString_NonStringToken_ReturnsFalseWithError()
        {
            // Object: repro from defect F4 {"near":{"x":1}}
            var objArgs = JObject.Parse(@"{""near"":{""x"":1}}");
            Assert.False(ToolArgs.TryGetString(objArgs["near"], "near", out string valObj, out string errObj));
            Assert.Null(valObj);
            Assert.Equal("near must be a string", errObj);

            // Array
            var arrArgs = JObject.Parse(@"{""near"":[1,2]}");
            Assert.False(ToolArgs.TryGetString(arrArgs["near"], "near", out string valArr, out string errArr));
            Assert.Null(valArr);
            Assert.Equal("near must be a string", errArr);

            // Integer
            var intArgs = JObject.Parse(@"{""near"":42}");
            Assert.False(ToolArgs.TryGetString(intArgs["near"], "near", out string valInt, out string errInt));
            Assert.Null(valInt);
            Assert.Equal("near must be a string", errInt);

            // Float
            var floatArgs = JObject.Parse(@"{""near"":3.14}");
            Assert.False(ToolArgs.TryGetString(floatArgs["near"], "near", out string valFloat, out string errFloat));
            Assert.Null(valFloat);
            Assert.Equal("near must be a string", errFloat);

            // Boolean
            var boolArgs = JObject.Parse(@"{""near"":true}");
            Assert.False(ToolArgs.TryGetString(boolArgs["near"], "near", out string valBool, out string errBool));
            Assert.Null(valBool);
            Assert.Equal("near must be a string", errBool);
        }

        [Fact]
        public void TryGetString_EmptyOrWhitespace_ReturnsNullWithoutError()
        {
            var emptyArgs = JObject.Parse(@"{""wall_material"":""""}");
            Assert.True(ToolArgs.TryGetString(emptyArgs["wall_material"], "wall_material", out string valEmpty, out string errEmpty));
            Assert.Null(valEmpty);
            Assert.Null(errEmpty);

            var wsArgs = JObject.Parse(@"{""wall_material"":""   ""}");
            Assert.True(ToolArgs.TryGetString(wsArgs["wall_material"], "wall_material", out string valWs, out string errWs));
            Assert.Null(valWs);
            Assert.Null(errWs);
        }

        [Fact]
        public void TryGetString_ValidString_ReturnsValueAsIs()
        {
            var args = JObject.Parse(@"{""wall_material"":""WoodLog""}");
            Assert.True(ToolArgs.TryGetString(args["wall_material"], "wall_material", out string val, out string err));
            Assert.Equal("WoodLog", val);
            Assert.Null(err);
        }

        [Fact]
        public void TryGetChoice_ExactMatch_ReturnsCanonicalValue()
        {
            var args = JObject.Parse(@"{""near"":""stockpile""}");
            Assert.True(ToolArgs.TryGetChoice(args["near"], "near", ToolArgs.NearAnchorChoices, required: true, out string val, out string err));
            Assert.Equal("stockpile", val);
            Assert.Null(err);
        }

        [Fact]
        public void TryGetChoice_WrongCase_ReturnsError()
        {
            var args = JObject.Parse(@"{""near"":""STOCKPILE""}");
            Assert.False(ToolArgs.TryGetChoice(args["near"], "near", ToolArgs.NearAnchorChoices, required: true, out string val, out string err));
            Assert.Null(val);
            Assert.Equal("invalid near 'STOCKPILE': must be one of colony_center, farm, stockpile", err);
        }

        [Fact]
        public void TryGetChoice_InvalidValue_ReturnsExactChoiceInvalidError()
        {
            var args = JObject.Parse(@"{""near"":""village""}");
            Assert.False(ToolArgs.TryGetChoice(args["near"], "near", ToolArgs.NearAnchorChoices, required: true, out string val, out string err));
            Assert.Null(val);
            Assert.Equal("invalid near 'village': must be one of colony_center, farm, stockpile", err);
        }

        [Fact]
        public void TryGetChoice_RequiredTrueAndMissing_ReturnsExactChoiceRequiredError()
        {
            // Null token
            Assert.False(ToolArgs.TryGetChoice(null, "near", ToolArgs.NearAnchorChoices, required: true, out string val1, out string err1));
            Assert.Null(val1);
            Assert.Equal("near is required: must be one of colony_center, farm, stockpile", err1);

            // Empty string token
            var emptyArgs = JObject.Parse(@"{""near"":""""}");
            Assert.False(ToolArgs.TryGetChoice(emptyArgs["near"], "near", ToolArgs.NearAnchorChoices, required: true, out string val2, out string err2));
            Assert.Null(val2);
            Assert.Equal("near is required: must be one of colony_center, farm, stockpile", err2);

            // Whitespace string token
            var wsArgs = JObject.Parse(@"{""near"":""   ""}");
            Assert.False(ToolArgs.TryGetChoice(wsArgs["near"], "near", ToolArgs.NearAnchorChoices, required: true, out string val3, out string err3));
            Assert.Null(val3);
            Assert.Equal("near is required: must be one of colony_center, farm, stockpile", err3);
        }

        [Fact]
        public void TryGetChoice_RequiredFalseAndMissing_ReturnsNullWithoutError()
        {
            // Missing token
            Assert.True(ToolArgs.TryGetChoice(null, "purpose", ToolArgs.SitePurposeChoices, required: false, out string val1, out string err1));
            Assert.Null(val1);
            Assert.Null(err1);

            // Empty string
            var emptyArgs = JObject.Parse(@"{""purpose"":""""}");
            Assert.True(ToolArgs.TryGetChoice(emptyArgs["purpose"], "purpose", ToolArgs.SitePurposeChoices, required: false, out string val2, out string err2));
            Assert.Null(val2);
            Assert.Null(err2);

            // Whitespace
            var wsArgs = JObject.Parse(@"{""purpose"":""   ""}");
            Assert.True(ToolArgs.TryGetChoice(wsArgs["purpose"], "purpose", ToolArgs.SitePurposeChoices, required: false, out string val3, out string err3));
            Assert.Null(val3);
            Assert.Null(err3);
        }

        [Fact]
        public void TryGetChoice_NullOrEmptyAllowed_ReturnsTextMustBeStringError()
        {
            var args = JObject.Parse(@"{""test"":""value""}");

            // null allowed
            Assert.False(ToolArgs.TryGetChoice(args["test"], "test", null, false, out string val1, out string err1));
            Assert.Null(val1);
            Assert.Equal("test must be a string", err1);

            // empty allowed
            Assert.False(ToolArgs.TryGetChoice(args["test"], "test", new string[0], false, out string val2, out string err2));
            Assert.Null(val2);
            Assert.Equal("test must be a string", err2);
        }

        [Fact]
        public void SourceGate_ConstructionTools_HaveNoForbiddenCasts()
        {
            string repoDir = FindRepoDir();
            string buildPath = Path.Combine(repoDir, "Source", "Tools", "BuildRoomTool.cs");
            string findPath = Path.Combine(repoDir, "Source", "Tools", "FindBuildLocationTool.cs");

            string buildSource = File.ReadAllText(buildPath);
            string findSource = File.ReadAllText(findPath);

            string[] forbiddenPatterns = new[]
            {
                "(string)args",
                "(string)bObj[\"floor\"]",
                "(string)item",
                "(string)dObj[\"wall\"]",
                "(string)wObj",
                "(string)fObj"
            };

            foreach (var pat in forbiddenPatterns)
            {
                Assert.DoesNotContain(pat, buildSource, StringComparison.Ordinal);
                Assert.DoesNotContain(pat, findSource, StringComparison.Ordinal);
            }
        }

        [Fact]
        public void SourceGate_ConstructionTools_CallTryGetChoiceAndTryGetString()
        {
            string repoDir = FindRepoDir();
            string buildSource = File.ReadAllText(Path.Combine(repoDir, "Source", "Tools", "BuildRoomTool.cs"));
            string findSource = File.ReadAllText(Path.Combine(repoDir, "Source", "Tools", "FindBuildLocationTool.cs"));

            Assert.Contains("ToolArgs.TryGetChoice(", buildSource, StringComparison.Ordinal);
            Assert.Contains("ToolArgs.TryGetString(", buildSource, StringComparison.Ordinal);

            Assert.Contains("ToolArgs.TryGetChoice(", findSource, StringComparison.Ordinal);
            Assert.Contains("ToolArgs.TryGetInt(", findSource, StringComparison.Ordinal);
        }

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
    }
}
