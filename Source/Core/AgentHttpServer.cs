using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Agent;
using RimAssistant.Automations;
using RimAssistant.Tools;
using RimAssistant.UI;
using RimWorld;
using Verse;

namespace RimAssistant.Core
{
    /// <summary>
    /// Background HTTP server hosting the RimAssistant REST API.
    /// Bridges external LLM agent workflows with RimWorld via MainThreadDispatcher.
    /// </summary>
    public class AgentHttpServer : IDisposable
    {
        /// <summary>
        /// Indicates whether the autonomous agent loop is currently active or processing.
        /// </summary>
        public static volatile bool AgentBusy = false;

        /// <summary>
        /// Callback hook registered by the AgentLoop for processing chat prompts.
        /// </summary>
        public static Func<string, CancellationToken, Task<string>> ChatHandler { get; set; }

        /// <summary>
        /// Callback hook registered by the AgentLoop for processing chat prompts targeted to a specific conversation.
        /// </summary>
        public static Func<string, string, CancellationToken, Task<string>> ChatHandlerWithConversation { get; set; }

        /// <summary>
        /// Active instance of <see cref="AgentHttpServer"/>.
        /// </summary>
        public static AgentHttpServer Instance { get; private set; }

        private readonly object _syncLock = new object();
        private HttpListener _listener;
        private CancellationTokenSource _cts;
        private Task _listenerTask;
        private bool _isRunning;
        private static string _lastStartError;
        private static readonly ConditionalWeakTable<HttpListenerRequest, string> BodyCache =
            new ConditionalWeakTable<HttpListenerRequest, string>();
        private static readonly SemaphoreSlim _requestSemaphore =
            new SemaphoreSlim(RequestAdmission.MaxConcurrentRequests, RequestAdmission.MaxConcurrentRequests);

        /// <summary>
        /// Gets whether the HTTP server singleton is currently listening for incoming requests.
        /// </summary>
        public static bool IsRunning => Instance != null && Instance._isRunning;

        /// <summary>
        /// Initializes a new instance of <see cref="AgentHttpServer"/>.
        /// </summary>
        public AgentHttpServer()
        {
            Instance = this;
        }

        /// <summary>
        /// Starts the singleton instance of <see cref="AgentHttpServer"/>.
        /// Returns true only if the server is actively listening.
        /// </summary>
        public static bool StartServer()
        {
            if (Instance == null)
            {
                new AgentHttpServer();
            }
            return Instance.Start();
        }

        /// <summary>
        /// Stops the singleton instance of <see cref="AgentHttpServer"/>.
        /// </summary>
        public static void StopServer()
        {
            Instance?.Stop();
        }

        /// <summary>
        /// Restarts the singleton instance of <see cref="AgentHttpServer"/> using latest configured settings.
        /// Safe to call whether the server is currently running or stopped.
        /// Callable synchronously from the main thread (e.g. mod settings UI) or background tasks.
        /// Returns true if the server restarted and is running; otherwise false with error details.
        /// </summary>
        public static bool RestartServer(out string error)
        {
            error = null;
            try
            {
                Log.Message("[RimAssistant] Restarting HTTP server...");
                StopServer();
                bool started = StartServer();
                if (!started)
                {
                    error = _lastStartError ?? $"Failed to start HTTP server on port {RimAssistant_Mod.Settings?.HttpPort ?? 8766}";
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                Log.Error($"[RimAssistant] Failed to restart HTTP server: {ex.Message}");
                return false;
            }
        }

        public static bool RestartServer()
        {
            return RestartServer(out _);
        }

        /// <summary>
        /// Starts listening on http://localhost:{port}/ and http://127.0.0.1:{port}/ on a background worker thread.
        /// Handles port binding errors gracefully without crashing the game.
        /// Returns true only if the listener is actively listening.
        /// </summary>
        public bool Start()
        {
            lock (_syncLock)
            {
                if (_isRunning)
                {
                    Log.Warning("[RimAssistant] HTTP server is already running.");
                    return true;
                }

                int port = RimAssistant_Mod.Settings?.HttpPort ?? 8766;
                if (port <= 0 || port > 65535)
                {
                    port = 8766;
                }

                try
                {
                    _listener = new HttpListener();
                    foreach (string prefix in HttpPrefixPolicy.PrefixesFor(port))
                    {
                        _listener.Prefixes.Add(prefix);
                    }
                    _listener.Start();

                    _cts = new CancellationTokenSource();
                    _isRunning = true;
                    _listenerTask = Task.Run(() => ListenLoopAsync(_cts.Token));

                    Log.Message($"[RimAssistant] HTTP server successfully started on http://localhost:{port}/ and http://127.0.0.1:{port}/");
                    return true;
                }
                catch (HttpListenerException ex)
                {
                    _lastStartError = $"HttpListenerException port {port} code {ex.ErrorCode}: {ex.Message}";
                    Log.Error($"[RimAssistant] HttpListenerException starting HTTP server on port {port}: {ex.Message} (Error code: {ex.ErrorCode})");
                    AgentLog.Error("http_bind", $"HttpListenerException port {port} code {ex.ErrorCode}: {ex.Message}");
                    Cleanup();
                    return false;
                }
                catch (Exception ex)
                {
                    _lastStartError = $"Unexpected exception starting HTTP server on port {port}: {ex.Message}";
                    Log.Error($"[RimAssistant] Unexpected exception starting HTTP server on port {port}: {ex.Message}");
                    AgentLog.Error("http_start", $"Unexpected exception starting HTTP server on port {port}: {ex.Message}");
                    Cleanup();
                    return false;
                }
            }
        }

        /// <summary>
        /// Stops listening for requests and cleans up networking resources.
        /// </summary>
        public void Stop()
        {
            lock (_syncLock)
            {
                if (!_isRunning)
                    return;

                Log.Message("[RimAssistant] Stopping HTTP server...");
                Cleanup();
                Log.Message("[RimAssistant] HTTP server stopped.");
            }
        }

        /// <summary>
        /// Disposes listener resources.
        /// </summary>
        public void Dispose()
        {
            Stop();
            GC.SuppressFinalize(this);
        }

        private void Cleanup()
        {
            _isRunning = false;

            try
            {
                _cts?.Cancel();
            }
            catch
            {
                // Ignore cancellation disposal exceptions
            }

            try
            {
                _listener?.Close();
            }
            catch
            {
                // Ignore listener close exceptions
            }

            _listener = null;
            _cts?.Dispose();
            _cts = null;
        }

        private async Task ListenLoopAsync(CancellationToken ct)
        {
            int consecutiveFailures = 0;
            long lastLogMs = 0;

            while (!ct.IsCancellationRequested && _isRunning && _listener != null && _listener.IsListening)
            {
                try
                {
                    HttpListenerContext context = await _listener.GetContextAsync().ConfigureAwait(false);
                    consecutiveFailures = 0;
                    lastLogMs = 0;
                    _ = Task.Run(() => HandleRequestAsync(context));
                }
                catch (HttpListenerException) when (ct.IsCancellationRequested || !_isRunning)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    if (ct.IsCancellationRequested || !_isRunning)
                        break;

                    consecutiveFailures++;
                    long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    if (ListenerBackoff.ShouldLogError(consecutiveFailures, nowMs, lastLogMs))
                    {
                        lastLogMs = nowMs;
                        Log.Error($"[RimAssistant] HTTP listener loop error (failure #{consecutiveFailures} in series): {ex.Message}");
                    }

                    try
                    {
                        await Task.Delay(ListenerBackoff.DelayMs(consecutiveFailures), ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }
        }

        private async Task HandleRequestAsync(HttpListenerContext context)
        {
            if (!_requestSemaphore.Wait(0))
            {
                await ResponseWriter.SendJson(context, 503, ApiResult.Fail("server busy: too many concurrent requests (limit 15)")).ConfigureAwait(false);
                return;
            }

            try
            {
                string method = context.Request.HttpMethod?.ToUpperInvariant() ?? "GET";
                string path = context.Request.Url?.AbsolutePath ?? "/";
                if (path.Length > 1 && path.EndsWith("/"))
                {
                    path = path.TrimEnd('/');
                }

                // Cross-origin guard: browsers attach Origin to every cross-origin
                // request (simple POSTs included, which skip preflight), so rejecting
                // non-localhost Origins here stops drive-by control of the local API.
                string origin = context.Request.Headers["Origin"];
                if (!RequestGuard.IsOriginAllowed(origin))
                {
                    await ResponseWriter.SendJson(context, 403, ApiResult.Fail("cross-origin requests are not allowed"));
                    return;
                }

                // CORS is intentionally unsupported: no preflight pass, no ACAO headers.
                if (method == "OPTIONS")
                {
                    await ResponseWriter.SendJson(context, 403, ApiResult.Fail("cross-origin requests are not allowed"));
                    return;
                }

                if (method == "POST")
                {
                    if (context.Request.ContentLength64 > RequestGuard.MaxRequestBodyBytes)
                    {
                        await ResponseWriter.SendJson(context, 413, ApiResult.Fail($"request body too large: limit is {RequestGuard.MaxRequestBodyBytes} bytes"));
                        return;
                    }

                    if (context.Request.ContentLength64 < 0 && context.Request.HasEntityBody)
                    {
                        var readResult = await RequestBody.ReadAllBoundedAsync(context.Request.InputStream, RequestGuard.MaxRequestBodyBytes).ConfigureAwait(false);
                        if (readResult.TooLarge)
                        {
                            await ResponseWriter.SendJson(context, 413, ApiResult.Fail($"request body too large: limit is {RequestGuard.MaxRequestBodyBytes} bytes"));
                            return;
                        }

                        string body = RequestBody.DecodeUtf8(readResult.Bytes);
                        try
                        {
                            BodyCache.Add(context.Request, body ?? string.Empty);
                        }
                        catch
                        {
                            // In case already cached
                        }
                    }
                }

                if (method == "GET" && path == "/api/v1/health")
                {
                    await HandleHealthAsync(context);
                }
                else if (method == "GET" && path == "/api/v1/conversations")
                {
                    await HandleConversationsListAsync(context);
                }
                else if (method == "POST" && path == "/api/v1/conversations")
                {
                    await HandleConversationsCreateAsync(context);
                }
                else if (method == "POST" && path == "/api/v1/conversations/select")
                {
                    await HandleConversationsSelectAsync(context);
                }
                else if (method == "POST" && path == "/api/v1/conversations/rename")
                {
                    await HandleConversationsRenameAsync(context);
                }
                else if (method == "DELETE" && path == "/api/v1/conversations")
                {
                    await HandleConversationsDeleteAsync(context);
                }
                else if (method == "POST" && path == "/api/v1/chat")
                {
                    await HandleChatAsync(context);
                }
                else if (method == "POST" && path == "/api/v1/chat/stop")
                {
                    await HandleChatStopAsync(context);
                }
                else if (method == "GET" && path == "/api/v1/chat/history")
                {
                    await HandleChatHistoryAsync(context);
                }
                else if (method == "GET" && path == "/api/v1/logs")
                {
                    await HandleLogsAsync(context);
                }
                else if (method == "GET" && path == "/api/v1/tools")
                {
                    await HandleToolsAsync(context);
                }
                else if (method == "GET" && path == "/api/v1/automations")
                {
                    await HandleAutomationsGetAsync(context);
                }
                else if (method == "POST" && path == "/api/v1/automations")
                {
                    await HandleAutomationsPostAsync(context);
                }
                else if (method == "GET" && path == "/api/v1/goals")
                {
                    await HandleGoalsGetAsync(context);
                }
                else if (method == "POST" && path == "/api/v1/dev/start_colony")
                {
                    await HandleStartColonyAsync(context);
                }
                else if (method == "POST" && path == "/api/v1/dev/open_chat")
                {
                    await HandleDevOpenChatAsync(context);
                }
                else if (method == "POST" && path == "/api/v1/dev/open_knowledge_editor")
                {
                    await HandleDevOpenKnowledgeEditorAsync(context);
                }
                else if (method == "POST" && path == "/api/v1/dev/restore_knowledge_defaults")
                {
                    await HandleDevRestoreKnowledgeDefaultsAsync(context);
                }
                // dev-only: deterministically flip the priorities mask for conveyor acceptance.
                else if (method == "POST" && path == "/api/v1/dev/set_work_priorities")
                {
                    await HandleDevSetWorkPrioritiesAsync(context);
                }
                else if (method == "POST" && path == "/api/v1/dev/open_prompt_editor")
                {
                    await HandleDevOpenPromptEditorAsync(context);
                }
                else if (method == "GET" && path == "/api/v1/dev/prompt")
                {
                    await HandleDevPromptGetAsync(context);
                }
                else if (method == "POST" && path == "/api/v1/dev/prompt/set")
                {
                    await HandleDevPromptSetAsync(context);
                }
                else if (method == "POST" && path == "/api/v1/dev/prompt/propose")
                {
                    await HandleDevPromptProposeAsync(context);
                }
                else if (method == "POST" && path == "/api/v1/dev/save_user_note")
                {
                    await HandleDevSaveUserNoteAsync(context);
                }
                else if (method == "GET" && path == "/api/v1/dev/windows")
                {
                    await HandleDevWindowsAsync(context);
                }
                else if (method == "POST" && path == "/api/v1/dev/restart_server")
                {
                    await HandleDevRestartServerAsync(context);
                }
                else if (method == "POST" && path == "/api/v1/dev/exec_tool")
                {
                    await HandleDevExecToolAsync(context);
                }
                else
                {
                    await ResponseWriter.SendJson(context, 404, ApiResult.Fail("not found"));
                }
            }
            catch (RequestBodyTooLargeException)
            {
                await ResponseWriter.SendJson(context, 413, ApiResult.Fail($"request body too large: limit is {RequestGuard.MaxRequestBodyBytes} bytes"));
            }
            catch (Exception ex)
            {
                Log.Error($"[RimAssistant] Unhandled error in HTTP request handler: {ex}");
                try
                {
                    await ResponseWriter.SendJson(context, 500, ApiResult.Fail($"Internal server error: {ex.Message}"));
                }
                catch
                {
                    // Ignore client disconnection errors
                }
            }
            finally
            {
                _requestSemaphore.Release();
            }
        }

        private async Task HandleHealthAsync(HttpListenerContext context)
        {
            var settings = RimAssistant_Mod.Settings;
            var settingsDto = new
            {
                llm_base_url = settings?.LlmBaseUrl ?? "http://localhost:8090/v1",
                llm_model = settings?.LlmModel ?? RimAssistantSettings.DefaultLlmModel,
                http_port = settings?.HttpPort ?? 8766,
                max_iterations = settings?.MaxIterations ?? 0,
                context_limit_kchars = settings?.ContextLimitKChars ?? 32,
                llm_timeout_seconds = settings?.LlmTimeoutSeconds ?? 300,
                enable_dev_tools = settings?.EnableDevTools ?? false,
                enable_cheats = settings?.EnableCheats ?? false,
                agent_knowledge_enabled = settings?.AgentKnowledgeEnabled ?? false,
                thinking_level = settings?.ThinkingLevel ?? "off"
            };

            string version = typeof(AgentHttpServer).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";
            if (string.IsNullOrEmpty(version) || version == "0.0.0")
            {
                version = "0.1.0";
            }

            var healthData = new
            {
                mod_version = version,
                agent_busy = AgentBusy,
                agent_status = AgentLoop.AgentStatus ?? "idle",
                game_loaded = MainThreadDispatcher.IsGameLoaded,
                context_used = AgentLoop.LastContextUsed,
                context_limit = AgentLoop.LastContextLimit,
                tool_schema_chars = AgentLoop.LastToolSchemaChars,
                appended_chars = AgentLoop.LastAppendedChars,
                request_chars = AgentLoop.LastRequestChars,
                request_floor_chars = AgentLoop.LastRequestFloorChars,
                finish_reason = AgentLoop.LastFinishReason,
                settings = settingsDto
            };

            await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(healthData));
        }

        private async Task HandleChatAsync(HttpListenerContext context)
        {
            // Single-agent model: reject concurrent chat requests with 409 Conflict; the UI will show a banner.
            if (AgentBusy)
            {
                await ResponseWriter.SendJson(context, 409, ApiResult.Fail("agent busy"));
                return;
            }

            string bodyText = await ReadRequestBodyAsync(context.Request);

            if (string.IsNullOrWhiteSpace(bodyText))
            {
                await ResponseWriter.SendJson(context, 400, ApiResult.Fail("validation: request body is required"));
                return;
            }

            JObject json;
            try
            {
                json = JObject.Parse(bodyText);
            }
            catch (Exception ex)
            {
                await ResponseWriter.SendJson(context, 400, ApiResult.Fail($"validation: invalid JSON ({ex.Message})"));
                return;
            }

            string message = json["message"]?.ToString() ?? json["Message"]?.ToString();
            if (string.IsNullOrWhiteSpace(message))
            {
                await ResponseWriter.SendJson(context, 400, ApiResult.Fail("validation: 'message' field is required"));
                return;
            }

            string conversationId = json["conversation_id"]?.ToString() ?? json["conversationId"]?.ToString();
            if (!string.IsNullOrEmpty(conversationId) && ConversationStore.Get(conversationId) == null)
            {
                await ResponseWriter.SendJson(context, 404, ApiResult.Fail($"conversation not found: {conversationId}"));
                return;
            }

            var handlerWithConv = ChatHandlerWithConversation;
            var handler = ChatHandler;
            if (handlerWithConv == null && handler == null)
            {
                await ResponseWriter.SendJson(context, 503, ApiResult.Fail("agent not ready"));
                return;
            }

            try
            {
                // The per-LLM-call timeout (ModSettings.LlmTimeoutSeconds) is authoritative and
                // maps to TimeoutException/llm_timeout. An outer cancel here would be
                // indistinguishable from a user Stop and would report "Cancelled." instead.
                Task<string> chatTask = handlerWithConv != null
                    ? handlerWithConv(message, conversationId, default(CancellationToken))
                    : handler(message, default(CancellationToken));
                string reply = await chatTask;
                if (string.Equals(reply, ConversationErrors.MessageTooLong, StringComparison.OrdinalIgnoreCase))
                {
                    await ResponseWriter.SendJson(context, 400, ApiResult.Fail(ConversationErrors.MessageTooLong));
                    return;
                }

                var replyData = new
                {
                    reply = reply ?? string.Empty,
                    conversation_persisted = AgentLoop.LastTurnPersisted
                };
                await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(replyData));
            }
            catch (AgentBusyException)
            {
                // Acquire race lost inside AgentLoop (fast pre-check above is only an
                // optimization): the busy flag is taken under AgentLoop's lock, so this
                // is the authoritative 409 path.
                await ResponseWriter.SendJson(context, 409, ApiResult.Fail("agent busy"));
            }
            catch (OperationCanceledException)
            {
                var replyData = new { reply = "Cancelled." };
                await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(replyData));
            }
            catch (Exception ex)
            {
                Log.Error($"[RimAssistant] Error executing ChatHandler: {ex}");
                await ResponseWriter.SendJson(context, 500, ApiResult.Fail($"Agent execution error: {ex.Message}"));
            }
        }

        private async Task HandleChatStopAsync(HttpListenerContext context)
        {
            bool cancelled = AgentLoop.Cancel("http /chat/stop");
            var data = new { cancelled };
            await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(data));
        }

        private async Task HandleChatHistoryAsync(HttpListenerContext context)
        {
            int limit = 200;
            string limitParam = context.Request.QueryString["limit"];
            if (!string.IsNullOrEmpty(limitParam) && int.TryParse(limitParam, out int parsed) && parsed > 0)
            {
                limit = parsed;
            }

            string conversationId = context.Request.QueryString["conversation_id"]
                ?? context.Request.QueryString["conversationId"];

            if (string.IsNullOrEmpty(conversationId))
            {
                conversationId = ConversationStore.ActiveId;
            }
            else if (ConversationStore.Get(conversationId) == null)
            {
                await ResponseWriter.SendJson(context, 404, ApiResult.Fail($"conversation not found: {conversationId}"));
                return;
            }

            var messages = ConversationStore.Snapshot(conversationId, limit);
            var data = new
            {
                messages,
                context_used = AgentLoop.LastContextUsed,
                context_limit = AgentLoop.LastContextLimit,
                tool_schema_chars = AgentLoop.LastToolSchemaChars,
                appended_chars = AgentLoop.LastAppendedChars,
                request_chars = AgentLoop.LastRequestChars,
                request_floor_chars = AgentLoop.LastRequestFloorChars,
                finish_reason = AgentLoop.LastFinishReason
            };
            await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(data));
        }

        private async Task HandleConversationsListAsync(HttpListenerContext context)
        {
            string activeId = ConversationStore.ActiveId;
            var conversations = ConversationStore.List().Select(c => new
            {
                id = c.Id,
                title = c.Title,
                created = c.CreatedUtc.ToString("o"),
                messages_count = c.Messages?.Count ?? 0,
                is_active = string.Equals(c.Id, activeId, StringComparison.OrdinalIgnoreCase)
            }).ToList();

            var data = new { conversations };
            await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(data));
        }

        private async Task HandleConversationsCreateAsync(HttpListenerContext context)
        {
            string title = null;
            string body = await ReadRequestBodyAsync(context.Request);
            if (!string.IsNullOrWhiteSpace(body))
            {
                try
                {
                    var json = JObject.Parse(body);
                    title = json["title"]?.ToString() ?? json["Title"]?.ToString();
                }
                catch (Exception ex)
                {
                    await ResponseWriter.SendJson(context, 400, ApiResult.Fail($"validation: invalid JSON ({ex.Message})"));
                    return;
                }
            }

            var conv = ConversationStore.TryCreate(title, out string error);
            if (conv == null)
            {
                await ResponseWriter.SendJson(context, 400, ApiResult.Fail($"validation: {error}"));
                return;
            }
            ConversationStore.Select(conv.Id);

            var data = new
            {
                id = conv.Id,
                title = conv.Title,
                created = conv.CreatedUtc.ToString("o"),
                messages_count = 0,
                is_active = true
            };
            await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(data));
        }

        private async Task HandleConversationsSelectAsync(HttpListenerContext context)
        {
            string id = await ReadIdFromQueryOrBodyAsync(context);
            if (string.IsNullOrEmpty(id))
            {
                await ResponseWriter.SendJson(context, 400, ApiResult.Fail("validation: 'id' field is required"));
                return;
            }

            if (!ConversationStore.Select(id))
            {
                await ResponseWriter.SendJson(context, 404, ApiResult.Fail($"conversation not found: {id}"));
                return;
            }

            var data = new { selected = id };
            await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(data));
        }

        private async Task HandleConversationsRenameAsync(HttpListenerContext context)
        {
            string id = context.Request.QueryString["id"];
            string title = context.Request.QueryString["title"];

            string body = await ReadRequestBodyAsync(context.Request);
            if (!string.IsNullOrWhiteSpace(body))
            {
                try
                {
                    var json = JObject.Parse(body);
                    if (string.IsNullOrEmpty(id))
                        id = json["id"]?.ToString() ?? json["Id"]?.ToString();
                    if (string.IsNullOrEmpty(title))
                        title = json["title"]?.ToString() ?? json["Title"]?.ToString();
                }
                catch (Exception ex)
                {
                    await ResponseWriter.SendJson(context, 400, ApiResult.Fail($"validation: invalid JSON ({ex.Message})"));
                    return;
                }
            }

            if (string.IsNullOrEmpty(id))
            {
                await ResponseWriter.SendJson(context, 400, ApiResult.Fail("validation: 'id' field is required"));
                return;
            }

            if (string.IsNullOrWhiteSpace(title))
            {
                await ResponseWriter.SendJson(context, 400, ApiResult.Fail("validation: 'title' field is required and cannot be empty"));
                return;
            }

            if (!ConversationStore.Rename(id, title.Trim()))
            {
                await ResponseWriter.SendJson(context, 404, ApiResult.Fail($"conversation not found: {id}"));
                return;
            }

            var data = new
            {
                renamed = id,
                title = title.Trim()
            };
            await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(data));
        }

        private async Task HandleConversationsDeleteAsync(HttpListenerContext context)
        {
            string id = await ReadIdFromQueryOrBodyAsync(context);
            if (string.IsNullOrEmpty(id))
            {
                await ResponseWriter.SendJson(context, 400, ApiResult.Fail("validation: 'id' field is required"));
                return;
            }

            if (!ConversationStore.Delete(id))
            {
                await ResponseWriter.SendJson(context, 404, ApiResult.Fail($"conversation not found: {id}"));
                return;
            }

            var data = new
            {
                deleted = id,
                active = ConversationStore.ActiveId
            };
            await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(data));
        }

        private static async Task<string> ReadRequestBodyAsync(HttpListenerRequest request)
        {
            if (request == null)
                return null;

            if (BodyCache.TryGetValue(request, out string cached))
                return string.IsNullOrEmpty(cached) ? null : cached;

            if (!request.HasEntityBody)
                return null;

            var readResult = await RequestBody.ReadAllBoundedAsync(request.InputStream, RequestGuard.MaxRequestBodyBytes).ConfigureAwait(false);
            if (readResult.TooLarge)
            {
                throw new RequestBodyTooLargeException();
            }

            string body = RequestBody.DecodeUtf8(readResult.Bytes);
            try
            {
                BodyCache.Add(request, body ?? string.Empty);
            }
            catch
            {
                // In case already cached
            }

            return string.IsNullOrEmpty(body) ? null : body;
        }

        private static async Task<string> ReadIdFromQueryOrBodyAsync(HttpListenerContext context)
        {
            string id = context.Request.QueryString["id"];
            if (!string.IsNullOrEmpty(id))
                return id;

            string body = await ReadRequestBodyAsync(context.Request);
            if (!string.IsNullOrWhiteSpace(body))
            {
                try
                {
                    var json = JObject.Parse(body);
                    return json["id"]?.ToString() ?? json["Id"]?.ToString();
                }
                catch
                {
                    // Ignore parse errors here
                }
            }

            return null;
        }

        private async Task HandleLogsAsync(HttpListenerContext context)
        {
            int limit = AgentLog.DefaultLimit;
            string limitParam = context.Request.QueryString["limit"];
            if (!string.IsNullOrEmpty(limitParam) && int.TryParse(limitParam, out int parsed) && parsed > 0)
            {
                limit = parsed;
            }

            // The ring is the only backing store: entries older than the capacity are already gone,
            // so a limit above the capacity must behave exactly like "give me the whole ring".
            if (limit > AgentLog.Capacity)
            {
                limit = AgentLog.Capacity;
            }

            // The response admits it is only a tail: capacity/total_logged/returned let the caller
            // detect that the beginning of the session was evicted instead of assuming "no errors".
            var data = AgentLog.SnapshotPayload(limit);
            await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(data));
        }

        private async Task HandleToolsAsync(HttpListenerContext context)
        {
            var tools = ToolRegistry.Schemas();
            var data = new { tools };
            await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(data));
        }

        private async Task HandleStartColonyAsync(HttpListenerContext context)
        {
            if (RimAssistant_Mod.Settings == null || !RimAssistant_Mod.Settings.EnableDevTools)
            {
                await ResponseWriter.SendJson(context, 403, ApiResult.Fail("dev tools disabled"));
                return;
            }

            int waitMs = ColonyStartDecision.DefaultWaitMs;
            string body = await ReadRequestBodyAsync(context.Request);
            if (!string.IsNullOrWhiteSpace(body))
            {
                try
                {
                    var json = JObject.Parse(body);
                    waitMs = ColonyStartDecision.ResolveWaitMs(
                        ToolArgs.IntOr(json["wait_ms"] ?? json["waitMs"], ColonyStartDecision.DefaultWaitMs));
                }
                catch (Exception ex)
                {
                    await ResponseWriter.SendJson(context, 400, ApiResult.Fail($"validation: wait_ms must be an integer: {ex.Message}"));
                    return;
                }
            }

            // Transport ceiling: the conveyor keeps a 30 s HTTP timeout (tests/conveyor/smoke_test.py:227),
            // so the total response time must stay within ~25 s.
            int deadlineMs = ColonyStartDecision.EffectiveDeadlineMs(waitMs);
            string argsJson = "{\"wait_ms\":" + waitMs.ToString() + "}";

            try
            {
                // 1) State snapshot BEFORE enqueueing. We refuse only on the grounds that the world
                //    transition/generation is ALREADY running: "colony already exists" is not a refusal reason (step 34b
                //    raises a second devquick world in the same session).
                var preFlight = await MainThreadDispatcher.RunOnMainThread(() => ReadColonyWorldState());
                if (ColonyStartDecision.Decide(preFlight) == ColonyStartOutcome.Refuse409)
                {
                    AgentLog.DevCall("start_colony", argsJson, "refused",
                        "LongEventHandler.AnyEventNowOrWaiting=true: world transition or map generation already in progress");
                    await ResponseWriter.SendApiResult(context,
                        ApiResult<object>.Fail(ColonyStartDecision.AlreadyInProgressError, 409));
                    return;
                }

                // 2) The devquick transition itself is a separate short RPC.
                await MainThreadDispatcher.RunOnMainThread(() =>
                {
                    LongEventHandler.QueueLongEvent(() =>
                    {
                        Root_Play.SetupForQuickTestPlay();
                        PageUtility.InitGameStart();
                    }, "GeneratingMap", false, null);
                });

                // 3) Read-back instead of a blind started:true: readiness is measured by repeated
                //    short RPCs (each one a separate RunOnMainThread). The loop survives routine
                //    dropouts "RPC call abandoned: game world changed before execution" and main-thread
                //    hangs, and never exceeds the transport budget.
                var sw = System.Diagnostics.Stopwatch.StartNew();
                ColonyStartOutcome outcome = ColonyStartOutcome.KeepWaiting;
                ColonyStartOutcome lastOutcome = ColonyStartOutcome.KeepWaiting;
                int sameOutcomeInARow = 0;
                int probes = 0;
                int probeFailures = 0;
                var latest = default(ColonyWorldSnapshot);

                while (true)
                {
                    probes++;
                    ColonyWorldSnapshot? read = await ProbeColonyWorldStateAsync();

                    if (read.HasValue)
                    {
                        latest = read.Value;
                        ColonyStartOutcome decision = ColonyStartDecision.Decide(latest);
                        int streak = decision == lastOutcome ? sameOutcomeInARow + 1 : 1;

                        // A terminal verdict is accepted only when confirmed consecutively: between two
                        // vanilla LongEvents ("GeneratingMap" and "DevquickStarting" from InitGameStart)
                        // a frame occurs with an empty queue and a not-yet-ready map.
                        if (ColonyStartDecision.IsTerminalConfirmed(decision, lastOutcome, streak))
                        {
                            outcome = decision;
                            break;
                        }

                        sameOutcomeInARow = streak;
                        lastOutcome = decision;
                    }
                    else
                    {
                        probeFailures++;
                        sameOutcomeInARow = 0;
                        lastOutcome = ColonyStartOutcome.KeepWaiting;
                    }

                    if (ColonyStartDecision.ShouldStopWaiting(sw.ElapsedMilliseconds, deadlineMs))
                    {
                        break;
                    }

                    int delayMs = ColonyStartDecision.NextPollDelayMs(sw.ElapsedMilliseconds, deadlineMs);
                    if (delayMs > 0)
                    {
                        await Task.Delay(delayMs);
                    }
                }

                long waitedMs = sw.ElapsedMilliseconds;
                string capNote = ColonyStartDecision.IsCappedByTransport(waitMs, deadlineMs)
                    ? ColonyStartDecision.TransportCapNote(deadlineMs)
                    : null;

                bool worldReady = outcome == ColonyStartOutcome.Success;
                bool generationFailed = outcome == ColonyStartOutcome.Failed;
                string note = generationFailed
                    ? CombineNotes(ColonyStartDecision.NoColonyLoadedError, capNote)
                    : worldReady
                        ? capNote
                        : CombineNotes(ColonyStartDecision.StillGeneratingNote(waitedMs), capNote);
                int colonists = generationFailed ? 0 : (latest.MapReady ? latest.Colonists : 0);

                var data = new
                {
                    started = true,
                    queued = true,
                    world_ready = worldReady,
                    colonists = colonists,
                    waited_ms = waitedMs,
                    note = note
                };

                if (generationFailed)
                {
                    AgentLog.DevCall("start_colony", argsJson, "error",
                        $"world generation finished but no colony is loaded (waited={waitedMs}ms, probes={probes}, probes_failed={probeFailures}, game={latest.GameLoaded}, world={latest.WorldReady}, map={latest.MapReady})");
                    var failed = new ApiResult<object>
                    {
                        Success = false,
                        Data = data,
                        Errors = new List<string> { ColonyStartDecision.NoColonyLoadedError }
                    };
                    await ResponseWriter.SendApiResult(context, failed);
                    return;
                }

                if (worldReady)
                {
                    AgentLog.DevCall("start_colony", argsJson, "ok",
                        $"world ready in {waitedMs}ms, colonists={latest.Colonists} (probes={probes}, probes_failed={probeFailures})");
                    await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(data));
                    return;
                }

                // The deadline arrived while generation is still running (or the state was not confirmed):
                // we keep the transport success, but honesty is carried by world_ready:false and note.
                AgentLog.DevCall("start_colony", argsJson, "pending",
                    $"still generating after {waitedMs}ms (probes={probes}, probes_failed={probeFailures})");
                await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(data));
            }
            catch (Exception ex)
            {
                Log.Error($"[RimAssistant] Failed to start dev colony: {ex}");
                AgentLog.DevCall("start_colony", argsJson, "error", "exception: " + ex.Message);
                await ResponseWriter.SendJson(context, 500, ApiResult.Fail($"Failed to start colony: {ex.Message}"));
            }
        }

        /// <summary>
        /// Captures the world state on the main thread. Only public members of the vanilla 1.6 API:
        /// are reachable outside <see cref="LongEventHandler"/> — only <c>AnyEventNowOrWaiting</c>
        /// (<c>currentEvent</c> — private, <c>currentEventDelta</c>/<c>EventsListingDebugString</c>/
        /// (<c>QueueHasEventsForTag</c> is absent in Krafs.Rimworld.Ref 1.6.4518).
        /// </summary>
        private static ColonyWorldSnapshot ReadColonyWorldState()
        {
            var snapshot = new ColonyWorldSnapshot
            {
                LongEventActive = LongEventHandler.AnyEventNowOrWaiting,
                GameLoaded = Current.Game != null,
                WorldReady = Find.World != null,
                MapReady = Find.CurrentMap != null,
                Colonists = 0
            };

            if (snapshot.MapReady)
            {
                snapshot.Colonists = Find.CurrentMap.mapPawns?.FreeColonistsCount ?? 0;
            }

            return snapshot;
        }

        /// <summary>
        /// One short read-back RPC. null if no answer was received: RPCs that survived a world change
        /// drop routinely with "RPC call abandoned: game world changed before execution", and a
        /// hung main thread is bounded by <see cref="ColonyStartDecision.ProbeGuardMs"/>
        /// so the answer never exceeds the transport budget. The polling loop keeps polling.
        /// </summary>
        private static async Task<ColonyWorldSnapshot?> ProbeColonyWorldStateAsync()
        {
            Task<ColonyWorldSnapshot> probe;
            try
            {
                probe = MainThreadDispatcher.RunOnMainThread(() => ReadColonyWorldState());
            }
            catch (Exception)
            {
                return null;
            }

            // An exception from a cancelled/hung RPC must be observable, otherwise Player.log
            // noises with unobserved task exception; meanwhile the polling failure is visible in /logs.
            // Deliberately without await: the observer has nothing to wait for — it only swallows the exception.
            _ = probe.ContinueWith(t => ObserveProbeFault(t), TaskContinuationOptions.OnlyOnFaulted);

            Task finished = await Task.WhenAny(probe, Task.Delay(ColonyStartDecision.ProbeGuardMs)).ConfigureAwait(false);
            if (finished != probe)
            {
                return null;
            }

            try
            {
                return await probe.ConfigureAwait(false);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Observes the exception of a hung/cancelled read-back RPC (a routine outcome on world change:
        /// "RPC call abandoned: game world changed before execution"), so it does not become
        /// an unobserved task exception, and marks the polling failure in /logs.
        /// </summary>
        private static void ObserveProbeFault(Task task)
        {
            AggregateException aggregate = task?.Exception;
            if (aggregate == null)
                return;

            Exception fault = aggregate.GetBaseException();
            AgentLog.Error("colony_start_probe", fault?.Message ?? "probe failed");
        }

        private static string CombineNotes(string primary, string secondary)
        {
            if (string.IsNullOrEmpty(primary))
                return string.IsNullOrEmpty(secondary) ? null : secondary;
            if (string.IsNullOrEmpty(secondary))
                return primary;
            return primary + "; " + secondary;
        }

        private async Task HandleDevOpenChatAsync(HttpListenerContext context)
        {
            if (RimAssistant_Mod.Settings == null || !RimAssistant_Mod.Settings.EnableDevTools)
            {
                await ResponseWriter.SendJson(context, 403, ApiResult.Fail("dev tools disabled"));
                return;
            }

            try
            {
                await MainThreadDispatcher.RunOnMainThread(() =>
                {
                    Window_AIChat.OpenOrFocus();
                });

                var data = new { opened = true };
                await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(data));
            }
            catch (Exception ex)
            {
                Log.Error($"[RimAssistant] Failed to open dev chat window: {ex}");
                await ResponseWriter.SendJson(context, 500, ApiResult.Fail($"Failed to open chat: {ex.Message}"));
            }
        }

        private async Task HandleDevOpenKnowledgeEditorAsync(HttpListenerContext context)
        {
            if (RimAssistant_Mod.Settings == null || !RimAssistant_Mod.Settings.EnableDevTools)
            {
                await ResponseWriter.SendJson(context, 403, ApiResult.Fail("dev tools disabled"));
                return;
            }

            try
            {
                await MainThreadDispatcher.RunOnMainThread(() =>
                {
                    Window_KnowledgeEditor.OpenOrFocus();
                });

                var data = new { opened = true };
                await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(data));
            }
            catch (Exception ex)
            {
                Log.Error($"[RimAssistant] Failed to open dev knowledge editor window: {ex}");
                await ResponseWriter.SendJson(context, 500, ApiResult.Fail($"Failed to open knowledge editor: {ex.Message}"));
            }
        }

        private async Task HandleDevRestoreKnowledgeDefaultsAsync(HttpListenerContext context)
        {
            if (RimAssistant_Mod.Settings == null || !RimAssistant_Mod.Settings.EnableDevTools)
            {
                await ResponseWriter.SendJson(context, 403, ApiResult.Fail("dev tools disabled"));
                return;
            }

            try
            {
                int n = RimAssistant.Core.KnowledgeStore.RestoreFromSeed();
                bool persisted = RimAssistant.Core.KnowledgeStore.Save();

                var data = new { restored = n, persisted };
                await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(data));
            }
            catch (Exception ex)
            {
                Log.Error($"[RimAssistant] Failed to restore knowledge defaults: {ex}");
                await ResponseWriter.SendJson(context, 500, ApiResult.Fail($"Failed to restore knowledge defaults: {ex.Message}"));
            }
        }

        // dev-only: deterministically flip the priorities mask for conveyor acceptance.
        private async Task HandleDevSetWorkPrioritiesAsync(HttpListenerContext context)
        {
            if (RimAssistant_Mod.Settings == null || !RimAssistant_Mod.Settings.EnableDevTools)
            {
                await ResponseWriter.SendJson(context, 403, ApiResult.Fail("dev tools disabled"));
                return;
            }

            string body = await ReadRequestBodyAsync(context.Request);
            if (string.IsNullOrWhiteSpace(body))
            {
                await ResponseWriter.SendJson(context, 400, ApiResult.Fail("enabled (bool) is required"));
                return;
            }

            bool enabled;
            try
            {
                var json = JObject.Parse(body);
                var token = json["enabled"] ?? json["Enabled"];
                if (token == null || token.Type != JTokenType.Boolean)
                {
                    await ResponseWriter.SendJson(context, 400, ApiResult.Fail("enabled (bool) is required"));
                    return;
                }
                enabled = token.Value<bool>();
            }
            catch (Exception ex)
            {
                await ResponseWriter.SendJson(context, 400, ApiResult.Fail($"enabled (bool) is required: {ex.Message}"));
                return;
            }

            try
            {
                bool readBack = false;
                await MainThreadDispatcher.RunOnMainThread(() =>
                {
                    if (Find.PlaySettings != null)
                    {
                        Find.PlaySettings.useWorkPriorities = enabled;
                        readBack = Find.PlaySettings.useWorkPriorities;
                    }
                    else
                    {
                        readBack = enabled;
                    }
                });

                var data = new { use_work_priorities = readBack };
                await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(data));
            }
            catch (Exception ex)
            {
                Log.Error($"[RimAssistant] Failed to set work priorities: {ex}");
                await ResponseWriter.SendJson(context, 500, ApiResult.Fail($"Failed to set work priorities: {ex.Message}"));
            }
        }

        private async Task HandleDevOpenPromptEditorAsync(HttpListenerContext context)
        {
            if (RimAssistant_Mod.Settings == null || !RimAssistant_Mod.Settings.EnableDevTools)
            {
                await ResponseWriter.SendJson(context, 403, ApiResult.Fail("dev tools disabled"));
                return;
            }

            try
            {
                await MainThreadDispatcher.RunOnMainThread(() =>
                {
                    Window_PromptEditor.OpenOrFocus();
                });

                var data = new { opened = true };
                await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(data));
            }
            catch (Exception ex)
            {
                Log.Error($"[RimAssistant] Failed to open dev prompt editor window: {ex}");
                await ResponseWriter.SendJson(context, 500, ApiResult.Fail($"Failed to open prompt editor: {ex.Message}"));
            }
        }

        private async Task HandleDevPromptGetAsync(HttpListenerContext context)
        {
            if (RimAssistant_Mod.Settings == null || !RimAssistant_Mod.Settings.EnableDevTools)
            {
                await ResponseWriter.SendJson(context, 403, ApiResult.Fail("dev tools disabled"));
                return;
            }

            string effective = AgentLoop.BuildSystemPrompt() ?? string.Empty;
            int chars = effective.Length;
            string preview = chars <= 300 ? effective : effective.Substring(0, 300);
            string knowledgeIndex = KnowledgeIndexBlock.Build(KnowledgeStore.List());
            int bodyChars = Math.Max(0, effective.Length - (knowledgeIndex?.Length ?? 0));

            var data = new
            {
                @using = PromptOverrideStore.HasOverride ? "custom" : "builtin",
                chars = chars,
                body_chars = bodyChars,
                text_preview = preview
            };

            await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(data));
        }

        private async Task HandleDevPromptSetAsync(HttpListenerContext context)
        {
            if (RimAssistant_Mod.Settings == null || !RimAssistant_Mod.Settings.EnableDevTools)
            {
                await ResponseWriter.SendJson(context, 403, ApiResult.Fail("dev tools disabled"));
                return;
            }

            string bodyText = await ReadRequestBodyAsync(context.Request);

            string text = null;
            if (!string.IsNullOrWhiteSpace(bodyText))
            {
                try
                {
                    JObject json = JObject.Parse(bodyText);
                    text = json["text"]?.ToString() ?? json["Text"]?.ToString();
                }
                catch (Exception ex)
                {
                    await ResponseWriter.SendJson(context, 400, ApiResult.Fail($"validation: invalid JSON ({ex.Message})"));
                    return;
                }
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                if (!PromptOverrideStore.Clear())
                {
                    await ResponseWriter.SendJson(context, 500, ApiResult.Fail("failed to persist prompt override reset"));
                    return;
                }

                string effective = AgentLoop.BuildSystemPrompt() ?? string.Empty;
                var data = new
                {
                    @using = "builtin",
                    chars = effective.Length
                };
                await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(data));
            }
            else
            {
                if (!PromptOverrideStore.Set(text, out string error))
                {
                    bool persistFailure = error != null && error.StartsWith("failed to persist", StringComparison.Ordinal);
                    await ResponseWriter.SendJson(context, persistFailure ? 500 : 400,
                        ApiResult.Fail(persistFailure ? error : $"validation: {error}"));
                    return;
                }

                var data = new
                {
                    @using = "custom",
                    chars = text.Length
                };
                await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(data));
            }
        }

        private async Task HandleDevPromptProposeAsync(HttpListenerContext context)
        {
            if (RimAssistant_Mod.Settings == null || !RimAssistant_Mod.Settings.EnableDevTools)
            {
                await ResponseWriter.SendJson(context, 403, ApiResult.Fail("dev tools disabled"));
                return;
            }

            string bodyText = await ReadRequestBodyAsync(context.Request);

            string hint = null;
            if (!string.IsNullOrWhiteSpace(bodyText))
            {
                try
                {
                    JObject json = JObject.Parse(bodyText);
                    hint = json["hint"]?.ToString() ?? json["Hint"]?.ToString();
                }
                catch (Exception ex)
                {
                    await ResponseWriter.SendJson(context, 400, ApiResult.Fail($"validation: invalid JSON ({ex.Message})"));
                    return;
                }
            }

            string currentPrompt = AgentLoop.BuildSystemPrompt() ?? string.Empty;
            var messages = PromptPatch.BuildMessages(currentPrompt, hint);

            LlmResponse resp;
            try
            {
                resp = await LlmClient.CompleteAsync(messages, null).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                await ResponseWriter.SendJson(context, 502, ApiResult.Fail("llm: " + ex.Message));
                return;
            }

            var (changes, parseError) = PromptPatch.ParseChanges(resp?.Content);

            var changesList = changes.Select(c => new
            {
                index = c.Index,
                old = c.Old,
                @new = c.New,
                reason = c.Reason
            }).ToList();

            var data = new
            {
                changes = changesList,
                llm_chars = (resp?.Content ?? string.Empty).Length,
                parse_error = parseError
            };

            await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(data));
        }

        private async Task HandleDevSaveUserNoteAsync(HttpListenerContext context)
        {
            if (RimAssistant_Mod.Settings == null || !RimAssistant_Mod.Settings.EnableDevTools)
            {
                await ResponseWriter.SendJson(context, 403, ApiResult.Fail("dev tools disabled"));
                return;
            }

            string bodyText = await ReadRequestBodyAsync(context.Request);

            if (string.IsNullOrWhiteSpace(bodyText))
            {
                await ResponseWriter.SendJson(context, 400, ApiResult.Fail("validation: request body is required"));
                return;
            }

            JObject json;
            try
            {
                json = JObject.Parse(bodyText);
            }
            catch (Exception ex)
            {
                await ResponseWriter.SendJson(context, 400, ApiResult.Fail($"validation: invalid JSON ({ex.Message})"));
                return;
            }

            string topic = json["topic"]?.ToString() ?? json["Topic"]?.ToString();
            if (string.IsNullOrWhiteSpace(topic))
            {
                await ResponseWriter.SendJson(context, 400, ApiResult.Fail("validation: topic cannot be empty"));
                return;
            }

            bool delete = (bool?)json["delete"] ?? (bool?)json["Delete"] ?? false;
            if (delete)
            {
                bool deleted = KnowledgeStore.Delete(topic);
                bool persisted = deleted && KnowledgeStore.Save();
                var data = new { deleted, persisted };
                await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(data));
            }
            else
            {
                string text = json["text"]?.ToString() ?? json["Text"]?.ToString();
                string guardErr = KnowledgeGuard.RejectForbiddenWords(topic + " " + (text ?? string.Empty));
                if (guardErr != null)
                {
                    await ResponseWriter.SendJson(context, 400, ApiResult.Fail($"validation: {guardErr}"));
                    return;
                }

                string err;
                string oldPreview;
                if (!KnowledgeStore.TryUpsert(topic, text ?? "", "user", 0, out err, out oldPreview))
                {
                    await ResponseWriter.SendJson(context, 400, ApiResult.Fail($"validation: {err}"));
                    return;
                }
                bool persisted = KnowledgeStore.Save();
                var data = new { saved = true, persisted };
                await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(data));
            }
        }

        private async Task HandleDevWindowsAsync(HttpListenerContext context)
        {
            if (RimAssistant_Mod.Settings == null || !RimAssistant_Mod.Settings.EnableDevTools)
            {
                await ResponseWriter.SendJson(context, 403, ApiResult.Fail("dev tools disabled"));
                return;
            }

            try
            {
                List<string> titles = null;
                await MainThreadDispatcher.RunOnMainThread(() =>
                {
                    titles = new List<string>();
                    var windows = Find.WindowStack?.Windows;
                    if (windows != null)
                    {
                        foreach (var w in windows)
                        {
                            titles.Add(w?.optionalTitle ?? string.Empty);
                        }
                    }
                });

                var data = new { windows = titles ?? new List<string>() };
                await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(data));
            }
            catch (Exception ex)
            {
                Log.Error($"[RimAssistant] Failed to list windows: {ex}");
                await ResponseWriter.SendJson(context, 500, ApiResult.Fail($"Failed to list windows: {ex.Message}"));
            }
        }

        private async Task HandleDevRestartServerAsync(HttpListenerContext context)
        {
            if (RimAssistant_Mod.Settings == null || !RimAssistant_Mod.Settings.EnableDevTools)
            {
                await ResponseWriter.SendJson(context, 403, ApiResult.Fail("dev tools disabled"));
                return;
            }

            string bodyText = await ReadRequestBodyAsync(context.Request);

            int currentPort = RimAssistant_Mod.Settings?.HttpPort ?? 8766;
            int targetPort = currentPort;

            if (!string.IsNullOrWhiteSpace(bodyText))
            {
                try
                {
                    JObject json = JObject.Parse(bodyText);
                    var portToken = json["port"] ?? json["Port"];
                    if (portToken != null && int.TryParse(portToken.ToString(), out int port))
                    {
                        if (port >= 1 && port <= 65535)
                        {
                            targetPort = port;
                        }
                        else
                        {
                            await ResponseWriter.SendJson(context, 400, ApiResult.Fail("validation: port must be between 1 and 65535"));
                            return;
                        }
                    }
                }
                catch (Exception ex)
                {
                    await ResponseWriter.SendJson(context, 400, ApiResult.Fail($"validation: invalid JSON ({ex.Message})"));
                    return;
                }
            }

            if (!HttpBindProbe.PortAvailable(targetPort, currentPort))
            {
                await ResponseWriter.SendJson(context, 400, ApiResult.Fail($"validation: port {targetPort} is not available"));
                return;
            }

            int previousPort = currentPort;
            if (RimAssistant_Mod.Settings != null)
            {
                RimAssistant_Mod.Settings.HttpPort = targetPort;
                try
                {
                    _ = MainThreadDispatcher.RunOnMainThread(() =>
                    {
                        RimAssistant_Mod.Instance?.WriteSettings();
                    });
                }
                catch
                {
                    // Ignore if dispatcher not yet running
                }
            }

            var data = new { restarted = true, port = targetPort };

            // IMPORTANT ORDERING: the response must be fully written/flushed BEFORE the listener is disposed
            await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(data));

            _ = Task.Run(async () =>
            {
                await Task.Delay(300).ConfigureAwait(false);
                if (!RestartServer(out string error))
                {
                    if (RimAssistant_Mod.Settings != null)
                    {
                        RimAssistant_Mod.Settings.HttpPort = previousPort;
                        try
                        {
                            _ = MainThreadDispatcher.RunOnMainThread(() =>
                            {
                                RimAssistant_Mod.Instance?.WriteSettings();
                            });
                        }
                        catch
                        {
                            // Ignore if dispatcher not yet running
                        }
                    }

                    RestartServer(out _);
                    AgentLog.Error("http_bind", $"restart_server failed: {error}; rolled back to port {previousPort}");
                }
            });
        }

        private async Task HandleDevExecToolAsync(HttpListenerContext context)
        {
            if (RimAssistant_Mod.Settings == null || !RimAssistant_Mod.Settings.EnableDevTools)
            {
                await ResponseWriter.SendJson(context, 403, ApiResult.Fail("dev tools disabled"));
                return;
            }

            string bodyText = await ReadRequestBodyAsync(context.Request);

            if (string.IsNullOrWhiteSpace(bodyText))
            {
                await ResponseWriter.SendJson(context, 400, ApiResult.Fail("validation: request body is required"));
                return;
            }

            JObject json;
            try
            {
                json = JObject.Parse(bodyText);
            }
            catch (Exception ex)
            {
                await ResponseWriter.SendJson(context, 400, ApiResult.Fail($"validation: invalid JSON ({ex.Message})"));
                return;
            }

            string name = json["name"]?.ToString() ?? json["Name"]?.ToString();
            if (string.IsNullOrWhiteSpace(name))
            {
                await ResponseWriter.SendJson(context, 400, ApiResult.Fail("validation: 'name' field is required"));
                return;
            }

            var argsToken = json["args"] ?? json["Args"];
            string argsJson = null;
            if (argsToken != null && argsToken.Type != JTokenType.Null)
            {
                argsJson = argsToken is JObject || argsToken is JArray
                    ? argsToken.ToString(Formatting.None)
                    : argsToken.ToString();
            }

            string rawExecutionResult = await ToolRegistry.Execute(name, argsJson).ConfigureAwait(false);

            JObject parsedResult;
            try
            {
                var token = JToken.Parse(rawExecutionResult);
                parsedResult = token as JObject ?? new JObject { ["value"] = token };
            }
            catch
            {
                parsedResult = new JObject { ["raw"] = rawExecutionResult };
            }

            bool isOk = ToolOutcome.IsOk(parsedResult);
            string status = ToolOutcome.StatusOf(isOk);
            string detail = rawExecutionResult ?? string.Empty;
            if (detail.Length > 300)
            {
                detail = detail.Substring(0, 300);
            }
            bool? isCheat = ToolRegistry.IsCheatTool(name) ? (bool?)true : null;
            AgentLog.ToolCall(name, argsJson, status, detail, isCheat);

            // Conveyor steps intentionally invoke failing tools (e.g. bad = exec_tool(...) in smoke_test.py:617, 694, 746, 767, 782, 826, 964, 980, 990, 1029)
            // via http(), which raises RuntimeError on success:false envelopes. Therefore, tool failure is
            // represented by the honest data.tool_ok / data.status fields, while transport success remains success:true (HTTP 200).
            var data = new
            {
                tool = name,
                cheat = isCheat,
                tool_ok = isOk,
                status = status,
                result = parsedResult
            };

            await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(data));
        }

        private class ActionDispatchResult
        {
            public int StatusCode;
            public string ErrorMessage;
            public object Data;
        }

        private static object BuildAutomationsSnapshot(AutomationsComponent comp)
        {
            object pendingDto = null;
            if (comp.pending != null)
            {
                pendingDto = new
                {
                    name = comp.pending.name,
                    trigger_mode = comp.pending.trigger?.mode.ToString().ToLowerInvariant(),
                    target_def_name = comp.pending.trigger?.thingDefName,
                    target_count = comp.pending.trigger?.count ?? 0,
                    selector_type = comp.pending.source?.selectorType,
                    area_ref = comp.pending.source?.areaRef.ToString().ToLowerInvariant(),
                    zone_id = comp.pending.source?.zoneId ?? -1,
                    radius_cells = comp.pending.source?.radiusCells ?? 30,
                    def_names = comp.pending.source?.defNames ?? new List<string>(),
                    wild_only = comp.pending.source?.wildOnly ?? false,
                    action = comp.pending.action?.designationDefName,
                    cleanup = comp.pending.action?.cleanup == CleanupPolicy.None ? "none" : "own_only",
                    limit_per_pass = comp.pending.limitPerPass,
                    sort_mode = comp.pending.sortMode ?? "score",
                    note = comp.pending.note
                };
            }

            var rulesDto = new List<object>();
            if (comp.rules != null)
            {
                foreach (var r in comp.rules)
                {
                    if (r == null) continue;
                    rulesDto.Add(new
                    {
                        id = r.id,
                        name = r.name,
                        enabled = r.enabled,
                        dry_run = r.dryRun,
                        trigger_mode = r.trigger?.mode.ToString().ToLowerInvariant(),
                        target_def_name = r.trigger?.thingDefName,
                        target_count = r.trigger?.count ?? 0,
                        selector_type = r.source?.selectorType,
                        area_ref = r.source?.areaRef.ToString().ToLowerInvariant(),
                        zone_id = r.source?.zoneId ?? -1,
                        radius_cells = r.source?.radiusCells ?? 30,
                        def_names = r.source?.defNames ?? new List<string>(),
                        wild_only = r.source?.wildOnly ?? false,
                        action = r.action?.designationDefName,
                        cleanup = r.action?.cleanup == CleanupPolicy.None ? "none" : "own_only",
                        map_tile = r.mapTile,
                        interval_ticks = r.intervalTicks,
                        limit_per_pass = r.limitPerPass,
                        sort_mode = r.sortMode ?? "score",
                        last_pass_summary = r.lastPassSummary,
                        last_run_tick = r.lastRunTick,
                        owned_designations = r.ownThings?.Count ?? 0
                    });
                }
            }

            var rawLog = comp.decisionLog ?? new List<string>();
            int logStart = Math.Max(0, rawLog.Count - 10);
            var logDto = rawLog.Skip(logStart).ToList();

            return new
            {
                enabled = comp.colonyEnabled,
                colony_enabled = comp.colonyEnabled,
                system_disabled = RimAssistant_Mod.Settings?.AutomationsDisabled == true,
                owned_designations = comp.OwnedDesignationCount(),
                pending = pendingDto,
                rules = rulesDto,
                log = logDto,
                decision_log = logDto
            };
        }

        private async Task HandleAutomationsGetAsync(HttpListenerContext context)
        {
            object snapshot = await MainThreadDispatcher.RunOnMainThread(() =>
            {
                var comp = AutomationsComponent.Get();
                if (comp == null)
                {
                    return null;
                }
                return BuildAutomationsSnapshot(comp);
            }).ConfigureAwait(false);

            if (snapshot == null)
            {
                await ResponseWriter.SendJson(context, 503, ApiResult.Fail("game not loaded"));
                return;
            }

            await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(snapshot));
        }

        private async Task HandleGoalsGetAsync(HttpListenerContext context)
        {
            object snapshot = await MainThreadDispatcher.RunOnMainThread(() =>
            {
                var comp = AutomationsComponent.Get();
                if (comp == null)
                {
                    return null;
                }
                return comp.BuildGoalsSnapshot(Find.CurrentMap);
            }).ConfigureAwait(false);

            if (snapshot == null)
            {
                await ResponseWriter.SendJson(context, 503, ApiResult.Fail("game not loaded"));
                return;
            }

            await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(snapshot));
        }

        private async Task HandleAutomationsPostAsync(HttpListenerContext context)
        {
            if (RimAssistant_Mod.Settings == null || !RimAssistant_Mod.Settings.EnableDevTools)
            {
                await ResponseWriter.SendJson(context, 403, ApiResult.Fail("dev tools disabled"));
                return;
            }

            string body = await ReadRequestBodyAsync(context.Request).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(body))
            {
                await ResponseWriter.SendJson(context, 400, ApiResult.Fail("validation: request body is required"));
                return;
            }

            JObject json;
            try
            {
                json = JObject.Parse(body);
            }
            catch (Exception ex)
            {
                await ResponseWriter.SendJson(context, 400, ApiResult.Fail("validation: invalid JSON: " + ex.Message));
                return;
            }

            bool isPropose = false;
            JObject proposalJson = json;

            string action = null;
            if (json["action"] is JObject)
            {
                isPropose = true;
            }
            else
            {
                action = json["action"]?.ToString();
                if (string.IsNullOrWhiteSpace(action))
                {
                    if (json["trigger"] != null && json["source"] != null)
                    {
                        isPropose = true;
                    }
                    else
                    {
                        await ResponseWriter.SendJson(context, 400, ApiResult.Fail("validation: 'action' field is required"));
                        return;
                    }
                }
                else
                {
                    action = action.Trim().ToLowerInvariant();
                    if (action == "propose")
                    {
                        isPropose = true;
                        if (json["rule"] is JObject ruleObj)
                        {
                            proposalJson = ruleObj;
                        }
                        else if (json["pipeline_action"] is JObject pipelineAction)
                        {
                            proposalJson = (JObject)json.DeepClone();
                            proposalJson["action"] = pipelineAction;
                            proposalJson.Remove("pipeline_action");
                        }
                        else if (json["rule_action"] is JObject ruleAction)
                        {
                            proposalJson = (JObject)json.DeepClone();
                            proposalJson["action"] = ruleAction;
                            proposalJson.Remove("rule_action");
                        }
                    }
                }
            }

            if (isPropose)
            {
                if (!AutomationOps.TryParsePipelineProposal(proposalJson, out var proposal, out string parseError))
                {
                    await ResponseWriter.SendJson(context, 400, ApiResult.Fail(parseError)).ConfigureAwait(false);
                    return;
                }

                var dispatch = await MainThreadDispatcher.RunOnMainThread(() =>
                {
                    var comp = AutomationsComponent.Get();
                    if (comp == null)
                    {
                        return new ActionDispatchResult { StatusCode = 503, ErrorMessage = "game not loaded" };
                    }

                    proposal.mapTile = Find.CurrentMap?.Tile ?? -1;
                    if (Find.TickManager != null)
                    {
                        proposal.createdTick = Find.TickManager.TicksGame;
                    }
                    comp.AddPending(proposal);
                    return new ActionDispatchResult { StatusCode = 200, Data = BuildAutomationsSnapshot(comp) };
                }).ConfigureAwait(false);

                if (dispatch.StatusCode != 200)
                {
                    await ResponseWriter.SendJson(context, dispatch.StatusCode, ApiResult.Fail(dispatch.ErrorMessage));
                    return;
                }

                await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(dispatch.Data));
                return;
            }

            if (action == "approve" || action == "reject")
            {
                var dispatch = await MainThreadDispatcher.RunOnMainThread(() =>
                {
                    var comp = AutomationsComponent.Get();
                    if (comp == null)
                    {
                        return new ActionDispatchResult { StatusCode = 503, ErrorMessage = "game not loaded" };
                    }

                    if (action == "approve")
                    {
                        comp.ApprovePending();
                    }
                    else
                    {
                        comp.RejectPending();
                    }

                    return new ActionDispatchResult { StatusCode = 200, Data = BuildAutomationsSnapshot(comp) };
                }).ConfigureAwait(false);

                if (dispatch.StatusCode != 200)
                {
                    await ResponseWriter.SendJson(context, dispatch.StatusCode, ApiResult.Fail(dispatch.ErrorMessage));
                    return;
                }

                await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(dispatch.Data));
                return;
            }

            if (action == "toggle" || action == "delete" || action == "run_now")
            {
                if (json["id"] == null || json["id"].Type == JTokenType.Null || !int.TryParse(json["id"].ToString(), out int ruleId))
                {
                    await ResponseWriter.SendJson(context, 400, ApiResult.Fail("validation: 'id' field is required"));
                    return;
                }

                var dispatch = await MainThreadDispatcher.RunOnMainThread(() =>
                {
                    var comp = AutomationsComponent.Get();
                    if (comp == null)
                    {
                        return new ActionDispatchResult { StatusCode = 503, ErrorMessage = "game not loaded" };
                    }

                    var rule = comp.FindRule(ruleId);
                    if (rule == null)
                    {
                        return new ActionDispatchResult { StatusCode = 404, ErrorMessage = $"rule not found: {ruleId}" };
                    }

                    if (action == "toggle")
                    {
                        rule.enabled = !rule.enabled;
                    }
                    else if (action == "delete")
                    {
                        comp.DeleteRule(ruleId);
                    }
                    else if (action == "run_now")
                    {
                        comp.RunRuleNow(ruleId);
                    }

                    return new ActionDispatchResult { StatusCode = 200, Data = BuildAutomationsSnapshot(comp) };
                }).ConfigureAwait(false);

                if (dispatch.StatusCode != 200)
                {
                    await ResponseWriter.SendJson(context, dispatch.StatusCode, ApiResult.Fail(dispatch.ErrorMessage));
                    return;
                }

                await ResponseWriter.SendApiResult(context, ApiResult<object>.Ok(dispatch.Data));
                return;
            }

            await ResponseWriter.SendJson(context, 400, ApiResult.Fail($"unknown action: {action}"));
        }
    }
}
