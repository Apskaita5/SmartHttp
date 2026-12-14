using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace A5Soft.Http.Tests.Infrastructure
{
    public static class TestUtil
    {
        /// <summary>
        /// Waits until the condition holds (polling), failing the test after the timeout.
        /// </summary>
        public static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 5000)
        {
            var watch = Stopwatch.StartNew();
            while (!condition())
            {
                if (watch.ElapsedMilliseconds > timeoutMs)
                    throw new TimeoutException($"The condition was not met within {timeoutMs} ms.");
                await Task.Delay(10).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// A localhost URL on a port nobody listens on: connecting is refused at once.
        /// </summary>
        public static string ClosedPortUrl(string path = "/")
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return $"http://127.0.0.1:{port}{path}";
        }
    }

    /// <summary>
    /// A temporary directory, deleted with everything in it when disposed.
    /// </summary>
    public sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "A5Soft.Http.Tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public string File(string name) => System.IO.Path.Combine(Path, name);

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (Exception)
            {
                // best effort
            }
        }
    }
}
