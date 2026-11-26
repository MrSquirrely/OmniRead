using System.ComponentModel;

using OmniRead.Services;

using Xunit;

namespace OmniRead.Tests;

/// <summary>
/// The reset buttons of the settings grid put a setting back to its declared default. These tests keep the declared
/// defaults in step with what a new installation really starts with.
/// </summary>
public sealed class ReaderSettingsTests {
    private static IEnumerable<PropertyDescriptor> Shown() {
        return TypeDescriptor.GetProperties(typeof(ReaderSettings), [BrowsableAttribute.Yes]).Cast<PropertyDescriptor>()
            .Where(static property => !property.IsReadOnly);
    }

    [Fact]
    public void NewSettingsHaveNothingToReset() {
        ReaderSettings settings = new();
        Assert.All(Shown(), property => Assert.False(property.CanResetValue(settings), property.Name));
    }

    [Fact]
    public void EverySettingCanBeReset() {
        ReaderSettings fresh = new();
        foreach (PropertyDescriptor property in Shown()) {
            ReaderSettings settings = new();
            object? other = property.GetValue(fresh) switch {
                bool flag => !flag,
                double number => number + 5,
                string text => text + "x",
                Enum choice => Enum.GetValues(choice.GetType()).Cast<object>().First(value => !value.Equals(choice)),
                _ => throw new InvalidOperationException(property.Name)
            };
            property.SetValue(settings, other);
            Assert.True(property.CanResetValue(settings), property.Name);
            property.ResetValue(settings);
            Assert.Equal(property.GetValue(fresh), property.GetValue(settings));
        }
    }

    [Fact]
    public void ResettingTheFontAlsoResetsWhereItComesFrom() {
        ReaderSettings settings = new() { FontOrigin = FontOrigin.System };
        PropertyDescriptor font = TypeDescriptor.GetProperties(settings)[nameof(ReaderSettings.FontName)]!;
        Assert.True(font.CanResetValue(settings));
        font.ResetValue(settings);
        Assert.Equal(new ReaderSettings().FontOrigin, settings.FontOrigin);
    }
}