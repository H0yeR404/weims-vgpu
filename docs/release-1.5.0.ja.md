# Weims Manager 1.5.0

[English](release-1.5.0.md) · [简体中文](release-1.5.0.zh-CN.md) · [日本語](release-1.5.0.ja.md)

[ダウンロード](https://github.com/H0yeR404/weims-vgpu/releases/download/v1.5.0/Weims-Manager-1.5.0-Setup-x64.exe) · [ZIP](https://github.com/H0yeR404/weims-vgpu/releases/download/v1.5.0/Weims-Manager-1.5.0-win-x64.zip) · [SHA-256](https://github.com/H0yeR404/weims-vgpu/releases/download/v1.5.0/SHA256SUMS-1.5.0.txt)

## macOS のトラックパッドジェスチャを試す

すべての VM を終了して Manager を閉じてから、`Weims-Manager-1.5.0-Setup-x64.exe` を実行します。Manager はジェスチャ対応のランタイム 1.5.0 を GitHub からダウンロードして検証します。初めて使う場合は**ワンクリックセットアップ**を選びます。以前のランタイムを Manager でインストールした場合は**今すぐランタイムをアップデート**を選びます。手動で指定したパスはそのまま残ります。

ジェスチャの転送に対応する Windows 11 と Windows 高精度タッチパッドが必要です。VM を起動してウインドウをクリックし、macOS の**システム設定 → トラックパッド**でジェスチャを選びます。Safari でのピンチ操作や、上にスワイプして Mission Control を開く操作を試せます。

設定を保存していない VM では、ジェスチャが既定でオンになります。以前オフにした場合は、VM を終了して**表示と入力**でオンに戻せます。ドラッグ中に指を増やしても、クリックが重複しなくなりました。ポインタがロックされている間はジェスチャの転送を一時停止します。

## macOS で時間帯を選ぶ

macOS のメニューバーで **Weims Guest Tools → 時間帯…** を開きます。**Windows の時間帯を使う**を選ぶと、ホストの設定を一度だけ取得します。都市名、時間帯の名前、UTC オフセットで検索することもできます。**適用**をクリックして macOS で認証すると時間帯が変わります。次回のログイン時に再同期されることはありません。

同梱の Guest Tools 0.4.1 では、UTC オフセットを最後まで入力すると完全に一致する候補を表示します。認証を待っている間もウインドウを閉じられます。待ち時間は最長 2 分です。ウインドウを閉じても、承認済みの変更は取り消されません。パネルを開き直すと現在の時間帯を確認できます。
