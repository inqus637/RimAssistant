using System;
using Newtonsoft.Json.Linq;
using RimAssistant.Agent;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Unit tests for ToolResultBudget: per-tool-result character ceiling in LLM requests.
    /// Pure BCL and Newtonsoft.Json, no Verse dependencies.
    /// Supports both real ToolRegistry contracts ({ok, data} / {ok, error, did_you_mean})
    /// and HTTP envelopes ({success, data, errors, timestamp}).
    /// </summary>
    public class ToolResultBudgetTests
    {
        [Fact]
        public void Rezultat_Vlezaet_Vozvrashchaetsya_Bez_Izmenenij()
        {
            string json = "{\"ok\":true,\"data\":{\"count\":42}}";
            string result = ToolResultBudget.TruncateForRequest(json, ToolResultBudget.MaxToolResultChars);

            Assert.Same(json, result);
        }

        [Fact]
        public void Granitsa_Potolka_Rovno_MaxChars_Bez_Izmenenij_Na_Odin_Bolshe_Urezan()
        {
            string exact = new string('x', ToolResultBudget.MaxToolResultChars);
            string exactResult = ToolResultBudget.TruncateForRequest(exact, ToolResultBudget.MaxToolResultChars);
            Assert.Same(exact, exactResult);

            string plusOne = exact + "y";
            string truncatedResult = ToolResultBudget.TruncateForRequest(plusOne, ToolResultBudget.MaxToolResultChars);

            Assert.NotSame(plusOne, truncatedResult);
            Assert.True(truncatedResult.Length <= ToolResultBudget.MaxToolResultChars);

            JObject parsed = JObject.Parse(truncatedResult);
            Assert.False(parsed.TryGetValue("ok", out _));
            Assert.Null(parsed["ok"]);
            Assert.DoesNotContain(parsed.Properties(), p => p.Name == "ok");
            Assert.False(parsed.TryGetValue("error", out _));
            Assert.Null(parsed["error"]);
            Assert.DoesNotContain(parsed.Properties(), p => p.Name == "error");
            Assert.Equal("original tool result was not a JSON object", parsed.Value<string>("note"));
            Assert.True(parsed.Value<bool>(ToolResultBudget.TruncatedField));
            Assert.Equal(plusOne.Length, parsed.Value<int>(ToolResultBudget.CharsTotalField));
            Assert.Contains(ToolResultBudget.TruncationMarker, parsed.Value<string>("data"));
        }

        [Fact]
        public void Rezultat_Ne_Vlazit_Vyhod_Parsitsya_Kak_JObject_I_Soderzhit_Metadannye()
        {
            var sourceObj = new JObject
            {
                ["ok"] = true,
                ["data"] = new string('A', 8000)
            };
            string raw = sourceObj.ToString(Newtonsoft.Json.Formatting.None);

            string result = ToolResultBudget.TruncateForRequest(raw, 2000);

            Assert.True(result.Length <= 2000);
            JObject parsed = JObject.Parse(result);
            Assert.True(parsed.Value<bool>("ok"));
            Assert.True(parsed.Value<bool>(ToolResultBudget.TruncatedField));
            Assert.Equal(raw.Length, parsed.Value<int>(ToolResultBudget.CharsTotalField));

            string data = parsed.Value<string>("data");
            Assert.NotNull(data);
            Assert.EndsWith(ToolResultBudget.TruncationMarker, data);
            Assert.StartsWith("AAAA", data);
        }

        [Fact]
        public void Realnyj_Tool_Konvert_Ok_True_Bolshoj_Payload_Urezaet_Data_I_Sohranyaet_Ok_I_Polya()
        {
            var src = new JObject
            {
                ["ok"] = true,
                ["meta_tag"] = "colony_alpha",
                ["data"] = new JObject
                {
                    ["pawns"] = new JArray("pawn_1", "pawn_2"),
                    ["details"] = new string('P', 8000)
                }
            };
            string raw = src.ToString(Newtonsoft.Json.Formatting.None);

            string res = ToolResultBudget.TruncateForRequest(raw, 2000);

            Assert.True(res.Length <= 2000);
            JObject parsed = JObject.Parse(res);
            Assert.True(parsed.Value<bool>("ok"));
            Assert.Equal("colony_alpha", parsed.Value<string>("meta_tag"));
            Assert.True(parsed.Value<bool>(ToolResultBudget.TruncatedField));
            Assert.Equal(raw.Length, parsed.Value<int>(ToolResultBudget.CharsTotalField));

            string data = parsed.Value<string>("data");
            Assert.NotNull(data);
            Assert.StartsWith("{\"pawns\":[\"pawn_1\",\"pawn_2\"],\"details\":\"", data);
            Assert.EndsWith(ToolResultBudget.TruncationMarker, data);
        }

        [Fact]
        public void Realnyj_Tool_Konvert_Ok_False_Error_I_DidYouMean_Sohranyayutsya_Pri_Urezanii_Data()
        {
            var src = new JObject
            {
                ["ok"] = false,
                ["error"] = "Unknown tool parameter 'target_tile'",
                ["did_you_mean"] = new JArray("tile_x", "tile_z"),
                ["data"] = new string('D', 8000)
            };
            string raw = src.ToString(Newtonsoft.Json.Formatting.None);

            string res = ToolResultBudget.TruncateForRequest(raw, 2000);

            Assert.True(res.Length <= 2000);
            JObject parsed = JObject.Parse(res);
            Assert.False(parsed.Value<bool>("ok"));
            Assert.Equal("Unknown tool parameter 'target_tile'", parsed.Value<string>("error"));
            Assert.NotNull(parsed["did_you_mean"]);
            Assert.Equal(2, ((JArray)parsed["did_you_mean"]).Count);
            Assert.Equal("tile_x", parsed["did_you_mean"][0].Value<string>());
            Assert.Equal("tile_z", parsed["did_you_mean"][1].Value<string>());
            Assert.True(parsed.Value<bool>(ToolResultBudget.TruncatedField));
            Assert.Equal(raw.Length, parsed.Value<int>(ToolResultBudget.CharsTotalField));

            string data = parsed.Value<string>("data");
            Assert.NotNull(data);
            Assert.StartsWith("DDDD", data);
            Assert.EndsWith(ToolResultBudget.TruncationMarker, data);
        }

        [Fact]
        public void Vyhod_Nikogda_Ne_Dlinnee_MaxChars_Na_Bolshom_Payload_I_Malom_MaxChars()
        {
            string huge = "{\"ok\":true,\"data\":\"" + new string('Z', 50000) + "\"}";

            int[] limits = new[] { 200, 500, 1000, 3000, ToolResultBudget.MaxToolResultChars };
            foreach (int limit in limits)
            {
                string res = ToolResultBudget.TruncateForRequest(huge, limit);
                Assert.True(res.Length <= limit, $"Output length {res.Length} exceeded limit {limit}");
                JObject parsed = JObject.Parse(res);
                Assert.True(parsed.Value<bool>(ToolResultBudget.TruncatedField));
            }
        }

        [Fact]
        public void Na_Vhode_Ne_Json_Objekt_Tekst_Massiv_Bityj_Json_Formiruet_Konvert()
        {
            // Case A: plain text
            string plainText = "An unexpected error occurred in worker process: " + new string('E', 5000);
            string resA = ToolResultBudget.TruncateForRequest(plainText, 1000);

            Assert.True(resA.Length <= 1000);
            JObject parsedA = JObject.Parse(resA);
            Assert.False(parsedA.TryGetValue("ok", out _));
            Assert.Null(parsedA["ok"]);
            Assert.DoesNotContain(parsedA.Properties(), p => p.Name == "ok");
            Assert.False(parsedA.TryGetValue("error", out _));
            Assert.Null(parsedA["error"]);
            Assert.DoesNotContain(parsedA.Properties(), p => p.Name == "error");
            Assert.Equal("original tool result was not a JSON object", parsedA.Value<string>("note"));
            Assert.Null(parsedA["success"]);
            Assert.Null(parsedA["errors"]);
            Assert.Null(parsedA["timestamp"]);
            Assert.True(parsedA.Value<bool>(ToolResultBudget.TruncatedField));
            Assert.Equal(plainText.Length, parsedA.Value<int>(ToolResultBudget.CharsTotalField));
            string dataA = parsedA.Value<string>("data");
            Assert.StartsWith("An unexpected error occurred", dataA);
            Assert.EndsWith(ToolResultBudget.TruncationMarker, dataA);

            // Case B: JSON array
            var array = new JArray();
            for (int i = 0; i < 200; i++)
            {
                array.Add(new JObject { ["item"] = i, ["description"] = "long item description " + i });
            }
            string arrayStr = array.ToString(Newtonsoft.Json.Formatting.None);
            string resB = ToolResultBudget.TruncateForRequest(arrayStr, 500);

            Assert.True(resB.Length <= 500);
            JObject parsedB = JObject.Parse(resB);
            Assert.False(parsedB.TryGetValue("ok", out _));
            Assert.Null(parsedB["ok"]);
            Assert.DoesNotContain(parsedB.Properties(), p => p.Name == "ok");
            Assert.False(parsedB.TryGetValue("error", out _));
            Assert.Null(parsedB["error"]);
            Assert.DoesNotContain(parsedB.Properties(), p => p.Name == "error");
            Assert.Equal("original tool result was not a JSON object", parsedB.Value<string>("note"));
            Assert.Null(parsedB["success"]);
            Assert.Null(parsedB["errors"]);
            Assert.Null(parsedB["timestamp"]);
            Assert.True(parsedB.Value<bool>(ToolResultBudget.TruncatedField));
            Assert.Equal(arrayStr.Length, parsedB.Value<int>(ToolResultBudget.CharsTotalField));
            Assert.StartsWith("[{\"item\":0", parsedB.Value<string>("data"));
            Assert.EndsWith(ToolResultBudget.TruncationMarker, parsedB.Value<string>("data"));

            // Case C: broken JSON
            string brokenJson = "{[invalid_json_fragment_" + new string('!', 1500);
            string resC = ToolResultBudget.TruncateForRequest(brokenJson, 400);

            Assert.True(resC.Length <= 400);
            JObject parsedC = JObject.Parse(resC);
            Assert.False(parsedC.TryGetValue("ok", out _));
            Assert.Null(parsedC["ok"]);
            Assert.DoesNotContain(parsedC.Properties(), p => p.Name == "ok");
            Assert.False(parsedC.TryGetValue("error", out _));
            Assert.Null(parsedC["error"]);
            Assert.DoesNotContain(parsedC.Properties(), p => p.Name == "error");
            Assert.Equal("original tool result was not a JSON object", parsedC.Value<string>("note"));
            Assert.Null(parsedC["success"]);
            Assert.Null(parsedC["errors"]);
            Assert.Null(parsedC["timestamp"]);
            Assert.True(parsedC.Value<bool>(ToolResultBudget.TruncatedField));
            Assert.Equal(brokenJson.Length, parsedC.Value<int>(ToolResultBudget.CharsTotalField));
            Assert.StartsWith("{[invalid_json_fragment_", parsedC.Value<string>("data"));
            Assert.EndsWith(ToolResultBudget.TruncationMarker, parsedC.Value<string>("data"));
        }

        [Fact]
        public void Konvert_S_Polyami_Success_Errors_Timestamp_Sokhranyaetsya()
        {
            var src = new JObject
            {
                ["success"] = true,
                ["custom_field"] = "preserved_value",
                ["data"] = new string('M', 4000),
                ["errors"] = new JArray("first_warning", "second_warning"),
                ["timestamp"] = "2026-11-05T20:30:00Z"
            };
            string raw = src.ToString(Newtonsoft.Json.Formatting.None);

            string res = ToolResultBudget.TruncateForRequest(raw, 800);

            Assert.True(res.Length <= 800);
            using (var reader = new Newtonsoft.Json.JsonTextReader(new System.IO.StringReader(res)) { DateParseHandling = Newtonsoft.Json.DateParseHandling.None })
            {
                JObject parsed = JObject.Load(reader);
                Assert.True(parsed.Value<bool>("success"));
                Assert.Equal("preserved_value", parsed.Value<string>("custom_field"));
                Assert.Equal("2026-11-05T20:30:00Z", parsed.Value<string>("timestamp"));
                Assert.Equal(2, ((JArray)parsed["errors"]).Count);
                Assert.Equal("first_warning", parsed["errors"][0].Value<string>());
                Assert.Equal("second_warning", parsed["errors"][1].Value<string>());
                Assert.True(parsed.Value<bool>(ToolResultBudget.TruncatedField));
                Assert.Equal(raw.Length, parsed.Value<int>(ToolResultBudget.CharsTotalField));
            }
        }

        [Fact]
        public void Surrogatnye_Pary_Ne_Razryvayutsya_Na_Granitse_Otsechki()
        {
            // Emoji U+1F600 (Grinning face: \uD83D\uDE00)
            string emoji = "\uD83D\uDE00";
            for (int padLen = 0; padLen < 10; padLen++)
            {
                string payload = new string('P', padLen) + emoji + new string('Q', 1000);
                var src = new JObject
                {
                    ["ok"] = true,
                    ["data"] = payload
                };
                string raw = src.ToString(Newtonsoft.Json.Formatting.None);

                for (int limit = 120; limit <= 200; limit += 7)
                {
                    string res = ToolResultBudget.TruncateForRequest(raw, limit);
                    Assert.True(res.Length <= limit);

                    JObject parsed = JObject.Parse(res);
                    string data = parsed.Value<string>("data");
                    Assert.EndsWith(ToolResultBudget.TruncationMarker, data);

                    string prefix = data.Substring(0, data.Length - ToolResultBudget.TruncationMarker.Length);
                    if (prefix.Length > 0)
                    {
                        // The last char of prefix must not be an orphan high surrogate
                        char lastChar = prefix[prefix.Length - 1];
                        Assert.False(char.IsHighSurrogate(lastChar),
                            $"Prefix must not end with orphan high surrogate at limit {limit}, padLen {padLen}");

                        // The first unincluded char in raw payload must not be a low surrogate
                        if (prefix.Length < payload.Length)
                        {
                            char nextChar = payload[prefix.Length];
                            Assert.False(char.IsLowSurrogate(nextChar),
                                $"Next character in raw payload must not be a low surrogate at limit {limit}");
                        }
                    }
                }
            }
        }

        [Fact]
        public void Kastomnyj_Malenkij_MaxChars_Rabotaet_I_Ogranichivaet_Vyhod()
        {
            string raw = "{\"ok\":true,\"data\":\"" + new string('A', 500) + "\"}";

            string res = ToolResultBudget.TruncateForRequest(raw, 150);

            Assert.True(res.Length <= 150);
            JObject parsed = JObject.Parse(res);
            Assert.True(parsed.Value<bool>(ToolResultBudget.TruncatedField));
            Assert.Contains(ToolResultBudget.TruncationMarker, parsed.Value<string>("data"));
        }

        [Fact]
        public void Null_Pustaya_Stroka_I_MaxChars_Menshe_Libo_Ravno_Nulya_Vozvraschayutsya_Kak_Est()
        {
            Assert.Null(ToolResultBudget.TruncateForRequest(null, 6000));
            Assert.Equal(string.Empty, ToolResultBudget.TruncateForRequest(string.Empty, 6000));

            string text = "some text";
            Assert.Same(text, ToolResultBudget.TruncateForRequest(text, 0));
            Assert.Same(text, ToolResultBudget.TruncateForRequest(text, -100));
        }

        [Fact]
        public void Patologicheskij_Skelet_Gigantskoe_Pole_Error_Bez_Data_Sohranyaet_Nachalo_Teksta()
        {
            var src = new JObject
            {
                ["ok"] = false,
                ["error"] = "CriticalFailure: " + new string('X', 500)
            };
            for (int i = 0; i < 30; i++)
            {
                src["aux_field_" + i] = "large_aux_value_" + new string('Y', 100);
            }
            string raw = src.ToString(Newtonsoft.Json.Formatting.None);

            string res = ToolResultBudget.TruncateForRequest(raw, 500);

            Assert.True(res.Length <= 500);
            JObject parsed = JObject.Parse(res);
            Assert.False(parsed.Value<bool>("ok"));
            Assert.Equal("tool result envelope too large", parsed.Value<string>("error"));
            Assert.True(parsed.Value<bool>(ToolResultBudget.TruncatedField));
            Assert.Equal(raw.Length, parsed.Value<int>(ToolResultBudget.CharsTotalField));

            string data = parsed.Value<string>("data");
            Assert.NotNull(data);
            Assert.StartsWith("{\"ok\":false,\"error\":\"CriticalFailure:", data);
            Assert.EndsWith(ToolResultBudget.TruncationMarker, data);
        }

        [Fact]
        public void Skelet_S_Error_I_DidYouMean_Szhimayutsya_V_Meste_Sohranyaya_Strukturu()
        {
            var didYouMean = new JArray();
            for (int i = 0; i < 10; i++)
            {
                didYouMean.Add("suggested_tool_" + i);
            }

            var src = new JObject
            {
                ["ok"] = false,
                ["error"] = new string('E', 3000),
                ["did_you_mean"] = didYouMean,
                ["data"] = new JObject { ["detail"] = "sample payload" }
            };
            string raw = src.ToString(Newtonsoft.Json.Formatting.None);

            string res = ToolResultBudget.TruncateForRequest(raw, 1200);

            Assert.True(res.Length <= 1200);
            JObject parsed = JObject.Parse(res);
            Assert.False(parsed.Value<bool>("ok"));
            string err = parsed.Value<string>("error");
            Assert.NotNull(err);
            Assert.EndsWith(ToolResultBudget.TruncationMarker, err);
            Assert.True(err.Length < 3000);

            Assert.NotNull(parsed["did_you_mean"]);
            Assert.IsType<JArray>(parsed["did_you_mean"]);
            Assert.Equal(10, ((JArray)parsed["did_you_mean"]).Count);

            Assert.True(parsed.Value<bool>(ToolResultBudget.TruncatedField));
            Assert.Equal(raw.Length, parsed.Value<int>(ToolResultBudget.CharsTotalField));
        }

        [Fact]
        public void Skelet_Bez_Data_S_Kastomnym_Polem_Sohranyaet_Ok_True_I_Pole()
        {
            var src = new JObject
            {
                ["ok"] = true,
                ["custom_field"] = new string('C', 2500)
            };
            string raw = src.ToString(Newtonsoft.Json.Formatting.None);

            string res = ToolResultBudget.TruncateForRequest(raw, 1200);

            Assert.True(res.Length <= 1200);
            JObject parsed = JObject.Parse(res);
            Assert.True(parsed.Value<bool>("ok"));
            string custom = parsed.Value<string>("custom_field");
            Assert.NotNull(custom);
            Assert.EndsWith(ToolResultBudget.TruncationMarker, custom);
            Assert.True(custom.Length < 2500);

            Assert.True(parsed.Value<bool>(ToolResultBudget.TruncatedField));
            Assert.Equal(raw.Length, parsed.Value<int>(ToolResultBudget.CharsTotalField));
        }

        [Fact]
        public void Vhod_Objekt_S_Ok_True_I_Ogromnym_Error_Pri_Malom_MaxChars_Sohranyaet_Ok_True()
        {
            var src = new JObject
            {
                ["ok"] = true,
                ["error"] = new string('X', 5000)
            };
            string raw = src.ToString(Newtonsoft.Json.Formatting.None);

            int[] smallLimits = new[] { 50, 70, 100, 200 };
            foreach (int cap in smallLimits)
            {
                string res = ToolResultBudget.TruncateForRequest(raw, cap);
                JObject parsed = JObject.Parse(res);
                Assert.NotNull(parsed);
                Assert.True(parsed.Value<bool>("ok"), $"ok must remain true at cap {cap}");
                Assert.True(parsed.Value<bool>(ToolResultBudget.TruncatedField));
                Assert.Equal(raw.Length, parsed.Value<int>(ToolResultBudget.CharsTotalField));
            }
        }

        [Fact]
        public void Ekstremalno_Malyj_MaxChars_Vozvrashchaet_Minimalnyj_Validnyj_Konvert()
        {
            // MaxChars is smaller than even the minimal envelope skeleton (~100 chars)
            string raw = "{\"ok\":true,\"data\":\"" + new string('H', 500) + "\"}";

            string res = ToolResultBudget.TruncateForRequest(raw, 20);

            // Must be valid JSON and have required fields
            JObject parsed = JObject.Parse(res);
            Assert.NotNull(parsed);
            Assert.True(parsed.Value<bool>(ToolResultBudget.TruncatedField));
            Assert.Equal(raw.Length, parsed.Value<int>(ToolResultBudget.CharsTotalField));
            Assert.Equal(ToolResultBudget.TruncationMarker, parsed.Value<string>("data"));
        }

        [Fact]
        public void Realnyj_Error_Konvert_Dlinnee_Limita_Sohranyaet_Ok_False_I_Error_Bez_Note()
        {
            var src = new JObject
            {
                ["ok"] = false,
                ["error"] = "did you mean something else?",
                ["did_you_mean"] = new JArray("get_colony_summary", "get_colony_needs"),
                ["data"] = new JObject
                {
                    ["details"] = new string('E', 5000),
                    ["code"] = 404
                }
            };
            string raw = src.ToString(Newtonsoft.Json.Formatting.None);

            string res = ToolResultBudget.TruncateForRequest(raw, 1000);

            Assert.True(res.Length <= 1000);
            JObject parsed = JObject.Parse(res);
            Assert.True(parsed.TryGetValue("ok", out JToken okTok));
            Assert.False(okTok.Value<bool>());
            Assert.Equal("did you mean something else?", parsed.Value<string>("error"));
            Assert.False(parsed.TryGetValue("note", out _));
            Assert.Null(parsed["note"]);
            Assert.DoesNotContain(parsed.Properties(), p => p.Name == "note");
            Assert.NotNull(parsed["did_you_mean"]);
            Assert.True(parsed.Value<bool>(ToolResultBudget.TruncatedField));
            Assert.Equal(raw.Length, parsed.Value<int>(ToolResultBudget.CharsTotalField));
            string data = parsed.Value<string>("data");
            Assert.NotNull(data);
            Assert.EndsWith(ToolResultBudget.TruncationMarker, data);
        }

        [Fact]
        public void Obychnyj_Tekst_I_Json_Massiv_Dayut_Nejtralnyj_Konvert_Bez_Ok_S_Note_Validnyj_Json()
        {
            // Case 1: Plain text > limit
            string text = "Plain unformatted report line from external utility: " + new string('X', 2000);
            string resText = ToolResultBudget.TruncateForRequest(text, 400);

            Assert.True(resText.Length <= 400);
            JObject parsedText = JObject.Parse(resText);
            Assert.False(parsedText.TryGetValue("ok", out _));
            Assert.Null(parsedText["ok"]);
            Assert.DoesNotContain(parsedText.Properties(), p => p.Name == "ok");
            Assert.False(parsedText.TryGetValue("error", out _));
            Assert.Null(parsedText["error"]);
            Assert.DoesNotContain(parsedText.Properties(), p => p.Name == "error");
            Assert.Equal("original tool result was not a JSON object", parsedText.Value<string>("note"));
            Assert.True(parsedText.Value<bool>(ToolResultBudget.TruncatedField));
            Assert.Equal(text.Length, parsedText.Value<int>(ToolResultBudget.CharsTotalField));
            Assert.StartsWith("Plain unformatted report", parsedText.Value<string>("data"));
            Assert.EndsWith(ToolResultBudget.TruncationMarker, parsedText.Value<string>("data"));

            // Case 2: JSON array > limit
            var arr = new JArray();
            for (int i = 0; i < 50; i++)
            {
                arr.Add(new JObject { ["id"] = i, ["name"] = "pawn_" + i });
            }
            string jsonArr = arr.ToString(Newtonsoft.Json.Formatting.None);
            string resArr = ToolResultBudget.TruncateForRequest(jsonArr, 300);

            Assert.True(resArr.Length <= 300);
            JObject parsedArr = JObject.Parse(resArr);
            Assert.False(parsedArr.TryGetValue("ok", out _));
            Assert.Null(parsedArr["ok"]);
            Assert.DoesNotContain(parsedArr.Properties(), p => p.Name == "ok");
            Assert.False(parsedArr.TryGetValue("error", out _));
            Assert.Null(parsedArr["error"]);
            Assert.DoesNotContain(parsedArr.Properties(), p => p.Name == "error");
            Assert.Equal("original tool result was not a JSON object", parsedArr.Value<string>("note"));
            Assert.True(parsedArr.Value<bool>(ToolResultBudget.TruncatedField));
            Assert.Equal(jsonArr.Length, parsedArr.Value<int>(ToolResultBudget.CharsTotalField));
            Assert.EndsWith(ToolResultBudget.TruncationMarker, parsedArr.Value<string>("data"));
        }

        [Fact]
        public void Idempotentnost_Povtornogo_Usecheniya_Ne_Portit_Konvert()
        {
            string plain = "Arbitrary raw output text: " + new string('W', 1500);
            string once = ToolResultBudget.TruncateForRequest(plain, 300);
            string twice = ToolResultBudget.TruncateForRequest(once, 300);

            // Once truncated, the result is already valid JSON and <= 300 chars, so subsequent call returns it unchanged
            Assert.Equal(once, twice);
        }
    }
}
