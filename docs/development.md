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
- `App.xaml` のリソースが要るテストは、App を持つ専用のスレッドで走らせる（`Tests/AppThread.cs`）。
  このスレッドで開く `FramelessWindow` の窓は、Windows 上は表示中のまま画面に描かれず、最前面にもならない（`Tests/HiddenWindow.cs`）。画面を写し取って画素を調べるテストには使えない。
- 本物の起動処理（`App.OnStartup`）は `Tests/AppStartupTests.cs` だけが走らせる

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
  - 表示の設定（`ViewModels/DisplaySettingsViewModel.cs` の倍率・書体・密度と、`SettingsViewModel` の配色・高コントラスト）は
    設定ウィンドウの「表示」タブに置く。選んだ時点で反映するので、［適用］で反映する他のタブとはタブ単位で分け、
    ［適用］・［キャンセル］と閉じるときの確認の対象にしない（ZasDesignSystem rules.md「設定の反映方式を混在させない」）
- 標準の枠は消してある（`WindowStyle="None"` ＋ `WindowChrome`）。移動・最大化・最小化・閉じるは自前。
  ウィンドウの大きさは `settings.json` に覚える
- 自前の最大化ボタンに乗せると、Windows 11 のスナップレイアウトが出る（`Views/SnapLayout.cs`）。Windows は `WM_NCHITTEST` に `HTMAXBUTTON` と答えた場所を最大化ボタンとみなして一覧を出すので、窓の手続きに割り込み、ボタンの上ではそう答える。
  - `HTMAXBUTTON` と答えた場所は非クライアント領域になり、WPF にマウスの入力が届かない。マウスでは `Click`・`IsMouseOver`・`IsPressed` が動かず、ToolTip も出ない（代わりに一覧が出る）。
  - そのためホバーと押下は、非クライアントのメッセージ（`WM_NCMOUSEMOVE`・`WM_NCMOUSELEAVE`・`WM_NCLBUTTONDOWN`・`WM_NCLBUTTONUP`）から `SnapLayout.ButtonState` に起こす。`Themes/Theme.xaml` の `MaximizeIconButton` のトリガーがそれを読み、`IconButton` のホバー・押下と同じ見た目にする。離したときはボタンの `Click` を上げるので、最大化はクリックと同じ処理を通る。
  - キーボードと UI オートメーションは、`Button` の `Click` をそのまま通る。
  - 割り込みは `OnSourceInitialized` で `base` の後に足す。`WindowChrome` も `WM_NCHITTEST` に答え、後から足した手続きほど先に呼ばれるため。
  - 確認ダイアログの層に覆われたボタンには `HTMAXBUTTON` と答えない。
  - `WindowStyle` は `None` のままにする。`None` と `WindowChrome` の組み合わせでも、`HTMAXBUTTON` と答えれば一覧が出る。
  - 最大化ボタンを持つ窓を足すときは、ボタンの `Style` を `MaximizeIconButton` にし、`OnSourceInitialized` で `SnapLayout.Attach` を呼ぶ。
- 最大化した窓は、`Views/MaximizedBounds.cs` がモニタの作業領域に合わせる。標準の枠が無い窓を、Windows はモニタ全体より枠の太さだけ大きく最大化し、中身の端が欠けるため。
  - `ResizeMode` が `CanResize` の窓を足すときは、最大化ボタンが無くても `OnSourceInitialized` で `MaximizedBounds.Attach` を呼ぶ。Win+↑ や画面の上端へのドラッグで最大化できるため。
  - 最大化中は `WM_NCHITTEST` に `HTCLIENT` と答え、窓の縁の大きさを変える帯を働かせない。画面の上端でもヘッダを掴めるようにするため。`SnapLayout.Attach` は `MaximizedBounds.Attach` の後に呼ぶ。逆にすると最大化中にスナップレイアウトが出ない。
- ヘッダのダブルクリックは最大化と元に戻すを切り替え、最大化中のドラッグは窓を元の大きさに戻して動かす（`Views/HostWindow.cs`）。最大化ボタンの無い設定ウィンドウでは、ドラッグだけが働く。
- 窓の外周の線（1px）は `Themes/Theme.xaml` の `FramelessWindow` が引き、最大化中は消す。標準の枠を消した窓を足すときは、この `Style` を付ける。
- 最小化・最大化・閉じるのボタン（`Themes/Theme.xaml` の `CaptionButton` と、その派生の `MaximizeIconButton`・`CloseIconButton`）は、ヘッダの上端・下端・右端まで押せる。
  - ヘッダの上下と右には `Padding` を付けず、余白は題の側に付ける。
  - 窓の縁の大きさを変える帯（`WindowChrome` の `ResizeBorderThickness`）と重なる所は、ボタンを優先する。ボタンのある右上の隅では、窓の大きさを変えられるのは外周の線（1px）の上だけになる。
- 単語ウィンドウと単語数ウィンドウは標準の枠を持つので、`Views/HostWindow.cs` から派生させない。`MaximizedBounds` が最大化中の `WM_NCHITTEST` にすべて `HTCLIENT` と答え、標準のタイトルバーが働かなくなるため。
- 単語ウィンドウ・単語数ウィンドウ・持ち出したタブの独立ウィンドウは意図的に別 HWND
- WebView2 は子 HWND なのでキャプチャに映るが、WPF より手前に描画される（airspace 問題）。窓全体を覆う
  確認ダイアログを開いている間は自動で隠す。他のタブとは枠を分け合うだけなので隠さない

ファイルダイアログ（開く／保存／フォント選択）だけは OS のウィンドウを使う例外で、配信には映らない。

## テーマの制約

配色は `Themes/Dark.xaml`・`Themes/Light.xaml`・`Themes/HighContrast.xaml`、コントロールの外見は `Themes/Theme.xaml` に置く。
キー名を変えるとオーバーレイ類まで壊れるため、調整は値の変更でおこなう。

- 起動時に `Views/ThemePalette.cs` が配色の辞書を選び、そのあとアイコンの辞書（`Themes/Icons.xaml`）、外見の辞書の順に読み込む。選び方は `ThemePalette.Select` のとおり
  - Windows のハイコントラストがオンなら、それに従う。OS の色（`SystemColors`）で配色を組み立て、アプリの配色と高コントラストの設定は使わない（設定画面の選択肢も無効にする）
  - そうでなく、設定の高コントラストがオンなら、白黒の配色にする。地の色は設定の配色で決まり、ライトなら白、ダークなら黒にする
  - どちらでもなければ、設定の配色（OS に合わせる・ライト・ダーク）に従う
- 設定の「表示」タブで配色か高コントラストを選ぶと、`AppMediator` がその場で保存して `HostCommand.ApplyTheme` を出し、
  `App` が `ThemePalette.Load` で配色の辞書を入れ替える。再起動は要らない。今と同じ値を選んだときは入れ替えない
- Windows のハイコントラストの切り替えと、その色やアプリ モードの変更は、`ThemePalette` が OS の通知を受けて読み直す
- **配色の辞書にあるキー（色・ブラシ）は `DynamicResource` で、それ以外（スタイル・アイコン・変換器・画面の中のキー）は `StaticResource` で引く**。
  `Theme.xaml` の中も画面の XAML もコードも同じ
  - 配色を選び直すときは `ThemePalette.Load` を呼び直すだけで済む。配色の辞書だけを同じ位置で入れ替え、外見は読み直さない
  - 配色を `StaticResource` で引くと、引いた時点の色で固まり、切り替えが届かない
  - 配色に依存しないものを `DynamicResource` で引くと、キーの打ち間違いが黙って無視され、`Storyboard` の中では例外になる
  - コードでは、配色は `SetResourceReference`、それ以外は `FindResource` で引く。凡例の FlowDocument（`Services/MarkdownRenderer.cs`）も
    要素ごとに `SetResourceReference` を張るので、描き直さなくても配色に追随する
  - `Tests/ThemePaletteTests.cs` が XAML の参照を検査する
- 配色の辞書は `App.xaml` に書かない。`ThemePalette` が入れ替える位置を持てなくなる
- `Theme.xaml` の中に色の値を書かない。配色の辞書に置かないと切り替えの対象から漏れる。`Tests/ThemePaletteTests.cs` が検査する
- `Storyboard` の中では `DynamicResource` を使えない（固定されるため）。アニメーションで色を動かす場合は、配色を引いた部品の `Opacity` などを動かす
- 一覧の行やメニューの項目のホバーは、置いた面の一段上の階調（`RowHover`）で塗る。`Panel` で塗る器（`PanelSurface`・`Card`・`FilterCard` など）は
  スタイルで `v:PanelHover.IsOn` を立て、中の部品が引く `RowHover` を `RowHoverOnPanelColor` に差し替える。中の部品は `RowHover` を `DynamicResource` で引く
  - 差し替えを `Style.Resources` にブラシで置いてはいけない。同じスタイルの器すべてでブラシ 1 つを共有し、配色を切り替えても色が追随しない。
    `Views/PanelHover.cs` は器ごとにブラシを作る
- `Dark.xaml`・`Light.xaml`・`HighContrast.xaml` は同じキーを持つ。どれかにしか無いキーは、その配色のときだけ見つからずに落ちる
- 高コントラスト（ZasDesignSystem tokens.md「高コントラストモード」）は地と図の 2 色だけで描き、選択中や押下は図と地の反転で示す。
  ライト・ダークでは気付かない取り違えが、高コントラストでだけ文字が消える形で出る
  - ファイルで持つのは地が白の組（`HighContrast.xaml`）だけで、地が黒の組と OS の色の組は `ThemePalette` がその色を値で置き換えて作る。
    そのため `HighContrast.xaml` には白・黒・`#767676`（無効）・透明以外の色を書かない。`Tests/ThemePaletteTests.cs` が検査する
  - 影・半透明・背面を覆う色は使わない。`Scrim` と運び先・結合の塗り（`DropFill`・`JoinFill`）は透明にし、運び先は破線（`DropBorder`）、結合は実線（`JoinBorder`）の枠で示す
  - ホバーの面（`RowHover`・`ButtonHover`）は地と同じ色になるので、ホバーは `Views/HoverRing.cs` が部品の内側に重ねる太さ 2 の枠で示す。
    ホバーで見た目が変わる部品のスタイル（一覧の行の ⋯ の `RowMenuButton` を含む）には `v:HoverRing.IsOn` を立てる。
    部品の `BorderThickness` を太くすると中身が動くため、枠は AdornerLayer に描く
  - ステータスバーは光らせない。失敗の通知を表示している間だけ、図と地を反転する（`Views/MainWindow.xaml`）
  - 配色の値だけでは表せない切り替えは、`Views/ContrastState.cs` の `IsHigh`・`FollowsSystem` を `{x:Static}` でバインドして行う
  - 押下で背景を塗るボタンの文字（`ButtonTextActive`）は地の色になる。背景を塗らないボタン（`GhostButton` とそれを継ぐもの）の押下には `GhostTextActive` を使う
  - 選択中の面（`AccentDim`）は図の色になる。その上の文字は `SelectedText` にする
  - 選択していないタブの枠は `TabBorder` で引く。ライト・ダークでは透明で、高コントラストではタブ列とページが同じ地になるため図の色になる
  - タブの間隔を `TabItem` の右の正の `Margin` で取らない。`TabPanel` はその分だけタブの右端を削り、右の枠が消える。間隔はテンプレートの中の要素の `Margin` で取る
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
  原画 `AppIcon/app-icon.svg` と、タイトル行に描く図柄 `Themes/AppIcon.xaml` も同じスクリプトが書き出す。どれも手で差し替えない。描き方と寸法は ZasDesignSystem
  `design-system/app-icons/README.md` に従う。32px 以下は隙間を広げた版で描く。窓の `Icon` は指定せず、実行ファイルのアイコンをそのまま使う
- ボタンのホバー・押下で文字に下線を引かない（Windows の標準のボタンには付かず、リンクと紛れる）
- 上端はタイトル行（アプリアイコン・`ZasDict: 辞書名`・未保存の印・最小化／最大化／閉じる）とメニューバー（メニューと近道のボタン）の 2 段。
  最大化と元に戻すのボタンは、窓の状態に合わせてコードビハインドが `Content` のアイコン（`Icon_crop_square` / `Icon_filter_none`）を差し替える
- 文字の大きさは `{Binding Source={x:Static vm:FontScaleState.Instance}, Path=Scale, Converter={StaticResource ScaleFont}, ConverterParameter=body}`
  のように、ConverterParameter に文字スタイルのトークン名（`display` `h1` `h2` `h3` `body` `dense` `oneline` `mono` `small`）を書く。
  大きさと行高は `Services/DisplayScale.cs` の `TextStyles` が持つ。文字の大きさは密度によらない。
  数値を書くとその px に文字の大きさの倍率だけを掛ける（入力欄の幅・アイコンなど、文字に合わせて伸ばす寸法に使う）。14px 未満の文字は作らない
- 密度の「詰める」は、文字の大きさを変えずに余白と行の間を詰める
  - 文字まで小さくすると、文字の大きさの設定と見分けが付かなくなる
  - 行高は `TextStyles` の詰めるときの比に替わる。余白（Padding・Margin）は半分になる（`Services/DisplayScale.cs` の `Spacing`）
  - 余白は数値で直に書かず、`Padding="{v:Space '18,12'}"`・`<Setter Property="Margin" Value="{v:Space 24}" />` のように `{v:Space}` で書く。
    書き方は Thickness と同じ（1 値・2 値・4 値）で、値は標準の密度のもの。`,` を含むときは引用符で囲む。密度を切り替えると開いている画面にもその場で届く
  - 文字の倍率に合わせて伸ばす余白は `ScaleThickness` で書く。こちらも密度で詰めてから倍率を掛ける
  - 次のものは詰めず、数値のまま書く。4 未満の値（枠線を重ねる・下線の分だけずらすといった継ぎ目の調整で、詰めると線がずれる）。
    負の Margin と、それと対になる Padding（フォーカスの枠を外へ出す・光らせる範囲を広げるといった位置合わせ）。
    `MinHeight`・`MinWidth`（操作の範囲を狭めると押し違いが増える。ZasDesignSystem tokens.md の `size-control-*`・`size-target-*`）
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
- 書き込む前に、ブランチ先端での各ファイルの blob の sha を Contents API で取り、最後に同期した版の sha と違えば止める。
  全文で置き換えるので、止めないと他の端末の変更が黙って消える。確かめた後に先を越された場合は、ref の fast-forward 更新が失敗して弾かれる
- 最後に同期した版（JSON・CSV の全文と sha）は `%APPDATA%\ZasDictWin\github\base\` に置く。
  リポジトリ・ブランチ・パスとローカルのファイルの組ごとに 1 つ。読み込みとコミットのたびに書き換える
- 統合は `DictionaryMerge`（辞書。3 方向）と `ChangelogMerge`（更新履歴）で行う。端末によって結果が変わらないよう、
  ZasDictAndroid の `DictionaryMerge.kt`・`ChangelogMerge.kt` と同じ規則に保つ。片方を変えたらもう片方とテストも揃える
