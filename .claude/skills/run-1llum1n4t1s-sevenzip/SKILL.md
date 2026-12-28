---
name: run-1llum1n4t1s-sevenzip
description: 1llum1n4t1s.Sevenzip をビルドして動作確認する。起動・実行・ビルド・テスト・スモーク確認・圧縮と展開の呼び出し例を求められたときに使う。
---

7-Zip COM を使う圧縮・展開の .NET ライブラリ（Windows 専用、画面なし）。`smoke.cs` がソースを直接参照して圧縮→展開→照合する。コマンドはリポジトリ直下で実行する。

## 前提

Windows x64 と .NET SDK 11。`7z.dll` はリポジトリに同梱されている。

## 実行（エージェント用）

```powershell
dotnet run .claude/skills/run-1llum1n4t1s-sevenzip/smoke.cs
```

`%TEMP%` の使い捨てフォルダーで、7z・zip・パスワード付き 7z に圧縮して展開し、SHA-256 で一致を照合する（日本語ファイル名を含む）。全行 `OK` と `PASS`（終了コード0）なら成功。

## テスト

```powershell
dotnet test Tests/Core/Cube.FileSystem.SevenZip.Tests.csproj -c Debug -p:Platform=AnyCPU --filter "FullyQualifiedName~FormatTest"
```

30件成功。ソリューション全体の手順と lockfile の注意は `docs/agents/build-commands.md`。

## 落とし穴

- ソース参照で使うときは `Libraries/Cube.Core` も参照する。ライブラリ側の参照が `PrivateAssets="all"` のため、無いと `CS0012: 'DisposableBase' ... 'Cube.Core'` になる。
