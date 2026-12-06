using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using RimAssistant.Core;
using Xunit;

namespace RimAssistant.Tests
{
    public class ConversationStoreTests : IDisposable
    {
        public ConversationStoreTests()
        {
            ConversationStore.Reset();
            ConversationStore.ErrorLogger = null;
        }

        public void Dispose()
        {
            ConversationStore.Reset();
            ConversationStore.ErrorLogger = null;
        }

        [Fact]
        public void Reset_AlwaysLeavesSingleActiveConversation()
        {
            ConversationStore.Reset();
            var list = ConversationStore.List();

            Assert.Single(list);
            Assert.NotNull(ConversationStore.ActiveId);
            Assert.Equal(list[0].Id, ConversationStore.ActiveId);
            Assert.Empty(list[0].Messages);
        }

        [Fact]
        public void Create_AddsConversation_ActiveRemainsUntilSelected()
        {
            ConversationStore.Reset();
            string initialActive = ConversationStore.ActiveId;

            var newConv = ConversationStore.Create("New Thread");
            Assert.NotNull(newConv);
            Assert.False(string.IsNullOrEmpty(newConv.Id));
            Assert.Equal("New Thread", newConv.Title);

            // Active should remain the initial conversation
            Assert.Equal(initialActive, ConversationStore.ActiveId);

            // Once selected, active changes
            bool selected = ConversationStore.Select(newConv.Id);
            Assert.True(selected);
            Assert.Equal(newConv.Id, ConversationStore.ActiveId);
        }

        [Fact]
        public void List_ReturnsConversationsOrderedByCreatedUtc()
        {
            ConversationStore.Reset();
            var conv1 = ConversationStore.Create("A");
            var conv2 = ConversationStore.Create("B");

            var list = ConversationStore.List();
            Assert.True(list.Count >= 2);

            for (int i = 0; i < list.Count - 1; i++)
            {
                Assert.True(list[i].CreatedUtc <= list[i + 1].CreatedUtc);
            }
        }

        [Fact]
        public void Select_UnknownOrNullId_ReturnsFalse()
        {
            ConversationStore.Reset();
            string active = ConversationStore.ActiveId;

            Assert.False(ConversationStore.Select("non_existent_id"));
            Assert.False(ConversationStore.Select(null));
            Assert.False(ConversationStore.Select(string.Empty));
            Assert.Equal(active, ConversationStore.ActiveId);
        }

        [Fact]
        public void Delete_ActiveConversation_SwitchesToFreshestRemaining()
        {
            ConversationStore.Reset();
            var conv1 = ConversationStore.Create("Conv1");
            var conv2 = ConversationStore.Create("Conv2");
            var conv3 = ConversationStore.Create("Conv3");

            ConversationStore.Select(conv2.Id);
            Assert.Equal(conv2.Id, ConversationStore.ActiveId);

            bool deleted = ConversationStore.Delete(conv2.Id);
            Assert.True(deleted);

            // Active should switch to freshest remaining (conv3)
            Assert.Equal(conv3.Id, ConversationStore.ActiveId);
            Assert.Null(ConversationStore.Get(conv2.Id));
        }

        [Fact]
        public void Delete_LastConversation_AutoCreatesNewActiveConversation()
        {
            ConversationStore.Reset();
            var existing = ConversationStore.List();
            foreach (var c in existing)
            {
                ConversationStore.Delete(c.Id);
            }

            var listAfter = ConversationStore.List();
            Assert.Single(listAfter);
            Assert.NotNull(ConversationStore.ActiveId);
            Assert.Equal(listAfter[0].Id, ConversationStore.ActiveId);
        }

        [Fact]
        public void Delete_UnknownOrNullId_ReturnsFalse()
        {
            ConversationStore.Reset();
            Assert.False(ConversationStore.Delete("missing_id"));
            Assert.False(ConversationStore.Delete(null));
            Assert.False(ConversationStore.Delete(string.Empty));
        }

        [Fact]
        public void Rename_ExistingConversation_UpdatesTitle()
        {
            ConversationStore.Reset();
            var conv = ConversationStore.Create("Old Title");

            bool ok = ConversationStore.Rename(conv.Id, "Updated Title");
            Assert.True(ok);

            var retrieved = ConversationStore.Get(conv.Id);
            Assert.Equal("Updated Title", retrieved.Title);
        }

        [Fact]
        public void Rename_UnknownOrNullId_ReturnsFalse()
        {
            ConversationStore.Reset();
            Assert.False(ConversationStore.Rename("missing_id", "Title"));
            Assert.False(ConversationStore.Rename(null, "Title"));
            Assert.False(ConversationStore.Rename(string.Empty, "Title"));
        }

        [Fact]
        public void Rename_NullOrWhitespaceTitle_AcceptedAndNormalizes()
        {
            ConversationStore.Reset();
            var conv = ConversationStore.Create("Original");

            bool okNull = ConversationStore.Rename(conv.Id, null);
            Assert.True(okNull);
            Assert.Equal(string.Empty, ConversationStore.Get(conv.Id).Title);

            bool okWs = ConversationStore.Rename(conv.Id, "   ");
            Assert.True(okWs);
            Assert.Equal("   ", ConversationStore.Get(conv.Id).Title);
        }

        [Fact]
        public void Append_RingBuffer500_DropsOldest_KeepsNeighborIntact()
        {
            ConversationStore.Reset();
            var convA = ConversationStore.Create("Conv A");
            var convB = ConversationStore.Create("Conv B");

            // Append 501 messages to convA
            for (int i = 0; i < 501; i++)
            {
                ConversationStore.Append(convA.Id, new ChatEntry
                {
                    Role = "user",
                    Content = $"a_msg_{i}"
                });
            }

            // Append 1 message to convB
            ConversationStore.Append(convB.Id, new ChatEntry
            {
                Role = "user",
                Content = "b_msg_only"
            });

            var snapshotA = ConversationStore.Snapshot(convA.Id, 600);
            Assert.Equal(500, snapshotA.Count);
            // msg_0 dropped -> first is msg_1, last is msg_500
            Assert.Equal("a_msg_1", snapshotA.First().Content);
            Assert.Equal("a_msg_500", snapshotA.Last().Content);

            var snapshotB = ConversationStore.Snapshot(convB.Id, 600);
            Assert.Single(snapshotB);
            Assert.Equal("b_msg_only", snapshotB[0].Content);
        }

        [Fact]
        public void Append_LazyTitleFromFirstUserMessage_TruncatesProperly()
        {
            ConversationStore.Reset();
            var conv = ConversationStore.Create(string.Empty);

            ConversationStore.Append(conv.Id, new ChatEntry
            {
                Role = "user",
                Content = "Build wooden wall around the colony fields please"
            });

            var updated = ConversationStore.Get(conv.Id);
            Assert.NotEmpty(updated.Title);
            Assert.EndsWith("...", updated.Title);
            Assert.True(updated.Title.Length <= 43);

            // Subsequent user message should not overwrite the title
            ConversationStore.Append(conv.Id, new ChatEntry
            {
                Role = "user",
                Content = "Second prompt"
            });

            Assert.Equal(updated.Title, ConversationStore.Get(conv.Id).Title);
        }

        [Fact]
        public void GenerateTitle_ShortText_DoesNotAddEllipsis()
        {
            string shortText = "Check colony status";
            string title = ConversationStore.GenerateTitle(shortText);
            Assert.Equal("Check colony status", title);
        }

        [Fact]
        public void GenerateTitle_LongText_CutsOnWordBoundaryWithEllipsis()
        {
            string longText = "This is a very long instruction that definitely exceeds forty characters in total length";
            string title = ConversationStore.GenerateTitle(longText);

            Assert.EndsWith("...", title);
            Assert.True(title.Length <= 43);
            Assert.False(title.StartsWith(" "));
        }

        [Fact]
        public void GenerateTitle_EmptyOrWhitespace_ReturnsEmpty()
        {
            Assert.Equal(string.Empty, ConversationStore.GenerateTitle(null));
            Assert.Equal(string.Empty, ConversationStore.GenerateTitle("   "));
        }

        [Fact]
        public void Clear_ClearsOnlySpecifiedConversation()
        {
            ConversationStore.Reset();
            var convA = ConversationStore.Create("A");
            var convB = ConversationStore.Create("B");

            ConversationStore.Append(convA.Id, new ChatEntry { Role = "user", Content = "a1" });
            ConversationStore.Append(convA.Id, new ChatEntry { Role = "user", Content = "a2" });
            ConversationStore.Append(convB.Id, new ChatEntry { Role = "user", Content = "b1" });

            ConversationStore.Clear(convA.Id);

            Assert.Empty(ConversationStore.Snapshot(convA.Id, 10));
            Assert.Single(ConversationStore.Snapshot(convB.Id, 10));
        }

        [Fact]
        public void ClearActive_ClearsOnlyActiveConversation()
        {
            ConversationStore.Reset();
            var conv1 = ConversationStore.Create("1");
            var conv2 = ConversationStore.Create("2");

            ConversationStore.Select(conv1.Id);
            ConversationStore.AppendToActive(new ChatEntry { Role = "user", Content = "c1" });
            ConversationStore.Append(conv2.Id, new ChatEntry { Role = "user", Content = "c2" });

            ConversationStore.ClearActive();

            Assert.Empty(ConversationStore.Snapshot(conv1.Id, 10));
            Assert.Single(ConversationStore.Snapshot(conv2.Id, 10));
        }

        [Fact]
        public async Task ConcurrentAppend_EightThreads_NoLossOrException()
        {
            ConversationStore.Reset();
            var conv = ConversationStore.Create("Concurrent");
            const int threadCount = 8;
            const int perThread = 50; // Total 400 <= 500 max

            var tasks = new Task[threadCount];
            for (int t = 0; t < threadCount; t++)
            {
                int threadId = t;
                tasks[t] = Task.Run(() =>
                {
                    for (int i = 0; i < perThread; i++)
                    {
                        ConversationStore.Append(conv.Id, new ChatEntry
                        {
                            Role = "user",
                            Content = $"t{threadId}_m{i}"
                        });
                    }
                });
            }

            await Task.WhenAll(tasks);

            var snapshot = ConversationStore.Snapshot(conv.Id, 500);
            Assert.Equal(threadCount * perThread, snapshot.Count);
        }

        [Fact]
        public void Snapshot_LimitLessThanOrEqualToZero_DefaultsTo200()
        {
            ConversationStore.Reset();
            var conv = ConversationStore.Create("SnapshotTest");

            for (int i = 0; i < 250; i++)
            {
                ConversationStore.Append(conv.Id, new ChatEntry { Role = "user", Content = $"msg_{i}" });
            }

            var snapshotZero = ConversationStore.Snapshot(conv.Id, 0);
            Assert.Equal(200, snapshotZero.Count);

            var snapshotNeg = ConversationStore.Snapshot(conv.Id, -10);
            Assert.Equal(200, snapshotNeg.Count);
        }

        [Fact]
        public void Snapshot_UnknownConversation_ReturnsEmptyList()
        {
            ConversationStore.Reset();
            var list = ConversationStore.Snapshot("non_existent_conv_id", 100);
            Assert.NotNull(list);
            Assert.Empty(list);
        }

        [Fact]
        public void SnapshotAll_DeepCopiesMessages_LiveMutationNotVisible()
        {
            ConversationStore.Reset();
            var conv = ConversationStore.Create("SaveRace");
            ConversationStore.Append(conv.Id, new ChatEntry
            {
                Role = "assistant",
                Content = "answer",
                ToolCalls = new List<string> { "tool_line_1" }
            });

            var copies = ConversationStore.SnapshotAll();
            // Reset() seeds one empty active conversation plus the created one.
            Assert.Equal(2, copies.Count);
            var copy = copies.Single(c => c.Id == conv.Id);
            Assert.Single(copy.Messages);
            Assert.Equal("answer", copy.Messages[0].Content);

            // Mutating the live store after the snapshot must not affect the copy
            // (this is what made mid-save serialization race with the agent loop).
            ConversationStore.Append(conv.Id, new ChatEntry { Role = "user", Content = "next" });
            conv.Messages[0].Content = "mutated";
            copy.Messages[0].ToolCalls.Add("tool_line_2");

            Assert.Single(copy.Messages);
            Assert.Equal("answer", copy.Messages[0].Content);
            Assert.Equal(2, copy.Messages[0].ToolCalls.Count); // clone grew, live list must not

            var live = ConversationStore.Get(conv.Id);
            Assert.Equal(2, live.Messages.Count);
            Assert.Single(live.Messages[0].ToolCalls);
        }

        [Fact]
        public void SnapshotAll_CopiesEveryConversation_OrderedByCreatedUtc()
        {
            ConversationStore.Reset();
            var first = ConversationStore.Create("first");
            var second = ConversationStore.Create("second");

            var all = ConversationStore.SnapshotAll();
            // Reset() seeds one empty active conversation plus the two created ones.
            Assert.Equal(3, all.Count);
            Assert.Equal(first.Id, all[1].Id);
            Assert.Equal(second.Id, all[2].Id);
            Assert.All(all, c => Assert.NotSame(ConversationStore.Get(c.Id), c));
        }

        [Fact]
        public void Reset_WhenStoreHasPopulatedConversations_LeavesSingleEmptyActiveConversation()
        {
            ConversationStore.Reset();
            var conv1 = ConversationStore.Create("Thread 1");
            var conv2 = ConversationStore.Create("Thread 2");
            ConversationStore.Append(conv1.Id, new ChatEntry { Role = "user", Content = "Hello thread 1" });
            ConversationStore.Append(conv2.Id, new ChatEntry { Role = "assistant", Content = "Response thread 2" });
            ConversationStore.Select(conv2.Id);

            Assert.True(ConversationStore.List().Count >= 2);

            ConversationStore.Reset();

            var list = ConversationStore.List();
            Assert.Single(list);
            Assert.NotNull(ConversationStore.ActiveId);
            Assert.Equal(list[0].Id, ConversationStore.ActiveId);
            Assert.Empty(list[0].Messages);
            Assert.Equal(string.Empty, list[0].Title);
        }

        [Fact]
        public void Load_RestoresConversationsAndActiveId_SimulatingSaveLoadRoundtrip()
        {
            ConversationStore.Reset();
            var convA = ConversationStore.Create("Colony Alpha");
            var convB = ConversationStore.Create("Colony Beta");

            ConversationStore.Append(convA.Id, new ChatEntry { Role = "user", Content = "Alpha user message" });
            ConversationStore.Append(convA.Id, new ChatEntry { Role = "assistant", Content = "Alpha assistant reply" });
            ConversationStore.Append(convB.Id, new ChatEntry { Role = "user", Content = "Beta user message" });

            ConversationStore.Select(convB.Id);
            string savedActiveId = ConversationStore.ActiveId;
            Assert.Equal(convB.Id, savedActiveId);

            // Simulate save: deep snapshot of all conversations
            var savedSnapshot = ConversationStore.SnapshotAll();

            // Simulate store reset (e.g. between world loads or fresh state)
            ConversationStore.Reset();
            Assert.NotEqual(savedActiveId, ConversationStore.ActiveId);

            // Simulate load: restore from snapshot and active id
            ConversationStore.Load(savedSnapshot, savedActiveId);

            Assert.Equal(savedActiveId, ConversationStore.ActiveId);
            var restoredList = ConversationStore.List();
            Assert.Equal(savedSnapshot.Count, restoredList.Count);

            foreach (var original in savedSnapshot)
            {
                var restored = ConversationStore.Get(original.Id);
                Assert.NotNull(restored);
                Assert.Equal(original.Title, restored.Title);
                Assert.Equal(original.Messages.Count, restored.Messages.Count);
                for (int i = 0; i < original.Messages.Count; i++)
                {
                    Assert.Equal(original.Messages[i].Role, restored.Messages[i].Role);
                    Assert.Equal(original.Messages[i].Content, restored.Messages[i].Content);
                }
            }
        }

        [Fact]
        public void Load_EmptyCollectionOrNull_LeavesSingleEmptyActiveConversation()
        {
            // Case 1: empty collection
            ConversationStore.Load(new List<Conversation>());
            var listEmpty = ConversationStore.List();
            Assert.Single(listEmpty);
            Assert.NotNull(ConversationStore.ActiveId);
            Assert.Equal(listEmpty[0].Id, ConversationStore.ActiveId);
            Assert.Empty(listEmpty[0].Messages);

            // Case 2: null
            ConversationStore.Load(null);
            var listNull = ConversationStore.List();
            Assert.Single(listNull);
            Assert.NotNull(ConversationStore.ActiveId);
            Assert.Equal(listNull[0].Id, ConversationStore.ActiveId);
            Assert.Empty(listNull[0].Messages);
        }

        [Fact]
        public void ConversationGameComponent_SourceGate_StartedNewGameResetsConversations_AndNoOtherLifecycleCallsReset()
        {
            string path = Path.Combine(FindRepoDir(), "Source", "Core", "ConversationGameComponent.cs");
            Assert.True(File.Exists(path), $"ConversationGameComponent.cs must exist at {path}");
            string content = File.ReadAllText(path);

            // 1. StartedNewGame must be overridden
            Assert.Contains("override void StartedNewGame", content);

            // 2. Extract StartedNewGame method body and verify ConversationStore.Reset() is called inside it
            int startedIdx = content.IndexOf("StartedNewGame", StringComparison.Ordinal);
            Assert.True(startedIdx >= 0, "StartedNewGame must be present");
            int openBrace = content.IndexOf('{', startedIdx);
            Assert.True(openBrace >= 0);
            int closeBrace = content.IndexOf('}', openBrace);
            Assert.True(closeBrace >= 0);
            string startedBody = content.Substring(openBrace, closeBrace - openBrace + 1);

            Assert.Contains("base.StartedNewGame();", startedBody);
            Assert.Contains("ConversationStore.Reset();", startedBody);
            Assert.Contains("Log.Message(\"[RimAssistant] New game: conversations reset.\");", startedBody);

            // 3. Verify ConversationStore.Reset() is called ONLY once in the entire file, strictly inside StartedNewGame
            var regex = new Regex(@"ConversationStore\.Reset\s*\(");
            var matches = regex.Matches(content);
            Assert.Single(matches);
            Assert.True(matches[0].Index > openBrace && matches[0].Index < closeBrace,
                "ConversationStore.Reset() must only be called inside StartedNewGame()");

            // 4. Ensure other lifecycle methods (LoadedGame, FinalizeInit, GameComponentTick, GameComponentUpdate)
            // either do not exist or do not call ConversationStore.Reset()
            string[] otherLifecycles = { "LoadedGame", "FinalizeInit", "GameComponentTick", "GameComponentUpdate" };
            foreach (string lifecycle in otherLifecycles)
            {
                int methodIdx = content.IndexOf(lifecycle, StringComparison.Ordinal);
                if (methodIdx >= 0)
                {
                    int mOpen = content.IndexOf('{', methodIdx);
                    int mClose = content.IndexOf('}', mOpen);
                    string mBody = content.Substring(mOpen, mClose - mOpen + 1);
                    Assert.DoesNotContain("ConversationStore.Reset", mBody);
                }
            }
        }

        [Fact]
        public void Append_NonExistentId_ReturnsFalse_AndCallsErrorLogger()
        {
            var logged = new List<string>();
            ConversationStore.ErrorLogger = msg => logged.Add(msg);

            var entry = new ChatEntry { Role = "user", Content = "dropped msg" };
            bool resMissing = ConversationStore.Append("non_existent_id", entry);
            Assert.False(resMissing);
            Assert.Single(logged);
            Assert.Contains("conversation append dropped: conversation non_existent_id not found (role=user)", logged[0]);

            // Existing conversation: returns true, ErrorLogger not called
            var conv = ConversationStore.Create("existing");
            logged.Clear();
            bool resOk = ConversationStore.Append(conv.Id, new ChatEntry { Role = "assistant", Content = "ok msg" });
            Assert.True(resOk);
            Assert.Empty(logged);

            // Null entry: returns false, no logger call
            logged.Clear();
            Assert.False(ConversationStore.Append(conv.Id, null));
            Assert.Empty(logged);

            // Null or empty convId with valid entry: returns false and logs
            logged.Clear();
            Assert.False(ConversationStore.Append(null, entry));
            Assert.Single(logged);
            Assert.Contains("conversation append dropped: conversation  not found (role=user)", logged[0]);

            // AppendToActive / ChatBuffer facades
            logged.Clear();
            Assert.False(ConversationStore.AppendToActive(null));
            Assert.False(ChatBuffer.Append(null));
            Assert.False(ChatBuffer.Add(null));
            Assert.True(ChatBuffer.Append(new ChatEntry { Role = "user", Content = "via ChatBuffer.Append" }));
            Assert.True(ChatBuffer.Add(new ChatEntry { Role = "assistant", Content = "via ChatBuffer.Add" }));
            Assert.Empty(logged);
        }

        [Fact]
        public void List_And_Snapshot_ReturnDeepCopies_MutationDoesNotAffectStore()
        {
            var conv = ConversationStore.Create("StoreIsolation");
            ConversationStore.Append(conv.Id, new ChatEntry
            {
                Role = "user",
                Content = "initial text",
                ToolCalls = new List<string> { "scan_area(1, 2)" }
            });

            // 1. List() isolation: mutating list or conversation title/messages in it doesn't leak into store
            var list = ConversationStore.List();
            var targetInList = list.First(c => c.Id == conv.Id);
            targetInList.Title = "MutatedTitleInList";
            targetInList.Messages.Clear();

            var freshList = ConversationStore.List();
            var freshTarget = freshList.First(c => c.Id == conv.Id);
            Assert.Equal("StoreIsolation", freshTarget.Title);
            Assert.Single(freshTarget.Messages);

            // 2. Snapshot() isolation: mutating returned entries does not mutate internal store entries
            var snap1 = ConversationStore.Snapshot(conv.Id, 10);
            Assert.Single(snap1);
            snap1[0].Content = "HackedContent";
            snap1[0].ToolCalls.Add("injected_tool_call");
            snap1.Clear();

            var snap2 = ConversationStore.Snapshot(conv.Id, 10);
            Assert.Single(snap2);
            Assert.Equal("initial text", snap2[0].Content);
            Assert.Single(snap2[0].ToolCalls);
            Assert.Equal("scan_area(1, 2)", snap2[0].ToolCalls[0]);
        }

        [Fact]
        public void MaxConversations_LimitEnforced_TryCreateAndCreate_RecoversOnDelete()
        {
            ConversationStore.Reset();
            Assert.Single(ConversationStore.List());

            // Fill up to MaxConversations (50)
            for (int i = 1; i < ConversationStore.MaxConversations; i++)
            {
                var created = ConversationStore.Create($"conv_{i}");
                Assert.NotNull(created);
            }

            Assert.Equal(ConversationStore.MaxConversations, ConversationStore.List().Count);

            // 51st TryCreate fails with limit error message
            var overflow = ConversationStore.TryCreate("overflow", out string error);
            Assert.Null(overflow);
            Assert.Equal("conversation limit reached (max 50)", error);

            // 51st Create wrapper returns null
            var overflowCreate = ConversationStore.Create("overflow_wrapper");
            Assert.Null(overflowCreate);

            Assert.Equal(ConversationStore.MaxConversations, ConversationStore.List().Count);

            // Delete one conversation: count drops to 49
            var toDelete = ConversationStore.List().First();
            bool deleted = ConversationStore.Delete(toDelete.Id);
            Assert.True(deleted);
            Assert.Equal(ConversationStore.MaxConversations - 1, ConversationStore.List().Count);

            // Now TryCreate succeeds again
            var recovered = ConversationStore.TryCreate("recovered", out string recoveredError);
            Assert.NotNull(recovered);
            Assert.Null(recoveredError);
            Assert.Equal(ConversationStore.MaxConversations, ConversationStore.List().Count);
        }

        [Fact]
        public void Append_ReturnsBool_PreservesRingBufferAndTitleGeneration()
        {
            var conv = ConversationStore.Create(string.Empty);

            // Title generation: first user message auto-generates title
            bool appended1 = ConversationStore.Append(conv.Id, new ChatEntry
            {
                Role = "user",
                Content = "Construct solar generator near storage"
            });
            Assert.True(appended1);

            var storedConv = ConversationStore.Get(conv.Id);
            Assert.Equal("Construct solar generator near storage", storedConv.Title);

            // Subsequent user message does NOT overwrite title
            bool appended2 = ConversationStore.Append(conv.Id, new ChatEntry
            {
                Role = "user",
                Content = "Second user message"
            });
            Assert.True(appended2);
            Assert.Equal("Construct solar generator near storage", storedConv.Title);

            // Ring buffer capacity: 500 entries limit
            ConversationStore.Clear(conv.Id);
            for (int i = 0; i < 505; i++)
            {
                bool ok = ConversationStore.Append(conv.Id, new ChatEntry
                {
                    Role = "user",
                    Content = $"entry_{i}"
                });
                Assert.True(ok);
            }

            var snapshot = ConversationStore.Snapshot(conv.Id, 600);
            Assert.Equal(ConversationStore.MaxEntriesPerConversation, snapshot.Count);
            Assert.Equal("entry_5", snapshot[0].Content);
            Assert.Equal("entry_504", snapshot[499].Content);
        }

        [Fact]
        public void SourceGate_ConversationLossAndPersistedContracts()
        {
            string repoDir = FindRepoDir();

            // 1. AgentHttpServer.cs: contains conversation_persisted in /chat response and 400 rejection for limit
            string serverSrc = File.ReadAllText(Path.Combine(repoDir, "Source", "Core", "AgentHttpServer.cs"));
            Assert.Contains("conversation_persisted = AgentLoop.LastTurnPersisted", serverSrc);
            Assert.Contains("ConversationStore.TryCreate(title, out string error)", serverSrc);
            Assert.Contains("validation: {error}", serverSrc);

            // 2. AgentLoop.cs: contains LastTurnPersisted and AgentLog.Error("agent_error" with turn not persisted
            string loopSrc = File.ReadAllText(Path.Combine(repoDir, "Source", "Agent", "AgentLoop.cs"));
            Assert.Contains("LastTurnPersisted", loopSrc);
            Assert.Contains("turn not persisted: conversation", loopSrc);

            // 3. ConversationStore.cs: does NOT have Append(Conversation overload
            string storeSrc = File.ReadAllText(Path.Combine(repoDir, "Source", "Core", "ConversationStore.cs"));
            Assert.DoesNotContain("Append(Conversation ", storeSrc);
            Assert.DoesNotContain("Append(Conversation conv", storeSrc);
            Assert.Contains("public const int MaxConversations = 50;", storeSrc);
            Assert.Contains("public static Action<string> ErrorLogger;", storeSrc);
            Assert.Contains("Live handle, only for the UI thread; hand out Snapshot*", storeSrc);

            // 4. RimAssistant_Mod.cs: wires ErrorLogger to both Log.Warning and AgentLog.Error("conversation_lost"
            string modSrc = File.ReadAllText(Path.Combine(repoDir, "Source", "RimAssistant_Mod.cs"));
            Assert.Contains("ConversationStore.ErrorLogger", modSrc);
            Assert.Contains("AgentLog.Error(\"conversation_lost\"", modSrc);
            Assert.Contains("Log.Warning(", modSrc);
        }

        [Fact]
        public void SetSummary_And_GetSummary_PersistAcrossSerializeDeserialize()
        {
            ConversationStore.Reset();
            var conv = ConversationStore.Create("Summary test");
            Assert.Null(ConversationStore.GetSummary(conv.Id));

            Assert.True(ConversationStore.SetSummary(conv.Id, "Colonists built a kitchen."));
            Assert.Equal("Colonists built a kitchen.", ConversationStore.GetSummary(conv.Id));

            string json = Newtonsoft.Json.JsonConvert.SerializeObject(new[] { ConversationStore.Get(conv.Id) });
            ConversationStore.Reset();
            var restored = Newtonsoft.Json.JsonConvert.DeserializeObject<List<Conversation>>(json);
            ConversationStore.Load(restored, conv.Id);

            Assert.Equal("Colonists built a kitchen.", ConversationStore.GetSummary(conv.Id));
        }

        [Fact]
        public void Summary_And_WorkingNotes_Survive_SnapshotAll_And_Serialize()
        {
            ConversationStore.Reset();
            var conv = ConversationStore.Create("Notes test");
            Assert.Equal(string.Empty, ConversationStore.GetWorkingNotes(conv.Id));

            Assert.True(ConversationStore.SetSummary(conv.Id, "Built kitchen and barracks."));
            Assert.True(ConversationStore.SetWorkingNotes(conv.Id, "Kitchen zone at (12,18)."));

            var snapshot = ConversationStore.SnapshotAll();
            var cloned = snapshot.Find(c => c.Id == conv.Id);
            Assert.NotNull(cloned);
            Assert.Equal("Built kitchen and barracks.", cloned.Summary);
            Assert.Equal("Kitchen zone at (12,18).", cloned.WorkingNotes);

            string json = Newtonsoft.Json.JsonConvert.SerializeObject(snapshot);
            ConversationStore.Reset();
            var restored = Newtonsoft.Json.JsonConvert.DeserializeObject<List<Conversation>>(json);
            ConversationStore.Load(restored, conv.Id);

            Assert.Equal("Built kitchen and barracks.", ConversationStore.GetSummary(conv.Id));
            Assert.Equal("Kitchen zone at (12,18).", ConversationStore.GetWorkingNotes(conv.Id));
        }

        [Fact]
        public void OnInvalidated_Fires_On_Clear_Delete_Load_And_Reset()
        {
            var events = new List<string>();
            Action<string> prev = ConversationStore.OnInvalidated;
            ConversationStore.OnInvalidated = id => events.Add(id ?? "<ALL>");
            try
            {
                ConversationStore.Reset();
                var c1 = ConversationStore.Create("C1");
                var c2 = ConversationStore.Create("C2");
                events.Clear();

                ConversationStore.Clear(c1.Id);
                Assert.True(ConversationStore.Delete(c2.Id));
                ConversationStore.Reset();
                ConversationStore.Load(null);

                Assert.Equal(new[] { c1.Id, c2.Id, "<ALL>", "<ALL>" }, events);
            }
            finally
            {
                ConversationStore.OnInvalidated = prev;
            }
        }

        private static string FindRepoDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "Source")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "Templates")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Repo directory not found from " + AppContext.BaseDirectory);
        }
    }
}
