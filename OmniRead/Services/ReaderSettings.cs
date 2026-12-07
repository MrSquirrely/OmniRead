using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

using Muzzle.Theme.Controls;

using OmniRead.Localization;

namespace OmniRead.Services;

public enum ViewMode {
    [SettingLabel("Settings_View_Pages")]
    Paged,
    [SettingLabel("Settings_View_Scrolling")]
    Scroll
}

public enum ColumnMode {
    [SettingLabel("Settings_Columns_Auto")]
    Auto,
    [SettingLabel("Settings_Columns_One")]
    One,
    [SettingLabel("Settings_Columns_Two")]
    Two
}

public enum AppTheme {
    [SettingLabel("Settings_Theme_System")]
    System,
    [SettingLabel("Settings_Theme_Light")]
    Light,
    [SettingLabel("Settings_Theme_Dark")]
    Dark
}

public enum LibrarySort {
    LastRead,
    Title,
    Author
}

public enum FontOrigin {
    Bundled,
    Folder,
    System
}

public sealed class RecentBook {
    public string Path { get; set; } = "";

    public string Title { get; set; } = "";

    public int ChapterIndex { get; set; }

    public double Fraction { get; set; }

    public double Progress { get; set; }

    public DateTime LastOpened { get; set; }

    /// <summary>Set once the last page of the book has been reached.</summary>
    public bool Finished { get; set; }

    /// <summary>Time spent reading this book, in seconds.</summary>
    public double SecondsRead { get; set; }

    /// <summary>The day the book was first opened; null for books opened before this was recorded.</summary>
    public DateTime? Started { get; set; }

    /// <summary>The day the last page was first reached.</summary>
    public DateTime? FinishedOn { get; set; }

    /// <summary>When the place in the book last moved; syncing between PCs keeps the later place.</summary>
    public DateTime? Changed { get; set; }

    [JsonIgnore]
    public string ProgressText => Localizer.Format("Format_Percent", Progress);
}

/// <summary>A shelf made by the reader. A book may be in any number of them.</summary>
public sealed class BookCollection {
    public string Name { get; set; } = "";

    public List<string> Paths { get; set; } = [];

    public bool Contains(string path) {
        return Paths.Contains(path, StringComparer.OrdinalIgnoreCase);
    }
}

/// <summary>Details of a book corrected by hand. Empty text means "as the file says".</summary>
public sealed class BookOverride {
    public string Title { get; set; } = "";

    public string Author { get; set; } = "";

    /// <summary>File name of a chosen cover in the custom covers folder, or null to keep the book's own.</summary>
    public string? Cover { get; set; }

    /// <summary>The book's place in its series (1, 2, 2.5…), or null when it has none.</summary>
    public double? SeriesNumber { get; set; }
}

public sealed class ReaderSettings : INotifyPropertyChanged {
    private const string DefaultFontName = "Gentium Book Plus";

    public event PropertyChangedEventHandler? PropertyChanged;

    [SettingCategory("Settings_Text"), SettingName("Settings_Font"), Display(Order = 10)]
    [SettingHelp("Settings_FontsHint")]
    [Editor(typeof(FontEditor), typeof(PropertyEditorBase))]
    public string FontName { get; set => Set(ref field, value); } = DefaultFontName;

    [Browsable(false)]
    public FontOrigin FontOrigin { get; set => Set(ref field, value); } = FontOrigin.Bundled;

    // A font is known by its name and where it comes from, so one attribute cannot say what its default is. The
    // settings grid finds these two methods by their names instead, for the font's reset button.
    private bool ShouldSerializeFontName() {
        return (FontName != DefaultFontName) || (FontOrigin != FontOrigin.Bundled);
    }

    private void ResetFontName() {
        FontOrigin = FontOrigin.Bundled;
        FontName = DefaultFontName;
    }

    [SettingCategory("Settings_Text"), SettingName("Settings_Size"), Display(Order = 11)]
    [Range(12, 40), PropertyStep(1), SettingFormat("Format_Pixels")]
    [DefaultValue(19d)]
    public double FontSize { get; set => Set(ref field, Math.Clamp(Math.Round(value), 10, 48)); } = 19;

    [SettingCategory("Settings_Text"), SettingName("Settings_LineSpacing"), Display(Order = 12)]
    [Range(1.1, 2.4), PropertyStep(0.05), SettingFormat("Format_Ratio")]
    [DefaultValue(1.5)]
    public double LineSpacing { get; set => Set(ref field, Math.Clamp(Math.Round(value, 2), 1, 2.6)); } = 1.5;

    /// <summary>Maximum width of a text column, in em.</summary>
    [SettingCategory("Settings_Text"), SettingName("Settings_PageWidth"), Display(Order = 13)]
    [Range(22, 60), PropertyStep(1), SettingFormat("Format_Em")]
    [DefaultValue(34d)]
    public double PageWidth { get; set => Set(ref field, Math.Clamp(Math.Round(value), 20, 70)); } = 34;

    [SettingCategory("Settings_Layout"), SettingName("Settings_Justify"), Display(Order = 23)]
    [DefaultValue(true)]
    public bool Justify { get; set => Set(ref field, value); } = true;

    [SettingCategory("Settings_Layout"), SettingName("Settings_Hyphenate"), Display(Order = 24)]
    [DefaultValue(true)]
    public bool Hyphenate { get; set => Set(ref field, value); } = true;

    [SettingCategory("Settings_Layout"), SettingName("Settings_DropCaps"), Display(Order = 25)]
    [DefaultValue(true)]
    public bool DropCaps { get; set => Set(ref field, value); } = true;

    /// <summary>Restructure plain documents (text, Markdown, HTML, Word, RTF) into a typeset book.</summary>
    [SettingCategory("Settings_Layout"), SettingName("Settings_BookFormat"), Display(Order = 22)]
    [SettingHelp("Settings_BookFormatHint")]
    [DefaultValue(true)]
    public bool BookFormatting { get; set => Set(ref field, value); } = true;

    [SettingCategory("Settings_Layout"), SettingName("Settings_View"), Display(Order = 20)]
    [DefaultValue(ViewMode.Paged)]
    public ViewMode ViewMode { get; set => Set(ref field, value); } = ViewMode.Paged;

    [SettingCategory("Settings_Layout"), SettingName("Settings_Columns"), Display(Order = 21)]
    // Three texts that do not fit side by side in every language, so a list in place of segments.
    [PropertyEditor(PropertyEditorKind.Enum)]
    [DefaultValue(ColumnMode.Auto)]
    public ColumnMode Columns { get; set => Set(ref field, value); } = ColumnMode.Auto;

    /// <summary>With two pages side by side, start each chapter on the right-hand page, as printed books do.</summary>
    [SettingCategory("Settings_Layout"), SettingName("Settings_OpenersOnRight"), Display(Order = 21)]
    [SettingHelp("Settings_OpenersOnRightHint")]
    [DefaultValue(false)]
    public bool OpenersOnRight { get; set => Set(ref field, value); }

    /// <summary>Comics are paged from right to left, as manga is printed.</summary>
    [SettingCategory("Settings_Layout"), SettingName("Settings_MangaOrder"), Display(Order = 27)]
    [SettingHelp("Settings_MangaOrderHint")]
    [DefaultValue(false)]
    public bool MangaOrder { get; set => Set(ref field, value); }

    [SettingCategory("Settings_Appearance"), SettingName("Settings_Theme"), Display(Order = 60)]
    [SettingHelp("Settings_ThemeHint")]
    [DefaultValue(AppTheme.System)]
    public AppTheme Theme { get; set => Set(ref field, value); } = AppTheme.System;

    /// <summary>Interface language as a culture code such as "es"; empty to follow Windows.</summary>
    [SettingCategory("Settings_Appearance"), SettingName("Settings_Language"), Display(Order = 61)]
    [SettingHelp("Settings_LanguageHint")]
    [PropertyChoices(typeof(LanguageChoices))]
    [DefaultValue("")]
    public string Language { get; set => Set(ref field, value); } = "";

    [SettingCategory("Settings_EyeComfort"), SettingName("Settings_EyeComfortMode"), Display(Order = 30)]
    [DefaultValue(false)]
    public bool EyeComfort { get; set => Set(ref field, value); }

    [SettingCategory("Settings_EyeComfort"), SettingName("Settings_Profile"), Display(Order = 31)]
    [Editor(typeof(ProfileEditor), typeof(PropertyEditorBase))]
    [DefaultValue("Warm Paper")]
    public string EyeProfile { get; set => Set(ref field, value); } = "Warm Paper";

    /// <summary>Blue-light reduction, 0 to 1.</summary>
    [SettingCategory("Settings_EyeComfort"), SettingName("Settings_Warmth"), Display(Order = 32)]
    [Range(0, 1), PropertyStep(0.05), SettingFormat("Format_Percent")]
    [DefaultValue(0.2)]
    public double Warmth { get; set => Set(ref field, Math.Clamp(value, 0, 1)); } = 0.2;

    /// <summary>Brightness reduction, 0 to 1.</summary>
    [SettingCategory("Settings_EyeComfort"), SettingName("Settings_Dim"), Display(Order = 33)]
    [Range(0, 1), PropertyStep(0.05), SettingFormat("Format_Percent")]
    [DefaultValue(0d)]
    public double Dim { get; set => Set(ref field, Math.Clamp(value, 0, 1)); }

    [SettingCategory("Settings_EyeComfort"), SettingName("Settings_BreakReminders"), Display(Order = 34)]
    [SettingHelp("Settings_BreakHint")]
    [DefaultValue(false)]
    public bool BreakReminders { get; set => Set(ref field, value); }

    [SettingCategory("Settings_EyeComfort"), SettingName("Settings_BreakEvery"), Display(Order = 35)]
    [Range(5, 60), PropertyStep(5), SettingFormat("Format_Minutes")]
    [DefaultValue(20d)]
    public double BreakIntervalMinutes { get; set => Set(ref field, Math.Clamp(Math.Round(value), 5, 90)); } = 20;

    /// <summary>Folders whose books fill the library, one shelf each; empty to show recently opened books instead.</summary>
    [Browsable(false)]
    public List<string> LibraryFolders { get; set; } = [];

    /// <summary>The single folder that earlier versions stored. Read from old settings files, never written.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [Browsable(false)]
    public string? LibraryFolder {
        get => null;
        set {
            if (!string.IsNullOrWhiteSpace(value) && !LibraryFolders.Contains(value, StringComparer.OrdinalIgnoreCase)) {
                LibraryFolders.Add(value);
            }
        }
    }

    [Browsable(false)]
    public LibrarySort LibrarySort { get; set => Set(ref field, value); } = LibrarySort.LastRead;

    /// <summary>Id of the read-aloud voice; empty for the Windows default.</summary>
    [SettingCategory("Settings_ReadAloud"), SettingName("Settings_Voice"), Display(Order = 50)]
    [SettingHelp("Settings_ReadAloudHint")]
    [PropertyChoices(typeof(VoiceChoices))]
    [DefaultValue("")]
    public string SpeechVoice { get; set => Set(ref field, value); } = "";

    [SettingCategory("Settings_ReadAloud"), SettingName("Settings_Speed"), Display(Order = 51)]
    [Range(0.5, 2.5), PropertyStep(0.1), SettingFormat("Format_Speed")]
    [DefaultValue(1d)]
    public double SpeechRate { get; set => Set(ref field, Math.Clamp(Math.Round(value, 1), 0.5, 3)); } = 1;

    [Browsable(false)]
    public ReadingStats Stats { get; set; } = new();

    /// <summary>A folder shared between PCs (OneDrive, Dropbox…) through which positions and annotations are kept in step; empty for none.</summary>
    [Browsable(false)]
    public string SyncFolder { get; set; } = "";

    /// <summary>Opening a book left for a week or more first shows the last paragraphs read and the latest highlight.</summary>
    [SettingCategory("Settings_Layout"), SettingName("Settings_Recap"), Display(Order = 28)]
    [SettingHelp("Settings_RecapHint")]
    [DefaultValue(true)]
    public bool ShowRecap { get; set => Set(ref field, value); } = true;

    /// <summary>Dims everything except the paragraph being read.</summary>
    [SettingCategory("Settings_Layout"), SettingName("Settings_FocusMode"), Display(Order = 26)]
    [SettingHelp("Settings_FocusHint")]
    [DefaultValue(false)]
    public bool FocusMode { get; set => Set(ref field, value); }

    /// <summary>Minutes of reading aimed for each day; zero for no goal.</summary>
    [SettingCategory("Settings_Goal"), SettingName("Settings_GoalDaily"), Display(Order = 40)]
    [SettingHelp("Settings_GoalHint")]
    [Range(0, 120), PropertyStep(5), SettingFormat("Format_Minutes")]
    [DefaultValue(0d)]
    public double DailyGoalMinutes { get; set => Set(ref field, Math.Clamp(Math.Round(value / 5) * 5, 0, 180)); }

    /// <summary>Shelves the reader has made, each holding books from anywhere.</summary>
    [Browsable(false)]
    public List<BookCollection> Collections { get; set; } = [];

    /// <summary>Keys of the shelves in the order the reader dragged them into; shelves not listed keep their usual place.</summary>
    [Browsable(false)]
    public List<string> ShelfOrder { get; set; } = [];

    /// <summary>Keys of the shelves the reader has folded away, which show their heading only.</summary>
    [Browsable(false)]
    public List<string> CollapsedShelves { get; set; } = [];

    /// <summary>The eye-comfort profile the reader put together, offered after the ones that come with the app.</summary>
    [Browsable(false)]
    public CustomEyeProfile CustomProfile { get; set; } = new();

    /// <summary>Titles, authors and covers the reader has set by hand, keyed by the book's path.</summary>
    [Browsable(false)]
    public Dictionary<string, BookOverride> Overrides {
        get;
        set => field = new Dictionary<string, BookOverride>(value, StringComparer.OrdinalIgnoreCase);
    } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The colour new highlights are made in: the one the reader chose last.</summary>
    [Browsable(false)]
    public HighlightColor HighlightColor { get; set; }

    [Browsable(false)]
    public double WindowWidth { get; set; } = 1280;

    [Browsable(false)]
    public double WindowHeight { get; set; } = 860;

    [Browsable(false)]
    public bool WindowMaximized { get; set; }

    [Browsable(false)]
    public List<RecentBook> Recent { get; set; } = [];

    private void Set<T>(ref T storage, T value, [CallerMemberName] string? name = null) {
        if (EqualityComparer<T>.Default.Equals(storage, value)) {
            return;
        }
        storage = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

public static class SettingsStore {
    private static readonly JsonSerializerOptions Options = new() {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string DataFolder { get; } = ResolveDataFolder();

    /// <summary>
    /// Set once a backup has been restored: until the restart, nothing may be saved over the restored files.
    /// </summary>
    public static bool Frozen { get; set; }

    private static string FilePath => Path.Combine(DataFolder, "settings.json");

    /// <summary>Returns the data folder, first carrying over settings and fonts saved under the app's former name.</summary>
    private static string ResolveDataFolder() {
        string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string folder = Path.Combine(root, "OmniRead");
        string legacy = Path.Combine(root, "BookReader");
        try {
            if (!Directory.Exists(folder) && Directory.Exists(legacy)) {
                Directory.Move(legacy, folder);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // The old folder is left where it is; the reader simply starts with default settings.
        }
        return folder;
    }

    public static ReaderSettings Load() {
        try {
            if (File.Exists(FilePath)) {
                return JsonSerializer.Deserialize<ReaderSettings>(File.ReadAllText(FilePath), Options) ?? new ReaderSettings();
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) {
            // A damaged settings file should never stop the reader from starting.
        }
        return new ReaderSettings();
    }

    public static void Save(ReaderSettings settings) {
        if (Frozen) {
            return;
        }
        try {
            Directory.CreateDirectory(DataFolder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, Options));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // Settings are a convenience; failing to persist them is not worth interrupting reading.
        }
    }
}