using Microsoft.Extensions.DependencyInjection;
using TodoTracer.Core.Dtos;
using TodoTracer.Core.Services;

namespace TodoTracer.App.Views;

public sealed partial class StatisticsPage : Page
{
    public StatisticsPage()
    {
        InitializeComponent();
        Period.SelectedIndex = 0;
        Picker.Date = DateTimeOffset.Now;
        Loaded += (_, _) => _ = LoadAsync();
    }

    private static IStatisticsService Stats => App.CurrentHost.GetRequiredService<IStatisticsService>();

    private async void OnPeriodChanged(object sender, SelectionChangedEventArgs e) => await LoadAsync();

    private async void OnRefresh(object sender, Microsoft.UI.Xaml.RoutedEventArgs e) => await LoadAsync();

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
            _ => await Stats.GetDayAsync(localDate, descending)
        };

        StatsList.ItemsSource = rows
            .Select(r => new RowVm(r.TodoId, r.Title, r.TotalDuration))
            .ToList();
    }

    private sealed record RowVm(Guid TodoId, string Title, TimeSpan Total)
    {
        public string DurationText => $"{(int)Total.TotalHours:00}:{Total.Minutes:00}:{Total.Seconds:00}";
    }
}
