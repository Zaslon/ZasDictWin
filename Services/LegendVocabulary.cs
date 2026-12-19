namespace ZasDictWin.Services;

/// <summary>訳語に付けるタグ 1 つ。<paramref name="Name"/> が【】の中に書く文字。</summary>
public sealed record LegendTag(string Name, string Meaning)
{
    /// <summary>プルダウンの表示。「挨拶｜挨拶」のように意味が名前と同じなら名前だけにする。</summary>
    public string Label => Meaning.Length == 0 || Meaning == Name ? Name : $"{Name} — {Meaning}";
}

/// <summary>
/// 辞書の凡例（legend の Markdown）から拾う、編集画面のプルダウンの語彙。
/// 品詞は「## 品詞」の下にある「###」見出し、タグは先頭列の見出しが「タグ」の表の各行。
/// 凡例をこの形で書いていない辞書では空になり、品詞は choices.json の Pos に戻る。
/// </summary>
public sealed record LegendVocabulary(IReadOnlyList<string> PartsOfSpeech, IReadOnlyList<LegendTag> TranslationTags)
{
    public static readonly LegendVocabulary Empty = new(Array.Empty<string>(), Array.Empty<LegendTag>());

    public static LegendVocabulary Parse(string? markdown)
    {
        var pos = new List<string>();
        var tags = new List<LegendTag>();
        var inPosSection = false;

        foreach (var node in MarkdownParser.Parse(markdown))
        {
            switch (node)
            {
                case MdHeading { Level: <= 2 } h:
                    inPosSection = h.Level == 2 && Plain(h.Inlines) == Const.LegendPosHeading;
                    break;
                case MdHeading { Level: 3 } h when inPosSection:
                    if (Plain(h.Inlines) is { Length: > 0 } p && !pos.Contains(p)) pos.Add(p);
                    break;
                case MdTable t when t.Head.Cells.Count > 0 && Plain(t.Head.Cells[0]) == Const.LegendTagColumn:
                    foreach (var row in t.Body)
                    {
                        var name = row.Cells.Count > 0 ? Plain(row.Cells[0]) : "";
                        if (name.Length == 0 || tags.Any(x => x.Name == name)) continue;
                        tags.Add(new LegendTag(name, row.Cells.Count > 1 ? Plain(row.Cells[1]) : ""));
                    }
                    break;
            }
        }
        return new LegendVocabulary(pos, tags);
    }

    private static string Plain(IEnumerable<MdInline> inlines) => string.Concat(inlines.Select(i => i switch
    {
        MdText x => x.Value,
        MdCodeSpan x => x.Value,
        MdLink x => Plain(x.Children),
        MdEm x => Plain(x.Children),
        MdStrong x => Plain(x.Children),
        MdStrike x => Plain(x.Children),
        _ => " ",
    })).Trim();
}
