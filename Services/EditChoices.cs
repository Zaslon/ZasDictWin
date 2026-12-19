using System.Text.Json.Nodes;

namespace ZasDictWin.Services;

/// <summary>訳語に付けるタグ 1 つ。<paramref name="Name"/> が【】の中に書く文字。</summary>
public sealed record TagChoice(string Name, string Meaning)
{
    /// <summary>プルダウンの表示。「挨拶｜挨拶」のように意味が名前と同じなら名前だけにする。</summary>
    public string Label => Meaning.Length == 0 || Meaning == Name ? Name : $"{Name} — {Meaning}";
}

/// <summary>
/// 単語エディタの品詞とタグのプルダウンに出す選択肢。辞書 JSON の最上位 <see cref="Key"/> に持ち、ZasDictAndroid と同じ形で読み書きする。
/// 凡例から拾わないのは、凡例では上位分類（疑問詞）と下位分類（疑問名詞など）のどちらを選ばせるかを書き分けられないため。
/// 品詞が空の辞書では choices.json の Pos を使う。タグが空の辞書ではタグを付ける入口を出さない。
/// </summary>
public sealed record EditChoices(IReadOnlyList<string> PartsOfSpeech, IReadOnlyList<TagChoice> TranslationTags)
{
    public const string Key = "zasDict";
    private const string PosKey = "partsOfSpeech";
    private const string TagsKey = "translationTags";

    public static readonly EditChoices Empty = new(Array.Empty<string>(), Array.Empty<TagChoice>());

    /// <summary>設定画面の入力欄に出す形。<see cref="Parse"/> で読み戻せる。</summary>
    public string PosText => string.Join(Environment.NewLine, PartsOfSpeech);
    public string TagText => string.Join(Environment.NewLine, TranslationTags.Select(t => t.Meaning.Length == 0 ? t.Name : $"{t.Name}={t.Meaning}"));

    public bool SameAs(EditChoices other) =>
        PartsOfSpeech.SequenceEqual(other.PartsOfSpeech) && TranslationTags.SequenceEqual(other.TranslationTags);

    public static EditChoices Read(JsonObject root)
    {
        if (root[Key] is not JsonObject z) return Empty;
        var pos = new List<string>();
        if (z[PosKey] is JsonArray pa)
            foreach (var n in pa)
                if (AsString(n) is { Length: > 0 } p && !pos.Contains(p)) pos.Add(p);
        var tags = new List<TagChoice>();
        if (z[TagsKey] is JsonArray ta)
            foreach (var o in ta.OfType<JsonObject>())
            {
                var name = AsString(o["name"]);
                if (name.Length == 0 || tags.Any(t => t.Name == name)) continue;
                tags.Add(new TagChoice(name, AsString(o["meaning"])));
            }
        return new EditChoices(pos, tags);
    }

    /// <summary>空の一覧はキーごと外す。zasDict の中に他のキーがあれば残す。</summary>
    public void WriteTo(JsonObject root)
    {
        var z = root[Key] as JsonObject ?? new JsonObject();
        if (PartsOfSpeech.Count == 0) z.Remove(PosKey);
        else z[PosKey] = new JsonArray(PartsOfSpeech.Select(p => (JsonNode)JsonValue.Create(p)!).ToArray());
        if (TranslationTags.Count == 0) z.Remove(TagsKey);
        else z[TagsKey] = new JsonArray(TranslationTags.Select(t => (JsonNode)new JsonObject { ["name"] = t.Name, ["meaning"] = t.Meaning }).ToArray());
        if (z.Count == 0) root.Remove(Key);
        else if (z.Parent is null) root[Key] = z;
    }

    /// <summary>
    /// 設定画面の入力欄を読む。品詞は 1 行に 1 つ、タグは 1 行に「名前=意味」（意味は省略可）。
    /// 空行と 2 度目以降の同じ名前は捨てる。読めない行があれば null を返し、<paramref name="badLine"/> にその行を入れる。
    /// </summary>
    public static EditChoices? Parse(string posText, string tagText, out string badLine)
    {
        badLine = "";
        var pos = Lines(posText).Distinct().ToList();
        var tags = new List<TagChoice>();
        foreach (var line in Lines(tagText))
        {
            var i = line.IndexOf('=');
            var name = (i < 0 ? line : line[..i]).Trim();
            var meaning = i < 0 ? "" : line[(i + 1)..].Trim();
            // 【】を含む名前は保存時に【名前】と書いたとき、どこまでがタグか読み戻せなくなる。
            if (name.Length == 0 || name.IndexOfAny(['【', '】']) >= 0) { badLine = line; return null; }
            if (tags.All(t => t.Name != name)) tags.Add(new TagChoice(name, meaning));
        }
        return new EditChoices(pos, tags);
    }

    private static IEnumerable<string> Lines(string text) =>
        text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0);

    private static string AsString(JsonNode? n) =>
        n is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : "";
}
