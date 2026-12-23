# のこり帳

残り日数がわかるスケジュールと、チェックできる備忘録のアプリです。Web 版（PWA）と Windows アプリがあり、同じデータを使えます。

- データは各自の Google ドライブの「アプリ専用領域」に保存します。ドライブの通常のファイルには触れません。
- 起動時と画面に戻った時に読み込み、追加・変更・削除のたびに保存します。
- オフラインでも使えます。未保存の変更は端末に残り、次に接続した時に保存します。
- 複数の端末で編集した時は、項目ごとに新しい方を残します。
- 「選択」を押すと、予定や備忘録を複数選んで、まとめて完了・削除できます。

| 場所 | 内容 |
|---|---|
| `app` | Web 版。`main` を更新すると <https://tri-ton-novel.github.io/NOKORITYOU/> に自動で公開されます |
| `windows` | Windows アプリ（C# / WPF） |
| `test`、`windows/Nokori.Test` | テストと、テスト用のダミーの Google |

## 使い始める

### 1. Google との連携（最初の1回だけ）

すでに「ウェブ アプリケーション」のクライアント ID がある時は、下の2つの URI を追加し、同じプロジェクトで Google Drive API を有効にすれば、そのまま使えます。

ない時は、Web 版を開いて「**設定**」を押し、画面の手順に沿ってクライアント ID を作ります。最後にクライアント ID を貼り付けて「保存してログイン」を押します。

「承認済みのリダイレクト URI」には次の2つを登録します。末尾の `/` まで完全に一致させてください。

- `https://tri-ton-novel.github.io/NOKORITYOU/`（Web 版）
- `http://localhost:53178/`（Windows アプリ）

### 2. 他の端末

設定画面の「他の端末用のリンクをコピー」で作ったリンクを開くと、クライアント ID の入力を省けます。
iPhone でホーム画面に追加したアプリは、Safari と保存場所が別です。アプリの設定画面に、リンクかクライアント ID を貼り付けてください。

全端末で入力を省きたい場合は、`app/config.js` にクライアント ID を書いて公開する方法もあります（公開されても問題ない値です）。

### 3. Windows アプリ

1. `windows/build.ps1` で `dist/Nokori.exe` を作る（作る PC には .NET 10 SDK が必要。使う PC には不要）
2. アプリの「設定」に Web 版と同じクライアント ID を貼り付け、「保存してログイン」を押す

ID だけの場合、許可は約1時間で切れます。切れた後は、起動時や変更の保存時にブラウザーのタブが開いて再接続します。
ブラウザーを開きたくない時は、Google Cloud のクライアントの画面でダウンロードした JSON ファイルを、「設定」の「ブラウザーを開かずに同期する」で読み込みます。

JSON ファイルには**クライアント シークレット**が入っています。GitHub などに公開しないでください。ログイン情報は Windows の機能で暗号化し、`%APPDATA%\Nokori` に保存します。

### 4. PWA としてインストールする

- **Windows**：Edge または Chrome で開き、アドレスバーのインストールボタンを押す
- **Android**：Chrome のメニュー →「ホーム画面に追加」
- **iPhone / iPad**：Safari の共有 →「ホーム画面に追加」

## 開発

```powershell
powershell -ExecutionPolicy Bypass -File serve.ps1          # 通常版   http://localhost:5178/
powershell -ExecutionPolicy Bypass -File serve.ps1 -Dummy   # ダミー版 http://localhost:5179/
```

ダミー版は、ログインと保存先を PC 内のダミーに置き換えます。Google とは通信せず、サーバーを止めるとデータは消えます。

- Web 版のデータ処理のテスト：<http://localhost:5178/__test/>
- Windows アプリのテスト：ダミー版を起動して `dotnet run --project windows/Nokori.Test`
- Windows アプリをダミーにつなぐ：`dist\Nokori.exe --dummy`

保存データの形式と統合の規則は、`app/js/model.js` と `windows/Nokori/Core/Model.cs` で同じにしてください。

## 注意

- ドライブの「アプリの管理」などからこのアプリのデータを削除すると、保存内容も消えます。
- 別の Google Cloud プロジェクトのクライアント ID に変えると、以前のデータは見えなくなります。
- `app` のファイルを増減した時は、`app/sw.js` の `FILES` と `CACHE` の番号も更新してください。
