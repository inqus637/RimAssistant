using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using Verse;

namespace RimAssistant.Core
{
    /// <summary>
    /// Thread-safe RPC dispatcher that bridges background threads and Unity's main thread.
    /// Operates as a persistent MonoBehaviour attached to a DontDestroyOnLoad GameObject,
    /// enabling main-thread execution even at the Main Menu before a game session is loaded.
    /// <para>
    /// <b>Threading Contract:</b> Background threads must NEVER directly access or modify
    /// <c>Verse.*</c> or <c>RimWorld.*</c> APIs, as Unity and RimWorld are not thread-safe.
    /// All interactions with game state, pawns, maps, definitions, or UI must be dispatched
    /// to the main thread via <see cref="RunOnMainThread(Action)"/> or <see cref="RunOnMainThread{T}(Func{T})"/>.
    /// </para>
    /// </summary>
    public class MainThreadDispatcher : MonoBehaviour
    {
        public const string DispatcherGameObjectName = "RimAssistant_Dispatcher";

        /// <summary>
        /// Maximum number of RPC calls dispatched per <see cref="Update"/> invocation.
        /// </summary>
        public const int MaxCallsPerUpdate = 10;

        /// <summary>
        /// Maximum duration in seconds a call can remain in queue before being timed out.
        /// </summary>
        public const double TimeoutSeconds = 30.0;

        private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(TimeoutSeconds);
        private static readonly object _initLock = new object();

        private DateTime _lastUpdateUtc = DateTime.MinValue;
        private double _wakePauseGraceSeconds = 0.0;
        private bool _forcedRunInBackground = false;
        private bool _prevRunInBackground = false;

        private static long _gameEpoch;
        private static volatile bool _isGameLoaded = false;
        private static readonly AsyncLocal<CancellationToken> _callerToken = new AsyncLocal<CancellationToken>();

        /// <summary>
        /// Gets the current ambient caller cancellation token, or CancellationToken.None if outside a caller scope.
        /// </summary>
        public static CancellationToken CurrentCallerToken => _callerToken.Value;

        /// <summary>
        /// Begins an ambient caller cancellation scope, restoring the previous token upon disposal.
        /// </summary>
        public static IDisposable BeginCallerScope(CancellationToken token)
        {
            var previous = _callerToken.Value;
            _callerToken.Value = token;
            return new CallerScope(previous);
        }

        private sealed class CallerScope : IDisposable
        {
            private readonly CancellationToken _previous;
            private bool _disposed;

            public CallerScope(CancellationToken previous)
            {
                _previous = previous;
            }

            public void Dispose()
            {
                if (!_disposed)
                {
                    _callerToken.Value = _previous;
                    _disposed = true;
                }
            }
        }

        /// <summary>
        /// Monotonically increasing game world epoch counter.
        /// Incremented on world transitions to invalidate stale RPC calls from previous game sessions.
        /// </summary>
        public static long GameEpoch => Interlocked.Read(ref _gameEpoch);

        /// <summary>
        /// Cached game tick count updated every frame on the main thread pump.
        /// Safe to read from background threads without touching Verse.* APIs (0 when outside game map).
        /// </summary>
        public static volatile int CachedTicksGame = 0;

        /// <summary>
        /// Gets whether a game map is currently loaded and active.
        /// Cached on the main thread pump to allow safe access from background threads.
        /// </summary>
        public static bool IsGameLoaded => _isGameLoaded;

        private static readonly ConcurrentQueue<RpcCall> _queue = new ConcurrentQueue<RpcCall>();

        /// <summary>
        /// Current persistent singleton instance of <see cref="MainThreadDispatcher"/>.
        /// </summary>
        public static MainThreadDispatcher Instance { get; private set; }

        /// <summary>
        /// Gets the underlying queue of scheduled RPC calls.
        /// </summary>
        public ConcurrentQueue<RpcCall> Queue => _queue;

        /// <summary>
        /// Ensures that the persistent MainThreadDispatcher GameObject and component exist in the scene.
        /// Survives across scene transitions via DontDestroyOnLoad.
        /// </summary>
        public static void EnsureInstance()
        {
            if (Instance != null)
                return;

            lock (_initLock)
            {
                if (Instance != null)
                    return;

                GameObject existing = GameObject.Find(DispatcherGameObjectName);
                if (existing != null)
                {
                    Instance = existing.GetComponent<MainThreadDispatcher>();
                    if (Instance != null)
                        return;
                }

                GameObject go = existing ?? new GameObject(DispatcherGameObjectName);
                Instance = go.GetComponent<MainThreadDispatcher>() ?? go.AddComponent<MainThreadDispatcher>();
                UnityEngine.Object.DontDestroyOnLoad(go);
            }
        }

        private void Awake()
        {
            if (Instance == null)
            {
                Instance = this;
                UnityEngine.Object.DontDestroyOnLoad(gameObject);
            }
            else if (Instance != this)
            {
                UnityEngine.Object.Destroy(gameObject);
            }
        }

        private void OnApplicationQuit()
        {
            AgentHttpServer.StopServer();
        }

        /// <summary>
        /// Polls <see cref="IsGameLoaded"/> asynchronously on background threads until a map is loaded or timeout expires.
        /// Does NOT access Verse.* APIs from the background thread.
        /// </summary>
        /// <param name="timeoutSeconds">Maximum duration in seconds to wait for the game to load.</param>
        /// <exception cref="InvalidOperationException">Thrown when the game is not loaded within the timeout.</exception>
        public static async Task EnsureGameLoadedAsync(double timeoutSeconds = 30.0)
        {
            if (IsGameLoaded)
                return;

            DateTime deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(100).ConfigureAwait(false);
                if (IsGameLoaded)
                    return;
            }

            throw new InvalidOperationException("game not loaded");
        }

        /// <summary>
        /// Notifies the dispatcher of a world transition (such as loading a game or starting a new game).
        /// Increments the world epoch, drains and cancels all pending queued calls, and logs the transition.
        /// </summary>
        /// <param name="reason">Reason for the transition (e.g., "new_game", "loaded_game").</param>
        public static void NotifyWorldTransition(string reason)
        {
            Interlocked.Increment(ref _gameEpoch);

            int count = 0;
            while (_queue.TryDequeue(out var c))
            {
                c.SetException(new InvalidOperationException("RPC call abandoned: game world changed before execution"));
                count++;
            }

            if (count > 0)
            {
                AgentLog.Error("rpc_abandoned", $"World transition '{reason}': abandoned {count} queued RPC call(s).");
                Log.Warning($"[RimAssistant] World transition '{reason}': abandoned {count} queued RPC call(s).");
            }
        }

        /// <summary>
        /// Enqueues an action to be executed on the Unity main thread for this dispatcher instance.
        /// </summary>
        public Task EnqueueInstance(Action action)
        {
            if (action == null)
                throw new ArgumentNullException(nameof(action));

            var tcs = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            var call = new RpcCall(action, tcs, DateTime.UtcNow, GameEpoch);
            _queue.Enqueue(call);
            return tcs.Task;
        }

        /// <summary>
        /// Enqueues a function to be executed on the Unity main thread and returns its result for this dispatcher instance.
        /// </summary>
        public Task<T> EnqueueInstance<T>(Func<T> func)
        {
            if (func == null)
                throw new ArgumentNullException(nameof(func));

            var tcs = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            var call = new RpcCall(() =>
            {
                T result = func();
                tcs.TrySetResult(result);
            }, tcs, DateTime.UtcNow, GameEpoch);

            _queue.Enqueue(call);
            return AwaitResultAsync<T>(tcs.Task);
        }

        /// <summary>
        /// Static convenience alias for EnqueueAsync on the main thread via <see cref="Instance"/>.
        /// </summary>
        public static Task EnqueueAsync(Action a) => RunOnMainThread(a);

        /// <summary>
        /// Static convenience alias for EnqueueAsync on the main thread via <see cref="Instance"/>.
        /// </summary>
        public static Task<T> EnqueueAsync<T>(Func<T> func) => RunOnMainThread(func);

        private static async Task<T> AwaitResultAsync<T>(Task<object> task)
        {
            object result = await task.ConfigureAwait(false);
            return (T)result;
        }

        /// <summary>
        /// Dispatches queued RPC calls on the main thread and updates map readiness state.
        /// Executed every frame even when in the main menu or when the game is paused.
        /// </summary>
        public void Update()
        {
            DateTime nowUtc = DateTime.UtcNow;
            if (_lastUpdateUtc != DateTime.MinValue)
            {
                double frameGap = (nowUtc - _lastUpdateUtc).TotalSeconds;
                if (frameGap > 2.0)
                {
                    _wakePauseGraceSeconds += frameGap;
                }
            }
            _lastUpdateUtc = nowUtc;

            try
            {
                bool keepPumping = AgentHttpServer.AgentBusy || !_queue.IsEmpty;
                if (keepPumping && !Application.runInBackground)
                {
                    _forcedRunInBackground = true;
                    _prevRunInBackground = Application.runInBackground;
                    Application.runInBackground = true;
                }
                else if (!keepPumping && _forcedRunInBackground)
                {
                    Application.runInBackground = _prevRunInBackground;
                    _forcedRunInBackground = false;
                }
            }
            catch
            {
                // Ignore if Unity Application properties are unavailable in edge lifecycle states.
            }

            try
            {
                _isGameLoaded = Find.CurrentMap != null;
                CachedTicksGame = Find.TickManager?.TicksGame ?? 0;
            }
            catch
            {
                _isGameLoaded = false;
                CachedTicksGame = 0;
            }

            if (_queue.IsEmpty)
            {
                _wakePauseGraceSeconds = 0.0;
                return;
            }

            double effectiveTimeout = RpcCallPolicy.ComputeEffectiveTimeout(TimeoutSeconds, _wakePauseGraceSeconds);

            for (int i = 0; i < MaxCallsPerUpdate; i++)
            {
                if (!_queue.TryDequeue(out RpcCall call))
                {
                    break;
                }

                RpcDecision decision = RpcCallPolicy.Decide(
                    call.GameEpoch,
                    GameEpoch,
                    call.EnqueuedAtUtc,
                    DateTime.UtcNow,
                    effectiveTimeout,
                    callerCancelled: call.CallerToken.IsCancellationRequested);

                if (decision == RpcDecision.Cancelled)
                {
                    call.SetException(new OperationCanceledException(
                        "RPC call cancelled by caller before execution"));
                    Log.Warning("[RimAssistant] RPC call cancelled by caller before execution");
                    continue;
                }

                if (decision == RpcDecision.Timeout)
                {
                    call.SetException(new TimeoutException(
                        $"RPC call timed out after waiting in queue for more than {TimeoutSeconds} seconds."));
                    continue;
                }

                if (decision == RpcDecision.Abandoned)
                {
                    call.SetException(new InvalidOperationException(
                        "RPC call abandoned: game world changed before execution"));
                    Log.Warning("[RimAssistant] RPC call abandoned: game world changed before execution");
                    continue;
                }

                if (decision != RpcDecision.Execute)
                {
                    continue;
                }

                try
                {
                    call.Action();
                    call.SetResult(null);
                }
                catch (Exception ex)
                {
                    try
                    {
                        call.SetException(ex);
                    }
                    catch
                    {
                        // Ensure update loop continuity even if setting exception fails
                    }
                }
            }
        }

        /// <summary>
        /// Enqueues an action to be executed on the main thread via <see cref="Instance"/>.
        /// <para>
        /// <b>Threading Contract:</b> Background threads must NEVER directly access or modify
        /// <c>Verse.*</c> APIs. Dispatched actions execute on the Unity main thread.
        /// </para>
        /// </summary>
        /// <param name="a">The action to execute on the main thread.</param>
        /// <returns>A task representing the asynchronous completion of the action.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="a"/> is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown when <see cref="Instance"/> is null.</exception>
        public static Task RunOnMainThread(Action a)
        {
            if (a == null)
                throw new ArgumentNullException(nameof(a));

            var instance = Instance;
            if (instance == null)
            {
                throw new InvalidOperationException("game not loaded");
            }

            return instance.EnqueueInstance(a);
        }

        /// <summary>
        /// Enqueues a function to be executed on the main thread via <see cref="Instance"/> and returns its result.
        /// <para>
        /// <b>Threading Contract:</b> Background threads must NEVER directly access or modify
        /// <c>Verse.*</c> APIs. Dispatched functions execute on the Unity main thread.
        /// </para>
        /// </summary>
        /// <typeparam name="T">The return type of the function.</typeparam>
        /// <param name="func">The function to execute on the main thread.</param>
        /// <returns>A task representing the asynchronous result of the function.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="func"/> is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown when <see cref="Instance"/> is null.</exception>
        public static Task<T> RunOnMainThread<T>(Func<T> func)
        {
            if (func == null)
                throw new ArgumentNullException(nameof(func));

            var instance = Instance;
            if (instance == null)
            {
                throw new InvalidOperationException("game not loaded");
            }

            return instance.EnqueueInstance(func);
        }

        /// <summary>
        /// Represents a queued RPC call encapsulating a main-thread action and its completion source.
        /// </summary>
        public sealed class RpcCall
        {
            /// <summary>
            /// Gets the main-thread action to execute.
            /// </summary>
            public Action Action { get; }

            /// <summary>
            /// Gets the completion source used to return the result or exception.
            /// </summary>
            public TaskCompletionSource<object> TaskCompletionSource { get; }

            /// <summary>
            /// Alias for <see cref="TaskCompletionSource"/>.
            /// </summary>
            public TaskCompletionSource<object> CompletionSource => TaskCompletionSource;

            /// <summary>
            /// Gets the UTC timestamp when this call was enqueued.
            /// </summary>
            public DateTime EnqueuedAtUtc { get; }

            /// <summary>
            /// Alias for <see cref="EnqueuedAtUtc"/>.
            /// </summary>
            public DateTime EnqueuedAt => EnqueuedAtUtc;

            /// <summary>
            /// Gets the game world epoch captured when this call was enqueued.
            /// </summary>
            public long GameEpoch { get; }

            /// <summary>
            /// Gets the caller cancellation token captured when this call was enqueued.
            /// </summary>
            public CancellationToken CallerToken { get; }

            /// <summary>
            /// Initializes a new instance of <see cref="RpcCall"/>.
            /// </summary>
            /// <param name="action">The main-thread action.</param>
            /// <param name="taskCompletionSource">The task completion source.</param>
            /// <exception cref="ArgumentNullException">Thrown when arguments are null.</exception>
            public RpcCall(Action action, TaskCompletionSource<object> taskCompletionSource)
                : this(action, taskCompletionSource, DateTime.UtcNow, MainThreadDispatcher.GameEpoch, MainThreadDispatcher.CurrentCallerToken)
            {
            }

            /// <summary>
            /// Initializes a new instance of <see cref="RpcCall"/> with a specific enqueued timestamp.
            /// </summary>
            /// <param name="action">The main-thread action.</param>
            /// <param name="taskCompletionSource">The task completion source.</param>
            /// <param name="enqueuedAtUtc">The timestamp when this call was enqueued.</param>
            /// <exception cref="ArgumentNullException">Thrown when arguments are null.</exception>
            public RpcCall(Action action, TaskCompletionSource<object> taskCompletionSource, DateTime enqueuedAtUtc)
                : this(action, taskCompletionSource, enqueuedAtUtc, MainThreadDispatcher.GameEpoch, MainThreadDispatcher.CurrentCallerToken)
            {
            }

            /// <summary>
            /// Initializes a new instance of <see cref="RpcCall"/> with a specific enqueued timestamp and game epoch.
            /// </summary>
            /// <param name="action">The main-thread action.</param>
            /// <param name="taskCompletionSource">The task completion source.</param>
            /// <param name="enqueuedAtUtc">The timestamp when this call was enqueued.</param>
            /// <param name="gameEpoch">The game world epoch captured at call creation.</param>
            /// <exception cref="ArgumentNullException">Thrown when arguments are null.</exception>
            public RpcCall(Action action, TaskCompletionSource<object> taskCompletionSource, DateTime enqueuedAtUtc, long gameEpoch)
                : this(action, taskCompletionSource, enqueuedAtUtc, gameEpoch, MainThreadDispatcher.CurrentCallerToken)
            {
            }

            /// <summary>
            /// Initializes a new instance of <see cref="RpcCall"/> with a specific enqueued timestamp, game epoch, and caller cancellation token.
            /// </summary>
            /// <param name="action">The main-thread action.</param>
            /// <param name="taskCompletionSource">The task completion source.</param>
            /// <param name="enqueuedAtUtc">The timestamp when this call was enqueued.</param>
            /// <param name="gameEpoch">The game world epoch captured at call creation.</param>
            /// <param name="callerToken">The caller cancellation token.</param>
            /// <exception cref="ArgumentNullException">Thrown when arguments are null.</exception>
            public RpcCall(Action action, TaskCompletionSource<object> taskCompletionSource, DateTime enqueuedAtUtc, long gameEpoch, CancellationToken callerToken)
            {
                Action = action ?? throw new ArgumentNullException(nameof(action));
                TaskCompletionSource = taskCompletionSource ?? throw new ArgumentNullException(nameof(taskCompletionSource));
                EnqueuedAtUtc = enqueuedAtUtc;
                GameEpoch = gameEpoch;
                CallerToken = callerToken;
            }

            /// <summary>
            /// Completes the underlying task completion source with the specified result if not already completed.
            /// </summary>
            /// <param name="result">The result value.</param>
            public void SetResult(object result = null)
            {
                TaskCompletionSource.TrySetResult(result);
            }

            /// <summary>
            /// Completes the underlying task completion source with an exception if not already completed.
            /// </summary>
            /// <param name="exception">The exception to set.</param>
            public void SetException(Exception exception)
            {
                TaskCompletionSource.TrySetException(exception);
            }
        }
    }
}
