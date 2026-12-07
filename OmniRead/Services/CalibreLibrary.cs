using System.Globalization;
using System.IO;
using System.Xml;
using System.Xml.Linq;

using OmniRead.Formats;

namespace OmniRead.Services;

/// <summary>A book of a Calibre library: the file to read, and what Calibre knows about it.</summary>
public sealed record CalibreBook(string Path, string Title, string Author, double? SeriesNumber, string? CoverFile);

/// <summary>
/// Reads a Calibre library. Calibre keeps its catalogue in "metadata.db" and writes the same details beside
/// every book as "metadata.opf", with the cover as "cover.jpg"; those files are what is read here, so no
/// database engine is needed and Calibre's own file is never opened.
/// </summary>
public static class CalibreLibrary {
    public const string Database = "metadata.db";

    private const string Details = "metadata.opf";
    private const string Cover = "cover.jpg";

    /// <summary>The formats to prefer when Calibre holds a book in several.</summary>
    private static readonly string[] Preferred = [".epub", ".fb2", ".fbz", ".docx", ".pdf", ".cbz", ".cbr", ".html", ".htm", ".rtf", ".txt"];

    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";

    public static bool IsLibrary(string folder) {
        return File.Exists(Path.Combine(folder, Database));
    }

    /// <summary>Every book of the library that is in a format the reader opens.</summary>
    public static List<CalibreBook> Read(string folder) {
        List<CalibreBook> books = [];
        EnumerationOptions options = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 3 };
        foreach (string details in Directory.EnumerateFiles(folder, Details, options)) {
            string directory = Path.GetDirectoryName(details)!;
            string? file = Directory.EnumerateFiles(directory)
                .Where(BookLoader.IsSupported)
                .OrderBy(static path => Array.IndexOf(Preferred, Path.GetExtension(path).ToLowerInvariant()) is int rank and >= 0 ? rank : Preferred.Length)
                .FirstOrDefault();
            if ((file is null) || (ReadDetails(details) is not { } found)) {
                continue;
            }
            (string title, string author, double? series) = found;
            string cover = Path.Combine(directory, Cover);
            books.Add(new CalibreBook(file, title, author, series, File.Exists(cover) ? cover : null));
        }
        return books;
    }

    /// <summary>The title, authors and series number in a book's "metadata.opf"; null when the file cannot be read.</summary>
    public static (string Title, string Author, double? SeriesNumber)? ReadDetails(string file) {
        XDocument document;
        try {
            document = XDocument.Load(file);
        }
        catch (Exception ex) when (ex is IOException or XmlException or UnauthorizedAccessException) {
            return null;
        }
        string title = document.Descendants(Dc + "title").FirstOrDefault()?.Value.Trim() ?? "";
        string author = string.Join(", ", document.Descendants(Dc + "creator").Select(static creator => creator.Value.Trim()).Where(static name => name.Length > 0));
        string? Meta(string name) {
            return document.Descendants()
                .FirstOrDefault(element => (element.Name.LocalName == "meta") && ((string?)element.Attribute("name") == name))
                ?.Attribute("content")?.Value;
        }
        // Calibre gives every book an index (1 by default); it means something only when the book is in a series.
        double? series = !string.IsNullOrWhiteSpace(Meta("calibre:series"))
            && double.TryParse(Meta("calibre:series_index"), NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
            ? number
            : null;
        return (title, author, series);
    }
}