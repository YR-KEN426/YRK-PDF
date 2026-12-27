using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Yrk.PdfStudio.App.Services;

/// <summary>
/// Registers YRK PDF for supported files for the current user: it appears under "Open with" and in
/// Settings › Default apps, but it never takes over the default viewer by itself (Windows leaves that
/// choice to the user). Called by the installer hooks; nothing here needs administrator rights.
/// </summary>
public static class FileAssociation
{
    private const string ProgId = "YRK.EasyPdf.Document";
    private const string DrawingProgId = "YRK.EasyPdf.Drawing";
    private const string AppName = "YRK PDF";
    /// <summary>The name up to 1.0.7; its entry in RegisteredApplications is removed so Default apps lists the app once.</summary>
    private const string OldAppName = "YRK Easy PDF";
    private const string RegistryBase = "Software";
    private const string ExeName = "YrkEasyPdf.exe";

    /// <summary>Files offered under "Open with". Illustrator files open when saved PDF-compatible.</summary>
    private static readonly (string Extension, string ProgId, string TypeName, string? OldProgId)[] Associations =
    [
        (".pdf", ProgId, "PDF document", null),
        (".ai", "YRK.EasyPdf.Illustrator", "Adobe Illustrator file", ProgId),
        (".dwg", DrawingProgId, "AutoCAD drawing", null),
        (".dxf", "YRK.EasyPdf.Dxf", "DXF drawing", DrawingProgId),
    ];

    public static void Register()
    {
        var exe = Environment.ProcessPath;
        if (exe is null)
        {
            return;
        }

        Register(RegistryBase, exe, Path.Combine(Path.GetDirectoryName(exe)!, "Assets"), notifyShell: true);
    }

    internal static void Register(string registryBase, string exe, string assetsDirectory, bool notifyShell = false)
    {
        var classes = $@"{registryBase}\Classes";
        var capabilitiesKey = $@"{registryBase}\YRK\EasyPdf\Capabilities";
        var command = $"\"{exe}\" \"%1\"";
        var exeIcon = $"\"{exe}\",0";
        foreach (var (extension, progIdName, typeName, oldProgId) in Associations)
        {
            using var progId = Registry.CurrentUser.CreateSubKey($@"{classes}\{progIdName}");
            progId.SetValue(null, typeName);
            progId.SetValue("FriendlyTypeName", typeName);
            var iconPath = Path.GetFullPath(Path.Combine(assetsDirectory, $"file-{extension[1..]}.ico"));
            using var icon = progId.CreateSubKey("DefaultIcon");
            icon.SetValue(null, File.Exists(iconPath) ? $"\"{iconPath}\",0" : exeIcon);
            using var open = progId.CreateSubKey(@"shell\open\command");
            open.SetValue(null, command);

            using var openWith = Registry.CurrentUser.CreateSubKey($@"{classes}\{extension}\OpenWithProgids");
            if (oldProgId is not null)
            {
                openWith.DeleteValue(oldProgId, throwOnMissingValue: false);
            }
            openWith.SetValue(progIdName, Array.Empty<byte>(), RegistryValueKind.None);
        }

        using (var application = Registry.CurrentUser.CreateSubKey($@"{classes}\Applications\{ExeName}"))
        {
            application.SetValue("FriendlyAppName", AppName);
            using var types = application.CreateSubKey("SupportedTypes");
            foreach (var (extension, _, _, _) in Associations)
            {
                types.SetValue(extension, string.Empty);
            }

            using var open = application.CreateSubKey(@"shell\open\command");
            open.SetValue(null, command);

            // Files tied to the program itself (chosen by browsing to the .exe before it was registered) take
            // their icon from here. All file types share it, so it is the PDF one only while no other type uses it.
            var pdfIcon = Path.GetFullPath(Path.Combine(assetsDirectory, "file-pdf.ico"));
            using var icon = application.CreateSubKey("DefaultIcon");
            icon.SetValue(null, File.Exists(pdfIcon) && !IsOtherTypeTiedToProgram(registryBase) ? $"\"{pdfIcon}\",0" : exeIcon);
        }

        using (var capabilities = Registry.CurrentUser.CreateSubKey(capabilitiesKey))
        {
            capabilities.SetValue("ApplicationName", AppName);
            capabilities.SetValue("ApplicationDescription", "Read, fill, sign, comment and edit PDF documents, and view AutoCAD drawings.");
            capabilities.SetValue("ApplicationIcon", exeIcon);
            using var associations = capabilities.CreateSubKey("FileAssociations");
            foreach (var (extension, progIdName, _, _) in Associations)
            {
                associations.SetValue(extension, progIdName);
            }
        }

        using (var registered = Registry.CurrentUser.CreateSubKey($@"{registryBase}\RegisteredApplications"))
        {
            registered.DeleteValue(OldAppName, throwOnMissingValue: false);
            registered.SetValue(AppName, capabilitiesKey);
        }

        if (notifyShell)
        {
            NotifyShell();
        }
    }

    /// <summary>
    /// Whether the user's default for any type but .pdf is the program itself instead of a registered file type.
    /// An unreadable choice counts as yes, so the files keep the program icon and the registration goes on.
    /// </summary>
    private static bool IsOtherTypeTiedToProgram(string registryBase)
    {
        try
        {
            using var types = Registry.CurrentUser.OpenSubKey($@"{registryBase}\Microsoft\Windows\CurrentVersion\Explorer\FileExts");
            foreach (var extension in types?.GetSubKeyNames() ?? [])
            {
                if (extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // Newer Windows 11 builds keep the choice under UserChoiceLatest.
                foreach (var choice in new[] { "UserChoice", @"UserChoiceLatest\ProgId" })
                {
                    using var key = types!.OpenSubKey($@"{extension}\{choice}");
                    if (string.Equals(key?.GetValue("ProgId") as string, $@"Applications\{ExeName}", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            return false;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return true;
        }
    }

    public static void Unregister() => Unregister(RegistryBase, notifyShell: true);

    internal static void Unregister(string registryBase, bool notifyShell = false)
    {
        var classes = $@"{registryBase}\Classes";
        foreach (var (extension, progIdName, _, oldProgId) in Associations)
        {
            Registry.CurrentUser.DeleteSubKeyTree($@"{classes}\{progIdName}", throwOnMissingSubKey: false);
            using var openWith = Registry.CurrentUser.OpenSubKey($@"{classes}\{extension}\OpenWithProgids", writable: true);
            openWith?.DeleteValue(progIdName, throwOnMissingValue: false);
            if (oldProgId is not null)
            {
                openWith?.DeleteValue(oldProgId, throwOnMissingValue: false);
            }
        }

        Registry.CurrentUser.DeleteSubKeyTree($@"{classes}\Applications\{ExeName}", throwOnMissingSubKey: false);
        Registry.CurrentUser.DeleteSubKeyTree($@"{registryBase}\YRK\EasyPdf", throwOnMissingSubKey: false);

        using (var registered = Registry.CurrentUser.OpenSubKey($@"{registryBase}\RegisteredApplications", writable: true))
        {
            registered?.DeleteValue(AppName, throwOnMissingValue: false);
            registered?.DeleteValue(OldAppName, throwOnMissingValue: false);
        }

        if (notifyShell)
        {
            NotifyShell();
        }
    }

    private static void NotifyShell() => SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0, IntPtr.Zero, IntPtr.Zero);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
}
