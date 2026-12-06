using System;
using System.IO;
using Newtonsoft.Json.Linq;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Verifies ToolArgs.IntOr helper behaviour with nulls, missing keys, garbage types, soft string conversions,
    /// and ensures no unmanaged '?.Value&lt;int&gt;()' patterns remain in Source/Tools.
    /// </summary>
    public class AuditToolArgsIntOrGateTests
    {
        private static readonly string RepoDir = FindRepoDir();
        private static readonly string ToolsDir = Path.Combine(RepoDir, "Source", "Tools");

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

        [Fact]
        public void IntOr_WhenTokenIsNull_ReturnsFallback()
        {
            Assert.Equal(42, ToolArgs.IntOr(null, 42));
            Assert.Equal(0, ToolArgs.IntOr(null, 0));
            Assert.Equal(-1, ToolArgs.IntOr(null, -1));
        }

        [Fact]
        public void IntOr_WhenTokenIsJsonNull_ReturnsFallback()
        {
            var obj = JObject.Parse("{\"project_id\": null}");
            JToken token = obj["project_id"];
            Assert.NotNull(token);
            Assert.Equal(JTokenType.Null, token.Type);

            Assert.Equal(0, ToolArgs.IntOr(token, 0));
            Assert.Equal(99, ToolArgs.IntOr(token, 99));
        }

        [Fact]
        public void IntOr_WhenKeyIsAbsent_ReturnsFallback()
        {
            var obj = JObject.Parse("{\"present\": 1}");
            JToken token = obj["absent"];
            Assert.Null(token);

            Assert.Equal(7, ToolArgs.IntOr(token, 7));
        }

        [Fact]
        public void IntOr_WhenGarbageType_ReturnsFallback()
        {
            var arr = new JArray(1, 2, 3);
            var jobj = new JObject { ["nested"] = 5 };
            var undefined = JValue.CreateUndefined();

            Assert.Equal(10, ToolArgs.IntOr(arr, 10));
            Assert.Equal(20, ToolArgs.IntOr(jobj, 20));
            Assert.Equal(40, ToolArgs.IntOr(undefined, 40));

            // like GetInt: Newtonsoft converts true -> 1
            Assert.Equal(1, ToolArgs.IntOr(new JValue(true), 0));
        }

        [Fact]
        public void IntOr_WhenValidInt_ReturnsParsedValue()
        {
            Assert.Equal(123, ToolArgs.IntOr(new JValue(123), 0));
            Assert.Equal(0, ToolArgs.IntOr(new JValue(0), 10));
            Assert.Equal(-50, ToolArgs.IntOr(new JValue(-50), 10));

            var parsed = JObject.Parse("{\"val\": -42}")["val"];
            Assert.Equal(-42, ToolArgs.IntOr(parsed, 100));
        }

        [Fact]
        public void IntOr_WhenStringInteger_PreservesSoftConversion()
        {
            var strToken = new JValue("12");
            Assert.Equal(12, ToolArgs.IntOr(strToken, 0));

            var parsed = JObject.Parse("{\"count\": \"99\"}")["count"];
            Assert.Equal(99, ToolArgs.IntOr(parsed, 1));

            var badStr = new JValue("not_a_number");
            Assert.Equal(5, ToolArgs.IntOr(badStr, 5));
        }

        [Fact]
        public void SourceGate_NoDangerousValueIntPatternsInTools()
        {
            string forbiddenPattern = "?" + ".Value<" + "int>()";
            var csFiles = Directory.GetFiles(ToolsDir, "*.cs", SearchOption.AllDirectories);
            Assert.NotEmpty(csFiles);

            foreach (var file in csFiles)
            {
                string text = File.ReadAllText(file);
                Assert.False(
                    text.Contains(forbiddenPattern),
                    $"File {file} contains forbidden pattern '{forbiddenPattern}'. Use ToolArgs.IntOr instead."
                );
            }
        }
    }
}
