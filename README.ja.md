<div align="center">

<img src="manager/Weims.Manager/Assets/weims.svg" width="96" alt="Weims アイコン">

# weims-vgpu

**グラフィックスアクセラレーション付きの macOS Tahoe を Windows のウインドウで。準備はワンクリック。**

[![Release](https://img.shields.io/github/v/release/H0yeR404/weims-vgpu?style=flat-square&label=release&color=2ea44f)](https://github.com/H0yeR404/weims-vgpu/releases/latest)
[![Preview](https://img.shields.io/github/v/release/H0yeR404/weims-vgpu?include_prereleases&style=flat-square&label=preview&color=f59e0b)](https://github.com/H0yeR404/weims-vgpu/releases)
[![Downloads](https://img.shields.io/github/downloads/H0yeR404/weims-vgpu/total?style=flat-square&color=0969da)](https://github.com/H0yeR404/weims-vgpu/releases)
[![Stars](https://img.shields.io/github/stars/H0yeR404/weims-vgpu?style=flat-square&color=eac54f)](https://github.com/H0yeR404/weims-vgpu/stargazers)
[![License](https://img.shields.io/badge/license-GPL--2.0--or--later-blue?style=flat-square)](LICENSE)

![Host](https://img.shields.io/badge/host-Windows%2010%20%2F%2011%20x64-0078D4?style=flat-square)
![Guest](https://img.shields.io/badge/guest-macOS%2026%20Tahoe-000000?style=flat-square&logo=apple&logoColor=white)
![Hypervisor](https://img.shields.io/badge/hypervisor-QEMU%20%2B%20WHPX-FF6600?style=flat-square&logo=qemu&logoColor=white)
![Graphics](https://img.shields.io/badge/graphics-Metal%20%E2%86%92%20Vulkan%201.3-AC162C?style=flat-square&logo=vulkan&logoColor=white)
![Manager](https://img.shields.io/badge/manager-.NET%2010-512BD4?style=flat-square&logo=dotnet&logoColor=white)

[English](README.md) · [简体中文](README.zh-CN.md) · [日本語](README.ja.md)

[ダウンロード](https://github.com/H0yeR404/weims-vgpu/releases/latest) · [クイックスタート](#クイックスタート--windows--131) · [Guest Tools](#guest-toolsクリップボードファイル共有フォルダ) · [ソースからビルド](#ソースからビルド) · [検証環境](#検証環境)

</div>

> 最新正式版：**1.4.0** — USB デバイスを VM に渡せます。iPhone や iPad は Finder と Xcode で使え、USB メモリーやディスク（USB 3 のケースも含む）はディスクとして渡せます。ライトとダークに専用のアイコンがつき、以前のバージョンのマネージャーをもう一度インストールすることもできます。[ダウンロード](https://github.com/H0yeR404/weims-vgpu/releases/tag/v1.4.0)

![macOS Tahoe on Windows](docs/images/macos-tahoe.png)

<p align="center">
<img src="docs/images/manager-light.webp" width="49%" alt="ライト外観の Weims Manager">
<img src="docs/images/manager-dark.webp" width="49%" alt="ダーク外観の Weims Manager">
</p>

<p align="center">
<img src="docs/images/manager-snow.webp" width="49%" alt="Snow 外観の Weims Manager">
<img src="docs/images/manager-shadow.webp" width="49%" alt="Shadow 外観の Weims Manager">
</p>

## 主な機能

| | |
| --- | --- |
| **グラフィックスアクセラレーション** | macOS は Metal で描画し、お使いの GPU 上で Vulkan に変換されます。検証機でのウインドウドラッグ測定は 56 fps。 |
| **ワンクリックセットアップ** | Manager が実行環境と Apple のリカバリをダウンロードし、ブートイメージとディスクを作成します。WSL も EFI の編集も不要です。 |
| **扱いやすいウインドウ** | macOS の解像度はウインドウに追従し、ポインターは自由に出入りでき、VM の実行中にフルスクリーンを切り替えられます。 |
| **Guest Tools** | クリップボードの共有、ファイルのコピーとペースト、この PC のフォルダの macOS へのマウント。 |
| **iPhone、iPad と USB** | この PC に挿した iPhone や iPad を VM に渡せます。Finder で同期とバックアップ、Xcode でアプリのインストールとデバッグができます。USB メモリーやディスク（USB 3 のケースも含む）はディスクとして渡せます。 |
| **Mac のモデル** | VM は iMac（27 インチ、2020）または MacBook Pro（16 インチ、2019）になります。 |
| **コマンドライン** | Manager でできることは `Weims.Cli.exe` からもできます。 |
| **リアルタイム監視** | 実行中の VM の CPU、GPU、メモリ、フレームレートを 1 秒ごとに表示します。 |
| **5 種類の外観** | VS Code の配色のライトとダーク、イラストの上の Snow と Shadow、または自分の画像。英語、簡体字中国語、日本語で使えます。 |

## クイックスタート — Windows · 1.4.0

> 管理アプリは開発中です。自動準備から Tahoe 復旧画面までを本機で確認しましたが、新規インストールからデスクトップまでの全工程は未検証です。

必要環境：Windows 10 2004+/11 x64、BIOS/UEFI の仮想化、**Windows ハイパーバイザー プラットフォーム（WHPX）**、Vulkan 1.3 対応の GPU とドライバー。「Windows の機能の有効化または無効化」で WHPX を有効にして再起動してください。アプリは BIOS や Windows 機能を自動変更しません。配布版には **WSL2、MSYS2、Rust、.NET SDK は不要**です。GitHub、Apple、上流のダウンロードサーバーへの接続が必要です。

> **Windows 10**：1.2.2 までは、Windows 10 で VM が起動せず、ログに `WHPX: Failed to create a virtual processor, hr=80070057` と出ることがありました。ランタイム 1.2.3 以降には上流によるその修正が入っています。Windows 10 のホストが手元になく、こちらでは確認できていません。まだ起動しない場合は、VM のログを添えて issue でお知らせください。

### インストールと VM 作成

1. [正式リリース](https://github.com/H0yeR404/weims-vgpu/releases/tag/v1.4.0)から `Weims-Manager-1.4.0-Setup-x64.exe` またはポータブル ZIP を取得します。インストーラーとアプリには Weims アイコンが含まれます。正式版の Weims Manager フォルダーにインストールします。既定は英語とライトの外観です。外観は右上、言語はサイドバーの下部で、すぐに切り替えられます。
2. **Weims Manager → Create VM** で新しい保存先、名前、容量（既定 **200 GiB**）を選びます。Apple からの Tahoe 復旧イメージ自動取得を有効のままにするか、互換性のある `BaseSystem.dmg` / `.img` を選択します。完全な ISO と ARM macOS には対応しません。
3. **Create** を押すと PowerShell、QEMU/Reims、検証付き Apple 復旧イメージの取得、固有のマシン識別情報を持つ OpenCore、OVMF、対応グラフィックスドライバーと ROM の準備、イメージ変換、空ディスク作成を行います。WSL 操作、EFI 編集、ファームウェアのコピー、SMC キー入力は不要です。既存の保存先は上書きしません。スパースディスクの容量は実空き容量の予約ではありません。
4. 起動し、OpenCore で復旧項目を選びます（非表示の場合は **Space**）。**ディスクユーティリティ → すべてのデバイスを表示**で容量を確認し、**新規の空システムディスクだけ**を **GUID パーティションマップ / APFS** で消去します。復旧ディスクや OpenCore ディスクを消去しないでください。
5. ディスクユーティリティを閉じ、**macOS Tahoe を再インストール**で新しいボリュームを選びます。ダウンロードと再起動を待ち、進行に応じてインストーラー／システムを選択します。デスクトップに到達したら正常終了し（VM ウィンドウは自動的に閉じます）、復旧イメージの接続を解除し、保存後に再起動します。

macOS の解像度は VM のウィンドウに追従します。ウィンドウの端をドラッグすると、画面が新しい大きさを埋めます。ウィンドウは **Display & Input** で設定した起動解像度（**800–4096 × 600–2160**）で開きます。新規 VM は自由なポインター移動が既定で、ポインターはウィンドウを自由に出入りし、Windows のショートカットもそのまま使えます。ただし、ポインターが VM の画面内にある間、Windows キーは Command キーとして macOS に渡されます。オフにすると、ウィンドウ内のクリックでキーボードとポインターがキャプチャされ、**Ctrl+Alt+Win** で解放します。相対的なマウス移動が必要なゲームはこのモードを使います。VM の実行中は、VM のウィンドウで **Ctrl+Alt+Enter** を押すか、Manager の **Full screen / window** を押すと、ウィンドウ表示と全画面を切り替えられます。全画面では、ポインターを画面上端の中央に置くと小さなバーが現れ、最小化とウィンドウ表示への復帰ができます。macOS から音が出ます。クリップボード、ファイルのコピー＆ペースト、共有フォルダーには Guest Tools（後述）が必要です。

macOS は VM を iMac（27 インチ、2020）として、またこのバージョンのランタイムでは MacBook Pro（16 インチ、2019）として扱います。**Create VM** で選び、後から VM を停止した状態で **Hardware & Network → Mac model** で変更できます。機種を変えるとシリアル番号も変わるため、iCloud、iMessage、App Store には新しいデバイスとして見えます。変更の前に macOS で Apple Account からサインアウトし、変更後にサインインし直してください。ディスク、システム UUID、ネットワークアドレスは変わらず、元の機種に戻すと以前のシリアル番号に戻ります。グラフィックスとハードウェアビデオデコードはどちらの機種でも同じように動作します。

VM の実行中は、**Overview → Live performance** に、この PC のリソースの使用状況が毎秒表示されます。CPU は VM のプロセッサ数に対する割合、GPU はタスク マネージャーで QEMU に表示される値、メモリは QEMU が使用している量、フレームレートは VM のウィンドウが 1 秒間に表示するフレーム数です。フレームレートにはこのバージョンのランタイムが必要で、画面が変わらない間は低くなります。

### macOS のトラックパッドジェスチャ（テスト版）

新しい VM と、設定を保存していない既存の VM では、ジェスチャが既定でオンになります。手動でオフにした VM の設定は変わりません。Windows 高精度タッチパッド、ジェスチャの転送に対応する Windows 11、`trackpad-gestures` 対応ランタイムが必要です。旧ランタイムでは従来どおりマウス入力を使います。

設定を変更するには、VM を終了し、**表示と入力** で **VM ウインドウがアクティブな間は macOS のトラックパッドジェスチャを使う** を切り替え、**表示設定を保存** をクリックします。

VM を起動して画面をクリックし、macOS の **システム設定 → トラックパッド** でジェスチャを選びます。Safari でのピンチ操作や、上にスワイプして Mission Control を開く操作を試せます。タッチパッドの性能に応じて、2〜5 本の指を認識します。1 本指での移動やクリックは従来どおりです。別のウインドウに切り替えると Windows の操作に戻ります。Guest Tools は不要です。強めのクリックや触覚フィードバックの再現には対応していません。

ゲームがポインタをロックしたときや、VM の画面の外までドラッグしたときは、ジェスチャの転送を一時停止します。ロックが解除されると自動的に再開します。

### コマンドライン（インストーラー・ポータブル版に同梱）

アプリのディレクトリで Windows PowerShell を開きます。`create` は同じ構成を自動準備します。`--recovery` を省略すると Apple から取得します。

```powershell
.\Weims.Cli.exe create --destination D:\VMs\macOS-Tahoe --disk-gib 200
.\Weims.Cli.exe start --config D:\VMs\macOS-Tahoe\state\config.json
.\Weims.Cli.exe status --config D:\VMs\macOS-Tahoe\state\config.json
.\Weims.Cli.exe shutdown --config D:\VMs\macOS-Tahoe\state\config.json
.\Weims.Cli.exe shutdown-now --config D:\VMs\macOS-Tahoe\state\config.json
.\Weims.Cli.exe model --config D:\VMs\macOS-Tahoe\state\config.json --model MacBookPro16,1
```

`shutdown` は macOS の Apple メニューと同じようにシステム終了を求めるため、未保存の書類があれば先に確認されます。`shutdown-now`、または Manager の **Shut down now** は確認なしですぐに終了し、未保存の内容は失われます。macOS が `shutdown` に応答しないとき（設定アシスタントの途中など）に使ってください。ランタイムを更新した後は、VM の 2 回目の起動から使えます。

既存の VM は実際の `state/config.json` を `start` に渡します。ディスクを作り直さないでください。以前のバージョンで作成した VM は、最初の起動時にブートイメージを作り直し、現在のランタイムのグラフィックスドライバーを入れます。Mac の識別情報は変わらず、元のイメージは `OpenCore.img.previous` として残ります。実行環境がない場合は先に `setup` を実行します。GUI と CLI は同じ設定を使用します。更新時に保持したカスタムフォルダーを優先し、それがなければ既存の `%LOCALAPPDATA%\Weims\Manager-Preview` を再利用します。新規インストールは `%LOCALAPPDATA%\Weims\Manager` を使用します。`--data-dir` で別の設定フォルダーを指定できます。同じディスクを二重起動しないでください。`shutdown` は macOS にすべてのアプリを終了してシステムを終了するよう要求します。未保存の書類がある場合は macOS が先に確認し、ゲストの電源が切れると QEMU は終了します。`stop` は 1.1.0 以前で起動し、終了後も QEMU が残った VM にのみ必要です。

[1.4.0 リリースノート](https://github.com/H0yeR404/weims-vgpu/blob/v1.4.0/docs/release-1.4.0.ja.md)。このバージョンには、1.3.0、1.3.1 と同じく上流 Reims vGPU の現行版から作ったランタイム 1.3.0 が付属します。それより前のバージョンから更新した後は VM を終了し、Manager の上部に表示される **Update runtime now** をクリックしてください。**Shut down now** と、**Live performance** のフレームレートには新しいランタイムが必要です。1.2.0 より古いランタイムは更新が必須で、更新するまで VM は起動できません。

## 外観、言語、ソフトウェア更新

Manager の右上で外観を選びます。既定の **Light** と **Dark** は画像のないパネルで、VS Code の既定のライトとダークのテーマの配色です。**Snow** と **Shadow** は、雪景色と暗いイラストの上にすりガラスのパネルを重ねます。**Custom picture** では自分の画像（JPEG、PNG、BMP、GIF、TIFF、WebP、64 MB まで）を選び、その明るさに合わせて Snow か Shadow のすりガラスを重ねます。画像を変えるには、外観の選択欄の横にあるボタンを使います。Manager は画像のコピーを保存するので、元の画像を移動したり削除したりしてもかまいません。1.3.1 に更新すると、外観は一度 Light に戻ります。もう一度選んでください。現在のウィンドウと開いているセットアップ画面がすぐに切り替わります。選択は保存され、再起動や未保存設定の破棄は不要です。アプリのアイコンも外観に合わせて変わります。ライトとダークには VS Code の配色の専用アイコンがあり、Snow と明るいカスタム画像ではライト、Shadow と暗いカスタム画像ではダークのアイコンです。ウィンドウ、タスクバー、Weims のスタートメニュー、デスクトップ、タスクバーにピン留めしたショートカットのいずれも同じです。Windows のハイコントラスト設定が優先され、その場合は画像なしでシステムの配色になります。既定の言語は英語です。英語、簡体字中国語、日本語をサイドバーの下部ですぐに切り替えられ、Manager が表示するメッセージも切り替わります。日本語を選ぶと、この README で英語のまま記した画面の項目名も日本語で表示されます。

**Software updates → Check for updates** でリリースノートを確認し、**Update now** を選択します。公式インストーラーを取得して SHA256 を検証します。インストール前にすべての QEMU VM とほかの Manager を閉じてください。アプリの更新時のみ Manager を再起動します。1.1.0 以降は既存の更新機能から 1.4.0 に更新でき、プレビュー版にも表示されます。1.4.0-pre.1 から更新した後は、Windows の設定で Weims Manager Preview をアンインストールしてください。1.0.1 は一度だけ手動インストールが必要です。

**Update channel** で、更新の確認時に表示されるリリースを選びます。**Stable releases** は正式版のみ、**Preview and stable releases** は両方を表示します。選択していない場合、正式版の Manager は正式版チャンネル、プレビュー版の Manager はプレビュー版チャンネルになります。プレビュー版は Weims Manager Preview という名前で正式版と並んでインストールされ、同じ設定を使います。プレビュー版チャンネルから正式版チャンネルに戻してもダウングレードはされません。インストール済みのプレビュー版は、それより新しい正式版が出るまでそのままです。

Manager は選択したチャンネルで自動的にも確認します。起動時に 1 回、起動している間は 1 日に 1 回です。新しいバージョンが見つかると、サイドバーの **Software updates** の右上に赤い点が付き、そのページを開くと消えます（バージョンごとに 1 回）。更新するまで同じページにも表示されます。ネットワークがないなどで確認に失敗した場合は何も表示しません。自動確認を止めるには、同じページで **Check for updates automatically** のチェックを外します。

更新後も選択した設定ディレクトリを GUI と CLI で使用します。ポータブル版の更新はユーザー用アプリフォルダーへのインストールになります。ランタイムと VM ディスクは置き換えません。旧 Preview アプリは自動削除されないため、更新後は正式版 Weims Manager のショートカットを使用してください。

## ワンクリック実行環境セットアップ

初回起動時は実行環境のページを表示します。**One-click setup** で取得、検証、パスの保存を行い、有効な既存環境は再利用します。Manager が導入した実行環境がこのバージョンに付属するものより古い場合は Manager の上部に通知が表示され、**Update runtime now** で新しいものに切り替わります。1.2.1、1.2.3、1.3.0 で追加された機能にはランタイム 1.3.0 が必要で、1.2.0 より古いランタイムでは VM を起動できません。自分で指定した実行環境は置き換えません。手動パスは **Advanced** にあります。インポートした VM の起動時も不足コンポーネントを準備します。BIOS の仮想化、Windows 機能、GPU ドライバーは手動対応が必要な場合があります。

## Guest Tools：クリップボード、ファイル、共有フォルダ

VM のウィンドウが前面にある間、Guest Tools が Windows と macOS の間でクリップボードを共有します。テキストとファイルが対象です。また、この PC のフォルダを macOS にマウントします。

1. VM を起動して macOS にログインします。
2. Manager で **Enable Guest Tools integration for this VM** をオンにし、**Install Guest Tools…** をクリックします。macOS にインストールディスクが現れます。
3. macOS でディスクを開き、**Install Weims Guest Tools** をダブルクリックします。現在のユーザーにインストールされ、この VM とペアリングし、ディスクを取り出します。入力は不要です。

片方でコピーし、もう片方で貼り付けます。テキストは 4 MiB までで、パスワードマネージャーが機密と示した内容は相手側のクリップボード履歴に残りません。新しい Manager を入れると macOS 側の Guest Tools は自動で更新されます。削除するには、インストールディスクの **Uninstall Weims Guest Tools.command** を実行します。CLI にも同じ機能があります：`tools-enable`、`tools-install`、`tools-status`。

### macOS の時間帯を設定する

macOS のメニューバーで **Weims Guest Tools → 時間帯…** を開きます（Guest Tools 0.4.0 以降）。初期設定では macOS の現在の時間帯を保持します。変更するには、時間帯を選んで **適用** をクリックし、macOS の管理者アカウントで認証します。

**Windows の時間帯を使う** を選ぶと、接続中の対応 Manager からホストの時間帯を一度だけ取得します。**時間帯を手動で選択** はオフラインでも使えます。都市名、時間帯の名前（例 `Asia/Tokyo`）、UTC オフセットで検索できます。ログインや再接続の際に Guest Tools が再び時間帯を変更することはありません。macOS が元の時間帯に戻す場合は、**システム設定 → 一般 → 日付と時刻** で時間帯の自動設定をオフにしてください。日付と時刻の自動設定はオンのままで構いません。

### ファイルのコピーと貼り付け

エクスプローラーでファイルやフォルダをコピーし、VM のウィンドウをクリックして Finder で貼り付けます。または Finder でコピーし、Windows に切り替えてエクスプローラーで貼り付けます。Guest Tools の **Copy and paste files between Windows and macOS** がそのスイッチです。オフにしない限りオンで、クリップボードの共有がオンの間だけ働きます。

- **Windows から macOS へ。** コピーの時点では何も送りません。貼り付けるときに macOS がこの PC からファイルを読むので、サイズの上限はなく、Finder がいつもの進行状況を表示します。macOS が読めるのは、コピーしたものと、コピーしたフォルダの中身だけです。隣にある他のファイルは読めません。直近 3 回分のコピーは読めるままです。ネットワーク上の場所にあるファイルは対象外で、1 回のコピーで 8 個を超える別々のフォルダにまたがる分も対象外です。Manager が対象外になった項目の数を表示します。
- **macOS から Windows へ。** エクスプローラーはこの PC にあるファイルしか貼り付けられないため、VM のウィンドウを離れたときにファイルを取得します。1 回のコピーにつき 256 MiB までです。Manager は Guest Tools の状態の下に取得の進み具合を表示します。終わってから貼り付けてください。256 MiB を超える場合は共有フォルダを使います。シンボリックリンクは取得しません。Windows の名前に使えない文字は下線に置き換わります。取得したファイルは、次の分が届くか VM が止まるまで、VM の `state\transfers` フォルダに残ります。

エクスプローラーで切り取ったファイルはコピーとして扱います。VM のウィンドウへの、またはウィンドウからのファイルのドラッグには対応していません。

### 共有フォルダ

**Guest Tools → Shared folders** で **Share a folder…** をクリックし、この PC のフォルダを選びます。VM の実行中、Guest Tools がそれを macOS の `/Volumes` にマウントし、ホームフォルダの **Weims Shared Folders** にリンクを置きます。メニューバーの Guest Tools メニューからも開けます。共有してから約 1 秒でフォルダが現れます。共有フォルダは Finder のサイドバーには表示されません。サイドバーに出るのはサーバーのアドレスだけで、そこを開いてもこれらのフォルダはないためです。**Read-only** にチェックを入れると、macOS からは変更できません。一覧は VM の実行中に変更できます。フォルダは一度切断され、すぐに戻ります。

共有フォルダは書類、インストーラ、ソースファイルの受け渡し用です。macOS のディスクではありません。シンボリックリンクは使えず、アプリや Xcode プロジェクトを置く場所には向きません。Finder で開いたフォルダには `.DS_Store` が残ります。共有フォルダの中にあってフォルダの外を指すリンクは、macOS からは開けません。macOS のアプリが共有フォルダを初めて開くとき、ネットワークボリューム上のファイルへのアクセスを許可するか macOS が尋ねます。

Windows 側は何も変更しません。Windows の共有は作成せず、管理者権限も不要で、ファイアウォールにも触れません。Manager 付属のコンポーネントがこの PC のループバックアドレスでフォルダを提供し、ユーザー名とパスワードは毎回作り直されます。

**Upload limit** は、macOS が共有フォルダへ 1 秒あたりに書き込める上限です。既定は 0（無制限）です。macOS が大きなファイルを書き込む間に VM の画面がカクつく場合に設定してください。コマンドライン：`tools-share --folder D:\Work [--name Work] [--access read]`、`tools-unshare --name Work`、`tools-upload-limit --mib 12`。

## USB デバイス

**USB** ページでは、この PC の USB デバイスを実行中の VM に渡せます。iPhone や iPad はそのまま渡します。macOS からは Mac に挿したときと同じように見え、Finder に表示されて同期やバックアップができ、Xcode で実機デバッグにも使えます。USB メモリーやディスクはディスクとして渡します。Windows は自分のドライバーのままディスクを手放し、macOS には同じ内容の USB ディスクが見えます。速度はディスクそのものの速度です。UAS を使う USB 3 のケースもこの方法で渡せます。

![VM に渡した iPhone（Finder）](docs/images/usb-iphone-finder.webp)

1. VM を起動し、**USB** ページを開きます。
2. USB メモリーやディスクは、**渡し方** で **ディスクとして**（既定）か **USB デバイスとして** を選べます。UAS を使う USB 3 ディスクはディスクとしてだけ渡せます。
3. デバイスの横の **VM に渡す** をクリックし、Windows の管理者の確認を承認します。
4. マネージャーに求められたら、デバイスを抜いて挿し直します。iPhone や iPad のモードは macOS が自分で切り替えます。
5. 使い終わったら、ディスクは先に macOS で取り出してから **Windows に戻す** をクリックします。VM を停止してもデバイスは戻ります。

VM がデバイスを使っている間、Windows はそのデバイスを使えません。戻すと Windows のドライバーが元に戻ります。USB メモリーやディスクを渡す前に、Windows でそれを使っているプログラムを閉じてください。まだ使われていればマネージャーが知らせます。Windows 自身や、その VM のファイルがあるディスクは渡せません。USB デバイスとして渡した USB メモリーは、macOS で取り出したあと、Windows で再び認識させるには一度抜いて挿し直してください。ハブ、キーボード、マウス、Bluetooth アダプターは渡せません。1 台の VM に同時に渡せるのは 4 台までです。コマンドライン：`usb-list`、`usb-attach --config … --device 名前 [--as disk|usb] [--read-only]`、`usb-detach`、`usb-repair`。詳しくは [1.4.0 リリースノート](docs/release-1.4.0.ja.md) を参照してください。

## ソースからビルド

ソースツリーのランタイムは、上流の [Reims vGPU](https://github.com/steelbrain/reims-vgpu) から直接ビルドします。上流が Windows ホストに対応したため、本プロジェクトが加えるのはウィンドウ用のパッチ 1 つ、QEMU 用のパッチ 1 つ（メディアキーのデバイスと、固定したリビジョン以降の上流の修正）と、ブートイメージ作成ツール reims-util に MacBook Pro を追加するパッチ 1 つです。1.2.0 以降が配布しているのは、こうしてビルドしたランタイムです。

1.1.1 と比べて VM で変わる点：

- macOS の解像度はウィンドウに追従します。ウィンドウの大きさを変えると、画面がそれを埋めます。固定解像度モードと互換モードはなくなりました。
- ゲストから音が出ます。
- キャプチャした入力は Ctrl+Alt+Win で解放します。
- 以前のバージョンで作成した VM は、最初の起動時に OpenCore イメージを作り直し、新しいランタイムのドライバーを入れます。Mac の識別情報は変わりません。元のイメージは `OpenCore.img.previous` として残ります。
- GPU は Vulkan 1.3 に対応している必要があります。

[Git for Windows](https://git-scm.com/downloads/win)、[PowerShell 7](https://github.com/PowerShell/PowerShell/releases)、[MSYS2](https://www.msys2.org/)（空白を含まないパス）、[.NET 10 SDK](https://dotnet.microsoft.com/download) をインストールし、PowerShell 7 で次を実行します。

```powershell
git clone https://github.com/H0yeR404/weims-vgpu.git
cd weims-vgpu
$env:WEIMS_MSYS2 = "C:\msys64"
pwsh -File scripts/fetch.ps1
pwsh -File scripts/build.ps1
pwsh -File manager/build.ps1 -SelfContained
./manager/artifacts/Weims-Manager/Weims.Manager.exe
```

`fetch.ps1` は固定した上流ソースを取得してパッチを適用します。`build.ps1` は MSYS2 の CLANG64 環境で上流自身のインストーラーを実行し（必要な MSYS2 パッケージと Rust ツールチェーンもそこで導入されます）、`build/weims-runtime` を組み立てます。チェックアウトから起動した Manager はこのフォルダーを使います。検証機での初回ビルドは約 10 分でした。詳細、テスト、リリース用パッケージ作成は[ソースからのビルド](docs/reproduce.md)にあります。

## 検証環境

> **互換性について：** 本プロジェクトは現在、以下の実機構成でのみテストし、正常動作を確認しています。他の機器も理論上は対応可能ですが、互換性と正常動作の確認には実機での検証が必要です。

| 項目 | 構成 |
| --- | --- |
| ノート PC | Lenovo Legion Y9000P IRX8H（82WQ） |
| ホスト OS | Windows 11 Pro for Workstations、x86_64 |
| Windows ビルド | 10.0.26300.9550 |
| CPU | Intel Core i9-13900HX |
| GPU | NVIDIA GeForce RTX 4090 Laptop GPU |
| ホストメモリ | 95.81 GiB |
| ホスト画面 | CU34G4 外部モニター、3440 × 1440、180 Hz |
| ホストシェル | PowerShell 7.6.9 |
| 仮想化 / グラフィックス | WHPX / Vulkan、ゲストメモリ共有経路 |
| 検証用ゲスト | macOS Tahoe、8 vCPU、32 GiB メモリ、200 GiB 仮想システムディスク |
| ゲスト解像度 | 1920 × 1080 |

これは検証済みの機器構成であり、最低要件や推奨構成ではありません。ホスト画面のリフレッシュレートはゲストの描画 FPS とは異なります。また、ホストの既存 PowerShell と、自動セットアップが必要に応じて取得する固定版 PowerShell 7.7.0 は別です。

1.2 のランタイムは、2026-11-24 から 25 日にこのマシンで macOS 26.7.2 ゲストを使って実行しました。起動、描画、自由なポインター移動、ウィンドウのサイズ変更、音声出力、シャットダウン、および Guest Tools のクリップボード、ファイルのコピー＆ペースト、共有フォルダーが動作しました。ウィンドウ移動テストは 1 回で 56 フレーム/秒でした。上流の新しいコードによる 1.3.0 のランタイムは 2026-12-07 にこのマシンで実行し、起動、描画、自由なポインター移動、クリックでのキャプチャ、システムキー、**Shut down now**、通常のシャットダウンが動作しました。ログイン画面でのフレームカウンターは 29 フレーム/秒でした。長期安定性やほかの GPU での動作を示すものではありません。テストした項目としていない項目は[検証記録](docs/validation.md)にあります。

## 上流プロジェクトとライセンス

本プロジェクトは上流の [Reims vGPU](https://github.com/steelbrain/reims-vgpu) をベースに、Windows 上でワンクリックで macOS 仮想マシンを体験・利用できるようにすることを目指しています。

利用している上流プロジェクト：

- **[Reims vGPU](https://github.com/steelbrain/reims-vgpu)**：仮想グラフィックスデバイス、macOS ゲストドライバー、ホスト側ウィンドウ。
- **[metal2vulkan](https://github.com/steelbrain/metal2vulkan)**：Apple の Metal API とシェーダーを Vulkan に変換します。
- **[QEMU Reims](https://github.com/steelbrain/qemu-reims-vgpu)**：このデバイスを組み込んだ QEMU ビルド。

これら三つのプロジェクトの作者である [steelbrain](https://github.com/steelbrain) に感謝します。本プロジェクトは上流の公式リリースではありません。

Reims と metal2vulkan は `GPL-2.0-or-later OR LGPL-3.0-or-later`、QEMU は元のファイルごとのライセンスを維持します。統合スクリプトと文書は GPL-2.0-or-later です。[LICENSE](LICENSE)、[帰属と来歴](NOTICE.md)、[ライセンス全文](licenses/) を参照してください。スクリーンショット内の Apple ソフトウェア、商標、第三者コンテンツの権利は、このリポジトリから許諾されるものではありません。
