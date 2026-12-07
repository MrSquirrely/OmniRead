using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OmniRead.Services;

/// <summary>What is kept in step for one book: where the reader is, and the bookmarks and highlights.</summary>
public sealed class SyncedBook {
    public string Title { get; set; } = "";

    public int ChapterIndex { get; set; }

    public double Fraction { get; set; }

    public double Progress { get; set; }

    public DateTime LastOpened { get; set; }

    /// <summary>When the place in the book last moved; the later of two places wins.</summary>
    public DateTime Changed { get; set; }

    public bool Finished { get; set; }

    public double SecondsRead { get; set; }

    public DateTime? Started { get; set; }

    public DateTime? FinishedOn { get; set; }

    public List<Annotation> Annotations { get; set; } = [];

    /// <summary>Bookmarks and highlights that were removed, and when, so that they do not come back from the other PC.</summary>
    public Dictionary<string, DateTime> Deleted { get; set; } = [];
}

/// <summary>The file in the shared folder.</summary>
public sealed class SyncFile {
    public int Format { get; set; } = 1;

    public Dictionary<string, SyncedBook> Books { get; set; } = [];
}

/// <summary>What a sync did.</summary>
public sealed record SyncOutcome(bool Done, string? Error, IReadOnlySet<string> MovedBooks);

/// <summary>
/// Keeps reading positions, bookmarks, highlights and notes in step between PCs through a folder that
/// OneDrive, Dropbox or the like copies between them. There is no server: each PC merges what it has with the
/// file in the folder and writes the result back. Books are matched by their path, with the user's own
/// folder written as "~" so that different user names do not matter.
/// </summary>
public static class FolderSync {
    public const string FileName = "OmniRead.sync.json";

    private const string Home = "~\\";
    private static readonly TimeSpan KeepDeleted = TimeSpan.FromDays(180);

    private static readonly JsonSerializerOptions Options = new() {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static Dictionary<string, Dictionary<string, DateTime>>? _deleted;

    private static string Profile => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private static string DeletedPath => Path.Combine(SettingsStore.DataFolder, "sync-deleted.json");

    /// <summary>What tells one bookmark or highlight from another on every PC: its kind, its place and when it was made.</summary>
    public static string Key(Annotation annotation) {
        return FormattableString.Invariant(
            $"{(int)annotation.Kind}|{annotation.ChapterIndex}|{annotation.BlockIndex}|{annotation.Offset}|{annotation.EndBlockIndex}|{annotation.EndOffset}|{annotation.Created.Ticks}");
    }

    /// <summary>A path as it is written in the shared file.</summary>
    public static string ToPortable(string path, string profile) {
        string prefix = profile.TrimEnd('\\') + "\\";
        return ((profile.Length > 0) && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) ? Home + path[prefix.Length..] : path;
    }

    /// <summary>A path from the shared file as it is on this PC.</summary>
    public static string FromPortable(string path, string profile) {
        return path.StartsWith(Home, StringComparison.Ordinal) ? Path.Combine(profile, path[Home.Length..]) : path;
    }

    /// <summary>Remembers that a bookmark or highlight was removed, so the next sync removes it everywhere.</summary>
    public static void NoteDeleted(string bookPath, Annotation annotation) {
        Dictionary<string, Dictionary<string, DateTime>> all = LoadDeleted();
        if (!all.TryGetValue(bookPath, out Dictionary<string, DateTime>? book)) {
            book = [];
            all[bookPath] = book;
        }
        book[Key(annotation)] = DateTime.Now;
        SaveDeleted();
    }

    /// <summary>
    /// Brings two records of the same book together. Neither is changed. The place read to is the one that
    /// moved last; bookmarks and highlights are those of both, less the ones removed on either side, and of
    /// two versions of the same one the later edit is kept.
    /// </summary>
    public static SyncedBook Merge(SyncedBook? first, SyncedBook? second, DateTime now) {
        SyncedBook a = first ?? new SyncedBook();
        SyncedBook b = second ?? new SyncedBook();
        SyncedBook place = (b.Changed > a.Changed) ? b : a;
        SyncedBook merged = new() {
            Title = (place.Title.Length > 0) ? place.Title : ((a.Title.Length > 0) ? a.Title : b.Title),
            ChapterIndex = place.ChapterIndex,
            Fraction = place.Fraction,
            Progress = place.Progress,
            Changed = place.Changed,
            LastOpened = (a.LastOpened > b.LastOpened) ? a.LastOpened : b.LastOpened,
            Finished = a.Finished || b.Finished,
            // Time read on both PCs cannot be told apart from the same time counted twice, so the larger stands.
            SecondsRead = Math.Max(a.SecondsRead, b.SecondsRead),
            Started = Earlier(a.Started, b.Started),
            FinishedOn = Earlier(a.FinishedOn, b.FinishedOn)
        };
        foreach ((string key, DateTime when) in a.Deleted.Concat(b.Deleted)) {
            if (((now - when) < KeepDeleted) && (!merged.Deleted.TryGetValue(key, out DateTime known) || (when > known))) {
                merged.Deleted[key] = when;
            }
        }
        Dictionary<string, Annotation> kept = [];
        foreach (Annotation annotation in a.Annotations.Concat(b.Annotations)) {
            string key = Key(annotation);
            if (merged.Deleted.TryGetValue(key, out DateTime removed) && (removed >= Stamp(annotation))) {
                continue;
            }
            if (!kept.TryGetValue(key, out Annotation? other) || (Stamp(annotation) > Stamp(other))) {
                kept[key] = annotation;
            }
        }
        merged.Annotations = [.. kept.Values
            .OrderBy(static annotation => annotation.ChapterIndex)
            .ThenBy(static annotation => annotation.BlockIndex)
            .ThenBy(static annotation => annotation.Offset)
            .ThenBy(static annotation => annotation.Created)];
        return merged;
    }

    /// <summary>
    /// Merges this PC's positions and annotations with the file in the folder, and writes both. The caller
    /// saves the settings afterwards. <see cref="SyncOutcome.MovedBooks"/> names the books whose place on this
    /// PC was replaced by a later one from elsewhere.
    /// </summary>
    public static SyncOutcome Run(ReaderSettings settings, string folder, DateTime now) {
        HashSet<string> moved = new(StringComparer.OrdinalIgnoreCase);
        if (SettingsStore.Frozen) {
            return new SyncOutcome(false, null, moved);
        }
        string file = Path.Combine(folder, FileName);
        string profile = Profile;
        SyncFile remote;
        try {
            if (!Directory.Exists(folder)) {
                throw new DirectoryNotFoundException(folder);
            }
            remote = File.Exists(file)
                ? JsonSerializer.Deserialize<SyncFile>(File.ReadAllText(file), Options) ?? new SyncFile()
                : new SyncFile();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) {
            // A file that cannot be read is left alone: writing over it could lose the other PC's work.
            return new SyncOutcome(false, ex.Message, moved);
        }

        Dictionary<string, SyncedBook> theirs = new(remote.Books, StringComparer.OrdinalIgnoreCase);
        Dictionary<string, Dictionary<string, DateTime>> deleted = LoadDeleted();
        Dictionary<string, RecentBook> recents = new(StringComparer.OrdinalIgnoreCase);
        foreach (RecentBook recent in settings.Recent) {
            recents.TryAdd(recent.Path, recent);
        }
        HashSet<string> local = new(recents.Keys, StringComparer.OrdinalIgnoreCase);
        local.UnionWith(AnnotationStore.Paths());
        local.UnionWith(deleted.Keys);

        SyncFile result = new();
        foreach (string path in local) {
            string key = ToPortable(path, profile);
            SyncedBook mine = Local(recents.GetValueOrDefault(path), AnnotationStore.ForBook(path), deleted.GetValueOrDefault(path));
            theirs.Remove(key, out SyncedBook? other);
            SyncedBook merged = Merge(mine, other, now);
            result.Books[key] = merged;
            if (Apply(settings, path, recents.GetValueOrDefault(path), merged, deleted)) {
                moved.Add(path);
            }
        }
        foreach ((string key, SyncedBook book) in theirs) {
            // Books this PC has not opened: taken up if the file is here, and passed on untouched either way.
            result.Books[key] = Merge(book, null, now);
            string path = FromPortable(key, profile);
            if (File.Exists(path)) {
                Apply(settings, path, null, result.Books[key], deleted);
            }
        }

        try {
            string temporary = file + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(result, Options), new UTF8Encoding(false));
            File.Move(temporary, file, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return new SyncOutcome(false, ex.Message, moved);
        }
        AnnotationStore.Save();
        SaveDeleted();
        return new SyncOutcome(true, null, moved);
    }

    private static SyncedBook Local(RecentBook? recent, List<Annotation> annotations, Dictionary<string, DateTime>? deleted) {
        SyncedBook book = new() { Annotations = [.. annotations], Deleted = new Dictionary<string, DateTime>(deleted ?? []) };
        if (recent is not null) {
            book.Title = recent.Title;
            book.ChapterIndex = recent.ChapterIndex;
            book.Fraction = recent.Fraction;
            book.Progress = recent.Progress;
            book.LastOpened = recent.LastOpened;
            book.Changed = recent.Changed ?? recent.LastOpened;
            book.Finished = recent.Finished;
            book.SecondsRead = recent.SecondsRead;
            book.Started = recent.Started;
            book.FinishedOn = recent.FinishedOn;
        }
        return book;
    }

    /// <summary>Takes the merged record into this PC's own. Returns true when the place in an already known book moved.</summary>
    private static bool Apply(ReaderSettings settings, string path, RecentBook? recent, SyncedBook merged, Dictionary<string, Dictionary<string, DateTime>> deleted) {
        bool moved = false;
        if ((recent is null) && (merged.LastOpened != default)) {
            recent = new RecentBook { Path = path };
            settings.Recent.Add(recent);
        }
        else if (recent is not null) {
            moved = (recent.ChapterIndex != merged.ChapterIndex) || (Math.Abs(recent.Fraction - merged.Fraction) > 1e-9);
        }
        if (recent is not null) {
            recent.Title = (merged.Title.Length > 0) ? merged.Title : recent.Title;
            recent.ChapterIndex = merged.ChapterIndex;
            recent.Fraction = merged.Fraction;
            recent.Progress = merged.Progress;
            recent.LastOpened = merged.LastOpened;
            recent.Changed = merged.Changed;
            recent.Finished = merged.Finished;
            recent.SecondsRead = merged.SecondsRead;
            recent.Started = merged.Started;
            recent.FinishedOn = merged.FinishedOn;
        }
        // The list is the one an open book is showing, so it is refilled rather than replaced.
        List<Annotation> annotations = AnnotationStore.ForBook(path);
        annotations.Clear();
        annotations.AddRange(merged.Annotations);
        if (merged.Deleted.Count > 0) {
            deleted[path] = new Dictionary<string, DateTime>(merged.Deleted);
        }
        else {
            deleted.Remove(path);
        }
        return moved;
    }

    private static DateTime Stamp(Annotation annotation) {
        return (annotation.Modified is DateTime modified) && (modified > annotation.Created) ? modified : annotation.Created;
    }

    private static DateTime? Earlier(DateTime? a, DateTime? b) {
        return (a is null) ? b : ((b is null) || (a <= b)) ? a : b;
    }

    private static Dictionary<string, Dictionary<string, DateTime>> LoadDeleted() {
        if (_deleted is not null) {
            return _deleted;
        }
        Dictionary<string, Dictionary<string, DateTime>>? loaded = null;
        try {
            if (File.Exists(DeletedPath)) {
                loaded = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, DateTime>>>(File.ReadAllText(DeletedPath), Options);
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) {
            // Without the list a removed bookmark may come back once; nothing worse.
        }
        _deleted = new Dictionary<string, Dictionary<string, DateTime>>(loaded ?? [], StringComparer.OrdinalIgnoreCase);
        return _deleted;
    }

    private static void SaveDeleted() {
        if ((_deleted is null) || SettingsStore.Frozen) {
            return;
        }
        try {
            Directory.CreateDirectory(SettingsStore.DataFolder);
            File.WriteAllText(DeletedPath, JsonSerializer.Serialize(_deleted, Options));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // Tried again at the next removal or sync.
        }
    }
}