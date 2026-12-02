using System.Diagnostics;
using System.Runtime.Loader;
using Yrk.PdfStudio.App.Services;

namespace Yrk.PdfStudio.Core.Tests;

public class SupportTargetTests
{
    // Run with YRK_RUN_STORE_BUILD_TEST=1 and filter SupportTargetTests to compile the Store app once.
    // The extra WPF build is skipped in normal test runs.
    private sealed class StoreBuildFactAttribute : FactAttribute
    {
        public StoreBuildFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("YRK_RUN_STORE_BUILD_TEST") != "1")
                Skip = "Set YRK_RUN_STORE_BUILD_TEST=1 to build and verify the Store app.";
        }
    }

    [Fact]
    public void Store_build_opens_the_website_support_section_in_the_program_language()
    {
        Assert.Equal("https://pdf.yrklab.com/#support", Feedback.SupportTarget(storeBuild: true, thai: true));
        Assert.Equal("https://pdf.yrklab.com/en/#support", Feedback.SupportTarget(storeBuild: true, thai: false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Other_builds_keep_the_support_window(bool thai) =>
        Assert.Null(Feedback.SupportTarget(storeBuild: false, thai));

    [StoreBuildFact]
    public async Task App_built_for_the_Store_reports_IsStoreBuild()
    {
        var root = FindRoot();
        var work = Path.Combine(root, "tests", "obj", "store-build", Guid.NewGuid().ToString("N"));
        var output = Path.Combine(work, "app");
        Directory.CreateDirectory(work);
        try
        {
            var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            {
                WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
            };
            // This build checks conditional compilation. The regular build covers static analysis.
            string[] args = ["build", Path.Combine("src", "Yrk.PdfStudio.App", "Yrk.PdfStudio.App.csproj"),
                "--nologo", "--verbosity", "quiet", "--artifacts-path", work, "-p:RunAnalyzersDuringBuild=false",
                "-p:YrkStore=true", $"-p:OutDir={output}"];
            foreach (var arg in args) start.ArgumentList.Add(arg);

            using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start the Store app build.");
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
                throw;
            }
            Assert.True(process.ExitCode == 0, (await stdout) + (await stderr));

            // Load this build separately from the ordinary App assembly already referenced by the test host.
            var context = new AssemblyLoadContext("Store app test", isCollectible: true);
            try
            {
                using var file = File.OpenRead(Path.Combine(output, "YrkEasyPdf.dll"));
                var assembly = context.LoadFromStream(file);
                var identity = assembly.GetType(typeof(PackageIdentity).FullName!, throwOnError: true)!;
                var flag = identity.GetProperty(nameof(PackageIdentity.IsStoreBuild));
                Assert.NotNull(flag);
                Assert.True(Assert.IsType<bool>(flag.GetValue(null)));
            }
            finally
            {
                context.Unload();
            }
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    [Fact]
    public void Main_window_asks_for_the_target_instead_of_always_creating_the_support_dialog()
    {
        var source = File.ReadAllText(Path.Combine(FindRoot(), "src", "Yrk.PdfStudio.App", "MainWindow.xaml.cs"));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(source, @"new Views\.SupportDialog"));
        Assert.Contains("Feedback.SupportTarget(Services.PackageIdentity.IsStoreBuild", source);
    }

    [Fact]
    public void Support_email_is_the_agreed_address() => Assert.Equal("support@yrklab.com", Feedback.SupportEmail);

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "YrkPdfStudio.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
