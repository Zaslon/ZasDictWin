# ZasDict for Windows

イジェール語用ローカル辞書ソフト ZasDict の Windows 版。C# / .NET 8 / WPF 製。
OBS で画面を配信しながら編集することを前提に、ダイアログやメニューをすべてメインウィンドウ内に描いています。

## 主な機能

- OTM-JSON 辞書の閲覧・検索・編集（未知のフィールドは保ったまま書き戻す）
- 例文の管理と ZpDIC Online への照会
- 関連語の対照登録の自動反映、更新履歴 CSV の記録
- GitHub 上の辞書を読み込み・コミットする GitHub モード
- 方言変換、IPA → 綴り、統計、凡例の表示・編集
- 枠の分割とタブの持ち運びで自由に組める画面、タブの独立ウィンドウ化
- 配信用の単語ウィンドウ・単語数ウィンドウ、埋め込みブラウザ（WebView2）
- Heksa フォントによるイジェール文字表示
- メニューバー（Alt / F10 で移る）と、UI 倍率・文字の大きさ・書体・密度を選べる表示の設定
- ライト・ダークの配色と、白黒の高コントラスト（Windows のハイコントラストにも従う）

## OBS で映す

1. ソースに［ウィンドウキャプチャ］を追加し、`ZasDict for Windows` を選ぶ
2. 単語や語数を別枠で見せる場合は、メニューバーの［ウィンドウ］から単語ウィンドウ・単語数ウィンドウを開き、
   それぞれ［ウィンドウキャプチャ］で `ZasDict 単語ウィンドウ` `ZasDict 単語数ウィンドウ` を選ぶ
3. 切り抜くなら、設定 → 単語ウィンドウ で背景色を `#00B140` にして OBS 側でクロマキーを掛ける（2 つの窓で共通）
4. 持ち出したタブの独立ウィンドウは本体のキャプチャに映らない。本体の枠に戻すか、
   `ZasDict 統計` のような題の窓を別ソースとして選ぶ

ファイルダイアログ（開く／保存／フォント選択）は OS のウィンドウなので配信には映りません。

## 必要なもの

- .NET 8 デスクトップランタイム（自己完結ビルドなら不要）
- WebView2 ランタイム（ブラウザ機能のみ。Windows 10 以降ならほぼ Edge に同梱）
- Heksa フォント `Fazik-regular.ttf`（任意。リポジトリには含まない。設定 → 一般 でファイルを選ぶか、PC にインストールしてから選ぶ）

## ビルド

.NET 8 SDK が必要です。

```
dotnet test ZasDictWin.sln -c Release
dotnet publish ZasDictWin.csproj -c Release --no-build
```

ビルドのたびにパッチ番号が 1 つ進むため、`dotnet test` でのビルドを publish でそのまま使う（`--no-build`）。

配布用の exe、成果物の削除などは [開発者向け](docs/development.md) を参照。

## ライセンス表記

アイコン（`Themes/Icons.xaml`）は Google の [Material Symbols](https://fonts.google.com/icons)（Rounded）を基に、塗りを変更できるようにしたものです（Apache License 2.0、[licenses/LICENSE-material-symbols.txt](licenses/LICENSE-material-symbols.txt)）。変更箇所は各図形の直前のコメントに記してあります。

## ドキュメント

- [使い方](docs/usage.md) — 画面の分割とタブ、メニューバー、表示の設定、GitHub モード、キーボード操作
- [データと設定ファイル](docs/data.md) — 辞書・例文の形式、`%APPDATA%\ZasDictWin\` のファイル、障害ログ、語源欄の描き分け
- [開発者向け](docs/development.md) — ビルド・配布、OBS 前提の実装制約、テーマの制約、GitHub 通信の仕組み
- [用語集](docs/glossary.md) — UI に表示する ZasDict 固有の用語（Android 版と共有）
