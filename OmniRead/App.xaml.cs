using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

using Muzzle.Theme;

using OmniRead.Localization;

using MessageBox = Muzzle.Theme.Controls.MessageBox;

namespace OmniRead;

public partial class App : Application {
    /// <summary>Texts of the control library that this app words in its own way, and the string resource of each.</summary>
    private static readonly (string Name, string Key)[] ControlTexts = [
        ("PropertyGrid.Reset", "Settings_Reset"),
        ("PropertyGrid.SelectPrompt", "Settings_SelectPrompt"),
        ("PropertyGrid.DescriptionPrompt", "Settings_DescriptionPrompt")
    ];

    protected override void OnStartup(StartupEventArgs e) {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;
    }

    /// <summary>Gives the control library the app's typeface and language. Call once the resources are loaded.</summary>
    public void ConfigureControls() {
        // Message boxes, menus and tooltips are drawn by the library; they use the same typeface as the windows.
        MuzzleThemeManager.ApplyFontFamily(new FontFamily("Segoe UI Variable Text, Segoe UI"));

        // The library has its own translations. They are used only for a language this app is shown in too;
        // otherwise its buttons would be in one language and everything round them in another.
        CultureInfo culture = CultureInfo.CurrentUICulture;
        bool translated = Localizer.Languages.Any(language => language.Code == culture.TwoLetterISOLanguageName);
        MuzzleStrings.Culture = translated ? culture : null;

        // An entry in the app's own resources is found before the library's entry of the same key.
        foreach ((string name, string key) in ControlTexts) {
            Resources[MuzzleStrings.KeyPrefix + name] = Localizer.Get(key);
        }
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e) {
        MessageBox.Show(
            Localizer.Format("Error_Unexpected", e.Exception.Message),
            "OmniRead",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
        e.Handled = true;
    }
}