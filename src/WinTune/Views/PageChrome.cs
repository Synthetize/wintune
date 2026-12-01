using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WinTune.Views;

/// <summary>Helpers for pages shown inside another page (a tab of a section).</summary>
public static class PageChrome
{
    /// <summary>Hides the page's own title: the section around it already shows one.</summary>
    public static void HideTitle(Page page)
    {
        if (Find(page) is FrameworkElement title)
        {
            title.Visibility = Visibility.Collapsed;
        }
    }

    private static Wpf.Ui.Controls.TextBlock? Find(DependencyObject parent)
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is Wpf.Ui.Controls.TextBlock text && text.FontTypography == Wpf.Ui.Controls.FontTypography.Title)
            {
                return text;
            }

            if (Find(child) is Wpf.Ui.Controls.TextBlock found)
            {
                return found;
            }
        }

        return null;
    }
}
