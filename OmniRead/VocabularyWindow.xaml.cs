using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;

using Microsoft.Win32;

using Muzzle.Theme.Controls;

using OmniRead.Localization;
using OmniRead.Services;

using MessageBox = Muzzle.Theme.Controls.MessageBox;

namespace OmniRead;

/// <summary>The words the reader has looked up, to browse, prune and export as flash cards or a spreadsheet.</summary>
public partial class VocabularyWindow : MuzzleWindow {
    public VocabularyWindow() {
        InitializeComponent();
        Refresh();
    }

    private void Refresh() {
        string filter = SearchBox.Text.Trim();
        List<VocabularyEntry> shown = [.. VocabularyStore.Entries.Where(entry => (filter.Length == 0)
            || entry.Word.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
            || entry.Book.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
            || entry.Sentence.Contains(filter, StringComparison.CurrentCultureIgnoreCase))];
        WordList.ItemsSource = shown;
        bool none = VocabularyStore.Entries.Count == 0;
        EmptyText.Visibility = none ? Visibility.Visible : Visibility.Collapsed;
        WordList.Visibility = none ? Visibility.Collapsed : Visibility.Visible;
        ExportButton.IsEnabled = shown.Count > 0;
        CountText.Text = Localizer.Format("Vocabulary_Count", shown.Count);
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) {
        // Raised once while the window is being built, before the list exists.
        if (WordList is not null) {
            Refresh();
        }
    }

    private void OnRemoveClick(object sender, RoutedEventArgs e) {
        if (((FrameworkElement)sender).DataContext is VocabularyEntry entry) {
            VocabularyStore.Remove(entry);
            Refresh();
        }
    }

    /// <summary>Saves the words shown: as a text file Anki imports, or as comma-separated values for a spreadsheet.</summary>
    private void OnExportClick(object sender, RoutedEventArgs e) {
        if (WordList.ItemsSource is not List<VocabularyEntry> { Count: > 0 } shown) {
            return;
        }
        SaveFileDialog dialog = new() {
            Title = Localizer.Get("Vocabulary_ExportDialog"),
            Filter = $"{Localizer.Get("Vocabulary_Filter_Anki")}|*.txt|{Localizer.Get("Vocabulary_Filter_Csv")}|*.csv",
            FileName = Localizer.Get("Vocabulary_ExportFile"),
            AddExtension = true
        };
        if (dialog.ShowDialog(this) != true) {
            return;
        }
        bool csv = dialog.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase);
        string[] headings = [
            Localizer.Get("Vocabulary_Column_Word"), Localizer.Get("Vocabulary_Column_Definition"),
            Localizer.Get("Vocabulary_Column_Sentence"), Localizer.Get("Vocabulary_Column_Book"), Localizer.Get("Vocabulary_Column_Date")
        ];
        try {
            // A spreadsheet needs the byte order mark to read accented letters; Anki wants the file without one.
            File.WriteAllText(dialog.FileName, csv ? VocabularyStore.ToCsv(shown, headings) : VocabularyStore.ToAnki(shown), new UTF8Encoding(csv));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) {
            MessageBox.Show(this, Localizer.Format("Notes_ExportFailed", ex.Message), "OmniRead", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}