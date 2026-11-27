using System;
using System.Collections.Generic;
using System.Linq;
using RimAssistant.Core;
using Xunit;

namespace RimAssistant.Tests
{
    public class HttpPrefixPolicyTests
    {
        [Theory]
        [InlineData(8766)]
        [InlineData(8080)]
        [InlineData(1)]
        [InlineData(65535)]
        public void PrefixesFor_ReturnsExactlyTwoPrefixes_WithLocalhostAnd127001(int port)
        {
            IReadOnlyList<string> prefixes = HttpPrefixPolicy.PrefixesFor(port);

            Assert.NotNull(prefixes);
            Assert.Equal(2, prefixes.Count);

            string expectedLocalhost = $"http://localhost:{port}/";
            string expected127 = $"http://127.0.0.1:{port}/";

            Assert.Contains(expectedLocalhost, prefixes);
            Assert.Contains(expected127, prefixes);
        }

        [Theory]
        [InlineData(8766)]
        [InlineData(8080)]
        public void PrefixesFor_DoesNotContainExternalWildcards(int port)
        {
            IReadOnlyList<string> prefixes = HttpPrefixPolicy.PrefixesFor(port);

            foreach (string prefix in prefixes)
            {
                Assert.DoesNotContain("+", prefix);
                Assert.DoesNotContain("*", prefix);
                Assert.DoesNotContain("0.0.0.0", prefix);
            }
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(65536)]
        [InlineData(100000)]
        public void PrefixesFor_InvalidPort_ThrowsArgumentOutOfRangeException(int port)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => HttpPrefixPolicy.PrefixesFor(port));
        }
    }
}
