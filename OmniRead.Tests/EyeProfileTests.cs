using System.Globalization;
using System.Text.Json;
using System.Windows.Media;

using OmniRead.Services;

using Xunit;

namespace OmniRead.Tests;

/// <summary>The reader's own eye-comfort profile: kept in the settings file, and offered beside the built-in ones.</summary>
public sealed class EyeProfileTests {
    [Fact]
    public void TheCustomProfileIsOfferedAfterTheBuiltInOnes() {
        IReadOnlyList<EyeProfile> choices = EyeProfile.Choices(new CustomEyeProfile());
        Assert.Equal(EyeProfile.All.Count + 1, choices.Count);
        Assert.Equal(EyeProfile.CustomId, choices[^1].Id);
        Assert.DoesNotContain(EyeProfile.All, static profile => profile.Id == EyeProfile.CustomId);
    }

    [Fact]
    public void FindingTheCustomProfileGivesTheReadersValues() {
        CustomEyeProfile custom = new() { Page = "#102030", Text = "#F0E0D0", Accent = "#AABBCC", Warmth = 0.4, FontScale = 1.2 };
        EyeProfile found = EyeProfile.Find(EyeProfile.CustomId, custom);
        Assert.Equal(Color.FromRgb(0x10, 0x20, 0x30), found.Page);
        Assert.Equal(Color.FromRgb(0xF0, 0xE0, 0xD0), found.Text);
        Assert.Equal(Color.FromRgb(0xAA, 0xBB, 0xCC), found.Accent);
        Assert.Equal(0.4, found.Warmth);
        Assert.Equal(1.2, found.FontScale);
        Assert.Equal("Sepia", EyeProfile.Find("Sepia", custom).Id);
        Assert.Equal(EyeProfile.All[0].Id, EyeProfile.Find("No such profile", custom).Id);
    }

    [Fact]
    public void ACopyOfABuiltInProfileMatchesIt() {
        foreach (EyeProfile profile in EyeProfile.All) {
            EyeProfile copy = CustomEyeProfile.From(profile).ToProfile();
            Assert.Equal(profile.Page, copy.Page);
            Assert.Equal(profile.Text, copy.Text);
            Assert.Equal(profile.Accent, copy.Accent);
            Assert.Equal(profile.Warmth, copy.Warmth);
            Assert.Equal(profile.Dim, copy.Dim);
            Assert.Equal(profile.FontScale, copy.FontScale);
            Assert.Equal(profile.LineBoost, copy.LineBoost);
            Assert.Equal(profile.ImageOpacity, copy.ImageOpacity);
        }
    }

    [Fact]
    public void ValuesAHandEditedFileGotWrongAreRepaired() {
        CustomEyeProfile custom = new() {
            Page = "not a colour",
            Text = "",
            Accent = "#80FF0000",
            Warmth = 7,
            Dim = double.NaN,
            FontScale = 0.2,
            LineBoost = 9,
            ImageOpacity = 0
        };
        EyeProfile profile = custom.ToProfile();
        EyeProfile fresh = new CustomEyeProfile().ToProfile();
        Assert.Equal(fresh.Page, profile.Page);
        Assert.Equal(fresh.Text, profile.Text);
        Assert.Equal(Color.FromRgb(0xFF, 0, 0), profile.Accent);
        Assert.Equal(1, profile.Warmth);
        Assert.Equal(0, profile.Dim);
        Assert.Equal(1, profile.FontScale);
        Assert.Equal(CustomEyeProfile.MaxLineBoost, profile.LineBoost);
        Assert.Equal(CustomEyeProfile.MinImageOpacity, profile.ImageOpacity);
    }

    [Fact]
    public void TheCustomProfileIsKeptWithTheSettings() {
        ReaderSettings settings = new() { EyeProfile = EyeProfile.CustomId };
        settings.CustomProfile.Page = "#101010";
        settings.CollapsedShelves.Add("F|C:\\Books");
        ReaderSettings? loaded = JsonSerializer.Deserialize<ReaderSettings>(JsonSerializer.Serialize(settings));
        Assert.NotNull(loaded);
        Assert.Equal("#101010", loaded.CustomProfile.Page);
        Assert.Equal(EyeProfile.CustomId, loaded.EyeProfile);
        Assert.Equal(["F|C:\\Books"], loaded.CollapsedShelves);
    }

    [Fact]
    public void ContrastRunsFromOneToTwentyOne() {
        Assert.Equal(21, ThemeManager.Contrast(Colors.Black, Colors.White), 3);
        Assert.Equal(21, ThemeManager.Contrast(Colors.White, Colors.Black), 3);
        Assert.Equal(1, ThemeManager.Contrast(Colors.Gray, Colors.Gray), 3);
    }

    [Fact]
    public void FoldedShelvesAreKnownByTheirKeyWhateverItsCase() {
        ShelfFoldConverter converter = new() { Folded = ["F|C:\\Books"] };
        Assert.Equal(true, converter.Convert("f|c:\\books", typeof(object), null, CultureInfo.InvariantCulture));
        Assert.Equal(false, converter.Convert("F|C:\\Other", typeof(object), null, CultureInfo.InvariantCulture));
        Assert.Equal(false, converter.Convert(null, typeof(object), null, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void TheFontListIsDividedByWhereTheFontsComeFrom() {
        FontFamily family = new("Segoe UI");
        List<object> rows = FontLibrary.WithHeadings([
            new FontChoice("Alpha", family, FontOrigin.Bundled),
            new FontChoice("Beta", family, FontOrigin.Bundled),
            new FontChoice("Gamma", family, FontOrigin.System)
        ]);
        Assert.Equal(5, rows.Count);
        Assert.IsType<FontHeading>(rows[0]);
        Assert.IsType<FontHeading>(rows[3]);
        Assert.NotEqual(((FontHeading)rows[0]).Title, ((FontHeading)rows[3]).Title);
        Assert.Equal(3, rows.OfType<FontChoice>().Count());
    }
}