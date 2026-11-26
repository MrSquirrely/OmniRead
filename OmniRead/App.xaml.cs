using System.Windows;
using System.Windows.Threading;

using OmniRead.Localization;

using MessageBox = Muzzle.Theme.Controls.MessageBox;

namespace OmniRead;

public partial class App : Application {
    /// <summary>The control library's own texts that this app shows, and the string resource each one is taken from.</summary>
    private static readonly (string Name, string Key)[] ControlTexts = [
        ("Window.Minimize", "Window_Minimize"),
        ("Window.Maximize", "Window_Maximize"),
        ("Window.Restore", "Window_Restore"),
        ("Window.Close", "Piper_Close"),
        ("MessageBox.OK", "Dialog_OK"),
        ("MessageBox.Cancel", "Dialog_Cancel"),
        ("MessageBox.Yes", "Dialog_Yes"),
        ("MessageBox.No", "Dialog_No"),
        ("MessageBox.Information", "Dialog_Information"),
        ("MessageBox.Warning", "Dialog_Warning"),
        ("MessageBox.Error", "Dialog_Error"),
        ("MessageBox.Question", "Dialog_Question"),
        ("SearchBar.Clear", "Search_Clear"),
        ("SearchBar.ClearSearch", "Search_Clear"),
        ("PropertyGrid.Reset", "Settings_Reset"),
        ("PropertyGrid.SelectPrompt", "Settings_SelectPrompt"),
        ("PropertyGrid.DescriptionPrompt", "Settings_DescriptionPrompt")
    ];

    protected override void OnStartup(StartupEventArgs e) {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;
    }

    /// <summary>
    /// Puts the control library's texts into the reader's language. An entry in the app's own resources is found
    /// before the library's entry of the same key.
    /// </summary>
    public void TranslateControls() {
        foreach ((string name, string key) in ControlTexts) {
            Resources[Muzzle.Theme.MuzzleStrings.KeyPrefix + name] = Localizer.Get(key);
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