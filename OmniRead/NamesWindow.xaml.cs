using System.Windows;
using System.Windows.Controls;

using Muzzle.Theme.Controls;

using OmniRead.Localization;
using OmniRead.Services;

namespace OmniRead;

/// <summary>
/// The names that recur in what has been read so far. Choosing one shows where it first appeared and its
/// latest mentions; choosing a mention goes to it in the book.
/// </summary>
public partial class NamesWindow : MuzzleWindow {
    private const int RecentMentions = 8;

    private readonly List<FoundName> _names;

    public NamesWindow(List<FoundName> names) {
        InitializeComponent();
        _names = names;
        EmptyText.Visibility = (names.Count == 0) ? Visibility.Visible : Visibility.Collapsed;
        NameList.Visibility = (names.Count == 0) ? Visibility.Collapsed : Visibility.Visible;
        Refresh();
    }

    /// <summary>The mention the reader chose to go to, when the window closed that way.</summary>
    public SearchHit? Chosen { get; private set; }

    private sealed record MentionRow(string Heading, SearchHit Hit);

    private void Refresh() {
        string filter = SearchBox.Text.Trim();
        List<FoundName> shown = [.. _names.Where(name => (filter.Length == 0) || name.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase))];
        NameList.ItemsSource = shown;
        if (shown.Count > 0) {
            NameList.SelectedIndex = 0;
        }
        else {
            Details.Visibility = Visibility.Hidden;
        }
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) {
        // Raised once while the window is being built, before the list exists.
        if (_names is not null) {
            Refresh();
        }
    }

    private void OnNameChanged(object sender, SelectionChangedEventArgs e) {
        if (NameList.SelectedItem is not FoundName name) {
            return;
        }
        Details.Visibility = Visibility.Visible;
        NameHeading.Text = name.Name;
        NameCount.Text = name.CountText;
        List<MentionRow> rows = [new MentionRow(Heading("Names_First", name.Mentions[0]), name.Mentions[0])];
        // The latest mentions, newest first; the first appearance is already at the top.
        for (int i = name.Mentions.Count - 1; (i >= 1) && (rows.Count <= RecentMentions); i--) {
            rows.Add(new MentionRow(Heading("Names_Recent", name.Mentions[i]), name.Mentions[i]));
        }
        MentionList.ItemsSource = rows;
    }

    private static string Heading(string key, SearchHit hit) {
        return string.IsNullOrWhiteSpace(hit.Where) ? Localizer.Get(key) : $"{Localizer.Get(key)}  ·  {hit.Where}";
    }

    private void OnMentionChanged(object sender, SelectionChangedEventArgs e) {
        if (MentionList.SelectedItem is MentionRow row) {
            Chosen = row.Hit;
            DialogResult = true;
        }
    }
}