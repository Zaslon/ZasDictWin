# 開発者向け

## ビルドとテスト

.NET 8 SDK が必要。Visual Studio 2022 なら `ZasDictWin.sln` を開いて実行できる。

```
dotnet build ZasDictWin.sln -c Release
dotnet run --project ZasDictWin.csproj
dotnet test ZasDictWin.sln
```

単体テスト（`Tests/`、xUnit）は画面の裁定（`Mediator/`）・入力の経路（`Root/`）・`Services/`・`Models/`・
`ViewModels/`・`Presenters/` を、窓を作らずに検査する。WPF の要素が要るテストは STA スレッドで走らせる（`Tests/Sta.cs`）。

- 実際の通信はしない。GitHub と ZpDIC Online の HttpClient は偽の応答を返すもの（`Tests/FakeHttp.cs`）に差し替える
- ファイルダイアログは使わない
- 利用者の `%APPDATA%\ZasDictWin`（`settings.json`・`choices.json`・トークン・`error.log`）には触れない。
  テストは起動時に置き場（`Services/AppDataDir.cs`）を一時フォルダへ向け直す。
  **`%APPDATA%` 下に新しいファイルを置くときは、必ず `AppDataDir` を通してパスを作ること**（直に組むとテストが実データを読み書きする）

### 配布用の実行ファイル

```
dotnet publish ZasDictWin.csproj -c Release
dotnet publish ZasDictWin.csproj -c Release -p:SelfContained=true   # ランタイムの無い環境向け
```

- 出力は `bin\Release\net8.0-windows10.0.17763.0\win-x64\publish\ZasDictWin.exe` の 1 個（`win-x64` 固定）。
  通常は約 2.1MB で .NET 8 デスクトップランタイムが必要。自己完結は約 67MB で、初回起動時の展開があるぶん遅い
- `WebView2Loader.dll` はネイティブ DLL なので、初回起動時に `%TEMP%\.net\ZasDictWin\` へ展開される。
  exe を消してもこの展開先は残る

### ビルド成果物の削除

```
dotnet msbuild ZasDictWin.csproj -t:Distclean
```

`bin\` `obj\` と展開先 `%TEMP%\.net\ZasDictWin\` をまとめて消す。`dotnet clean` は `publish\` を残すため、
古い exe が積み上がるのを避けるにはこちらを使う。

- **publish した exe も消える**。配る 1 個は先に別の場所へコピーするか、`-o` で `bin\` の外へ出しておく
- アプリを起動したままだと exe がロックされて消しきれない

### 依存パッケージ

`Microsoft.Web.WebView2`（ブラウザ用）だけを使う。実行には WebView2 ランタイムが必要で、Windows 10 以降なら
Microsoft Edge に同梱されていることがほとんど。無い場合は
[Evergreen ランタイム](https://developer.microsoft.com/microsoft-edge/webview2/) を導入する。
ランタイムが無くてもアプリは起動し、ブラウザのタブにエラーが出る。

## OBS 前提の実装制約

OBS の［ウィンドウキャプチャ］は対象ウィンドウの HWND だけを取り込むため、別ウィンドウとして生成される
UI 要素は配信に映らない。これを避けるため次の構成を取っている。

- `MessageBox` / `ContextMenu` / `ComboBox` のドロップダウンは使わない。確認・警告・単語ごとの操作メニューは
  メインウィンドウ内のオーバーレイ層に描く。確認ダイアログだけは枠に入らず、中央のモーダルとして重ねる
- `ToolTip` も配信に映らないので補助説明にだけ使う。それが唯一の手掛かりになる情報は画面上の文字や図形でも示す
  （未保存はヘッダのドット。タイトルの `*` はタスクバー・Alt+Tab 用で、枠を消したウィンドウの中には描かれない）
- 自前コントロール
  - `Views/SelectableText.cs`: 単語詳細の本文。読み取り専用の `TextBox` / `RichTextBox` を素の文字に見えるまで
    削ったもの（`TextBlock` は文字を選べないため）。標準の右クリックメニューは `Popup` なので出さない。
    ホイールは中の `ScrollViewer` が食うので親へ流し直す
  - `Views/DropDown.cs`: プルダウン。一覧を `Popup` ではなくウィンドウ最上段の `AdornerDecorator` に描く。
    `IsEditable` で一覧に無い値も打てる（単語エディタの関係名）
  - `Views/MenuButton.cs`: メニューバーの見出しと、一覧の行の ⋯。一覧は DropDown と同じく `AdornerDecorator` に描く。
    項目は `MenuActionSpec`（見出し・アクセスキー・ショートカットの表示と、上げる Intent だけの入れ物）で、
    並びと有効・無効は `Mediator/AppMediator.cs` が組む。標準の `Menu` は一覧が `Popup` になるので使わない。
    メニューバーのキー操作（Alt・F10・Alt+文字・左右の矢印・Esc で元の要素へ戻る）は `MenuButton` と
    `Views/MainWindow.xaml.cs` が持つ。項目の右端のショートカットは表示だけで、キーの割り当ては `MainWindow.OnShortcutKeyDown`
  - `Views/RadioGroup.cs`・`Views/HeadedRow.cs`: ラジオグループ（ZasDesignSystem components.md「ラジオグループ」）。
    検索方法・検索対象・配色・編集モード・Heksa の取り先・密度に使う。Tab では選択中の選択肢にだけ止まり、
    矢印キーでフォーカスと選択を同時に移す
  - 表示の設定（`ViewModels/DisplaySettingsViewModel.cs`）は設定ウィンドウの「表示」タブに置く。選んだ時点で反映するので、
    ［適用］で反映する他のタブとはタブ単位で分け、［適用］・［キャンセル］の対象にしない
- 標準の枠は消してある（`WindowStyle="None"` ＋ `WindowChrome`）。移動・最大化・最小化・閉じるは自前。
  ウィンドウの大きさは `settings.json` に覚える
- 自前の最大化ボタンに乗せると、Windows 11 のスナップレイアウトが出る（`Views/SnapLayout.cs`）。Windows は `WM_NCHITTEST` に `HTMAXBUTTON` と答えた場所を最大化ボタンとみなして一覧を出すので、窓の手続きに割り込み、ボタンの上ではそう答える。
  - `HTMAXBUTTON` と答えた場所は非クライアント領域になり、WPF にマウスの入力が届かない。マウスでは `Click`・`IsMouseOver`・`IsPressed` が動かず、ToolTip も出ない（代わりに一覧が出る）。
  - そのためホバーと押下は、非クライアントのメッセージ（`WM_NCMOUSEMOVE`・`WM_NCMOUSELEAVE`・`WM_NCLBUTTONDOWN`・`WM_NCLBUTTONUP`）から `SnapLayout.ButtonState` に起こす。`Themes/Theme.xaml` の `MaximizeIconButton` のトリガーがそれを読み、`IconButton` のホバー・押下と同じ見た目にする。離したときはボタンの `Click` を上げるので、最大化はクリックと同じ処理を通る。
  - キーボードと UI オートメーションは、`Button` の `Click` をそのまま通る。
  - 割り込みは `OnSourceInitialized` で `base` の後に足す。`WindowChrome` も `WM_NCHITTEST` に答え、後から足した手続きほど先に呼ばれるため。
  - 窓の縁の大きさを変える帯（`WindowChrome` の `ResizeBorderThickness`）と、確認ダイアログの層に覆われたボタンには `HTMAXBUTTON` と答えない。
  - `WindowStyle` は `None` のままにする。`None` と `WindowChrome` の組み合わせでも、`HTMAXBUTTON` と答えれば一覧が出る。
  - 最大化ボタンを持つ窓を足すときは、ボタンの `Style` を `MaximizeIconButton` にし、`OnSourceInitialized` で `SnapLayout.Attach` を呼ぶ。
- 単語ウィンドウ・単語数ウィンドウ・持ち出したタブの独立ウィンドウは意図的に別 HWND
- WebView2 は子 HWND なのでキャプチャに映るが、WPF より手前に描画される（airspace 問題）。窓全体を覆う
  確認ダイアログを開いている間は自動で隠す。他のタブとは枠を分け合うだけなので隠さない

ファイルダイアログ（開く／保存／フォント選択）だけは OS のウィンドウを使う例外で、配信には映らない。

## テーマの制約

配色は `Themes/Dark.xaml` と `Themes/Light.xaml`、コントロールの外見は `Themes/Theme.xaml` に置く。
キー名を変えるとオーバーレイ類まで壊れるため、調整は値の変更でおこなう。

- 起動時に `Views/ThemePalette.cs` が、設定の配色（OS に合わせる・ライト・ダーク）から配色の辞書を選び、
  アイコンの辞書（`Themes/Icons.xaml`）とともに外見の辞書より先に読み込む。App.xaml には書かない。並べて読み込むと、外見の辞書を読み込んだ時点で先に読んだ配色に
  結び付き、後から配色を差し替えてもスタイルに届かない。同じ理由で、`Theme.xaml` の中に色の値を書かない
  （同じ辞書の中の参照はビルド時に結び付く）。`Tests/ThemePaletteTests.cs` がこの 2 つを検査する
- `Dark.xaml` と `Light.xaml` は同じキーを持つ。片方にしか無いキーは、その配色のときだけ見つからずに落ちる
- 既定の TextBlock スタイルは文字色を本文色に固定する。`App` のリソースにある暗黙のスタイルなので、`ContentPresenter` が文字列から作る TextBlock にも掛かる。
  - 塗りや状態で文字色を変える部品のテンプレートでは、`ContentPresenter.Resources` に `<Style TargetType="TextBlock" BasedOn="{StaticResource InheritText}" />` を置き、部品の `Foreground` を継がせる。
  - 置き場所は `ContentPresenter.Resources` に限る。`ContentPresenter` が作る TextBlock は、暗黙のスタイルを探すときにテンプレートの中の祖先（枠の `Border` など）を見ず、`ContentPresenter` の次はアプリのリソースへ飛ぶ。祖先の Resources に置いても効かない。
  - ダークでは本文色と塗りの上の文字色（`OnFill`）がどちらも白に近く、継ぎ漏れに目で気付けない。`Tests/ThemePaletteTests.cs` の `LabeledControls_TextInheritsColorFromTheTemplate` が、文字を載せる部品（ボタン・チェックボックス・一覧の行・タブ・メニューの項目・ToolTip）のスタイルをすべてたどり、文字色の出どころが継承であることを確かめる。スタイルを足せば自動で対象に入る。
  - コードで作る TextBlock は、空のスタイルを明示して同じことをする（`Views/LocalizedText.cs` の `BuildTextBlock`）。
- 影・ぼかし（`DropShadowEffect` などの `Effect`）は使わない。ビットマップ化されて文字がにじみ、キャプチャの
  画質が落ちる。奥行きは面の明暗と枠線で表現する
- hover / pressed は背景を塗り替えずヴェール（`HoverVeil` / `PressedVeil`。ダークは白・黒、ライトは黒）を重ね、
  Primary などの塗りを潰さない
- 角の丸みは ZasDesignSystem tokens.md「角の丸み」の値だけを使う。カード・ダイアログ・ポップアップ・タブのページ `12`（radius-card）/
  ボタン・入力欄・タブ・メニューの項目・一覧の行 `8`（radius-control）/ タグ・件数欄 `6`（radius-chip）。
  枠の内側に収める角は、外の値から枠の太さを引く（ラジオグループの両端の選択肢の `7`）。
  チェックボックスの箱は部品の面ではないので DADS の比率（一辺 18 に `2`）のまま。
  長丸は使わない（短いタグがほぼ真円になり、隣の部品と形が揃わない）。そのため幅や高さが数 px の帯
  （一覧の選択の印・タブの下線・スクロールバーのつまみ）は角を丸めない
- 角を丸める要素は `Border` ではなく `v:SquircleBorder`（`Views/SquircleBorder.cs`）で描く。`Border` の `CornerRadius` は円弧で、
  tokens.md は超楕円を求める。プロパティは `Border` と同じ名前で、Setter・Trigger・TemplateBinding はそのまま使える。
  子は輪郭で切り抜かない。キー付きの面のスタイル（`Card` `FilterCard` `DropDownPanel` `DockTab` `AreaCorner` `RadioGroupFrame`）は
  `TargetType` が `v:SquircleBorder` なので、付ける要素も `v:SquircleBorder` にする
- アイコンは `Themes/Icons.xaml`（ZasDesignSystem の `design-system/icons/wpf/Icons.xaml` の写し。Material Symbols Rounded）の
  `Icon_名前` を使う。手で編集せず、DS 側で生成し直したものを写す。ボタンの `Content` に `{StaticResource Icon_名前}` を渡すと、
  `Theme.xaml` の `Geometry` 用 DataTemplate が size-icon（24）でボタンの文字色に塗る。文字に添えるときは `Viewbox` で 16 にする
  （`Path` の `Stretch` は使わない。図形の外接枠に合わせて拡大し、アイコンごとに大きさと位置が変わる）
- アプリアイコン（`ZasDictWin.ico`）は `python AppIcon/build.py` で書き出す（要 Pillow）。図形と色は `build.py` が正で、
  原画 `AppIcon/app-icon.svg` も同じスクリプトが書き出す。ico を手で差し替えない。描き方と寸法は ZasDesignSystem
  `design-system/app-icons/README.md` に従う。32px 以下は隙間を広げた版で描く。窓の `Icon` は指定せず、実行ファイルのアイコンをそのまま使う
- ボタンのホバー・押下で文字に下線を引かない（Windows の標準のボタンには付かず、リンクと紛れる）
- 上端はタイトル行（辞書名・未保存の印・最小化／最大化／閉じる）とメニューバー（メニューと近道のボタン）の 2 段。
  最大化と元に戻すのボタンは、窓の状態に合わせてコードビハインドが `Content` のアイコン（`Icon_crop_square` / `Icon_filter_none`）を差し替える
- 文字の大きさは `{Binding Source={x:Static vm:FontScaleState.Instance}, Path=Scale, Converter={StaticResource ScaleFont}, ConverterParameter=body}`
  のように、ConverterParameter に文字スタイルのトークン名（`display` `h1` `h2` `h3` `body` `dense` `oneline` `mono` `small`）を書く。
  密度ごとの大きさは `Services/DisplayScale.cs` の `TextStyles` が持ち、密度を変えると `Scale` の変更も通知されるので再計算される。
  数値を書くとその px に文字の大きさの倍率だけを掛ける（入力欄の幅・アイコンなど、密度で変えない寸法に使う）。14px 未満の文字は作らない
- UI 倍率は各ウィンドウの中身の根に `LayoutTransform` で掛ける（`FontScaleState.UiScaleTransform`）。別の視覚ツリーになる
  `ToolTip`・ドラッグ中の影の窓には、それぞれ同じ倍率を掛けている。新しく別の窓や Popup を足すときも掛けること。
  窓の `MinWidth` / `MinHeight` にも倍率を掛ける（`ScaleMinSize`）
- 書体は `FontScaleState.UiFont`（選んだ書体の後ろに表示言語の既定の書体を並べたもの）。窓の `FontFamily` と、
  窓の外へ描くもの（ToolTip・案内文字・ドラッグ中の影）はこれを引く。`Strings.UIFont` を直に書かない
- フォーカス表示は `FocusVisualStyle`（`FocusRing`：color-accent・太さ 2・要素から 2 離す）で付ける。キーボードで移ったときだけ描かれる。
  テンプレートの `IsFocused` / `IsKeyboardFocused` のトリガーでフォーカスを描かない（クリックでも出てしまう）。例外は入力欄（`TextBox`・打ち込める `DropDown`）で、
  クリックでも枠を color-accent・太さ 2 にする。枠を太くすると中の文字がずれるので、同じ角丸の枠を上に重ねて描く
- 入力欄の案内文字は `v:Placeholder.Text` 添付プロパティ。TextBox テンプレートが空のときだけ表示する
- `Views/StreamWindow.xaml`（単語ウィンドウ）と `Views/CountWindow.xaml`（単語数ウィンドウ）はテーマ適用外。
  背景色がクロマキー用の固定値になるため
- `TabItem` のカスタムテンプレートでは、ヘッダー用 `ContentPresenter` に必ず `ContentSource="Header"` を付ける。
  省略するとページ本体がヘッダー枠に描かれ、内側の ScrollViewer がスクロール不能になるうえ、FlowDocument が
  無限幅で Arrange されて PtsHost が FailFast（try/catch 不能）でプロセスを落とす
- オーバーレイ類の ScrollViewer は `HorizontalScrollBarVisibility="Disabled"` に統一する。横のはみ出しは
  折り返しと末尾省略で吸収する
- 暗黙の TextBlock スタイルは明示的な `Style` 指定で打ち消される。`Label` / `SectionHeading` などのキースタイル側で
  `TextWrapping="Wrap"` を宣言し直さないと、長い案内文の末尾が切れる
- 逆に `TextTrimming="CharacterEllipsis"` は `TextWrapping="NoWrap"` とセットで書く。既定が `Wrap` なので、
  書かないと省略記号が出ない。1 行に収めたい欄（見出し語の一覧、フッタのステータス、パス表示、案内文字）は両方を明示する
- ブラウザのステータス欄は長い URL の途中を `…` で省略する（`EllipsisMiddle`）

## GitHub モードの通信

- 読み取りは Contents API（Base64 で 1 ファイル取得。1MB を超える場合は、応答の sha で Git Data API の blob を生のまま取る。raw.githubusercontent.com の download_url は数 MB で 2 分を超えることがあるため、sha が無い応答に限って使う。通信のタイムアウトは 120 秒）
- 書き込みは Git Data API（ref → commit → tree → commit → ref 更新）。辞書 JSON と更新履歴 CSV を 1 本のツリーに
  積んで 1 回でコミットするので、片方だけ更新した中途半端なコミットにならない。ZasDictAndroid の
  `GitHubApiClient.commitFiles` と同じ組み立て方
- 基点は毎回ブランチ先端なので、ファイルの sha を覚えておく必要はない。他所が先に進めていた場合は
  ref の fast-forward 更新が失敗して安全に弾かれる
