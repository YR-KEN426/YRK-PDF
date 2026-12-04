using System.Reflection;
using System.Runtime.CompilerServices;
using Yrk.PdfStudio.App.Localization;
using Yrk.PdfStudio.App.ViewModels;

namespace Yrk.PdfStudio.Core.Tests;

[Collection("WPF Application")] // flips the process-wide Loc.Language
public sealed class AppTabTests
{
    [Fact]
    public void Open_many_files_confirmation_uses_current_language_after_each_switch()
    {
        var model = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
        var dialogs = new ScriptedDialogs();
        typeof(MainViewModel).GetField("_dialogs", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(model, dialogs.Service);
        var previous = Loc.Language;
        try
        {
            foreach (var language in new[] { Loc.Thai, Loc.English, Loc.Thai })
            {
                Loc.Language = language;
                dialogs.Answer("Confirm", true);
                Assert.True(model.ConfirmOpenManyFiles(21));
            }
            var messages = dialogs.Named("Confirm").Select(call => Assert.IsType<string>(call.Arguments[0])).ToArray();
            Assert.Equal(new[] { "เปิด 21 ไฟล์ในแท็บหรือไม่? อาจใช้เวลาสักครู่",
                "Open 21 files in tabs? This may take a while.", "เปิด 21 ไฟล์ในแท็บหรือไม่? อาจใช้เวลาสักครู่" }, messages);
            Assert.True(model.ConfirmOpenManyFiles(20));
            Assert.Equal(3, dialogs.Named("Confirm").Length);
        }
        finally { Loc.Language = previous; }
    }

    [Fact]
    public async Task Single_file_open_on_empty_model_and_cancel_keep_existing_behavior()
    {
        await using var app = new AppTestHarness();
        var path = app.CreatePdf();
        var newTabRequests = new List<string>();
        app.Model.OpenManyInTabsRequested += _ => throw new InvalidOperationException("Single file used batch opener");
        app.Dialogs.Answer("PickPdfFiles", (object)new[] { path });
        await app.Model.OpenCommand.ExecuteAsync(null);
        Assert.Equal(path, app.Model.DocumentPath);
        Assert.Empty(newTabRequests);

        app.Model.OpenFileRequested += (file, _) =>
        {
            newTabRequests.Add(file);
            return Task.CompletedTask;
        };

        // Cancellation (the fake defaults to an empty list) changes nothing.
        await app.Model.OpenCommand.ExecuteAsync(null);
        Assert.Equal(path, app.Model.DocumentPath);
        Assert.Empty(newTabRequests);

        app.Dialogs.Answer("PickPdfFiles", (object)new[] { "another.pdf" });
        await app.Model.OpenCommand.ExecuteAsync(null);
        Assert.Equal(new[] { "another.pdf" }, newTabRequests);
        Assert.Equal(path, app.Model.DocumentPath);
    }

    [Fact]
    public async Task Closing_last_tab_keeps_language_notifications_until_the_model_is_closed()
    {
        await using var app = new AppTestHarness();
        var originalLanguage = Loc.Language;
        var otherLanguage = originalLanguage == Loc.English ? Loc.Thai : Loc.English;
        var notifications = new List<string?>();
        app.Model.PropertyChanged += (_, e) => notifications.Add(e.PropertyName);
        try
        {
            await app.Model.CloseTabAsync(keepAlive: true);
            notifications.Clear();

            Loc.Language = otherLanguage;

            Assert.Contains(string.Empty, notifications);

            await app.Model.CloseTabAsync();
            notifications.Clear();

            Loc.Language = originalLanguage;

            Assert.Empty(notifications);
        }
        finally
        {
            Loc.Language = originalLanguage;
        }
    }
}
