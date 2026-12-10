using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Wpf.Ui.Controls;
using WinTune.Core;
using TextBlock = Wpf.Ui.Controls.TextBlock;

namespace WinTune.Views.Controls;

/// <summary>
/// "Use OpenMouse" settings card at the top of the Mouse tab. It is shown both on WinTune's mouse page and on the OpenMouse page,
/// which take turns in the same tab, and every copy follows the saved choice.
/// </summary>
public sealed class OpenMouseSwitch : CardControl
{
    private readonly ToggleSwitch _toggle = new();
    private bool _updating;

    public OpenMouseSwitch()
    {
        // A subclass does not get the implicit style of CardControl (looked up by the exact type): without it only the switch is drawn.
        SetResourceReference(StyleProperty, typeof(CardControl));
        Icon = new SymbolIcon(SymbolRegular.Cursor24);
        Margin = new Thickness(0, 0, 0, 16);

        var header = new StackPanel();
        header.Children.Add(new TextBlock { FontTypography = FontTypography.Body, Text = "Use OpenMouse" });
        var description = new TextBlock
        {
            FontTypography = FontTypography.Caption,
            Text = "Sets the mouse with OpenMouse (control.openmouse.app), which supports many brands. "
                + "While it is on, WinTune's mouse profiles, button actions and DPI changes are paused.",
            TextWrapping = TextWrapping.Wrap,
        };
        description.SetResourceReference(ForegroundProperty, "TextFillColorSecondaryBrush");
        header.Children.Add(description);
        Header = header;

        _toggle.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, "Use OpenMouse");
        Content = _toggle;

        Sync();
        _toggle.Checked += async (_, _) => await ChangeAsync(true);
        _toggle.Unchecked += async (_, _) => await ChangeAsync(false);
        Loaded += (_, _) =>
        {
            Sync();
            MouseProfileService.OpenMouseChanged += OnChanged;
        };
        Unloaded += (_, _) => MouseProfileService.OpenMouseChanged -= OnChanged;
    }

    private void OnChanged() => Dispatcher.BeginInvoke(() => Sync());

    private void Sync()
    {
        _updating = true;
        _toggle.IsChecked = AppSettings.Current.UseOpenMouse;
        _updating = false;
    }

    private async Task ChangeAsync(bool on)
    {
        if (_updating)
        {
            return;
        }

        _toggle.IsEnabled = false;
        try
        {
            await MouseProfileService.SetOpenMouseAsync(on);
        }
        finally
        {
            _toggle.IsEnabled = true;
        }
    }
}
