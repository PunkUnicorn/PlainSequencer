using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace TestsOpen
{
    /// <summary>
    /// Finds ports for tests to serve from. They are let go of before they're used, so asking for any free port sometimes gave one
    /// that something else had by then. These are lower than the ones that Windows and Linux give out, and no two tests get the same
    /// </summary>
    internal static class FreePort
    {
        private const int First = 10000;
        private const int Count = 10000;

        // Somewhere different each time, as the tests can be run as several programs at once
        private static int last = new Random().Next(Count);

        public static int Find()
        {
            for (var tries = 0; tries < Count; tries++)
            {
                var port = First + Interlocked.Increment(ref last) % Count;
                try
                {
                    var listener = new TcpListener(IPAddress.Loopback, port);
                    listener.Start();
                    listener.Stop();
                    return port;
                }
                catch (SocketException)
                {
                    // In use, or kept by Windows for something else
                }
            }
            throw new InvalidOperationException("There are no free ports");
        }
    }
}
