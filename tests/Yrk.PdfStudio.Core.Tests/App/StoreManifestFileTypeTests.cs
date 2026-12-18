using System.Xml.Linq;

namespace Yrk.PdfStudio.Core.Tests;

public class StoreManifestFileTypeTests
{
    [Theory]
    [InlineData("AppxManifest.store.xml")]
    [InlineData("AppxManifest.xml")]
    public void Manifest_has_all_four_file_type_associations_with_icons(string manifestName)
    {
        var root = FindRoot();
        var manifest = XDocument.Load(Path.Combine(root, "build", "msix", manifestName));
        XNamespace foundation = "http://schemas.microsoft.com/appx/manifest/foundation/windows10";
        XNamespace uap = "http://schemas.microsoft.com/appx/manifest/uap/windows10";
        Assert.Equal(uap, manifest.Root!.GetNamespaceOfPrefix("uap"));

        var application = Assert.Single(manifest.Root.Elements(foundation + "Applications")
            .Elements(foundation + "Application"));
        var extensions = Assert.Single(application.Elements(foundation + "Extensions"));
        var associations = extensions.Elements(uap + "Extension")
            .Where(extension => (string?)extension.Attribute("Category") == "windows.fileTypeAssociation")
            .ToArray();
        var expected = new (string Name, string DisplayName)[]
        {
            ("pdf", "PDF document"),
            ("ai", "Adobe Illustrator file"),
            ("dwg", "AutoCAD drawing"),
            ("dxf", "DXF drawing"),
        };
        Assert.Equal(expected.Length, associations.Length);

        foreach (var (name, displayName) in expected)
        {
            var association = Assert.Single(associations.SelectMany(extension =>
                extension.Elements(uap + "FileTypeAssociation")),
                element => (string?)element.Attribute("Name") == name);
            var supportedTypes = Assert.Single(association.Elements(uap + "SupportedFileTypes"));
            Assert.Equal("." + name, Assert.Single(supportedTypes.Elements(uap + "FileType")).Value);
            Assert.Equal(displayName, Assert.Single(association.Elements(uap + "DisplayName")).Value);

            var logo = Assert.Single(association.Elements(uap + "Logo")).Value;
            Assert.Equal($@"Assets\file-{name}.png", logo);
            var iconPath = Path.Combine(root, "build", "msix", "FileTypeLogos", Path.GetFileName(logo.Replace('\\', Path.DirectorySeparatorChar)));
            Assert.True(File.Exists(iconPath), $"The manifest icon is missing: {iconPath}");
        }
    }

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "YrkPdfStudio.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
