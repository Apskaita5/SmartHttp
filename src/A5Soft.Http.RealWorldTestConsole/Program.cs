using A5Soft.Http.SmokeTests;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace A5Soft.Http.RealWorldTestConsole
{
    /// <summary>
    /// Smoke tests of A5Soft.Http against a public httpbin service (by default https://httpbingo.org):
    /// real TLS, real servers, real decompression. Runs the checks one by one, so the public service
    /// gets a light load (about 40 requests).
    /// </summary>
    /// <remarks>
    /// Usage: A5Soft.Http.SmokeTests [--base URL] [--verbose] [filter ...]
    ///   --base URL   another httpbin instance, e.g. http://localhost:8080 (docker run -p 8080:8080 mccutchen/go-httpbin)
    ///   --verbose    log every HTTP attempt
    ///   filter       run only the checks whose group or name contains one of the words
    /// Exit code: the number of failed checks (0 - all passed).
    /// </remarks>
    public static class Program
    {
        private const string DefaultBaseUrl = "https://httpbingo.org";
        private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(60);


        public static async Task<int> Main(string[] args)
        {
            var baseUrl = DefaultBaseUrl;
            var verbose = false;
            var filters = new List<string>();

            for (var i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--base" when i + 1 < args.Length:
                        baseUrl = args[++i].TrimEnd('/');
                        break;
                    case "--verbose":
                        verbose = true;
                        break;
                    case "--help":
                    case "-h":
                        Console.WriteLine("Usage: A5Soft.Http.SmokeTests [--base URL] [--verbose] [filter ...]");
                        return 0;
                    default:
                        filters.Add(args[i]);
                        break;
                }
            }

            var checks = new Checks(baseUrl, verbose ? new ConsoleLogger() : null).All()
                .Where(c => filters.Count < 1 || filters.Any(f =>
                    c.Group.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0
                    || c.Name.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0))
                .ToList();

            Console.WriteLine($"A5Soft.Http smoke tests against {baseUrl} ({checks.Count} checks)");
            Console.WriteLine();

            var failed = new List<string>();
            var total = Stopwatch.StartNew();
            foreach (var check in checks)
            {
                var watch = Stopwatch.StartNew();
                string detail;
                bool passed;
                try
                {
                    var run = check.RunAsync();
                    if (await Task.WhenAny(run, Task.Delay(CheckTimeout)) != run)
                        throw new SmokeCheckFailedException($"did not finish within {CheckTimeout.TotalSeconds:0} s");
                    detail = await run;
                    passed = true;
                }
                catch (SmokeCheckFailedException ex)
                {
                    detail = ex.Message;
                    passed = false;
                }
                catch (Exception ex)
                {
                    detail = $"unexpected {ex.GetType().Name}: {FirstLine(ex.Message)}";
                    passed = false;
                }

                var title = $"{check.Group}: {check.Name}";
                if (!passed) failed.Add($"{title} - {detail}");
                WriteResult(passed, watch.Elapsed, title, detail);
            }

            Console.WriteLine();
            Console.WriteLine($"{checks.Count - failed.Count} passed, {failed.Count} failed in {total.Elapsed.TotalSeconds:0.0} s");
            foreach (var failure in failed) Console.WriteLine($"  FAILED {failure}");

            return failed.Count;
        }

        private static void WriteResult(bool passed, TimeSpan elapsed, string title, string detail)
        {
            var color = Console.ForegroundColor;
            Console.ForegroundColor = passed ? ConsoleColor.Green : ConsoleColor.Red;
            Console.Write(passed ? "PASS" : "FAIL");
            Console.ForegroundColor = color;
            Console.WriteLine($" {elapsed.TotalMilliseconds,7:0} ms  {title}" +
                (string.IsNullOrEmpty(detail) ? "" : $"  ({detail})"));
        }

        private static string FirstLine(string value)
        {
            var end = value?.IndexOfAny(new[] { '\r', '\n' }) ?? -1;
            return end < 0 ? value : value.Substring(0, end);
        }
    }

    /// <summary>
    /// One smoke check: returns a short detail on success, throws <see cref="SmokeCheckFailedException"/> on failure.
    /// </summary>
    public sealed class SmokeCheck
    {
        private readonly Func<Task<string>> _run;

        public SmokeCheck(string group, string name, Func<Task<string>> run)
        {
            Group = group;
            Name = name;
            _run = run;
        }

        public string Group { get; }

        public string Name { get; }

        public Task<string> RunAsync() => _run();
    }

    public sealed class SmokeCheckFailedException : Exception
    {
        public SmokeCheckFailedException(string message) : base(message) { }
    }
}