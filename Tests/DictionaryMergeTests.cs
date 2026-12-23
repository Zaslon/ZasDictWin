using System.Text.Json.Nodes;
using ZasDictWin.Services;

namespace ZasDictWin.Tests;

public class DictionaryMergeTests
{
    private static JsonObject Word(int id, string form, string translation = "t", params (string Title, int Id, string Form)[] relations) => new()
    {
        ["entry"] = new JsonObject { ["id"] = id, ["form"] = form },
        ["translations"] = new JsonArray(new JsonObject { ["title"] = "名詞", ["forms"] = new JsonArray(translation.Split(',').Select(f => (JsonNode)f).ToArray()) }),
        ["tags"] = new JsonArray(),
        ["relations"] = new JsonArray(relations.Select(r => (JsonNode)new JsonObject
        {
            ["title"] = r.Title, ["entry"] = new JsonObject { ["id"] = r.Id, ["form"] = r.Form },
        }).ToArray()),
    };

    private static JsonObject Example(int id, string sentence, params int[] words) => new()
    {
        ["id"] = id, ["sentence"] = sentence,
        ["words"] = new JsonArray(words.Select(w => (JsonNode)new JsonObject { ["id"] = w }).ToArray()),
        ["offer"] = new JsonObject { ["catalog"] = "自作", ["number"] = id },
    };

    private static JsonObject Dict(params JsonObject[] words) => new() { ["words"] = new JsonArray(words) };

    private static JsonObject With(JsonObject dict, params JsonObject[] examples)
    {
        dict["examples"] = new JsonArray(examples);
        return dict;
    }

    private static JsonObject Find(MergeResult result, int id)
        => result.Root["words"]!.AsArray().Single(w => (int)w!["entry"]!["id"]! == id)!.AsObject();

    private static string Forms(MergeResult result)
        => string.Join(" ", result.Root["words"]!.AsArray().Select(w => $"{w!["entry"]!["id"]}:{w["entry"]!["form"]}"));

    private static string Relations(JsonObject word)
        => string.Join(" ", word["relations"]!.AsArray().Select(r => $"{r!["title"]}:{r["entry"]!["id"]}:{r["entry"]!["form"]}"));

    private static string Translation(JsonObject word) => string.Join(",", word["translations"]![0]!["forms"]!.AsArray().Select(f => (string)f!));

    // ---- 自動で決まるもの ----------------------------------------------------------------

    [Fact]
    public void OneSidedChanges_AreMergedWithoutConflict()
    {
        var b = Dict(Word(1, "a"), Word(2, "b"), Word(3, "c"), Word(4, "d"));
        var l = Dict(Word(1, "a", "L"), Word(2, "b"), Word(4, "d"), Word(5, "e"));   // 1 を編集、3 を削除、5 を追加
        var r = Dict(Word(1, "a"), Word(2, "b", "R"), Word(3, "c"), Word(6, "f"));   // 2 を編集、4 を削除、6 を追加

        var merge = new DictionaryMerge(b, l, r);
        Assert.Empty(merge.Conflicts);
        var result = merge.Apply();

        Assert.Equal("1:a 2:b 6:f 5:e", Forms(result));
        Assert.Equal(("L", "R"), (Translation(Find(result, 1)), Translation(Find(result, 2))));
        Assert.Equal(new MergeCounts(1, 1, 1), result.Incoming);
        Assert.Equal(new MergeCounts(1, 1, 1), result.Outgoing);
    }

    [Fact]
    public void Extension_IsTakenWithoutBase()
    {
        var merge = new DictionaryMerge(null, Dict(Word(1, "a", "x")), Dict(Word(1, "a", "x,y"), Word(2, "b")));

        Assert.Empty(merge.Conflicts);
        var result = merge.Apply();
        Assert.Equal("x,y", Translation(Find(result, 1)));
        Assert.True(result.Outgoing.IsZero);
    }

    [Fact]
    public void Extension_DoesNotRestoreWhatTheOtherSideRemoved()
    {
        var merge = new DictionaryMerge(Dict(Word(1, "a", "x,y")), Dict(Word(1, "a", "x")), Dict(Word(1, "a", "x,y,z")));
        Assert.Equal(new[] { "translations" }, Assert.Single(merge.Conflicts).Fields);
    }

    [Fact]
    public void DifferentFieldsOfTheSameWord_AreCombined()
    {
        var l = Word(1, "a", "L");
        var r = Word(1, "a");
        r["tags"] = new JsonArray("tag");

        var merge = new DictionaryMerge(Dict(Word(1, "a")), Dict(l), Dict(r));

        Assert.Empty(merge.Conflicts);
        var word = Find(merge.Apply(), 1);
        Assert.Equal(("L", "tag"), (Translation(word), (string)word["tags"]![0]!));
    }

    [Fact]
    public void RelationsAddedOnBothSides_AreBothKept()
    {
        var merge = new DictionaryMerge(
            Dict(Word(1, "a")),
            Dict(Word(1, "a", "t", ("類義語", 2, "b")), Word(2, "b", "t", ("類義語", 1, "a"))),
            Dict(Word(1, "a", "t", ("対義語", 3, "c")), Word(3, "c", "t", ("対義語", 1, "a"))));

        Assert.Empty(merge.Conflicts);
        Assert.Equal("対義語:3:c 類義語:2:b", Relations(Find(merge.Apply(), 1)));
    }

    // 空の配列の有無や訳語の中の知らないキーは、アプリが保存し直すだけで変わる。
    [Fact]
    public void FormattingDifferencesBetweenApps_AreNotChanges()
    {
        var b = Word(1, "a");
        b["translations"]![0]!["rawForms"] = "raw";
        var l = Word(1, "a");
        l["contents"] = new JsonArray();
        var r = b.DeepClone().AsObject();
        r["translations"]![0]!["forms"] = new JsonArray("R");

        var merge = new DictionaryMerge(Dict(b), Dict(l), Dict(r));

        Assert.Empty(merge.Conflicts);
        var result = merge.Apply();
        Assert.Equal("R", Translation(Find(result, 1)));
        Assert.Equal("raw", (string)Find(result, 1)["translations"]![0]!["rawForms"]!);
        Assert.True(result.Outgoing.IsZero);
    }

    [Fact]
    public void RenameAndDeletion_ReachRelationsAddedOnTheOtherSide()
    {
        var b = Dict(Word(1, "a"), Word(2, "b"));
        var l = Dict(Word(1, "a"), Word(2, "b"), Word(3, "c", "t", ("類義語", 1, "a"), ("類義語", 2, "b")));
        var r = Dict(Word(1, "renamed"));

        var result = new DictionaryMerge(b, l, r).Apply();

        Assert.Equal("類義語:1:renamed", Relations(Find(result, 3)));
    }

    [Fact]
    public void DuplicateIdsInOneDictionary_AreNotDropped()
    {
        var merge = new DictionaryMerge(null, Dict(Word(1, "a"), Word(1, "b")), Dict(Word(1, "a"), Word(1, "b"), Word(2, "c")));
        Assert.Empty(merge.Conflicts);
        Assert.Equal("1:a 1:b 2:c", Forms(merge.Apply()));
    }

    // ---- 選ぶもの -----------------------------------------------------------------------

    [Theory]
    [InlineData(MergeChoice.Local, "L")]
    [InlineData(MergeChoice.Remote, "R")]
    public void BothChangedTheSameField_IsResolvedByChoice(MergeChoice choice, string expected)
    {
        var merge = new DictionaryMerge(Dict(Word(1, "a")), Dict(Word(1, "a", "L")), Dict(Word(1, "a", "R")));

        var conflict = Assert.Single(merge.Conflicts);
        Assert.Equal((1, false, (MergeChoice?)null), (conflict.Id, conflict.IsIdCollision, conflict.Choice));
        Assert.False(merge.IsResolved);
        conflict.Choice = choice;

        Assert.Equal(expected, Translation(Find(merge.Apply(), 1)));
    }

    [Fact]
    public void Choice_OnlyAppliesToTheConflictingField()
    {
        var r = Word(1, "a", "R");
        r["contents"] = new JsonArray(new JsonObject { ["title"] = "語法", ["text"] = "note" });
        var merge = new DictionaryMerge(Dict(Word(1, "a")), Dict(Word(1, "a", "L")), Dict(r));

        merge.Conflicts.Single().Choice = MergeChoice.Local;
        var word = Find(merge.Apply(), 1);

        Assert.Equal(("L", "note"), (Translation(word), (string)word["contents"]![0]!["text"]!));
    }

    [Theory]
    [InlineData(MergeChoice.Local, "2:b")]
    [InlineData(MergeChoice.Remote, "1:a 2:b")]
    public void DeletedHereButChangedThere_Asks(MergeChoice choice, string expected)
    {
        var merge = new DictionaryMerge(Dict(Word(1, "a"), Word(2, "b")), Dict(Word(2, "b")), Dict(Word(1, "a", "R"), Word(2, "b")));

        var conflict = Assert.Single(merge.Conflicts);
        Assert.Null(conflict.Local);
        Assert.False(conflict.CanKeepBoth);
        conflict.Choice = choice;
        Assert.Equal(expected, Forms(merge.Apply()));
    }

    [Fact]
    public void WithoutBase_WordMissingOnGitHub_IsListedAndKeptByDefault()
    {
        var merge = new DictionaryMerge(null, Dict(Word(1, "a"), Word(2, "b")), Dict(Word(1, "a")));

        Assert.Equal(MergeChoice.Local, Assert.Single(merge.Conflicts).Choice);
        Assert.Equal("1:a 2:b", Forms(merge.Apply()));
        merge.Conflicts[0].Choice = MergeChoice.Remote;
        Assert.Equal("1:a", Forms(merge.Apply()));
    }

    [Fact]
    public void Settings_ConflictPerRootKey()
    {
        JsonObject D(string legend, string pattern) => new()
        {
            ["words"] = new JsonArray(), ["legend"] = legend, ["zpdicOnline"] = new JsonObject { ["ignoredPattern"] = pattern },
        };
        var merge = new DictionaryMerge(D("b", "b"), D("L", "b"), D("R", "R"));

        var conflict = Assert.Single(merge.Conflicts);
        Assert.Equal((MergeItemKind.Setting, "legend"), (conflict.Kind, conflict.Key));
        conflict.Choice = MergeChoice.Local;
        var root = merge.Apply().Root;
        Assert.Equal(("L", "R"), ((string)root["legend"]!, (string)root["zpdicOnline"]!["ignoredPattern"]!));
    }

    // ---- 同じ id に別の単語 -------------------------------------------------------------

    /// <summary>両側が id 10 に別の単語を足し、それぞれ単語 1・例文から参照している。</summary>
    private static DictionaryMerge Collision(bool withBase = true) => new(
        withBase ? With(Dict(Word(1, "a"), Word(9, "z")), Example(1, "e", 1)) : null,
        With(Dict(Word(1, "a", "t", ("類義語", 10, "loc")), Word(9, "z"), Word(10, "loc", "L", ("類義語", 1, "a")),
            Word(11, "loc2", "t", ("下位語", 10, "loc"))), Example(1, "e", 1), Example(2, "el", 10)),
        With(Dict(Word(1, "a", "t", ("対義語", 10, "rem")), Word(9, "z"), Word(10, "rem", "R", ("対義語", 1, "a"))),
            Example(1, "e", 1, 10)));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void IdCollision_KeepBoth_RenumbersLocalAndItsReferences(bool withBase)
    {
        var merge = Collision(withBase);
        var conflict = merge.Conflicts.Single(c => c.IsIdCollision);
        Assert.Equal(MergeChoice.Both, conflict.Choice);   // 何も失わない選択を初期値にする

        var result = merge.Apply();

        Assert.Equal("1:a 9:z 10:rem 11:loc2 12:loc", Forms(result).Replace("12:loc 11:loc2", "11:loc2 12:loc"));
        Assert.Equal("対義語:10:rem 類義語:12:loc", Relations(Find(result, 1)));
        Assert.Equal("類義語:1:a", Relations(Find(result, 12)));
        Assert.Equal("対義語:1:a", Relations(Find(result, 10)));
        Assert.Equal("下位語:12:loc", Relations(Find(result, 11)));
        var examples = result.Root["examples"]!.AsArray();
        Assert.Equal("1,10", string.Join(",", examples[0]!["words"]!.AsArray().Select(w => w!["id"]!.ToJsonString())));
        Assert.Equal("12", examples[1]!["words"]![0]!["id"]!.ToJsonString());
    }

    [Fact]
    public void IdCollision_KeepOneSide_DropsReferencesToTheOther()
    {
        var merge = Collision();
        merge.Conflicts.Single().Choice = MergeChoice.Local;
        var local = merge.Apply();
        Assert.Equal("類義語:10:loc", Relations(Find(local, 1)));
        Assert.Equal("1", string.Join(",", local.Root["examples"]![0]!["words"]!.AsArray().Select(w => w!["id"]!.ToJsonString())));

        merge.Conflicts.Single().Choice = MergeChoice.Remote;
        var remote = merge.Apply();
        Assert.Equal("対義語:10:rem", Relations(Find(remote, 1)));
        Assert.Equal("", Relations(Find(remote, 11)));
        Assert.Equal("1:a 9:z 10:rem 11:loc2", Forms(remote));
    }

    // 元からあった単語を両側で別々に改名したときも両方残せ、以前からの参照はどちらにも付く。
    [Fact]
    public void KeepBoth_ForAWordRenamedOnBothSides_KeepsOldReferencesOnBoth()
    {
        JsonObject D(string form) => Dict(Word(1, "a", "t", ("類義語", 2, form)), Word(2, form, "t", ("類義語", 1, "a")));
        var merge = new DictionaryMerge(D("b"), D("x"), D("y"));

        Assert.Single(merge.Conflicts).Choice = MergeChoice.Both;
        var result = merge.Apply();

        Assert.Equal("類義語:2:y 類義語:3:x", Relations(Find(result, 1)));
        Assert.Equal(("類義語:1:a", "類義語:1:a"), (Relations(Find(result, 2)), Relations(Find(result, 3))));
    }

    [Fact]
    public void SeveralCollisions_GetDistinctIds_AndSourcesAreUntouched()
    {
        var l = Dict(Word(1, "a", "t", ("類義語", 2, "b")), Word(2, "b", "t", ("類義語", 1, "a")));
        var r = Dict(Word(1, "c"), Word(2, "d"));
        var before = l.ToJsonString();

        var result = new DictionaryMerge(Dict(), l, r).Apply();

        Assert.Equal("1:c 2:d 3:a 4:b", Forms(result));
        Assert.Equal(("類義語:4:b", "類義語:3:a"), (Relations(Find(result, 3)), Relations(Find(result, 4))));
        Assert.Equal(before, l.ToJsonString());
    }

    [Fact]
    public void ExampleIdCollision_RenumbersSelfOfferToo()
    {
        var merge = new DictionaryMerge(With(Dict()), With(Dict(), Example(1, "L")), With(Dict(), Example(1, "R")));

        Assert.True(Assert.Single(merge.Conflicts).IsIdCollision);
        var moved = merge.Apply().Root["examples"]![1]!;

        Assert.Equal(("L", 2, 2), ((string)moved["sentence"]!, (int)moved["id"]!, (int)moved["offer"]!["number"]!));
    }

    // ---- 更新履歴 -----------------------------------------------------------------------

    [Theory]
    [InlineData("h\na\n", "h\na\nL\n", "h\na\nR\n", "h\na\nR\nL\n")]
    [InlineData("h\na\n", "h\n", "h\na\nR\n", "h\nR\n")]          // 手元で取り下げた
    [InlineData(null, "h\na\nL\n", "h\na\nR\n", "h\na\nR\nL\n")]
    [InlineData("h\n", "h\nx\n", "h\nx\n", "h\nx\n")]              // 両側に同じ行
    [InlineData("h\n", "h\n", "h\r\n\"q\nq\"\r\n", "h\r\n\"q\nq\"\r\n")]
    [InlineData("h\n\"q\nq\"\n", "h\n\"q\nq\"\nL\n", "h\n", "h\nL\n")]
    public void Changelog_KeepsAdditionsFromBothSides(string? b, string l, string r, string expected)
        => Assert.Equal(expected, ChangelogMerge.Merge(b, l, r));
}
