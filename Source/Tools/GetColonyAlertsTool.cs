using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Agent;
using RimAssistant.Core;
using RimWorld;
using Verse;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Tool providing active colony alerts and diff against the previous call.
    /// </summary>
    public class GetColonyAlertsTool : ITool
    {
        private static HashSet<string> _lastKeys;
        private static int _lastKeysGeneration = -1;

        static GetColonyAlertsTool()
        {
            PerWorldState.Register(nameof(GetColonyAlertsTool), ResetWorldState);
        }

        private static void ResetWorldState()
        {
            _lastKeys = null;
            _lastKeysGeneration = -1;
        }

        public string Name => "get_colony_alerts";

        public string Description => "Lists active colony alerts by priority with new/resolved diff against the previous call.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new { }
        };

        private struct RawAlert
        {
            public string AlertKey;
            public string Label;
            public string RawExplanation;
            public AlertPriority Priority;
            public string PriorityString;
            public string SourceKind;
            public int? SourceId;
            public bool IsNew;
        }

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args);
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                int gen = PerWorldState.Generation;

                if (Find.Alerts == null || AlertsReadout.allAlertTypesCached == null)
                {
                    return JsonConvert.SerializeObject(new { error = "alerts not initialized" });
                }

                var allTypes = AlertsReadout.allAlertTypesCached;
                bool firstCall = _lastKeys == null || PerWorldState.IsFirstCall(gen);
                var currentKeys = new HashSet<string>(StringComparer.Ordinal);
                var rawAlerts = new List<RawAlert>();

                foreach (var type in allTypes)
                {
                    if (!TryInstantiateEnabledAlert(type, out Alert alert)) continue;

                    AlertReport report;
                    try
                    {
                        report = alert.GetReport();
                    }
                    catch
                    {
                        continue;
                    }

                    if (!report.active) continue;

                    string suffix = "";
                    string sourceKind = "none";
                    int? sourceId = null;

                    Pawn pawn = null;
                    if (report.culpritsPawns != null)
                    {
                        for (int i = 0; i < report.culpritsPawns.Count; i++)
                        {
                            if (report.culpritsPawns[i] != null)
                            {
                                pawn = report.culpritsPawns[i];
                                break;
                            }
                        }
                    }

                    if (pawn != null)
                    {
                        sourceKind = "pawn";
                        sourceId = pawn.thingIDNumber;
                        suffix = ":" + pawn.thingIDNumber;
                    }
                    else
                    {
                        Thing thing = null;
                        if (report.culpritsThings != null)
                        {
                            for (int i = 0; i < report.culpritsThings.Count; i++)
                            {
                                if (report.culpritsThings[i] != null)
                                {
                                    thing = report.culpritsThings[i];
                                    break;
                                }
                            }
                        }

                        if (thing != null)
                        {
                            sourceKind = (thing is Pawn) ? "pawn" : "thing";
                            sourceId = thing.thingIDNumber;
                            suffix = ":" + thing.thingIDNumber;
                        }
                        else if (report.culpritTarget.HasValue && report.culpritTarget.Value.IsValid && report.culpritTarget.Value.Thing != null)
                        {
                            var t = report.culpritTarget.Value.Thing;
                            sourceKind = (t is Pawn) ? "pawn" : "thing";
                            sourceId = t.thingIDNumber;
                            suffix = ":" + t.thingIDNumber;
                        }
                    }

                    string alertKey = type.Name + suffix;
                    currentKeys.Add(alertKey);

                    // Alert.Label returns string.Empty on fresh instances created via Activator.CreateInstance
                    // because cachedActive defaults to false and Recalculate() has not run.
                    // Therefore, we directly call the virtual GetLabel() (overridden by subclasses like BreakRiskAlertUtility)
                    // with Alert.Label as fallback.
                    string label = ReadAlertLabel(alert);

                    // Alert.GetExplanation() MUST be called strictly AFTER alert.GetReport(),
                    // because alert subclasses (e.g. Alert_NeedWarmClothes, Alert_AnimalPenNeeded)
                    // compute culprits, counters, and flags during GetReport() / CalculateTargets().
                    string rawExplanation = "";
                    try
                    {
                        rawExplanation = alert.GetExplanation();
                    }
                    catch
                    {
                        rawExplanation = "";
                    }

                    AlertPriority alertPriority = ReadAlertPriority(alert);
                    string priority = alertPriority.ToString().ToLowerInvariant();

                    bool isNew = firstCall || !_lastKeys.Contains(alertKey);

                    rawAlerts.Add(new RawAlert
                    {
                        AlertKey = alertKey,
                        Label = label,
                        RawExplanation = rawExplanation,
                        Priority = alertPriority,
                        PriorityString = priority,
                        SourceKind = sourceKind,
                        SourceId = sourceId,
                        IsNew = isNew
                    });
                }

                // Deterministic sort: descending Priority (Critical > High > Medium), then group by type via BaseKey.
                rawAlerts.Sort((a, b) =>
                {
                    int p = ((int)b.Priority).CompareTo((int)a.Priority);
                    if (p != 0) return p;
                    return AlertLabelOps.CompareAlertKeys(a.AlertKey, b.AlertKey);
                });

                var emittedDescriptions = new HashSet<string>(StringComparer.Ordinal);
                var alertsList = new List<object>();

                foreach (var raw in rawAlerts)
                {
                    string description = AlertLabelOps.Clip(
                        AlertLabelOps.DedupDescription(emittedDescriptions, raw.RawExplanation),
                        AlertLabelOps.MaxAlertDescriptionChars);

                    alertsList.Add(new
                    {
                        alert_key = raw.AlertKey,
                        label = raw.Label,
                        description = description,
                        priority = raw.PriorityString,
                        source = new
                        {
                            kind = raw.SourceKind,
                            id = raw.SourceId
                        },
                        @new = raw.IsNew
                    });
                }

                // Budget the alert list so response body stays safely within limits.
                var slice = ToolPayloadBudget.SelectPrefix(
                    alertsList,
                    item => JsonConvert.SerializeObject(item),
                    AlertLabelOps.MaxAlertsPayloadChars);

                int alertsTotal = alertsList.Count;
                int alertsReturned = slice.AcceptedCount;
                int alertsDropped = alertsTotal - alertsReturned;

                // firstCall must also suppress resolved: a foreign world's snapshot has no right
                // to return phantom "vanished" alerts, even if ResetWorldState for some reason
                // did not run (the generational guard catches this only for first_call).
                List<string> resolved = firstCall
                    ? new List<string>()
                    : PerWorldState.Resolved(_lastKeys, currentKeys);

                _lastKeys = currentKeys;
                _lastKeysGeneration = gen;

                return JsonConvert.SerializeObject(new
                {
                    alerts = slice.Items,
                    resolved = resolved,
                    active_count = alertsTotal,
                    first_call = firstCall,
                    alerts_returned = alertsReturned,
                    alerts_total = alertsTotal,
                    alerts_dropped = alertsDropped
                });
            }).ConfigureAwait(false);
        }

        private static bool TryInstantiateEnabledAlert(Type type, out Alert alert)
        {
            alert = null;
            if (type == null)
            {
                return false;
            }

            try
            {
                alert = Activator.CreateInstance(type) as Alert;
            }
            catch
            {
                return false;
            }

            if (alert == null)
            {
                return false;
            }

            try
            {
                return alert.EnabledWithActiveExpansions;
            }
            catch
            {
                return false;
            }
        }

        private static string ReadAlertLabel(Alert alert)
        {
            string getLabelText = string.Empty;
            try
            {
                getLabelText = alert.GetLabel() ?? string.Empty;
            }
            catch
            {
                getLabelText = string.Empty;
            }

            string labelPropText = string.Empty;
            try
            {
                labelPropText = alert.Label ?? string.Empty;
            }
            catch
            {
                labelPropText = string.Empty;
            }

            return AlertLabelOps.Clip(
                AlertLabelOps.PickText(getLabelText, labelPropText),
                AlertLabelOps.MaxAlertLabelChars);
        }

        private static AlertPriority ReadAlertPriority(Alert alert)
        {
            try
            {
                return alert.Priority;
            }
            catch
            {
                return AlertPriority.Medium;
            }
        }

        /// <summary>
        /// Collects top active alert summaries on the Unity main thread for live state monitoring.
        /// Must be called from the main thread.
        /// </summary>
        internal static List<string> CollectCompactAlerts(int maxCount, out int totalCount)
        {
            totalCount = 0;
            if (Find.Alerts == null || AlertsReadout.allAlertTypesCached == null)
            {
                return new List<string>();
            }

            var items = new List<(AlertPriority Priority, string Label)>();
            foreach (var type in AlertsReadout.allAlertTypesCached)
            {
                if (!TryInstantiateEnabledAlert(type, out Alert alert))
                {
                    continue;
                }

                AlertReport report;
                try
                {
                    report = alert.GetReport();
                }
                catch
                {
                    continue;
                }

                if (!report.active)
                {
                    continue;
                }

                string label = ReadAlertLabel(alert);
                if (string.IsNullOrWhiteSpace(label))
                {
                    continue;
                }

                items.Add((ReadAlertPriority(alert), label));
            }

            items.Sort((a, b) =>
            {
                int cmp = ((int)b.Priority).CompareTo((int)a.Priority);
                if (cmp != 0)
                {
                    return cmp;
                }

                return string.Compare(a.Label, b.Label, StringComparison.Ordinal);
            });

            totalCount = items.Count;
            int take = Math.Min(Math.Max(0, maxCount), items.Count);
            var lines = new List<string>(take);
            for (int i = 0; i < take; i++)
            {
                string prio = items[i].Priority.ToString().ToLowerInvariant();
                lines.Add($"[{prio}] {items[i].Label}");
            }

            return lines;
        }
    }
}
