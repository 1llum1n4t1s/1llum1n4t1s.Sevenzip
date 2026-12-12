# AGENTS.md

本リポジトリで作業するエージェント向けの規約と検証手順です。構造と設計判断は [DESIGN.md](DESIGN.md)、利用方法は [Readme.md](Readme.md) を参照してください。

## プロジェクト概要

7-Zip COM を使う .NET 11 向け圧縮・解凍ライブラリ。[Cube.FileSystem.SevenZip](https://github.com/cube-soft/cube.filesystem.sevenzip) のフォークで、NativeAOT 対応と本家 7z.dll の vendoring が主な変更点。NuGet ID は `1llum1n4t1s.Sevenzip`、**Windows x64 / arm64 専用**。利用者向けの入口は `ArchiveReader` と `ArchiveWriter`（NuGet には `Cube.Core.dll` も同梱され、その public 型も見えるため、削除・変更は破壊的変更として扱う）。SFX は v1.0.58 で削除済み。

## 詳細

- [ビルド・テストコマンド](docs/agents/build-commands.md): restore / build / test / pack と、Platform・RID・lockfile の注意点。既定は `-p:Platform=AnyCPU`、restore は `--locked-mode`。
- [コード規約と NativeAOT 対応](docs/agents/coding-rules.md): generated interop、using 明示、finalizer の try/catch、`Io` の扱い、7z.dll とライセンスの同期。
- [7-Zip 26.00 の既知の挙動変化](docs/agents/sevenzip-26-behavior.md): SJIS・NFD・ZipSlipWin・CJK パスワードのテストへの影響。
- [UpdateCallback の進捗と並行呼び出し](docs/agents/update-callback-concurrency.md): `SetCompleted` の単調最大、入力ストリーム保持、ロックと `_openedIndex`、`PushException` の必須性。
- [テストハーネスとロケール非依存性](docs/agents/test-locale.md): NUnit 構成と、非 ASCII 名のアーカイブでの `CodePage` 明示。
- [CI/CD と公開](docs/agents/ci-publish.md): 軽量タグ `vX.Y.Z` での公開、バージョン管理、未署名 7z.dll の扱い。
