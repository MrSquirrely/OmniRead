using System.Globalization;
using System.Text.Json.Serialization;

namespace OmniRead.Services;

/// <summary>How much, and how fast, the reader reads. Saved with the settings.</summary>
public sealed class ReadingStats {
    private const double DefaultPace = 25;
    private const double SecondsBeforeTrusted = 120;
    private const int DaysKept = 400;

    public double CharactersRead { get; set; }

    public double SecondsRead { get; set; }

    /// <summary>Seconds spent reading on each day, keyed by date (yyyy-MM-dd).</summary>
    public Dictionary<string, double> DailySeconds { get; set; } = [];

    /// <summary>Characters per second; a typical pace (about 250 words a minute) until enough has been measured.</summary>
    [JsonIgnore]
    public double Pace => (SecondsRead >= SecondsBeforeTrusted) ? Math.Clamp(CharactersRead / SecondsRead, 3, 120) : DefaultPace;

    [JsonIgnore]
    public double TodaySeconds => DailySeconds.GetValueOrDefault(Key(DateTime.Now));

    public double SecondsOn(DateTime day) {
        return DailySeconds.GetValueOrDefault(Key(day));
    }

    /// <summary>
    /// How many days in a row the goal has been met, counting back from today, or from yesterday while today's
    /// reading is still short of it.
    /// </summary>
    public int Streak(double goalSeconds) {
        if (goalSeconds <= 0) {
            return 0;
        }
        DateTime day = DateTime.Today;
        if (SecondsOn(day) < goalSeconds) {
            day = day.AddDays(-1);
        }
        int days = 0;
        while (SecondsOn(day) >= goalSeconds) {
            days++;
            day = day.AddDays(-1);
        }
        return days;
    }

    /// <summary>The years there is reading on record for, newest first; this year is always among them.</summary>
    public IReadOnlyList<int> Years() {
        return [.. DailySeconds.Keys
            .Select(static key => int.TryParse(key.AsSpan(0, Math.Min(4, key.Length)), NumberStyles.None, CultureInfo.InvariantCulture, out int year) ? year : 0)
            .Append(DateTime.Today.Year)
            .Where(static year => year > 0)
            .Distinct()
            .OrderDescending()];
    }

    /// <summary>Seconds read in one calendar year.</summary>
    public double SecondsIn(int year) {
        string prefix = year.ToString("0000", CultureInfo.InvariantCulture) + "-";
        return DailySeconds.Where(entry => entry.Key.StartsWith(prefix, StringComparison.Ordinal)).Sum(static entry => entry.Value);
    }

    /// <summary>
    /// The longest run of days in a year on which the goal was met; without a goal, on which anything was read.
    /// </summary>
    public int LongestStreak(int year, double goalSeconds) {
        double needed = (goalSeconds > 0) ? goalSeconds : 1;
        int longest = 0;
        int run = 0;
        DateTime last = new(year, 12, 31);
        for (DateTime day = new(year, 1, 1); day <= last; day = day.AddDays(1)) {
            run = (SecondsOn(day) >= needed) ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }
        return longest;
    }

    /// <summary>Records text that was read and the time it took.</summary>
    public void Add(double characters, double seconds) {
        CharactersRead += characters;
        SecondsRead += seconds;
        AddTime(seconds);
    }

    /// <summary>Records reading time that cannot be measured in characters (PDF pages).</summary>
    public void AddTime(double seconds) {
        string today = Key(DateTime.Now);
        DailySeconds[today] = DailySeconds.GetValueOrDefault(today) + seconds;
        if (DailySeconds.Count > DaysKept) {
            foreach (string old in DailySeconds.Keys.Order(StringComparer.Ordinal).Take(DailySeconds.Count - DaysKept).ToList()) {
                DailySeconds.Remove(old);
            }
        }
    }

    private static string Key(DateTime day) {
        return day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}