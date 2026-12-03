using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

using Muzzle.Theme.Controls;

using OmniRead.Localization;
using OmniRead.Services;

namespace OmniRead;

/// <summary>What the editors below need from the window: the fonts on offer and the voices installed.</summary>
public static class SettingsEditors {
    public static IReadOnlyList<FontChoice> Fonts { get; set; } = [];

    public static Func<IReadOnlyList<NarratorVoice>> Voices { get; set; } = static () => [];

    /// <summary>The value of a numeric setting as it is shown beside its slider, in the reader's language.</summary>
    public static string? FormatValue(PropertyItem item, object? value) {
        return (item.Descriptor.Attributes.OfType<SettingFormatAttribute>().FirstOrDefault() is SettingFormatAttribute format)
            ? Localizer.Format(format.Key, value)
            : null;
    }
}

/// <summary>The languages the interface can be shown in; the first entry follows Windows.</summary>
public sealed class LanguageChoices : IPropertyChoiceProvider {
    public IEnumerable<PropertyChoice> GetChoices(PropertyItem item) {
        return Localizer.Languages.Select(static language =>
            new PropertyChoice(language.Code, (language.Code.Length == 0) ? Localizer.Get("Settings_Language_System") : language.Name));
    }
}

/// <summary>The read-aloud voices installed, after the Windows default.</summary>
public sealed class VoiceChoices : IPropertyChoiceProvider {
    public IEnumerable<PropertyChoice> GetChoices(PropertyItem item) {
        return SettingsEditors.Voices().Select(static voice => new PropertyChoice(voice.Id, voice.Name))
            .Prepend(new PropertyChoice("", Localizer.Get("Settings_Voice_Default")));
    }
}

/// <summary>The eye-comfort profiles, each shown with a swatch of its page and ink; the reader's own comes last.</summary>
public sealed class ProfileEditor : PropertyEditorBase {
    public override FrameworkElement CreateElement(PropertyItem item) {
        return new ComboBox {
            ItemsSource = EyeProfile.Choices(((ReaderSettings)item.Component).CustomProfile),
            SelectedValuePath = nameof(EyeProfile.Id),
            ItemTemplate = (DataTemplate)Application.Current.FindResource("ProfileItemTemplate")
        };
    }

    public override DependencyProperty GetDependencyProperty() {
        return Selector.SelectedValueProperty;
    }
}

/// <summary>Shows a font in itself, and a heading of the font list as a heading.</summary>
public sealed class FontRowTemplates : DataTemplateSelector {
    public override DataTemplate SelectTemplate(object? item, DependencyObject container) {
        return (DataTemplate)Application.Current.FindResource((item is FontHeading) ? "FontHeadingTemplate" : "FontItemTemplate");
    }
}

/// <summary>Makes the headings of the font list rows that divide it and cannot be chosen.</summary>
public sealed class FontRowStyles : StyleSelector {
    public override Style? SelectStyle(object? item, DependencyObject container) {
        return (item is FontHeading) ? (Style)Application.Current.FindResource("FontHeadingItem") : null;
    }
}

/// <summary>
/// The font list, each font shown in itself and under a heading that says where it comes from. A font is known by its name and where it comes from, so choosing
/// one sets two settings and nothing is bound in the usual way.
/// </summary>
public sealed class FontEditor : PropertyEditorBase {
    public override FrameworkElement CreateElement(PropertyItem item) {
        ReaderSettings settings = (ReaderSettings)item.Component;
        ComboBox list = new() {
            ItemsSource = FontLibrary.WithHeadings(SettingsEditors.Fonts),
            ItemTemplateSelector = new FontRowTemplates(),
            ItemContainerStyleSelector = new FontRowStyles(),
            MaxDropDownHeight = 480
        };
        VirtualizingPanel.SetIsVirtualizing(list, true);

        void Show() {
            if (SettingsEditors.Fonts.Count > 0) {
                list.SelectedItem = FontLibrary.Find(SettingsEditors.Fonts, settings.FontName, settings.FontOrigin);
            }
        }
        Show();
        list.SelectionChanged += (_, _) => {
            if (list.SelectedItem is FontChoice choice) {
                settings.FontOrigin = choice.Origin;
                settings.FontName = choice.Name;
            }
        };
        // The reset button changes the settings behind the list's back; the list follows. The handlers are held
        // weakly, and so are kept alive by the list they serve.
        EventHandler<PropertyChangedEventArgs> follow = (_, _) => Show();
        list.Tag = follow;
        PropertyChangedEventManager.AddHandler(settings, follow, nameof(ReaderSettings.FontName));
        PropertyChangedEventManager.AddHandler(settings, follow, nameof(ReaderSettings.FontOrigin));
        return list;
    }
}