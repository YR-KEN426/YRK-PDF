using System.Collections.ObjectModel;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Yrk.PdfStudio.App.Localization;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.App.Views;
using Yrk.PdfStudio.Core.Pdf.ETax;
using Yrk.PdfStudio.Core.Pdf.Text;
using Yrk.PdfStudio.Testing;

namespace Yrk.PdfStudio.Core.Tests;

[Collection("WPF Application")]
public sealed class ETaxPresentationTests
{
    [Fact]
    public void Status_starts_expanded_in_each_dialog_even_if_the_previous_one_was_collapsed()
    {
        Sta.Run(() =>
        {
            using var app = new WpfTestApp("en");
            var settings = new ETaxSettings();
            var first = new ETaxInvoiceDialog(settings);
            var status = Assert.IsType<Expander>(first.FindName("ETaxStatus"));
            Assert.True(status.IsExpanded);
            var contents = Assert.IsType<StackPanel>(status.Content);
            Assert.Equal(5, contents.Children.OfType<TextBlock>().Count(text => text.Text.StartsWith('•')));
            status.IsExpanded = false;
            Assert.False(status.IsExpanded);
            first.Close();

            var reopened = new ETaxInvoiceDialog(settings);
            Assert.True(Assert.IsType<Expander>(reopened.FindName("ETaxStatus")).IsExpanded);
            reopened.Close();
            return true;
        });
    }

    [Theory]
    [InlineData("th", "ระบบจะประทับเวลาให้", "YRK PDF ไม่ใช่ผู้ให้บริการ e-Tax Invoice และไม่ได้รับการรับรองจากกรมสรรพากร โปรดตรวจไฟล์ก่อนส่ง คุณเป็นผู้รับผิดชอบการส่งเอง")]
    [InlineData("en", "The service stamps the time on it.", "YRK PDF is not an e-Tax Invoice service provider and is not certified by the Revenue Department. Check the file before you submit it; you are responsible for submitting it yourself.")]
    public void Result_appends_the_localized_warning_after_one_blank_line(string language, string originalEnding, string warning)
    {
        Sta.Run(() =>
        {
            using var app = new WpfTestApp(language);
            var message = MainViewModel.ETaxResultMessage("invoice.pdf");
            Assert.Contains("invoice.pdf", message);
            Assert.EndsWith(originalEnding + "\n\n" + warning, message);
            if (language == "th")
            {
                Assert.True(Loc.TryTranslate("YRK PDF is not an e-Tax Invoice service provider and is not certified by the Revenue Department. Check the file before you submit it; you are responsible for submitting it yourself.", out var translated));
                Assert.Equal(warning, translated);
            }

            return true;
        });
    }

    [Theory]
    [InlineData("th")]
    [InlineData("en")]
    public void Displayed_totals_preserve_all_document_discount_and_vat_values(string language)
    {
        Sta.Run(() =>
        {
            using var app = new WpfTestApp(language);
            var dialog = new ETaxInvoiceDialog(new ETaxSettings());
            T Field<T>(string name) => (T)dialog.FindName(name);
            void Text(string name, string value) => Field<TextBox>(name).Text = value;
            var items = (ObservableCollection<ETaxInvoiceDialog.ItemRow>)Field<DataGrid>("ItemsGrid").ItemsSource;
            Assert.Empty(Field<TextBlock>("TotalText").Text);
            Assert.Empty(Field<TextBlock>("GrandTotalText").Text);
            Text("OriginalValueInput", "5000");
            for (var type = 0; type < 6; type++)
            foreach (var discount in new[] { "", "50", "10%" })
            foreach (var vat in new[] { ("7", false), ("7", true), ("0", false) })
            {
                Field<ComboBox>("TypeInput").SelectedIndex = type;
                items.Clear();
                items.Add(new() { Description = "Sample", Quantity = "2", UnitPrice = "1234.56", Discount = discount });
                items.Add(new() { Description = "Sample B", UnitPrice = "200" });
                Field<CheckBox>("IncludesVatInput").IsChecked = vat.Item2;
                Text("VatInput", vat.Item1);
                Text("BillDiscountInput", discount);
                typeof(ETaxInvoiceDialog).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(dialog, null);
                var invoice = (TaxInvoice)typeof(ETaxInvoiceDialog).GetMethod("Build", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(dialog, null)!;
                static string Money(decimal value) => value.ToString("#,##0.00", CultureInfo.InvariantCulture);
                // Compare to the pre-change combined display, including every subtotal and baht text.
                var legacy = invoice.IsDebitCreditNote
                    ? Loc.F("Original {0} · Correct {1} · Difference {2} · VAT {3}", Money(invoice.OriginalValue), Money(invoice.CorrectValue), Money(invoice.Difference), Money(invoice.Vat))
                    : discount.Length > 0
                        ? Loc.F("Before discount {0} · Discount {1} · Before VAT {2} · VAT {3}", Money(invoice.Lines.Sum(l => l.Gross)), Money(invoice.Lines.Sum(l => l.DiscountAmount) + invoice.DiscountAmount), Money(invoice.TaxBasis), Money(invoice.Vat))
                        : Loc.F("Before VAT {0} · VAT {1}", Money(invoice.TaxBasis), Money(invoice.Vat));
                var subtotal = Field<TextBlock>("TotalText").Text;
                Assert.Equal(legacy, subtotal);
                Assert.Equal(Loc.F("Total {0}", Money(invoice.GrandTotal)) + $"  ({AmountInWords.Thai(invoice.GrandTotal)})", Field<TextBlock>("GrandTotalText").Text);
            }
            items.Clear();
            Assert.Empty(Field<TextBlock>("TotalText").Text);
            Assert.Empty(Field<TextBlock>("GrandTotalText").Text);
            Assert.Empty(app.Errors);
            return true;
        });
    }

    [Theory]
    [InlineData(1.0, "th")]
    [InlineData(1.25, "th")]
    [InlineData(1.5, "th")]
    [InlineData(1.5, "en")]
    public void Document_fields_and_fixed_footer_fit_scaled_1366_by_768_work_area(double scale, string language)
    {
        Sta.Run(() =>
        {
            using var app = new WpfTestApp(language);
            var dialog = new ETaxInvoiceDialog(new ETaxSettings())
            {
                Width = Math.Min(820, 1366 / scale - 40), Height = 768 / scale - 40,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000,
            };
            try
            {
                dialog.Show();
                WpfTestApp.Layout(dialog);
                WpfTestApp.Pump();
                var scroll = (ScrollViewer)dialog.FindName("FormScrollViewer");
                var status = (Expander)dialog.FindName("ETaxStatus");
                Assert.True(status.IsExpanded);
                var warning = status.TransformToAncestor(scroll).TransformBounds(new Rect(status.RenderSize));
                Assert.True(warning.Top >= 0 && warning.Bottom <= scroll.ViewportHeight,
                    $"Status: {warning}; viewport {scroll.ViewportHeight}");

                var total = (TextBlock)dialog.FindName("GrandTotalText");
                var before = total.TransformToAncestor(dialog).Transform(new Point());
                var documentType = (FrameworkElement)dialog.FindName("TypeInput");
                scroll.ScrollToVerticalOffset(documentType.TransformToAncestor(scroll).Transform(new Point()).Y);
                WpfTestApp.Layout(dialog);
                foreach (var name in new[] { "TypeInput", "NumberInput", "DateInput" })
                {
                    var field = (FrameworkElement)dialog.FindName(name);
                    var bounds = field.TransformToAncestor(scroll).TransformBounds(new Rect(field.RenderSize));
                    Assert.True(bounds.Top >= 0 && bounds.Bottom <= scroll.ViewportHeight, $"{name}: {bounds}; viewport {scroll.ViewportHeight}");
                    Assert.True(bounds.Left >= 0 && bounds.Right <= scroll.ViewportWidth);
                    Assert.True(field.ActualHeight >= 26);
                }
                scroll.ScrollToBottom();
                WpfTestApp.Layout(dialog);
                Assert.True(scroll.VerticalOffset > 0);
                Assert.Equal(before, total.TransformToAncestor(dialog).Transform(new Point()));
                Assert.Equal(22, total.FontSize);
                Assert.Equal(FontWeights.Bold, total.FontWeight);
                Assert.Empty(app.Errors);
            }
            finally { dialog.Close(); }
            return true;
        });
    }

    [Theory]
    [InlineData("th", "รายการที่ยังไม่ได้ตั้งชื่อ", "แถวสำหรับเพิ่มรายการใหม่")]
    [InlineData("en", "Item without a description", "New item")]
    public void Item_rows_and_cells_have_readable_screen_reader_names(string language, string unnamed, string placeholder)
    {
        // B-051: rows were announced as the ItemRow class name or {NewItemPlaceholder}, cells as "Item: …, Column Display Index: n".
        Sta.Run(() =>
        {
            using var app = new WpfTestApp(language);
            var dialog = new ETaxInvoiceDialog(new ETaxSettings())
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000,
            };
            try
            {
                var grid = (DataGrid)dialog.FindName("ItemsGrid");
                var items = (ObservableCollection<ETaxInvoiceDialog.ItemRow>)grid.ItemsSource;
                items.Add(new() { Description = "Sample" });
                items.Add(new());
                dialog.Show();
                WpfTestApp.Layout(dialog);
                WpfTestApp.Pump();

                string RowName(int index) => System.Windows.Automation.AutomationProperties.GetName(
                    (DataGridRow)grid.ItemContainerGenerator.ContainerFromIndex(index));
                Assert.Equal(3, grid.Items.Count);
                Assert.Equal("Sample", RowName(0));
                Assert.Equal(unnamed, RowName(1));
                Assert.Equal(placeholder, RowName(2));

                items[1].Description = "Sample B";
                Assert.Equal("Sample B", RowName(1));

                var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(grid);
                var rowPeer = peer.GetChildren().First(p => p.GetName() == "Sample");
                var cellNames = rowPeer.GetChildren().Select(c => c.GetName()).Where(n => n.Length > 0).ToList();
                Assert.Contains(grid.Columns[0].Header, cellNames);
                Assert.DoesNotContain(cellNames, n => n.Contains("Column Display Index", StringComparison.Ordinal));
                Assert.Empty(app.Errors);
            }
            finally { dialog.Close(); }
            return true;
        });
    }
}
