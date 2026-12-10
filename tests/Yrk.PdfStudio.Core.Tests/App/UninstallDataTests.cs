using System.Diagnostics;
using Yrk.PdfStudio.App.Services;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class UninstallDataTests : IDisposable
{
    private readonly string _base = Directory.CreateDirectory(PrivateTempDirectory.Path + "-uninstall-" + Guid.NewGuid().ToString("N")).FullName;

    public void Dispose()
    {
        try { Directory.Delete(_base, recursive: true); } catch (IOException) { }
    }

    private string MakeData(string parentName = "YRK")
    {
        var root = Directory.CreateDirectory(Path.Combine(_base, parentName, "EasyPdf")).FullName;
        File.WriteAllText(Path.Combine(root, "stamps.json"), "[]");
        Directory.CreateDirectory(Path.Combine(root, "DigitalIDs"));
        File.WriteAllText(Path.Combine(root, "DigitalIDs", "test.pfx"), "x");
        return root;
    }

    [Fact]
    public void Delete_removes_the_data_folder_and_its_empty_YRK_parent()
    {
        var root = MakeData();

        Assert.True(UninstallData.Delete(root));
        Assert.False(Directory.Exists(root));
        Assert.False(Directory.Exists(Path.Combine(_base, "YRK")));
        Assert.True(Directory.Exists(_base));
    }

    [Fact]
    public void Delete_keeps_a_YRK_parent_that_holds_other_programs_data()
    {
        var root = MakeData();
        var other = Directory.CreateDirectory(Path.Combine(_base, "YRK", "PdfStudio")).FullName;
        File.WriteAllText(Path.Combine(other, "keep.txt"), "keep");

        Assert.True(UninstallData.Delete(root));
        Assert.True(File.Exists(Path.Combine(other, "keep.txt")));
    }

    [Fact]
    public void Delete_never_removes_a_parent_not_named_YRK()
    {
        var root = MakeData("Other");

        Assert.True(UninstallData.Delete(root));
        Assert.True(Directory.Exists(Path.Combine(_base, "Other")));
    }

    [Fact]
    public void Delete_refuses_a_drive_root() =>
        Assert.False(UninstallData.Delete(Path.GetPathRoot(_base)!));

    [Fact]
    public void Delete_does_not_follow_a_junction_out_of_the_data_folder()
    {
        var root = MakeData();
        var outside = Directory.CreateDirectory(Path.Combine(_base, "MyDocuments")).FullName;
        var userFile = Path.Combine(outside, "contract.pdf");
        File.WriteAllText(userFile, "user file");
        var link = Path.Combine(root, "link");
        using (var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{outside}\"")
               { CreateNoWindow = true, UseShellExecute = false })!)
        {
            mklink.WaitForExit();
        }
        Assert.True(Directory.Exists(link));

        Assert.True(UninstallData.Delete(root));
        Assert.True(File.Exists(userFile));
    }

    [Fact]
    public void Delete_keeps_everything_when_the_data_folder_itself_is_a_junction()
    {
        var outside = Directory.CreateDirectory(Path.Combine(_base, "MyDocuments")).FullName;
        var userFile = Path.Combine(outside, "contract.pdf");
        File.WriteAllText(userFile, "user file");
        Directory.CreateDirectory(Path.Combine(_base, "YRK"));
        var root = Path.Combine(_base, "YRK", "EasyPdf");
        using (var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{root}\" \"{outside}\"")
               { CreateNoWindow = true, UseShellExecute = false })!)
        {
            mklink.WaitForExit();
        }
        Assert.True(Directory.Exists(root));

        Assert.False(UninstallData.Delete(root));
        Assert.True(File.Exists(userFile));
        Assert.True(Directory.Exists(root));
        Directory.Delete(root); // removes only the link, so Dispose can clean up
    }

    [Fact]
    public void Question_names_the_folder_and_keeps_by_default_in_both_languages()
    {
        var text = UninstallData.Question(@"C:\Users\A\AppData\Local\YRK\EasyPdf");

        Assert.Contains(@"C:\Users\A\AppData\Local\YRK\EasyPdf", text);
        Assert.Contains("ไม่ = เก็บไว้ (ค่าเริ่มต้น)", text);
        Assert.Contains("No = keep (default)", text);
        Assert.Contains("never deleted", text);
        Assert.DoesNotContain("Microsoft Store", text);
    }

    [Fact]
    public void Question_mentions_the_store_copy_only_when_installed_and_still_keeps_by_default()
    {
        var text = UninstallData.Question(@"C:\Users\A\AppData\Local\YRK\EasyPdf", true);

        Assert.Contains("รุ่น Microsoft Store ในเครื่องนี้ใช้ข้อมูลชุดเดียวกัน", text);
        Assert.Contains("The Microsoft Store version on this PC uses the same data", text);
        Assert.Contains("ไม่ = เก็บไว้ (ค่าเริ่มต้น)", text);
        Assert.Contains("No = keep (default)", text);
    }
}
