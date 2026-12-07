using OmniRead.Models;

namespace OmniRead.Services;

/// <summary>What to remind the reader of when a book is opened again after a long while.</summary>
public static class Recap {
    /// <summary>A book left alone for this long is opened with a reminder of where it stood.</summary>
    public static readonly TimeSpan Away = TimeSpan.FromDays(7);

    public static bool Due(DateTime lastOpened, DateTime now) {
        return (lastOpened != default) && ((now - lastOpened) >= Away);
    }

    /// <summary>
    /// The last paragraphs before a place in the book, oldest first. The place is a chapter and the share of
    /// it already read; when the chapter has only just begun, the paragraphs come from the one before.
    /// </summary>
    public static List<string> LastParagraphs(Book book, int chapterIndex, double fraction, int count = 3) {
        List<string> found = [];
        if ((chapterIndex < 0) || (chapterIndex >= book.Chapters.Count)) {
            return found;
        }
        List<ContentBlock> blocks = book.Chapters[chapterIndex].Blocks;
        int total = blocks.Sum(static block => Length(block));
        double limit = Math.Clamp(fraction, 0, 1) * total;
        int before = 0;
        int last = -1;
        for (int i = 0; i < blocks.Count; i++) {
            // A paragraph counts as read once the place is past its first line.
            if (before >= limit) {
                break;
            }
            last = i;
            before += Length(blocks[i]);
        }
        for (int chapter = chapterIndex; (chapter >= 0) && (found.Count < count); chapter--) {
            List<ContentBlock> source = book.Chapters[chapter].Blocks;
            for (int i = (chapter == chapterIndex) ? last : (source.Count - 1); (i >= 0) && (found.Count < count); i--) {
                if ((source[i] is ParagraphBlock paragraph) && paragraph.Text.Any(char.IsLetterOrDigit)) {
                    found.Add(paragraph.Text.Trim());
                }
            }
        }
        found.Reverse();
        return found;
    }

    private static int Length(ContentBlock block) {
        return block switch {
            ParagraphBlock paragraph => paragraph.Text.Length,
            HeadingBlock heading => heading.Text.Length,
            _ => 0
        };
    }
}