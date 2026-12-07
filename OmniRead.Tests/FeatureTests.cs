using System.IO;

using OmniRead.Models;
using OmniRead.Services;

using Xunit;

namespace OmniRead.Tests;

/// <summary>The parts of the newer features that can be checked without a window.</summary>
public sealed class FeatureTests {
    private static ParagraphBlock Paragraph(string text) {
        return new ParagraphBlock([new InlineRun(text)]);
    }

    private static Book BookOf(params string[][] chapters) {
        List<Chapter> all = [];
        foreach (string[] paragraphs in chapters) {
            Chapter chapter = new($"Chapter {all.Count + 1}");
            chapter.Blocks.AddRange(paragraphs.Select(Paragraph));
            all.Add(chapter);
        }
        return new Book { Title = "Test", FilePath = @"C:\Books\test.epub", Chapters = all, Toc = [] };
    }

    // ---------------------------------------------------------------- reading history

    [Fact]
    public void AYearsReadingIsAddedUpAndItsLongestStreakFound() {
        ReadingStats stats = new();
        foreach (string day in (string[])["2025-03-01", "2025-03-02", "2025-03-03", "2025-03-05", "2025-12-31", "2026-01-01"]) {
            stats.DailySeconds[day] = 600;
        }
        stats.DailySeconds["2025-03-04"] = 30;
        Assert.Equal((5 * 600) + 30, stats.SecondsIn(2025));
        Assert.Equal(3, stats.LongestStreak(2025, 300));
        // Without a goal any reading at all keeps the streak going.
        Assert.Equal(5, stats.LongestStreak(2025, 0));
        Assert.Contains(2025, stats.Years());
    }

    // ---------------------------------------------------------------- hyphenation

    [Fact]
    public void HyphenationPatternsAreLookedForFromTheExactLanguageToTheGeneralOne() {
        IReadOnlyList<string> german = Hyphenator.FilesFor("de-AT");
        Assert.Contains("hyph-de-1996.tex", german);
        Assert.Contains("hyph-en-us.tex", Hyphenator.FilesFor("en"));
        Assert.Contains("hyph-pt.tex", Hyphenator.FilesFor("pt_BR"));
    }

    [Theory]
    [InlineData("fr", "extraordinairement")]
    [InlineData("de-AT", "Silbentrennung")]
    [InlineData("it", "precipitevolissimevolmente")]
    [InlineData("pt-BR", "extraordinariamente")]
    [InlineData("nl", "woordafbreking")]
    [InlineData("es", "extraordinariamente")]
    public void LongWordsAreBrokenInEachLanguageThatHasPatterns(string language, string word) {
        Hyphenator? hyphenator = Hyphenator.For(language);
        Assert.NotNull(hyphenator);
        string broken = hyphenator.Hyphenate(word);
        Assert.Contains(Hyphenator.SoftHyphen, broken);
        Assert.Equal(word, broken.Replace(Hyphenator.SoftHyphen.ToString(), ""));
        // A break never leaves a single letter alone at either end.
        string[] parts = broken.Split(Hyphenator.SoftHyphen);
        Assert.True((parts[0].Length >= 2) && (parts[^1].Length >= 2), broken.Replace(Hyphenator.SoftHyphen, '-'));
    }

    // ---------------------------------------------------------------- vocabulary

    [Fact]
    public void ALookedUpWordIsKeptWithTheSentenceItStoodIn() {
        const string Text = "It was late. The lugubrious clerk sighed. Nobody answered.";
        Assert.Equal("The lugubrious clerk sighed.", VocabularyStore.SentenceAround(Text, Text.IndexOf("lugubrious", StringComparison.Ordinal)));
    }

    // ---------------------------------------------------------------- recap

    [Fact]
    public void TheRecapShowsTheParagraphsJustBeforeThePlaceLeftOff() {
        Book book = BookOf(["One one one.", "Two two two."], ["Three three.", "Four four four.", "Five five five.", "Six six six."]);
        // Half way through the second chapter: its first two paragraphs have been read, and one more comes from the chapter before.
        Assert.Equal(["Two two two.", "Three three.", "Four four four."], Recap.LastParagraphs(book, 1, 0.5));
        Assert.Empty(Recap.LastParagraphs(book, 0, 0));
    }

    [Fact]
    public void ARecapIsDueOnlyAfterAWeekAway() {
        DateTime now = new(2026, 6, 20);
        Assert.True(Recap.Due(now.AddDays(-8), now));
        Assert.False(Recap.Due(now.AddDays(-2), now));
        Assert.False(Recap.Due(default, now));
    }

    // ---------------------------------------------------------------- names

    [Fact]
    public void RecurringNamesAreFoundAndOrdinaryWordsAreNot() {
        List<NameSource> sources = [
            new(0, 0, "One", "When the rain stopped, Elinor walked to Barton with her sister."),
            new(0, 1, "One", "Nobody in Barton had seen Mr. Willoughby, and Elinor said so."),
            new(0, 2, "One", "When they met again in Barton it was Elinor who spoke to Willoughby first."),
            new(1, 0, "Two", "The rain came back. When it did, Willoughby left, and the house was quiet.")
        ];
        List<FoundName> names = NameIndex.Build(sources);
        Assert.Equal(["Barton", "Elinor", "Willoughby"], names.Select(static name => name.Name).Order());
        FoundName barton = names.Single(static name => name.Name == "Barton");
        Assert.True(barton.Place);
        Assert.Equal(3, barton.Mentions.Count);
        Assert.Equal((0, 0), (barton.Mentions[0].ChapterIndex, barton.Mentions[0].BlockIndex));
        Assert.False(names.Single(static name => name.Name == "Elinor").Place);
        // "When" opens three sentences but is an ordinary word elsewhere.
        Assert.DoesNotContain(names, static name => name.Name.StartsWith("When", StringComparison.Ordinal));
    }

    // ---------------------------------------------------------------- folder sync

    private static Annotation Mark(int block, DateTime created, string note = "") {
        return new Annotation { Kind = AnnotationKind.Highlight, BlockIndex = block, EndBlockIndex = block, EndOffset = 5, Created = created, Note = note };
    }

    [Fact]
    public void SyncKeepsTheLaterPlaceAndTheAnnotationsOfBothPcs() {
        DateTime monday = new(2026, 6, 1);
        SyncedBook here = new() { ChapterIndex = 2, Fraction = 0.1, Changed = monday, LastOpened = monday, SecondsRead = 100, Annotations = [Mark(1, monday)] };
        SyncedBook there = new() { ChapterIndex = 5, Fraction = 0.6, Changed = monday.AddDays(1), LastOpened = monday.AddDays(1), SecondsRead = 40, Annotations = [Mark(9, monday.AddHours(3))] };
        SyncedBook merged = FolderSync.Merge(here, there, monday.AddDays(2));
        Assert.Equal((5, 0.6), (merged.ChapterIndex, merged.Fraction));
        Assert.Equal(100, merged.SecondsRead);
        Assert.Equal([1, 9], merged.Annotations.Select(static annotation => annotation.BlockIndex));
        // Merging is the same whichever PC does it.
        SyncedBook other = FolderSync.Merge(there, here, monday.AddDays(2));
        Assert.Equal((merged.ChapterIndex, merged.Annotations.Count), (other.ChapterIndex, other.Annotations.Count));
    }

    [Fact]
    public void ARemovedHighlightStaysRemovedAndAnEditedNoteWins() {
        DateTime monday = new(2026, 6, 1);
        Annotation removed = Mark(1, monday);
        Annotation edited = Mark(2, monday, "new");
        edited.Modified = monday.AddDays(1);
        SyncedBook here = new() { Annotations = [edited], Deleted = { [FolderSync.Key(removed)] = monday.AddHours(1) } };
        SyncedBook there = new() { Annotations = [removed, Mark(2, monday, "old")] };
        SyncedBook merged = FolderSync.Merge(here, there, monday.AddDays(2));
        Annotation only = Assert.Single(merged.Annotations);
        Assert.Equal("new", only.Note);
        Assert.Single(merged.Deleted);
        // Removals are forgotten in the end, so the file does not grow for ever.
        Assert.Empty(FolderSync.Merge(here, there, monday.AddDays(400)).Deleted);
    }

    [Fact]
    public void BooksUnderTheUsersFolderAreMatchedAcrossUserNames() {
        string portable = FolderSync.ToPortable(@"C:\Users\ann\Books\a.epub", @"C:\Users\ann");
        Assert.Equal(@"~\Books\a.epub", portable);
        Assert.Equal(@"C:\Users\bob\Books\a.epub", FolderSync.FromPortable(portable, @"C:\Users\bob"));
        Assert.Equal(@"D:\Books\a.epub", FolderSync.ToPortable(@"D:\Books\a.epub", @"C:\Users\ann"));
    }

    // ---------------------------------------------------------------- Kindle and Calibre

    private const string Clippings = """
        Sense and Sensibility (Austen, Jane)
        - Your Highlight on page 12 | Location 180-182 | Added on Monday, 3 March 2025 10:15:32

        The family of Dashwood had long been settled in Sussex.
        ==========
        Sense and Sensibility (Austen, Jane)
        - Your Note on page 12 | Location 182 | Added on Monday, 3 March 2025 10:16:02

        the famous opening
        ==========
        Sense and Sensibility (Austen, Jane)
        - Your Bookmark on page 40 | Location 600 | Added on Tuesday, 4 March 2025 08:00:00


        ==========
        Sense and Sensibility (Austen, Jane)
        - Your Highlight on page 12 | Location 180-182 | Added on Monday, 3 March 2025 10:15:32

        The family of Dashwood had long been settled in Sussex.
        ==========

        """;

    [Fact]
    public void KindleClippingsGiveEachHighlightOnceWithItsNote() {
        Clipping clipping = Assert.Single(KindleClippings.Parse(Clippings));
        Assert.Equal(("Sense and Sensibility", "Austen, Jane"), (clipping.Title, clipping.Author));
        Assert.Equal((180, 182), (clipping.LocationStart, clipping.LocationEnd));
        Assert.Equal(new DateTime(2025, 3, 3, 10, 15, 32), clipping.Added);
        Assert.Equal("the famous opening", clipping.Note);
    }

    [Fact]
    public void AKindleTitleIsMatchedToTheBookDespiteSubtitlesAndNameOrder() {
        Assert.True(KindleClippings.SameBook("Sense and Sensibility", "Austen, Jane", "Sense and Sensibility: A Novel", "Jane Austen"));
        Assert.False(KindleClippings.SameBook("Sense and Sensibility", "Austen, Jane", "Sense and Sensibility", "Joanna Trollope"));
        Assert.False(KindleClippings.SameBook("Emma", "Austen, Jane", "Emma Brown", "Jane Austen"));
    }

    [Fact]
    public void AHighlightIsFoundInTheBookWhateverItsQuotesAndSpacing() {
        List<IReadOnlyList<string?>> chapters = [
            ["Chapter One", null, "She said, “I  can’t go on.” Then she did."],
            ["It ended here.", "And began again at once.", "Quite so."]
        ];
        Assert.Equal(new PassagePlace(0, 2, 10, 2, 27), KindleClippings.Locate(chapters, "\"I can't go on.\""));
        // A passage that runs from the end of one paragraph into the next.
        Assert.Equal(new PassagePlace(1, 0, 3, 1, 9), KindleClippings.Locate(chapters, "ended here. And began"));
        Assert.Null(KindleClippings.Locate(chapters, "Not in the book"));
    }

    [Fact]
    public void CalibreDetailsGiveTitleAuthorsAndSeriesNumber() {
        string file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".opf");
        File.WriteAllText(file, """
            <?xml version='1.0' encoding='utf-8'?>
            <package xmlns="http://www.idpf.org/2007/opf" version="2.0">
              <metadata xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:opf="http://www.idpf.org/2007/opf">
                <dc:title>The Two Towers</dc:title>
                <dc:creator opf:role="aut">J. R. R. Tolkien</dc:creator>
                <meta name="calibre:series" content="The Lord of the Rings"/>
                <meta name="calibre:series_index" content="2.0"/>
              </metadata>
            </package>
            """);
        try {
            Assert.Equal(("The Two Towers", "J. R. R. Tolkien", 2.0), CalibreLibrary.ReadDetails(file));
        }
        finally {
            File.Delete(file);
        }
    }
}