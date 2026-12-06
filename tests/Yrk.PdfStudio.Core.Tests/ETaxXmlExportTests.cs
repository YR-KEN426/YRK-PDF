using Yrk.PdfStudio.Core.Pdf.ETax;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class ETaxXmlExportTests
{
    [Theory]
    [InlineData(TaxDocumentType.TaxInvoice)]
    [InlineData(TaxDocumentType.InvoiceTaxInvoice)]
    [InlineData(TaxDocumentType.ReceiptTaxInvoice)]
    [InlineData(TaxDocumentType.DeliveryTaxInvoice)]
    [InlineData(TaxDocumentType.DebitNote)]
    [InlineData(TaxDocumentType.CreditNote)]
    public void Exports_examples_for_external_validation_when_requested(TaxDocumentType type)
    {
        var directory = Environment.GetEnvironmentVariable("YRK_ETAX_XML_OUT");
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        Directory.CreateDirectory(directory);
        var created = new DateTimeOffset(2026, 11, 7, 9, 0, 0, TimeSpan.FromHours(7));
        var seller = new TaxParty("Sample Seller", TaxIdKind.TaxId, "0990000000011", "00000", "Example Road", "10310",
            BuildingNumber: "99/9", Province: "10", District: "1017", Subdistrict: "101701");
        (TaxIdKind Kind, string Id, string Branch, bool Discounted)[] buyers =
        [
            (TaxIdKind.TaxId, "0990000000029", "00001", true),
            (TaxIdKind.NationalId, "1990000000019", "", false),
            (TaxIdKind.Passport, "TEST1234", "", true),
            (TaxIdKind.None, "", "", false),
        ];
        var reason = type switch
        {
            TaxDocumentType.DebitNote => new TaxInvoiceReason("DBNG02"),
            TaxDocumentType.CreditNote => new TaxInvoiceReason("CDNG04"),
            _ => null,
        };
        var reference = reason is null
            ? null
            : new TaxInvoiceReference("SAMPLE-ORIGINAL", created.Date.AddDays(-6), TaxDocumentType.TaxInvoice, 1000);

        foreach (var (kind, id, branch, discounted) in buyers)
        {
            var buyer = new TaxParty("Sample Buyer", kind, id, branch, "Example Street", "10330");
            var invoice = new TaxInvoice(type, $"SAMPLE-{(int)type}-{kind}", created.Date, seller, buyer,
                [new("Sample item A", 2, "EA", 100, discounted ? new(10, true) : null),
                 new("Sample item B", 1, "EA", 100)],
                Discount: discounted ? new(20) : null, Reference: reference, Reason: reason);

            Assert.Empty(invoice.Problems());
            var discountLabel = discounted ? "discounted" : "plain";
            var path = Path.Combine(directory, $"{invoice.TypeCode}-{kind}-{discountLabel}.xml");
            File.WriteAllBytes(path, invoice.ToXml(created));
        }
    }
}
