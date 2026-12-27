using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Yrk.PdfStudio.App;
using Yrk.PdfStudio.App.Localization;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Testing;

namespace Yrk.PdfStudio.Core.Tests;

[Collection("WPF Application")]
public sealed class SnapshotTests
{
    [Fact]
    public async Task Cross_page_drag_clips_to_start_page_and_copies_at_selected_dpi_independent_of_zoom()
    {
        await using var app = new AppTestHarness();
        var sample = await CorpusPdfFactory.CreateAsync("mixed-pages", app.Folder, app.Engine);
        Assert.True(await app.OpenAsync(sample.Path));
        var model = app.Model;
        var page = model.Pages[0]; // 400 × 300 points. The next page has a different size and rotation.
        var copies = new List<BitmapSource>();
        model.WriteSnapshotToClipboard = copies.Add;
        model.CurrentTool = AnnotationTool.Snapshot;

        Assert.Equal(200, model.SnapshotDpi);
        Assert.True(model.BeginPageGesture(page, new(0, .5)));
        model.UpdatePageGesture(new(1.2, 1.5));
        await model.EndPageGesture(new(1.2, 1.5));

        Assert.Same(page, model.SnapshotSelection!.Page);
        Assert.Equal(new NormalizedRect(0, .5, 1, .5), model.SnapshotSelection.Bounds);
        AssertImage(Assert.Single(copies), 1111, 417, 200);
        Assert.Equal(Loc.T("Image copied"), model.StatusMessage);
        Assert.False(model.IsDirty);
        Assert.False(model.UndoCommand.CanExecute(null));

        model.ZoomBy(1);
        await model.CopySnapshotCommand.ExecuteAsync(null);
        AssertImage(copies[1], 1111, 417, 200);
        model.SnapshotDpi = 150;
        await model.CopySnapshotCommand.ExecuteAsync(null);
        AssertImage(copies[2], 833, 313, 150);
        model.SnapshotDpi = 300;
        await model.CopySnapshotCommand.ExecuteAsync(null);
        AssertImage(copies[3], 1667, 625, 300);
    }

    [Fact]
    public async Task Escape_cancels_preview_releases_tool_and_prevents_copy_on_mouse_up()
    {
        await using var app = new AppTestHarness();
        Assert.True(await app.OpenAsync(app.CreatePdf()));
        var model = app.Model;
        var page = model.Pages[0];
        model.WriteSnapshotToClipboard = _ => throw new Xunit.Sdk.XunitException("Cancelled Snapshot reached clipboard.");
        model.CurrentTool = AnnotationTool.Snapshot;
        Assert.True(model.BeginPageGesture(page, new(.1, .2)));
        model.UpdatePageGesture(new(.4, .5));
        Assert.NotNull(page.Preview);

        Assert.True(model.TryCancelEditingTool());

        Assert.Equal(AnnotationTool.Select, model.CurrentTool);
        Assert.Null(page.Preview);
        await model.EndPageGesture(new(.4, .5));
        Assert.Null(model.SnapshotSelection);
        Assert.False(model.UndoCommand.CanExecute(null));
    }

    [Fact]
    public async Task Copy_restriction_blocks_both_outputs_and_owner_can_copy_without_reopening_or_unmasking()
    {
        await using var app = new AppTestHarness();
        var sample = await CorpusPdfFactory.CreateAsync("password", app.Folder, app.Engine);
        var original = File.ReadAllBytes(sample.Path);
        app.Dialogs.Answer("PromptPassword", sample.Password);
        Assert.True(await app.OpenAsync(sample.Path));
        var model = app.Model;
        var page = model.Pages[0];
        var copies = new List<BitmapSource>();
        model.WriteSnapshotToClipboard = copies.Add;
        await Drag(model, page, AnnotationTool.Redact, new(.1, .1), new(.2, .2));

        app.Dialogs.Answer("AskOwnerPassword", sample.Password, null); // A valid open password grants no copy permission.
        await Drag(model, page, AnnotationTool.Snapshot, new(.1, .1), new(.3, .3));
        Assert.Equal(2, app.Dialogs.Named("AskOwnerPassword").Length);
        Assert.Empty(copies);
        Assert.Equal(Loc.T("The document does not allow copying an image."), model.StatusMessage);

        app.Dialogs.Answer("AskOwnerPassword", (object?)null);
        await model.SaveSnapshotCommand.ExecuteAsync(null);
        Assert.Empty(app.Dialogs.Named("PickSaveFile"));
        Assert.Equal(Loc.T("The document does not allow copying an image."), model.StatusMessage);

        app.Dialogs.Answer("AskOwnerPassword", "corpus-owner");
        await model.CopySnapshotCommand.ExecuteAsync(null);
        Assert.Equal(new byte[] { 0, 0, 0 }, Pixel(Assert.Single(copies), 10, 10));
        Assert.Same(page, model.Pages[0]);
        Assert.Single(page.RedactionMarks);
        Assert.Equal(original, File.ReadAllBytes(sample.Path));
        Assert.Equal(sample.Path, Assert.Single(Directory.GetFiles(app.Folder, "*.pdf")));
    }

    [Fact]
    public async Task Pdfium_crop_blackens_only_intersections_and_ignores_unsaved_placed_text()
    {
        await using var app = new AppTestHarness();
        var sample = await CorpusPdfFactory.CreateAsync("scan", app.Folder, app.Engine);
        Assert.True(await app.OpenAsync(sample.Path));
        var model = app.Model;
        var page = model.Pages[0];
        var copies = new List<BitmapSource>();
        model.WriteSnapshotToClipboard = copies.Add;
        var start = new NormalizedPoint(.25, .25);
        var end = new NormalizedPoint(.5, .5);
        await Drag(model, page, AnnotationTool.Snapshot, start, end);
        var baseline = Assert.Single(copies);

        model.CurrentTool = AnnotationTool.Select;
        model.AddTextCommand.Execute(null);
        model.OnPageClicked(page, .42, .38);
        model.CommitText(Assert.Single(page.Items), "Unsaved synthetic text");
        await Drag(model, page, AnnotationTool.Redact, new(.125, .125), new(.375, .375));
        await Drag(model, page, AnnotationTool.Redact, new(.45, .45), new(.6, .6));
        await Drag(model, page, AnnotationTool.Redact, new(.7, .7), new(.8, .8));
        await Drag(model, page, AnnotationTool.Redact, new(.5001, .35), new(.6, .4));
        await Drag(model, page, AnnotationTool.Snapshot, start, end);
        var masked = copies[1];

        Assert.NotEqual(new byte[] { 0, 0, 0 }, Pixel(baseline, 0, 0));
        Assert.Equal(new byte[] { 0, 0, 0 }, Pixel(masked, 0, 0));
        Assert.Equal(new byte[] { 0, 0, 0 }, Pixel(masked, masked.PixelWidth - 1, masked.PixelHeight - 1));
        // The final crop pixel straddles the adjacent mark even though the PDF point rectangles do not overlap.
        Assert.Equal(new byte[] { 0, 0, 0 }, Pixel(masked, masked.PixelWidth - 1, masked.PixelHeight / 2));
        Assert.Equal(Pixel(baseline, masked.PixelWidth - 2, masked.PixelHeight / 2),
            Pixel(masked, masked.PixelWidth - 2, masked.PixelHeight / 2));
        // Every pixel in the column between the two marks matches the original PDFium output.
        var column = 3 * masked.PixelWidth / 5;
        Assert.Equal(Pixels(baseline, new Int32Rect(column, 0, 1, masked.PixelHeight)),
            Pixels(masked, new Int32Rect(column, 0, 1, masked.PixelHeight)));
        Assert.Contains(Loc.T("Unsaved placements are omitted."), model.StatusMessage);
        Assert.Single(page.Items);
    }

    [Theory]
    [InlineData("en", "light", "Snapshot", "source page 1.png")]
    [InlineData("th", "light", "จับภาพบางส่วน", "source หน้า 1.png")]
    [InlineData("en", "dark", "Snapshot", "source page 1.png")]
    [InlineData("th", "dark", "จับภาพบางส่วน", "source หน้า 1.png")]
    [InlineData("th", "high-contrast", "จับภาพบางส่วน", "source หน้า 1.png")]
    public void Toolbar_has_localized_uia_name_and_save_suggests_localized_png(string language, string theme, string name, string fileName)
    {
        Sta.Run(() =>
        {
            using var wpf = new WpfTestApp(language, theme == "high-contrast" ? "light" : theme);
            if (theme == "high-contrast")
                Application.Current.Resources.MergedDictionaries[1] = ThemeTestResources.Load("HighContrast");
            var app = new AppTestHarness();
            MainWindow? window = null;
            try
            {
                var source = app.CreatePdf();
                var original = File.ReadAllBytes(source);
                WpfTestApp.Await(app.OpenAsync(source));
                window = new MainWindow(app.Model, () => throw new NotSupportedException())
                {
                    Width = 1366,
                    Height = 768,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -32000,
                    Top = -32000,
                    ShowActivated = false,
                    ShowInTaskbar = false,
                };
                window.Show(); // Materialize the viewport without activating the window or using desktop input.
                WpfTestApp.Layout(window);
                // Existing PDF page templates can report transient transform bindings on their first layout.
                wpf.Errors.Clear();
                var toggle = Assert.IsType<ToggleButton>(window.FindName("SnapshotToggle"));
                Assert.Equal(name, AutomationProperties.GetName(toggle));
                Assert.Equal(Loc.T("Drag on a page to copy an image"), toggle.ToolTip);

                app.Model.WriteSnapshotToClipboard = _ => { };
                toggle.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
                Assert.Equal(AnnotationTool.Snapshot, app.Model.CurrentTool);
                WpfTestApp.Await(Drag(app.Model, app.Model.Pages[0], AnnotationTool.Snapshot, new(.9, .1), new(1, .9)));
                WpfTestApp.Layout(window);
                var scroller = Assert.IsType<ScrollViewer>(window.FindName("PageScroller"));
                var viewport = WpfTestApp.Descendants(scroller).OfType<ScrollContentPresenter>().First();
                var bar = Assert.IsType<Border>(window.FindName("SnapshotActions"));
                Assert.Equal(Visibility.Visible, bar.Visibility);
                Assert.Same(Application.Current.Resources["SurfaceBrush"], bar.Background);
                Assert.Same(Application.Current.Resources["DividerBrush"], bar.BorderBrush);
                Assert.True(bar.ActualWidth > 0 && bar.ActualHeight > 0);
                var position = bar.TranslatePoint(new Point(), viewport);
                Assert.InRange(position.X, -.5, viewport.ActualWidth - bar.ActualWidth + .5);
                Assert.InRange(position.Y, -.5, viewport.ActualHeight - bar.ActualHeight + .5);
                var resolution = Assert.Single(WpfTestApp.Descendants(bar).OfType<ComboBox>());
                Assert.Equal(new[] { 150, 200, 300 }, resolution.Items.Cast<int>());
                Assert.Equal(200, resolution.SelectedItem);
                resolution.SetCurrentValue(Selector.SelectedItemProperty, 300);
                Assert.Equal(300, app.Model.SnapshotDpi);
                var destination = app.PathFor(fileName);
                var saveButton = Assert.Single(WpfTestApp.Descendants(bar).OfType<Button>(),
                    button => ReferenceEquals(button.Command, app.Model.SaveSnapshotCommand));
                FocusManager.SetFocusedElement(window, saveButton);
                app.Dialogs.Answer("PickSaveFile", destination);
                WpfTestApp.Await(app.Model.SaveSnapshotCommand.ExecuteAsync(null));
                Assert.Same(scroller, FocusManager.GetFocusedElement(window));

                Assert.Equal(fileName, Assert.Single(app.Dialogs.Named("PickSaveFile")).Arguments[0]);
                using var png = File.OpenRead(destination);
                var frame = Assert.Single(new PngBitmapDecoder(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames);
                Assert.InRange(frame.DpiX, 299.9, 300.1);
                Assert.Equal(original, File.ReadAllBytes(source));
                FocusManager.SetFocusedElement(window, saveButton);
                app.Dialogs.Answer("PickSaveFile", (string?)null);
                WpfTestApp.Await(app.Model.SaveSnapshotCommand.ExecuteAsync(null));
                Assert.Same(scroller, FocusManager.GetFocusedElement(window));
                var presentation = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
                var escape = new KeyEventArgs(Keyboard.PrimaryDevice, presentation, 0, Key.Escape)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                WpfTestApp.HoldKeys();
                scroller.RaiseEvent(escape);
                Assert.True(escape.Handled);
                WpfTestApp.Layout(window);
                Assert.False(toggle.IsChecked);
                Assert.Equal(Visibility.Collapsed, bar.Visibility);
                Assert.True(wpf.Errors.Count == 0, string.Join(Environment.NewLine, wpf.Errors));
                return true;
            }
            finally
            {
                window?.Close();
                WpfTestApp.Await(app.DisposeAsync().AsTask());
            }
        });
    }

    [Fact]
    public void Clipboard_data_serializes_png_and_dib_for_native_paste_consumers()
    {
        Sta.Run(() =>
        {
            var image = BitmapSource.Create(2, 3, 200, 200, PixelFormats.Bgr32, null, new byte[24], 8);
            var data = (System.Runtime.InteropServices.ComTypes.IDataObject)PdfSnapshot.CreateClipboardData(image);
            var png = ReadFormat("PNG");
            Assert.Equal(Convert.FromHexString("89504E470D0A1A0A"), png[..8]);
            var dib = ReadFormat(DataFormats.Dib);
            Assert.True(BinaryPrimitives.ReadInt32LittleEndian(dib) >= 40); // DIB header, no BMP file signature.
            Assert.Equal(2, BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(4)));
            Assert.Equal(3, Math.Abs(BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(8))));
            return true;

            byte[] ReadFormat(string name)
            {
                var format = new FORMATETC { cfFormat = unchecked((short)DataFormats.GetDataFormat(name).Id),
                    dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = TYMED.TYMED_HGLOBAL };
                data.GetData(ref format, out var medium);
                try
                {
                    var bytes = new byte[12];
                    var pointer = GlobalLock(medium.unionmember);
                    Assert.NotEqual(IntPtr.Zero, pointer);
                    try { Marshal.Copy(pointer, bytes, 0, bytes.Length); }
                    finally { _ = GlobalUnlock(medium.unionmember); }
                    return bytes;
                }
                finally { ReleaseStgMedium(ref medium); }
            }
        });
    }

    private static Task Drag(MainViewModel model, PageViewModel page, AnnotationTool tool, NormalizedPoint start, NormalizedPoint end)
    {
        model.CurrentTool = tool;
        Assert.True(model.BeginPageGesture(page, start));
        model.UpdatePageGesture(end);
        return model.EndPageGesture(end);
    }

    private static void AssertImage(BitmapSource image, int width, int height, double dpi)
    {
        Assert.Equal(width, image.PixelWidth);
        Assert.Equal(height, image.PixelHeight);
        Assert.Equal(dpi, image.DpiX);
        Assert.Equal(dpi, image.DpiY);
    }

    private static byte[] Pixel(BitmapSource image, int x, int y) => Pixels(image, new Int32Rect(x, y, 1, 1))[..3];

    private static byte[] Pixels(BitmapSource image, Int32Rect region)
    {
        var stride = region.Width * 4;
        var bytes = new byte[stride * region.Height];
        image.CopyPixels(region, bytes, stride, 0);
        return bytes;
    }

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GlobalLock(IntPtr handle);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool GlobalUnlock(IntPtr handle);

    [DllImport("ole32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void ReleaseStgMedium(ref STGMEDIUM medium);
}
