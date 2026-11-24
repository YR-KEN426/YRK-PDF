using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace Yrk.Fuzz;

internal static class Program
{
    internal static readonly string FuzzDirectory = FindFuzzDirectory();
    internal static readonly string Work = Path.Combine(FuzzDirectory, "work");
    internal const int MaxInput = 1024 * 1024;

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            Directory.CreateDirectory(Work);
            var runtimeTemp = WorkPath(Path.Combine(Work, "runtime-temp"));
            Directory.CreateDirectory(runtimeTemp);
            Environment.SetEnvironmentVariable("TEMP", runtimeTemp);
            Environment.SetEnvironmentVariable("TMP", runtimeTemp);
            // libfuzzer-dotnet passes a single --target_arg, so the target name arrives in the environment.
            if (args is ["libfuzzer"] && Environment.GetEnvironmentVariable("YRK_FUZZ_TARGET") is { Length: > 0 } envTarget) args = ["libfuzzer", envTarget];
            if (args.Length == 0) throw new ArgumentException("list | gen-seeds | libfuzzer/mutate/run/minimize <target> ...");
            if (args[0] == "list")
            {
                foreach (var name in Targets.Names) Console.WriteLine(name);
                Console.Error.WriteLine("SKIP digital-sign: private static readonly FilePath; cannot isolate user data.");
                return 0;
            }
            if (args[0] == "gen-seeds") { Seeds.Generate(); return 0; }
            if (args.Length < 2 || !Targets.Names.Contains(args[1], StringComparer.Ordinal))
                throw new ArgumentException("Unknown/missing target (see list). digital-sign is intentionally skipped.");
            var target = args[1];
            if (args[0] == "worker") return WorkerLoop(target, WorkPath(args[2]), WorkPath(args[3]));
            if (args[0] == "libfuzzer")
            {
                var output = WorkPath(Environment.GetEnvironmentVariable("YRK_FUZZ_OUT") ?? Path.Combine(Work, target));
                Directory.CreateDirectory(output);
                var current = Path.Combine(output, "current");
                var count = 0L;
                // SharpFuzz 2.3.0 exposes LibFuzzer.Run(ReadOnlySpanAction), not a Stream overload.
                SharpFuzz.Fuzzer.LibFuzzer.Run(input =>
                {
                    File.WriteAllBytes(current, input.ToArray()); // Survives SO/OOM/native termination.
                    File.WriteAllText(Path.Combine(output, "exec-count.txt"), (++count).ToString(CultureInfo.InvariantCulture));
                    using var temp = new TempArea(Path.Combine(output, "tmp"));
                    try { Targets.Execute(target, input.ToArray(), temp.Path); }
                    catch (Exception ex)
                    {
                        RecordFailure(output, target, input.ToArray(), "exception:" + ex.GetType().FullName, ex.ToString());
                        throw;
                    }
                });
                return 0;
            }
            var outDir = WorkPath(Option(args, "--out", Path.Combine(Work, target)));
            Directory.CreateDirectory(outDir);
            using var worker = new Worker(target, outDir);
            switch (args[0])
            {
                case "run":
                    var result = worker.Evaluate(File.ReadAllBytes(args[2]));
                    Console.WriteLine(result);
                    return result == "ok" ? 0 : 1;
                case "minimize":
                    var minimizedPath = WorkPath(args[3]);
                    var data = File.ReadAllBytes(args[2]);
                    var failure = worker.Evaluate(data);
                    if (failure == "ok") throw new ArgumentException("Input does not crash.");
                    if (worker.Evaluate(data) != failure) throw new InvalidOperationException("Unstable failure; cannot minimize.");
                    for (var parts = 2; data.Length > 0;)
                    {
                        var chunk = Math.Max(1, (data.Length + parts - 1) / parts);
                        var reduced = false;
                        for (var offset = 0; offset < data.Length; offset += chunk)
                        {
                            var candidate = data[..offset].Concat(data[Math.Min(data.Length, offset + chunk)..]).ToArray();
                            if (worker.Evaluate(candidate) != failure) continue;
                            data = candidate;
                            File.WriteAllBytes(minimizedPath, data);
                            parts = Math.Max(2, parts - 1);
                            reduced = true;
                            break;
                        }
                        if (reduced) continue;
                        if (parts >= data.Length) break;
                        parts = Math.Min(data.Length, parts * 2);
                    }
                    File.WriteAllBytes(minimizedPath, data);
                    Console.WriteLine($"{failure}: {data.Length} bytes -> {args[3]}");
                    return 0;
                case "mutate": return Mutate(args, target, outDir, worker);
                default: throw new ArgumentException("Unknown mode.");
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 2; // Infrastructure/configuration failure, not a successful fuzz campaign.
        }
    }

    private static int Mutate(string[] args, string target, string output, Worker worker)
    {
        var seed = int.Parse(Option(args, "--seed", "1"), CultureInfo.InvariantCulture);
        var seconds = double.Parse(Option(args, "--seconds", "900"), CultureInfo.InvariantCulture);
        if (!double.IsFinite(seconds) || seconds <= 0) throw new ArgumentException("seconds must be positive and finite.");
        var corpusDir = Option(args, "--corpus", Path.Combine(FuzzDirectory, "seeds", target));
        var corpus = Directory.GetFiles(corpusDir).Order(StringComparer.Ordinal)
            .Select(File.ReadAllBytes).Where(b => b.Length <= MaxInput).ToList();
        if (corpus.Count == 0) throw new ArgumentException("Empty corpus; run gen-seeds first.");
        Directory.CreateDirectory(Path.Combine(output, "corpus"));
        Directory.CreateDirectory(Path.Combine(output, "crashes"));
        // Deterministic mutation only; Random is never used for cryptography.
        var random = new Random(seed);
        long exec = 0, crashes = 0;
        var iterations = long.Parse(Option(args, "--iterations", long.MaxValue.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
        var unique = new HashSet<string>(StringComparer.Ordinal);
        var timer = Stopwatch.StartNew();
        var initialCount = corpus.Count;
        while (timer.Elapsed.TotalSeconds < seconds && exec < iterations)
        {
            var bytes = exec < initialCount ? corpus[(int)exec] : Mutation.Apply(random, corpus);
            var result = worker.Evaluate(bytes);
            exec++;
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            if (result != "ok")
            {
                crashes++;
                File.AppendAllText(Path.Combine(output, "crashes", hash + ".txt"), $"seed={seed} exec={exec}\n");
            }
            else if (exec % 32 == 0 && corpus.Count < 256 && unique.Add(hash))
            {
                corpus.Add(bytes);
                File.WriteAllBytes(Path.Combine(output, "corpus", hash), bytes);
            }
            // Bounded sampling of accepted inputs; mutation mode does not claim coverage feedback.
            File.WriteAllText(Path.Combine(output, "stats.json"), JsonSerializer.Serialize(new { target, seed, exec, crashes, seconds = timer.Elapsed.TotalSeconds }));
        }
        Console.WriteLine($"target={target} mode=mutate seed={seed} exec={exec} crashes={crashes}");
        return 0;
    }

    private static int WorkerLoop(string target, string root, string details)
    {
        string? path;
        while ((path = Console.ReadLine()) is not null)
        {
            using var temp = new TempArea(root);
            try { Targets.Execute(target, File.ReadAllBytes(path), temp.Path); Console.WriteLine("ok"); }
            catch (Exception ex)
            {
                File.WriteAllText(details, ex.ToString());
                Console.WriteLine("exception:" + ex.GetType().FullName);
            }
        }
        return 0;
    }

    private static string Option(string[] args, string name, string fallback)
    {
        var index = Array.IndexOf(args, name);
        return index < 0 ? fallback : index + 1 < args.Length ? args[index + 1] : throw new ArgumentException("Missing " + name);
    }

    private static string FindFuzzDirectory()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Yrk.Fuzz.csproj"))) return dir.FullName;
                var candidate = Path.Combine(dir.FullName, "tools", "Fuzz");
                if (File.Exists(Path.Combine(candidate, "Yrk.Fuzz.csproj"))) return candidate;
            }
        throw new DirectoryNotFoundException("Cannot locate tools/Fuzz.");
    }

    // All generated output and temp roots are confined to work; reject links before writing.
    internal static string WorkPath(string path)
    {
        var full = Path.GetFullPath(path);
        if (!full.StartsWith(Path.GetFullPath(Work) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Output must be inside tools/Fuzz/work.");
        for (var dir = full; !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
            if ((File.Exists(dir) || Directory.Exists(dir)) && (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Reparse points are forbidden in harness output paths.");
        return full;
    }

    private static void RecordFailure(string output, string target, byte[] input, string result, string details)
    {
        var crashes = Path.Combine(output, "crashes");
        Directory.CreateDirectory(crashes);
        var file = Path.Combine(crashes, Convert.ToHexString(SHA256.HashData(input)));
        File.WriteAllBytes(file, input);
        File.WriteAllText(file + ".txt", $"target={target} result={result}\n{details}\n");
    }

    private sealed class Worker(string target, string output) : IDisposable
    {
        private Process? _process;
        private Task<string>? _errors;
        private readonly string _root = Path.Combine(output, "tmp", Guid.NewGuid().ToString("N"));

        public string Evaluate(byte[] input)
        {
            if (input.Length > MaxInput) throw new ArgumentException("Input exceeds 1 MiB.");
            var current = Path.Combine(output, "current");
            File.WriteAllBytes(current, input);
            if (_process is null || _process.HasExited) Start();
            try { _process!.StandardInput.WriteLine(current); _process.StandardInput.Flush(); }
            catch (IOException) { Stop(); return Failure(input, "worker-pipe", "Worker exited before reading current."); }
            var read = _process.StandardOutput.ReadLineAsync();
            if (!read.Wait(TimeSpan.FromSeconds(10))) { Stop(); return Failure(input, "timeout", "Input exceeded 10 seconds."); }
            if (read.Result is { } result)
            {
                if (result != "ok") Failure(input, result, File.ReadAllText(Path.Combine(output, "last-exception.txt")));
                return result;
            }
            _process.WaitForExit();
            var errors = _errors!.GetAwaiter().GetResult();
            File.WriteAllText(Path.Combine(output, "last-worker-stderr.txt"), errors);
            var kind = errors.Contains("Stack overflow", StringComparison.OrdinalIgnoreCase) ? "StackOverflow"
                : errors.Contains("Out of memory", StringComparison.OrdinalIgnoreCase) || errors.Contains("OutOfMemory", StringComparison.Ordinal) ? "OutOfMemory"
                : "exit:" + _process.ExitCode.ToString(CultureInfo.InvariantCulture);
            Stop();
            return Failure(input, kind, errors);
        }

        private string Failure(byte[] input, string result, string details)
        {
            RecordFailure(output, target, input, result, details);
            return result;
        }

        private void Start()
        {
            Stop();
            Directory.CreateDirectory(_root);
            var start = new ProcessStartInfo("dotnet")
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            };
            foreach (var arg in new[] { Assembly.GetExecutingAssembly().Location, "worker", target, _root, Path.Combine(output, "last-exception.txt") }) start.ArgumentList.Add(arg);
            _process = Process.Start(start) ?? throw new IOException("Cannot start fuzz worker.");
            _errors = _process.StandardError.ReadToEndAsync();
        }

        private void Stop()
        {
            if (_process is not null)
            {
                if (!_process.HasExited) { _process.Kill(entireProcessTree: true); _process.WaitForExit(); }
                _process.Dispose();
                _process = null;
            }
            if (Directory.Exists(_root)) TempArea.DeleteTree(_root);
        }

        public void Dispose() => Stop();
    }
}

internal sealed class TempArea : IDisposable
{
    public string Path { get; }
    public TempArea(string parent)
    {
        Path = Program.WorkPath(System.IO.Path.Combine(System.IO.Path.GetFullPath(parent), Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(Path);
    }

    // Never follow a reparse point during cleanup.
    internal static void DeleteTree(string path)
    {
        foreach (var entry in new DirectoryInfo(path).EnumerateFileSystemInfos())
        {
            if ((entry.Attributes & FileAttributes.Directory) != 0)
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) Directory.Delete(entry.FullName);
                else DeleteTree(entry.FullName);
            }
            else File.Delete(entry.FullName);
        }
        Directory.Delete(path);
    }
    public void Dispose() => DeleteTree(Path);
}
