using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Units ON THE CLASS ITSELF <see cref="AgentLog"/> / <see cref="AgentLogEntry"/> — the production files
    /// are linked into the test project (Source/Core/AgentLog.cs, Source/Core/AgentLogEntry.cs
    /// Verse-free, verified by grep), so real behavior is checked here, not the source text.
    ///
    /// Caught defect (batch 14): GET /api/v1/logs returned only <c>entries</c> from a ring
    /// buffer of 500 records. Over a suite 400+ records of only <c>tool_call</c> accumulate, the beginning
    /// of the run is evicted, and the gate "/logs without errors" was falsely green: the caller could not
    /// know that it is looking only at the tail.
    ///
    /// All checks — by counter DELTAS (TotalLogged/LastSeq are monotonic for the whole process session and
    /// are not reset by <c>Clear()</c>), so the tests are stable to run order and to parallel
    /// writers; after itself the test leaves an empty ring (Dispose → Clear).
    /// </summary>
    public class AgentLogHonestyTests : IDisposable
    {
        /// <summary>A unique details marker, so as never to compare with other people's records.</summary>
        private readonly string _m = "hl_" + Guid.NewGuid().ToString("N") + "_";

        public AgentLogHonestyTests()
        {
            AgentLog.Clear();
        }

        public void Dispose()
        {
            AgentLog.Clear();
        }

        // ---------------------------------------------------------------- capacity

        [Fact]
        public void Capacity_ReportsActualRingCapacity_TwoThousand()
        {
            Assert.Equal(2000, AgentLog.Capacity);
            Assert.Equal(2000, AgentLog.MaxEntries);
            Assert.Equal(AgentLog.MaxEntries, AgentLog.Capacity);
        }

        [Fact]
        public void Overflow_DropsOldestButTotalLoggedKeepsGrowing()
        {
            long totalBefore = AgentLog.TotalLogged;
            int writes = AgentLog.Capacity + 100;

            for (int i = 0; i < writes; i++)
            {
                AgentLog.Info("ovf", _m + i);
            }

            // The counter grew by all records, including the evicted ones.
            Assert.Equal(writes, AgentLog.TotalLogged - totalBefore);

            var snapshot = AgentLog.Snapshot(writes + 1000);
            Assert.Equal(AgentLog.Capacity, snapshot.Count);
            // Exactly the oldest are evicted: the tail starts with record #100 and ends with the last one.
            Assert.Equal(_m + 100, snapshot.First().Detail);
            Assert.Equal(_m + (writes - 1), snapshot.Last().Detail);
        }

        [Fact]
        public void Snapshot_LimitAboveCapacity_ReturnsWholeRingOnly()
        {
            for (int i = 0; i < AgentLog.Capacity + 5; i++)
            {
                AgentLog.Info("cap", _m + i);
            }

            var wholeRing = AgentLog.Snapshot(AgentLog.Capacity);
            var oversize = AgentLog.Snapshot(AgentLog.Capacity * 3);

            Assert.Equal(AgentLog.Capacity, wholeRing.Count);
            Assert.Equal(wholeRing.Count, oversize.Count);
            Assert.Equal(wholeRing.Select(e => e.Seq).ToArray(), oversize.Select(e => e.Seq).ToArray());
        }

        [Fact]
        public void SnapshotPayload_LimitAboveCapacityEqualsWholeRing_AndIsClampedToCapacity()
        {
            for (int i = 0; i < AgentLog.Capacity + 7; i++)
            {
                AgentLog.Info("clamp", _m + i);
            }

            var whole = AgentLog.SnapshotPayload(AgentLog.Capacity);
            var oversize = AgentLog.SnapshotPayload(AgentLog.Capacity + 5000);

            Assert.Equal(AgentLog.Capacity, whole.Capacity);
            Assert.Equal(AgentLog.Capacity, oversize.Returned);
            Assert.Equal(whole.Returned, oversize.Returned);
            Assert.Equal(whole.Entries.Select(e => e.Seq).ToArray(), oversize.Entries.Select(e => e.Seq).ToArray());
        }

        [Fact]
        public void SnapshotPayload_NonPositiveLimit_FallsBackToDefaultFifty()
        {
            for (int i = 0; i < 60; i++)
            {
                AgentLog.Info("def", _m + i);
            }

            Assert.Equal(AgentLog.DefaultLimit, 50);
            Assert.Equal(50, AgentLog.SnapshotPayload(0).Returned);
            Assert.Equal(50, AgentLog.SnapshotPayload(-25).Returned);
            Assert.Equal(_m + 10, AgentLog.SnapshotPayload(0).Entries.First().Detail);
            Assert.Equal(_m + 59, AgentLog.SnapshotPayload(-25).Entries.Last().Detail);
        }

        // ---------------------------------------------------------------- Seq

        [Fact]
        public void Seq_StrictlyIncreasingAndGaplessInSnapshot()
        {
            for (int i = 0; i < 300; i++)
            {
                AgentLog.Info("seq", _m + i);
            }

            var snapshot = AgentLog.Snapshot(500);
            Assert.Equal(300, snapshot.Count);

            for (int i = 1; i < snapshot.Count; i++)
            {
                Assert.True(snapshot[i].Seq > snapshot[i - 1].Seq,
                    $"seq must strictly increase: {snapshot[i - 1].Seq} -> {snapshot[i].Seq}");
                Assert.Equal(snapshot[i - 1].Seq + 1, snapshot[i].Seq);
            }
        }

        [Fact]
        public void Seq_AfterOverflow_AdmitsExactlyHowManyEntriesWereEvicted()
        {
            long seqBefore = AgentLog.LastSeq;
            int writes = AgentLog.Capacity + 123;

            for (int i = 0; i < writes; i++)
            {
                AgentLog.Info("seqovf", _m + i);
            }

            var snapshot = AgentLog.Snapshot(writes + 10);
            Assert.Equal(AgentLog.Capacity, snapshot.Count);

            // There are no holes inside the tail: seq go consecutively, and the oldest writes-Capacity records left the ring.
            Assert.Equal(seqBefore + 1 + (writes - AgentLog.Capacity), snapshot[0].Seq);
            for (int i = 1; i < snapshot.Count; i++)
            {
                Assert.Equal(snapshot[i - 1].Seq + 1, snapshot[i].Seq);
            }

            // The first visible record is not the very first of the session: by seq one reads how much left.
            Assert.True(snapshot[0].Seq > seqBefore + 1);
            Assert.Equal(AgentLog.LastSeq - AgentLog.Capacity + 1, snapshot[0].Seq);
            Assert.Equal(AgentLog.LastSeq, snapshot.Last().Seq);
        }

        [Fact]
        public void Seq_And_TotalLogged_GaplessUnderConcurrentWriters()
        {
            const int writers = 8;
            const int perWriter = 50;
            long totalBefore = AgentLog.TotalLogged;

            Parallel.For(0, writers, w =>
            {
                for (int i = 0; i < perWriter; i++)
                {
                    AgentLog.Info("conc", _m + w + "_" + i);
                }
            });

            int expected = writers * perWriter;
            Assert.Equal(expected, AgentLog.TotalLogged - totalBefore);

            var snapshot = AgentLog.Snapshot(expected);
            Assert.Equal(expected, snapshot.Count);
            for (int i = 1; i < snapshot.Count; i++)
            {
                Assert.Equal(snapshot[i - 1].Seq + 1, snapshot[i].Seq);
            }
        }

        // ---------------------------------------------------------------- TotalLogged

        [Fact]
        public void TotalLogged_IncrementsExactlyOncePerWrite_ForEveryWriter()
        {
            long totalBefore = AgentLog.TotalLogged;
            long seqBefore = AgentLog.LastSeq;

            AgentLog.Info(_m + "info_only");
            AgentLog.Info("custom_kind", _m + "info_kind");
            AgentLog.Error(_m + "error_only");
            AgentLog.Error("llm_error", _m + "error_kind");
            AgentLog.ToolCall("chop_wood", "{}", "ok", _m + "tool", cheat: true);
            AgentLog.DevCall("start_colony", "{}", "ok", _m + "dev");

            // Exactly one increment per record, none of the six writers is counted twice.
            Assert.Equal(6, AgentLog.TotalLogged - totalBefore);
            // Seq and TotalLogged move in sync: one seq step per one record.
            Assert.Equal(6, AgentLog.LastSeq - seqBefore);
            Assert.Equal(AgentLog.TotalLogged, AgentLog.LastSeq);
        }

        [Fact]
        public void TotalLogged_NeverDecreases_AndSurvivesClear()
        {
            long before = AgentLog.TotalLogged;

            AgentLog.Info("mono", _m + "a");
            long afterWrite = AgentLog.TotalLogged;
            Assert.Equal(before + 1, afterWrite);

            AgentLog.Clear();

            // Clear removes only the ring: the monotonicity of the counters is what makes "this is only the tail" readable.
            Assert.Equal(afterWrite, AgentLog.TotalLogged);
            Assert.Empty(AgentLog.Snapshot(10));

            AgentLog.Info("mono", _m + "b");
            Assert.Equal(afterWrite + 1, AgentLog.TotalLogged);
        }

        [Fact]
        public void SnapshotPayload_TotalLoggedInclusiveOfEvictedEntries()
        {
            long before = AgentLog.TotalLogged;
            int writes = AgentLog.Capacity + 40;

            for (int i = 0; i < writes; i++)
            {
                AgentLog.Info("payload", _m + i);
            }

            var payload = AgentLog.SnapshotPayload(AgentLog.Capacity);

            Assert.Equal(writes, payload.TotalLogged - before);
            Assert.Equal(AgentLog.Capacity, payload.Returned);
            Assert.Equal(payload.Entries.Count, payload.Returned);
            // Exactly for this field the gate existed: the returned tail is shorter than what was written.
            Assert.True(payload.TotalLogged - before > payload.Returned);
        }

        // ---------------------------------------------------------------- Kind by record owners

        [Fact]
        public void Kind_IsCorrectForEveryWriter()
        {
            AgentLog.Info(_m + "1");
            AgentLog.Info("info_kind", _m + "2");
            AgentLog.Error(_m + "3");
            AgentLog.Error("llm_error", _m + "4");
            AgentLog.ToolCall("survey_terrain", "{}", "error", _m + "5");
            AgentLog.DevCall("start_colony", "{}", "error", _m + "6");

            var snapshot = AgentLog.Snapshot(10);
            Assert.Equal(6, snapshot.Count);
            Assert.Equal("info", snapshot[0].Kind);
            Assert.Equal("info_kind", snapshot[1].Kind);
            Assert.Equal("error", snapshot[2].Kind);
            Assert.Equal("llm_error", snapshot[3].Kind);
            Assert.Equal("tool_call", snapshot[4].Kind);
            Assert.Equal("dev_call", snapshot[5].Kind);

            // DevCall carries the action and the status — the failure must be readable in /logs.
            Assert.Equal("start_colony", snapshot[5].Tool);
            Assert.Equal("error", snapshot[5].Status);
            Assert.Equal("{}", snapshot[5].Args);
            Assert.Equal("survey_terrain", snapshot[4].Tool);
            Assert.Equal("error", snapshot[4].Status);
        }

        [Fact]
        public void Seq_IsSerializedAsSnakeCase_AndCheatStillIgnoredWhenNull()
        {
            AgentLog.ToolCall("chop_wood", "{}", "ok", _m + "plain");
            AgentLog.ToolCall("spawn_thing", "{}", "ok", _m + "cheat", cheat: true);

            var entries = AgentLog.Snapshot(10);
            string plain = JsonConvert.SerializeObject(entries[0], ResponseWriter.JsonSettings);
            string cheat = JsonConvert.SerializeObject(entries[1], ResponseWriter.JsonSettings);

            var plainJson = JObject.Parse(plain);
            Assert.True(plainJson.ContainsKey("seq"), "entry must expose \"seq\": " + plain);
            Assert.Equal(entries[0].Seq, plainJson["seq"].Value<long>());
            Assert.False(plainJson.ContainsKey("Seq"), "keys must be snake_case: " + plain);
            Assert.DoesNotContain("cheat", plain);
            Assert.Contains("\"cheat\":true", cheat);
        }

        // ---------------------------------------------------------------- contract /api/v1/logs

        [Fact]
        public void AgentLogsResponse_SerializesToSnakeCaseContractKeys()
        {
            AgentLog.Info("contract", _m + "x");
            var payload = AgentLog.SnapshotPayload(5);

            string json = JsonConvert.SerializeObject(payload, ResponseWriter.JsonSettings);
            var obj = JObject.Parse(json);

            Assert.True(obj.ContainsKey("entries"), "data must carry \"entries\": " + json);
            Assert.True(obj.ContainsKey("capacity"), "data must carry \"capacity\": " + json);
            Assert.True(obj.ContainsKey("total_logged"), "data must carry \"total_logged\": " + json);
            Assert.True(obj.ContainsKey("returned"), "data must carry \"returned\": " + json);
            Assert.Equal(1, obj["returned"].Value<int>());
            Assert.Equal(AgentLog.Capacity, obj["capacity"].Value<int>());
            Assert.True(obj["total_logged"].Value<long>() >= 1);

            var first = obj["entries"].First as JObject;
            Assert.NotNull(first);
            Assert.True(first.ContainsKey("seq"), "entry needs \"seq\": " + first);
            Assert.True(first.ContainsKey("kind"), "entry needs \"kind\": " + first);
            Assert.True(first.ContainsKey("ts"), "entry needs \"ts\": " + first);
        }

        [Fact]
        public void AgentLogsResponse_EmptyRing_StillCarriesAllContractKeys()
        {
            AgentLog.Clear();
            var payload = AgentLog.SnapshotPayload(5);
            string json = JsonConvert.SerializeObject(payload, ResponseWriter.JsonSettings);
            var obj = JObject.Parse(json);

            Assert.Empty(payload.Entries);
            Assert.Equal(0, payload.Returned);
            Assert.True(obj.ContainsKey("entries"));
            Assert.True(obj.ContainsKey("capacity"));
            Assert.True(obj.ContainsKey("total_logged"));
            Assert.True(obj.ContainsKey("returned"));
        }
    }
}
