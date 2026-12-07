using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace OmniRead.Services;

/// <summary>
/// Finds where words may be broken at the end of a line, using Liang's algorithm and the TeX hyphenation
/// patterns in Data\Hyphenation. The web view has no hyphenation dictionaries of its own, so break points are
/// marked with soft hyphens before the text is shown.
/// </summary>
public sealed partial class Hyphenator {
    public const char SoftHyphen = '­';

    private static readonly ConcurrentDictionary<string, Hyphenator?> Loaded = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, byte[]> _patterns = new(StringComparer.Ordinal);
    private readonly Dictionary<string, byte[]> _exceptions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, byte[]>.AlternateLookup<ReadOnlySpan<char>> _lookup;
    private readonly int _left;
    private readonly int _right;
    private readonly int _longest;

    private Hyphenator(string file) {
        string text = File.ReadAllText(file, Encoding.UTF8);
        // The file's heading says how many letters must stay before and after a break.
        Match limits = HyphenMins().Match(text);
        _left = limits.Success ? int.Parse(limits.Groups[1].ValueSpan) : 2;
        _right = limits.Success ? int.Parse(limits.Groups[2].ValueSpan) : 3;
        string source = StripComments(text);
        foreach (string pattern in Group(source, @"\patterns")) {
            // "a1b2c" means: between a and b a break scores 1, between b and c it scores 2.
            StringBuilder letters = new();
            List<byte> scores = [0];
            foreach (char c in pattern) {
                if (char.IsAsciiDigit(c)) {
                    scores[^1] = (byte)(c - '0');
                }
                else {
                    letters.Append(c);
                    scores.Add(0);
                }
            }
            _patterns[letters.ToString()] = [.. scores];
            _longest = Math.Max(_longest, letters.Length);
        }
        foreach (string word in Group(source, @"\hyphenation")) {
            // Words spelled out with their only permitted breaks.
            string plain = word.Replace("-", "");
            byte[] scores = new byte[plain.Length + 1];
            int at = 0;
            foreach (char c in word) {
                if (c == '-') {
                    scores[at] = 1;
                }
                else {
                    at++;
                }
            }
            _exceptions[plain] = scores;
        }
        _lookup = _patterns.GetAlternateLookup<ReadOnlySpan<char>>();
    }

    [GeneratedRegex(@"typesetting:\s*%\s*left:\s*(\d)\s*%\s*right:\s*(\d)")]
    private static partial Regex HyphenMins();

    /// <summary>
    /// The pattern file names to try for a language tag, most exact first: "pt-BR" tries hyph-pt-br.tex and then
    /// hyph-pt.tex. A few languages are filed under a fuller name than their code.
    /// </summary>
    public static IReadOnlyList<string> FilesFor(string? language) {
        string tag = (language ?? "").Trim().Replace('_', '-').ToLowerInvariant();
        if (tag.Length == 0) {
            return [];
        }
        string code = tag.Split('-')[0];
        string usual = code switch {
            "en" => "en-us",
            "de" => "de-1996",
            "el" => "el-monoton",
            "no" => "nb",
            "sr" => "sh-latn",
            "mn" => "mn-cyrl",
            _ => code
        };
        List<string> files = [];
        foreach (string name in (string[])[tag, usual, code]) {
            string file = $"hyph-{name}.tex";
            // A tag is part of a file name here, so it may hold nothing but letters, digits and hyphens.
            if (name.All(static c => char.IsAsciiLetterOrDigit(c) || (c == '-')) && !files.Contains(file)) {
                files.Add(file);
            }
        }
        return files;
    }

    /// <summary>
    /// The hyphenator for a language code such as "en" or "es-MX", or null when there are no patterns for it.
    /// Any unmodified TeX hyph-utf8 pattern file put in Data\Hyphenation is picked up by its name.
    /// </summary>
    public static Hyphenator? For(string? language) {
        string tag = (language ?? "").Trim().Replace('_', '-').ToLowerInvariant();
        return Loaded.GetOrAdd(tag, static key => {
            string folder = Path.Combine(AppContext.BaseDirectory, "Data", "Hyphenation");
            try {
                string? file = FilesFor(key).Select(name => Path.Combine(folder, name)).FirstOrDefault(File.Exists);
                return (file is null) ? null : new Hyphenator(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                // Without the pattern file the text is simply not hyphenated.
                return null;
            }
        });
    }

    /// <summary>Returns the text with a soft hyphen at every place a word may be broken.</summary>
    public string Hyphenate(string text) {
        StringBuilder? result = null;
        int copied = 0;
        int start = -1;
        for (int i = 0; i <= text.Length; i++) {
            bool letter = (i < text.Length) && char.IsLetter(text[i]);
            if (letter && (start < 0)) {
                start = i;
            }
            else if (!letter && (start >= 0)) {
                ReadOnlySpan<char> word = text.AsSpan(start, i - start);
                if (word.Length >= (_left + _right + 1)) {
                    byte[] scores = Score(word);
                    for (int at = _left; at <= (word.Length - _right); at++) {
                        if ((scores[at] & 1) == 1) {
                            result ??= new StringBuilder(text.Length + 32);
                            result.Append(text, copied, start + at - copied).Append(SoftHyphen);
                            copied = start + at;
                        }
                    }
                }
                start = -1;
            }
        }
        return (result is null) ? text : result.Append(text, copied, text.Length - copied).ToString();
    }

    /// <summary>The break score before each letter of a word; odd scores are permitted breaks.</summary>
    private byte[] Score(ReadOnlySpan<char> word) {
        string lower = word.ToString().ToLowerInvariant();
        if (_exceptions.TryGetValue(lower, out byte[]? known)) {
            return known;
        }
        string dotted = $".{lower}.";
        byte[] scores = new byte[dotted.Length + 1];
        for (int from = 0; from < dotted.Length; from++) {
            int longest = Math.Min(_longest, dotted.Length - from);
            for (int length = 1; length <= longest; length++) {
                if (_lookup.TryGetValue(dotted.AsSpan(from, length), out byte[]? pattern)) {
                    for (int i = 0; i < pattern.Length; i++) {
                        scores[from + i] = Math.Max(scores[from + i], pattern[i]);
                    }
                }
            }
        }
        // Drop the leading dot, so that index i is the break before letter i of the word.
        return scores[1..^1];
    }

    private static string StripComments(string source) {
        StringBuilder stripped = new(source.Length);
        foreach (string line in source.Split('\n')) {
            int comment = line.IndexOf('%');
            stripped.Append((comment >= 0) ? line[..comment] : line).Append('\n');
        }
        return stripped.ToString();
    }

    /// <summary>The whitespace-separated entries of every "\name{ ... }" group in a TeX pattern file.</summary>
    private static IEnumerable<string> Group(string source, string name) {
        int at = 0;
        while ((at = source.IndexOf(name + "{", at, StringComparison.Ordinal)) >= 0) {
            int open = at + name.Length + 1;
            int close = source.IndexOf('}', open);
            if (close < 0) {
                yield break;
            }
            foreach (string entry in source[open..close].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) {
                yield return entry;
            }
            at = close;
        }
    }
}