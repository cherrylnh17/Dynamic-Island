using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Markup;
using DynamicIsland.Core;

namespace DynamicIsland.Views;

/// <summary>
/// XAML translation: Text="{v:T 'Tidak ada media yang diputar'}".
/// Produces a one-way binding, so the text changes immediately when the language changes.
/// </summary>
[MarkupExtensionReturnType(typeof(object))]
public sealed class T : MarkupExtension
{
    public T() { }

    public T(string key) => Key = key;

    [ConstructorArgument("key")]
    public string Key { get; set; } = "";

    /// <summary>Optional text added after the translation (not translated), e.g. ":".</summary>
    public string Suffix { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var binding = new Binding(nameof(Loc.Version))
        {
            Source = Loc.Instance,
            Mode = BindingMode.OneWay,
            Converter = TranslateConverter.Instance,
            ConverterParameter = this,
        };
        return binding.ProvideValue(serviceProvider);
    }

    internal string Resolve() => Loc.Instance.Translate(Key) + Suffix;
}

internal sealed class TranslateConverter : IValueConverter
{
    public static readonly TranslateConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => parameter is T t ? t.Resolve() : parameter?.ToString() ?? "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>
/// Formats a bound value with a translated pattern:
/// Text="{Binding Value, ElementName=X, Converter={StaticResource Fmt}, ConverterParameter='{0:0} detik'}".
/// Re-evaluates when the language changes only together with the binding source, which is fine for sliders.
/// </summary>
public sealed class TranslatedFormatConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (parameter is not string fmt) return value?.ToString() ?? "";
        // Whole numbers pick singular/plural ("1 second", "5 seconds"); decimals are always plural.
        bool decimals = fmt.Contains(":0.", StringComparison.Ordinal);
        double count = value is IConvertible c ? Math.Round(c.ToDouble(CultureInfo.InvariantCulture)) : 2;
        return L.P(fmt, decimals ? 2 : count, value);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
