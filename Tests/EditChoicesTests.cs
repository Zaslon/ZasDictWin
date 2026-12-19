using System.Text.Json.Nodes;
using ZasDictWin.Services;

namespace ZasDictWin.Tests;

public class EditChoicesTests
{
    [Fact]
    public void Parse_ReadsLinesAndDropsBlanksAndDuplicates()
    {
        var c = EditChoices.Parse("名詞\r\n\r\n 疑問名詞 \n名詞", "音=音楽\n俗 = 俗語、口語\n挨拶\n音=重複は捨てる\n式=a=b", out _)!;

        Assert.Equal(new[] { "名詞", "疑問名詞" }, c.PartsOfSpeech);
        Assert.Equal(new[] { "音 — 音楽", "俗 — 俗語、口語", "挨拶", "式 — a=b" }, c.TranslationTags.Select(t => t.Label));
    }

    [Theory]
    [InlineData("【音】=音楽")]
    [InlineData("=音楽")]
    public void Parse_RejectsTagNamesThatCannotBeReadBack(string line)
    {
        Assert.Null(EditChoices.Parse("", "挨拶\n" + line, out var bad));
        Assert.Equal(line, bad);
    }

    [Fact]
    public void TextAndJson_RoundTrip()
    {
        var c = new EditChoices(new[] { "名詞", "代名詞" }, new[] { new TagChoice("音", "音楽"), new TagChoice("挨拶", "") });
        Assert.True(c.SameAs(EditChoices.Parse(c.PosText, c.TagText, out _)!));

        var root = new JsonObject { [EditChoices.Key] = new JsonObject { ["other"] = 1 } };
        c.WriteTo(root);
        Assert.True(c.SameAs(EditChoices.Read(root)));

        EditChoices.Empty.WriteTo(root);
        Assert.Equal(1, root[EditChoices.Key]!["other"]!.GetValue<int>());   // 知らないキーは残す
        Assert.True(EditChoices.Empty.SameAs(EditChoices.Read(root)));
    }

    [Fact]
    public void Read_IgnoresMissingOrMalformedEntries()
    {
        Assert.Same(EditChoices.Empty, EditChoices.Read(new JsonObject()));
        var root = JsonNode.Parse("""{"zasDict": {"partsOfSpeech": ["名詞", 3, "", "名詞"], "translationTags": [{"name": "音"}, "x", {"meaning": "空"}]}}""")!.AsObject();
        var c = EditChoices.Read(root);
        Assert.Equal(new[] { "名詞" }, c.PartsOfSpeech);
        Assert.Equal(new TagChoice("音", ""), Assert.Single(c.TranslationTags));
    }
}
