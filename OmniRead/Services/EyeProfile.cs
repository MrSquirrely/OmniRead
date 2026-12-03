using System.Windows.Media;

using OmniRead.Localization;

namespace OmniRead.Services;

/// <summary>
/// A reading profile aimed at a particular kind of eye strain. Besides colours, a profile sets a starting
/// blue-light reduction and brightness, and may enlarge type or open up line spacing.
/// </summary>
/// <param name="Id">The name stored in the settings file. Never translated.</param>
/// <param name="ResourceKey">Prefix of the profile's name and description in the string resources.</param>
public sealed record EyeProfile(
    string Id,
    string ResourceKey,
    Color Page,
    Color Text,
    Color Accent,
    double Warmth = 0,
    double Dim = 0,
    double FontScale = 1,
    double LineBoost = 1,
    double ImageOpacity = 1) {
    public string Name => Localizer.Get($"Profile_{ResourceKey}_Name");

    public string Description => Localizer.Get($"Profile_{ResourceKey}_Description");

    public Brush PageBrush { get; } = Frozen(Page);

    public Brush TextBrush { get; } = Frozen(Text);

    public static IReadOnlyList<EyeProfile> All { get; } = [
        new("Warm Paper", "WarmPaper", Hex("#F7F0E0"), Hex("#3A3128"), Hex("#9A5B2E"), Warmth: 0.15),
        new("Sepia", "Sepia", Hex("#EBDCBC"), Hex("#46382A"), Hex("#8A4F24"), Warmth: 0.3, LineBoost: 1.04),
        new("Soft Green", "SoftGreen", Hex("#D6E6D0"), Hex("#26352A"), Hex("#2F6B4A"), Warmth: 0.1),
        new("Grey Mist", "GreyMist", Hex("#D4D4D0"), Hex("#3C3C3C"), Hex("#4A5A6A"), Warmth: 0.1, Dim: 0.08, LineBoost: 1.05),
        new("Dusk", "Dusk", Hex("#24272C"), Hex("#C8CCD2"), Hex("#8FB4E0"), Warmth: 0.15, ImageOpacity: 0.85),
        new("Night Amber", "NightAmber", Hex("#17120D"), Hex("#E2AC6C"), Hex("#F0C080"), Warmth: 0.6, LineBoost: 1.05, ImageOpacity: 0.7),
        new("Midnight", "Midnight", Hex("#000000"), Hex("#8C8C8C"), Hex("#9A9A9A"), Warmth: 0.25, LineBoost: 1.05, ImageOpacity: 0.6),
        new("High Contrast", "HighContrast", Hex("#000000"), Hex("#FFE94A"), Hex("#FFFFFF"), FontScale: 1.15, LineBoost: 1.12, ImageOpacity: 0.9)
    ];

    /// <summary>The name the settings file gives the profile the reader put together.</summary>
    public const string CustomId = "Custom";

    /// <summary>The profiles on offer: those that come with the app, then the reader's own.</summary>
    public static IReadOnlyList<EyeProfile> Choices(CustomEyeProfile custom) {
        return [.. All, custom.ToProfile()];
    }

    public static EyeProfile Find(string id, CustomEyeProfile custom) {
        return (id == CustomId) ? custom.ToProfile() : (All.FirstOrDefault(profile => profile.Id == id) ?? All[0]);
    }

    private static Color Hex(string value) {
        return (Color)ColorConverter.ConvertFromString(value);
    }

    private static SolidColorBrush Frozen(Color color) {
        SolidColorBrush brush = new(color);
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// The eye-comfort profile the reader builds for themself, as the settings file keeps it: colours as "#RRGGBB"
/// and the same adjustments the built-in profiles make.
/// </summary>
public sealed class CustomEyeProfile {
    public const double MaxFontScale = 1.5;
    public const double MaxLineBoost = 1.3;
    public const double MinImageOpacity = 0.3;

    public string Page { get; set; } = "#F4EFE6";

    public string Text { get; set; } = "#33302B";

    public string Accent { get; set; } = "#7A5C3A";

    /// <summary>Blue-light reduction, 0 to 1.</summary>
    public double Warmth { get; set; } = 0.2;

    /// <summary>Brightness reduction, 0 to 1.</summary>
    public double Dim { get; set; }

    /// <summary>How much larger than usual the type is set; 1 leaves it alone.</summary>
    public double FontScale { get; set; } = 1;

    /// <summary>How much more open than usual the lines are; 1 leaves them alone.</summary>
    public double LineBoost { get; set; } = 1;

    /// <summary>How bright pictures are shown, down to <see cref="MinImageOpacity"/>; 1 leaves them alone.</summary>
    public double ImageOpacity { get; set; } = 1;

    /// <summary>The profile as the reader uses it. Values a hand-edited settings file got wrong fall back or are brought into range.</summary>
    public EyeProfile ToProfile() {
        CustomEyeProfile fallback = new();
        return new EyeProfile(
            EyeProfile.CustomId,
            "Custom",
            Parse(Page) ?? Parse(fallback.Page)!.Value,
            Parse(Text) ?? Parse(fallback.Text)!.Value,
            Parse(Accent) ?? Parse(fallback.Accent)!.Value,
            Clamp(Warmth, 0, 1, fallback.Warmth),
            Clamp(Dim, 0, 1, fallback.Dim),
            Clamp(FontScale, 1, MaxFontScale, 1),
            Clamp(LineBoost, 1, MaxLineBoost, 1),
            Clamp(ImageOpacity, MinImageOpacity, 1, 1));
    }

    /// <summary>A custom profile that starts out as a copy of another profile.</summary>
    public static CustomEyeProfile From(EyeProfile profile) {
        return new CustomEyeProfile {
            Page = Format(profile.Page),
            Text = Format(profile.Text),
            Accent = Format(profile.Accent),
            Warmth = profile.Warmth,
            Dim = profile.Dim,
            FontScale = profile.FontScale,
            LineBoost = profile.LineBoost,
            ImageOpacity = profile.ImageOpacity
        };
    }

    public static string Format(Color color) {
        return $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    }

    private static Color? Parse(string? value) {
        try {
            // A page is never see-through, whatever the file says.
            return (ColorConverter.ConvertFromString(value ?? "") is Color color) ? Color.FromRgb(color.R, color.G, color.B) : null;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or NotSupportedException or InvalidOperationException) {
            return null;
        }
    }

    private static double Clamp(double value, double low, double high, double fallback) {
        return double.IsFinite(value) ? Math.Clamp(value, low, high) : fallback;
    }
}