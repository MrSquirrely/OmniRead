using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;

using Muzzle.Theme.Controls;

using OmniRead.Localization;
using OmniRead.Services;

namespace OmniRead;

/// <summary>Reading time per day for the last thirty days, against the daily goal.</summary>
public partial class StatsWindow : MuzzleWindow {
    private const int Days = 30;
    private const double ChartHeight = 180;

    private readonly ReaderSettings _settings;

    public StatsWindow(ReaderSettings settings) {
        _settings = settings;
        InitializeComponent();
        DataContext = settings;
        Refresh();
        foreach (int year in settings.Stats.Years()) {
            YearBox.Items.Add(year);
        }
        YearBox.SelectedIndex = 0;
    }

    /// <summary>A book in the year's list: its title, when it was started and finished, and the time spent on it.</summary>
    private sealed record BookRow(string Title, string Detail, string Time);

    private void OnYearChanged(object sender, SelectionChangedEventArgs e) {
        RefreshYear();
    }

    /// <summary>Fills the year's tiles and its list of books.</summary>
    private void RefreshYear() {
        if (YearBox.SelectedItem is not int year) {
            return;
        }
        ReadingStats stats = _settings.Stats;
        double goal = _settings.DailyGoalMinutes * 60;
        YearHeading.Text = Localizer.Format("History_YearHeading", year);
        YearBooksTile.Value = _settings.Recent.Count(recent => recent.FinishedOn?.Year == year).ToString();
        YearTimeTile.Value = Duration(stats.SecondsIn(year));
        YearStreakTile.Value = Localizer.Format("History_Days", stats.LongestStreak(year, goal));
        YearStreakTile.Caption = (goal > 0) ? Localizer.Format("History_OfGoal", Duration(goal)) : "";

        // A book belongs to the year it was started, read or finished in. Time is counted per book, not per
        // year, so a book read across New Year shows its whole time in both.
        List<BookRow> rows = [.. _settings.Recent
            .Where(recent => ((recent.SecondsRead >= 60) || (recent.FinishedOn is not null))
                && ((recent.Started?.Year == year) || (recent.FinishedOn?.Year == year) || (recent.LastOpened.Year == year)))
            .OrderByDescending(static recent => recent.SecondsRead)
            .Select(static recent => new BookRow(
                string.IsNullOrWhiteSpace(recent.Title) ? System.IO.Path.GetFileNameWithoutExtension(recent.Path) : recent.Title,
                Describe(recent),
                Duration(recent.SecondsRead)))];
        BookList.ItemsSource = rows;
        BooksEmpty.Visibility = (rows.Count == 0) ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string Describe(RecentBook recent) {
        List<string> parts = [];
        if (recent.Started is DateTime started) {
            parts.Add(Localizer.Format("History_Started", started));
        }
        parts.Add((recent.FinishedOn is DateTime finished) ? Localizer.Format("History_Finished", finished) : recent.ProgressText);
        return string.Join("  ·  ", parts);
    }

    private void OnGoalChanged(object sender, RoutedPropertyChangedEventArgs<double> e) {
        // Raised once while the window is being built, before the chart exists.
        if (IsInitialized && (Bars is not null)) {
            Refresh();
            RefreshYear();
        }
    }

    private void Refresh() {
        ReadingStats stats = _settings.Stats;
        double goal = _settings.DailyGoalMinutes * 60;
        DateTime today = DateTime.Today;
        double[] seconds = [.. Enumerable.Range(0, Days).Select(index => stats.SecondsOn(today.AddDays(index - Days + 1)))];

        TodayTile.Value = Duration(stats.TodaySeconds);
        TodayTile.Caption = (goal > 0) ? Localizer.Format("History_OfGoal", Duration(goal)) : "";
        StreakTile.Value = (goal > 0) ? Localizer.Format("History_Days", stats.Streak(goal)) : "–";
        MonthTile.Value = Duration(seconds.Sum());
        TotalTile.Value = Duration(stats.SecondsRead);

        // The tallest bar fills the chart, and the goal line is always within it.
        double top = Math.Max(Math.Max(seconds.Max(), goal), 60) * 1.08;
        Bars.Children.Clear();
        Labels.Children.Clear();
        for (int i = 0; i < Days; i++) {
            DateTime day = today.AddDays(i - Days + 1);
            bool met = (goal > 0) && (seconds[i] >= goal);
            Rectangle bar = new() {
                Height = Math.Max((seconds[i] > 0) ? 2 : 0, ChartHeight * seconds[i] / top),
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(2, 0, 2, 0),
                RadiusX = 2,
                RadiusY = 2,
                Opacity = (met || (goal <= 0)) ? 1 : 0.45
            };
            bar.SetResourceReference(Shape.FillProperty, "AccentBrush");
            // The whole column answers to the pointer, so short days can be read too.
            Grid column = new() { Background = System.Windows.Media.Brushes.Transparent, ToolTip = $"{day:D}\n{Duration(seconds[i])}" };
            column.Children.Add(bar);
            Bars.Children.Add(column);

            // Every fifth day is dated. A canvas lets the date run wider than its narrow column.
            TextBlock label = new() { Text = ((i % 5) == 0) ? day.ToString("d MMM") : "", FontSize = 11 };
            label.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            Canvas cell = new() { Height = 16 };
            cell.Children.Add(label);
            Labels.Children.Add(cell);
        }
        GoalLine.Visibility = (goal > 0) ? Visibility.Visible : Visibility.Collapsed;
        GoalLine.Margin = new Thickness(0, 0, 0, ChartHeight * goal / top);
    }

    private static string Duration(double seconds) {
        int minutes = (int)Math.Round(seconds / 60);
        return (minutes < 60) ? Localizer.Format("Format_ShortMinutes", minutes) : Localizer.Format("Format_HoursMinutes", minutes / 60, minutes % 60);
    }
}