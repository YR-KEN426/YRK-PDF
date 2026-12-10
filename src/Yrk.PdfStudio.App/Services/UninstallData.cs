using System.IO;
using System.Runtime.InteropServices;
using Yrk.PdfStudio.Core;

namespace Yrk.PdfStudio.App.Services;

/// <summary>
/// B-053: when the GitHub copy is uninstalled, asks whether to delete the user's data too (Ken 2026-11-23:
/// ask first, keep by default). Velopack kills the uninstall hook after 30 seconds, so an unanswered question
/// keeps the data. Only the program's own data folder is deleted, never files in the user's folders.
/// </summary>
internal static class UninstallData
{
    private static readonly TimeSpan AnswerTime = TimeSpan.FromSeconds(25);

    public static void AskAndDelete()
    {
        try
        {
            // A test or custom data folder (YRK_EASYPDF_DATA_DIR) is never deleted by the uninstaller.
            if (UserDataLocation.TryGetOverride(out _)) return;
            var root = UserDataLocation.Root;
            // Codex review 2026-12-10: an empty LocalAppData would give a relative path under the working folder.
            if (!Path.IsPathFullyQualified(root)) return;
            if (!Directory.Exists(root) || !Directory.EnumerateFileSystemEntries(root).Any()) return;

            var ask = Task.Run(() => MessageBoxW(IntPtr.Zero, Question(root, PackageIdentity.StoreCopyInstalled()), "YRK PDF",
                MB_YESNO | MB_ICONWARNING | MB_DEFBUTTON2 | MB_TOPMOST | MB_SETFOREGROUND));
            if (ask.Wait(AnswerTime) && ask.Result == IDYES) Delete(root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AggregateException)
        {
            // Keeping the data is the safe result; the uninstall itself continues.
        }
    }

    internal static string Question(string root, bool storeCopyInstalled = false) =>
        "ลบข้อมูลของคุณใน YRK PDF ด้วยไหม?\n\n"
        + "ตรายาง รูปลายเซ็น Digital ID ใบรับรองที่เชื่อถือ ข้อมูล e-Tax การตั้งค่า และไฟล์ภาษา OCR ในโฟลเดอร์\n"
        + root + "\n\n"
        + "ใช่ = ลบถาวร กู้คืนไม่ได้\n"
        + "ไม่ = เก็บไว้ (ค่าเริ่มต้น) ติดตั้งใหม่แล้วใช้ต่อได้\n"
        + "ไฟล์ PDF และไฟล์อื่นในโฟลเดอร์ของคุณจะไม่ถูกลบ\n"
        + (storeCopyInstalled
            ? "รุ่น Microsoft Store ในเครื่องนี้ใช้ข้อมูลชุดเดียวกัน ถ้าลบ รุ่น Store จะไม่เห็นข้อมูลนี้ด้วย\n"
            : "")
        + "\n"
        + "Also delete your YRK PDF data?\n\n"
        + "Stamps, signature images, Digital IDs, trusted certificates, e-Tax data, settings and OCR language files in the folder above.\n"
        + "Yes = delete permanently (cannot be undone). No = keep (default); reinstalling uses it again.\n"
        + "Your PDFs and other files in your own folders are never deleted."
        + (storeCopyInstalled
            ? "\nThe Microsoft Store version on this PC uses the same data. If you delete it, the Store version will not see this data either."
            : "");

    /// <summary>Deletes <paramref name="root"/> and, if then empty, its "YRK" parent. Returns false if anything was left.</summary>
    internal static bool Delete(string root)
    {
        var full = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
        if (string.Equals(full, Path.GetPathRoot(full)?.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        {
            return false; // never a drive root
        }

        // Codex review 2026-12-10: if the data folder or its YRK parent is itself a link, its target is not ours; keep it all.
        if (IsLink(full) || IsLink(Path.GetDirectoryName(full))) return false;
        if (Directory.Exists(full)) DeleteTree(full);

        var parent = Path.GetDirectoryName(full);
        if (parent is not null && string.Equals(Path.GetFileName(parent), "YRK", StringComparison.OrdinalIgnoreCase)
            && Directory.Exists(parent) && !Directory.EnumerateFileSystemEntries(parent).Any())
        {
            try { Directory.Delete(parent); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        return !Directory.Exists(full);
    }

    /// <summary>
    /// Deletes as much of <paramref name="folder"/> as it can. Junctions and symbolic links are removed as links and
    /// never followed (Directory.Delete(recursive) fails on junctions without admin rights).
    /// </summary>
    private static void DeleteTree(string folder)
    {
        foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
        {
            try
            {
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    if (entry is DirectoryInfo) Directory.Delete(entry.FullName); else File.Delete(entry.FullName);
                }
                else if (entry is DirectoryInfo directory)
                {
                    DeleteTree(directory.FullName);
                }
                else
                {
                    entry.Delete();
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        try { Directory.Delete(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static bool IsLink(string? path) =>
        path is not null && Directory.Exists(path) && new DirectoryInfo(path).Attributes.HasFlag(FileAttributes.ReparsePoint);

    private const uint MB_YESNO = 0x4, MB_ICONWARNING = 0x30, MB_DEFBUTTON2 = 0x100, MB_SETFOREGROUND = 0x10000, MB_TOPMOST = 0x40000;
    private const int IDYES = 6;

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);
}
