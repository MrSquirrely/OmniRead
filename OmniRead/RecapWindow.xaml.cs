using System.Windows;
using System.Windows.Media;

using Muzzle.Theme.Controls;

using OmniRead.Localization;
using OmniRead.Services;

namespace OmniRead;

/// <summary>Shown when a book is opened again after a long while: the last paragraphs read and the latest highlight or bookmark.</summary>
public partial class RecapWindow : MuzzleWindow {
    public RecapWindow(string title, DateTime lastRead, IReadOnlyList<string> paragraphs, Annotation? latest) {
        InitializeComponent();
        BookTitle.Text = title;
        LastRead.Text = Localizer.Format("Recap_LastRead", lastRead.ToString("D"));
        Paragraphs.ItemsSource = paragraphs;
        if (latest is null) {
            NotePanel.Visibility = Visibility.Collapsed;
            return;
        }
        NoteHeading.Text = Localizer.Get((latest.Kind == AnnotationKind.Highlight) ? "Recap_Highlight" : "Recap_Bookmark");
        NoteBorder.BorderBrush = latest.Tint ?? (Brush)FindResource("AccentBrush");
        NoteText.Text = latest.Text;
        NoteComment.Text = latest.Note;
        NoteComment.Visibility = string.IsNullOrWhiteSpace(latest.Note) ? Visibility.Collapsed : Visibility.Visible;
        NoteWhere.Text = latest.Where;
        NoteWhere.Visibility = string.IsNullOrWhiteSpace(latest.Where) ? Visibility.Collapsed : Visibility.Visible;
    }
}