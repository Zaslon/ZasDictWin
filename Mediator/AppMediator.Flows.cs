using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZasDictWin.Models;
using ZasDictWin.Resources;
using ZasDictWin.Root;
using ZasDictWin.Services;
using ZasDictWin.ViewModels;

namespace ZasDictWin.Mediator;

/// <summary>辞書・単語・例文・GitHub・更新履歴の流れ（DocPhase の遷移）。</summary>
public sealed partial class AppMediator
{
    private readonly List<ChangeEntry> _pendingChanges = new();

    private OtmDocument? _doc;
    private TextProcessor _text = new(TextProcessor.DefaultSortOrder, "");
    private SearchService _search;
    private RelationService _relations;

    /// <summary>例文一覧の絞り込み文字列。編集に入って戻ってきても打ち直さずに済むよう覚えておく。</summary>
    private string _exampleQuery = "";

    /// <summary>コミットメッセージの編集画面を出している間だけ持つ送り先。</summary>
    private GitHubTarget? _commitTarget;

    // ---- 辞書 -------------------------------------------------------------------------

    private void NewDictionary()
    {
        _doc = _services.CreateEmpty();
        Settings.LastDictionaryPath = null;
        _state.SelectedWord = null;
        _state.Document = _doc;
        RebuildIndex();
        _state.IsDirty = true;
        _state.IsGitHubSynced = false;
        ClearUndoHistory();
        ReloadLegends();
        SetSuccess(Strings.Main_NewDictionaryCreated);
        RaiseDocumentChanged();
    }

    private void OpenDictionary()
    {
        // ファイルダイアログだけは OS のウィンドウ。OBS ではこの瞬間だけ映らない。
        if (_services.PickOpenPath(Strings.Main_OpenDialogTitle, Strings.Main_OtmFilter) is { } path) LoadDictionary(path);
    }

    private void LoadDictionary(string path)
    {
        var result = _services.Load(path);
        if (!result.Ok || result.Document is null)
        {
            SetFailure(string.Format(Strings.Main_LoadFailedStatus, result.Message));
            Confirm(Strings.Main_LoadFailedTitle, string.Format(Strings.Main_LoadFailedMessage, path, result.Message), (Strings.Common_Close, false, null));
            return;
        }

        _doc = result.Document;
        Settings.LastDictionaryPath = path;
        _services.SaveSettings();
        _state.SelectedWord = null;
        _pendingChanges.Clear();
        ClearUndoHistory();
        _exampleQuery = "";
        _state.Document = _doc;
        ApplySettings();
        RebuildIndex();
        _state.IsDirty = false;
        // ここで読み込んだファイルがGitHub側と一致しているとはまだ分からない。
        // GitHubから読み込んだ直後は LoadFromGitHubCoreAsync がこの直後に true へ戻す。
        _state.IsGitHubSynced = false;

        // 開いたままの更新履歴は、辞書が入れ替わると連携先の CSV ごと変わるので引き直す。
        var csv = ChangelogCsvPath();
        foreach (var vm in _layout.Overlays.OfType<ChangelogViewModel>().ToList())
            vm.Reload(ReadChangelogRows(csv), csv);
        ReloadLegends();

        SetSuccess(string.Format(Strings.Main_LoadedStatus, Path.GetFileName(path)));
        RaiseDocumentChanged();
    }

    private void Save(bool forceNewPath)
    {
        if (_doc is null) return;
        var path = _doc.Path;
        if (forceNewPath || path is null)
        {
            path = _services.PickSavePath(Strings.Main_SaveDialogTitle, "OTM-JSON (*.json)|*.json",
                path is null ? "dictionary.json" : Path.GetFileName(path));
            if (path is null) return;
        }

        var result = _services.Save(_doc, path);
        if (!result.Ok)
        {
            SetFailure(string.Format(Strings.Main_SaveFailedStatus, result.Message));
            Confirm(Strings.Main_SaveFailedTitle, result.Message, (Strings.Common_Close, false, null));
            return;
        }

        Settings.LastDictionaryPath = path;
        _services.SaveSettings();
        _state.IsDirty = false;
        SetSuccess(string.Format(Strings.Main_SavedStatus, Path.GetFileName(path)));
        // 保存の知らせより後に追記する。追記に失敗したときの知らせを「保存しました」で上書きしないため。
        FlushChangelog();
        RaiseDocumentChanged();
    }

    /// <summary>更新履歴は保存が成功したときだけ CSV に書く。</summary>
    private void FlushChangelog()
    {
        if (_doc?.Path is null || _pendingChanges.Count == 0) return;
        var csv = Settings.ChangelogPath ?? ChangelogService.DefaultPathFor(_doc.Path);
        try
        {
            _services.AppendChangelog(csv, _pendingChanges.ToList());
            _pendingChanges.Clear();
        }
        catch (IOException ex)
        {
            // 追記に失敗しても未保存の履歴は捨てず、次回保存で再試行する。辞書は保存済みで未保存の印が
            // 消えるため、ステータスだけでは見過ごされ、そのまま終了すると履歴が失われる。
            _services.LogError($"更新履歴の追記 ({csv})", ex);
            SetFailure(string.Format(Strings.Main_ChangelogAppendFailedStatus, ex.Message));
            Confirm(Strings.Main_ChangelogAppendFailedTitle,
                string.Format(Strings.Main_ChangelogAppendFailedMessage, csv, ex.Message),
                (Strings.Common_Close, false, null));
        }
    }

    /// <summary>辞書は保存できたが、更新履歴の追記に失敗して書けていない履歴が残っているか。</summary>
    private bool HasUnwrittenChangelog => _doc?.Path is not null && !_state.IsDirty && _pendingChanges.Count > 0;

    /// <summary>保留中の更新履歴にエントリを追加する。同じ見出し語の直近エントリが ADD / CHANGE
    /// の場合に CHANGE を重ねても追記しない（保存までの「追加→編集」「編集→編集」は 1 行に集約）。
    /// DELETE の後の CHANGE や、別の見出し語への CHANGE は普通に追記する。
    /// 戻り値は実際に積んだか（集約して積まなかったときは false）。</summary>
    private bool AddPendingChange(ChangeEntry entry)
    {
        if (entry.Operation == "CHANGE")
        {
            for (int i = _pendingChanges.Count - 1; i >= 0; i--)
            {
                if (_pendingChanges[i].Form != entry.Form) continue;
                if (_pendingChanges[i].Operation is "ADD" or "CHANGE") return false;
                break;
            }
        }
        _pendingChanges.Add(entry);
        _recordingChanges?.Add(entry);
        RefreshChangelogViews();
        return true;
    }

    /// <summary>更新履歴の画面を開いたままだと ChangelogViewModel はスナップショットのままなので、
    /// 開いていればその場で引き直す（閉じていればどうせ次に開いたときに最新化される）。</summary>
    private void RefreshChangelogViews()
    {
        foreach (var vm in _layout.Overlays.OfType<ChangelogViewModel>().ToList())
            vm.Refresh(ReadChangelogRows(vm.ChangelogPath));
    }

    /// <summary>保留中の更新履歴（まだ CSV に書いていないもの）。</summary>
    internal IReadOnlyList<ChangeEntry> PendingChanges => _pendingChanges;

    // ---- 索引・絞り込み ----------------------------------------------------------------

    private void ApplySettings()
    {
        var punctuations = "";
        var ignoredPattern = (string?)null;
        if (_doc is not null)
        {
            punctuations = string.Concat(
                (_doc.ZpdicOnline["punctuations"] as JsonArray)?
                    .Select(n => n?.GetValue<string>() ?? "") ?? Array.Empty<string>());
            ignoredPattern = _doc.ZpdicOnline["ignoredPattern"]?.GetValue<string>();
        }

        _text = new TextProcessor(Settings.SortOrder, punctuations);
        _search = new SearchService(_text, ignoredPattern);
        _relations = new RelationService(Choices.Current.Relations);

        var heksa = Settings.HeksaEnabled
            ? _services.LoadHeksaFont(Settings.HeksaFontSource, Settings.HeksaFontPath, Settings.HeksaFontName)
            : null;
        HeadwordFontState.Instance.Family = heksa ?? HeadwordFontState.Fallback;
        ApplyDisplayState();
        _state.Browser.SyncWithSettings();   // 幅と開始 URL。表示中のページは切り替えない

        _state.RaiseSettingsChanged();
        Queue(new HostCommand.RefreshStreamHosts());
    }

    private void RebuildIndex()
    {
        if (_doc is null) { _state.FilteredWords.Clear(); _state.RaiseCounts(); return; }

        var sorted = _doc.Words.OrderBy(w => w, _text.WordComparer).ToList();
        TextProcessor.AssignHomonymIndexes(sorted);

        _doc.Words.Clear();
        foreach (var w in sorted) _doc.Words.Add(w);

        ApplyFilter();
    }

    /// <summary>いま一覧に出している絞り込みの検索文字列。</summary>
    private string? _filteredQuery;

    private void ApplyFilter()
    {
        _filteredQuery = _state.Query;
        _state.FilteredWords.Clear();
        if (_doc is null) { _state.RaiseCounts(); return; }
        foreach (var w in _search.Filter(_doc.Words, _state.Query, _state.SearchMode, _state.SearchScope))
            _state.FilteredWords.Add(w);
        _state.RaiseCounts();
    }

    private void RaiseDocumentChanged()
    {
        RefreshRelatedExamples();
        _state.RaiseDocumentChanged();
    }

    private void RefreshRelatedExamples()
    {
        _state.RelatedExamples.Clear();
        if (_doc is null || _state.SelectedWord is null) return;
        _doc.ResolveExampleForms();
        foreach (var e in _doc.ExamplesFor(_state.SelectedWord.Id)) _state.RelatedExamples.Add(e);
    }

    private void SelectWord(Word? word)
    {
        _state.SelectedWord = word;
        RefreshRelatedExamples();
    }

    // ---- 単語 -------------------------------------------------------------------------

    /// <summary>検索欄の文字列を見出し語の初期値にする（ZasDictAndroid の FAB と同じ挙動）。</summary>
    private void NewWord()
    {
        if (_doc is null) return;
        ShowOverlay(new WordEditViewModel(null, _doc.Words, _relations, _search, _state.Query, ReadEditChoices()));
    }

    private void EditWord(Word? w)
    {
        if (_doc is null || w is null) return;
        ShowOverlay(new WordEditViewModel(w, _doc.Words, _relations, _search, choices: ReadEditChoices()));
    }

    /// <summary>一覧から単語を指して編集を開く。「同じ画面は 1 枚まで」の縛りはそのままに、
    /// 単語編集を開いたまま別の単語を指したときだけ、そちらへ差し替える。
    /// 差し替え前の内容が変わっていれば確認する（同じ単語なら前に出すだけ）。</summary>
    private void RequestEditWord(Word w)
    {
        if (_doc is null || _modal) return;

        var current = OpenOf<WordEditViewModel>();
        if (current is null) { EditWord(w); return; }
        if (current.Source == w)
        {
            if (_layout.LeafOf(current) is { } leaf) leaf.Selected = current;
            return;
        }

        RequestCloseOverlay(current, () => { CloseOverlay(current); EditWord(w); });
    }

    /// <summary>
    /// 入力内容の破棄を伴う閉じ方（キャンセル・タブの ×・Esc・窓を閉じる）の入口。
    /// 書きかけの変更があれば確認し、破棄してよいと答えたときだけ close を行う。
    /// </summary>
    private void RequestCloseOverlay(OverlayViewModel vm, Action close)
    {
        if (UnsavedMessageOf(vm) is not { } message) { close(); return; }
        Confirm(Strings.WordEdit_UnsavedTitle, message,
            (Strings.WordEdit_DiscardButton, true, close),
            (Strings.Common_KeepEditing, false, null));
    }

    /// <summary>閉じると失われる書きかけがあれば、その確認文。無ければ null。</summary>
    private static string? UnsavedMessageOf(OverlayViewModel vm) => vm switch
    {
        WordEditViewModel { HasChanges: true } word => string.Format(Strings.WordEdit_UnsavedMessage, word.Form.Trim()),
        ExampleEditViewModel { HasChanges: true } => Strings.ExampleEdit_UnsavedMessage,
        LegendViewModel { IsEditing: true } legend when legend.Draft != legend.EditSource => Strings.Legend_UnsavedMessage,
        _ => null,
    };

    private void CommitEdit(WordEditViewModel vm)
    {
        if (_doc is null) return;
        var label = "";
        Undoable(() => label, () => label = CommitEditCore(vm));
    }

    /// <summary>戻り値は取り消しの見出し。</summary>
    private string CommitEditCore(WordEditViewModel vm)
    {
        var isNew = vm.Source is null;
        var word = vm.Source ?? Word.CreateNew(_doc!.NextId());
        var oldForm = word.Form;
        var formChanged = word.Form != vm.Form.Trim();

        word.Form = vm.Form.Trim();
        word.Translations = vm.BuildTranslations();
        word.Tags = vm.BuildTags();
        word.Contents = vm.BuildContents();
        word.Variations = vm.BuildVariations();
        _relations.ApplyRelations(_doc!.Words, word, vm.BuildRelations());
        word.WriteBack();
        word.NotifyChanged();

        if (isNew) _doc.Words.Add(word);
        if (formChanged && !isNew) RelationService.PropagateFormChange(_doc.Words, word);
        // 例文が持つのは id だけなので、見出し語の表示は辞書側から引き直す。
        _doc.ResolveExampleForms();

        // 更新履歴は ADD / CHANGE / DELETE。見出し語変更（リネーム）の時だけ details に旧見出し語を残す。
        // CSV に書き出す欄なので、UI 文字列の [en] はここで落とす。
        var changeDetail = !isNew && formChanged ? EnTag.Strip(string.Format(Strings.Changelog_OldFormDetail, oldForm)) : "";
        AddPendingChange(new ChangeEntry(_services.Now, isNew ? "ADD" : "CHANGE", word.Form, changeDetail));

        CloseOverlay(vm);
        RebuildIndex();
        SelectWord(word);
        MarkDirty(string.Format(isNew ? Strings.Word_AddedStatus : Strings.Word_UpdatedStatus, word.Form));
        return string.Format(isNew ? Strings.Undo_AddWord : Strings.Undo_EditWord, word.Form);
    }

    private void DuplicateWord(Word? w)
    {
        if (_doc is null || w is null) return;
        Word? copy = null;
        Undoable(() => string.Format(Strings.Undo_DuplicateWord, w.Form), () =>
        {
            copy = w.Duplicate(_doc.NextId());
            _doc.Words.Add(copy);
            AddPendingChange(new ChangeEntry(_services.Now, "ADD", copy.Form, ""));
            RebuildIndex();
            SelectWord(copy);
            MarkDirty(string.Format(Strings.Word_DuplicatedStatus, w.Form));
        });
        // エディタを開くのは取り消しの単位の外。開いている間は取り消せないので、閉じれば複製ごと戻せる。
        if (copy is not null) EditWord(copy);
    }

    /// <summary>削除の前に確認する。「元に戻す」は画面を閉じると消え、自動保存でファイルはすぐ上書きされるため、
    /// 取り消せない操作として扱う（ZasDesignSystem rules.md「操作を取り消せるようにする」）。</summary>
    private void ConfirmDeleteWord(Word? w)
    {
        if (w is null) return;
        Confirm(Strings.Word_DeleteConfirmTitle, string.Format(Strings.Word_DeleteConfirmMessage, w.DisplayForm),
            (Strings.Common_DeleteAction, true, () => DeleteWord(w)),
            (Strings.Common_Cancel, false, null));
    }

    private void DeleteWord(Word? w)
    {
        if (_doc is null || w is null) return;
        Undoable(() => string.Format(Strings.Undo_DeleteWord, w.Form), () =>
        {
            RelationService.RemoveReferences(_doc.Words, w);
            _doc.Words.Remove(w);
            // 例文から参照を外すことはしない（消した単語を後で作り直すことがあるため）。
            // 表示は「id:12」に落ちるので、例文側で消すかどうかは書き手が決められる。
            _doc.ResolveExampleForms();
            AddPendingChange(new ChangeEntry(_services.Now, "DELETE", w.Form, ""));
            if (_state.SelectedWord == w) SelectWord(null);
            RebuildIndex();
            MarkDirty(string.Format(Strings.Word_DeletedStatus, w.Form));
        });
    }

    private void FollowRelation(Relation? r)
    {
        if (_doc is null || r is null) return;
        var target = _doc.Words.FirstOrDefault(w => w.Id == r.Id);
        if (target is null)
        {
            SetFailure(string.Format(Strings.Word_RelationNotFoundStatus, r.Id, r.Form));
            return;
        }
        SelectWord(target);
    }

    private void MarkDirty(string status)
    {
        _state.IsDirty = true;
        _state.IsGitHubSynced = false;
        SetSuccess(status);
        // 自動保存はモードに関係なく機能する（GitHubモードでもローカルファイルへの保存は通常どおり）。
        // コミットはこの保存結果を対象にするだけで、保存自体はコミットボタンの役割ではない。
        if (Settings.AutoSave && _doc?.Path is not null) Save(false);
    }

    // ---- 例文 -------------------------------------------------------------------------

    /// <summary>例文の一覧を開く。閉じて開き直したときも同じ絞り込みで始まる。</summary>
    private void ShowExamples()
    {
        if (_doc is null) { SetWarning(Strings.Main_OpenDictionaryPrompt); return; }
        ShowOverlay(new ExamplesViewModel(_doc, _exampleQuery));
    }

    private void RememberExampleQuery()
    {
        if (OpenOf<ExamplesViewModel>() is { } list) _exampleQuery = list.Query;
    }

    /// <summary>
    /// 例文エディタを開く。一覧は別のタブとして開いたままなので、閉じれば元の並びがそのまま出る。
    /// </summary>
    private void ShowExampleEditor(Example? example)
    {
        if (_doc is null) return;
        ShowOverlay(new ExampleEditViewModel(example, _doc, _search, _services.HasZpdicApiKey));
    }

    /// <summary>エディタを閉じて一覧へ戻る。一覧が開いていれば中身を引き直して、追加・削除をその場で反映する。</summary>
    private void BackFromExampleEditor(ExampleEditViewModel vm)
    {
        CloseOverlay(vm);
        foreach (var list in _layout.Overlays.OfType<ExamplesViewModel>().ToList()) list.Refresh();
    }

    private void CommitExample(ExampleEditViewModel vm)
    {
        if (_doc is null) return;

        var isNew = vm.Source is null;
        Undoable(() => isNew ? Strings.Undo_AddExample : Strings.Undo_EditExample, () =>
        {
            var example = vm.Source ?? Example.CreateNew(_doc.NextExampleId());
            vm.ApplyTo(example);
            if (isNew) _doc.Examples.Add(example);

            RefreshRelatedExamples();
            BackFromExampleEditor(vm);
            MarkDirty(isNew ? Strings.Example_AddedStatus : Strings.Example_UpdatedStatus);
        });
    }

    /// <summary>単語の削除と同じ理由で確認する。確認は編集画面とは別の層に出るので、
    /// キャンセルしたときは畳むだけで書きかけの入力はそのまま残る。</summary>
    private void ConfirmDeleteExample(ExampleEditViewModel vm)
    {
        if (vm.Source is not { } example) return;
        Confirm(Strings.Example_DeleteConfirmTitle, string.Format(Strings.Example_DeleteConfirmMessage, example.SentencePreview),
            (Strings.Common_DeleteAction, true, () => DeleteExample(vm)),
            (Strings.Common_Cancel, false, null));
    }

    private void DeleteExample(ExampleEditViewModel vm)
    {
        if (_doc is null || vm.Source is not { } example) return;
        Undoable(() => Strings.Undo_DeleteExample, () =>
        {
            _doc.Examples.Remove(example);
            RefreshRelatedExamples();
            BackFromExampleEditor(vm);
            MarkDirty(Strings.Example_DeletedStatus);
        });
    }

    private async Task FetchOfferAsync(ExampleEditViewModel vm)
    {
        var number = vm.OfferNumber;
        if (number <= 0) { vm.OfferStatus = Strings.Zpdic_EnterNumber; return; }
        if (!_services.HasZpdicApiKey) { vm.OfferStatus = Strings.Zpdic_KeyMissing; return; }

        vm.IsFetching = true;
        vm.OfferStatus = Strings.Zpdic_Fetching;
        ExampleOfferResult result;
        try
        {
            result = await _services.FetchExampleOfferAsync(vm.Catalog, number);
        }
        catch (Exception ex)
        {
            // 呼び出し元は結果を待たない（_ = で投げっぱなし）ので、ここで漏らすと例外が行方不明になる。
            _services.LogError("例文の出典照会", ex);
            result = new ExampleOfferResult(false, string.Format(Strings.Zpdic_FetchFailed, ex.Message));
        }

        Batch(() =>
        {
            vm.IsFetching = false;
            vm.OfferStatus = result.Message;
            if (result.Ok)
            {
                vm.TranslationText = result.Translation;
                vm.Supplement = result.Supplement;
                return;
            }
            // 通らなかったキーは残しておくと毎回同じ失敗を繰り返すので捨てる。
            if (result.KeyRejected)
            {
                _services.DeleteZpdicApiKey();
                vm.HasApiKey = _services.HasZpdicApiKey;
            }
            if (result.NotFound) vm.OfferNumberText = "0";
        });
    }

    private void SaveApiKey(ExampleEditViewModel vm)
    {
        try
        {
            _services.SaveZpdicApiKey(vm.ApiKeyInput);
            vm.ApiKeyInput = "";
            vm.OfferStatus = Strings.Zpdic_KeySaved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            vm.OfferStatus = string.Format(Strings.Zpdic_KeySaveFailed, ex.Message);
        }
        vm.HasApiKey = _services.HasZpdicApiKey;
    }

    // ---- ツール・更新履歴 ---------------------------------------------------------------

    /// <summary>
    /// 更新履歴の画面を組み立てる。CSV を選び直すと中身が丸ごと変わるので、そのときは
    /// 閉じて開き直す。行き先は種類ごとに覚えているので、タブでも独立ウィンドウでも同じ場所に戻る。
    /// </summary>
    private ChangelogViewModel BuildChangelog()
    {
        var csv = ChangelogCsvPath();
        return new ChangelogViewModel(ReadChangelogRows(csv), csv);
    }

    // legend が Markdown 文字列ならそのまま描画に渡す。構造化 JSON の場合は
    // 整形済み JSON をそのままテキストとして流す（Markdown として見劣りしない範囲で）。
    private string BuildLegendMarkdown() => _doc is null ? "" : _doc.Legend switch
    {
        JsonValue lv when lv.TryGetValue<string>(out var ls) => ls,
        var other => OtmJsonIo.PrettyPrint(other ?? _doc.Root["zpdicOnline"]),
    };

    /// <summary>legend が無い・文字列なら Markdown として書き、それ以外は JSON のまま書き戻す
    /// （構造化された legend を文字列に潰すと、読む側のツールが解釈できなくなる）。</summary>
    private bool LegendIsMarkdown => _doc?.Legend switch
    {
        null => true,
        JsonValue lv => lv.TryGetValue<string>(out _),
        _ => false,
    };

    /// <summary>編集欄に出す中身。表示と違い、legend が無いときに zpdicOnline へは落とさない。</summary>
    private string LegendEditSource() => _doc?.Legend switch
    {
        null => "",
        JsonValue lv when lv.TryGetValue<string>(out var ls) => ls,
        var other => OtmJsonIo.PrettyPrint(other),
    };

    private EditChoices ReadEditChoices() => _doc is null ? EditChoices.Empty : EditChoices.Read(_doc.Root);

    private void CommitLegend(LegendViewModel vm)
    {
        if (_doc is null) return;
        if (vm.Draft == vm.EditSource) { vm.EndEdit(); return; }

        JsonNode? legend;
        if (LegendIsMarkdown) legend = JsonValue.Create(vm.Draft);
        else
        {
            try
            {
                legend = JsonNode.Parse(vm.Draft);
            }
            catch (JsonException ex)
            {
                vm.ValidationMessage = string.Format(Strings.Legend_InvalidJson, ex.Message);
                return;
            }
        }

        Undoable(() => Strings.Undo_EditLegend, () =>
        {
            _doc.Root["legend"] = legend;
            ReloadLegends();
            MarkDirty(Strings.Legend_UpdatedStatus);
        });
    }

    /// <summary>開いている凡例を辞書の今の legend で描き直す。</summary>
    private void ReloadLegends()
    {
        foreach (var vm in _layout.Overlays.OfType<LegendViewModel>())
            vm.Reload(BuildLegendMarkdown(), _doc is not null);
    }

    private string ChangelogCsvPath() => _doc?.Path is null
        ? (Settings.ChangelogPath ?? "")
        : (Settings.ChangelogPath ?? ChangelogService.DefaultPathFor(_doc.Path));

    private IReadOnlyList<string[]> ReadChangelogRows(string csv)
    {
        // CSV にまだフラッシュしていない保留履歴は、行頭（timestamp）に * を付けて後続表示する。
        var rows = new List<string[]>(csv.Length > 0 ? _services.ReadChangelog(csv) : Array.Empty<string[]>());
        foreach (var e in _pendingChanges)
            rows.Add(new[] { "*" + e.At.ToString("yyyy-MM-dd"), e.Operation, e.Form, e.Detail });
        return rows;
    }

    /// <summary>書き出し元は開いた時点のパスではなく、画面が今つないでいる CSV。</summary>
    private void ExportChangelog(string csv)
    {
        if (!_services.FileExists(csv)) { SetFailure(Strings.Changelog_NothingToExportStatus); return; }
        if (_services.PickSavePath(Strings.Changelog_ExportDialogTitle, "CSV (*.csv)|*.csv", Path.GetFileName(csv)) is not { } to) return;
        _services.CopyFile(csv, to);
        SetSuccess(string.Format(Strings.Changelog_ExportedStatus, to));
    }

    /// <summary>CSV を選び直す。戻り値は選び直せたか（成功したときだけ画面を作り直す）。</summary>
    private bool RelinkChangelog()
    {
        if (_services.PickOpenPath(Strings.Changelog_RelinkDialogTitle, Strings.Changelog_CsvFilter) is not { } path) return false;
        Settings.ChangelogPath = path;
        _services.SaveSettings();
        SetSuccess(string.Format(Strings.Changelog_RelinkedStatus, Path.GetFileName(path)));
        return true;
    }

    // ---- GitHub モード ----------------------------------------------------------------

    /// <summary>改行コード（CRLF/LF）の差だけで「差あり」と誤判定しないよう正規化してから比較する。
    /// 手元の CSV は BOM 付きで書くが ReadAllText は BOM を落とし、GitHub 側の内容は BOM を文字として残すので、先頭の BOM も無視する。</summary>
    private static bool TextEquals(string a, string b)
        => a.TrimStart('﻿').Replace("\r\n", "\n") == b.TrimStart('﻿').Replace("\r\n", "\n");

    private async Task LoadFromGitHubAsync()
    {
        if (!_services.TryGetGitHubTarget(out var target, out var error)) { SetFailure(error); return; }
        if (!SaveBeforeLoad()) return;

        // 差があるかどうかを確認ダイアログの前に見ておく。無ければ確認自体が不要なので出さず、
        // その場でステータスに出して終える。
        // 辞書だけ一致していても更新履歴が違えば読み込む意味があるので、両方を先に取ってから比べる。
        SetGitHubBusy(true);
        SetStatus(Strings.GitHub_Checking);
        GitHubFileResult json;
        GitHubFileResult? csv = null;
        try
        {
            json = await _services.GetGitHubFileAsync(target, target.JsonPath);
            if (json.Ok && target.ChangelogPath.Length > 0)
                csv = await _services.GetGitHubFileAsync(target, target.ChangelogPath);
        }
        catch (Exception ex)
        {
            _services.LogError("GitHubからの読み込み", ex);
            json = new GitHubFileResult(false, ex.Message);
        }

        Batch(() =>
        {
            SetGitHubBusy(false);
            if (_closing) return;
            if (!json.Ok)
            {
                if (json.AuthFailed) _services.DeleteGitHubToken();
                SetFailure(string.Format(Strings.GitHub_LoadFailedStatus, json.Message));
                return;
            }
            // 通信の間も編集はできる。書きかけのエディタが指す単語は、読み込むと別の実体に替わってしまう。
            if (EditorOpen)
            {
                SetFailure(Strings.GitHub_LoadBlockedTitle);
                // 通信の間に開かれた別の確認があれば、その答えを待つ状態を上書きしない。
                if (!_modal) Confirm(Strings.GitHub_LoadBlockedTitle, Strings.GitHub_LoadEditorOpenMessage, (Strings.Common_Close, false, null));
                return;
            }
            if (!SaveBeforeLoad()) return;

            CompareWithGitHub(target, json, csv);
        });
    }

    /// <summary>未保存の編集を保存して、比べる手元の内容を確定させる。保存できなければ false。</summary>
    private bool SaveBeforeLoad()
    {
        // 作ったばかりの空の辞書は、失うものが無いので保存先を尋ねない。
        if (_doc is null || _doc is { Path: null, Words.Count: 0, Examples.Count: 0 }) return true;
        if (_state.IsDirty) Save(false);
        else FlushChangelog();   // 前回の追記に失敗して残っている履歴も、比べる CSV に含める
        return !_state.IsDirty;
    }

    /// <summary>GitHub から取った内容を手元に合わせるときの、書き込む内容と書き込み先。</summary>
    private sealed record GitHubLoad(GitHubTarget Target, GitHubFileResult Json, GitHubFileResult? Csv, GitHubBase? Base,
                                     string LocalPath, string CsvLocalPath, string? MergedCsv, bool CsvSynced);

    private GitHubLoad? _pendingMerge;

    private void CompareWithGitHub(GitHubTarget target, GitHubFileResult json, GitHubFileResult? csv)
    {
        JsonObject remote;
        try
        {
            // 読めない辞書で手元を置き換えないよう、書き込む前に通しておく。
            OtmJsonIo.Parse(json.Content, null);
            remote = OtmJsonIo.ParseRoot(json.Content);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or InvalidOperationException or FormatException)
        {
            SetFailure(string.Format(Strings.GitHub_LoadFailedStatus, ex.Message));
            return;
        }

        var localPath = _services.GitHubWorkingCopyPath(target, _doc?.Path);
        var csvLocalPath = GitHubChangelogLocalPath(localPath);
        var synced = _services.ReadGitHubBase(target, localPath);

        // リモートにまだ CSV が無いのは「最初のコミットで作る」状態で、読み込むものが無いので一致扱い。
        var csvFailed = csv is { Ok: false, NotFound: false };
        var localCsv = _services.FileExists(csvLocalPath) ? _services.ReadAllText(csvLocalPath) : null;
        var mergedCsv = csv is not { Ok: true } ? null
            : localCsv is null ? csv.Content
            : ChangelogMerge.Merge(synced?.CsvPath == target.ChangelogPath ? synced.Csv : null, localCsv, csv.Content);
        var csvSame = mergedCsv is null || (localCsv is not null && TextEquals(localCsv, mergedCsv));
        var load = new GitHubLoad(target, json, csv, synced, localPath, csvLocalPath, mergedCsv,
            CsvSynced: !csvFailed && (mergedCsv is null || TextEquals(mergedCsv, csv!.Content)));

        var localExists = _services.FileExists(localPath);
        if (!localExists || ReadLocalRoot(localPath) is not { } local)
        {
            // 手元に無い、または辞書として読めない（比べようが無い）ので、丸ごと置き換える。
            ConfirmLoad(load,
                new[] { localExists ? Strings.GitHub_LoadConfirmQuestion : Strings.GitHub_LoadCreateQuestion }, isDanger: true,
                () => FinishLoad(load, json.Content, dictionarySynced: true));
            return;
        }

        var merge = new DictionaryMerge(ReadBaseRoot(synced), local, remote);
        if (merge.Conflicts.Count > 0)
        {
            _pendingMerge = load;
            ShowModal(new MergeViewModel(merge, LoadTargets(load)));
            return;
        }

        var result = merge.Apply();
        if (result.Incoming.IsZero && csvSame)
        {
            RememberSynced(load);
            _state.IsGitHubSynced = result.Outgoing.IsZero && load.CsvSynced;
            // 一致を確かめられなかった更新履歴があれば、そのことを知らせる。
            if (csvFailed) SetFailure(string.Format(Strings.GitHub_ChangelogLoadFailedStatus, csv!.Message));
            else SetStatus(_state.IsGitHubSynced ? Strings.GitHub_NoDiff : Strings.GitHub_NoIncoming);
            return;
        }

        var lines = new List<string>
        {
            Strings.GitHub_MergeConfirmQuestion,
            CountsLine(Strings.GitHub_MergeIncoming, result.Incoming),
        };
        if (!result.Outgoing.IsZero) lines.Add(CountsLine(Strings.GitHub_MergeOutgoing, result.Outgoing));
        ConfirmLoad(load, lines, isDanger: false, () => FinishMerge(load, result));

        static string CountsLine(string format, MergeCounts c) => string.Format(format, c.Added, c.Changed, c.Removed);
    }

    /// <summary>押し間違いで手元のファイルを書き換えないよう確認を挟む。どのファイルが置き換わる（または新しく作られる）かを文面に出す。
    /// 取得済みの内容はそのまま使い、確定後にもう一度取りに行かない。</summary>
    private void ConfirmLoad(GitHubLoad load, IEnumerable<string> question, bool isDanger, Action then)
    {
        Confirm(Strings.GitHub_LoadConfirmTitle, string.Join(Environment.NewLine, question.Append(LoadTargets(load))),
            (Strings.GitHub_LoadConfirmYes, isDanger, then),
            (Strings.Common_Cancel, false, null));
    }

    /// <summary>書き込むファイルを 1 行に 1 つ、上書きか作成かとともに示す。</summary>
    private string LoadTargets(GitHubLoad load)
    {
        string Line(string path)
            => string.Format(_services.FileExists(path) ? Strings.GitHub_LoadConfirmTarget : Strings.GitHub_LoadCreateTarget, path);

        return load.MergedCsv is null ? Line(load.LocalPath) : Line(load.LocalPath) + Environment.NewLine + Line(load.CsvLocalPath);
    }

    private JsonObject? ReadLocalRoot(string localPath)
    {
        try
        {
            return OtmJsonIo.ParseRoot(_doc?.Path == localPath ? OtmJsonIo.ToJson(_doc) : _services.ReadAllText(localPath));
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException)
        {
            _services.LogError($"手元の辞書の読み込み ({localPath})", ex);
            return null;
        }
    }

    private JsonObject? ReadBaseRoot(GitHubBase? synced)
    {
        try
        {
            return synced is null ? null : OtmJsonIo.ParseRoot(synced.Json);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            _services.LogError("最後に同期した版の読み込み", ex);
            return null;
        }
    }

    /// <summary>選択を破棄してよいか尋ねている間の、後ろに隠した競合の画面。</summary>
    private MergeViewModel? _interruptedMerge;

    private void ConfirmDiscardMerge(MergeViewModel vm)
    {
        _interruptedMerge = vm;
        Confirm(Strings.Merge_DiscardTitle, Strings.Merge_DiscardMessage,
            (Strings.Merge_Discard, true, () => { _interruptedMerge = null; _pendingMerge = null; }),
            (Strings.Merge_Resume, false, () => ResumeMerge(vm)));
    }

    private void ResumeMerge(MergeViewModel vm)
    {
        _interruptedMerge = null;
        ShowModal(vm);
    }

    private void ConfirmMerge()
    {
        if (_state.ModalOverlay is not MergeViewModel { IsResolved: true } vm || _pendingMerge is not { } load) return;
        _pendingMerge = null;
        DismissModal();
        FinishMerge(load, vm.Merge.Apply());
    }

    private void FinishMerge(GitHubLoad load, MergeResult result)
        // 手元に独自の変更が無ければ GitHub の全文をそのまま置く（書式だけの違いを次のコミットに載せないため）。
        => FinishLoad(load, result.Outgoing.IsZero ? load.Json.Content : OtmJsonIo.PrettyPrint(result.Root), result.Outgoing.IsZero);

    /// <summary>次に比べる基準として、いま GitHub にある版を控える。更新履歴だけ取れなかったときは、その分は前の基準を残す。</summary>
    private void RememberSynced(GitHubLoad load)
    {
        var (path, csv, sha) = load.Csv switch
        {
            { Ok: true } c => (load.Target.ChangelogPath, c.Content, c.Sha),
            { NotFound: false } => (load.Base?.CsvPath, load.Base?.Csv, load.Base?.CsvSha),
            _ => ((string?)null, (string?)null, (string?)null),
        };
        _services.WriteGitHubBase(load.Target, load.LocalPath, new GitHubBase(load.Json.Content, load.Json.Sha, path, csv, sha));
    }

    /// <summary>GitHub から取った更新履歴を置くローカルの CSV。</summary>
    private string GitHubChangelogLocalPath(string localPath)
    {
        // 設定の CSV は辞書ごとではなく 1 つだけ残るので、開いていない辞書（%APPDATA% 下の作業コピー）に
        // 対しては前に開いていた別の辞書の CSV を指していることがある。それを上書きしないよう、
        // 開いている辞書そのものを読み直すとき以外は辞書の隣に置く。
        if (_doc?.Path != localPath || string.IsNullOrWhiteSpace(Settings.ChangelogPath))
            return ChangelogService.DefaultPathFor(localPath);
        // 更新履歴の CSV をローカルで選んであるなら、その CSV を上書きする。
        // 追記先（FlushChangelog）とコミット対象がここと同じファイルになるようにするため。
        return Settings.ChangelogPath;
    }

    private void FinishLoad(GitHubLoad load, string dictionary, bool dictionarySynced)
    {
        try
        {
            _services.WriteAllText(load.LocalPath, dictionary, withBom: false);
            if (load.MergedCsv is not null)
            {
                _services.WriteAllText(load.CsvLocalPath, load.MergedCsv.TrimStart('\uFEFF'), withBom: true);
                Settings.ChangelogPath = load.CsvLocalPath;
            }
            RememberSynced(load);

            LoadDictionary(load.LocalPath);
            // LoadDictionary が一旦 false に戻すので、その後で確定させる。
            if (dictionarySynced && load.CsvSynced) _state.IsGitHubSynced = true;
            // 辞書自体は読み込めたので続行する。履歴だけ次のコミットか読み込みで合わせる。
            if (load.Csv is { Ok: false, NotFound: false }) SetWarning(string.Format(Strings.GitHub_ChangelogLoadFailedStatus, load.Csv.Message));
            else SetSuccess(string.Format(Strings.GitHub_LoadedStatus, load.Target.Owner, load.Target.Repo, load.Target.Branch));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _services.LogError("GitHubから取得したファイルの書き込み", ex);
            SetFailure(string.Format(Strings.GitHub_WriteFailedStatus, ex.Message));
        }
    }

    private void ShowCommitDialog()
    {
        if (!_services.TryGetGitHubTarget(out var target, out var error)) { SetFailure(error); return; }
        if (_doc is null) { SetWarning(Strings.Main_OpenDictionaryPrompt); return; }

        var forms = _pendingChanges.Select(e => e.Form).Distinct().ToList();
        var summary = _pendingChanges.Count == 0
            ? Strings.GitHub_NoPendingChanges
            : string.Join(Environment.NewLine, _pendingChanges.Select(e => $"{e.Operation} {e.Form}"));
        // コミットメッセージは編集欄を通って GitHub へ出ていくので、[en] はここで落とす。
        var defaultMessage = EnTag.Strip(_pendingChanges.Count == 0
            ? Strings.GitHub_DefaultCommitMessage
            : string.Format(Strings.GitHub_CommitMessageFormat, string.Join(", ", forms.Take(5)), forms.Count > 5 ? Strings.GitHub_AndMoreSuffix : ""));

        _commitTarget = target;
        ShowModal(new CommitViewModel(summary, defaultMessage));
    }

    private void ConfirmCommit()
    {
        if (_state.ModalOverlay is not CommitViewModel vm || _commitTarget is not { } target) return;
        var message = vm.Message.Trim();
        _commitTarget = null;
        DismissModal();
        _ = CommitToGitHubAsync(target, message.Length == 0 ? vm.DefaultMessage : message);
    }

    private async Task CommitToGitHubAsync(GitHubTarget target, string message)
    {
        if (_doc is null) return;

        // コミットの対象は常にローカルの最新内容。保存は自動保存（または手動保存）が担うが、
        // それがオフの環境でも古い内容をコミットしないよう、念のためここでも確定させる。
        if (_state.IsDirty) Save(false);
        if (_doc.Path is null) { SetFailure(Strings.Main_NoSavePathStatus); return; }

        SetGitHubBusy(true);
        SetStatus(Strings.GitHub_Committing);
        try
        {
            var localPath = _doc.Path;
            var synced = _services.ReadGitHubBase(target, localPath);
            var files = new List<GitHubFileChange> { new(target.JsonPath, _services.ReadAllText(localPath), synced?.JsonSha) };

            var csvPath = Settings.ChangelogPath ?? ChangelogService.DefaultPathFor(_doc.Path);
            if (target.ChangelogPath.Length > 0 && _services.FileExists(csvPath))
            {
                var csvText = _services.ReadAllText(csvPath);
                if (!csvText.StartsWith(string.Join(',', ChangelogService.DefaultHeader)))
                    csvText = string.Join(',', ChangelogService.DefaultHeader) + "\n" + csvText;
                files.Add(new GitHubFileChange(target.ChangelogPath, csvText,
                    synced?.CsvPath == target.ChangelogPath ? synced.CsvSha : null));
            }

            // 辞書と更新履歴は 1 本のツリーに積んでから 1 回でコミットする（片方だけ更新した中途半端な
            // コミットにしない）。
            var result = await _services.CommitGitHubAsync(target, files, message);
            Batch(() =>
            {
                if (_closing) return;
                if (!result.Ok)
                {
                    if (result.AuthFailed) _services.DeleteGitHubToken();
                    SetFailure(string.Format(Strings.GitHub_CommitFailedStatus, result.Message));
                    if (result.Conflict)
                    {
                        Confirm(Strings.GitHub_CommitDialogTitle, Strings.GitHub_RemoteUpdatedConflict,
                            (Strings.GitHub_LoadButton, false, () => _ = LoadFromGitHubAsync()),
                            (Strings.Common_Close, false, null));
                    }
                    return;
                }
                var sentCsv = files.ElementAtOrDefault(1);
                _services.WriteGitHubBase(target, localPath, new GitHubBase(files[0].Content, GitHubApi.BlobSha(files[0].Content),
                    sentCsv?.Path, sentCsv?.Content, sentCsv is null ? null : GitHubApi.BlobSha(sentCsv.Content)));
                _state.IsGitHubSynced = true;
                SetSuccess(Strings.GitHub_Committed);
            });
        }
        catch (IOException ex)
        {
            _services.LogError("コミット対象ファイルの読み込み", ex);
            Batch(() => SetFailure(string.Format(Strings.GitHub_CommitFailedStatus, ex.Message)));
        }
        finally
        {
            Batch(() => SetGitHubBusy(false));
        }
    }
}
