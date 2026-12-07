using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

using Windows.Media;
using Windows.Storage;
using Windows.Storage.Streams;

using OmniRead.Localization;
using OmniRead.Models;
using OmniRead.Services;

using MessageBox = Muzzle.Theme.Controls.MessageBox;

namespace OmniRead;

/// <summary>Reading the book aloud, one sentence at a time, with the spoken sentence tinted on the page.</summary>
public partial class MainWindow {
    private readonly Narrator _narrator = new();
    private bool _reading;
    private bool _narratorTurningChapter;
    private int _readToken;
    private int _readBlock;
    private int _readOffset;

    /// <summary>Where the sentence being spoken starts; "previous sentence" is worked out from here.</summary>
    private int _spokenBlock;
    private int _spokenStart;

    private readonly DispatcherTimer _sleepTimer = new();
    private DateTime? _sleepAt;
    private bool _sleepAtChapterEnd;
    private bool _sleepDue;

    private bool _mediaButtonsHooked;

    /// <summary>The chapter the Windows media panel shows, or -1 when it has to be filled in again.</summary>
    private int _mediaChapter = -1;

    [GeneratedRegex(@"\S.*?(?:[.!?…]+[""”’»)\]]*(?=\s|$)|\n|$)", RegexOptions.Singleline)]
    private static partial Regex Sentence();

    private void OnPiperVoicesClick(object sender, RoutedEventArgs e) {
        StopReading();
        new PiperWindow { Owner = this }.ShowDialog();
        // Voices may have been added or removed.
        RefreshSettingsGrid();
    }

    /// <summary>Opens the window that reads a chapter or the whole book into audio files.</summary>
    private void OnAudiobookClick(object sender, RoutedEventArgs e) {
        if ((_book is null) || _book.FixedLayout) {
            MessageBox.Show(this, Localizer.Get("Audiobook_NeedsBook"), "OmniRead", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        string voice = Narrator.Voices().FirstOrDefault(candidate => candidate.Id == _settings.SpeechVoice)?.Name
            ?? Localizer.Get("Settings_Voice_Default");
        // Not a dialog: the book can be read on while the export runs.
        new AudiobookWindow(_book, _book.Title, _chapterIndex, _settings.SpeechVoice, voice, _settings.SpeechRate) { Owner = this }.Show();
    }

    private void OnReadAloudClick(object sender, RoutedEventArgs e) {
        ToggleReadAloud();
    }

    private void ToggleReadAloud() {
        if (_reading) {
            StopReading();
        }
        else {
            StartReading();
        }
    }

    private void StartReading() {
        // Pages that are pictures can be read aloud only when their words can be found (PDF).
        if ((_book is null) || (_book.FixedLayout && (_book.PageTextSource is null)) || !_shown) {
            ReadToggle.IsChecked = false;
            return;
        }
        // Reading starts at the selection when there is one, otherwise at the top of what is on screen.
        _readBlock = _selection?.Block ?? _topBlock;
        _readOffset = _selection?.Start ?? _topOffset;
        _reading = true;
        ReadToggle.IsChecked = true;
        ReadControls.Visibility = Visibility.Visible;
        ShowMediaControls();
        SetPaused(false);
        _ = ReadOnAsync();
    }

    private void StopReading() {
        _reading = false;
        _readToken++;
        _narrator.Stop();
        SetPaused(false);
        SetSleep(null, false);
        ReadToggle.IsChecked = false;
        ReadControls.Visibility = Visibility.Collapsed;
        _narrator.MediaControls.IsEnabled = false;
        PostToReader(new Dictionary<string, object?> { ["t"] = "quiet" });
    }

    private async Task ReadOnAsync() {
        int token = ++_readToken;
        while (_reading && (token == _readToken) && (_book is not null) && _shown) {
            // Positions are kept as indexes, so the loop survives the chapter being typeset again mid-sentence.
            List<ContentBlock> blocks = _book.Chapters[_chapterIndex].Blocks;
            if (_readBlock >= blocks.Count) {
                if (_sleepAtChapterEnd || (_chapterIndex >= (_book.Chapters.Count - 1))) {
                    break;
                }
                _narratorTurningChapter = true;
                ShowChapter(_chapterIndex + 1, 0);
                _narratorTurningChapter = false;
                _readBlock = 0;
                _readOffset = 0;
                continue;
            }
            if ((blocks[_readBlock] is ImageBlock { Text: null }) && (_book.PageTextSource is not null)) {
                // The words of this page may not have been read yet; the narrator waits for them.
                await EnsurePageTextAsync(_book, _chapterIndex);
                if (token != _readToken) {
                    return;
                }
            }
            if (TextOf(blocks[_readBlock]) is not string text) {
                _readBlock++;
                _readOffset = 0;
                continue;
            }
            Match sentence = (_readOffset < text.Length) ? Sentence().Match(text, _readOffset) : Match.Empty;
            if (!sentence.Success) {
                _readBlock++;
                _readOffset = 0;
                continue;
            }
            _readOffset = sentence.Index + sentence.Length;
            if (!sentence.Value.Any(char.IsLetterOrDigit)) {
                continue;
            }
            _spokenBlock = _readBlock;
            _spokenStart = sentence.Index;
            ShowSpoken(_readBlock, sentence.Index, sentence.Length);
            ShowMediaChapter();
            bool finished;
            try {
                finished = await _narrator.SpeakAsync(sentence.Value, _settings.SpeechVoice, _settings.SpeechRate);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) {
                // No usable voice, or the audio device went away.
                if (_settings.SpeechVoice.StartsWith(Piper.VoicePrefix, StringComparison.Ordinal)) {
                    StopReading();
                    MessageBox.Show(this, Localizer.Format("Piper_Failed", ex.Message), "OmniRead", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                break;
            }
            if (!finished || (token != _readToken)) {
                return;
            }
            if (_sleepDue) {
                // The sleep timer ran out during this sentence; it was allowed to finish.
                break;
            }
        }
        if (token == _readToken) {
            StopReading();
        }
    }

    // ---------------------------------------------------------------- pause, skip, sleep

    private void SetPaused(bool paused) {
        _narrator.Paused = paused;
        ReadPauseButton.Kind = paused ? Muzzle.Theme.Controls.MuzzleIconKind.Play : Muzzle.Theme.Controls.MuzzleIconKind.Pause;
        ReadPauseButton.ToolTip = Localizer.Get(paused ? "Read_Resume" : "Read_Pause");
        _narrator.MediaControls.PlaybackStatus = !_reading ? MediaPlaybackStatus.Stopped
            : paused ? MediaPlaybackStatus.Paused
            : MediaPlaybackStatus.Playing;
    }

    private void TogglePause() {
        if (!_reading) {
            return;
        }
        if (_narrator.Paused && _sleepDue) {
            // The timer ran out while paused; resuming would only speak the rest of one sentence.
            StopReading();
            return;
        }
        SetPaused(!_narrator.Paused);
    }

    /// <summary>Jumps to the next sentence (1) or back to the one before the sentence being spoken (-1).</summary>
    private void SkipSentence(int direction) {
        if (!_reading || (_book is null)) {
            return;
        }
        if (direction < 0) {
            (_readBlock, _readOffset) = PreviousSentence(_book.Chapters[_chapterIndex].Blocks);
        }
        // Going forward needs no change: the reading position is already past the current sentence.
        SetPaused(false);
        _ = ReadOnAsync();
    }

    /// <summary>The start of the sentence before the one being spoken, or of that one at the top of the chapter.</summary>
    private (int Block, int Start) PreviousSentence(List<ContentBlock> blocks) {
        for (int block = Math.Min(_spokenBlock, blocks.Count - 1); block >= 0; block--) {
            if (TextOf(blocks[block]) is not string text) {
                continue;
            }
            int limit = (block == _spokenBlock) ? _spokenStart : int.MaxValue;
            Match? last = Sentence().Matches(text)
                .LastOrDefault(sentence => (sentence.Index < limit) && sentence.Value.Any(char.IsLetterOrDigit));
            if (last is not null) {
                return (block, last.Index);
            }
        }
        return (_spokenBlock, _spokenStart);
    }

    /// <summary>Sets the sleep timer: a number of minutes, the end of the chapter, or neither to turn it off.</summary>
    private void SetSleep(int? minutes, bool chapterEnd) {
        _sleepTimer.Stop();
        _sleepTimer.Tick -= OnSleepTimer;
        _sleepDue = false;
        _sleepAtChapterEnd = chapterEnd;
        _sleepAt = null;
        if (minutes is int wait) {
            _sleepAt = DateTime.Now.AddMinutes(wait);
            _sleepTimer.Interval = TimeSpan.FromMinutes(wait);
            _sleepTimer.Tick += OnSleepTimer;
            _sleepTimer.Start();
        }
        SleepButton.IsChecked = (minutes is not null) || chapterEnd;
    }

    private void OnSleepTimer(object? sender, EventArgs e) {
        _sleepTimer.Stop();
        if (_narrator.Paused) {
            StopReading();
        }
        else {
            // Reading stops at the end of the sentence being spoken.
            _sleepDue = true;
        }
    }

    private void OnSleepClick(object sender, RoutedEventArgs e) {
        // The click toggled the button; it shows whether a timer is set, not whether it was pressed.
        SleepButton.IsChecked = (_sleepAt is not null) || _sleepAtChapterEnd;
        // The menu would otherwise take its font from the button, which is drawn in the icon font.
        ContextMenu menu = new() {
            PlacementTarget = SleepButton,
            Placement = PlacementMode.Bottom,
            FontFamily = FontFamily,
            FontSize = FontSize
        };
        if (_sleepAt is DateTime due) {
            int left = Math.Max(1, (int)Math.Ceiling((due - DateTime.Now).TotalMinutes));
            menu.Items.Add(new MenuItem { Header = Localizer.Format("Sleep_Remaining", left), IsEnabled = false });
            menu.Items.Add(new Separator());
        }
        void Add(string header, bool current, int? minutes, bool chapterEnd) {
            MenuItem item = new() { Header = header, IsChecked = current };
            item.Click += (_, _) => SetSleep(minutes, chapterEnd);
            menu.Items.Add(item);
        }
        Add(Localizer.Get("Sleep_Off"), (_sleepAt is null) && !_sleepAtChapterEnd, null, false);
        foreach (int minutes in (int[])[15, 30, 45, 60]) {
            Add(Localizer.Format("Sleep_Minutes", minutes), false, minutes, false);
        }
        Add(Localizer.Get("Sleep_ChapterEnd"), _sleepAtChapterEnd, null, true);
        menu.IsOpen = true;
    }

    private void OnReadPauseClick(object sender, RoutedEventArgs e) {
        TogglePause();
    }

    private void OnReadPreviousClick(object sender, RoutedEventArgs e) {
        SkipSentence(-1);
    }

    private void OnReadNextClick(object sender, RoutedEventArgs e) {
        SkipSentence(1);
    }

    // ---------------------------------------------------------------- Windows media panel and media keys

    /// <summary>
    /// Puts the book in the Windows media panel while it is read aloud, so the keyboard's media keys, headset buttons and
    /// the panel itself can pause it and skip sentences from anywhere, not only while OmniRead has the focus.
    /// </summary>
    private void ShowMediaControls() {
        SystemMediaTransportControls controls = _narrator.MediaControls;
        if (!_mediaButtonsHooked) {
            _mediaButtonsHooked = true;
            controls.ButtonPressed += OnMediaButtonPressed;
        }
        controls.IsPlayEnabled = true;
        controls.IsPauseEnabled = true;
        controls.IsStopEnabled = true;
        controls.IsNextEnabled = true;
        controls.IsPreviousEnabled = true;
        controls.IsEnabled = true;
        _mediaChapter = -1;
        ShowMediaChapter();
    }

    /// <summary>Shows the chapter being read in the media panel: the chapter as the track, the book as the album.</summary>
    private void ShowMediaChapter() {
        if (!_reading || (_book is null) || (_mediaChapter == _chapterIndex)) {
            return;
        }
        _mediaChapter = _chapterIndex;
        SystemMediaTransportControlsDisplayUpdater display = _narrator.MediaControls.DisplayUpdater;
        display.Type = MediaPlaybackType.Music;
        string chapter = _book.Chapters[_chapterIndex].Title;
        display.MusicProperties.Title = string.IsNullOrWhiteSpace(chapter) ? _shownTitle : chapter;
        display.MusicProperties.AlbumTitle = _shownTitle;
        display.MusicProperties.Artist = _shownAuthor ?? "";
        display.MusicProperties.AlbumArtist = _shownAuthor ?? "";
        display.Update();
        _ = ShowMediaCoverAsync(_book);
    }

    /// <summary>Adds the cover the library shows for the book, once a scan or the reader has provided one.</summary>
    private async Task ShowMediaCoverAsync(Book book) {
        string? cover = Library.CoverFile(book.FilePath, _settings.Overrides.GetValueOrDefault(book.FilePath)?.Cover);
        if (cover is null) {
            return;
        }
        try {
            StorageFile file = await StorageFile.GetFileFromPathAsync(cover);
            if (!_reading || (_book != book)) {
                return;
            }
            SystemMediaTransportControlsDisplayUpdater display = _narrator.MediaControls.DisplayUpdater;
            display.Thumbnail = RandomAccessStreamReference.CreateFromFile(file);
            display.Update();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) {
            // The panel simply goes without a picture.
        }
    }

    /// <summary>A media key or a button in the media panel; it arrives on a thread of its own.</summary>
    private void OnMediaButtonPressed(SystemMediaTransportControls sender, SystemMediaTransportControlsButtonPressedEventArgs args) {
        SystemMediaTransportControlsButton button = args.Button;
        Dispatcher.InvokeAsync(() => {
            switch (button) {
                case SystemMediaTransportControlsButton.Play when _narrator.Paused:
                case SystemMediaTransportControlsButton.Pause when !_narrator.Paused:
                    TogglePause();
                    break;
                case SystemMediaTransportControlsButton.Next:
                    SkipSentence(1);
                    break;
                case SystemMediaTransportControlsButton.Previous:
                    SkipSentence(-1);
                    break;
                case SystemMediaTransportControlsButton.Stop:
                    StopReading();
                    break;
            }
        });
    }

    /// <summary>Tints the sentence being spoken and turns to the page it is on.</summary>
    private void ShowSpoken(int block, int start, int length) {
        PostToReader(new Dictionary<string, object?> { ["t"] = "speak", ["id"] = _showId, ["b"] = block, ["s"] = start, ["n"] = length });
    }

}