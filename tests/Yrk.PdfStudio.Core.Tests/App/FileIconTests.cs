using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;
using Yrk.PdfStudio.App.Services;

namespace Yrk.PdfStudio.Core.Tests;

public class FileIconTests
{
    private static readonly string[] IconNames = ["app.ico", "file-pdf.ico", "file-ai.ico", "file-dwg.ico", "file-dxf.ico"];
    private static readonly int[] IconSizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
    private static readonly string PowerShell = Path.Combine(
        Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

    private static readonly (string Extension, string ProgId, string TypeName, string? OldProgId)[] Associations =
    [
        ("pdf", "YRK.EasyPdf.Document", "PDF document", null),
        ("ai", "YRK.EasyPdf.Illustrator", "Adobe Illustrator file", "YRK.EasyPdf.Document"),
        ("dwg", "YRK.EasyPdf.Drawing", "AutoCAD drawing", null),
        ("dxf", "YRK.EasyPdf.Dxf", "DXF drawing", "YRK.EasyPdf.Drawing"),
    ];

    private sealed class PowerShellFactAttribute : FactAttribute
    {
        public PowerShellFactAttribute()
        {
            if (!File.Exists(PowerShell))
                Skip = "Windows PowerShell is unavailable. The icon generator requires PowerShell and WPF.";
        }
    }

    [Theory]
    [InlineData("app.ico")]
    [InlineData("file-pdf.ico")]
    [InlineData("file-ai.ico")]
    [InlineData("file-dwg.ico")]
    [InlineData("file-dxf.ico")]
    public void Icon_contains_all_nine_sizes_with_the_expected_frame_formats(string iconName)
    {
        var path = Path.Combine(FindRoot(), "src", "Yrk.PdfStudio.App", "Assets", iconName);
        using var ico = new BinaryReader(File.OpenRead(path));
        Assert.Equal(0, ico.ReadUInt16());
        Assert.Equal(1, ico.ReadUInt16());
        Assert.Equal(IconSizes.Length, ico.ReadUInt16());

        var frames = new (uint Length, uint Offset)[IconSizes.Length];
        for (var i = 0; i < IconSizes.Length; i++)
        {
            var dimension = IconSizes[i] % 256;
            Assert.Equal(dimension, ico.ReadByte());
            Assert.Equal(dimension, ico.ReadByte());
            ico.BaseStream.Position += 6;
            frames[i] = (ico.ReadUInt32(), ico.ReadUInt32());
        }

        var nextOffset = ico.BaseStream.Position;
        for (var i = 0; i < frames.Length; i++)
        {
            var (length, offset) = frames[i];
            var size = IconSizes[i];
            Assert.Equal(nextOffset, offset);
            ico.BaseStream.Position = offset;
            if (size == 256)
            {
                byte[] pngSignature = [137, 80, 78, 71, 13, 10, 26, 10];
                Assert.Equal(pngSignature, ico.ReadBytes(pngSignature.Length));
            }
            else
            {
                Assert.Equal(40, ico.ReadInt32());
                Assert.Equal(size, ico.ReadInt32());
                Assert.Equal(size * 2, ico.ReadInt32());
            }
            nextOffset += length;
        }
        Assert.Equal(ico.BaseStream.Length, nextOffset);
    }

    [Fact]
    public void File_icons_are_copied_alongside_the_app_assembly()
    {
        var output = Path.GetDirectoryName(typeof(FileAssociation).Assembly.Location)!;
        foreach (var (extension, _, _, _) in Associations)
        {
            var icon = Path.Combine(output, "Assets", $"file-{extension}.ico");
            Assert.True(File.Exists(icon), $"The build output is missing {icon}.");
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Register_sets_icon_paths_and_migrates_old_associations_and_unregister_removes_them(bool iconsExist)
    {
        var registryBase = $@"Software\YrkTest\{Guid.NewGuid():N}";
        var exe = Path.Combine(AppContext.BaseDirectory, "YrkEasyPdf.exe");
        var assets = iconsExist
            ? Path.Combine(AppContext.BaseDirectory, "Assets")
            : Path.Combine(AppContext.BaseDirectory, $"missing-assets-{Guid.NewGuid():N}");
        var exeIcon = $"\"{exe}\",0";
        var capabilitiesKey = $@"{registryBase}\YRK\EasyPdf\Capabilities";

        try
        {
            foreach (var (extension, _, _, oldProgId) in Associations)
            {
                using var openWith = Registry.CurrentUser.CreateSubKey($@"{registryBase}\Classes\.{extension}\OpenWithProgids");
                openWith.SetValue("Other.App", Array.Empty<byte>(), RegistryValueKind.None);
                if (oldProgId is not null)
                    openWith.SetValue(oldProgId, Array.Empty<byte>(), RegistryValueKind.None);
            }

            FileAssociation.Register(registryBase, exe, assets);

            Assert.Equal(exeIcon, Registry.GetValue($@"HKEY_CURRENT_USER\{capabilitiesKey}", "ApplicationIcon", null));
            foreach (var (extension, progIdName, typeName, oldProgId) in Associations)
            {
                var progId = $@"{registryBase}\Classes\{progIdName}";
                Assert.Equal(typeName, Registry.GetValue($@"HKEY_CURRENT_USER\{progId}", null, null));
                var expectedIcon = iconsExist ? $"\"{Path.Combine(assets, $"file-{extension}.ico")}\",0" : exeIcon;
                Assert.Equal(expectedIcon, Registry.GetValue($@"HKEY_CURRENT_USER\{progId}\DefaultIcon", null, null));
                Assert.Equal(progIdName, Registry.GetValue($@"HKEY_CURRENT_USER\{capabilitiesKey}\FileAssociations", $".{extension}", null));

                using var openWith = Registry.CurrentUser.OpenSubKey($@"{registryBase}\Classes\.{extension}\OpenWithProgids");
                Assert.NotNull(openWith);
                Assert.Contains(progIdName, openWith.GetValueNames());
                Assert.Contains("Other.App", openWith.GetValueNames());
                if (oldProgId is not null)
                    Assert.DoesNotContain(oldProgId, openWith.GetValueNames());
            }

            FileAssociation.Unregister(registryBase);

            foreach (var (extension, progIdName, _, _) in Associations)
            {
                using var progId = Registry.CurrentUser.OpenSubKey($@"{registryBase}\Classes\{progIdName}");
                Assert.Null(progId);
                using var openWith = Registry.CurrentUser.OpenSubKey($@"{registryBase}\Classes\.{extension}\OpenWithProgids");
                Assert.NotNull(openWith);
                Assert.Equal(["Other.App"], openWith.GetValueNames());
            }
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(registryBase, throwOnMissingSubKey: false);
        }
    }

    [Theory]
    [InlineData(null, null, true)]
    [InlineData("pdf", "UserChoice", true)]
    [InlineData("pdf", @"UserChoiceLatest\ProgId", true)]
    [InlineData("dwg", "UserChoice", false)]
    [InlineData("ai", @"UserChoiceLatest\ProgId", false)]
    [InlineData("eps", "UserChoice", false)]
    public void Files_tied_to_the_program_get_the_pdf_icon_unless_another_type_is_tied_to_it(
        string? tiedExtension, string? choiceKey, bool expectsPdfIcon)
    {
        var registryBase = $@"Software\YrkTest\{Guid.NewGuid():N}";
        var exe = Path.Combine(AppContext.BaseDirectory, "YrkEasyPdf.exe");
        var assets = Path.Combine(AppContext.BaseDirectory, "Assets");
        try
        {
            if (tiedExtension is not null)
            {
                using var choice = Registry.CurrentUser.CreateSubKey(
                    $@"{registryBase}\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.{tiedExtension}\{choiceKey}");
                choice.SetValue("ProgId", @"Applications\YrkEasyPdf.exe");
            }

            FileAssociation.Register(registryBase, exe, assets);

            var application = $@"{registryBase}\Classes\Applications\YrkEasyPdf.exe";
            Assert.Equal(
                expectsPdfIcon ? $"\"{Path.Combine(assets, "file-pdf.ico")}\",0" : $"\"{exe}\",0",
                Registry.GetValue($@"HKEY_CURRENT_USER\{application}\DefaultIcon", null, null));

            FileAssociation.Unregister(registryBase);
            using var removed = Registry.CurrentUser.OpenSubKey(application);
            Assert.Null(removed);
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(registryBase, throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void Program_icon_follows_the_choices_again_and_an_unreadable_choice_does_not_stop_registration()
    {
        var registryBase = $@"Software\YrkTest\{Guid.NewGuid():N}";
        var exe = Path.Combine(AppContext.BaseDirectory, "YrkEasyPdf.exe");
        var assets = Path.Combine(AppContext.BaseDirectory, "Assets");
        var pdfIcon = $"\"{Path.Combine(assets, "file-pdf.ico")}\",0";
        var exeIcon = $"\"{exe}\",0";
        var choiceKey = $@"{registryBase}\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.dwg\UserChoice";
        var deny = new RegistryAccessRule(WindowsIdentity.GetCurrent().User!, RegistryRights.QueryValues, AccessControlType.Deny);
        object? Icon() => Registry.GetValue($@"HKEY_CURRENT_USER\{registryBase}\Classes\Applications\YrkEasyPdf.exe\DefaultIcon", null, null);
        using var choice = Registry.CurrentUser.CreateSubKey(choiceKey);
        try
        {
            choice.SetValue("ProgId", @"Applications\YrkEasyPdf.exe");
            FileAssociation.Register(registryBase, exe, assets);
            Assert.Equal(exeIcon, Icon());

            choice.SetValue("ProgId", "YRK.EasyPdf.Drawing");
            FileAssociation.Register(registryBase, exe, assets);
            Assert.Equal(pdfIcon, Icon());
            Registry.CurrentUser.DeleteSubKeyTree($@"{registryBase}\RegisteredApplications");

            var security = choice.GetAccessControl();
            security.AddAccessRule(deny);
            choice.SetAccessControl(security);
            Assert.Throws<System.Security.SecurityException>(() => Registry.CurrentUser.OpenSubKey(choiceKey));

            FileAssociation.Register(registryBase, exe, assets);
            Assert.Equal(exeIcon, Icon());
            Assert.NotNull(Registry.GetValue($@"HKEY_CURRENT_USER\{registryBase}\RegisteredApplications", "YRK PDF", null));
        }
        finally
        {
            var security = choice.GetAccessControl();
            security.RemoveAccessRule(deny);
            choice.SetAccessControl(security);
            Registry.CurrentUser.DeleteSubKeyTree(registryBase, throwOnMissingSubKey: false);
        }
    }

    [PowerShellFact]
    public async Task Generator_produces_byte_identical_icons_and_website_png_on_repeated_runs()
    {
        var script = Path.Combine(FindRoot(), "build", "make-icon.ps1");
        var work = Directory.CreateTempSubdirectory("yrk-file-icons-");
        try
        {
            var first = Directory.CreateDirectory(Path.Combine(work.FullName, "first")).FullName;
            var second = Directory.CreateDirectory(Path.Combine(work.FullName, "second")).FullName;
            await GenerateIcons(script, first);
            await GenerateIcons(script, second);
            foreach (var name in IconNames.Append("icon.png"))
                Assert.Equal(File.ReadAllBytes(Path.Combine(first, name)), File.ReadAllBytes(Path.Combine(second, name)));
        }
        finally
        {
            work.Delete(recursive: true);
        }
    }

    private static async Task GenerateIcons(string script, string output)
    {
        var start = new ProcessStartInfo(PowerShell)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
        };
        string[] args = ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script,
            "-Output", Path.Combine(output, "app.ico"), "-WebsiteIcon", Path.Combine(output, "icon.png")];
        foreach (var arg in args) start.ArgumentList.Add(arg);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start the icon generator.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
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
    }

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "YrkPdfStudio.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
