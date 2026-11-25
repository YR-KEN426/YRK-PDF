using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using Yrk.PdfStudio.App.Services;

namespace Yrk.PdfStudio.App.Views;

/// <summary>Copy state for an inline catalogue error; advisory text has no report.</summary>
internal sealed class InlineProblemReport
{
    private readonly TextBlock _message;
    private readonly Button _copy;
    private readonly TextBlock _feedback;
    private ErrorInfo? _error;
    private Exception? _exception;
    internal Action<string> CopyText { get; set; } = Clipboard.SetText;

    internal InlineProblemReport(TextBlock message, Button copy, TextBlock feedback)
    {
        _message = message;
        _copy = copy;
        _feedback = feedback;
        copy.Click += OnCopyClick;
    }

    internal void Show(ErrorInfo error, Exception? exception = null, params object[] args)
    {
        Clear();
        _error = error;
        _exception = exception;
        _message.Text = (args.Length == 0 ? Loc.T(error.Message) : Loc.F(error.Message, args))
            + "\n" + Loc.T(error.NextStep) + " (" + error.Code + ")";
        _message.Visibility = Visibility.Visible;
        _copy.Visibility = Visibility.Visible;
    }

    internal void Clear()
    {
        _error = null;
        _exception = null;
        _copy.Visibility = Visibility.Collapsed;
        _feedback.Text = string.Empty;
        _feedback.Visibility = Visibility.Collapsed;
    }

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        if (_error is null) return;
        try
        {
            CopyText(ProblemReport.Build(AppUpdater.AssemblyVersion, _error, _exception, App.LogFolder, DateTime.Now));
            _feedback.Text = Loc.T("Copied");
        }
        catch (Exception)
        {
            _feedback.Text = Loc.T("Could not copy. Try again.");
        }
        AutomationProperties.SetName(_feedback, _feedback.Text);
        _feedback.Visibility = Visibility.Visible;
        UIElementAutomationPeer.FromElement(_feedback)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
