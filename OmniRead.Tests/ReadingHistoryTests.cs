using System.Text.Json;

using OmniRead.Services;

using Xunit;

namespace OmniRead.Tests;

/// <summary>The reading history: every book keeps its place, and only the "recently read" shelf is cut short.</summary>
public sealed class ReadingHistoryTests {
    private static List<RecentBook> History(int count) {
        DateTime start = new(2026, 1, 1);
        return [.. Enumerable.Range(0, count).Select(index => new RecentBook {
            Path = $@"C:\Books\{index}.epub",
            ChapterIndex = index,
            Fraction = 0.5,
            LastOpened = start.AddDays(index)
        })];
    }

    [Fact]
    public void TheRecentShelfShowsOnlyTheLatestBooksNewestFirst() {
        IReadOnlyList<RecentBook> shelf = Library.LatestRead(History(40));
        Assert.Equal(Library.MaxRecentShelf, shelf.Count);
        Assert.Equal(@"C:\Books\39.epub", shelf[0].Path);
        Assert.Equal(@"C:\Books\28.epub", shelf[^1].Path);
    }

    [Fact]
    public void ALongHistoryKeepsEveryBooksPlaceInTheSettingsFile() {
        ReaderSettings settings = new() { Recent = History(40) };
        ReaderSettings? loaded = JsonSerializer.Deserialize<ReaderSettings>(JsonSerializer.Serialize(settings));
        Assert.NotNull(loaded);
        Assert.Equal(40, loaded.Recent.Count);
        Assert.Equal(3, loaded.Recent.Single(static book => book.Path == @"C:\Books\3.epub").ChapterIndex);
    }
}