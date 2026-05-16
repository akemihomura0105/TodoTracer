using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using TodoTracer.Core.Statistics;
using Windows.Foundation;
using Windows.UI;

namespace TodoTracer.App.Views;

internal static class StatisticsPieChartHelper
{
    /// <summary>与 <see cref="Themes.ToDoTheme"/> 紫/靛色系协调的扇区色板。</summary>
    internal static readonly Color[] SlicePalette =
    [
        Color.FromArgb(255, 79, 70, 229),
        Color.FromArgb(255, 139, 92, 246),
        Color.FromArgb(255, 129, 140, 248),
        Color.FromArgb(255, 167, 139, 250),
        Color.FromArgb(255, 196, 181, 253),
        Color.FromArgb(255, 99, 102, 241),
        Color.FromArgb(255, 147, 51, 234),
        Color.FromArgb(255, 109, 40, 217),
        Color.FromArgb(255, 165, 180, 252),
        Color.FromArgb(255, 216, 180, 254),
    ];

    public static void Render(Canvas canvas, IReadOnlyList<StatisticsPieAggregation.PieSlice> slices)
    {
        canvas.Children.Clear();
        if (slices.Count == 0)
            return;

        var w = canvas.ActualWidth;
        var h = canvas.ActualHeight;
        if (w <= 0 || h <= 0)
            return;

        var cx = w / 2;
        var cy = h / 2;
        var r = Math.Min(w, h) * 0.42;

        if (slices.Count == 1)
        {
            var brush = new SolidColorBrush(SlicePalette[0]);
            var e = new Ellipse { Width = r * 2, Height = r * 2, Fill = brush };
            Canvas.SetLeft(e, cx - r);
            Canvas.SetTop(e, cy - r);
            canvas.Children.Add(e);
            return;
        }

        double cumulative = 0;
        for (var i = 0; i < slices.Count; i++)
        {
            var slice = slices[i];
            var start = cumulative * Math.PI * 2;
            var sweep = slice.ShareOfTotal * Math.PI * 2;
            cumulative += slice.ShareOfTotal;

            if (sweep <= 1e-9)
                continue;

            var brush = new SolidColorBrush(SlicePalette[i % SlicePalette.Length]);

            if (sweep >= Math.PI * 2 - 1e-6)
            {
                var e = new Ellipse { Width = r * 2, Height = r * 2, Fill = brush };
                Canvas.SetLeft(e, cx - r);
                Canvas.SetTop(e, cy - r);
                canvas.Children.Add(e);
                continue;
            }

            var path = new Microsoft.UI.Xaml.Shapes.Path
            {
                Fill = brush,
                Data = BuildSliceGeometry(cx, cy, r, start, sweep),
            };
            canvas.Children.Add(path);
        }
    }

    private static PathGeometry BuildSliceGeometry(double cx, double cy, double r, double startRad, double sweepRad)
    {
        double PtX(double a) => cx + r * Math.Sin(a);
        double PtY(double a) => cy - r * Math.Cos(a);

        var a0 = startRad;
        var a1 = startRad + sweepRad;

        var pStart = new Point(PtX(a0), PtY(a0));
        var pEnd = new Point(PtX(a1), PtY(a1));

        var figure = new PathFigure { StartPoint = new Point(cx, cy), IsClosed = true };
        figure.Segments.Add(new LineSegment { Point = pStart });
        figure.Segments.Add(new ArcSegment
        {
            Point = pEnd,
            Size = new Size(r, r),
            RotationAngle = 0,
            IsLargeArc = sweepRad > Math.PI,
            SweepDirection = SweepDirection.Clockwise,
        });

        var geo = new PathGeometry();
        geo.Figures.Add(figure);
        return geo;
    }
}
