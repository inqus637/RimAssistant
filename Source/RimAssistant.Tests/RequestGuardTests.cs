using RimAssistant.Core;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Cross-origin guard contract for the local HTTP API.
    /// The server must accept non-browser clients (no Origin header) and
    /// localhost browser origins, and reject every other Origin — including
    /// the literal "null" Origin emitted by sandboxed iframes — so a hostile
    /// web page cannot drive the game API (Critical review finding #1).
    /// </summary>
    public class RequestGuardTests
    {
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void IsOriginAllowed_AbsentOrigin_Allowed(string origin)
        {
            Assert.True(RequestGuard.IsOriginAllowed(origin));
        }

        [Theory]
        [InlineData("http://localhost")]
        [InlineData("http://localhost:8766")]
        [InlineData("http://localhost:3000")]
        [InlineData("http://LOCALHOST:8766")]
        [InlineData("http://127.0.0.1")]
        [InlineData("http://127.0.0.1:8766")]
        [InlineData("https://127.0.0.1:8443")]
        public void IsOriginAllowed_LocalhostOrigin_Allowed(string origin)
        {
            Assert.True(RequestGuard.IsOriginAllowed(origin));
        }

        [Theory]
        [InlineData("https://evil.example.com")]
        [InlineData("http://evil.example.com:8766")]
        [InlineData("https://localhost.evil.example.com")]
        [InlineData("http://127.0.0.1.nip.io")]
        [InlineData("null")]
        [InlineData("file://")]
        [InlineData("chrome-extension://abcdef")]
        [InlineData("not a url")]
        [InlineData("javascript:alert(1)")]
        public void IsOriginAllowed_ForeignOrInvalidOrigin_Rejected(string origin)
        {
            Assert.False(RequestGuard.IsOriginAllowed(origin));
        }

        [Fact]
        public void MaxRequestBodyBytes_IsOneMegabyte()
        {
            Assert.Equal(1024L * 1024L, RequestGuard.MaxRequestBodyBytes);
        }
    }
}
