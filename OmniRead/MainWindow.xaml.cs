using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

using Muzzle.Theme.Controls;

using OmniRead.Formats;
using OmniRead.Localization;
using OmniRead.Models;
using OmniRead.Services;

using Microsoft.Win32;

using MessageBox = Muzzle.Theme.Controls.MessageBox;

namespace OmniRead;

public partial class MainWindow : MuzzleWindow {
    private const int BreakSeconds = 20;

    private readonly ReaderSettings _settings;
    private readonly DispatcherTimer _rebuildTimer = new() { Interval = TimeSpan.FromMilliseconds(90) };
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _breakTimer = new();
    private readonly DispatcherTimer _breakCountdown = new() { Interval = TimeSpan.FromSeconds(1) };

    private List<FontChoice> _fonts = [];
    private FontChoice? _font;
    private Book? _book;

    /// <summary>The open book's title and author as the reader sees them, with corrections from the library applied.</summary>
    /// <summary>The open book's entry in the reading history; time read is added to it.</summary>
    private RecentBook? _recent;
    private string _shownTitle = "";
    private string? _shownAuthor;
    private int _chapterIndex;
    private ViewMode _activeMode;
    private bool _suppressEvents;
    private bool _fullScreen;
    private int _breakSecondsLeft;

    public MainWindow(string[] args) {
        _settings = SettingsStore.Load();
        ThemeManager.Apply(_settings);
        InitializeComponent();
        DataContext = _settings;
        ((ShelfFoldConverter)FindResource("ShelfFolded")).Folded = _settings.CollapsedShelves;
        InitializePages();
        InitializeHighlightColors();
        InitializeTaskbar();
        Width =Math.Max(MinWidth, _settings.WindowWidth);
        Height = Math.Max(MinHeight, _settings.WindowHeight);
        if (_settings.WindowMaximized) {
            WindowState = WindowState.Maximized;
        }

        SettingsEditors.Voices = Narrator.Voices;
        SettingsGrid.ValueFormatter = SettingsEditors.FormatValue;
        LoadFonts();
        // Deferred until the window is loaded: before that there is no dispatcher context for an await to return to.
        // What another PC left in the shared folder is taken up before the shelves are shown.
        Loaded += (_, _) => SyncNow(false);
        Loaded += (_, _) => RefreshRecent();
        Loaded += async (_, _) => await InitializeReaderAsync();

        _settings.PropertyChanged += OnSettingChanged;
        ThemeManager.SystemThemeChanged += OnSystemThemeChanged;
        _rebuildTimer.Tick += (_, _) => {
            _rebuildTimer.Stop();
            Rebuild();
        };
        _saveTimer.Tick += (_, _) => {
            _saveTimer.Stop();
            SettingsStore.Save(_settings);
        };
        _breakTimer.Tick += (_, _) => ShowBreakReminder();
        _breakCountdown.Tick += (_, _) => OnBreakCountdown();
        RestartBreakTimer();

        SourceInitialized += (_, _) => ApplyTheme();
        string? startupFile = args.FirstOrDefault(static arg => !arg.StartsWith("--", StringComparison.Ordinal) && File.Exists(arg));
        if (startupFile is not null) {
            Loaded += async (_, _) => await OpenAsync(startupFile);
        }
    }

    private bool Paged => _activeMode == ViewMode.Paged;

    /// <summary>True while a comic is read as manga: the next page lies to the left.</summary>
    private bool RightToLeft => (_book is { Comic: true }) && _settings.MangaOrder;

    // ---------------------------------------------------------------- opening books

    private async Task OpenAsync(string path, bool keepProgress = false) {
        if (!File.Exists(path)) {
            _settings.Recent.RemoveAll(recent => SamePath(recent.Path, path));
            RefreshRecent();
            MessageBox.Show(this, Localizer.Format("Error_FileNotFound", path), "OmniRead", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        double overall = ((_book is not null) && keepProgress)
            ? (_chapterIndex + _fraction) / _book.Chapters.Count
            : -1;
        StopReading();
        SaveProgress();
        // The book being left is handed to the shared folder, and the one being opened gets its latest place from it.
        SyncNow(false);

        // The web view is a window of its own and would cover the message, so it steps aside while a book loads.
        Web.Visibility = Visibility.Collapsed;
        LoadingText.Visibility = Visibility.Visible;
        WelcomePanel.Visibility = Visibility.Collapsed;
        Book book;
        try {
            book = await BookLoader.LoadAsync(Path.GetFullPath(path), _settings.BookFormatting);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) {
            LoadingText.Visibility = Visibility.Collapsed;
            WelcomePanel.Visibility = (_book is null) ? Visibility.Visible : Visibility.Collapsed;
            Web.Visibility = (_book is null) ? Visibility.Collapsed : Visibility.Visible;
            MessageBox.Show(this, Localizer.Format("Error_OpenFailed", ex.Message), "OmniRead", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        LoadingText.Visibility = Visibility.Collapsed;

        ClearPagination();
        _book = book;
        _imageToken++;
        // A title or author corrected in the library is shown here too.
        BookOverride? custom = _settings.Overrides.GetValueOrDefault(book.FilePath);
        string shownTitle = string.IsNullOrWhiteSpace(custom?.Title) ? book.Title : custom.Title;
        string? shownAuthor = string.IsNullOrWhiteSpace(custom?.Author) ? book.Author : custom.Author;
        _shownTitle = shownTitle;
        _shownAuthor = shownAuthor;
        LoadAnnotations();
        MeasureBook();
        Title = string.IsNullOrEmpty(shownAuthor)
            ? Localizer.Format("Title_Book", shownTitle)
            : Localizer.Format("Title_BookAuthor", shownTitle, shownAuthor);
        TitleText.Text = string.IsNullOrEmpty(shownAuthor) ? shownTitle : $"{shownTitle}  ·  {shownAuthor}";
        _suppressEvents = true;
        TocList.ItemsSource = book.Toc;
        _suppressEvents = false;

        int chapter = 0;
        double fraction = 0;
        RecentBook? recent = _settings.Recent.FirstOrDefault(entry => SamePath(entry.Path, book.FilePath));
        DateTime lastOpened = ((overall < 0) && (recent is not null)) ? recent.LastOpened : default;
        if (overall >= 0) {
            double scaled = Math.Clamp(overall, 0, 0.9999) * book.Chapters.Count;
            chapter = (int)scaled;
            fraction = scaled - chapter;
        }
        else if (recent is not null) {
            chapter = Math.Clamp(recent.ChapterIndex, 0, book.Chapters.Count - 1);
            fraction = recent.Fraction;
        }
        if (recent is null) {
            recent = new RecentBook { Path = book.FilePath, Started = DateTime.Now };
            _settings.Recent.Add(recent);
        }
        _recent = recent;
        recent.Title = shownTitle;
        recent.LastOpened = DateTime.Now;
        // The whole history is kept, so no book loses its place; only the "recently read" shelf is cut short.
        _settings.Recent = [.. _settings.Recent.OrderByDescending(static entry => entry.LastOpened)];

        ShowChapter(chapter, fraction, null, true);
        StartPageText(book);
        OfferRecap(book, lastOpened, chapter, fraction);
        UpdateJumpList();
        ScheduleSave();
    }

    private void OpenWithDialog() {
        OpenFileDialog dialog = new() { Filter = BookLoader.DialogFilter, Title = Localizer.Get("Dialog_OpenTitle") };
        if (dialog.ShowDialog(this) == true) {
            _ = OpenAsync(dialog.FileName);
        }
    }

    private void RefreshRecent() {
        _ = LoadLibraryAsync();
    }

    private static bool SamePath(string a, string b) {
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    // ---------------------------------------------------------------- showing chapters

    private Size Viewport => new(ReaderHost.ActualWidth, ReaderHost.ActualHeight);

    private void Rebuild() {
        if (_book is null) {
            return;
        }
        // Until the page has reported where it is, the place it was asked to show still stands.
        if (_located) {
            ShowChapter(_chapterIndex, _fraction, _topBlock, false, _topOffset);
        }
        else {
            ShowChapter(_chapterIndex, _seekFraction, _seekBlock, false, _seekOffset);
        }
    }

    private void ScheduleRebuild() {
        _rebuildTimer.Stop();
        _rebuildTimer.Start();
    }

    private void ScheduleSave() {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void OnPositionChanged() {
        if (_book is null) {
            return;
        }
        TrackReading();
        UpdateStatus();
        SaveProgress();
        ScheduleSave();
    }

    private void UpdateStatus() {
        UpdateThumbButtons();
        if ((_book is null) || !_shown) {
            ChapterText.Text = "";
            PageText.Text = "";
            BookProgress.Value = 0;
            return;
        }
        double fraction = _fraction;
        double overall = (_book.Chapters.Count == 1)
            ? fraction
            : (_chapterIndex + (Paged ? PageShare() : fraction)) / _book.Chapters.Count;
        ChapterText.Text = _book.Chapters[_chapterIndex].Title;
        BookProgress.Value = overall;
        string percent = Localizer.Format("Format_Percent", overall);
        PageText.Text = DescribePosition(percent);
        UpdateCurrentPage();
    }

    /// <summary>Share of the chapter that has been read once the current page is finished.</summary>
    private double PageShare() {
        return (_located && (_pages > 0)) ? _share : _fraction;
    }

    private void SaveProgress() {
        if (_book is null) {
            return;
        }
        RecentBook? recent = _settings.Recent.FirstOrDefault(entry => SamePath(entry.Path, _book.FilePath));
        if (recent is null) {
            return;
        }
        if (_located && (_chapterIndex == (_book.Chapters.Count - 1)) && (Paged ? (_page >= (_pages - 1)) : (_fraction >= 0.98))) {
            // The last page has been reached; the library's "finished" filter goes by this.
            recent.Finished = true;
            recent.FinishedOn ??= DateTime.Now;
        }
        if ((recent.ChapterIndex != _chapterIndex) || (Math.Abs(recent.Fraction - _fraction) > 1e-9)) {
            recent.Changed = DateTime.Now;
        }
        recent.ChapterIndex = _chapterIndex;
        recent.Fraction = _fraction;
        recent.Progress = BookProgress.Value;
    }

    private void SelectTocEntry() {
        if (_book is null) {
            return;
        }
        TocEntry? entry = _book.Toc.FirstOrDefault(item => (item.ChapterIndex == _chapterIndex) && (item.BlockIndex == 0));
        _suppressEvents = true;
        TocList.SelectedItem = entry;
        if (entry is not null) {
            TocList.ScrollIntoView(entry);
        }
        _suppressEvents = false;
    }

    // ---------------------------------------------------------------- navigation

    private void NextPage() {
        if ((_book is not null) && _shown) {
            // The page knows whether there is another one; at the end of the chapter it asks for the next.
            PostToReader(new Dictionary<string, object?> { ["t"] = "go", ["where"] = "next" });
        }
    }

    private void PreviousPage() {
        if ((_book is not null) && _shown) {
            PostToReader(new Dictionary<string, object?> { ["t"] = "go", ["where"] = "previous" });
        }
    }

    private void NextChapter() {
        if ((_book is not null) && (_chapterIndex < (_book.Chapters.Count - 1))) {
            ShowChapter(_chapterIndex + 1, 0);
        }
    }

    private void PreviousChapter(bool toEnd) {
        if ((_book is not null) && (_chapterIndex > 0)) {
            ShowChapter(_chapterIndex - 1, toEnd ? 1 : 0);
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e) {
        base.OnPreviewKeyDown(e);
        if (HandleKey(e.Key, Keyboard.Modifiers)) {
            e.Handled = true;
        }
    }

    /// <summary>Acts on a shortcut or reading key, whether it was pressed in the window or inside the page.</summary>
    private bool HandleKey(Key pressed, ModifierKeys modifiers) {
        bool control = modifiers == ModifierKeys.Control;
        bool handled = true;
        switch (pressed) {
            case Key.O when control:
                OpenWithDialog();
                break;
            case Key.T when control:
                ShowSidePanel(TocPanel, !TocPanel.IsOpen);
                break;
            case Key.OemComma when control:
                ShowSettingsPanel(!SettingsPanel.IsOpen);
                break;
            case Key.E when control:
                _settings.EyeComfort = !_settings.EyeComfort;
                break;
            case Key.OemPlus or Key.Add when control:
                _settings.FontSize++;
                break;
            case Key.OemMinus or Key.Subtract when control:
                _settings.FontSize--;
                break;
            case Key.D when control:
                AddBookmark();
                break;
            case Key.H when control:
                HighlightSelection();
                break;
            case Key.B when control:
                ShowSidePanel(NotesPanel, !NotesPanel.IsOpen);
                break;
            case Key.R when control:
                ToggleReadAloud();
                break;
            case Key.L when control:
                ShowLibraryView();
                break;
            case Key.F when control && (_book is null):
                LibrarySearchBox.Focus();
                LibrarySearchBox.SelectAll();
                break;
            case Key.F when control:
                OpenSearch();
                break;
            case Key.M when control:
                _settings.FocusMode = !_settings.FocusMode;
                break;
            case Key.P when control && _reading:
                TogglePause();
                break;
            case Key.Up when control && _reading:
                SkipSentence(-1);
                break;
            case Key.Down when control && _reading:
                SkipSentence(1);
                break;
            case Key.G when control:
                FocusPageBox();
                break;
            case Key.K when control:
                _ = LookUpSelectionAsync();
                break;
            case Key.F11:
                ToggleFullScreen();
                break;
            case Key.Escape when _fullScreen:
                ToggleFullScreen();
                break;
            default:
                handled = false;
                break;
        }
        if (handled) {
            return true;
        }
        // Leave the keyboard alone while the reader is working in a side panel.
        if ((_book is null) || (modifiers is not (ModifierKeys.None or ModifierKeys.Control)) || PageBox.IsKeyboardFocusWithin
            || IsFocusWithin(SettingsPanel) || IsFocusWithin(TocPanel) || IsFocusWithin(NotesPanel) || IsFocusWithin(SearchPanel)) {
            return false;
        }
        handled = true;
        switch (pressed) {
            case Key.Right when control:
                NextChapter();
                break;
            case Key.Left when control:
                PreviousChapter(false);
                break;
            // Reading right to left, the arrow that points the way the pages run still turns to the next one.
            case Key.Left when RightToLeft:
            case Key.Right when !RightToLeft:
            case Key.PageDown or Key.Space:
                NextPage();
                break;
            case Key.Left or Key.Right or Key.PageUp or Key.Back:
                PreviousPage();
                break;
            case Key.Home when control:
                ShowChapter(0, 0);
                break;
            case Key.End when control:
                ShowChapter(_book.Chapters.Count - 1, 1);
                break;
            case Key.Home when _shown:
                PostToReader(new Dictionary<string, object?> { ["t"] = "go", ["where"] = "first" });
                break;
            case Key.End when _shown:
                PostToReader(new Dictionary<string, object?> { ["t"] = "go", ["where"] = "last" });
                break;
            default:
                handled = false;
                break;
        }
        return handled;
    }

    private static bool IsFocusWithin(DependencyObject panel) {
        DependencyObject? current = Keyboard.FocusedElement as DependencyObject;
        while (current is not null) {
            if (ReferenceEquals(current, panel)) {
                return true;
            }
            current = ((current is Visual) ? VisualTreeHelper.GetParent(current) : null) ?? LogicalTreeHelper.GetParent(current);
        }
        return false;
    }

    // ---------------------------------------------------------------- settings

    private void OnSettingChanged(object? sender, PropertyChangedEventArgs e) {
        switch (e.PropertyName) {
            case nameof(ReaderSettings.EyeProfile):
                // Picking a profile resets the two sliders to that profile's recommended values.
                EyeProfile profile = EyeProfile.Find(_settings.EyeProfile, _settings.CustomProfile);
                _suppressEvents = true;
                _settings.Warmth = profile.Warmth;
                _settings.Dim = profile.Dim;
                _suppressEvents = false;
                ApplyTheme();
                ScheduleRebuild();
                break;
            case nameof(ReaderSettings.EyeComfort) or nameof(ReaderSettings.Theme):
                ApplyTheme();
                ScheduleRebuild();
                break;
            case nameof(ReaderSettings.Warmth) or nameof(ReaderSettings.Dim):
                if (!_suppressEvents) {
                    ApplyTheme();
                }
                break;
            case nameof(ReaderSettings.BookFormatting):
                if (_book is { CanBookFormat: true }) {
                    _ = OpenAsync(_book.FilePath, true);
                }
                break;
            case nameof(ReaderSettings.BreakReminders) or nameof(ReaderSettings.BreakIntervalMinutes):
                RestartBreakTimer();
                break;
            case nameof(ReaderSettings.LibrarySort):
                ShowLibrary();
                break;
            case nameof(ReaderSettings.FontName) or nameof(ReaderSettings.FontOrigin):
                // Choosing a font sets both; the chapter is typeset again once, a moment later.
                SetFont(FontLibrary.Find(_fonts, _settings.FontName, _settings.FontOrigin));
                ScheduleRebuild();
                break;
            case nameof(ReaderSettings.Language) or nameof(ReaderSettings.SpeechVoice) or nameof(ReaderSettings.SpeechRate) or nameof(ReaderSettings.ShowRecap):
                break;
            case nameof(ReaderSettings.DailyGoalMinutes):
                UpdateStatus();
                break;
            default:
                ScheduleRebuild();
                break;
        }
        ScheduleSave();
    }

    private void ApplyTheme() {
        ThemeManager.Apply(_settings);
        ApplyReaderTheme();
    }

    private void OnSystemThemeChanged() {
        Dispatcher.BeginInvoke(ApplyTheme);
    }

    private void LoadFonts() {
        _fonts = FontLibrary.Load();
        SetFont(FontLibrary.Find(_fonts, _settings.FontName, _settings.FontOrigin));
        SettingsEditors.Fonts = _fonts;
        RefreshSettingsGrid();
    }

    /// <summary>Builds the settings grid again, for when the lists behind its drop-downs (fonts, voices) have changed.</summary>
    private void RefreshSettingsGrid() {
        SettingsGrid.SelectedObject = null;
        SettingsGrid.SelectedObject = _settings;
    }

    private void OnOpenFontsFolderClick(object sender, RoutedEventArgs e) {
        try {
            Directory.CreateDirectory(FontLibrary.UserFolder);
            Process.Start(new ProcessStartInfo(FontLibrary.UserFolder) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception) {
            MessageBox.Show(this, Localizer.Format("Error_FontsFolder", FontLibrary.UserFolder), "OmniRead");
        }
    }

    private void OnReloadFontsClick(object sender, RoutedEventArgs e) {
        LoadFonts();
        ScheduleRebuild();
    }

    /// <summary>Opens the builder for the reader's own eye-comfort profile, and puts the result to use.</summary>
    private void OnCustomProfileClick(object sender, RoutedEventArgs e) {
        FontFamily family = _font?.Family ?? FontFamily;
        EyeProfileWindow dialog = new(_settings.CustomProfile, family, _settings.FontSize, _settings.LineSpacing) { Owner = this };
        if ((dialog.ShowDialog() != true) || (dialog.Result is not CustomEyeProfile built)) {
            return;
        }
        _settings.CustomProfile = built;
        _settings.EyeProfile = EyeProfile.CustomId;
        _settings.Warmth = built.Warmth;
        _settings.Dim = built.Dim;
        _settings.EyeComfort = true;
        // The profile may have been in use already, in which case nothing above counted as a change.
        ApplyTheme();
        ScheduleRebuild();
        ScheduleSave();
        // The profile list shows the new swatch.
        RefreshSettingsGrid();
    }

    // ---------------------------------------------------------------- eye breaks

    private void RestartBreakTimer() {
        _breakTimer.Stop();
        if (_settings.BreakReminders) {
            _breakTimer.Interval = TimeSpan.FromMinutes(_settings.BreakIntervalMinutes);
            _breakTimer.Start();
        }
    }

    private void ShowBreakReminder() {
        if ((_book is null) || !IsActive || BreakBanner.IsOpen) {
            return;
        }
        _breakSecondsLeft = BreakSeconds;
        BreakBanner.Progress = 0;
        BreakBanner.Message = Localizer.Format("Break_Start", BreakSeconds);
        BreakBanner.IsOpen = true;
        _breakCountdown.Start();
    }

    private void OnBreakCountdown() {
        _breakSecondsLeft--;
        BreakBanner.Progress = (BreakSeconds - _breakSecondsLeft) / (double)BreakSeconds;
        if (_breakSecondsLeft <= 0) {
            HideBreakReminder();
        }
        else {
            BreakBanner.Message = Localizer.Format("Break_Remaining", _breakSecondsLeft);
        }
    }

    private void HideBreakReminder() {
        _breakCountdown.Stop();
        BreakBanner.IsOpen = false;
    }

    private void OnBreakDismissClick(object sender, RoutedEventArgs e) {
        HideBreakReminder();
    }

    // ---------------------------------------------------------------- window chrome

    private void ShowSettingsPanel(bool show) {
        SettingsPanel.IsOpen = show;
        SettingsToggle.IsChecked = show;
    }

    /// <summary>A drawer closed by its own button or by Escape lets go of its toolbar button too.</summary>
    private void OnDrawerClosed(object? sender, EventArgs e) {
        if (sender is not Drawer { IsOpen: false } drawer) {
            return;
        }
        ToggleButton toggle = ReferenceEquals(drawer, SettingsPanel) ? SettingsToggle
            : ReferenceEquals(drawer, TocPanel) ? TocToggle
            : ReferenceEquals(drawer, NotesPanel) ? NotesToggle
            : SearchToggle;
        toggle.IsChecked = false;
    }

    private void OnPanelToggle(object sender, RoutedEventArgs e) {
        ToggleButton toggle = (ToggleButton)sender;
        if (ReferenceEquals(toggle, SettingsToggle)) {
            ShowSettingsPanel(toggle.IsChecked == true);
            return;
        }
        Drawer panel = ReferenceEquals(toggle, TocToggle) ? TocPanel : ReferenceEquals(toggle, NotesToggle) ? NotesPanel : SearchPanel;
        ShowSidePanel(panel, toggle.IsChecked == true);
        if (ReferenceEquals(panel, SearchPanel) && (toggle.IsChecked == true)) {
            SearchBox.Focus();
        }
    }

    private void ToggleFullScreen() {
        _fullScreen = !_fullScreen;
        // The window covers the screen and hides its title bar, and puts both back afterwards.
        IsFullScreen = _fullScreen;
        Visibility chrome = _fullScreen ? Visibility.Collapsed : Visibility.Visible;
        Toolbar.Visibility = chrome;
        StatusBar.Visibility = chrome;
    }

    private void OnFullScreenClick(object sender, RoutedEventArgs e) {
        ToggleFullScreen();
    }

    private void OnOpenClick(object sender, RoutedEventArgs e) {
        OpenWithDialog();
    }

    private void OnPreviousPageClick(object sender, RoutedEventArgs e) {
        PreviousPage();
    }

    private void OnNextPageClick(object sender, RoutedEventArgs e) {
        NextPage();
    }

    private void OnPreviousChapterClick(object sender, RoutedEventArgs e) {
        PreviousChapter(false);
    }

    private void OnNextChapterClick(object sender, RoutedEventArgs e) {
        NextChapter();
    }

    private void OnTocSelectionChanged(object sender, SelectionChangedEventArgs e) {
        if (_suppressEvents || (TocList.SelectedItem is not TocEntry entry)) {
            return;
        }
        ShowChapter(entry.ChapterIndex, 0, entry.BlockIndex, true);
    }

    private void OnDragOver(object sender, DragEventArgs e) {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e) {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) {
            _ = OpenAsync(files[0]);
        }
    }

    protected override void OnClosing(CancelEventArgs e) {
        base.OnClosing(e);
        StopReading();
        _narrator.Dispose();
        Piper.Shutdown();
        SaveProgress();
        if (!_fullScreen) {
            _settings.WindowMaximized = WindowState == WindowState.Maximized;
            if (WindowState == WindowState.Normal) {
                _settings.WindowWidth = ActualWidth;
                _settings.WindowHeight = ActualHeight;
            }
        }
        ThemeManager.SystemThemeChanged -= OnSystemThemeChanged;
        SettingsStore.Save(_settings);
        SyncNow(false);
    }
}