using System;
using System.Collections.Generic;

namespace RimAssistant.Core
{
    /// <summary>
    /// Pure BCL helper defining HTTP listener prefixes for the agent server.
    /// Mono's HttpListener requires exact host matching (EndPointListener.SearchListener),
    /// so both localhost and 127.0.0.1 must be registered explicitly.
    /// External wildcards (+, *, 0.0.0.0) are strictly forbidden to prevent network exposure.
    /// </summary>
    public static class HttpPrefixPolicy
    {
        public static IReadOnlyList<string> PrefixesFor(int port)
        {
            if (port <= 0 || port > 65535)
            {
                throw new ArgumentOutOfRangeException(nameof(port), "Port must be between 1 and 65535.");
            }

            return new[]
            {
                $"http://localhost:{port}/",
                $"http://127.0.0.1:{port}/"
            };
        }
    }
}
