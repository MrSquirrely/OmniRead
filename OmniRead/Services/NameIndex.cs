using System.Text.RegularExpressions;

using OmniRead.Localization;

namespace OmniRead.Services;

/// <summary>A piece of the book's text and where it is.</summary>
public sealed record NameSource(int ChapterIndex, int BlockIndex, string Where, string Text);

/// <summary>A name that keeps coming up, with every place it does, in reading order.</summary>
public sealed class FoundName(string name) {
    public string Name { get; } = name;

    /// <summary>True when the name is mostly met after words like "in" and "at": a guess that it is a place.</summary>
    public bool Place { get; set; }

    public List<SearchHit> Mentions { get; } = [];

    public string CountText => Localizer.Format("Names_Count", Mentions.Count);

    public string Kind => Place ? Localizer.Get("Names_Place") : "";
}

/// <summary>
/// Finds the names of people and places that recur in a text, from the text alone: words written with a
/// capital in the middle of sentences that are not ordinary words elsewhere. Given only what has been read
/// so far, it cannot give away anything that is still ahead.
/// </summary>
public static partial class NameIndex {
    private const int ContextLength = 44;
    private const int MostWords = 3;
    private const int FewestMentions = 3;

    private static readonly HashSet<string> Honorifics = new(StringComparer.OrdinalIgnoreCase) {
        "Mr", "Mrs", "Ms", "Miss", "Dr", "Sir", "Lady", "Lord", "Madame", "Monsieur", "Mademoiselle", "Captain", "Colonel",
        "Professor", "Uncle", "Aunt", "Father", "Mother", "Brother", "Sister", "King", "Queen", "Prince", "Princess",
        "Don", "Doña", "Sr", "Sra", "Srta", "Señor", "Señora", "Señorita", "Herr", "Frau"
    };

    private static readonly HashSet<string> NotNames = new(StringComparer.OrdinalIgnoreCase) {
        "I", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday",
        "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December",
        "Chapter", "Part", "Book", "God", "Yes", "No", "Oh", "Ah", "Well", "The", "A", "An"
    };

    private static readonly HashSet<string> PlaceWords = new(StringComparer.OrdinalIgnoreCase) {
        "in", "at", "near", "into", "through", "across", "outside", "towards", "toward", "en", "desde", "hacia"
    };

    [GeneratedRegex(@"\p{L}[\p{L}\p{Mn}'’\-]*")]
    private static partial Regex Word();

    private sealed record Token(string Text, int Start, bool Capital, bool StartsSentence, bool Joined);

    private sealed class Candidate(string name) {
        public string Name { get; } = name;

        public List<(SearchHit Hit, bool Sure, string Previous)> Mentions { get; } = [];
    }

    public static List<FoundName> Build(IEnumerable<NameSource> sources) {
        List<NameSource> all = [.. sources];
        // Words that are written small somewhere are ordinary words, however often they begin a sentence.
        Dictionary<string, int> small = new(StringComparer.OrdinalIgnoreCase);
        foreach (NameSource source in all) {
            foreach (ValueMatch match in Word().EnumerateMatches(source.Text)) {
                if (char.IsLower(source.Text[match.Index])) {
                    string word = source.Text.Substring(match.Index, match.Length);
                    small[word] = small.GetValueOrDefault(word) + 1;
                }
            }
        }

        Dictionary<string, Candidate> candidates = new(StringComparer.Ordinal);
        foreach (NameSource source in all) {
            List<Token> tokens = Tokens(source.Text);
            for (int i = 0; i < tokens.Count; i++) {
                if (!tokens[i].Capital) {
                    continue;
                }
                // A run of capitalised words that follow one another directly: "Elizabeth Bennet", "New York".
                int end = i + 1;
                while ((end < tokens.Count) && tokens[end].Capital && tokens[end].Joined) {
                    end++;
                }
                int first = i;
                bool opensSentence = tokens[i].StartsSentence;
                // Titles are not part of the name, nor is an ordinary word that only has its capital from opening the sentence.
                while ((first < end) && (Honorifics.Contains(tokens[first].Text)
                    || NotNames.Contains(tokens[first].Text)
                    || (opensSentence && (first == i) && small.ContainsKey(tokens[first].Text)))) {
                    first++;
                }
                int last = Math.Min(end, first + MostWords);
                if (first < last) {
                    int start = tokens[first].Start;
                    int length = tokens[last - 1].Start + tokens[last - 1].Text.Length - start;
                    string name = source.Text.Substring(start, length);
                    // A lone word at the head of a sentence proves nothing by its capital.
                    bool sure = !(opensSentence && (first == i) && ((last - first) == 1));
                    string previous = (first > 0) ? tokens[first - 1].Text : "";
                    if (!candidates.TryGetValue(name, out Candidate? candidate)) {
                        candidate = new Candidate(name);
                        candidates[name] = candidate;
                    }
                    candidate.Mentions.Add((Hit(source, start, length), sure, previous));
                }
                i = end - 1;
            }
        }

        bool Counts(Candidate candidate) {
            int sure = candidate.Mentions.Count(static mention => mention.Sure);
            return (candidate.Mentions.Count >= FewestMentions)
                && (sure >= 2)
                && (candidate.Name.Contains(' ') || (small.GetValueOrDefault(candidate.Name) < sure));
        }

        Dictionary<string, Candidate> kept = candidates.Values.Where(Counts).ToDictionary(static candidate => candidate.Name, StringComparer.Ordinal);
        // "Elizabeth Bennet" is a mention of Elizabeth (or of Bennet) when that name is known by itself.
        foreach (Candidate phrase in candidates.Values.Where(static candidate => candidate.Name.Contains(' '))) {
            string[] words = phrase.Name.Split(' ');
            Candidate? single = new[] { words[0], words[^1] }
                .Select(word => kept.GetValueOrDefault(word))
                .OfType<Candidate>()
                .MaxBy(static candidate => candidate.Mentions.Count);
            if (single is not null) {
                single.Mentions.AddRange(phrase.Mentions);
                kept.Remove(phrase.Name);
            }
        }

        List<FoundName> names = [];
        foreach (Candidate candidate in kept.Values) {
            FoundName name = new(candidate.Name);
            name.Mentions.AddRange(candidate.Mentions
                .Select(static mention => mention.Hit)
                .OrderBy(static hit => hit.ChapterIndex).ThenBy(static hit => hit.BlockIndex).ThenBy(static hit => hit.Offset));
            int placed = candidate.Mentions.Count(static mention => PlaceWords.Contains(mention.Previous));
            bool titled = candidate.Mentions.Exists(static mention => Honorifics.Contains(mention.Previous));
            name.Place = !titled && ((placed * 100) >= (candidate.Mentions.Count * 35));
            names.Add(name);
        }
        return [.. names.OrderByDescending(static name => name.Mentions.Count).ThenBy(static name => name.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    private static List<Token> Tokens(string text) {
        List<Token> tokens = [];
        int previousEnd = 0;
        foreach (ValueMatch match in Word().EnumerateMatches(text)) {
            string word = text.Substring(match.Index, match.Length);
            ReadOnlySpan<char> between = text.AsSpan(previousEnd, match.Index - previousEnd);
            bool afterTitle = (tokens.Count > 0) && Honorifics.Contains(tokens[^1].Text) && (between.Trim() is ".");
            bool startsSentence = (tokens.Count == 0) || (!afterTitle && (between.IndexOfAny(".!?…:;\"“”«»—–\n¡¿") >= 0));
            bool joined = (tokens.Count > 0) && (afterTitle || (between is " "));
            // A word all in capitals is a heading or a shout, not evidence of a name.
            bool capital = char.IsUpper(word[0]) && ((word.Length == 1) || word.Skip(1).Any(char.IsLower));
            tokens.Add(new Token(word, match.Index, capital, startsSentence, joined));
            previousEnd = match.Index + match.Length;
        }
        return tokens;
    }

    private static SearchHit Hit(NameSource source, int start, int length) {
        string text = source.Text;
        int from = Math.Max(0, start - ContextLength);
        int to = Math.Min(text.Length, start + length + ContextLength);
        return new SearchHit(
            source.ChapterIndex,
            source.BlockIndex,
            start,
            ((from > 0) ? "…" : "") + text[from..start].Replace('\n', ' '),
            text.Substring(start, length),
            text[(start + length)..to].Replace('\n', ' ') + ((to < text.Length) ? "…" : ""),
            source.Where);
    }
}