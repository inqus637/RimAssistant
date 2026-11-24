using System;

namespace RimAssistant.Core
{
    /// <summary>
    /// Pure BCL request-validation helpers for the local HTTP API.
    /// Blocks cross-origin drive-by requests: browsers always attach an Origin
    /// header to cross-origin POSTs (including simple requests that skip preflight),
    /// so an Origin that is neither absent nor a localhost address is rejected.
    /// </summary>
    public static class RequestGuard
    {
        /// <summary>
        /// Maximum accepted request body size in bytes; larger bodies are rejected with 413.
        /// </summary>
        public const long MaxRequestBodyBytes = 1024 * 1024; // 1 MB

        /// <summary>
        /// Returns true when the request is allowed to reach the API.
        /// Allowed: requests without an Origin header (curl, python, game-internal callers)
        /// and Origins whose host is localhost or 127.0.0.1 on any port.
        /// Everything else — including the literal "null" Origin from sandboxed iframes — is rejected.
        /// </summary>
        public static bool IsOriginAllowed(string origin)
        {
            if (string.IsNullOrWhiteSpace(origin))
            {
                return true; // same-origin / non-browser client — no Origin header sent
            }

            if (!Uri.TryCreate(origin, UriKind.Absolute, out Uri uri))
            {
                return false;
            }

            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            {
                return false;
            }

            string host = uri.Host;
            return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
                || string.Equals(host, "127.0.0.1", StringComparison.Ordinal);
        }
    }
}
