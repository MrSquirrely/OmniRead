using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

using Muzzle.Theme.Controls;

using OmniRead.Localization;
using OmniRead.Services;

namespace OmniRead;

/// <summary>
/// Builds the reader's own eye-comfort profile: its three colours and the adjustments the built-in profiles make,
/// tried out on a sample page set in the reader's font. Nothing changes in the reader until the profile is accepted.
/// </summary>
public partial class EyeProfileWindow : MuzzleWindow {
    private readonly double _fontSize;
    private readonly double _lineSpacing;
    private bool _loading;

    public EyeProfileWindow(CustomEyeProfile current, FontFamily font, double fontSize, double lineSpacing) {
        InitializeComponent();
        _fontSize = fontSize;
        _lineSpacing = lineSpacing;
        PreviewHeading.FontFamily = font;
        PreviewBody.FontFamily = font;
        _loading = true;
        StartCombo.ItemsSource = EyeProfile.All;
        _loading = false;
        Show(current.ToProfile());
        foreach (ColorPickerDropDown picker in new[] { PagePicker, TextPicker, AccentPicker }) {
            // The picker has no event of its own for a new colour.
            DependencyPropertyDescriptor.FromProperty(ColorPickerDropDown.SelectedColorProperty, typeof(ColorPickerDropDown))
                .AddValueChanged(picker, (_, _) => UpdatePreview());
        }
    }

    /// <summary>The profile to keep after it is accepted.</summary>
    public CustomEyeProfile? Result { get; private set; }

    /// <summary>The profile as the controls have it now.</summary>
    private EyeProfile Built => new(
        EyeProfile.CustomId,
        "Custom",
        Opaque(PagePicker.SelectedColor),
        Opaque(TextPicker.SelectedColor),
        Opaque(AccentPicker.SelectedColor),
        Math.Round(WarmthSlider.Value, 2),
        Math.Round(DimSlider.Value, 2),
        Math.Round(FontScaleSlider.Value, 2),
        Math.Round(LineBoostSlider.Value, 2),
        Math.Round(PicturesSlider.Value, 2));

    private static Color Opaque(Color color) {
        return Color.FromRgb(color.R, color.G, color.B);
    }

    /// <summary>Puts a profile's values into the controls.</summary>
    private void Show(EyeProfile profile) {
        _loading = true;
        PagePicker.SelectedColor = profile.Page;
        TextPicker.SelectedColor = profile.Text;
        AccentPicker.SelectedColor = profile.Accent;
        WarmthSlider.Value = profile.Warmth;
        DimSlider.Value = profile.Dim;
        FontScaleSlider.Value = profile.FontScale;
        LineBoostSlider.Value = profile.LineBoost;
        PicturesSlider.Value = profile.ImageOpacity;
        _loading = false;
        UpdatePreview();
    }

    private void OnStartChanged(object sender, SelectionChangedEventArgs e) {
        if (!_loading && (StartCombo.SelectedItem is EyeProfile profile)) {
            Show(profile);
        }
    }

    private void OnAmountChanged(object sender, RoutedPropertyChangedEventArgs<double> e) {
        UpdatePreview();
    }

    /// <summary>Shows the sample page as the reader would draw it: colours warmed and dimmed, type enlarged, lines opened.</summary>
    private void UpdatePreview() {
        // The sliders report in while the window is still being put together.
        if (_loading || (PreviewPage is null) || (ContrastHint is null)) {
            return;
        }
        EyeProfile profile = Built;
        WarmthText.Text = Localizer.Format("Format_Percent", profile.Warmth);
        DimText.Text = Localizer.Format("Format_Percent", profile.Dim);
        FontScaleText.Text = Localizer.Format("Format_Percent", profile.FontScale);
        LineBoostText.Text = Localizer.Format("Format_Percent", profile.LineBoost);
        PicturesText.Text = Localizer.Format("Format_Percent", profile.ImageOpacity);

        Color page = ThemeManager.Filter(profile.Page, profile.Warmth, profile.Dim);
        Color text = ThemeManager.Filter(profile.Text, profile.Warmth, profile.Dim);
        Color accent = ThemeManager.Filter(profile.Accent, profile.Warmth, profile.Dim);
        SolidColorBrush ink = new(text);
        PreviewPage.Background = new SolidColorBrush(page);
        PreviewHeading.Foreground = ink;
        PreviewBody.Foreground = ink;
        PreviewLink.Foreground = new SolidColorBrush(accent);

        double size = _fontSize * profile.FontScale;
        PreviewHeading.FontSize = size * 1.3;
        PreviewBody.FontSize = size;
        PreviewBody.LineHeight = Math.Round(size * _lineSpacing * profile.LineBoost);
        // Dimming takes pictures down with the page, as it does in the reader.
        PreviewPicture.Opacity = profile.ImageOpacity * (1 - (0.4 * profile.Dim));

        double contrast = ThemeManager.Contrast(page, text);
        ContrastText.Text = Localizer.Format("Profile_Builder_Contrast", contrast);
        ContrastHint.Text = Localizer.Get(contrast switch {
            < 4.5 => "Profile_Builder_ContrastLow",
            < 7 => "Profile_Builder_ContrastFair",
            > 15 => "Profile_Builder_ContrastHarsh",
            _ => "Profile_Builder_ContrastGood"
        });
    }

    private void OnAcceptClick(object sender, RoutedEventArgs e) {
        Result = CustomEyeProfile.From(Built);
        DialogResult = true;
    }
}