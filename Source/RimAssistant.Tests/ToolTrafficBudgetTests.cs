using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Agent;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Unit tests for ToolTrafficBudget: pruning older tool response bodies on honest request budget overflow.
    /// Pure BCL and Newtonsoft.Json, no Verse dependencies.
    /// </summary>
    public class ToolTrafficBudgetTests
    {
        [Fact]
        public void Zaglushka_Imeet_Zadannyj_Format_I_Opredelyaetsya_Kak_Pruned()
        {
            string placeholder = ToolTrafficBudget.PlaceholderFor(1234);
            Assert.Equal("[tool result pruned from context: 1234 chars]", placeholder);
            Assert.True(ToolTrafficBudget.IsPruned(placeholder));

            Assert.False(ToolTrafficBudget.IsPruned(null));
            Assert.False(ToolTrafficBudget.IsPruned(string.Empty));
            Assert.False(ToolTrafficBudget.IsPruned("normal content"));
            Assert.False(ToolTrafficBudget.IsPruned("{\"success\":true}"));
        }

        [Fact]
        public void RequestChars_Menshe_Libo_Ravno_LimitChars_Nichego_Ne_Izmeneno()
        {
            var original = CreateRealisticMessages();
            var copy = CloneMessages(original);

            int requestChars = 10000;
            int limitChars = 10000;

            int freed = ToolTrafficBudget.PruneToolBodiesForBudget(copy, requestChars, limitChars, out int prunedCount);

            Assert.Equal(0, freed);
            Assert.Equal(0, prunedCount);
            AssertMessagesIdentical(original, copy);
            AssertToolPairingAndIntegrity(original, copy);

            // Also when requestChars < limitChars
            freed = ToolTrafficBudget.PruneToolBodiesForBudget(copy, 8000, 10000, out prunedCount);
            Assert.Equal(0, freed);
            Assert.Equal(0, prunedCount);
            AssertMessagesIdentical(original, copy);
            AssertToolPairingAndIntegrity(original, copy);
        }

        [Fact]
        public void Perepolnenie_Vytesneny_Pervymi_Samye_Starye_Tool_Tela_Oldest_First()
        {
            var original = CreateRealisticMessages();
            var messages = CloneMessages(original);

            // Total message bodies:
            // msg 3 (call_01): 2000 chars
            // msg 5 (call_02): 2500 chars
            // msg 7 (call_03): 3000 chars
            //
            // Need to free: 1500 chars -> should prune ONLY msg 3 (oldest tool body)
            int requestChars = 11500;
            int limitChars = 10000;
            int needed = requestChars - limitChars; // 1500

            int freed = ToolTrafficBudget.PruneToolBodiesForBudget(messages, requestChars, limitChars, out int prunedCount);

            Assert.Equal(1, prunedCount);
            Assert.True(freed >= needed);

            // Oldest tool (index 3) is pruned
            string content3 = messages[3].Value<string>("content");
            Assert.True(ToolTrafficBudget.IsPruned(content3));
            Assert.Equal(ToolTrafficBudget.PlaceholderFor(original[3].Value<string>("content").Length), content3);

            // Younger tools (index 5, 7) are untouched
            Assert.Equal(original[5].Value<string>("content"), messages[5].Value<string>("content"));
            Assert.Equal(original[7].Value<string>("content"), messages[7].Value<string>("content"));

            AssertToolPairingAndIntegrity(original, messages);
        }

        [Fact]
        public void Krupnoe_Perepolnenie_Vytesnyaet_Posledovatelno_Newest_Tronut_Poslednim()
        {
            var original = CreateRealisticMessages();
            var messages = CloneMessages(original);

            // msg 3: 2000 chars, placeholder: ~43 chars -> freed ~1957
            // msg 5: 2500 chars, placeholder: ~43 chars -> freed ~2457
            // Total freed by pruning first two = ~4414
            // Let needed = 4000 -> requires pruning msg 3 AND msg 5, but NOT msg 7!
            int requestChars = 14000;
            int limitChars = 10000;

            int freed = ToolTrafficBudget.PruneToolBodiesForBudget(messages, requestChars, limitChars, out int prunedCount);

            Assert.Equal(2, prunedCount);
            Assert.True(freed >= 4000);

            // msg 3 and msg 5 pruned
            Assert.True(ToolTrafficBudget.IsPruned(messages[3].Value<string>("content")));
            Assert.True(ToolTrafficBudget.IsPruned(messages[5].Value<string>("content")));

            // Newest tool (msg 7) is untouched
            Assert.False(ToolTrafficBudget.IsPruned(messages[7].Value<string>("content")));
            Assert.Equal(original[7].Value<string>("content"), messages[7].Value<string>("content"));

            AssertToolPairingAndIntegrity(original, messages);
        }

        [Fact]
        public void Sistemnye_User_I_Assistant_Soobshcheniya_Pobajtovo_Ne_Izmenilis()
        {
            var original = CreateRealisticMessages();
            var messages = CloneMessages(original);

            // The overload is deliberately larger than the total size of old tool bodies (requestChars 25000, limitChars 5000).
            // Before the fresh-group protection ALL 3 tool messages were evicted (prunedCount == 3).
            // Now the body of the freshest tool_calls group (index 7, call_storage_03) is protected from eviction,
            // so exactly 2 old bodies are evicted (indices 3 and 5) -> prunedCount == 2.
            int freed = ToolTrafficBudget.PruneToolBodiesForBudget(messages, 25000, 5000, out int prunedCount);
            Assert.Equal(2, prunedCount);
            Assert.True(freed > 0);

            // The fresh-group body stayed intact and unchanged
            Assert.False(ToolTrafficBudget.IsPruned(messages[7].Value<string>("content")));
            Assert.Equal(original[7].Value<string>("content"), messages[7].Value<string>("content"));

            AssertToolPairingAndIntegrity(original, messages);

            // Non-tool messages must match original byte-for-byte in serialized form
            int[] nonToolIndices = new[] { 0, 1, 2, 4, 6, 8 };
            foreach (int idx in nonToolIndices)
            {
                string origJson = original[idx].ToString(Formatting.None);
                string currentJson = messages[idx].ToString(Formatting.None);
                Assert.Equal(origJson, currentJson);
            }
        }

        [Fact]
        public void Kroshechnyj_Limit_Vytesnyaet_Vse_Starye_Gruppy_No_Svezhaya_Gruppa_Ne_Tronuta()
        {
            // Build a history with two old groups and one fresh group of 2 tool_calls
            var original = new List<JObject>
            {
                new JObject { ["role"] = "system", ["content"] = "System prompt" },
                new JObject { ["role"] = "user", ["content"] = "Initial user query" },
                // Old group 1
                new JObject
                {
                    ["role"] = "assistant",
                    ["content"] = null,
                    ["tool_calls"] = new JArray
                    {
                        new JObject { ["id"] = "old_call_1", ["type"] = "function", ["function"] = new JObject { ["name"] = "get_pawns", ["arguments"] = "{}" } }
                    }
                },
                new JObject
                {
                    ["role"] = "tool",
                    ["tool_call_id"] = "old_call_1",
                    ["name"] = "get_pawns",
                    ["content"] = new string('A', 1500)
                },
                // Old group 2
                new JObject
                {
                    ["role"] = "assistant",
                    ["content"] = null,
                    ["tool_calls"] = new JArray
                    {
                        new JObject { ["id"] = "old_call_2", ["type"] = "function", ["function"] = new JObject { ["name"] = "get_zones", ["arguments"] = "{}" } }
                    }
                },
                new JObject
                {
                    ["role"] = "tool",
                    ["tool_call_id"] = "old_call_2",
                    ["name"] = "get_zones",
                    ["content"] = new string('B', 2000)
                },
                // Fresh group (last assistant with tool_calls) with 2 calls
                new JObject
                {
                    ["role"] = "assistant",
                    ["content"] = null,
                    ["tool_calls"] = new JArray
                    {
                        new JObject { ["id"] = "fresh_call_1", ["type"] = "function", ["function"] = new JObject { ["name"] = "get_farming_overview", ["arguments"] = "{}" } },
                        new JObject { ["id"] = "fresh_call_2", ["type"] = "function", ["function"] = new JObject { ["name"] = "survey_terrain", ["arguments"] = "{}" } }
                    }
                },
                new JObject
                {
                    ["role"] = "tool",
                    ["tool_call_id"] = "fresh_call_1",
                    ["name"] = "get_farming_overview",
                    ["content"] = "{\"spot\":{\"x\":10,\"z\":20}," + new string('C', 1200) + "}"
                },
                new JObject
                {
                    ["role"] = "tool",
                    ["tool_call_id"] = "fresh_call_2",
                    ["name"] = "survey_terrain",
                    ["content"] = "{\"soil\":\"rich\"," + new string('D', 1800) + "}"
                }
            };

            var messages = CloneMessages(original);

            // Tiny limit: requestChars = 100000, limitChars = 1000 (overflow 99000 >> sum of all old bodies)
            int requestChars = 100000;
            int limitChars = 1000;

            int freed = ToolTrafficBudget.PruneToolBodiesForBudget(messages, requestChars, limitChars, out int prunedCount);

            // Exactly 2 old tool bodies evicted
            Assert.Equal(2, prunedCount);
            Assert.True(ToolTrafficBudget.IsPruned(messages[3].Value<string>("content")));
            Assert.True(ToolTrafficBudget.IsPruned(messages[5].Value<string>("content")));

            // The last (fresh) group bodies are inviolate and byte-for-byte match the pre-call original
            Assert.False(ToolTrafficBudget.IsPruned(messages[7].Value<string>("content")));
            Assert.False(ToolTrafficBudget.IsPruned(messages[8].Value<string>("content")));
            Assert.Equal(original[7].Value<string>("content"), messages[7].Value<string>("content"));
            Assert.Equal(original[8].Value<string>("content"), messages[8].Value<string>("content"));

            // The return value == the exact sum of freed chars
            int expectedFreed = (original[3].Value<string>("content").Length - messages[3].Value<string>("content").Length) +
                                (original[5].Value<string>("content").Length - messages[5].Value<string>("content").Length);
            Assert.Equal(expectedFreed, freed);

            // No message was removed
            Assert.Equal(original.Count, messages.Count);
            AssertToolPairingAndIntegrity(original, messages);
        }

        [Fact]
        public void Normalnyj_Limit_Starye_Vytesnyayutsya_Newest_Celyj()
        {
            var original = CreateRealisticMessages();
            var messages = CloneMessages(original);

            // msg 3: 2000 chars (savings ~1957)
            // msg 5: 2500 chars (savings ~2457)
            // msg 7: 3000 chars (fresh group)
            // Overload 1200 chars: enough to evict msg 3
            int requestChars = 11200;
            int limitChars = 10000;

            int freed = ToolTrafficBudget.PruneToolBodiesForBudget(messages, requestChars, limitChars, out int prunedCount);

            Assert.Equal(1, prunedCount);
            Assert.True(freed >= 1200);

            // The oldest body (msg 3) is evicted
            Assert.True(ToolTrafficBudget.IsPruned(messages[3].Value<string>("content")));

            // Fresher bodies (msg 5 and msg 7) are untouched
            Assert.Equal(original[5].Value<string>("content"), messages[5].Value<string>("content"));
            Assert.Equal(original[7].Value<string>("content"), messages[7].Value<string>("content"));
            Assert.False(ToolTrafficBudget.IsPruned(messages[7].Value<string>("content")));

            AssertToolPairingAndIntegrity(original, messages);
        }

        [Fact]
        public void Osvobozhdaemoe_Chislo_Shoditsya_S_Fakticheskoj_Raznicej_Dlin_Content_Po_Snimku()
        {
            var original = CreateRealisticMessages();
            var snapshotBefore = CloneMessages(original);
            var messages = CloneMessages(original);

            int requestChars = 14500;
            int limitChars = 10000;

            int freed = ToolTrafficBudget.PruneToolBodiesForBudget(messages, requestChars, limitChars, out int prunedCount);

            int actualDiffSum = 0;
            for (int i = 0; i < messages.Count; i++)
            {
                string beforeContent = snapshotBefore[i].Value<string>("content");
                string afterContent = messages[i].Value<string>("content");
                int lenBefore = beforeContent != null ? beforeContent.Length : 0;
                int lenAfter = afterContent != null ? afterContent.Length : 0;
                actualDiffSum += (lenBefore - lenAfter);
            }

            Assert.Equal(actualDiffSum, freed);
            Assert.True(freed > 0);
            AssertToolPairingAndIntegrity(original, messages);
        }

        [Fact]
        public void Povtornyj_Vyzov_Pri_Pereschitannom_Request_I_Pri_Uzhe_Vytesnennyh_Vozvrashchaet_Nol()
        {
            var original = CreateRealisticMessages();
            var messages = CloneMessages(original);

            int requestChars = 14000;
            int limitChars = 10000;

            int freedFirst = ToolTrafficBudget.PruneToolBodiesForBudget(messages, requestChars, limitChars, out int countFirst);
            Assert.True(freedFirst > 0);
            Assert.True(countFirst > 0);

            var snapshotAfterFirst = CloneMessages(messages);

            // Branch 1: recomputed requestChars (reduced by freedFirst)
            int recomputedRequestChars = requestChars - freedFirst;
            int freedSecond = ToolTrafficBudget.PruneToolBodiesForBudget(messages, recomputedRequestChars, limitChars, out int countSecond);
            Assert.Equal(0, freedSecond);
            Assert.Equal(0, countSecond);
            AssertMessagesIdentical(snapshotAfterFirst, messages);

            // Branch 2: with the original requestChars, when all available old bodies are already evicted
            int freedThird = ToolTrafficBudget.PruneToolBodiesForBudget(messages, requestChars, limitChars, out int countThird);
            Assert.Equal(0, freedThird);
            Assert.Equal(0, countThird);
            AssertMessagesIdentical(snapshotAfterFirst, messages);

            AssertToolPairingAndIntegrity(original, messages);
        }

        [Fact]
        public void Net_Assistant_S_ToolCalls_Vse_Tool_Tela_Kandidaty_Na_Vytesnenie()
        {
            var original = new List<JObject>
            {
                new JObject { ["role"] = "system", ["content"] = "System" },
                new JObject { ["role"] = "user", ["content"] = "User" },
                new JObject { ["role"] = "assistant", ["content"] = "No tool calls here" },
                new JObject { ["role"] = "tool", ["tool_call_id"] = "tc1", ["name"] = "get_pawns", ["content"] = new string('X', 2000) },
                new JObject { ["role"] = "tool", ["tool_call_id"] = "tc2", ["name"] = "get_zones", ["content"] = new string('Y', 2000) }
            };
            var messages = CloneMessages(original);

            // When there is no assistant with non-empty tool_calls there is no fresh group (lastToolCallsIndex = messages.Count),
            // so all tool messages are candidates
            int freed = ToolTrafficBudget.PruneToolBodiesForBudget(messages, 20000, 5000, out int prunedCount);
            Assert.Equal(2, prunedCount);
            Assert.True(freed > 0);
            Assert.True(ToolTrafficBudget.IsPruned(messages[3].Value<string>("content")));
            Assert.True(ToolTrafficBudget.IsPruned(messages[4].Value<string>("content")));
        }

        [Fact]
        public void Vozvraschaemoe_Znachenie_Ravno_Summe_Osvobozhdennyh_Simvolov()
        {
            var original = CreateRealisticMessages();
            var messages = CloneMessages(original);

            int requestChars = 20000;
            int limitChars = 5000;

            int freed = ToolTrafficBudget.PruneToolBodiesForBudget(messages, requestChars, limitChars, out int prunedCount);

            int expectedFreed = 0;
            for (int i = 0; i < messages.Count; i++)
            {
                if (messages[i].Value<string>("role") == "tool" && ToolTrafficBudget.IsPruned(messages[i].Value<string>("content")))
                {
                    int origLen = original[i].Value<string>("content").Length;
                    int curLen = messages[i].Value<string>("content").Length;
                    expectedFreed += (origLen - curLen);
                }
            }

            Assert.Equal(expectedFreed, freed);
            AssertToolPairingAndIntegrity(original, messages);
        }

        [Fact]
        public void Povtornyj_Vyzov_Idempotenten_Nichego_Ne_Menyaet_I_Vozvrashchaet_Nol()
        {
            var original = CreateRealisticMessages();
            var messages = CloneMessages(original);

            int freedFirst = ToolTrafficBudget.PruneToolBodiesForBudget(messages, 15000, 10000, out int countFirst);
            Assert.True(freedFirst > 0);
            Assert.True(countFirst > 0);

            var snapshotAfterFirst = CloneMessages(messages);

            // Second call with same parameters
            int freedSecond = ToolTrafficBudget.PruneToolBodiesForBudget(messages, 15000, 10000, out int countSecond);
            Assert.Equal(0, freedSecond);
            Assert.Equal(0, countSecond);
            AssertMessagesIdentical(snapshotAfterFirst, messages);
            AssertToolPairingAndIntegrity(original, messages);
        }

        [Fact]
        public void Pustye_Soobshcheniya_I_Nulevye_Limity_Vozvraschayut_Nol()
        {
            Assert.Equal(0, ToolTrafficBudget.PruneToolBodiesForBudget(null, 1000, 500, out int c1));
            Assert.Equal(0, c1);

            Assert.Equal(0, ToolTrafficBudget.PruneToolBodiesForBudget(new List<JObject>(), 1000, 500, out int c2));
            Assert.Equal(0, c2);

            var list = CreateRealisticMessages();
            Assert.Equal(0, ToolTrafficBudget.PruneToolBodiesForBudget(list, 1000, 0, out int c3));
            Assert.Equal(0, c3);
            Assert.Equal(0, ToolTrafficBudget.PruneToolBodiesForBudget(list, 1000, -100, out int c4));
            Assert.Equal(0, c4);
        }

        /// <summary>
        /// Common verification helper:
        /// 1. Message list count is preserved.
        /// 2. For every assistant tool_call id, exactly one matching role="tool" exists with identical tool_call_id.
        /// 3. All non-tool messages retain their exact properties and values.
        /// 4. All tool messages retain their non-content properties (tool_call_id, name, etc.).
        /// </summary>
        private static void AssertToolPairingAndIntegrity(List<JObject> original, List<JObject> actual)
        {
            Assert.NotNull(actual);
            Assert.Equal(original.Count, actual.Count);

            // Collect all tool calls declared by assistant messages
            var declaredCalls = new List<string>();
            foreach (JObject msg in actual)
            {
                if (msg.Value<string>("role") == "assistant" && msg["tool_calls"] is JArray tcArray)
                {
                    foreach (JToken tc in tcArray)
                    {
                        string callId = tc.Value<string>("id");
                        if (!string.IsNullOrEmpty(callId))
                        {
                            declaredCalls.Add(callId);
                        }
                    }
                }
            }

            // Collect all tool results
            var toolResultCallIds = new List<string>();
            for (int i = 0; i < actual.Count; i++)
            {
                JObject cur = actual[i];
                JObject orig = original[i];

                string curRole = cur.Value<string>("role");
                string origRole = orig.Value<string>("role");
                Assert.Equal(origRole, curRole);

                if (curRole == "tool")
                {
                    string callId = cur.Value<string>("tool_call_id");
                    Assert.False(string.IsNullOrEmpty(callId), $"Tool message at {i} must have valid tool_call_id");
                    Assert.Equal(orig.Value<string>("tool_call_id"), callId);
                    Assert.Equal(orig.Value<string>("name"), cur.Value<string>("name"));
                    toolResultCallIds.Add(callId);
                }
                else
                {
                    Assert.Equal(orig.ToString(Formatting.None), cur.ToString(Formatting.None));
                }
            }

            // Every declared assistant tool_call must have a matching role="tool"
            Assert.Equal(declaredCalls.Count, toolResultCallIds.Count);
            for (int i = 0; i < declaredCalls.Count; i++)
            {
                Assert.Equal(declaredCalls[i], toolResultCallIds[i]);
            }
        }

        private static void AssertMessagesIdentical(List<JObject> expected, List<JObject> actual)
        {
            Assert.Equal(expected.Count, actual.Count);
            for (int i = 0; i < expected.Count; i++)
            {
                Assert.Equal(expected[i].ToString(Formatting.None), actual[i].ToString(Formatting.None));
            }
        }

        private static List<JObject> CloneMessages(List<JObject> list)
        {
            var result = new List<JObject>(list.Count);
            foreach (var item in list)
            {
                result.Add((JObject)item.DeepClone());
            }
            return result;
        }

        private static List<JObject> CreateRealisticMessages()
        {
            return new List<JObject>
            {
                new JObject
                {
                    ["role"] = "system",
                    ["content"] = "You are RimAssistant, colony management assistant."
                },
                new JObject
                {
                    ["role"] = "user",
                    ["content"] = "How is our food and medicine status?"
                },
                new JObject
                {
                    ["role"] = "assistant",
                    ["content"] = null,
                    ["tool_calls"] = new JArray
                    {
                        new JObject
                        {
                            ["id"] = "call_pawns_01",
                            ["type"] = "function",
                            ["function"] = new JObject
                            {
                                ["name"] = "get_pawns",
                                ["arguments"] = "{}"
                            }
                        }
                    }
                },
                new JObject
                {
                    ["role"] = "tool",
                    ["tool_call_id"] = "call_pawns_01",
                    ["name"] = "get_pawns",
                    ["content"] = "{\"success\":true,\"data\":{\"pawns\":[" + new string('A', 1950) + "]},\"errors\":[],\"timestamp\":null}"
                },
                new JObject
                {
                    ["role"] = "assistant",
                    ["content"] = null,
                    ["tool_calls"] = new JArray
                    {
                        new JObject
                        {
                            ["id"] = "call_zones_02",
                            ["type"] = "function",
                            ["function"] = new JObject
                            {
                                ["name"] = "get_zones",
                                ["arguments"] = "{\"map_id\":0}"
                            }
                        }
                    }
                },
                new JObject
                {
                    ["role"] = "tool",
                    ["tool_call_id"] = "call_zones_02",
                    ["name"] = "get_zones",
                    ["content"] = "{\"success\":true,\"data\":{\"zones\":[" + new string('B', 2450) + "]},\"errors\":[],\"timestamp\":null}"
                },
                new JObject
                {
                    ["role"] = "assistant",
                    ["content"] = null,
                    ["tool_calls"] = new JArray
                    {
                        new JObject
                        {
                            ["id"] = "call_storage_03",
                            ["type"] = "function",
                            ["function"] = new JObject
                            {
                                ["name"] = "get_storage_status",
                                ["arguments"] = "{}"
                            }
                        }
                    }
                },
                new JObject
                {
                    ["role"] = "tool",
                    ["tool_call_id"] = "call_storage_03",
                    ["name"] = "get_storage_status",
                    ["content"] = "{\"success\":true,\"data\":{\"items\":[" + new string('C', 2950) + "]},\"errors\":[],\"timestamp\":null}"
                },
                new JObject
                {
                    ["role"] = "assistant",
                    ["content"] = "We have plenty of food and basic medicine stockpiled."
                }
            };
        }
    }
}
