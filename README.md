# のこり帳

残り日数がわかるスケジュールと、チェックできる備忘録のアプリです。`app` フォルダーがアプリ本体で、ビルドは不要です。

- データは各自の Google ドライブの「アプリ専用領域」に保存します。ドライブの通常のファイルには触れません。
- 起動時と画面に戻った時に読み込み、追加・変更・削除のたびに保存します。
- オフラインでも使えます。未保存の変更は端末に残り、次に接続した時に保存します。
- 複数の端末で編集した時は、項目ごとに新しい方を残します。

## 使えるようにする手順

### 1. アプリを HTTPS で公開する

このリポジトリは GitHub Pages で公開します。`main` が更新されるたびに、`app` フォルダーの中身が自動で公開されます。

1. GitHub の「Settings」→「Pages」で、「Source」を **GitHub Actions** にする（最初の1回だけ）
2. `main` を更新する。または「Actions」→「Pages」→「Run workflow」を押す
3. 公開後の URL は `https://tri-ton-novel.github.io/NOKORITYOU/`

URL を知っている人は画面を開けますが、見えるのはその人自身の Google アカウントのデータだけです。

### 2. Google Cloud で設定する

1. <https://console.cloud.google.com/> でプロジェクトを作る
2. 「API とサービス」→「ライブラリ」で **Google Drive API** を有効にする
3. 「Google Auth Platform」（OAuth 同意画面）でアプリ名とメールアドレスを登録し、対象は「外部」にする
4. 「データアクセス」でスコープ `https://www.googleapis.com/auth/drive.appdata` を追加する
5. 「対象」の「テストユーザー」に、使う Google アカウントを追加する
6. 「クライアント」で OAuth クライアント ID を作る
   - 種類：**ウェブ アプリケーション**
   - **承認済みのリダイレクト URI**：手順1の URL（末尾の `/` まで完全に一致させる）
   - PC で試すなら `http://localhost:5178/` も追加する

動作を確認したら、「対象」から「本番環境」に公開すると、テストユーザーの登録や期限の制約がなくなります。

### 3. クライアント ID を入れる

`app/config.js` の `''` の中に貼り付け、公開先にも反映します。クライアント シークレットは使いません。

```js
export const GOOGLE_CLIENT_ID = 'xxxx.apps.googleusercontent.com';
```

### 4. インストールする

- **Windows**：Edge または Chrome で URL を開き、アドレスバーのインストールボタンを押す。スタートメニューから独立したウィンドウで起動できます
- **Android**：Chrome のメニュー →「ホーム画面に追加」
- **iPhone / iPad**：Safari の共有 →「ホーム画面に追加」

## PC で試す

```powershell
powershell -ExecutionPolicy Bypass -File serve.ps1
```

<http://localhost:5178/> を開きます。<http://localhost:5178/__test/> ではデータ処理のテストが動きます。

### Google の設定なしで試す（ダミー）

```powershell
powershell -ExecutionPolicy Bypass -File serve.ps1 -Dummy
```

<http://localhost:5179/> を開くと、ログインと保存先が PC 内のダミーに置き換わります。Google とは通信しません。
ダミーのクラウドのデータは、サーバーを止めると消えます。`app` フォルダーのファイルは変更しないので、クライアント ID を設定した後もそのまま使えます。

## 注意

- Google アカウントの「サードパーティ製アプリ」や、ドライブの「アプリの管理」からこのアプリのデータを削除すると、保存内容も消えます。
- 別のクライアント ID（別の Google Cloud プロジェクト）に変えると、以前のデータは見えなくなります。
- アプリのファイルを増減した時は、`app/sw.js` の `FILES` と `CACHE` の番号も更新してください。
