# のこり帳

残り日数がわかるスケジュールと、チェックできる備忘録のアプリです。Web 版（PWA）と Windows アプリがあり、同じデータを使えます。

- データは各自の Google ドライブの「アプリ専用領域」に保存します。ドライブの通常のファイルには触れません。
- ログイン中は、起動時と画面に戻った時に読み込み、追加・変更・削除のたびに保存します。
- オフラインでも使えます。未保存の変更は端末に残り、次に接続した時に保存します。
- 複数の端末で編集した時は、項目ごとに新しい方を残します。
- 「選択」を押すと、予定や備忘録を複数選んで、まとめて完了・削除できます。
- 予定は終日か、開始・終了の時刻つきで登録できます。
- 残りは、暦の日数と出社日数の両方で表示します。出社日数は、基準日の翌日から予定の当日までを数えます。
- 「出社日・休日」で、出社する曜日、祝日、会社休日、有休、休日の出社を設定できます。設定も全端末で共通です。
- 「基準日」を変えると、その日から見た残りを表示します。「今日」で戻ります。開き直した時も今日に戻ります。

| 場所 | 内容 |
|---|---|
| `app` | Web 版。`main` を更新すると <https://tri-ton-novel.github.io/NOKORITYOU/> に自動で公開されます |
| `windows` | Windows アプリ（C# / WPF） |
| `test`、`windows/Nokori.Test` | テストと、テスト用のダミーの Google |

## 使い始める

### 1. Google との連携

「設定」にクライアント ID を貼り付けて「保存してログイン」を押します。英語学習アプリと同じ ID を使えます。

Google Cloud 側に必要なのは次の2つだけです。

- 「承認済みの JavaScript 生成元」に `https://tri-ton-novel.github.io` がある
- 同じプロジェクトで Google Drive API が有効

ログインの許可は約1時間で切れます。切れた後は「再接続」を押すと、保存と読み込みを再開します。それまでの変更は端末に残ります。

### 2. 他の端末

設定画面の「他の端末用のリンクをコピー」で作ったリンクを開くと、クライアント ID の入力を省けます。
iPhone でホーム画面に追加したアプリは、アプリの設定画面にリンクかクライアント ID を貼り付けてください。

### 3. Windows アプリ

1. `windows/build.ps1` で `dist/Nokori.exe` を作る（作る PC には .NET 10 SDK が必要。使う PC には不要）
2. 「設定」に同じクライアント ID を貼り付け、「保存してログイン」を押す
3. ブラウザーで開いたページで「Googleでログイン」を押す

ログインには公開ページの `windows.html` を使います。ログイン情報は Windows の機能で暗号化し、`%APPDATA%\Nokori` に保存します。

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

保存データの形式と統合の規則は `app/js/model.js` と `windows/Nokori/Core/Model.cs` で、出社日と祝日の計算は `app/js/workdays.js` と `windows/Nokori/Core/WorkDays.cs` で同じにしてください。祝日は現在の祝日法から計算しているので、法律が変わった時は両方を直します。

## 注意

- ドライブの「アプリの管理」などからこのアプリのデータを削除すると、保存内容も消えます。
- 別の Google Cloud プロジェクトのクライアント ID に変えると、以前のデータは見えなくなります。
- `app/manifest.webmanifest` の `id` は変えないでください。同じサイトの他のアプリと重なると、アイコンから別のアプリが開きます。
- `app` のファイルを増減した時は、`app/sw.js` の `FILES` と `CACHE` の番号も更新してください。
