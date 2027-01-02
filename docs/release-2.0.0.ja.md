# Weims Manager 2.0.0

[English](release-2.0.0.md) · [简体中文](release-2.0.0.zh-CN.md) · [日本語](release-2.0.0.ja.md)

[ダウンロード](https://github.com/H0yeR404/weims-vgpu/releases/download/v2.0.0/Weims-Manager-2.0.0-Setup-x64.exe) · [ZIP](https://github.com/H0yeR404/weims-vgpu/releases/download/v2.0.0/Weims-Manager-2.0.0-win-x64.zip) · [SHA-256](https://github.com/H0yeR404/weims-vgpu/releases/download/v2.0.0/SHA256SUMS-2.0.0.txt)

## Windows で macOS 27 を使う

すべての仮想マシンと Manager を終了してからインストーラーを実行します。ポータブル版は ZIP 全体を展開してください。実行環境の画面で同梱のランタイムを準備します。以前 Manager で導入した場合はランタイムを更新してください。手動で指定したパスは自動では切り替わりません。

ARM64 の仮想マシンを作成するときは **IPSW 復元**を選びます。手元の `.ipsw` を指定するか、Apple から必要なバージョンを取得します。ローカルのイメージでも Apple への署名要求にはインターネット接続が必要です。復元後に一覧から起動すると、初回は Data ボリュームの作成後に自動で再起動します。

## Intel の仮想マシンを引き続き使う

既存の仮想マシンを開くか、`state/config.json` をインポートします。従来のディスクを WHPX と OpenCore で使えます。先にバックアップを取り、複数の Manager から同じ仮想ディスクを同時に使わないでください。

新規作成時は **Intel の復元**から Big Sur、Monterey、Ventura、Sonoma、Sequoia、Tahoe を選べます。既定は Tahoe です。手元の `BaseSystem.dmg` や `.img` も使えます。ダウンロードの可否は Apple の配信状況によります。

## ウインドウの移動とファイルの共有

ネットワークを有効にし、macOS へのログイン後に「表示と入力」から Guest Tools をインストールします。どちらの構成でも共有フォルダー、テキストとファイルの双方向コピー、タイムゾーンの選択を利用できます。ARM64 では W メニューでタイトルバーをドラッグするときの吸着を無効にできます。Weims Guest Tools にアクセシビリティへのアクセスを許可してください。

## アクセラレーションとコア数を確認する

対応する macOS 27 では Rootstock と Metal が自動的に選ばれます。Windows 版 Rootstock の既定の上限は 8 コアです。仮想マシンごとに試験的に 12 または 16 コアに変更できます。並列処理中も描画と入力に使える余裕をホストに残してください。

WHP の検出やモニターの検証に失敗すると、Manager に TCG への切り替えが表示されます。TCG では動作が遅くなり、音声は無効です。ARM64 は Rosetta 2、ハードウェアブレークポイント、入れ子の仮想化に対応していません。物理ディスクの接続は Intel 専用です。
