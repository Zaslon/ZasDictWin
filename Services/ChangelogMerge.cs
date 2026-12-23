using System.Text;

namespace ZasDictWin.Services;

/// <summary>
/// 更新履歴 CSV の統合。追記だけで育つファイルなので、行の集まりとして両側の追記を合わせ、競合は起こさない。
/// ZasDictAndroid の ChangelogMerge.kt と同じ規則にすること。
/// </summary>
public static class ChangelogMerge
{
    /// <returns>統合した全文。GitHub 側に足すものも除くものも無ければ <paramref name="remote"/> そのもの。</returns>
    public static string Merge(string? @base, string local, string remote)
    {
        var b = Records(@base ?? "");
        var l = Records(local);
        var r = Records(remote);
        var added = Subtract(Subtract(l, b), Subtract(r, b));
        // 手元で「元に戻す」をして取り下げた行。
        var withdrawn = Subtract(b, l);
        var kept = Subtract(r, withdrawn);
        if (added.Count == 0 && kept.Count == r.Count) return remote;
        return string.Concat(kept.Concat(added).Select(x => x + "\n"));
    }

    /// <summary>同じ行が複数あり得る（同じ日に同じ語を 2 度消すなど）ので、個数まで見て差し引く。</summary>
    private static List<string> Subtract(List<string> from, List<string> what)
    {
        var rest = what.GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
        var result = new List<string>();
        foreach (var x in from)
        {
            if (rest.TryGetValue(x, out var n) && n > 0) rest[x] = n - 1;
            else result.Add(x);
        }
        return result;
    }

    /// <summary>引用符の中の改行では区切らない。</summary>
    private static List<string> Records(string text)
    {
        var records = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        foreach (var c in text.TrimStart('\uFEFF').Replace("\r\n", "\n"))
        {
            if (c == '"') quoted = !quoted;
            if (c == '\n' && !quoted)
            {
                if (current.Length > 0) records.Add(current.ToString());
                current.Clear();
            }
            else current.Append(c);
        }
        if (current.Length > 0) records.Add(current.ToString());
        return records;
    }
}
