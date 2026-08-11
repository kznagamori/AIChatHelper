# settings.toml 設定ガイド

`settings.toml` は AIChatHelper の動作と画面状態を保存する設定ファイルです。アプリケーションの実行フォルダーに配置され、起動時に読み込まれます。

通常は、メインウィンドウ右上の歯車ボタンから設定ウィンドウを開いて編集します。設定ウィンドウは「基本設定」と「詳細設定」に分かれており、同じ項目が両方にある場合は編集中の値が即時同期されます。

- `保存`: 入力内容を検証し、`settings.toml` へ保存します。
- `再読込`: 未保存の編集内容を破棄し、ファイルの内容を読み直します。
- `閉じる`: 設定ウィンドウを閉じます。未保存の編集内容は保存されず、保存済みのテーマ、ペイン表示、右ペイン選択、送信後実行、ウィンドウ設定がメイン画面へ再反映されます。

基本設定には、テーマ、ウィンドウ位置復元、未サインイン警告、チャットサイト、エディタ、テンプレートディレクトリ、タブ復元を表示します。詳細設定には、チャットサイト、入力欄、エディタ、テンプレート、送信後実行、サインイン警告、表示状態を表示します。

チャットサイト、入力欄セレクター、エディタ、テンプレート、送信後実行の詳細設定は、確実に反映するため保存後にアプリケーションを再起動してください。テーマとサインイン警告など一部の設定は、設定ウィンドウを閉じた時点で反映されます。

ファイルを直接編集する場合は、アプリケーションの自動保存による上書きを避けるため、アプリケーションを終了してから編集してください。アプリケーションが設定を保存する際は、直前のファイルを `settings.toml.bak` へバックアップします。

## 基本構成

`settings.toml` は主に次のセクションで構成されます。

- `[[ChatSites]]`
- `[Config]`
- `[Config.EditorSettings]`
- `[Config.TemplateSettings]`
- `[Config.TabRestoreSettings]`
- `[Config.SignInWarningSettings]`
- `[[Config.SignInWarningSettings.ServiceDetectors]]`
- `[Config.ExecuteAfterSendSettings]`
- `[[Config.ExecuteAfterSendSettings.ServiceExecutors]]`
- `[Config.UiState]`
- `[[Config.UiState.LeftPaneTabs]]`

## ChatSites

左ペインに追加できるチャットサービスを定義します。

```toml
[[ChatSites]]
Name = "ChatGPT"
Url = "https://chatgpt.com/"
```

項目:

- `Name`: 画面上に表示するサービス名。
- `Url`: WebView2 で開くチャットサービスの URL。

複数のサービスを追加する場合は、`[[ChatSites]]` ブロックを繰り返します。

```toml
[[ChatSites]]
Name = "Gemini"
Url = "https://gemini.google.com/app?hl=ja"

[[ChatSites]]
Name = "Claude"
Url = "https://claude.ai/new"
```

## Config

アプリ全体の基本設定です。

```toml
[Config]
InputSelectors = [
    '[contenteditable="true"][role="textbox"]',
    '[contenteditable="true"]',
    'textarea.w-full.resize-none',
    '#copilot-chat-textarea',
    'textarea',
]
```

### InputSelectors

`InputSelectors` は、チャットサービスの入力欄を探すための CSS セレクターです。

上から順に評価され、最初に見つかった要素へエディタ本文を反映します。チャットサービス側の画面構造が変わった場合は、このリストに新しいセレクターを追加します。

注意:

- セレクターの順番は優先順位です。
- 不正なセレクターは入力欄検出に失敗する原因になります。
- 入力欄が検出できない場合、エディタ本文は履歴保存・クリアされません。

## Config.EditorSettings

エディタと履歴・テンプレート選択時の挙動を設定します。

```toml
[Config.EditorSettings]
ConfirmTemplateOverwrite = false
ConfirmHistoryOverwrite = false
InsertTemplateTextOnClear = false
TemplateTextForEditor = """

"""
```

項目:

- `ConfirmTemplateOverwrite`: テンプレート適用時に現在のエディタ内容を破棄する確認を表示するか。
- `ConfirmHistoryOverwrite`: 履歴適用時に現在のエディタ内容を破棄する確認を表示するか。
- `InsertTemplateTextOnClear`: エディタクリア後に定型文を自動挿入するか。
- `TemplateTextForEditor`: `InsertTemplateTextOnClear = true` の場合に挿入する定型文。

複数行文字列は三重引用符で指定します。

```toml
TemplateTextForEditor = """
回答は、日本語で出力してください。

"""
```

## Config.TemplateSettings

テンプレートツリーで参照するフォルダーを設定します。

```toml
[Config.TemplateSettings]
TemplateDirectory = "template"
```

相対パスはアプリケーションの実行フォルダーを基準に解決されます。`TemplateDirectory` には次の形式を指定できます。

- 相対パス
- 絶対パス
- ドライブパス
- UNC パス

例:

```toml
TemplateDirectory = "template"
TemplateDirectory = "D:\\AIChatHelper\\template"
TemplateDirectory = "\\\\server\\share\\template"
```

ネットワークドライブや UNC パスを指定した場合、Windows の認証ダイアログが表示されることがあります。

## Config.TabRestoreSettings

左ペインのチャットタブを次回起動時に復元する方法を設定します。

```toml
[Config.TabRestoreSettings]
SaveAndRestoreTabUrls = false
AlwaysRestoreInitialTabs = false
```

項目:

- `SaveAndRestoreTabUrls`: 登録チャットサイト内で最後に表示していたページ URL を保存し、次回起動時に復元するか。
- `AlwaysRestoreInitialTabs`: 前回のタブ構成を使わず、`[[ChatSites]]` を登録順に各 1 タブずつ登録 URL で開くか。

両方が `true` の場合は `AlwaysRestoreInitialTabs` が優先されます。`[[ChatSites]]` の先頭タブが選択され、現在 URL は保存・復元されません。両方が `false` の場合は、前回のタブ構成を復元し、各タブを登録 URL から開く従来の動作になります。

現在 URL の保存・復元には次の制限があります。

- 登録 URL と同じ `http` / `https` スキームであること。
- 登録 URL と同じホスト、またはその DNS サブドメインであること。
- ユーザー情報を含まず、8,192 文字以内であること。
- 外部リンクや別ドメインの認証ページは保存しないこと。

例えば、登録 URL が `https://chat.openai.com/` のままでは、別ドメインである `https://chatgpt.com/` のページ URL は保存対象外です。現在の ChatGPT を使用する場合は、`[[ChatSites]]` の URL を `https://chatgpt.com/` にしてください。

URL のパスやクエリには会話 ID などが含まれる場合があります。`SaveAndRestoreTabUrls = true` にすると、対象 URL は `settings.toml` の `CurrentUrl` に平文で保存されます。また、機能を無効にした直後の最初の保存では、直前の内容を保持する `settings.toml.bak` に URL が残る場合があります。その後の設定保存でバックアップも上書きされます。

## Config.SignInWarningSettings

アクティブなチャットサービスで未サインインの根拠を検出した場合のセキュリティ警告を設定します。未サインインのまま質問すると、入力内容がサービス側の学習に利用されたり、意図しない範囲で取り扱われたり、漏えいしたりする可能性があるため、サインインするまで使用しないよう促します。この判定はサービスの URL と表示中の DOM 要素に基づくヒューリスティックであり、明確な根拠がない場合は新しい警告を表示しません。

```toml
[Config.SignInWarningSettings]
Enabled = false
DetectionDelayMs = 800
```

項目:

- `Enabled`: 未サインイン時のセキュリティ警告を有効にするか。既定値は `false`。
- `DetectionDelayMs`: ナビゲーション完了やタブ切り替えから DOM 判定まで待つ時間。`0` から `10000` ms。

警告対象は、タブ表示で選択中の項目、または縦分割／横分割で最後に操作した項目です。未サインインの対象へ切り替えて表示するたびに、1表示につき1回だけ専用ダイアログを表示します。ダイアログを閉じても、対象タブの警告アイコンと警告色の枠は残ります。明確なサインイン済み状態を確認した場合、機能を無効化した場合、検出設定を変更した場合、またはタブを閉じた場合に解除されます。

アプリが非アクティブ、最小化中、設定ウィンドウ表示中の場合は警告しません。設定ウィンドウで保存して閉じると、アプリを再起動せず新しい設定が反映されます。旧バージョンの `WarningCooldownSeconds` がファイルに残っていても読み込み時は無視され、設定ウィンドウから次に保存した際に削除されます。

## Config.SignInWarningSettings.ServiceDetectors

サービスごとのホスト、未サインイン URL、DOM セレクターを設定します。

```toml
[[Config.SignInWarningSettings.ServiceDetectors]]
ServiceName = "ChatGPT"
HostPatterns = ["chatgpt.com", "chat.openai.com"]
SignedOutPathPrefixes = ["/auth/login", "/auth/signup"]
SignedOutSelectors = [
    '[data-testid="login-button"]',
    'a[href^="/auth/login"]',
]
SignedInSelectors = [
    '[data-testid="profile-button"]',
    '[data-testid="account-menu-button"]',
]
```

項目:

- `ServiceName`: 警告文とログに使用するサービス名。
- `HostPatterns`: 対象ホスト。完全一致または DNS サブドメインに一致します。
- `SignedOutPathPrefixes`: 未サインインと判断する URL パス。`/login` は `/login` とその配下に一致し、`/login-example` には一致しません。
- `SignedOutSelectors`: 表示中なら未サインインの根拠とする CSS セレクター。
- `SignedInSelectors`: 表示中ならサインイン済みの根拠とする CSS セレクター。

URL パスの一致を最優先し、それ以外では表示中の DOM 要素を確認します。未サインイン要素とサインイン済み要素が両方見つかった場合、どちらも見つからない場合、読込中や判定エラーの場合は状態不明として警告しません。

判定は、対象タブを作成した `[[ChatSites]].Url` と同じスキームかつ同じドメイン内に制限されます。外部 OAuth ページでは DOM を確認しません。Cookie、アクセストークン、ページ本文、入力内容は読み取りません。

初期設定には ChatGPT、Gemini、Claude の検出ルールが含まれます。サービス側 UI の変更で判定できなくなった場合はセレクターを更新してください。サービス別設定は1件以上必要です。全サービスの警告を止める場合は、リストを空にせず `Enabled = false` にします。

### Geminiの未ログイン判定

Geminiは、画面上のサインインボタンとは別に、非表示のGoogle共通バー用ログインリンクをDOMへ保持する場合があります。非表示リンクは未サインインの根拠として扱わないため、未ログイン状態を表す `body.viewer-signed-out` を第一候補にします。

```toml
[[Config.SignInWarningSettings.ServiceDetectors]]
ServiceName = "Gemini"
HostPatterns = ["gemini.google.com"]
SignedOutPathPrefixes = []
SignedOutSelectors = [
    'body.viewer-signed-out',
    'a[href*="accounts.google.com/ServiceLogin"]',
    'a[href*="accounts.google.com/v3/signin"]',
]
SignedInSelectors = [
    'a[aria-label*="Google Account"]',
    'a[aria-label*="Google アカウント"]',
    'button[aria-label*="Google Account"]',
    'button[aria-label*="Google アカウント"]',
]
```

以前の製品が出力したGeminiの既定設定と完全に一致する場合は、読込時に `body.viewer-signed-out` が自動追加されます。独自編集した設定は自動変更されません。カスタム設定でGemini未ログイン時に警告されない場合は、設定ウィンドウの「詳細設定」→「サインイン警告」で、Geminiの `SignedOutSelectors` 先頭へこのセレクターを追加してください。

サインイン済み画面に非表示ログインリンクが残る可能性があるため、可視性判定を無効にしたり、非表示要素を一致扱いにしたりしないでください。

## Config.ExecuteAfterSendSettings

右ペインの「送信後実行」機能を設定します。

```toml
[Config.ExecuteAfterSendSettings]
ExecutionTimeoutMs = 3000
PostInputDelayMs = 100
RetryIntervalMs = 100
EnableDomAnalysisLog = true
UnsupportedServiceBehavior = "InputOnly"
```

項目:

- `ExecutionTimeoutMs`: 実行ボタンを探す最大待ち時間。
- `PostInputDelayMs`: 入力欄へ本文を反映してから実行ボタン探索を始めるまでの待ち時間。
- `RetryIntervalMs`: 実行ボタン探索のリトライ間隔。
- `EnableDomAnalysisLog`: 実行前の DOM 候補情報を Debug ログへ出力するか。プロンプト本文は出力しません。
- `UnsupportedServiceBehavior`: 未対応サービスでチェックがオンの場合の挙動。

「送信後実行」の有効状態は、このセクションではなく `Config.UiState.ExecuteAfterSend` に保存されます。`ExecuteAfterSend` キーがない場合はオフとして起動します。

`UnsupportedServiceBehavior` の値:

- `InputOnly`: 入力欄への反映だけ行う。
- `ShowWarning`: 入力欄への反映だけ行い、警告を表示する。

## Config.ExecuteAfterSendSettings.ServiceExecutors

サービスごとの送信・実行ボタン候補を設定します。

```toml
[[Config.ExecuteAfterSendSettings.ServiceExecutors]]
ServiceName = "ChatGPT"
UrlPatterns = ["chat.openai.com", "chatgpt.com"]
SubmitButtonSelectors = [
    'button[data-testid="send-button"]',
    'button[data-testid="composer-submit-button"]',
    'button[aria-label*="Send"]',
    'button[aria-label*="送信"]',
]
KeyboardFallback = "None"
```

項目:

- `ServiceName`: サービス名。ログや識別に使います。
- `UrlPatterns`: 対象サービス判定に使う URL 文字列。
- `SubmitButtonSelectors`: 実行ボタン候補の CSS セレクター。
- `KeyboardFallback`: ボタンが見つからない場合のキーボードフォールバック。

`KeyboardFallback` の値:

- `None`: フォールバックしない。
- `Enter`: 入力欄に Enter 相当のキーイベントを送る。
- `CtrlEnter`: 入力欄に Ctrl+Enter 相当のキーイベントを送る。

注意:

- `SubmitButtonSelectors` はサービス側 UI の変更で壊れることがあります。
- 無効な CSS セレクターはスキップされます。
- `:has()` は Chromium の対応状況に依存します。
- 実行成功は、クリックまたはフォールバック操作を試みたことを示します。AI 応答の開始や完了は判定しません。

## Config.UiState

アプリが現在状態を保存するためのセクションです。通常は手動編集不要です。

```toml
[Config.UiState]
ActiveLeftTabIndex = 0
PaneDisplayMode = "TwoPane"
RightPaneSelectedTab = "History"
WindowWidth = 1600
WindowHeight = 800
WindowLeft = 100
WindowTop = 100
RestoreWindowPosition = false
IsDarkTheme = true
ExecuteAfterSend = false
```

項目:

- `ActiveLeftTabIndex`: 左ペインで最後にアクティブだったタブ位置。
- `PaneDisplayMode`: アプリ全体のペイン表示。`TwoPane`、`LeftPane`、`RightPane` のいずれか。
- `RightPaneSelectedTab`: 右ペインの選択タブ。`History` または `Template`。
- `WindowWidth`: アプリケーションウィンドウの幅。
- `WindowHeight`: アプリケーションウィンドウの高さ。
- `WindowLeft`: アプリケーションウィンドウの左位置。`RestoreWindowPosition = true` の場合だけ復元に使います。
- `WindowTop`: アプリケーションウィンドウの上位置。`RestoreWindowPosition = true` の場合だけ復元に使います。
- `RestoreWindowPosition`: 起動時に `WindowLeft` / `WindowTop` を復元するか。
- `IsDarkTheme`: テーマモード。`true` はダーク固定、`false` はライト固定、キー省略は Windows の設定に合わせるモード。
- `ExecuteAfterSend`: 「送信後実行」の現在チェック状態。キーがない場合はオフ。

Windows の設定に合わせるモードでは、アプリ起動中に Windows のアプリテーマを変更した場合も表示へ反映されます。Windows 追従を使用する場合は `IsDarkTheme` の行自体を削除してください。

ウィンドウの幅と高さは、アプリの最小サイズ `1440 x 720` を下回らない値へ補正して復元されます。`RestoreWindowPosition = true` でも、保存座標のウィンドウが現在の仮想スクリーン領域と交差しない場合は位置を復元せず、通常の起動位置を使用します。

`PaneDisplayMode` はアプリ全体の「両方表示／左ペインのみ／右ペインのみ」を保存する設定です。左ペイン内の「タブ表示／縦分割／横分割」は保存対象ではなく、アプリ起動時はタブ表示になります。

### Config.UiState.LeftPaneTabs

左ペインに表示しているタブを保存するための配列です。通常はアプリが自動更新します。

```toml
[[Config.UiState.LeftPaneTabs]]
SiteName = "ChatGPT"
Url = "https://chatgpt.com/"
DisplayName = "ChatGPT"
CurrentUrl = "https://chatgpt.com/c/example"
```

項目:

- `SiteName`: 元になったチャットサイト名。
- `Url`: 元になったチャットサイト URL。
- `DisplayName`: タブ見出し。
- `CurrentUrl`: 最後に表示していた検証済み URL。URL 保存・復元が有効な場合だけ出力されます。

復元時は、現在の `[[ChatSites]]` に一致するタブだけが作成されます。保存済み登録 URL が現在の `ChatSites` に存在しない場合、そのタブはスキップされます。`CurrentUrl` が不正または許可ドメイン外の場合は、元の `Url` から開きます。

## 例

```toml
[[ChatSites]]
Name = "ChatGPT"
Url = "https://chatgpt.com/"

[[ChatSites]]
Name = "Gemini"
Url = "https://gemini.google.com/app?hl=ja"

[[ChatSites]]
Name = "Claude"
Url = "https://claude.ai/new"

[Config]
InputSelectors = [
    '[contenteditable="true"][role="textbox"]',
    '[contenteditable="true"]',
    'textarea',
]

[Config.EditorSettings]
ConfirmTemplateOverwrite = false
ConfirmHistoryOverwrite = false
InsertTemplateTextOnClear = false
TemplateTextForEditor = """

"""

[Config.TemplateSettings]
TemplateDirectory = "template"

[Config.TabRestoreSettings]
SaveAndRestoreTabUrls = false
AlwaysRestoreInitialTabs = false

[Config.SignInWarningSettings]
Enabled = false
DetectionDelayMs = 800

[[Config.SignInWarningSettings.ServiceDetectors]]
ServiceName = "ChatGPT"
HostPatterns = ["chatgpt.com", "chat.openai.com"]
SignedOutPathPrefixes = ["/auth/login", "/auth/signup"]
SignedOutSelectors = ['[data-testid="login-button"]', 'a[href^="/auth/login"]']
SignedInSelectors = ['[data-testid="profile-button"]', '[data-testid="account-menu-button"]']

[Config.ExecuteAfterSendSettings]
ExecutionTimeoutMs = 3000
PostInputDelayMs = 100
RetryIntervalMs = 100
EnableDomAnalysisLog = true
UnsupportedServiceBehavior = "InputOnly"

[[Config.ExecuteAfterSendSettings.ServiceExecutors]]
ServiceName = "ChatGPT"
UrlPatterns = ["chat.openai.com", "chatgpt.com"]
SubmitButtonSelectors = [
    'button[data-testid="send-button"]',
    'button[data-testid="composer-submit-button"]',
    'button[aria-label*="Send"]',
    'button[aria-label*="送信"]',
]
KeyboardFallback = "None"
```

## トラブルシュート

### 起動時に設定読み込みでエラーになる

TOML の構文が壊れている可能性があります。文字列の閉じ忘れ、配列末尾、引用符の種類を確認してください。

### チャット入力欄へ反映されない

`InputSelectors` が対象サービスの入力欄に一致していない可能性があります。ブラウザーの開発者ツールなどで入力欄の CSS セレクターを確認し、優先順位が高い位置へ追加してください。

### 送信後実行でボタンが押されない

対象サービスの実行ボタン DOM が変わった可能性があります。`EnableDomAnalysisLog = true` にして Debug ログを確認し、`SubmitButtonSelectors` を調整してください。

### 未サインインなのに警告されない

`Config.SignInWarningSettings.Enabled = true` になっていることと、表示中のサービスが `HostPatterns` に一致していることを確認してください。登録した `[[ChatSites]].Url` と別ドメインへ移動している場合は判定しません。サービス側 UI が変わった場合は、`SignedOutPathPrefixes` または `SignedOutSelectors` の更新が必要です。

誤警告を避けるため、読込中、通信エラー、サインイン状態の根拠が見つからない場合は新しい警告ダイアログを表示しません。ただし、そのタブで直前に未サインインを確認済みの場合は、安全のためタブヘッダーと枠の警告表示を維持します。別のタブから戻るなど、対象タブを新たに表示した際は再度ダイアログを表示します。

### テンプレートが表示されない

`TemplateDirectory` のパスが存在するか確認してください。ネットワークパスの場合は Windows 側で接続・認証できる必要があります。

### 前回開いていたチャットページが復元されない

`SaveAndRestoreTabUrls = true` になっていることと、`AlwaysRestoreInitialTabs = false` になっていることを確認してください。現在ページが登録 URL と別のドメイン、別のスキーム、または 8,192 文字を超える URL の場合は保存されず、登録 URL から開きます。
