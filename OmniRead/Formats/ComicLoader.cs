using System.IO;
using System.Text.RegularExpressions;

using OmniRead.Localization;
using OmniRead.Models;

using SharpCompress.Archives;

namespace OmniRead.Formats;

/// <summary>
/// Opens comic archives: CBZ (zip), CBR (rar), CB7 (7-zip) and CBT (tar). Each picture in the archive is one
/// page, in the order of the file names, shown as PDF pages are: one fixed picture per "chapter", read from the
/// archive only when it is shown. The archive is told apart by its contents, so a zip named .cbr still opens.
/// </summary>
internal static partial class ComicLoader {
    public static readonly string[] Extensions = [".cbz", ".cbr", ".cb7", ".cbt"];

    private static readonly string[] Pictures = [".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp"];

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    public static bool IsComic(string path) {
        return Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());
    }

    public static LoadedContent Load(string path) {
        LoadedContent content = new() { IsNativeBook = true, FixedLayout = true, Comic = true };
        List<string> pages = PageNames(path);
        for (int i = 0; i < pages.Count; i++) {
            string name = pages[i];
            Chapter chapter = new(Localizer.Format("Pdf_Page", i + 1));
            chapter.Blocks.Add(new ImageBlock(() => Task.Run(() => ReadPage(path, name)), true));
            content.Chapters.Add(chapter);
        }
        return content;
    }

    /// <summary>The first page, which stands as the cover in the library; null when the archive holds no pictures.</summary>
    public static byte[]? ReadCover(string path) {
        return (PageNames(path) is [string first, ..]) ? ReadPage(path, first) : null;
    }

    /// <summary>The pictures of an archive in reading order.</summary>
    private static List<string> PageNames(string path) {
        using IArchive archive = ArchiveFactory.OpenArchive(path);
        return [.. archive.Entries
            .Where(static entry => !entry.IsDirectory && (entry.Key is not null) && IsPicture(entry.Key))
            .Select(static entry => entry.Key!)
            .OrderBy(SortKey, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Pictures only, leaving out the thumbnails and resource files some programs add.</summary>
    private static bool IsPicture(string name) {
        string file = Path.GetFileName(name);
        return Pictures.Contains(Path.GetExtension(file).ToLowerInvariant())
            && !file.StartsWith('.')
            && !name.Contains("__MACOSX", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Numbers in a name are compared by value, so "page 2" comes before "page 10" whether or not the numbers
    /// were written with leading zeros.
    /// </summary>
    public static string SortKey(string name) {
        return Digits().Replace(name.Replace('\\', '/'), static match => match.Value.TrimStart('0').PadLeft(10, '0'));
    }

    private static byte[]? ReadPage(string path, string name) {
        try {
            using IArchive archive = ArchiveFactory.OpenArchive(path);
            IArchiveEntry? entry = archive.Entries.FirstOrDefault(entry => entry.Key == name);
            if (entry is null) {
                return null;
            }
            using Stream stream = entry.OpenEntryStream();
            using MemoryStream buffer = new();
            stream.CopyTo(buffer);
            return buffer.ToArray();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or SharpCompress.Common.ArchiveException) {
            // A page that cannot be unpacked is left empty; the rest of the comic can still be read.
            return null;
        }
    }
}