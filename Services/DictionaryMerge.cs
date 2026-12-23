using System.Text.Json.Nodes;

namespace ZasDictWin.Services;

public enum MergeChoice { Local, Remote, Both }

public enum MergeItemKind { Word, Example, Setting }

/// <summary>手元と GitHub で食い違い、どちらを採るか選ばないと決まらない 1 件。</summary>
public sealed class MergeConflict
{
    public required MergeItemKind Kind { get; init; }

    /// <summary>単語・例文の id。<see cref="MergeItemKind.Setting"/> では使わない。</summary>
    public int Id { get; init; }

    /// <summary>同じ id が 1 つの辞書に重なっているときの何番目か。</summary>
    internal int Occurrence { get; init; }

    /// <summary><see cref="MergeItemKind.Setting"/> のときの、辞書ルートのキー名。</summary>
    public string Key { get; init; } = "";

    /// <summary>それぞれの側の内容。無い（削除された）側は null。</summary>
    public JsonNode? Local { get; init; }
    public JsonNode? Remote { get; init; }

    /// <summary>食い違っている項目（単語・例文の直下のキー名）。片側に無いときは空。</summary>
    public IReadOnlyList<string> Fields { get; init; } = Array.Empty<string>();

    /// <summary>同じ id に別の単語（例文）が割り当てられている。</summary>
    public bool IsIdCollision { get; init; }

    public bool CanKeepBoth => Kind != MergeItemKind.Setting && Local is not null && Remote is not null;

    /// <summary>null はまだ選んでいない。</summary>
    public MergeChoice? Choice { get; set; }
}

public readonly record struct MergeCounts(int Added, int Changed, int Removed)
{
    public bool IsZero => Added == 0 && Changed == 0 && Removed == 0;
}

/// <summary>
/// 統合した辞書。<see cref="Incoming"/> は手元から見た変化、<see cref="Outgoing"/> は GitHub から見た変化
/// （次のコミットで送る分）。
/// </summary>
public sealed record MergeResult(JsonObject Root, MergeCounts Incoming, MergeCounts Outgoing);

/// <summary>
/// 辞書（OTM-JSON）の 3 方向の統合。最後に同期した版（base）と比べ、片側だけの変更はそのまま採り、
/// 両側の変更は、片方がもう片方の拡張（追記だけ）ならその拡張を採る。残りを <see cref="Conflicts"/> に挙げる。
/// base が無いときは手元と GitHub だけを比べる。
///
/// ZasDictAndroid の DictionaryMerge.kt と同じ規則にすること（端末によって統合の結果が変わらないように）。
/// </summary>
public sealed class DictionaryMerge
{
    private readonly JsonObject? _base;
    private readonly JsonObject _local;
    private readonly JsonObject _remote;

    public IReadOnlyList<MergeConflict> Conflicts { get; }

    public DictionaryMerge(JsonObject? @base, JsonObject local, JsonObject remote)
    {
        _base = @base;
        _local = local;
        _remote = remote;
        var run = new Run(@base, local, remote, null);
        run.Execute();
        Conflicts = run.Conflicts;
    }

    public bool IsResolved => Conflicts.All(c => c.Choice is not null);

    /// <summary>選択に従って統合する。渡された辞書は書き換えない。</summary>
    public MergeResult Apply()
    {
        if (!IsResolved) throw new InvalidOperationException("unresolved conflicts");

        var b = _base?.DeepClone().AsObject();
        var l = _local.DeepClone().AsObject();
        var r = _remote.DeepClone().AsObject();
        var settled = new HashSet<(MergeItemKind, ItemKey)>();

        foreach (var kind in new[] { MergeItemKind.Word, MergeItemKind.Example })
        {
            var nextId = new[] { b, l, r }.Where(d => d is not null)
                .SelectMany(d => Items(d!, kind).Keys).Select(k => k.Id).DefaultIfEmpty(0).Max() + 1;

            foreach (var c in Conflicts.Where(c => c.Kind == kind && (c.IsIdCollision || c.Choice == MergeChoice.Both)))
            {
                var key = new ItemKey(c.Id, c.Occurrence);
                // 同じ id でも指している単語が側ごとに違う。base の参照はどちらのものとも言えないので、
                // 比較の材料から外す（残すと、片側で参照を外したと誤って読み取られて関連語が消える）。
                if (b is not null)
                {
                    RemoveItem(b, kind, key);
                    if (kind == MergeItemKind.Word && c.Occurrence == 0) RewriteReferences(b, c.Id, null);
                }

                switch (c.Choice)
                {
                    case MergeChoice.Both:
                        // 公開済みの GitHub 側の id は動かさず、手元の側を振り直す。
                        var newId = nextId++;
                        SetId(Items(l, kind)[key], kind, newId);
                        if (kind == MergeItemKind.Word && c.Occurrence == 0) RewriteReferences(l, c.Id, newId);
                        settled.Add((kind, new ItemKey(newId, 0)));
                        break;
                    case MergeChoice.Local:
                        RemoveItem(r, kind, key);
                        if (kind == MergeItemKind.Word && c.Occurrence == 0) RewriteReferences(r, c.Id, null);
                        settled.Add((kind, key));
                        break;
                    default:
                        RemoveItem(l, kind, key);
                        if (kind == MergeItemKind.Word && c.Occurrence == 0) RewriteReferences(l, c.Id, null);
                        break;
                }
            }
        }

        var run = new Run(b, l, r, Conflicts) { Settled = settled };
        var root = run.Execute();
        return new MergeResult(root, Diff(_local, root), Diff(_remote, root));
    }

    // ---- 1 回分の統合 -------------------------------------------------------------------

    internal readonly record struct ItemKey(int Id, int Occurrence);

    private sealed class Run
    {
        private readonly JsonObject? _b;
        private readonly JsonObject _l;
        private readonly JsonObject _r;
        private readonly IReadOnlyList<MergeConflict>? _decided;

        public Run(JsonObject? b, JsonObject l, JsonObject r, IReadOnlyList<MergeConflict>? decided)
        {
            _b = b;
            _l = l;
            _r = r;
            _decided = decided;
        }

        public List<MergeConflict> Conflicts { get; } = new();

        /// <summary>手元にしか無くても、残すと決まっているもの。</summary>
        public HashSet<(MergeItemKind, ItemKey)> Settled { get; init; } = new();

        public JsonObject Execute()
        {
            var words = MergeItems(MergeItemKind.Word);
            var examples = MergeItems(MergeItemKind.Example);
            FixRelations(words);

            // GitHub 側のキー順に合わせ、コミットの差分を小さくする。
            var root = new JsonObject();
            foreach (var key in Keys(_r, _l))
            {
                if (key == "words") root[key] = new JsonArray(words.ToArray<JsonNode?>());
                else if (key == "examples") root[key] = new JsonArray(examples.ToArray<JsonNode?>());
                else MergeSetting(root, key);
            }
            return root;
        }

        private MergeConflict? Decided(MergeItemKind kind, ItemKey key)
            => _decided?.FirstOrDefault(c => c.Kind == kind && c.Id == key.Id && c.Occurrence == key.Occurrence);

        private void MergeSetting(JsonObject root, string key)
        {
            var fields = new FieldMerge(_b is not null, _decided?.FirstOrDefault(c => c.Kind == MergeItemKind.Setting && c.Key == key)?.Choice);
            var merged = fields.Merge(_b?[key], _l[key], _r[key]);
            if (fields.Conflicted)
            {
                Conflicts.Add(new MergeConflict
                {
                    Kind = MergeItemKind.Setting, Key = key,
                    Local = _l[key]?.DeepClone(), Remote = _r[key]?.DeepClone(),
                });
            }
            if (merged is not null) root[key] = merged.DeepClone();
        }

        private List<JsonObject> MergeItems(MergeItemKind kind)
        {
            var b = _b is null ? new() : Items(_b, kind);
            var l = Items(_l, kind);
            var r = Items(_r, kind);
            var result = new List<JsonObject>();
            foreach (var key in r.Keys.Concat(l.Keys.Where(k => !r.ContainsKey(k))))
            {
                if (MergeItem(kind, key, b.GetValueOrDefault(key), l.GetValueOrDefault(key), r.GetValueOrDefault(key)) is { } merged)
                    result.Add(merged.DeepClone().AsObject());
            }
            return result;
        }

        private JsonObject? MergeItem(MergeItemKind kind, ItemKey key, JsonObject? b, JsonObject? l, JsonObject? r)
        {
            var choice = Decided(kind, key)?.Choice;
            if (l is null || r is null)
            {
                var only = (l ?? r)!;
                if (b is null)
                {
                    // 比べる相手の無い初回は、GitHub に無いのが手元で足したからなのか GitHub で消したからなのか分からない。
                    if (l is null || _b is not null || Settled.Contains((kind, key))) return only;
                }
                else if (ItemEquals(kind, only, b)) return null;

                return choice switch
                {
                    MergeChoice.Local => l,
                    MergeChoice.Remote => r,
                    _ => Report(Array.Empty<string>(), false, b is null ? MergeChoice.Local : null),
                };
            }

            var merged = new JsonObject();
            var fields = new List<string>();
            foreach (var name in Keys(r, l))
            {
                if (MergeField(kind, name, b, l[name], r[name], choice, out var conflicted) is { } value) merged[name] = value.DeepClone();
                if (conflicted) fields.Add(name);
            }

            if (b is null && !ValueEquals(TitleNode(l, kind), TitleNode(r, kind)))
            {
                var differing = Keys(r, l).Where(n => !FieldEquals(kind, n, l[n], r[n])).ToList();
                // 初回で見出しだけが違うなら、別の単語ではなく改名と見る。
                var renamed = _b is null && differing.All(n => n == TitleField(kind));
                return Report(differing, !renamed, renamed ? null : MergeChoice.Both);
            }
            if (fields.Count > 0) Report(fields, false, null);
            return merged;

            JsonObject? Report(IReadOnlyList<string> differing, bool collision, MergeChoice? initial)
            {
                Conflicts.Add(new MergeConflict
                {
                    Kind = kind, Id = key.Id, Occurrence = key.Occurrence,
                    Local = l?.DeepClone(), Remote = r?.DeepClone(),
                    Fields = differing, IsIdCollision = collision, Choice = initial,
                });
                return choice == MergeChoice.Local ? l : r ?? l;
            }
        }

        private static JsonNode? MergeField(MergeItemKind kind, string name, JsonObject? b, JsonNode? l, JsonNode? r,
                                            MergeChoice? choice, out bool conflicted)
        {
            conflicted = false;
            if (FieldEquals(kind, name, l, r)) return r ?? l;
            if (b is not null && FieldEquals(kind, name, l, b[name])) return r;
            if (b is not null && FieldEquals(kind, name, r, b[name])) return l;
            if (SetKey(kind, name) is { } key) return MergeSet(b?[name] as JsonArray, l as JsonArray, r as JsonArray, key);

            var (pl, pr) = (Project(kind, name, l), Project(kind, name, r));
            var field = new FieldMerge(b is not null, choice);
            var merged = field.Merge(Project(kind, name, b?[name]), pl, pr);
            conflicted = field.Conflicted;
            // 片側をそのまま採ったときは、比較のために落としたキーの残っている元の値を返す。
            return ReferenceEquals(merged, pl) ? l : ReferenceEquals(merged, pr) ? r : merged;
        }

        /// <summary>片側の改名・削除を、もう片側で足した関連語にも行き渡らせる。</summary>
        private void FixRelations(List<JsonObject> words)
        {
            static Dictionary<int, string> Forms(IEnumerable<JsonObject> items)
            {
                var forms = new Dictionary<int, string>();
                foreach (var w in items) forms.TryAdd(IdOf(w, MergeItemKind.Word), Text(TitleNode(w, MergeItemKind.Word)));
                return forms;
            }

            var final = Forms(words);
            var left = Forms(Items(_l, MergeItemKind.Word).Values);
            var right = Forms(Items(_r, MergeItemKind.Word).Values);

            foreach (var word in words)
            {
                if (word["relations"] is not JsonArray relations) continue;
                foreach (var relation in relations.OfType<JsonObject>().ToList())
                {
                    if (relation["entry"] is not JsonObject entry || AsInt(entry["id"]) is not { } id) continue;
                    var inLocal = left.TryGetValue(id, out var lf);
                    var inRemote = right.TryGetValue(id, out var rf);
                    if (!final.TryGetValue(id, out var form))
                    {
                        // どちらにも元から無い id への参照は、統合で生じたものではないので触らない。
                        if (inLocal || inRemote) relations.Remove(relation);
                    }
                    else if ((inLocal && lf != form) || (inRemote && rf != form))
                    {
                        entry["form"] = form;
                    }
                }
            }
        }
    }

    /// <summary>1 項目の統合。食い違う箇所は選んだ側（未選択なら GitHub）を採り、<see cref="Conflicted"/> を立てる。</summary>
    private sealed class FieldMerge
    {
        private readonly bool _hasBase;
        private readonly MergeChoice? _choice;

        public FieldMerge(bool hasBase, MergeChoice? choice)
        {
            _hasBase = hasBase;
            _choice = choice;
        }

        public bool Conflicted { get; private set; }

        public JsonNode? Merge(JsonNode? b, JsonNode? l, JsonNode? r)
        {
            if (ValueEquals(l, r)) return r ?? l;
            if (_hasBase && ValueEquals(l, b)) return r;
            if (_hasBase && ValueEquals(r, b)) return l;
            // base にあったものを片側が消しているときは、拡張に見えても消したことを取り消してしまう。
            if (Extends(r, l) && (!_hasBase || Extends(l, b))) return r;
            if (Extends(l, r) && (!_hasBase || Extends(r, b))) return l;
            if (l is JsonObject lo && r is JsonObject ro)
            {
                var merged = new JsonObject();
                foreach (var key in Keys(ro, lo))
                {
                    if (Merge((b as JsonObject)?[key], lo[key], ro[key]) is { } value) merged[key] = value.DeepClone();
                }
                return merged;
            }
            Conflicted = true;
            return _choice == MergeChoice.Local ? l : r;
        }
    }

    // ---- 並びを集合として扱う項目 ----------------------------------------------------------

    private static Func<JsonNode?, string>? SetKey(MergeItemKind kind, string field) => (kind, field) switch
    {
        (_, "tags") => Text,
        (MergeItemKind.Word, "relations") => n => $"{Text(n?["title"])}\n{Text(n?["entry"]?["id"])}",
        (MergeItemKind.Example, "words") => n => Text(n?["id"]),
        _ => null,
    };

    private static JsonArray MergeSet(JsonArray? b, JsonArray? l, JsonArray? r, Func<JsonNode?, string> key)
    {
        var inBase = (b ?? new()).Select(key).ToHashSet();
        var inLocal = (l ?? new()).Select(key).ToHashSet();
        var inRemote = (r ?? new()).Select(key).ToHashSet();
        var kept = (r ?? new()).Where(n => inLocal.Contains(key(n)) || !inBase.Contains(key(n)))
            .Concat((l ?? new()).Where(n => !inRemote.Contains(key(n)) && !inBase.Contains(key(n))));
        return new JsonArray(kept.Select(n => n?.DeepClone()).ToArray());
    }

    // ---- 比較 ---------------------------------------------------------------------------

    private static bool FieldEquals(MergeItemKind kind, string field, JsonNode? a, JsonNode? b)
        => ValueEquals(a, b) || ValueEquals(Project(kind, field, a), Project(kind, field, b));

    /// <summary>
    /// 比べる部分だけを取り出す。ZasDictWin は保存時に、訳語などの中の知らないキーを落とし、例文の offer を補う。
    /// そのまま比べると、編集していない単語まで変更したことになってしまう。
    /// </summary>
    private static JsonNode? Project(MergeItemKind kind, string field, JsonNode? value)
    {
        JsonArray Each(Func<JsonObject, JsonNode?> map)
            => new(((JsonArray)value!).Select(n => n is JsonObject o ? map(o) : n?.DeepClone()).ToArray());
        static JsonObject Pick(JsonObject o, params string[] keys)
            => new(keys.Select(k => KeyValuePair.Create(k, o[k]?.DeepClone())));

        return (kind, field, value) switch
        {
            (MergeItemKind.Word, "translations", JsonArray) => Each(o => Pick(o, "title", "forms")),
            (MergeItemKind.Word, "contents", JsonArray) => Each(o => Pick(o, "title", "text")),
            (MergeItemKind.Word, "variations", JsonArray) => Each(o => Pick(o, "title", "form")),
            // 参照先の form は参照先の改名で一斉に変わる。改名は参照先の単語の側で扱う。
            (MergeItemKind.Word, "relations", JsonArray)
                => Each(o => new JsonObject { ["title"] = o["title"]?.DeepClone(), ["id"] = o["entry"]?["id"]?.DeepClone() }),
            (MergeItemKind.Example, "words", JsonArray) => Each(o => Pick(o, "id")),
            (MergeItemKind.Example, "offer", JsonObject o)
                => IsEmpty(o["catalog"]) && AsInt(o["number"]) is null or 0 ? null : Pick(o, "catalog", "number"),
            _ => value,
        };
    }

    private static bool ItemEquals(MergeItemKind kind, JsonObject a, JsonObject b)
        => Keys(a, b).All(k => FieldEquals(kind, k, a[k], b[k]));

    /// <summary>空の値は、キーが無いのと同じに扱う（アプリによって空の配列を書いたり省いたりするため）。</summary>
    private static bool IsEmpty(JsonNode? n) => n switch
    {
        null => true,
        JsonArray a => a.Count == 0,
        JsonObject o => o.All(p => IsEmpty(p.Value)),
        JsonValue v => v.TryGetValue<string>(out var s) && s.Length == 0,
        _ => false,
    };

    internal static bool ValueEquals(JsonNode? a, JsonNode? b) => (a, b) switch
    {
        _ when IsEmpty(a) || IsEmpty(b) => IsEmpty(a) && IsEmpty(b),
        (JsonObject x, JsonObject y) => Keys(x, y).All(k => ValueEquals(x[k], y[k])),
        (JsonArray x, JsonArray y) => x.Count == y.Count && x.Zip(y).All(p => ValueEquals(p.First, p.Second)),
        (JsonValue x, JsonValue y) => IsText(x) == IsText(y) && Text(x) == Text(y),
        _ => false,
    };

    /// <summary><paramref name="a"/> が <paramref name="b"/> の内容を全てそのまま含むか（足しただけか）。</summary>
    internal static bool Extends(JsonNode? a, JsonNode? b)
    {
        if (IsEmpty(b)) return true;
        switch (a, b)
        {
            case (JsonObject x, JsonObject y):
                return y.All(p => Extends(x[p.Key], p.Value));
            case (JsonArray x, JsonArray y):
                var next = 0;
                foreach (var item in x)
                {
                    if (next < y.Count && Extends(item, y[next])) next++;
                }
                return next == y.Count;
            default:
                return ValueEquals(a, b);
        }
    }

    private static bool IsText(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out _);

    private static string Text(JsonNode? n)
        => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : n?.ToJsonString() ?? "";

    private static int? AsInt(JsonNode? n) => n is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;

    // ---- 単語・例文の出し入れ -----------------------------------------------------------

    private static IEnumerable<string> Keys(JsonObject first, JsonObject second)
        => first.Select(p => p.Key).Concat(second.Select(p => p.Key).Where(k => !first.ContainsKey(k)));

    private static string ArrayName(MergeItemKind kind) => kind == MergeItemKind.Word ? "words" : "examples";

    /// <summary>「同じ単語（例文）か」を見分ける項目。</summary>
    private static string TitleField(MergeItemKind kind) => kind == MergeItemKind.Word ? "entry" : "sentence";

    private static JsonNode? TitleNode(JsonObject item, MergeItemKind kind)
        => kind == MergeItemKind.Word ? item["entry"]?["form"] : item["sentence"];

    private static int IdOf(JsonObject item, MergeItemKind kind)
        => AsInt(kind == MergeItemKind.Word ? item["entry"]?["id"] : item["id"]) ?? 0;

    /// <summary>登録順のまま id で引けるようにする。id の重なった壊れた辞書でも、統合で単語を落とさない。</summary>
    private static Dictionary<ItemKey, JsonObject> Items(JsonObject root, MergeItemKind kind)
    {
        var items = new Dictionary<ItemKey, JsonObject>();
        var seen = new Dictionary<int, int>();
        foreach (var item in (root[ArrayName(kind)] as JsonArray ?? new()).OfType<JsonObject>())
        {
            var id = IdOf(item, kind);
            var occurrence = seen.GetValueOrDefault(id);
            seen[id] = occurrence + 1;
            items.Add(new ItemKey(id, occurrence), item);
        }
        return items;
    }

    private static void RemoveItem(JsonObject root, MergeItemKind kind, ItemKey key)
    {
        if (Items(root, kind).TryGetValue(key, out var item)) ((JsonArray)root[ArrayName(kind)]!).Remove(item);
    }

    private static void SetId(JsonObject item, MergeItemKind kind, int newId)
    {
        if (kind == MergeItemKind.Word)
        {
            item["entry"]!["id"] = newId;
            return;
        }
        // 自作の例文は、出典の番号に例文自身の id を入れる決まり。
        if (item["offer"] is JsonObject offer && Text(offer["catalog"]) == Const.ExampleCatalogSelf
            && AsInt(offer["number"]) == IdOf(item, kind))
            offer["number"] = newId;
        item["id"] = newId;
    }

    /// <summary>単語 <paramref name="id"/> への参照（関連語・例文の単語）を付け替える。null なら外す。</summary>
    private static void RewriteReferences(JsonObject root, int id, int? newId)
    {
        void Rewrite(JsonArray? references, Func<JsonObject, JsonObject?> holder)
        {
            foreach (var reference in (references ?? new()).OfType<JsonObject>().ToList())
            {
                if (holder(reference) is not { } h || AsInt(h["id"]) != id) continue;
                if (newId is { } n) h["id"] = n;
                else references!.Remove(reference);
            }
        }

        foreach (var word in Items(root, MergeItemKind.Word).Values) Rewrite(word["relations"] as JsonArray, o => o["entry"] as JsonObject);
        foreach (var example in Items(root, MergeItemKind.Example).Values) Rewrite(example["words"] as JsonArray, o => o);
    }

    private static MergeCounts Diff(JsonObject from, JsonObject to)
    {
        int added = 0, changed = 0, removed = 0;
        foreach (var kind in new[] { MergeItemKind.Word, MergeItemKind.Example })
        {
            var (a, b) = (Items(from, kind), Items(to, kind));
            added += b.Keys.Count(k => !a.ContainsKey(k));
            removed += a.Keys.Count(k => !b.ContainsKey(k));
            changed += b.Count(p => a.TryGetValue(p.Key, out var old) && !ItemEquals(kind, old, p.Value));
        }
        changed += Keys(from, to).Count(k => k is not ("words" or "examples") && !ValueEquals(from[k], to[k]));
        return new MergeCounts(added, changed, removed);
    }
}
