using System;
using System.Linq;
using RimAssistant.Core;
using Xunit;

namespace RimAssistant.Tests
{
    public class ChatBufferTests : IDisposable
    {
        public ChatBufferTests()
        {
            ChatBuffer.Clear();
        }

        public void Dispose()
        {
            ChatBuffer.Clear();
        }

        [Fact]
        public void FillOver500_CappedAt500_OldestDropped()
        {
            ChatBuffer.Clear();

            // Insert 550 entries
            for (int i = 0; i < 550; i++)
            {
                ChatBuffer.Add(new ChatEntry
                {
                    Role = "user",
                    Content = $"chat_msg_{i}"
                });
            }

            var snapshot = ChatBuffer.Snapshot(600);
            Assert.Equal(500, snapshot.Count);

            // Oldest 50 dropped -> first is chat_msg_50
            Assert.Equal("chat_msg_50", snapshot.First().Content);
            // Last is chat_msg_549
            Assert.Equal("chat_msg_549", snapshot.Last().Content);
        }

        [Fact]
        public void Snapshot_PreservesChronologicalOrder()
        {
            ChatBuffer.Clear();

            ChatBuffer.Add(new ChatEntry { Role = "user", Content = "first" });
            ChatBuffer.Add(new ChatEntry { Role = "assistant", Content = "second" });
            ChatBuffer.Add(new ChatEntry { Role = "tool", Content = "third", Tool = "scan_area" });

            var snapshot = ChatBuffer.Snapshot(10);
            Assert.Equal(3, snapshot.Count);
            Assert.Equal("first", snapshot[0].Content);
            Assert.Equal("second", snapshot[1].Content);
            Assert.Equal("third", snapshot[2].Content);
            Assert.Equal("scan_area", snapshot[2].Tool);
        }

        [Fact]
        public void Snapshot_LimitReturnsLastNEntries()
        {
            ChatBuffer.Clear();

            for (int i = 0; i < 20; i++)
            {
                ChatBuffer.Add(new ChatEntry { Role = "user", Content = $"msg_{i}" });
            }

            var snapshot = ChatBuffer.Snapshot(4);
            Assert.Equal(4, snapshot.Count);
            Assert.Equal("msg_16", snapshot[0].Content);
            Assert.Equal("msg_17", snapshot[1].Content);
            Assert.Equal("msg_18", snapshot[2].Content);
            Assert.Equal("msg_19", snapshot[3].Content);
        }

        [Fact]
        public void Snapshot_LimitLessThanOrEqualToZero_DefaultsTo200()
        {
            ChatBuffer.Clear();

            for (int i = 0; i < 220; i++)
            {
                ChatBuffer.Add(new ChatEntry { Role = "user", Content = $"msg_{i}" });
            }

            var snapshotZero = ChatBuffer.Snapshot(0);
            Assert.Equal(200, snapshotZero.Count);
            Assert.Equal("msg_20", snapshotZero.First().Content);
            Assert.Equal("msg_219", snapshotZero.Last().Content);

            var snapshotNegative = ChatBuffer.Snapshot(-5);
            Assert.Equal(200, snapshotNegative.Count);
        }

        [Fact]
        public void Clear_EmptiesTheBuffer()
        {
            ChatBuffer.Clear();

            ChatBuffer.Add(new ChatEntry { Role = "user", Content = "hello" });
            Assert.NotEmpty(ChatBuffer.Snapshot(10));

            ChatBuffer.Clear();
            Assert.Empty(ChatBuffer.Snapshot(10));
        }

        [Fact]
        public void Add_NullEntry_DoesNotThrowOrCorrupt()
        {
            ChatBuffer.Clear();

            ChatBuffer.Add(null);
            Assert.Empty(ChatBuffer.Snapshot(10));

            ChatBuffer.Add(new ChatEntry { Role = "user", Content = "valid" });
            Assert.Single(ChatBuffer.Snapshot(10));
        }
    }
}
