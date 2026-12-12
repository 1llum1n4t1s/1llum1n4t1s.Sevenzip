# システム設計

`1llum1n4t1s.Sevenzip` の実装構造と不変条件の正本です。利用方法は [Readme.md](Readme.md)、開発コマンドと規約は [AGENTS.md](AGENTS.md) を参照してください。

## 目的とスコープ

7-Zip の COM インターフェースを .NET 11 から使う Windows 専用ラッパーです。利用者向けの入口は `ArchiveReader` と `ArchiveWriter` で、パスと `Stream` の両方を入出力に使えます。対応アーキテクチャは x64 / arm64、managed assembly は AnyCPU で、RID に応じた `7z.dll` を NuGet に同梱します。SFX はスコープ外です。NuGet パッケージには、`ProjectReference`（`PrivateAssets="all"`）経由で `Cube.Core.dll` と XML doc も同梱されるため、`Cube.Core` の public 型も利用者から見えます。この面の削除・変更は破壊的変更として扱います。

## 詳細

- [主要コンポーネント](docs/design/components.md): 各コンポーネントの責務と境界。
- [実行時データフロー](docs/design/data-flow.md): 展開・新規作成・更新削除の手順と、rename・option 検証の規則。
- [パス安全性とロック中ファイル](docs/design/path-safety.md): destination 外への書き込み防止、再解析ポイント、ロック中ファイルと `SkipInaccessibleFiles`。
- [コールバックの並行性と例外・進捗](docs/design/callback-concurrency.md): MT 圧縮時の callback 直列化、例外 stack、進捗の単調最大、入力 Stream の保持。
- [採用済み設計判断](docs/design/design-decisions.md): generated interop、ログ非出力、`Io` 集約、クラッシュ耐性 option、SFX 非提供。
- [Native binary の同梱とビルド・配布](docs/design/native-packaging.md): DLL の探索順、公開 workflow、取得元検査とライセンス同梱。
- [検証資産](docs/design/test-coverage.md): 個別に回帰検証している設計契約。
