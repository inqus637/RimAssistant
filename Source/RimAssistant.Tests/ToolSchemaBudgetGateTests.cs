using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Agent;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Anti-degradation gate for the serialized size of the tool schemas that ride in every
    /// chat-completion request, and for the parameter descriptions that drive it.
    ///
    /// The schemas are rebuilt from the real Sources (Source/Tools/**) exactly as
    /// ToolRegistry.GetOpenAiTools() shapes them ({type:function, function:{name, description,
    /// parameters}}) and measured the way RequestBuilder does: JToken.ToString(Formatting.None).
    /// Verified against the production probe run on the built dll (2026-11-05): the numbers
    /// below equal the probe output char-for-char (25945 summed / 26009 blob for 63 tools).
    ///
    /// Iteration 34 (assess_build_site):
    /// Before (63/71/73 tools, MaxToolSchemaChars = 26500; MaxCheatsOnToolSchemaChars = 29500;): default sum 26135 / blob 26199, cheats 29072 / blob 29144, full 29724 / blob 29798.
    /// After (64/72/74 tools): default sum 27372 / blob 27437, cheats 30309 / blob 30382, full 30961 / blob 31036.
    ///
    /// Iteration 35 (order_build):
    /// Before (64/72/74 tools, MaxToolSchemaChars = 27400; MaxCheatsOnToolSchemaChars = 30400; MaxFullSurfaceToolSchemaChars = 31000): default sum 27372 / blob 27437, cheats 30309 / blob 30382, full 30961 / blob 31036.
    /// After (65/73/75 tools): default sum 28468 / blob 28534, cheats 31405 / blob 31479, full 32057 / blob 32133.
    ///
    /// Iteration 37 (get_rooms):
    /// Before (65/73/75 tools, MaxToolSchemaChars = 28500; MaxCheatsOnToolSchemaChars = 31500; MaxFullSurfaceToolSchemaChars = 32100): default sum 28468 / blob 28534, cheats 31405 / blob 31479, full 32057 / blob 32133.
    /// After (65/73/75 tools): default sum 29170 / blob 29236, cheats 32107 / blob 32181, full 32759 / blob 32835.
    /// </summary>
    public class ToolSchemaBudgetGateTests
    {
        /// <summary>Hard cap for the default surface (cheats off, knowledge-write off, 60 tools).</summary>
        public const int MaxToolSchemaChars = 28200;

        /// <summary>Hard cap for the EnableCheats=true surface (68 tools).</summary>
        public const int MaxCheatsOnToolSchemaChars = 31100;

        /// <summary>
        /// Hard cap for the widest live surface: EnableCheats=true AND AgentKnowledgeEnabled=true
        /// (70 tools). Measured live 2026-11-06 against the running game: /health tool_schema_chars = 29798, i.e. 298 chars over the cheats-only cap — the widest surface had no ceiling at all.
        /// Iteration 35 numbers (65/73/75 tools: default 28468/28534, cheats 31405/31479, full 32057/32133) were measured 2026-11-08 by MeasureReport() in the unit-test build, not by a live game run.
        /// Iteration 37 numbers (65/73/75 tools) were measured 2026-11-10 by MeasureReport() in the unit-test build, not by a live game run.
        /// </summary>
        public const int MaxFullSurfaceToolSchemaChars = 31800;

        /// <summary>Shortest acceptable parameter description; shorter strings stop being a hint.</summary>
        public const int MinParameterDescriptionChars = 12;

        private const int MeasuredDefaultTools = 60;
        private const int MeasuredCheatsOnTools = 68;
        private const int MeasuredFullSurfaceTools = 70;

        private static readonly string ToolsDir = FindToolsDir();
        private static readonly string CheatsDir = Path.Combine(ToolsDir, "Cheats");

        /// <summary>Hidden from the LLM surface unless the author enables "Agent may write knowledge".</summary>
        private static readonly HashSet<string> KnowledgeWriteTools =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "save_knowledge", "delete_knowledge" };

        private sealed class ToolSchemaSource
        {
            public string File;
            public string Name;
            public string Description;
            public JObject Parameters;
        }

        private static string FindToolsDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, "Source", "Tools");
                if (Directory.Exists(candidate))
                {
                    return candidate;
                }

                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Source/Tools directory not found from " + AppContext.BaseDirectory);
        }

        private static List<ToolSchemaSource> ReadSchemas(string directory)
        {
            var result = new List<ToolSchemaSource>();
            if (!Directory.Exists(directory))
            {
                return result;
            }

            foreach (var file in Directory.GetFiles(directory, "*.cs").OrderBy(f => f, StringComparer.Ordinal))
            {
                string text = File.ReadAllText(file);
                if (!Regex.IsMatch(text, @":\s*ITool\b"))
                {
                    continue;
                }

                var nameMatch = Regex.Match(text, "Name\\s*=>\\s*\"([^\"]+)\"");
                var descMatch = Regex.Match(text, "Description\\s*=>\\s*((?:\"(?:[^\"\\\\]|\\\\.)*\"\\s*\\+?\\s*)+)");
                int schemaAt = text.IndexOf("ParametersSchema", StringComparison.Ordinal);
                if (!nameMatch.Success || schemaAt < 0)
                {
                    continue;
                }

                int braceAt = text.IndexOf('{', schemaAt);
                string block = TakeBalanced(text, braceAt);
                var parser = new SchemaParser(block, Path.GetFileName(file));
                result.Add(new ToolSchemaSource
                {
                    File = Path.GetFileName(file),
                    Name = nameMatch.Groups[1].Value,
                    Description = descMatch.Success ? JoinLiterals(descMatch.Groups[1].Value) : string.Empty,
                    Parameters = parser.ParseObjectValue(),
                });
            }

            return result;
        }

        /// <summary>Decodes the C# escape sequences used inside schema string literals.</summary>
        private static string Unescape(string literal)
        {
            var builder = new System.Text.StringBuilder();
            for (int i = 0; i < literal.Length; i++)
            {
                char c = literal[i];
                if (c != '\\' || i + 1 >= literal.Length)
                {
                    builder.Append(c);
                    continue;
                }

                char escape = literal[++i];
                switch (escape)
                {
                    case 'n': builder.Append('\n'); break;
                    case 'r': builder.Append('\r'); break;
                    case 't': builder.Append('\t'); break;
                    case '0': builder.Append('\0'); break;
                    default: builder.Append(escape); break;
                }
            }

            return builder.ToString();
        }

        private static string JoinLiterals(string concatenated)
        {
            var matches = Regex.Matches(concatenated, "\"((?:[^\"\\\\]|\\\\.)*)\"");
            return string.Concat(matches.Select(m => Unescape(m.Groups[1].Value)));
        }

        /// <summary>Returns text[start..] up to the '}' that closes the bracket at start.</summary>
        private static string TakeBalanced(string text, int start)
        {
            int depth = 0;
            bool inString = false;
            for (int i = start; i < text.Length; i++)
            {
                char c = text[i];
                if (inString)
                {
                    if (c == '\\')
                    {
                        i++;
                    }
                    else if (c == '"')
                    {
                        inString = false;
                    }

                    continue;
                }

                if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
                {
                    while (i < text.Length && text[i] != '\n')
                    {
                        i++;
                    }

                    continue;
                }

                if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
                {
                    int close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    i = close < 0 ? text.Length : close + 1;
                    continue;
                }

                if (c == '"')
                {
                    inString = true;
                }
                else if (c == '{')
                {
                    depth++;
                }
                else if (c == '}')
                {
                    depth--;
                    if (depth == 0)
                    {
                        return text.Substring(start, i - start + 1);
                    }
                }
            }

            throw new InvalidDataException("unbalanced schema block");
        }

        private static List<ToolSchemaSource> AllTools() => ReadSchemas(ToolsDir).Concat(ReadSchemas(CheatsDir)).ToList();

        private static List<ToolSchemaSource> DefaultSurface()
        {
            return ReadSchemas(ToolsDir).Where(t => !KnowledgeWriteTools.Contains(t.Name)).ToList();
        }

        private static List<ToolSchemaSource> CheatsOnSurface()
        {
            return AllTools().Where(t => !KnowledgeWriteTools.Contains(t.Name)).ToList();
        }

        /// <summary>Widest surface the loop can ever send: cheats on + knowledge-write on.</summary>
        private static List<ToolSchemaSource> FullSurface()
        {
            return AllTools();
        }

        private static JObject Wrap(ToolSchemaSource tool)
        {
            return new JObject
            {
                ["type"] = "function",
                ["function"] = new JObject
                {
                    ["name"] = tool.Name,
                    ["description"] = tool.Description,
                    ["parameters"] = tool.Parameters,
                },
            };
        }

        private static int SumSerialized(List<ToolSchemaSource> tools)
        {
            return tools.Sum(t => Wrap(t).ToString(Formatting.None).Length);
        }

        private static int SerializedBlob(List<ToolSchemaSource> tools)
        {
            var array = new JArray(tools.Select(t => Wrap(t)));
            return array.ToString(Formatting.None).Length;
        }

        private static string Fattest(List<ToolSchemaSource> tools, int take)
        {
            var rows = tools
                .Select(t => new { t.Name, Chars = Wrap(t).ToString(Formatting.None).Length })
                .OrderByDescending(r => r.Chars)
                .Take(take)
                .Select(r => $"{r.Name}={r.Chars}");
            return string.Join(", ", rows);
        }

        private static string MeasureReport()
        {
            var def = DefaultSurface();
            var cheats = CheatsOnSurface();
            var full = FullSurface();
            return $"measured: default surface {def.Count} tools -> {SumSerialized(def)} chars "
                 + $"(blob {SerializedBlob(def)}), cheats on {cheats.Count} tools -> {SumSerialized(cheats)} chars "
                 + $"(blob {SerializedBlob(cheats)}), cheats+knowledge {full.Count} tools -> "
                 + $"{SumSerialized(full)} chars (blob {SerializedBlob(full)}); fattest: {Fattest(def, 6)}";
        }

        private readonly Xunit.Abstractions.ITestOutputHelper _output;

        public ToolSchemaBudgetGateTests(Xunit.Abstractions.ITestOutputHelper output = null)
        {
            _output = output;
        }

        [Fact]
        public void Serializovannye_Schemy_Umishchayutsya_v_Budzhet()
        {
            _output?.WriteLine(MeasureReport());
            Console.WriteLine(MeasureReport());
            var def = DefaultSurface();
            var cheats = CheatsOnSurface();

            Assert.Equal(MeasuredDefaultTools, def.Count);
            Assert.Equal(MeasuredCheatsOnTools, cheats.Count);

            int defChars = SumSerialized(def);
            int cheatsChars = SumSerialized(cheats);

            Assert.True(defChars <= MaxToolSchemaChars,
                $"default tool schemas grew to {defChars} chars, cap {MaxToolSchemaChars}. {MeasureReport()}");
            Assert.True(cheatsChars <= MaxCheatsOnToolSchemaChars,
                $"cheats-on tool schemas grew to {cheatsChars} chars, cap {MaxCheatsOnToolSchemaChars}. {MeasureReport()}");
        }

        [Fact]
        public void Polnaya_Poverhnost_CheatsPlusKnowledge_Umishchayetsya_v_Potolok()
        {
            var full = FullSurface();
            Assert.Equal(MeasuredFullSurfaceTools, full.Count);

            int fullChars = SumSerialized(full);
            int cheatsChars = SumSerialized(CheatsOnSurface());

            Assert.True(fullChars >= cheatsChars,
                $"the full surface ({full.Count} tools) cannot be lighter than cheats-only: " +
                $"{fullChars} < {cheatsChars}. {MeasureReport()}");
            Assert.True(fullChars <= MaxFullSurfaceToolSchemaChars,
                $"full (cheats+knowledge) tool schemas grew to {fullChars} chars, " +
                $"cap {MaxFullSurfaceToolSchemaChars}. {MeasureReport()}");
        }

        [Fact]
        public void Kazhdyy_Parametr_Imeraet_Nepustoe_Opisanie_i_Type()
        {
            var offenders = new List<string>();
            int parameters = 0;

            foreach (ToolSchemaSource tool in AllTools())
            {
                var root = tool.Parameters["properties"] as JObject;
                if (root == null)
                {
                    continue;
                }

                foreach (var prop in root.Properties())
                {
                    parameters++;
                    var spec = prop.Value as JObject;
                    if (spec == null)
                    {
                        offenders.Add($"{tool.Name}.{prop.Name}: not an object schema");
                        continue;
                    }

                    string type = spec["type"]?.ToString();
                    string description = spec["description"]?.ToString();

                    if (string.IsNullOrEmpty(type))
                    {
                        offenders.Add($"{tool.Name}.{prop.Name}: no type");
                    }

                    if (string.IsNullOrEmpty(description) || description.Length < MinParameterDescriptionChars)
                    {
                        offenders.Add($"{tool.Name}.{prop.Name}: description '{description}' ({description?.Length ?? 0} chars)");
                    }

                    foreach (var nested in NestedProperties(spec))
                    {
                        if (string.IsNullOrEmpty(nested.Value["type"]?.ToString()))
                        {
                            offenders.Add($"{tool.Name}.{prop.Name}.{nested.Key}: no type");
                        }

                        string nestedDescription = nested.Value["description"]?.ToString();
                        if (nestedDescription != null && nestedDescription.Length < MinParameterDescriptionChars)
                        {
                            offenders.Add($"{tool.Name}.{prop.Name}.{nested.Key}: description '{nestedDescription}' ({nestedDescription.Length} chars)");
                        }
                    }
                }
            }

            Assert.True(offenders.Count == 0,
                $"{offenders.Count}/{parameters} parameters lost their description or type: {string.Join("; ", offenders.Take(15))}");
        }

        private static IEnumerable<KeyValuePair<string, JToken>> NestedProperties(JObject spec)
        {
            var inline = spec["properties"] as JObject;
            if (inline != null)
            {
                foreach (var pair in inline.Properties())
                {
                    if (pair.Value is JObject nested)
                    {
                        yield return new KeyValuePair<string, JToken>(pair.Name, nested);
                        foreach (var deeper in NestedProperties(nested))
                        {
                            yield return new KeyValuePair<string, JToken>(pair.Name + "." + deeper.Key, deeper.Value);
                        }
                    }
                }
            }

            var items = spec["items"] as JObject;
            if (items != null)
            {
                foreach (var pair in NestedProperties(items))
                {
                    yield return new KeyValuePair<string, JToken>("items." + pair.Key, pair.Value);
                }
            }
        }

        /// <summary>
        /// The ContextBudget pin must keep tracking the real surface: the blob measured from the
        /// sources cannot fall below the pin (a shrunk surface makes the static floor a fiction)
        /// nor run far above it.
        /// </summary>
        [Fact]
        public void Pin_ContextBudget_SOotvetstvuet_Izmjerennomu_Blob_Iz_Ishodnikov()
        {
            int blob = SerializedBlob(DefaultSurface());
            Assert.True(blob >= ContextBudget.PinnedToolSchemaChars,
                $"ContextBudget.PinnedToolSchemaChars={ContextBudget.PinnedToolSchemaChars} exceeds the measured blob {blob}. {MeasureReport()}");
            Assert.True(blob <= ContextBudget.PinnedToolSchemaChars + 4000,
                $"measured blob {blob} is more than 4000 chars above ContextBudget.PinnedToolSchemaChars={ContextBudget.PinnedToolSchemaChars}. {MeasureReport()}");
        }

        private static string ReadOwnSource()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                string candidate = Path.Combine(dir.FullName, "Source", "RimAssistant.Tests", "ToolSchemaBudgetGateTests.cs");
                if (File.Exists(candidate))
                {
                    return File.ReadAllText(candidate);
                }

                dir = dir.Parent;
            }

            throw new FileNotFoundException("ToolSchemaBudgetGateTests.cs not found from " + AppContext.BaseDirectory);
        }

        [Fact]
        public void ToolSchemaBudgetGateTests_DocKeepsHistoricalLiveMeasurement()
        {
            string doc = ReadOwnSource();
            Assert.Contains("Measured live 2026-11-06", doc);
            Assert.Contains("29798", doc);
            Assert.Contains("26199", doc);
            Assert.DoesNotContain("Measured live " + "2026-11-08", doc);
        }

        [Fact]
        public void ToolSchemaBudgetGateTests_DocKeepsIteration35WithHonestProvenance()
        {
            string doc = ReadOwnSource();
            Assert.Contains("Iteration 35 (order_build)", doc);
            Assert.Contains("MeasureReport() in the unit-test build", doc);
            Assert.Contains("28534", doc);
        }

        /// <summary>
        /// Recursive-descent reader for the anonymous-object subset used by ParametersSchema:
        /// new { key = value }, new[] { literals }, strings, integers, doubles, booleans.
        /// The single non-literal schema expression (get_playbook topic enum) is evaluated
        /// through the same KnowledgeCatalog the tool uses.
        /// </summary>
        private sealed class SchemaParser
        {
            private readonly string _text;
            private readonly string _file;
            private int _i;

            public SchemaParser(string text, string file)
            {
                _text = text;
                _file = file;
                _i = 0;
            }

            public JObject ParseObjectValue()
            {
                SkipWhite();
                if (StartsWithKeyword("new"))
                {
                    ExpectKeyword("new");
                    SkipWhite();
                }

                if (Peek() == '[')
                {
                    throw new InvalidDataException($"{_file}: new[] where an object was expected");
                }

                Expect('{');
                var obj = new JObject();
                while (true)
                {
                    SkipWhite();
                    if (Peek() == '}')
                    {
                        _i++;
                        return obj;
                    }

                    string key = ReadKey();
                    SkipWhite();
                    Expect('=');
                    JToken value = ReadValue();
                    obj[key] = value;

                    SkipWhite();
                    if (Peek() == ',')
                    {
                        _i++;
                        continue;
                    }

                    if (Peek() == '}')
                    {
                        _i++;
                        return obj;
                    }

                    throw new InvalidDataException($"{_file}: expected ',' or '}}' near offset {_i}");
                }
            }

            private JToken ReadValue()
            {
                SkipWhite();
                char c = Peek();
                if (c == '"')
                {
                    return new JValue(ReadStringLiteral());
                }

                if (c == '{')
                {
                    throw new InvalidDataException($"{_file}: bare object initializer near {_i}");
                }

                if (StartsWithKeyword("new"))
                {
                    return ReadNew();
                }

                if (c == '-' || char.IsDigit(c))
                {
                    return ReadNumber();
                }

                if (StartsWithKeyword("true"))
                {
                    _i += 4;
                    return new JValue(true);
                }

                if (StartsWithKeyword("false"))
                {
                    _i += 5;
                    return new JValue(false);
                }

                return new JArray(ReadExpressionNames());
            }

            private JToken ReadNew()
            {
                ExpectKeyword("new");
                SkipWhite();
                if (Peek() == '[')
                {
                    _i++;
                    SkipWhite();
                    if (Peek() == ']')
                    {
                        _i++;
                    }

                    SkipWhite();
                    Expect('{');
                    var array = new JArray();
                    while (true)
                    {
                        SkipWhite();
                        if (Peek() == '}')
                        {
                            _i++;
                            return array;
                        }

                        if (Peek() == '"')
                        {
                            array.Add(ReadStringLiteral());
                        }
                        else
                        {
                            foreach (string name in ReadExpressionNames())
                            {
                                array.Add(name);
                            }
                        }

                        SkipWhite();
                        if (Peek() == ',')
                        {
                            _i++;
                            continue;
                        }

                        if (Peek() == '}')
                        {
                            _i++;
                            return array;
                        }

                        throw new InvalidDataException($"{_file}: expected ',' or '}}' in array near {_i}");
                    }
                }

                Expect('{');
                var obj = new JObject();
                while (true)
                {
                    SkipWhite();
                    if (Peek() == '}')
                    {
                        _i++;
                        return obj;
                    }

                    string key = ReadKey();
                    SkipWhite();
                    Expect('=');
                    obj[key] = ReadValue();

                    SkipWhite();
                    if (Peek() == ',')
                    {
                        _i++;
                        continue;
                    }

                    if (Peek() == '}')
                    {
                        _i++;
                        return obj;
                    }

                    throw new InvalidDataException($"{_file}: expected ',' or '}}' near offset {_i}");
                }
            }

            /// <summary>
            /// A schema value that is a C# expression instead of a literal. Only the playbook
            /// topic enum uses one; it is evaluated through the same source the tool uses.
            /// </summary>
            private List<string> ReadExpressionNames()
            {
                int depth = 0;
                int start = _i;
                for (int i = _i; i < _text.Length; i++)
                {
                    char c = _text[i];
                    if (c == '(' || c == '[' || c == '{')
                    {
                        depth++;
                    }
                    else if (c == ')' || c == ']' || c == '}')
                    {
                        if (depth == 0)
                        {
                            string expression = _text.Substring(start, i - start).Trim();
                            _i = i;
                            return EvaluateExpression(expression);
                        }

                        depth--;
                    }
                    else if (c == ',' && depth == 0)
                    {
                        string expression = _text.Substring(start, i - start).Trim();
                        _i = i;
                        return EvaluateExpression(expression);
                    }
                }

                throw new InvalidDataException($"{_file}: unterminated expression near {start}");
            }

            private List<string> EvaluateExpression(string expression)
            {
                if (expression.StartsWith("KnowledgeCatalog.Topics", StringComparison.Ordinal))
                {
                    return KnowledgeCatalog.Topics.Select(t => t.Name).ToList();
                }

                if (expression.StartsWith("Array.Empty<", StringComparison.Ordinal))
                {
                    return new List<string>();
                }

                throw new InvalidDataException($"{_file}: unsupported schema expression '{expression}' — "
                    + "the schema budget reader cannot measure it; inline the literal list or extend the reader.");
            }

            private string ReadKey()
            {
                SkipWhite();
                if (Peek() == '@')
                {
                    _i++;
                    return ReadIdentifier();
                }

                return ReadIdentifier();
            }

            private string ReadIdentifier()
            {
                int start = _i;
                while (_i < _text.Length && (char.IsLetterOrDigit(_text[_i]) || _text[_i] == '_'))
                {
                    _i++;
                }

                if (start == _i)
                {
                    throw new InvalidDataException($"{_file}: expected identifier near {_i}");
                }

                return _text.Substring(start, _i - start);
            }

            private JToken ReadNumber()
            {
                int start = _i;
                if (Peek() == '-')
                {
                    _i++;
                }

                while (_i < _text.Length && (char.IsDigit(_text[_i]) || _text[_i] == '.' || _text[_i] == 'f' || _text[_i] == 'm'))
                {
                    _i++;
                }

                string raw = _text.Substring(start, _i - start);
                if (raw.Contains("."))
                {
                    return new JValue(double.Parse(raw.TrimEnd('f', 'm'), CultureInfo.InvariantCulture));
                }

                return new JValue(long.Parse(raw, CultureInfo.InvariantCulture));
            }

            private string ReadStringLiteral()
            {
                Expect('"');
                var builder = new System.Text.StringBuilder();
                while (_i < _text.Length)
                {
                    char c = _text[_i++];
                    if (c == '"')
                    {
                        return builder.ToString();
                    }

                    if (c != '\\')
                    {
                        builder.Append(c);
                        continue;
                    }

                    char escape = _text[_i++];
                    switch (escape)
                    {
                        case 'n': builder.Append('\n'); break;
                        case 'r': builder.Append('\r'); break;
                        case 't': builder.Append('\t'); break;
                        case '0': builder.Append('\0'); break;
                        case '\\': builder.Append('\\'); break;
                        case '"': builder.Append('"'); break;
                        default: builder.Append(escape); break;
                    }
                }

                throw new InvalidDataException($"{_file}: unterminated string literal");
            }

            private void SkipWhite()
            {
                while (_i < _text.Length)
                {
                    char c = _text[_i];
                    if (char.IsWhiteSpace(c))
                    {
                        _i++;
                    }
                    else if (c == '/' && _i + 1 < _text.Length && _text[_i + 1] == '/')
                    {
                        while (_i < _text.Length && _text[_i] != '\n')
                        {
                            _i++;
                        }
                    }
                    else if (c == '/' && _i + 1 < _text.Length && _text[_i + 1] == '*')
                    {
                        int close = _text.IndexOf("*/", _i + 2, StringComparison.Ordinal);
                        _i = close < 0 ? _text.Length : close + 2;
                    }
                    else
                    {
                        return;
                    }
                }
            }

            private char Peek()
            {
                return _i < _text.Length ? _text[_i] : '\0';
            }

            private bool StartsWithKeyword(string keyword)
            {
                if (_i + keyword.Length > _text.Length || !_text.Substring(_i, keyword.Length).Equals(keyword, StringComparison.Ordinal))
                {
                    return false;
                }

                int after = _i + keyword.Length;
                return after >= _text.Length || !(char.IsLetterOrDigit(_text[after]) || _text[after] == '_');
            }

            private void ExpectKeyword(string keyword)
            {
                if (!StartsWithKeyword(keyword))
                {
                    throw new InvalidDataException($"{_file}: expected '{keyword}' near {_i}");
                }

                _i += keyword.Length;
            }

            private void Expect(char c)
            {
                SkipWhite();
                if (Peek() != c)
                {
                    throw new InvalidDataException($"{_file}: expected '{c}' near {_i} (found '{Peek()}')");
                }

                _i++;
            }
        }
    }
}
