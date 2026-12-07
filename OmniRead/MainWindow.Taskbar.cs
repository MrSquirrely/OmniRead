using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Shell;

using Microsoft.Win32;

using OmniRead.Localization;
using OmniRead.Services;

namespace OmniRead;

/// <summary>
/// What the taskbar shows for the reader: the books read most recently, in the menu that opens on a right-click,
/// and buttons to turn the page under the window's thumbnail.
/// </summary>
public partial class MainWindow {
    private const int JumpListBooks = 10;

    private ThumbButtonInfo? _previousPageThumb;
    private ThumbButtonInfo? _nextPageThumb;

    private void InitializeTaskbar() {
        Brush glyph = TaskbarIsLight() ? Brushes.Black : Brushes.White;
        _previousPageThumb = new ThumbButtonInfo {
            Description = Localizer.Get("Taskbar_PreviousPage"),
            ImageSource = Chevron("M 10,3 L 5,8 L 10,13", glyph),
            IsEnabled = false
        };
        _nextPageThumb = new ThumbButtonInfo {
            Description = Localizer.Get("Taskbar_NextPage"),
            ImageSource = Chevron("M 6,3 L 11,8 L 6,13", glyph),
            IsEnabled = false
        };
        _previousPageThumb.Click += (_, _) => PreviousPage();
        _nextPageThumb.Click += (_, _) => NextPage();
        TaskbarItemInfo = new TaskbarItemInfo { ThumbButtonInfos = [_previousPageThumb, _nextPageThumb] };
        UpdateJumpList();
    }

    /// <summary>The page buttons work only while a book is open.</summary>
    private void UpdateThumbButtons() {
        bool reading = (_book is not null) && _shown;
        _previousPageThumb?.IsEnabled = reading;
        _nextPageThumb?.IsEnabled = reading;
    }

    /// <summary>Lists the books read last in the taskbar menu; choosing one starts the reader with that book.</summary>
    private void UpdateJumpList() {
        if (Environment.ProcessPath is not string program) {
            return;
        }
        JumpList list = new() { ShowRecentCategory = false, ShowFrequentCategory = false };
        IEnumerable<RecentBook> books = _settings.Recent
            .OrderByDescending(static recent => recent.LastOpened)
            .Where(static recent => File.Exists(recent.Path))
            .Take(JumpListBooks);
        foreach (RecentBook recent in books) {
            string title = string.IsNullOrWhiteSpace(recent.Title) ? Path.GetFileNameWithoutExtension(recent.Path) : recent.Title;
            list.JumpItems.Add(new JumpTask {
                Title = title,
                Description = recent.Path,
                CustomCategory = Localizer.Get("Taskbar_Recent"),
                ApplicationPath = program,
                Arguments = $"\"{recent.Path}\"",
                IconResourcePath = program
            });
        }
        try {
            JumpList.SetJumpList(Application.Current, list);
            list.Apply();
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) {
            // The taskbar menu is a convenience; where the shell refuses it, the library still has the books.
        }
    }

    private static DrawingImage Chevron(string path, Brush brush) {
        Pen pen = new(brush, 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        DrawingGroup drawing = new();
        // An invisible square keeps the arrow at its size in the middle of the button.
        drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
        drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse(path)));
        DrawingImage image = new(drawing);
        image.Freeze();
        return image;
    }

    /// <summary>Whether Windows draws the taskbar light, which is where the page buttons appear.</summary>
    private static bool TaskbarIsLight() {
        try {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is int light && (light != 0);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) {
            return false;
        }
    }
}