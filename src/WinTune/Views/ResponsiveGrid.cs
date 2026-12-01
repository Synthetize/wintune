using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls.Primitives;

namespace WinTune.Views;

/// <summary>
/// Grid of equal tiles that fills the whole width: as many columns as fit (at least <see cref="MinItemWidth"/> each),
/// at most <see cref="MaxColumns"/>, and never more than the tiles, so two tiles share the row half and half.
/// </summary>
public sealed class ResponsiveGrid : UniformGrid
{
    public double MinItemWidth { get; set; } = 240;

    public int MaxColumns { get; set; } = 3;

    protected override Size MeasureOverride(Size constraint)
    {
        if (!double.IsInfinity(constraint.Width) && constraint.Width > 0)
        {
            int visible = InternalChildren.Cast<UIElement>().Count(c => c.Visibility != Visibility.Collapsed);
            int columns = Math.Clamp((int)(constraint.Width / MinItemWidth), 1, Math.Max(1, MaxColumns));
            columns = Math.Max(1, Math.Min(columns, visible));
            if (Columns != columns)
            {
                Columns = columns;
            }
        }

        return base.MeasureOverride(constraint);
    }
}
