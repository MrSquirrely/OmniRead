using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;

using OmniRead.Localization;

namespace OmniRead.Services;

public sealed record FontChoice(string Name, FontFamily Family, FontOrigin Origin) {
    public string Group => Localizer.Get(Origin switch {
        FontOrigin.Bundled => "Fonts_Bundled",
        FontOrigin.Folder => "Fonts_Folder",
        _ => "Fonts_System"
    });
}

/// <summary>A line of the font list that names where the fonts under it come from. It cannot be chosen.</summary>
public sealed record FontHeading(string Title);

/// <summary>One font file of a family, with the weight and style it provides.</summary>
public sealed record FontFace(string File, int Weight, bool Italic);

/// <summary>Finds fonts from three places: the ones shipped with the app, the user's fonts folder, and Windows.</summary>
public static class FontLibrary {
    private static readonly string[] FontExtensions = [".ttf", ".otf", ".ttc"];

    /// <summary>Fonts shipped next to the executable.</summary>
    public static string BundledFolder { get; } = Path.Combine(AppContext.BaseDirectory, "Fonts");

    /// <summary>Drop .ttf / .otf files (or folders of them) here to make them available in the reader.</summary>
    public static string UserFolder { get; } = Path.Combine(SettingsStore.DataFolder, "Fonts");

    public static List<FontChoice> Load() {
        List<FontChoice> fonts = [];
        fonts.AddRange(Scan(BundledFolder, FontOrigin.Bundled));
        try {
            Directory.CreateDirectory(UserFolder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // Without the folder there are simply no user fonts.
        }
        fonts.AddRange(Scan(UserFolder, FontOrigin.Folder));
        fonts.AddRange(Fonts.SystemFontFamilies
            .Select(static family => new FontChoice(DisplayName(family), family, FontOrigin.System))
            .OrderBy(static font => font.Name, StringComparer.CurrentCultureIgnoreCase));
        return fonts;
    }

    /// <summary>
    /// The fonts as a list shows them: those shipped with the app, those from the user's folder and those installed
    /// in Windows, each part under a heading that says which it is.
    /// </summary>
    public static List<object> WithHeadings(IEnumerable<FontChoice> fonts) {
        List<object> rows = [];
        foreach (IGrouping<FontOrigin, FontChoice> part in fonts.GroupBy(static font => font.Origin).OrderBy(static part => part.Key)) {
            rows.Add(new FontHeading(part.First().Group));
            rows.AddRange(part);
        }
        return rows;
    }

    public static FontChoice Find(IReadOnlyList<FontChoice> fonts, string name, FontOrigin origin) {
        return fonts.FirstOrDefault(font => (font.Origin == origin) && Same(font.Name, name))
            ?? fonts.FirstOrDefault(font => Same(font.Name, name))
            ?? fonts.FirstOrDefault(static font => font.Origin == FontOrigin.Bundled)
            ?? fonts.FirstOrDefault(static font => Same(font.Name, "Georgia"))
            ?? fonts[0];
    }

    /// <summary>
    /// The font files behind a bundled or folder font, which the web view cannot find by name. Empty for fonts
    /// installed in Windows, and for collections (.ttc), which a web page cannot address.
    /// </summary>
    public static IReadOnlyList<FontFace> Faces(FontChoice font) {
        List<FontFace> faces = [];
        if (font.Origin == FontOrigin.System) {
            return faces;
        }
        foreach (Typeface typeface in font.Family.GetTypefaces()) {
            if (!typeface.TryGetGlyphTypeface(out GlyphTypeface glyphs)
                || (glyphs.StyleSimulations != StyleSimulations.None) || !glyphs.FontUri.IsFile) {
                continue;
            }
            string file = glyphs.FontUri.LocalPath;
            int weight = typeface.Weight.ToOpenTypeWeight();
            bool italic = typeface.Style != FontStyles.Normal;
            if (!file.EndsWith(".ttc", StringComparison.OrdinalIgnoreCase)
                && !faces.Exists(face => (face.Weight == weight) && (face.Italic == italic))) {
                faces.Add(new FontFace(file, weight, italic));
            }
        }
        return faces;
    }

    private static bool Same(string a, string b) {
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<FontChoice> Scan(string root, FontOrigin origin) {
        if (!Directory.Exists(root)) {
            return [];
        }
        Dictionary<string, FontChoice> found = new(StringComparer.OrdinalIgnoreCase);
        try {
            IEnumerable<string> directories = Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories).Prepend(root);
            foreach (string directory in directories) {
                bool hasFonts = Directory.EnumerateFiles(directory)
                    .Any(static file => FontExtensions.Contains(Path.GetExtension(file).ToLowerInvariant()));
                if (!hasFonts) {
                    continue;
                }
                // The trailing separator tells WPF this is a folder of font files.
                Uri location = new(directory.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar);
                foreach (FontFamily family in Fonts.GetFontFamilies(location)) {
                    string name = DisplayName(family);
                    found.TryAdd(name, new FontChoice(name, family, origin));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UriFormatException) {
            // An unreadable folder only means fewer fonts in the list.
        }
        return found.Values.OrderBy(static font => font.Name, StringComparer.CurrentCultureIgnoreCase);
    }

    private static string DisplayName(FontFamily family) {
        if (family.FamilyNames.TryGetValue(XmlLanguage.GetLanguage("en-us"), out string? english)) {
            return english;
        }
        string? first = family.FamilyNames.Values.FirstOrDefault();
        if (first is not null) {
            return first;
        }
        int hash = family.Source.LastIndexOf('#');
        return (hash >= 0) ? family.Source[(hash + 1)..] : family.Source;
    }
}