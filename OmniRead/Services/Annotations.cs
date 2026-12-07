using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OmniRead.Services;

public enum AnnotationKind {
    Bookmark,
    Highlight
}

/// <summary>The colours a passage can be highlighted in. Highlights made before there was a choice are yellow.</summary>
public enum HighlightColor {
    Yellow,
    Green,
    Blue,
    Pink,
    Purple
}

/// <summary>
/// A bookmark or a highlighted passage. Places are stored as a block within a chapter plus a character
/// offset, which survives changes of font, size and window but not a change of the "format like a book" option.
/// </summary>
public sealed class Annotation {
    public AnnotationKind Kind { get; set; }

    public int ChapterIndex { get; set; }

    public int BlockIndex { get; set; }

    public int Offset { get; set; }

    public int EndBlockIndex { get; set; }

    public int EndOffset { get; set; }

    /// <summary>The marked passage, or the first words after a bookmark.</summary>
    public string Text { get; set; } = "";

    public string Note { get; set; } = "";

    public DateTime Created { get; set; }

    /// <summary>When the note was last changed; between two PCs the later version is kept.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? Modified { get; set; }

    /// <summary>The colour of a highlight. Left out of the file while it is the default, as it is for bookmarks.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public HighlightColor Color { get; set; }

    /// <summary>The colour of a highlight's icon in the list; null for a bookmark, which takes the accent colour.</summary>
    [JsonIgnore]
    public System.Windows.Media.Brush? Tint => (Kind == AnnotationKind.Highlight) ? HighlightColors.Swatch(Color) : null;

    [JsonIgnore]
    public Muzzle.Theme.Controls.MuzzleIconKind Icon => (Kind == AnnotationKind.Bookmark)
        ? Muzzle.Theme.Controls.MuzzleIconKind.Bookmark
        : Muzzle.Theme.Controls.MuzzleIconKind.Highlighter;

    /// <summary>The chapter title, filled in when the book is open.</summary>
    [JsonIgnore]
    public string Where { get; set; } = "";
}

/// <summary>Keeps every book's bookmarks and highlights in one file beside the settings.</summary>
public static class AnnotationStore {
    private static readonly JsonSerializerOptions Options = new() {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static Dictionary<string, List<Annotation>>? _all;

    private static string FilePath => Path.Combine(SettingsStore.DataFolder, "annotations.json");

    public static List<Annotation> ForBook(string bookPath) {
        Dictionary<string, List<Annotation>> all = LoadAll();
        if (!all.TryGetValue(bookPath, out List<Annotation>? annotations)) {
            annotations = [];
            all[bookPath] = annotations;
        }
        return annotations;
    }

    /// <summary>The books that have bookmarks or highlights.</summary>
    public static List<string> Paths() {
        return [.. LoadAll().Where(static entry => entry.Value.Count > 0).Select(static entry => entry.Key)];
    }

    public static void Save() {
        if ((_all is null) || SettingsStore.Frozen) {
            return;
        }
        try {
            Directory.CreateDirectory(SettingsStore.DataFolder);
            Dictionary<string, List<Annotation>> used = _all
                .Where(static entry => entry.Value.Count > 0)
                .ToDictionary(static entry => entry.Key, static entry => entry.Value, StringComparer.OrdinalIgnoreCase);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(used, Options));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // Losing a save is better than interrupting reading; the next change tries again.
        }
    }

    private static Dictionary<string, List<Annotation>> LoadAll() {
        if (_all is not null) {
            return _all;
        }
        Dictionary<string, List<Annotation>>? loaded = null;
        try {
            if (File.Exists(FilePath)) {
                loaded = JsonSerializer.Deserialize<Dictionary<string, List<Annotation>>>(File.ReadAllText(FilePath), Options);
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) {
            // A damaged file starts an empty collection rather than stopping the reader.
        }
        _all = new Dictionary<string, List<Annotation>>(loaded ?? [], StringComparer.OrdinalIgnoreCase);
        return _all;
    }
}

/// <summary>How each highlight colour is drawn: a solid swatch in the app, a see-through tint on the page.</summary>
public static class HighlightColors {
    private static readonly (byte R, byte G, byte B)[] Light = [(255, 214, 64), (126, 217, 122), (112, 188, 255), (255, 150, 190), (200, 160, 255)];
    private static readonly (byte R, byte G, byte B)[] Dark = [(200, 150, 0), (58, 150, 78), (40, 118, 200), (196, 70, 122), (128, 88, 200)];
    private static readonly System.Windows.Media.Brush[] Swatches = [.. Light.Select(static color => Frozen(System.Windows.Media.Color.FromRgb(color.R, color.G, color.B)))];

    public static IReadOnlyList<HighlightColor> All { get; } = Enum.GetValues<HighlightColor>();

    public static System.Windows.Media.Brush Swatch(HighlightColor color) {
        return Swatches[Math.Clamp((int)color, 0, Swatches.Length - 1)];
    }

    /// <summary>The tint laid over highlighted text, as a CSS colour.</summary>
    public static string Css(HighlightColor color, bool dark) {
        (byte r, byte g, byte b) = (dark ? Dark : Light)[Math.Clamp((int)color, 0, Light.Length - 1)];
        return $"rgba({r},{g},{b},.5)";
    }

    public static string Name(HighlightColor color) {
        return Localization.Localizer.Get($"Color_{color}");
    }

    private static System.Windows.Media.SolidColorBrush Frozen(System.Windows.Media.Color color) {
        System.Windows.Media.SolidColorBrush brush = new(color);
        brush.Freeze();
        return brush;
    }
}