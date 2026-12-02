using System.ComponentModel;

using OmniRead.Localization;

namespace OmniRead.Services;

/// <summary>Puts a setting under a heading in the settings grid; the heading's text comes from the string resources.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SettingCategoryAttribute(string key) : CategoryAttribute(key) {
    protected override string GetLocalizedString(string value) {
        return Localizer.Get(value);
    }
}

/// <summary>The setting's label in the settings grid, taken from the string resources.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SettingNameAttribute(string key) : DisplayNameAttribute {
    public override string DisplayName => Localizer.Get(key);
}

/// <summary>A sentence of help shown under the grid while the setting is selected.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SettingHelpAttribute(string key) : DescriptionAttribute {
    public override string Description => Localizer.Get(key);
}

/// <summary>The resource key of the format a numeric setting's value is shown in beside its slider.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SettingFormatAttribute(string key) : Attribute {
    public string Key { get; } = key;
}

/// <summary>The text shown for one value of a setting that is a choice among a few, taken from the string resources.</summary>
[AttributeUsage(AttributeTargets.Field)]
public sealed class SettingLabelAttribute(string key) : DescriptionAttribute {
    public override string Description => Localizer.Get(key);
}