namespace Yrk.PdfStudio.Core.Tests;

public sealed class PdfSharpOutputTests
{
    [Theory]
    [InlineData("PdfSharp.WPFonts.dll")]
    [InlineData("PdfSharp.Quality.dll")]
    [InlineData("PdfSharp.Snippets.dll")]
    public void Unused_PdfSharp_assembly_is_not_in_the_output(string assemblyName)
    {
        Assert.Empty(Directory.EnumerateFiles(AppContext.BaseDirectory, assemblyName, SearchOption.AllDirectories));
    }
}
