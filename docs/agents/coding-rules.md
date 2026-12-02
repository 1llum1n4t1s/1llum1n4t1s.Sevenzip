# コード規約と NativeAOT 対応

## NativeAOT

- `[ComImport]` ではなく `[GeneratedComInterface]`、`[DllImport]` ではなく `[LibraryImport]` を使う。
- COM オブジェクトは `StrategyBasedComWrappers` + `CreateObjectFlags.UniqueInstance` で明示管理する。
- リフレクションベースのコードには `[RequiresUnreferencedCode]` / `[RequiresDynamicCode]` を付ける。
- カスタム `IProgress<Report>` は全ての `ProgressState` を処理する（未処理の例外が 7-Zip 側へ伝播して中断する）。

## 一般

- `DisableImplicitNamespaceImports = true` のため using は全て明示する。
- `AllowUnsafeBlocks = true`（COM ポインタ操作。`ArchiveReader.Save(string, uint[], IProgress<Report>)` が `unsafe`）。
- `#region` で Constructors / Properties / Methods / Fields を分け、XML ドキュメントコメントは日本語。
- `ArchiveReader` / `ArchiveWriter` は 1 インスタンスを同時に触るスレッドを常に 1 つに保つ（happens-before があればスレッドを跨いでよい）。
- finalizer 経路（`Dispose(false)`）は全て try/catch で囲む。`SevenZipLibrary.ReleaseFromFinalizerSafe` に共通化済み。

## I/O とオプション

- I/O を差し替えるテストでは `SourceFileFixture.Teardown()` の `Io.Configure(new())` を維持する。`Io.Open(path)` は `FileShare.Read`、共有モードが要る処理は `Io.Open(path, share)`。
- `SkipInaccessibleFiles` は `Add()` 時のスキップ設定。保存中の I/O 失敗をキャンセルや黙示スキップへ変換しない。
- `Libraries/Core/Native/{x64,arm64}/7z.dll` は `.gitignore` の `!Libraries/Core/Native/**/*.dll` で追跡する。DLL や配布処理を更新したらライセンスも同期し、`.nupkg` に両 DLL と `licenses/7-Zip/License.txt` があることを確認する。
