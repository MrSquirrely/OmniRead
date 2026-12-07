using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

using Microsoft.Win32;

using OmniRead.Formats;
using OmniRead.Localization;
using OmniRead.Models;
using OmniRead.Services;

using MessageBox = Muzzle.Theme.Controls.MessageBox;

namespace OmniRead;

/// <summary>Moving over from other readers: a Kindle's highlights and a Calibre library.</summary>
public partial class MainWindow {
    private void OnImportClick(object sender, RoutedEventArgs e) {
        ContextMenu menu = new() { PlacementTarget = (UIElement)sender, Placement = PlacementMode.Top };
        MenuItem kindle = new() { Header = Localizer.Get("Import_Kindle") };
        kindle.Click += async (_, _) => await ImportKindleAsync();
        menu.Items.Add(kindle);
        MenuItem calibre = new() { Header = Localizer.Get("Import_Calibre") };
        calibre.Click += async (_, _) => await ImportCalibreAsync();
        menu.Items.Add(calibre);
        menu.IsOpen = true;
    }

    /// <summary>Puts the highlights of a "My Clippings.txt" onto the books of the library they were made in.</summary>
    private async Task ImportKindleAsync() {
        OpenFileDialog dialog = new() {
            Title = Localizer.Get("Import_KindleTitle"),
            Filter = $"{Localizer.Get("Import_KindleFilter")}|*.txt",
            FileName = "My Clippings.txt"
        };
        if (dialog.ShowDialog(this) != true) {
            return;
        }
        List<Clipping> clippings;
        try {
            clippings = KindleClippings.Parse(await File.ReadAllTextAsync(dialog.FileName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            MessageBox.Show(this, Localizer.Format("Import_Failed", ex.Message), "OmniRead", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (clippings.Count == 0) {
            MessageBox.Show(this, Localizer.Get("Import_KindleNone"), "OmniRead", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        // The books to match against: everything on the shelves, and the open book.
        List<(string Path, string Title, string Author)> known = [.. _library
            .Select(static item => (item.Path, item.Title, item.Author))
            .DistinctBy(static item => item.Path, StringComparer.OrdinalIgnoreCase)];
        if ((_book is not null) && !known.Exists(item => SamePath(item.Path, _book.FilePath))) {
            known.Add((_book.FilePath, _shownTitle, _shownAuthor ?? ""));
        }

        int added = 0;
        int unplaced = 0;
        int unmatched = 0;
        int books = 0;
        Mouse.OverrideCursor = Cursors.Wait;
        try {
            foreach (IGrouping<(string Title, string Author), Clipping> group in clippings.GroupBy(static clipping => (clipping.Title, clipping.Author))) {
                (string path, _, _) = known.FirstOrDefault(item => KindleClippings.SameBook(group.Key.Title, group.Key.Author, item.Title, item.Author));
                if (path is null) {
                    unmatched += group.Count();
                    continue;
                }
                Book book;
                try {
                    // Places are counted in the text as it is set now, so the book is read the way it is shown.
                    book = ((_book is not null) && SamePath(_book.FilePath, path)) ? _book : await BookLoader.LoadAsync(path, _settings.BookFormatting);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException) {
                    unplaced += group.Count();
                    continue;
                }
                List<IReadOnlyList<string?>> text = [.. book.Chapters.Select(static chapter => (IReadOnlyList<string?>)[.. chapter.Blocks.Select(TextOf)])];
                List<Annotation> annotations = AnnotationStore.ForBook(book.FilePath);
                int before = added;
                foreach (Clipping clipping in group) {
                    if (KindleClippings.Locate(text, clipping.Text) is not PassagePlace place) {
                        unplaced++;
                        continue;
                    }
                    if (annotations.Exists(annotation => (annotation.Kind == AnnotationKind.Highlight)
                        && (annotation.ChapterIndex == place.ChapterIndex)
                        && (annotation.BlockIndex == place.BlockIndex)
                        && (annotation.Offset == place.Offset)
                        && (annotation.EndBlockIndex == place.EndBlockIndex)
                        && (annotation.EndOffset == place.EndOffset))) {
                        // Imported before.
                        continue;
                    }
                    annotations.Add(new Annotation {
                        Kind = AnnotationKind.Highlight,
                        ChapterIndex = place.ChapterIndex,
                        BlockIndex = place.BlockIndex,
                        Offset = place.Offset,
                        EndBlockIndex = place.EndBlockIndex,
                        EndOffset = place.EndOffset,
                        Text = Shorten(clipping.Text.ReplaceLineEndings(" ").Trim()),
                        Note = clipping.Note,
                        Created = clipping.Added ?? DateTime.Now
                    });
                    added++;
                }
                if (added > before) {
                    books++;
                }
            }
        }
        finally {
            Mouse.OverrideCursor = null;
        }
        AnnotationStore.Save();
        if (_book is not null) {
            RefreshAnnotations();
            ShowMarkedPassages();
        }
        MessageBox.Show(this, Localizer.Format("Import_KindleDone", added, books, unmatched, unplaced), "OmniRead", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>
    /// Puts the books of a Calibre library on a shelf of their own, with Calibre's titles, authors, series
    /// numbers and covers. Details the reader has already corrected by hand are kept.
    /// </summary>
    private async Task ImportCalibreAsync() {
        OpenFolderDialog dialog = new() { Title = Localizer.Get("Import_CalibreTitle") };
        if (dialog.ShowDialog(this) != true) {
            return;
        }
        string folder = dialog.FolderName;
        if (!CalibreLibrary.IsLibrary(folder)) {
            MessageBox.Show(this, Localizer.Get("Import_CalibreNotLibrary"), "OmniRead", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        Dictionary<string, BookOverride> existing = new(_settings.Overrides, StringComparer.OrdinalIgnoreCase);
        List<(CalibreBook Book, string? Cover)> read;
        Mouse.OverrideCursor = Cursors.Wait;
        try {
            read = await Task.Run(() => {
                List<(CalibreBook, string?)> all = [];
                foreach (CalibreBook book in CalibreLibrary.Read(folder)) {
                    // Calibre's cover is taken only where the reader has not chosen one.
                    bool wanted = (book.CoverFile is not null) && string.IsNullOrEmpty(existing.GetValueOrDefault(book.Path)?.Cover);
                    all.Add((book, wanted ? Library.SaveCustomCover(book.CoverFile!) : null));
                }
                return all;
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            MessageBox.Show(this, Localizer.Format("Import_Failed", ex.Message), "OmniRead", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        finally {
            Mouse.OverrideCursor = null;
        }
        if (read.Count == 0) {
            MessageBox.Show(this, Localizer.Get("Import_CalibreNone"), "OmniRead", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        // Calibre keeps each book in a folder of its own, which would make a shelf per book; one shelf holds them all instead.
        string name = Library.FolderName(folder);
        BookCollection? shelf = _settings.Collections.FirstOrDefault(collection => string.Equals(collection.Name, name, StringComparison.CurrentCultureIgnoreCase));
        if (shelf is null) {
            shelf = new BookCollection { Name = name };
            _settings.Collections.Add(shelf);
        }
        foreach ((CalibreBook book, string? cover) in read) {
            if (!shelf.Contains(book.Path)) {
                shelf.Paths.Add(book.Path);
            }
            if (!_settings.Overrides.TryGetValue(book.Path, out BookOverride? details)) {
                details = new BookOverride();
                _settings.Overrides[book.Path] = details;
            }
            details.Title = string.IsNullOrWhiteSpace(details.Title) ? book.Title : details.Title;
            details.Author = string.IsNullOrWhiteSpace(details.Author) ? book.Author : details.Author;
            details.SeriesNumber ??= book.SeriesNumber;
            details.Cover = string.IsNullOrEmpty(details.Cover) ? cover : details.Cover;
        }
        SettingsStore.Save(_settings);
        RefreshRecent();
        MessageBox.Show(this, Localizer.Format("Import_CalibreDone", read.Count, name), "OmniRead", MessageBoxButton.OK, MessageBoxImage.Information);
    }
}