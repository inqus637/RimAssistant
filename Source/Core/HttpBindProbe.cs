using System;
using System.Net;
using System.Net.Sockets;

namespace RimAssistant.Core
{
    /// <summary>
    /// Pure BCL helper for probing whether a target port is available on loopback (127.0.0.1).
    /// Prevents failed server restarts and config corruption.
    /// </summary>
    public static class HttpBindProbe
    {
        public static bool PortAvailable(int port, int currentListeningPort)
        {
            if (port == currentListeningPort)
            {
                return true;
            }

            if (port <= 0 || port > 65535)
            {
                return false;
            }

            TcpListener probe = null;
            try
            {
                probe = new TcpListener(IPAddress.Loopback, port);
                probe.Start();
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                try
                {
                    probe?.Stop();
                }
                catch
                {
                    // Ignore probe close exceptions
                }
            }
        }
    }
}
