using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

using Microsoft.Win32;

using OmniRead.Localization;
using OmniRead.Services;

using MessageBox = Muzzle.Theme.Controls.MessageBox;

namespace OmniRead;

/// <summary>Keeping positions and annotations in step with other PCs through a shared folder.</summary>
public partial class MainWindow {
    /// <summary>
    /// Merges with the shared folder, if one is set. Done when the app starts and closes and when a book is
    /// left, so each PC takes up where the other stopped. With <paramref name="follow"/> an open book whose
    /// place was moved from elsewhere is shown at its new place.
    /// </summary>
    private SyncOutcome? SyncNow(bool follow) {
        if (string.IsNullOrWhiteSpace(_settings.SyncFolder)) {
            return null;
        }
        SaveProgress();
        SyncOutcome outcome = FolderSync.Run(_settings, _settings.SyncFolder, DateTime.Now);
        if (!outcome.Done) {
            return outcome;
        }
        SettingsStore.Save(_settings);
        if (_book is not null) {
            RefreshAnnotations();
            if (follow && outcome.MovedBooks.Contains(_book.FilePath) && (_recent is not null)) {
                ShowChapter(_recent.ChapterIndex, _recent.Fraction);
            }
            else if (_shown) {
                ShowMarkedPassages();
            }
        }
        return outcome;
    }

    /// <summary>Opens a menu for choosing the shared folder, syncing now, and turning sync off.</summary>
    private void OnSyncClick(object sender, RoutedEventArgs e) {
        ContextMenu menu = new() { PlacementTarget = (UIElement)sender, Placement = PlacementMode.Top };
        bool on = !string.IsNullOrWhiteSpace(_settings.SyncFolder);
        if (on) {
            menu.Items.Add(new MenuItem { Header = _settings.SyncFolder, IsEnabled = false });
            MenuItem now = new() { Header = Localizer.Get("Sync_Now") };
            now.Click += (_, _) => SyncAndReport();
            menu.Items.Add(now);
        }
        MenuItem choose = new() { Header = Localizer.Get(on ? "Sync_ChangeFolder" : "Sync_ChooseFolder") };
        choose.Click += (_, _) => ChooseSyncFolder();
        menu.Items.Add(choose);
        if (on) {
            MenuItem stop = new() { Header = Localizer.Get("Sync_Stop") };
            stop.Click += (_, _) => {
                _settings.SyncFolder = "";
                ScheduleSave();
            };
            menu.Items.Add(stop);
        }
        menu.IsOpen = true;
    }

    private void ChooseSyncFolder() {
        OpenFolderDialog dialog = new() { Title = Localizer.Get("Sync_ChooseTitle") };
        if (Directory.Exists(_settings.SyncFolder)) {
            dialog.InitialDirectory = _settings.SyncFolder;
        }
        if (dialog.ShowDialog(this) != true) {
            return;
        }
        _settings.SyncFolder = dialog.FolderName;
        SyncAndReport();
    }

    private void SyncAndReport() {
        SyncOutcome? outcome = SyncNow(true);
        if (outcome is null) {
            return;
        }
        if (WelcomePanel.Visibility == Visibility.Visible) {
            RefreshRecent();
        }
        MessageBox.Show(
            this,
            outcome.Done ? Localizer.Format("Sync_Done", _settings.SyncFolder) : Localizer.Format("Sync_Failed", outcome.Error ?? ""),
            "OmniRead",
            MessageBoxButton.OK,
            outcome.Done ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }
}