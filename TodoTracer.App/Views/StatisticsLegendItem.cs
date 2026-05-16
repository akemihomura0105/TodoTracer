using Microsoft.UI.Xaml.Media;

namespace TodoTracer.App.Views;

/// <summary>统计饼图图例行（供 XAML Binding 使用）。</summary>
internal sealed class StatisticsLegendItem
{
    public required string Headline { get; init; }
    public required string DurationText { get; init; }
    public required Brush Swatch { get; init; }
}
