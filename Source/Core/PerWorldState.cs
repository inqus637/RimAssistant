using System;
using System.Collections.Generic;

namespace RimAssistant.Core
{
    public interface IPerWorldState
    {
        void ResetWorldState();
    }

    public static class PerWorldState
    {
        private static readonly object _syncRoot = new object();
        private static readonly Dictionary<string, Action> _namedActions = new Dictionary<string, Action>(StringComparer.Ordinal);
        private static readonly List<IPerWorldState> _instances = new List<IPerWorldState>();
        private static volatile int _generation = 0;

        public static int Generation => _generation;

        public static void Register(string ownerName, Action onWorldReset)
        {
            if (string.IsNullOrWhiteSpace(ownerName) || onWorldReset == null)
                return;

            lock (_syncRoot)
            {
                if (_namedActions.ContainsKey(ownerName))
                    return;

                _namedActions.Add(ownerName, onWorldReset);
            }
        }

        public static void Register(string ownerName, IPerWorldState owner)
        {
            if (owner == null)
                return;

            Register(ownerName, owner.ResetWorldState);
        }

        public static void Register(IPerWorldState owner)
        {
            if (owner == null)
                return;

            lock (_syncRoot)
            {
                for (int i = 0; i < _instances.Count; i++)
                {
                    if (ReferenceEquals(_instances[i], owner))
                        return;
                }

                _instances.Add(owner);
            }
        }

        public static IReadOnlyList<string> ResetAll()
        {
            System.Threading.Interlocked.Increment(ref _generation);

            List<KeyValuePair<string, Action>> resets;
            lock (_syncRoot)
            {
                resets = new List<KeyValuePair<string, Action>>(_namedActions.Count + _instances.Count);
                foreach (var kvp in _namedActions)
                {
                    resets.Add(kvp);
                }
                for (int i = 0; i < _instances.Count; i++)
                {
                    var inst = _instances[i];
                    resets.Add(new KeyValuePair<string, Action>(inst.GetType().Name, inst.ResetWorldState));
                }
            }

            var failed = new List<string>();
            for (int i = 0; i < resets.Count; i++)
            {
                var item = resets[i];
                try
                {
                    item.Value();
                }
                catch
                {
                    failed.Add(item.Key);
                }
            }

            return failed;
        }

        public static bool IsFirstCall(int storedGeneration)
        {
            return storedGeneration != Generation;
        }

        public static List<string> Resolved(ICollection<string> previous, ICollection<string> current)
        {
            if (previous == null || previous.Count == 0)
                return new List<string>();

            var result = new List<string>();
            if (current == null || current.Count == 0)
            {
                foreach (var item in previous)
                {
                    result.Add(item);
                }
                return result;
            }

            HashSet<string> currentSet;
            if (current is HashSet<string> set && set.Comparer == StringComparer.Ordinal)
            {
                currentSet = set;
            }
            else
            {
                currentSet = new HashSet<string>(current, StringComparer.Ordinal);
            }

            foreach (var item in previous)
            {
                if (!currentSet.Contains(item))
                {
                    result.Add(item);
                }
            }

            return result;
        }
    }
}
