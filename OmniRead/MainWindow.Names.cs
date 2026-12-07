using System.Windows;
using System.Windows.Threading;

using OmniRead.Models;
using OmniRead.Services;

namespace OmniRead;

/// <summary>The recap shown on returning to a book, and the list of names met so far.</summary>
public partial class MainWindow {
    /// <summary>Reminds the reader where the book stood, once the window is at rest, if it has been left for a while.</summary>
    private void OfferRecap(Book book, DateTime lastOpened, int chapter, double fraction) {
        if (!_settings.ShowRecap || book.FixedLayout || !Recap.Due(lastOpened, DateTime.Now)) {
            return;
        }
        List<string> paragraphs = Recap.LastParagraphs(book, chapter, fraction);
        if (paragraphs.Count == 0) {
            return;
        }
        Annotation? latest = _annotations.MaxBy(static annotation => annotation.Created);
        string title = _shownTitle;
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => {
            if (ReferenceEquals(book, _book) && IsLoaded) {
                new RecapWindow(title, lastOpened, paragraphs, latest) { Owner = this }.ShowDialog();
            }
        });
    }

    /// <summary>Lists the names that recur in the book up to the place being read, and goes to the mention chosen.</summary>
    private async void OnNamesClick(object sender, RoutedEventArgs e) {
        if (_book is not Book book) {
            return;
        }
        // Nothing past the top of what is on screen is looked at, so the list cannot spoil what is ahead.
        int lastChapter = _chapterIndex;
        int lastBlock = _topBlock;
        List<FoundName> names = await Task.Run(() => {
            List<NameSource> sources = [];
            for (int c = 0; c <= lastChapter; c++) {
                Chapter chapter = book.Chapters[c];
                int end = (c == lastChapter) ? Math.Min(lastBlock, chapter.Blocks.Count - 1) : (chapter.Blocks.Count - 1);
                for (int b = 0; b <= end; b++) {
                    // Headings are set in capitals of their own and tell nothing about names.
                    if (chapter.Blocks[b] is ParagraphBlock paragraph) {
                        sources.Add(new NameSource(c, b, chapter.Title, paragraph.Text));
                    }
                    else if (chapter.Blocks[b] is ImageBlock { Text: PageText page }) {
                        sources.Add(new NameSource(c, b, chapter.Title, page.Text));
                    }
                }
            }
            return NameIndex.Build(sources);
        });
        if (!ReferenceEquals(book, _book)) {
            return;
        }
        NamesWindow window = new(names) { Owner = this };
        if ((window.ShowDialog() == true) && (window.Chosen is SearchHit hit)) {
            _pendingMatch = hit;
            ShowChapter(hit.ChapterIndex, 0, hit.BlockIndex, true, hit.Offset);
        }
    }
}