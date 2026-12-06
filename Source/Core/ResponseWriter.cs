using System;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace RimAssistant.Core
{
    /// <summary>
    /// Utility class for writing JSON responses and standardized API envelopes to HttpListenerContext.
    /// Ensures strict decoupling by only serializing standard data transfer objects without any Verse.* types.
    /// </summary>
    public static class ResponseWriter
    {
        public static readonly JsonSerializerSettings JsonSettings = new JsonSerializerSettings
        {
            ContractResolver = new SnakeCaseContractResolver(),
            NullValueHandling = NullValueHandling.Ignore,
            Formatting = Formatting.None
        };

        /// <summary>
        /// Optional logger delegate for writing warning messages without depending on Verse.Log.
        /// </summary>
        public static Action<string> WarningLogger { get; set; }

        /// <summary>
        /// Serializes the provided object to JSON and writes it to the HTTP response stream.
        /// </summary>
        /// <param name="ctx">The HTTP listener context.</param>
        /// <param name="statusCode">HTTP status code to set.</param>
        /// <param name="obj">The data object to serialize.</param>
        /// <returns>A task representing asynchronous write completion.</returns>
        public static async Task SendJson(HttpListenerContext ctx, int statusCode, object obj)
        {
            if (ctx == null)
                return;

            try
            {
                ctx.Response.StatusCode = statusCode;
                ctx.Response.ContentType = "application/json; charset=utf-8";

                string json = JsonConvert.SerializeObject(obj, JsonSettings);
                byte[] buffer = Encoding.UTF8.GetBytes(json);
                ctx.Response.ContentLength64 = buffer.Length;

                await ctx.Response.OutputStream.WriteAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
                ctx.Response.OutputStream.Close();
            }
            catch (Exception ex)
            {
                WarningLogger?.Invoke($"[RimAssistant] Failed to write HTTP response: {ex.Message}");
                try
                {
                    ctx.Response.Abort();
                }
                catch
                {
                    // Ignore abort exceptions
                }
            }
        }

        /// <summary>
        /// Sends an <see cref="ApiResult"/> envelope, automatically mapping success and error keywords to HTTP status codes.
        /// </summary>
        /// <param name="ctx">The HTTP listener context.</param>
        /// <param name="result">The API result envelope.</param>
        /// <returns>A task representing asynchronous write completion.</returns>
        public static Task SendApiResult(HttpListenerContext ctx, ApiResult result)
        {
            int statusCode = HttpStatusMapper.DetermineStatusCode(result);
            return SendJson(ctx, statusCode, result);
        }

        /// <summary>
        /// Sends a typed <see cref="ApiResult{T}"/> envelope, automatically mapping success and error keywords to HTTP status codes.
        /// </summary>
        /// <typeparam name="T">Payload data type.</typeparam>
        /// <param name="ctx">The HTTP listener context.</param>
        /// <param name="result">The typed API result envelope.</param>
        /// <returns>A task representing asynchronous write completion.</returns>
        public static Task SendApiResult<T>(HttpListenerContext ctx, ApiResult<T> result)
        {
            int statusCode = HttpStatusMapper.DetermineStatusCode(result);
            return SendJson(ctx, statusCode, result);
        }
    }
}
