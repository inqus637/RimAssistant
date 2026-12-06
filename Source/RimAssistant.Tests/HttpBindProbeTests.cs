using System.Net;
using System.Net.Sockets;
using RimAssistant.Core;
using Xunit;

namespace RimAssistant.Tests
{
    public class HttpBindProbeTests
    {
        [Fact]
        public void PortAvailable_WhenPortEqualsCurrentListeningPort_ReturnsTrueWithoutBinding()
        {
            // Port matches current listening port -> true regardless of external bind state
            int port = 8766;
            bool result = HttpBindProbe.PortAvailable(port, port);
            Assert.True(result);
        }

        [Fact]
        public void PortAvailable_BusyPortReturnsFalse_AndFreePortReturnsTrueAfterStop()
        {
            // Allocate an ephemeral loopback port using TcpListener(0)
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int boundPort = ((IPEndPoint)listener.LocalEndpoint).Port;

            try
            {
                // While listener is active, HttpBindProbe on boundPort with different current port must return false
                bool busyResult = HttpBindProbe.PortAvailable(boundPort, boundPort + 1);
                Assert.False(busyResult);
            }
            finally
            {
                listener.Stop();
            }

            // After stopping listener, the port should be available
            bool freeResult = HttpBindProbe.PortAvailable(boundPort, boundPort + 1);
            Assert.True(freeResult);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(65536)]
        public void PortAvailable_InvalidPort_ReturnsFalse(int invalidPort)
        {
            bool result = HttpBindProbe.PortAvailable(invalidPort, 8766);
            Assert.False(result);
        }
    }
}
