using Avalonia;
using Avalonia.Controls;

namespace WrestlingSim.App.Views;

/// <summary>Lays children out in two equal columns that never grow wider than the space they are given.</summary>
public sealed class TwoColumns : Panel
{
    const double Gap = 16;

    static double Column(double width) => Math.Max(0, (width - Gap) / 2);

    protected override Size MeasureOverride(Size available)
    {
        double width = double.IsInfinity(available.Width) ? 400 : available.Width, height = 0;
        for (int i = 0; i < Children.Count; i += 2)
        {
            double row = 0;
            foreach (var c in Children.Skip(i).Take(2)) { c.Measure(new Size(Column(width), double.PositiveInfinity)); row = Math.Max(row, c.DesiredSize.Height); }
            height += row;
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double column = Column(final.Width), y = 0;
        for (int i = 0; i < Children.Count; i += 2)
        {
            var row = Children.Skip(i).Take(2).ToList();
            double height = row.Max(c => c.DesiredSize.Height);
            for (int k = 0; k < row.Count; k++) row[k].Arrange(new Rect(k * (column + Gap), y, column, height));
            y += height;
        }
        return final;
    }
}
