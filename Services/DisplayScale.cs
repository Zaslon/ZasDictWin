namespace ZasDictWin.Services;

/// <summary>密度。<see cref="Compact"/> は文字の大きさを変えずに、余白と行の間を詰める。</summary>
public enum Density { Standard, Compact }

/// <summary>
/// ZasDesignSystem tokens.md「文字スタイル」「表示の設定」の値。
/// XAML からは ScaleFontSizeConverter の ConverterParameter にトークン名（"body" など）を書いて引く。
/// 文字の大きさは密度によらない。詰めるときに文字まで小さくすると、文字の大きさの設定と区別が付かなくなる。
/// </summary>
public static class TextStyles
{
    private readonly record struct Style(double Size, double LineHeight, double CompactLineHeight);

    private static readonly Dictionary<string, Style> Table = new()
    {
        ["display"] = new(48, 1.4, 1.3),
        ["h1"] = new(28, 1.5, 1.4),
        ["h2"] = new(20, 1.5, 1.4),
        ["h3"] = new(18, 1.6, 1.4),
        ["body"] = new(16, 1.7, 1.5),
        ["dense"] = new(16, 1.3, 1.2),
        ["oneline"] = new(16, 1.0, 1.0),
        ["mono"] = new(16, 1.5, 1.4),
        ["small"] = new(14, 1.3, 1.2),
    };

    // 1.0 未満はユーザが自ら小さくするためのもの。デザインは 1.0 で行う（tokens.md「表示の設定」）。
    public const double MinFontScale = 10 / 16.0;
    public const double MinUiScale = 0.75;
    public const double MaxScale = 2.0;

    public static bool IsToken(string name) => Table.ContainsKey(name);

    /// <summary>倍率を掛ける前の大きさ（px）。</summary>
    public static double Size(string token) => Table[token].Size;

    /// <summary>行高（大きさに対する比）。詰めるときは行の間を狭める。</summary>
    public static double LineHeight(string token, Density density)
    {
        var s = Table[token];
        return density == Density.Compact ? s.CompactLineHeight : s.LineHeight;
    }

    /// <summary>
    /// 文字の大きさの選択肢を本文の大きさ（px）で返す（10〜32）。
    /// ユーザは倍率より結果の大きさの方が選びやすい（tokens.md「表示の設定」）。
    /// </summary>
    public static IReadOnlyList<int> BodySizeChoices()
    {
        var body = Size("body");
        var list = new List<int>();
        for (var px = (int)Math.Round(body * MinFontScale); px <= body * MaxScale + 0.001; px += 2) list.Add(px);
        return list;
    }

    /// <summary>本文の大きさ（px）から font-scale を求める。</summary>
    public static double ScaleForBody(int px) => ClampFont(px / Size("body"));

    public static double ClampFont(double scale) => Math.Clamp(scale, MinFontScale, MaxScale);

    public static double ClampUi(double scale) => Math.Clamp(scale, MinUiScale, MaxScale);

    /// <summary>font-scale を、選択肢のうち最も近い本文の大きさに丸める。</summary>
    public static int NearestBody(double scale)
    {
        var target = Size("body") * scale;
        return BodySizeChoices().MinBy(px => Math.Abs(px - target));
    }

    /// <summary>font-scale を選択肢 1 つぶん動かす（Ctrl＋ホイール・Ctrl＋＋／－）。</summary>
    public static double StepScale(double scale, int steps)
    {
        var choices = BodySizeChoices();
        var index = choices.ToList().IndexOf(NearestBody(scale));
        var next = Math.Clamp(index + steps, 0, choices.Count - 1);
        return ScaleForBody(choices[next]);
    }

    /// <summary>UI 倍率の選択肢（%）。</summary>
    public static IReadOnlyList<int> UiScaleChoices { get; } = new[] { 75, 100, 125, 150, 175, 200 };
}

/// <summary>
/// 密度による余白（Padding・Margin）の詰め方。XAML からは {v:Space} で引く。
/// 詰めるときは余白を半分にする。ただし 4 未満の値は詰めない。1〜3 の値は余白ではなく、
/// 枠線を重ねる・下線の分だけずらすといった見た目の継ぎ目の調整で、変えると線がずれる。
/// 最小の高さ（MinHeight）は詰めない。操作の範囲を狭めると押し違いが増える（tokens.md の size-control-*・size-target-*）。
/// </summary>
public static class Spacing
{
    public const double CompactFactor = 0.5;
    public const double SmallestCompacted = 4;

    public static double Of(double value, Density density)
        => density == Density.Compact && Math.Abs(value) >= SmallestCompacted
            ? Math.Round(value * CompactFactor, MidpointRounding.AwayFromZero)
            : value;
}
