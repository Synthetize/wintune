using Wpf.Ui.Controls;

namespace WinTune.ViewModels;

/// <summary>One choice of a box that picks a number (hours, days...).</summary>
public sealed record NumberChoice(string Label, int Value);

/// <summary>One choice of a box that picks a text code (theme, mode...).</summary>
public sealed record TextChoice(string Label, string Value);

/// <summary>Base of the page view models: the message bar at the top of the page.</summary>
public abstract class PageViewModel : ObservableObject
{
    private string _messageTitle = "";
    private string _message = "";
    private InfoBarSeverity _severity = InfoBarSeverity.Informational;
    private bool _messageOpen;

    public string MessageTitle { get => _messageTitle; private set { _messageTitle = value; Raise(); } }

    public string Message { get => _message; private set { _message = value; Raise(); } }

    public InfoBarSeverity Severity { get => _severity; private set { _severity = value; Raise(); } }

    public bool IsMessageOpen { get => _messageOpen; set { _messageOpen = value; Raise(); } }

    public void ShowMessage(string title, string message, InfoBarSeverity severity)
    {
        MessageTitle = title;
        Message = message;
        Severity = severity;
        IsMessageOpen = true;
    }

    public void HideMessage() => IsMessageOpen = false;

    /// <summary>Adds a line to the message already shown.</summary>
    public void AppendMessage(string line) => Message = (Message + "\n" + line).Trim();
}
