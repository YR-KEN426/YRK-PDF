using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Yrk.PdfStudio.App.Localization;
using Yrk.PdfStudio.Testing;

namespace Yrk.PdfStudio.Core.Tests;

/// <summary>B-080: translating a window must not cut the link between a bound text and its source.</summary>
[Collection("WPF Application")]
public sealed class UiTranslatorBindingTests
{
    private sealed class Source : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        public string Key { get; private set; } = "Signed and all signatures are valid.";
        public string Text => Loc.T(Key);
        public void Show(string key) { Key = key; PropertyChanged?.Invoke(this, new(nameof(Text))); }
    }

    [Theory]
    [InlineData("en", "th")]
    [InlineData("th", "en")]
    public void Bound_text_follows_its_source_after_a_language_switch(string first, string second)
    {
        Sta.Run(() =>
        {
            using var app = new WpfTestApp(first);
            var source = new Source();
            var bound = new TextBlock();
            bound.SetBinding(TextBlock.TextProperty, new Binding(nameof(Source.Text)) { Source = source });
            var window = new Window { Content = bound, Width = 400, Height = 120, ShowInTaskbar = false, ShowActivated = false };
            window.Show();
            try
            {
                WpfTestApp.Layout(window);
                Loc.Language = second;
                UiTranslator.ShowNewLanguage([window]);
                WpfTestApp.Layout(window);
                Assert.Equal(Loc.T(source.Key), bound.Text);

                source.Show("Signed, but the signer's identity couldn't be verified.");
                WpfTestApp.Layout(window);
                Assert.Equal(Loc.T(source.Key), bound.Text);
                Assert.True(BindingOperations.IsDataBound(bound, TextBlock.TextProperty));

                Loc.Language = first;
                UiTranslator.ShowNewLanguage([window]);
                WpfTestApp.Layout(window);
                Assert.Equal(Loc.T(source.Key), bound.Text);
                source.Show("At least one signature is invalid.");
                WpfTestApp.Layout(window);
                Assert.Equal(Loc.T(source.Key), bound.Text);
            }
            finally { window.Close(); }
            return true;
        });
    }
}
