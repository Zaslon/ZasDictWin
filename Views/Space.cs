using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Markup;
using ZasDictWin.Services;
using ZasDictWin.ViewModels;

namespace ZasDictWin.Views;

/// <summary>
/// 密度で詰める余白。<c>Padding="{v:Space '18,12'}"</c>・<c>Value="{v:Space 20}"</c> のように、
/// XAML の Thickness と同じ書き方（1 値・2 値・4 値）で標準の密度の値を書く。double の項目（幅など）にも使える。
/// 詰め方は <see cref="Spacing"/>。密度を切り替えると、開いている画面にもその場で届く。
/// 値に ',' を含むときは引用符で囲む（markup extension の引数の区切りと区別するため）。
/// </summary>
[MarkupExtensionReturnType(typeof(object))]
public sealed class SpaceExtension : MarkupExtension
{
    public SpaceExtension() { }
    public SpaceExtension(string value) => Value = value;

    [ConstructorArgument("value")]
    public string Value { get; set; } = "0";

    // Style の Setter に置いたときは Binding のまま返り、スタイルを当てた部品ごとに解決される。
    public override object ProvideValue(IServiceProvider serviceProvider)
        => new Binding(nameof(FontScaleState.Density))
        {
            Source = FontScaleState.Instance,
            Converter = SpaceConverter.Instance,
            ConverterParameter = Value,
        }.ProvideValue(serviceProvider);
}

public sealed class SpaceConverter : IValueConverter
{
    public static SpaceConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var density = value is Density d ? d : Density.Standard;
        var parts = (parameter as string ?? "0").Split(',', StringSplitOptions.TrimEntries)
            .Select(p => Spacing.Of(double.Parse(p, NumberStyles.Float, CultureInfo.InvariantCulture), density))
            .ToArray();
        if (targetType == typeof(double)) return parts[0];
        return parts.Length switch
        {
            1 => new Thickness(parts[0]),
            2 => new Thickness(parts[0], parts[1], parts[0], parts[1]),
            4 => new Thickness(parts[0], parts[1], parts[2], parts[3]),
            _ => throw new FormatException($"Thickness は 1・2・4 値で書く: {parameter}"),
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}
