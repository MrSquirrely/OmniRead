using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OmniRead.Services;

public enum ClippingKind {
    Highlight,
    Note,
    Bookmark
}

/// <summary>One entry of a Kindle's "My Clippings.txt".</summary>
public sealed record Clipping(string Title, string Author, ClippingKind Kind, int? LocationStart, int? LocationEnd, DateTime? Added, string Text) {
    /// <summary>For a highlight: the note the reader wrote at the same place, if any.</summary>
    public string Note { get; init; } = "";
}

/// <summary>Where a passage lies in a chapter: from a character of one block to a character of the same or a later one.</summary>
public readonly record struct PassagePlace(int ChapterIndex, int BlockIndex, int Offset, int EndBlockIndex, int EndOffset);

/// <summary>
/// Reads the highlights and notes a Kindle keeps in "My Clippings.txt", and finds the highlighted passages in
/// the text of a book, since a Kindle's "locations" mean nothing outside a Kindle.
/// </summary>
public static partial class KindleClippings {
    private const string Separator = "==========";

    private static readonly string[] BookmarkWords = ["bookmark", "marcador", "lesezeichen", "signet", "segnalibro"];
    private static readonly string[] NoteWords = ["note", "nota", "notiz"];
    private static readonly CultureInfo[] DateCultures = [
        CultureInfo.GetCultureInfo("en-US"), CultureInfo.GetCultureInfo("en-GB"), CultureInfo.CurrentCulture, CultureInfo.InvariantCulture
    ];

    [GeneratedRegex(@"(\d+)(?:\s*-\s*(\d+))?")]
    private static partial Regex Numbers();

    [GeneratedRegex(@"^(.*)\(([^()]*)\)\s*$", RegexOptions.Singleline)]
    private static partial Regex TitleAndAuthor();

    /// <summary>
    /// The highlights in the file, each with the note written at the same place. Notes without a highlight,
    /// bookmarks and repeated entries are left out.
    /// </summary>
    public static List<Clipping> Parse(string content) {
        List<Clipping> all = [];
        foreach (string entry in content.Replace("\r\n", "\n").Split(Separator, StringSplitOptions.RemoveEmptyEntries)) {
            string[] lines = entry.Trim('\n', '﻿', ' ').Split('\n');
            if ((lines.Length < 2) || !lines[1].TrimStart().StartsWith('-')) {
                continue;
            }
            string heading = lines[0].Trim('﻿', ' ', '\t');
            Match match = TitleAndAuthor().Match(heading);
            string title = match.Success ? match.Groups[1].Value.Trim() : heading;
            string author = match.Success ? match.Groups[2].Value.Trim() : "";
            string[] parts = lines[1].Split('|');
            string what = parts[0].ToLowerInvariant();
            ClippingKind kind = BookmarkWords.Any(what.Contains) ? ClippingKind.Bookmark
                : NoteWords.Any(what.Contains) ? ClippingKind.Note
                : ClippingKind.Highlight;
            // The location is the last number, or pair of numbers, before the date.
            string places = (parts.Length > 1) ? string.Join('|', parts[..^1]) : parts[0];
            Match? location = Numbers().Matches(places).LastOrDefault();
            int? start = (location is not null) ? int.Parse(location.Groups[1].Value, CultureInfo.InvariantCulture) : null;
            int? end = (location is { Groups: [_, _, { Success: true } last] }) ? int.Parse(last.Value, CultureInfo.InvariantCulture) : start;
            string text = string.Join('\n', lines.Skip(2)).Trim();
            if (title.Length > 0) {
                all.Add(new Clipping(title, author, kind, start, end, (parts.Length > 1) ? ParseDate(parts[^1]) : null, text));
            }
        }

        List<Clipping> highlights = [];
        HashSet<(string, string)> seen = [];
        foreach (Clipping clipping in all.Where(static clipping => (clipping.Kind == ClippingKind.Highlight) && (clipping.Text.Length > 0))) {
            if (!seen.Add((clipping.Title, clipping.Text))) {
                continue;
            }
            // A note is filed at one location, inside (or at the end of) the highlight it belongs to.
            Clipping? note = all.LastOrDefault(other => (other.Kind == ClippingKind.Note)
                && (other.Text.Length > 0)
                && (other.Title == clipping.Title)
                && (other.LocationStart is int at)
                && (clipping.LocationStart is int from)
                && (at >= from)
                && (at <= (clipping.LocationEnd ?? from)));
            highlights.Add((note is null) ? clipping : clipping with { Note = note.Text });
        }
        return highlights;
    }

    /// <summary>"Added on Monday, 3 March 2025 10:15:32": the words before the date vary with the Kindle's language.</summary>
    private static DateTime? ParseDate(string text) {
        string[] words = text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int skip = 0; skip < Math.Min(words.Length, 4); skip++) {
            string candidate = string.Join(' ', words[skip..]);
            foreach (CultureInfo culture in DateCultures) {
                if (DateTime.TryParse(candidate, culture, DateTimeStyles.AllowWhiteSpaces, out DateTime when)) {
                    return when;
                }
            }
        }
        return null;
    }

    /// <summary>True when a clipping's title and author are those of a book, allowing for subtitles and differences of punctuation.</summary>
    public static bool SameBook(string clippingTitle, string clippingAuthor, string bookTitle, string bookAuthor) {
        string a = Plain(clippingTitle);
        string b = Plain(bookTitle);
        if ((a.Length == 0) || (b.Length == 0)) {
            return false;
        }
        bool titles = (a == b)
            || ((Math.Min(a.Length, b.Length) >= 8) && (a.StartsWith(b, StringComparison.Ordinal) || b.StartsWith(a, StringComparison.Ordinal)));
        if (!titles) {
            return false;
        }
        HashSet<string> first = [.. Plain(clippingAuthor).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(static word => word.Length > 2)];
        HashSet<string> second = [.. Plain(bookAuthor).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(static word => word.Length > 2)];
        // "Austen, Jane" and "Jane Austen" share their words; a book without a known author is matched by title alone.
        return (first.Count == 0) || (second.Count == 0) || first.Overlaps(second);
    }

    private static string Plain(string text) {
        StringBuilder plain = new();
        foreach (char c in text.Normalize(NormalizationForm.FormD)) {
            if (char.IsLetterOrDigit(c)) {
                plain.Append(char.ToLowerInvariant(c));
            }
            else if (char.IsWhiteSpace(c) || (c is '-' or ':' or ',' or '.' or '_')) {
                if ((plain.Length > 0) && (plain[^1] != ' ')) {
                    plain.Append(' ');
                }
            }
        }
        return plain.ToString().Trim();
    }

    /// <summary>
    /// Finds a passage in a book, given the text of every block of every chapter (null for blocks without text).
    /// Spacing and the shape of quotation marks are not compared, as a Kindle's copy differs in both.
    /// </summary>
    public static PassagePlace? Locate(IReadOnlyList<IReadOnlyList<string?>> chapters, string passage) {
        string wanted = Normalize(passage, null);
        if (wanted.Length == 0) {
            return null;
        }
        for (int c = 0; c < chapters.Count; c++) {
            IReadOnlyList<string?> blocks = chapters[c];
            List<int>?[] maps = new List<int>?[blocks.Count];
            string?[] plain = new string?[blocks.Count];
            string? Text(int index) {
                if ((plain[index] is null) && (blocks[index] is string text)) {
                    maps[index] = [];
                    plain[index] = Normalize(text, maps[index]);
                }
                return plain[index];
            }
            for (int b = 0; b < blocks.Count; b++) {
                if (Text(b) is not string text) {
                    continue;
                }
                int at = text.IndexOf(wanted, StringComparison.OrdinalIgnoreCase);
                if (at >= 0) {
                    return new PassagePlace(c, b, maps[b]![at], b, End(maps[b]!, at + wanted.Length, blocks[b]!.Length));
                }
                // A passage that runs on into the next paragraphs: it starts somewhere in this one and takes the rest of it.
                for (int start = text.IndexOf(wanted[0].ToString(), StringComparison.OrdinalIgnoreCase);
                    start >= 0;
                    start = ((start + 1) < text.Length) ? text.IndexOf(wanted[0].ToString(), start + 1, StringComparison.OrdinalIgnoreCase) : -1) {
                    string tail = text[start..];
                    if ((tail.Length >= wanted.Length) || !wanted.StartsWith(tail, StringComparison.OrdinalIgnoreCase)) {
                        continue;
                    }
                    string rest = wanted[tail.Length..].TrimStart();
                    for (int next = b + 1; (next < blocks.Count) && (rest.Length > 0); next++) {
                        if (Text(next) is not string following) {
                            continue;
                        }
                        if (following.StartsWith(rest, StringComparison.OrdinalIgnoreCase)) {
                            return new PassagePlace(c, b, maps[b]![start], next, End(maps[next]!, rest.Length, blocks[next]!.Length));
                        }
                        if ((following.Length == 0) || !rest.StartsWith(following, StringComparison.OrdinalIgnoreCase)) {
                            break;
                        }
                        rest = rest[following.Length..].TrimStart();
                    }
                }
            }
        }
        return null;
    }

    private static int End(List<int> map, int index, int length) {
        return (index < map.Count) ? map[index] : length;
    }

    /// <summary>
    /// The text with runs of spaces made one, quotation marks made plain and soft hyphens dropped.
    /// <paramref name="map"/> receives, for each character kept, where it was in the original.
    /// </summary>
    private static string Normalize(string text, List<int>? map) {
        StringBuilder plain = new(text.Length);
        for (int i = 0; i < text.Length; i++) {
            char c = text[i] switch {
                '‘' or '’' or '‚' or '′' => '\'',
                '“' or '”' or '„' or '«' or '»' or '″' => '"',
                '–' or '—' or '‑' => '-',
                ' ' or ' ' or ' ' or '\t' or '\n' or '\r' => ' ',
                char other => other
            };
            if ((c == '­') || ((c == ' ') && ((plain.Length == 0) || (plain[^1] == ' ')))) {
                continue;
            }
            plain.Append(c);
            map?.Add(i);
        }
        while ((plain.Length > 0) && (plain[^1] == ' ')) {
            plain.Length--;
            map?.RemoveAt(map.Count - 1);
        }
        return plain.ToString();
    }
}