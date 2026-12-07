using System.Windows;

using OmniRead.Models;
using OmniRead.Rendering;

namespace OmniRead;

/// <summary>
/// Reading the words behind pages that are pictures (PDF), in the background once the book is open, so they
/// can be searched, selected, highlighted and read aloud.
/// </summary>
public partial class MainWindow {
    private Book? _pageTextBook;
    private Task?[]? _pageTextTasks;

    /// <summary>True while some pages of the open book have yet to be read.</summary>
    private bool PageTextPending => ReferenceEquals(_pageTextBook, _book)
        && (_pageTextTasks is Task?[] tasks)
        && Array.Exists(tasks, static task => task is not { IsCompleted: true });

    private void StartPageText(Book book) {
        _pageTextBook = book;
        _pageTextTasks = (book.PageTextSource is null) ? null : new Task?[book.Chapters.Count];
        if (_pageTextTasks is not null) {
            _ = ReadAllPageTextAsync(book);
        }
    }

    /// <summary>Reads one page's words if nobody has yet; completes when they are in place.</summary>
    private Task EnsurePageTextAsync(Book book, int index) {
        if (!ReferenceEquals(book, _pageTextBook) || (_pageTextTasks is not Task?[] tasks) || (index < 0) || (index >= tasks.Length)) {
            return Task.CompletedTask;
        }
        return tasks[index] ??= ReadPageTextAsync(book, index);
    }

    private async Task ReadPageTextAsync(Book book, int index) {
        if ((book.Chapters[index].Blocks is not [ImageBlock image, ..]) || (book.PageTextSource is null)) {
            return;
        }
        PageText? text;
        try {
            text = await book.PageTextSource(index);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) {
            return;
        }
        if (text is null) {
            return;
        }
        image.Text = text;
        if (ReferenceEquals(book, _book) && (index == _chapterIndex) && _shown) {
            // The page is on screen: its words are laid over the picture that is already there.
            PostToReader(new Dictionary<string, object?> {
                ["t"] = "pagetext",
                ["id"] = _showId,
                ["b"] = 0,
                ["html"] = ChapterHtml.TextLayer(text),
                ["marked"] = MarkedPassages()
            });
        }
    }

    /// <summary>Reads every page, the ones nearest the page being read first.</summary>
    private async Task ReadAllPageTextAsync(Book book) {
        Task?[] tasks = _pageTextTasks!;
        while (ReferenceEquals(book, _book)) {
            int next = -1;
            for (int distance = 0; (distance < tasks.Length) && (next < 0); distance++) {
                int ahead = _chapterIndex + distance;
                int behind = _chapterIndex - distance;
                if ((ahead < tasks.Length) && (tasks[ahead] is null)) {
                    next = ahead;
                }
                else if ((behind >= 0) && (tasks[behind] is null)) {
                    next = behind;
                }
            }
            if (next < 0) {
                break;
            }
            await EnsurePageTextAsync(book, next);
        }
        if (ReferenceEquals(book, _book)) {
            // Tasks started elsewhere (the narrator waiting for a page) may still be running.
            await Task.WhenAll(tasks.OfType<Task>());
        }
        if (ReferenceEquals(book, _book) && (SearchPanel.Visibility == Visibility.Visible) && (SearchBox.Text.Trim().Length >= 2)) {
            // A search made while the pages were being read missed the ones not read yet.
            RunSearch();
        }
    }
}