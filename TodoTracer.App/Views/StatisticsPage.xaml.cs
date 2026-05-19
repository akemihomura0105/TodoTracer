using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using TodoTracer.Core.Dtos;
using TodoTracer.Core.Services;
using TodoTracer.Core.Statistics;

namespace TodoTracer.App.Views;

public sealed partial class StatisticsPage : Page
{
    public StatisticsPage()
    {
        InitializeComponent();
        Period.SelectedIndex = 0;
        Picker.Date = DateTimeOffset.Now;
        Loaded += (_, _) => _ = LoadAsync();
        PieCanvas.SizeChanged += (_, _) => RefreshPieVisual();
        DescToggle.Checked += (_, _) => _ = LoadAsync();
        DescToggle.Unchecked += (_, _) => _ = LoadAsync();
    }

    private static IStatisticsService Stats => App.CurrentHost.GetRequiredService<IStatisticsService>();

    private IReadOnlyList<StatisticsPieAggregation.PieSlice> _pieSlices = [];

    private async void OnPeriodChanged(object sender, SelectionChangedEventArgs e) => await LoadAsync();

    private async void OnRefresh(object sender, Microsoft.UI.Xaml.RoutedEventArgs e) => await LoadAsync();

    private void OnStatsViewModeChanged(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        if (sender is not RadioButton { IsChecked: true })
            return;

        // RadioButton.Checked 可能在 InitializeComponent 解析过程中同步触发；
        // 此时位于其它行的 StatsList/PieRoot 可能尚未连接，提前访问会 NRE。
        if (StatsList is null || PieRoot is null)
            return;

        var pie = ReferenceEquals(sender, ViewPieRadio);
        StatsList.Visibility = pie ? Microsoft.UI.Xaml.Visibility.Collapsed : Microsoft.UI.Xaml.Visibility.Visible;
        PieRoot.Visibility = pie ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
        if (pie)
            RefreshPieVisual();
    }

    private async Task LoadAsync()
    {
        var period = Period.SelectedItem as ComboBoxItem;
        var tag = period?.Tag as string ?? "day";
        var localDate = DateOnly.FromDateTime(Picker.Date.LocalDateTime);
        var descending = DescToggle.IsChecked == true;

        IReadOnlyList<StatisticsRowDto> rows = tag switch
        {
            "week" => await Stats.GetWeekAsync(localDate, descending),
            "month" => await Stats.GetMonthAsync(localDate.Year, localDate.Month, descending),
            _ => await Stats.GetDayAsync(localDate, descending),
        };

        StatsList.ItemsSource = rows
            .Select(r => new RowVm(r.TodoId, r.Title, r.TotalDuration))
            .ToList();

        var totalTicks = rows.Sum(r => r.TotalDuration.Ticks);
        if (totalTicks < 0)
            totalTicks = 0;
        StatsTotalValue.Text = FormatDuration(TimeSpan.FromTicks(totalTicks));

        _pieSlices = StatisticsPieAggregation.BuildSlices(rows.ToList()).ToList();
        PieLegend.ItemsSource = BuildLegendItems(_pieSlices);
        UpdatePieChrome();
        RefreshPieVisual();
    }

    private void UpdatePieChrome()
    {
        var empty = _pieSlices.Count == 0;
        PieEmptyHint.Visibility = empty ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
        PieChartHost.Visibility = empty ? Microsoft.UI.Xaml.Visibility.Collapsed : Microsoft.UI.Xaml.Visibility.Visible;
        PieLegendScroll.Visibility = empty ? Microsoft.UI.Xaml.Visibility.Collapsed : Microsoft.UI.Xaml.Visibility.Visible;
    }

    private void RefreshPieVisual()
    {
        if (PieRoot is null || PieCanvas is null)
            return;
        if (PieRoot.Visibility != Microsoft.UI.Xaml.Visibility.Visible)
            return;
        StatisticsPieChartHelper.Render(PieCanvas, _pieSlices);
    }

    private static IReadOnlyList<StatisticsLegendItem> BuildLegendItems(
        IReadOnlyList<StatisticsPieAggregation.PieSlice> slices)
    {
        var list = new List<StatisticsLegendItem>(slices.Count);
        for (var i = 0; i < slices.Count; i++)
        {
            var s = slices[i];
            var pct = s.ShareOfTotal * 100;
            var pctText = pct >= 10 ? $"{pct:F0}%" : $"{pct:F1}%";
            var title = TruncateTitle(s.Title);
            var color = StatisticsPieChartHelper.SlicePalette[i % StatisticsPieChartHelper.SlicePalette.Length];
            list.Add(new StatisticsLegendItem
            {
                Headline = $"{title} · {pctText}",
                DurationText = FormatDuration(s.Duration),
                Swatch = new SolidColorBrush(color),
            });
        }

        return list;
    }

    private static string TruncateTitle(string title)
    {
        if (string.IsNullOrEmpty(title))
            return "";
        const int max = 22;
        return title.Length <= max ? title : string.Concat(title.AsSpan(0, max - 1), "…");
    }

    private static string FormatDuration(TimeSpan t) =>
        $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";

    private sealed record RowVm(Guid TodoId, string Title, TimeSpan Total)
    {
        public string DurationText => $"{(int)Total.TotalHours:00}:{Total.Minutes:00}:{Total.Seconds:00}";
    }
}
