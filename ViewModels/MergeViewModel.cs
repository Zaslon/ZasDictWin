using System.Text.Json.Nodes;
using ZasDictWin.Resources;
using ZasDictWin.Services;

namespace ZasDictWin.ViewModels;

/// <summary>GitHub から読み込むときに、手元と食い違う項目を並べて残す側を選ぶ画面。中央のモーダルとして出す。</summary>
public sealed class MergeViewModel : OverlayViewModel
{
    /// <param name="targets">統合の結果を書き込むファイルの説明。</param>
    public MergeViewModel(DictionaryMerge merge, string targets)
    {
        Title = Strings.Merge_Title;
        Merge = merge;
        Targets = targets;
        Rows = merge.Conflicts.Select(c => new MergeRowViewModel(c, OnRowChanged)).ToList();
    }

    public DictionaryMerge Merge { get; }

    public string Targets { get; }

    public IReadOnlyList<MergeRowViewModel> Rows { get; }

    public bool IsResolved => Merge.IsResolved;

    /// <summary>閉じると失われる選択があるか。</summary>
    public bool HasSelections => Rows.Any(r => r.IsChanged);

    public string RemainingText => string.Format(Strings.Merge_Remaining, Rows.Count(r => r.IsUnchosen), Rows.Count);

    internal void SelectAll(MergeChoice side)
    {
        foreach (var row in Rows) row.Choose(side);
    }

    private void OnRowChanged()
    {
        Raise(nameof(IsResolved));
        Raise(nameof(RemainingText));
    }
}

public sealed class MergeRowViewModel : ViewModelBase
{
    private readonly Action _changed;
    private readonly MergeChoice? _initial;

    public MergeRowViewModel(MergeConflict conflict, Action changed)
    {
        Conflict = conflict;
        _changed = changed;
        _initial = conflict.Choice;
        Heading = conflict.Kind == MergeItemKind.Setting ? conflict.Key : string.Join(" / ",
            new[] { TitleOf(conflict.Local), TitleOf(conflict.Remote) }.Where(t => t.Length > 0).Distinct());
        KindText = conflict.Kind switch
        {
            MergeItemKind.Word => Strings.Merge_KindWord,
            MergeItemKind.Example => Strings.Merge_KindExample,
            _ => Strings.Merge_KindSetting,
        };
        Reason = conflict switch
        {
            { IsIdCollision: true } => string.Format(Strings.Merge_ReasonIdCollision, conflict.Id),
            { Kind: MergeItemKind.Setting } => Strings.Merge_ReasonBothChanged,
            { Local: null } => Strings.Merge_ReasonLocalMissing,
            // 初期値があるのは、基準が無く追加か削除か見分けられないとき（DictionaryMerge）。
            { Remote: null, Choice: not null } => Strings.Merge_ReasonRemoteUnknown,
            { Remote: null } => Strings.Merge_ReasonRemoteMissing,
            _ => Strings.Merge_ReasonBothChanged,
        };
        LocalText = Describe(conflict.Local);
        RemoteText = Describe(conflict.Remote);
    }

    public MergeConflict Conflict { get; }
    public string Heading { get; }
    public string KindText { get; }
    public string Reason { get; }
    public string LocalText { get; }
    public string RemoteText { get; }
    public bool CanKeepBoth => Conflict.CanKeepBoth;

    public bool IsChanged => Conflict.Choice != _initial;
    public bool IsUnchosen => Conflict.Choice is null;

    // ラジオボタンは選ばれたときも外れたときも書き込んでくる。外れた側の false は無視する。
    public bool IsLocal { get => Conflict.Choice == MergeChoice.Local; set { if (value) Choose(MergeChoice.Local); } }
    public bool IsRemote { get => Conflict.Choice == MergeChoice.Remote; set { if (value) Choose(MergeChoice.Remote); } }
    public bool IsBoth { get => Conflict.Choice == MergeChoice.Both; set { if (value) Choose(MergeChoice.Both); } }

    internal void Choose(MergeChoice choice)
    {
        if (Conflict.Choice == choice) return;
        Conflict.Choice = choice;
        Raise(nameof(IsUnchosen));
        Raise(nameof(IsLocal));
        Raise(nameof(IsRemote));
        Raise(nameof(IsBoth));
        _changed();
    }

    private static string TitleOf(JsonNode? item)
        => (Text(item?["entry"]?["form"]) is { Length: > 0 } form ? form : Text(item?["sentence"])).ReplaceLineEndings(" ");

    private string Describe(JsonNode? item)
    {
        if (item is null) return Strings.Merge_Missing;
        if (Conflict.Kind == MergeItemKind.Setting || item is not JsonObject o) return Limit(Text(item));
        // 片側にしか無いときは見比べる項目が無いので、何が残る・消えるのかが分かる項目を出す。
        var fields = Conflict.Fields.Count > 0 ? Conflict.Fields
            : Conflict.Kind == MergeItemKind.Word ? new[] { "translations", "contents" } : new[] { "translation" };
        return string.Join(Environment.NewLine, fields.Select(f => $"{Label(f)}: {Limit(Value(f, o[f]))}"));
    }

    private string Label(string field) => (Conflict.Kind, field) switch
    {
        (_, "entry") => Strings.Merge_FieldForm,
        (_, "translations" or "translation") => Strings.Label_Translation,
        (_, "contents") => Strings.Label_Content,
        (_, "variations") => Strings.Label_Variations,
        (_, "relations") => Strings.Merge_FieldRelations,
        (_, "tags") => Strings.Label_Tags,
        (_, "sentence") => Strings.Merge_FieldSentence,
        (_, "supplement") => Strings.Merge_FieldSupplement,
        (_, "offer") => Strings.Merge_FieldOffer,
        (MergeItemKind.Example, "words") => Strings.Merge_FieldWords,
        _ => field,
    };

    private static string Value(string field, JsonNode? value)
    {
        IEnumerable<string> Each(Func<JsonNode?, string> map) => (value as JsonArray ?? new()).Select(map);
        var text = field switch
        {
            "entry" => Text(value?["form"]),
            "translations" => string.Join(Environment.NewLine, Each(t => $"［{Text(t?["title"])}］{string.Join(", ", (t?["forms"] as JsonArray ?? new()).Select(Text))}")),
            "contents" => string.Join(Environment.NewLine, Each(c => $"{Text(c?["title"])}: {Text(c?["text"])}")),
            "variations" => string.Join(", ", Each(v => $"{Text(v?["title"])}: {Text(v?["form"])}")),
            "relations" => string.Join(", ", Each(r => $"{Text(r?["title"])}: {Text(r?["entry"]?["form"])}")),
            "tags" => string.Join(", ", Each(Text)),
            "words" => string.Join(", ", Each(w => $"id:{Text(w?["id"])}")),
            "offer" => $"{Text(value?["catalog"])} {Text(value?["number"])}".Trim(),
            _ => Text(value),
        };
        return text.Length == 0 ? Strings.Merge_Missing : text;
    }

    private static string Text(JsonNode? n)
        => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : OtmJsonIo.PrettyPrint(n);

    /// <summary>凡例のような長文で一覧が埋まらないようにする。</summary>
    private static string Limit(string text) => text.Length <= 600 ? text : text[..600] + "…";
}
