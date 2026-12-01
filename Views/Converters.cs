using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using ZasDictWin.Services;
using ZasDictWin.ViewModels;

namespace ZasDictWin.Views;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var b = value is true;
        if (parameter as string == "invert") b = !b;
        return b ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is Visibility.Visible;
}

/// <summary>enum の現在値と ConverterParameter を比較する。chip 型トグルの選択表示に使う。</summary>
public sealed class EnumMatchConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value?.ToString() == parameter as string;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var isNull = value is null || (value is string s && s.Length == 0);
        if (parameter as string == "invert") isNull = !isNull;
        return isNull ? Visibility.Collapsed : Visibility.Visible;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class CountToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var n = value is int i ? i : (value as System.Collections.ICollection)?.Count ?? 0;
        var hasItems = n > 0;
        if (parameter as string == "invert") hasItems = !hasItems;
        return hasItems ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

/// <summary>
/// 文字の大きさ。ConverterParameter が文字スタイルのトークン名（"body"・"h2" など）なら、
/// 密度の表の大きさに font-scale を掛ける。数値なら、その px（アイコン・入力欄の幅など、
/// 密度で変えない寸法）に font-scale だけを掛ける。
/// {Binding Source={x:Static vm:FontScaleState.Instance}, Path=Scale} にバインドして使う。
/// 密度は FontScaleState から直に読む（密度を変えると Scale の変更も通知されるので、ここが呼び直される）。
/// </summary>
public sealed class ScaleFontSizeConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var scale = value is double d ? d : 1.0;
        var p = parameter as string ?? "";
        if (TextStyles.IsToken(p)) return TextStyles.Size(p) * scale;
        var baseSize = double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var b) ? b : 12.0;
        return baseSize * scale;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

/// <summary>
/// 文字スタイルのトークンの行高（DIP）。TextBlock.LineHeight には倍率ではなく大きさ × 行高を渡し、
/// LineStackingStrategy="BlockLineHeight" と組にする（ZasDesignSystem implementation/wpf.md「表示の設定」）。
/// </summary>
public sealed class ScaleLineHeightConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var scale = value is double d ? d : 1.0;
        var token = parameter as string ?? "body";
        if (!TextStyles.IsToken(token)) token = "body";
        return TextStyles.Size(token) * TextStyles.LineHeight(token, FontScaleState.Instance.Density) * scale;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

/// <summary>ウィンドウの最小の大きさに UI 倍率を掛ける。ConverterParameter は倍率 1 のときの値。
/// 作業領域を超えると窓が画面に収まらないので、作業領域で頭打ちにする。</summary>
public sealed class ScaleMinSizeConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var scale = value is double d ? d : 1.0;
        var p = parameter as string ?? "0";
        var horizontal = p.StartsWith('w');
        var baseSize = double.TryParse(p.TrimStart('w', 'h'), NumberStyles.Float, CultureInfo.InvariantCulture, out var b) ? b : 0;
        var limit = horizontal ? SystemParameters.WorkArea.Width : SystemParameters.WorkArea.Height;
        return Math.Min(baseSize * scale, limit);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

/// <summary>
/// ConverterParameter に書いた基準の Thickness（"left,top,right,bottom" または "all" の1値）に、
/// バインドされた文字サイズ倍率を掛けて返す。固定 px の余白は、文字サイズ倍率を上げると
/// 拡大された文字に対して相対的に狭く見える（詰まって見える）ため、枠まわりの余白にも使う。
/// 密度で詰めてから倍率を掛ける（<see cref="Spacing"/>）。
/// </summary>
public sealed class ScaleThicknessConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var scale = value is double d ? d : 1.0;
        var density = FontScaleState.Instance.Density;
        var parts = (parameter as string ?? "0").Split(',');
        double P(int i) => Spacing.Of(double.TryParse(parts[Math.Min(i, parts.Length - 1)], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0.0, density);
        return parts.Length >= 4
            ? new Thickness(P(0) * scale, P(1) * scale, P(2) * scale, P(3) * scale)
            : new Thickness(P(0) * scale);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

/// <summary>
/// 枠の中の予告の位置。値は (枠の幅, 枠の高さ, <see cref="SplitPreview"/>?, ドロップ先か)。
/// 分割の下見なら、これから新しくできる側だけが残る余白を返し、ドロップ先なら枠いっぱい（余白 0）、
/// どちらでもなければ null（予告を出さない）。全体と半分を同じ一枚で表すので、切り替えを動きでつなげる。
/// </summary>
public sealed class DropMarginConverter : IMultiValueConverter
{
    public object? Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Length < 4 || values[0] is not double width || values[1] is not double height)
            return null;
        if (values[2] is not SplitPreview preview)
            return values[3] is true ? new Thickness(0) : null;

        if (preview.Axis == DockAxis.Columns)
        {
            var line = width * preview.Ratio;
            return preview.NewIsSecond ? new Thickness(line, 0, 0, 0) : new Thickness(0, 0, width - line, 0);
        }

        var y = height * preview.Ratio;
        return preview.NewIsSecond ? new Thickness(0, y, 0, 0) : new Thickness(0, 0, 0, height - y);
    }

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>設定に書かれた色文字列をそのままブラシにする。不正値は透明扱い。</summary>
public sealed class StringToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string s || s.Length == 0) return Brushes.Transparent;
        try { return (Brush)new BrushConverter().ConvertFromString(s)!; }
        catch (FormatException) { return Brushes.Transparent; }
        catch (NotSupportedException) { return Brushes.Transparent; }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

/// <summary>UI 文字列の <c>[en]</c> タグを落として素の文字列にする。ウィンドウの Title のように
/// OS 側が描く場所は区間ごとにフォントを変えられないため、Views/LocalizedText.cs ではなく
/// こちらを通す。</summary>
public sealed class PlainTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => EnTag.Strip(value as string);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}
