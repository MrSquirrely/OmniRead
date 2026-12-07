using System.IO;
using System.Text;
using System.Text.Json;

namespace OmniRead.Services;

/// <summary>A word the reader looked up, with the sentence it was met in and what the dictionary said.</summary>
public sealed class VocabularyEntry {
    public string Word { get; set; } = "";

    /// <summary>The sentence the word was selected in.</summary>
    public string Sentence { get; set; } = "";

    /// <summary>The definitions as the lookup card showed them.</summary>
    public string Definition { get; set; } = "";

    public string Book { get; set; } = "";

    public string BookPath { get; set; } = "";

    public DateTime Added { get; set; }
}

/// <summary>Keeps the words the reader has looked up in one file beside the settings.</summary>
public static class VocabularyStore {
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private static List<VocabularyEntry>? _entries;

    private static string FilePath => Path.Combine(SettingsStore.DataFolder, "vocabulary.json");

    /// <summary>The saved words, newest first.</summary>
    public static IReadOnlyList<VocabularyEntry> Entries => Load();

    /// <summary>
    /// Remembers a word. Looked up again in the same book, it keeps one entry, which moves to the top with the
    /// newer sentence.
    /// </summary>
    public static void Add(VocabularyEntry entry) {
        List<VocabularyEntry> entries = Load();
        entries.RemoveAll(existing => string.Equals(existing.Word, entry.Word, StringComparison.OrdinalIgnoreCase)
            && string.Equals(existing.BookPath, entry.BookPath, StringComparison.OrdinalIgnoreCase));
        entries.Insert(0, entry);
        Save();
    }

    public static void Remove(VocabularyEntry entry) {
        if (Load().Remove(entry)) {
            Save();
        }
    }

    public static void Save() {
        if ((_entries is null) || SettingsStore.Frozen) {
            return;
        }
        try {
            Directory.CreateDirectory(SettingsStore.DataFolder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(_entries, Options));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // The list is a convenience; the next word saved tries again.
        }
    }

    private static List<VocabularyEntry> Load() {
        if (_entries is not null) {
            return _entries;
        }
        List<VocabularyEntry>? loaded = null;
        try {
            if (File.Exists(FilePath)) {
                loaded = JsonSerializer.Deserialize<List<VocabularyEntry>>(File.ReadAllText(FilePath), Options);
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) {
            // A damaged file starts an empty list rather than stopping the reader.
        }
        _entries = loaded ?? [];
        return _entries;
    }

    // ---------------------------------------------------------------- sentences

    /// <summary>The sentence of a paragraph that holds the character at <paramref name="offset"/>.</summary>
    public static string SentenceAround(string text, int offset) {
        if (text.Length == 0) {
            return "";
        }
        offset = Math.Clamp(offset, 0, text.Length - 1);
        int start = offset;
        while ((start > 0) && !EndsSentence(text, start - 1)) {
            start--;
        }
        int end = offset;
        while ((end < text.Length) && !EndsSentence(text, end)) {
            end++;
        }
        // Closing quotes and brackets after the full stop belong to the sentence.
        end = Math.Min(text.Length, end + 1);
        while ((end < text.Length) && (text[end] is '"' or '”' or '’' or '\'' or ')' or '»')) {
            end++;
        }
        return text[start..end].ReplaceLineEndings(" ").Trim();
    }

    /// <summary>A full stop, question or exclamation mark that is followed by a space, a quote or the end of the text.</summary>
    private static bool EndsSentence(string text, int index) {
        if (text[index] is '\n') {
            return true;
        }
        if (text[index] is not ('.' or '!' or '?' or '…')) {
            return false;
        }
        int next = index + 1;
        while ((next < text.Length) && (text[next] is '"' or '”' or '’' or '\'' or ')' or '»')) {
            next++;
        }
        return (next >= text.Length) || char.IsWhiteSpace(text[next]);
    }

    // ---------------------------------------------------------------- export

    /// <summary>Comma-separated values with a heading row: word, definition, sentence, book, date.</summary>
    public static string ToCsv(IEnumerable<VocabularyEntry> entries, string[] headings) {
        StringBuilder text = new();
        text.AppendJoin(',', headings.Select(Quote)).Append("\r\n");
        foreach (VocabularyEntry entry in entries) {
            string[] cells = [entry.Word, entry.Definition, entry.Sentence, entry.Book, entry.Added.ToString("yyyy-MM-dd")];
            text.AppendJoin(',', cells.Select(Quote)).Append("\r\n");
        }
        return text.ToString();
    }

    /// <summary>
    /// A text file Anki imports as notes: one line per word, with the front of the card (the word and its
    /// sentence), the back (the definition) and the book as a tag, separated by tabs.
    /// </summary>
    public static string ToAnki(IEnumerable<VocabularyEntry> entries) {
        StringBuilder text = new();
        text.Append("#separator:tab\n#html:true\n#tags column:3\n");
        foreach (VocabularyEntry entry in entries) {
            string front = $"<b>{Html(entry.Word)}</b>" + ((entry.Sentence.Length > 0) ? $"<br><i>{Html(entry.Sentence)}</i>" : "");
            string tag = string.Concat(entry.Book.Select(static c => char.IsLetterOrDigit(c) ? c : '_')).Trim('_');
            text.Append(front).Append('\t').Append(Html(entry.Definition)).Append('\t').Append(tag).Append('\n');
        }
        return text.ToString();
    }

    private static string Quote(string cell) {
        return "\"" + cell.Replace("\"", "\"\"") + "\"";
    }

    private static string Html(string text) {
        return System.Net.WebUtility.HtmlEncode(text).ReplaceLineEndings("<br>").Replace("\t", " ");
    }
}