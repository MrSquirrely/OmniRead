using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

using Muzzle.Theme.Controls;

using OmniRead.Localization;
using OmniRead.Services;

namespace OmniRead;

/// <summary>What the editors below need from the window: the fonts on offer and the voices installed.</summary>
public static class SettingsEditors {
    public static IReadOnlyList<FontChoice> Fonts { get; set; } = [];

    public static Func<IReadOnlyList<NarratorVoice>> Voices { get; set; } = static () => [];
}

/// <summary>One entry of a drop-down: the value stored in the settings and the text shown for it.</summary>
public sealed record Choice(object Value, string Label);

/// <summary>A slider with its value written beside it, for the numeric settings.</summary>
public sealed class SliderEditor : PropertyEditorBase {
    public override FrameworkElement CreateElement(PropertyItem item) {
        SettingRangeAttribute range = item.Descriptor.Attributes.OfType<SettingRangeAttribute>().FirstOrDefault()
            ?? new SettingRangeAttribute(0, 100, 1, "Format_Ratio");
        Slider slider = new() {
            Minimum = range.Minimum,
            Maximum = range.Maximum,
            SmallChange = range.Step,
            LargeChange = range.Step * 5,
            TickFrequency = range.Step,
            IsSnapToTickEnabled = true,
            VerticalAlignment = VerticalAlignment.Center
        };
        // The value is bound on the slider inside the panel, not on the panel that is handed back.
        slider.SetBinding(RangeBase.ValueProperty, CreateBinding(item));
        TextBlock value = new() { MinWidth = 78, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        value.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        value.SetBinding(TextBlock.TextProperty, new Binding(nameof(Slider.Value)) {
            Source = slider,
            Converter = new FormatConverter(),
            ConverterParameter = range.Format
        });
        DockPanel panel = new();
        DockPanel.SetDock(value, Dock.Right);
        panel.Children.Add(value);
        panel.Children.Add(slider);
        return panel;
    }
}

/// <summary>A drop-down whose entries are given by the derived class, with texts in the reader's language.</summary>
public abstract class ChoiceEditor : PropertyEditorBase {
    protected abstract IEnumerable<Choice> Choices();

    public override FrameworkElement CreateElement(PropertyItem item) {
        return new ComboBox {
            ItemsSource = Choices().ToList(),
            DisplayMemberPath = nameof(Choice.Label),
            SelectedValuePath = nameof(Choice.Value)
        };
    }

    public override DependencyProperty GetDependencyProperty() {
        return Selector.SelectedValueProperty;
    }
}

public sealed class ViewModeEditor : ChoiceEditor {
    protected override IEnumerable<Choice> Choices() {
        return [
            new Choice(ViewMode.Paged, Localizer.Get("Settings_View_Pages")),
            new Choice(ViewMode.Scroll, Localizer.Get("Settings_View_Scrolling"))
        ];
    }
}

public sealed class ColumnsEditor : ChoiceEditor {
    protected override IEnumerable<Choice> Choices() {
        return [
            new Choice(ColumnMode.Auto, Localizer.Get("Settings_Columns_Auto")),
            new Choice(ColumnMode.One, Localizer.Get("Settings_Columns_One")),
            new Choice(ColumnMode.Two, Localizer.Get("Settings_Columns_Two"))
        ];
    }
}

public sealed class ThemeEditor : ChoiceEditor {
    protected override IEnumerable<Choice> Choices() {
        return [
            new Choice(AppTheme.System, Localizer.Get("Settings_Theme_System")),
            new Choice(AppTheme.Light, Localizer.Get("Settings_Theme_Light")),
            new Choice(AppTheme.Dark, Localizer.Get("Settings_Theme_Dark"))
        ];
    }
}

public sealed class LanguageEditor : ChoiceEditor {
    protected override IEnumerable<Choice> Choices() {
        return Localizer.Languages.Select(static language =>
            new Choice(language.Code, (language.Code.Length == 0) ? Localizer.Get("Settings_Language_System") : language.Name));
    }
}

public sealed class VoiceEditor : ChoiceEditor {
    protected override IEnumerable<Choice> Choices() {
        return SettingsEditors.Voices().Select(static voice => new Choice(voice.Id, voice.Name))
            .Prepend(new Choice("", Localizer.Get("Settings_Voice_Default")));
    }
}

/// <summary>The eye-comfort profiles, each shown with a swatch of its page and ink.</summary>
public sealed class ProfileEditor : PropertyEditorBase {
    public override FrameworkElement CreateElement(PropertyItem item) {
        return new ComboBox {
            ItemsSource = EyeProfile.All,
            SelectedValuePath = nameof(EyeProfile.Id),
            ItemTemplate = (DataTemplate)Application.Current.FindResource("ProfileItemTemplate")
        };
    }

    public override DependencyProperty GetDependencyProperty() {
        return Selector.SelectedValueProperty;
    }
}

/// <summary>
/// The font list, each font shown in itself. A font is known by its name and where it comes from, so choosing
/// one sets two settings and nothing is bound in the usual way.
/// </summary>
public sealed class FontEditor : PropertyEditorBase {
    public override FrameworkElement CreateElement(PropertyItem item) {
        ReaderSettings settings = (ReaderSettings)item.Component;
        ComboBox list = new() {
            ItemsSource = SettingsEditors.Fonts,
            ItemTemplate = (DataTemplate)Application.Current.FindResource("FontItemTemplate"),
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