# 主要コンポーネント

| コンポーネント | 責務 | 境界 |
| --- | --- | --- |
| `Libraries/Core` | 公開 API、書庫エンティティ、オプション、COM interop、コールバック、更新計画 | 利用者コードと native `7z.dll` |
| `ArchiveReader` | 書庫のオープン、列挙、パス / Stream への展開、パスワード・進捗・per-file イベント | `IInArchive` と `ExtractCallback` を所有 |
| `ArchiveWriter` | 入力収集、新規作成、更新・削除、分割、クラッシュ耐性保存、進捗・イベント | `IOutArchive` と `UpdateCallback` を所有 |
| `SevenZipLibrary` | `7z.dll` の探索・ロード、`CreateObject`、COM wrapper と DLL lifetime の共有管理 | unmanaged handle と managed object |
| callbacks / interfaces | 7-Zip からの COM 呼び出しを Stream、I/O、進捗、イベント、例外へ変換 | `[GeneratedComInterface]` / `[GeneratedComClass]` |
| `UpdatePlan` | 既存エントリと追加・置換・改名・削除要求を出力エントリ列へ統合 | 更新方針と COM callback の分離 |
| `FileSystemHelper` | 展開先の containment 検証、再解析ポイント拒否、ハンドル固定 | 書庫内パスと Windows filesystem |
| `InputFile` | 入力ファイルを開いて同一性を検証し、長さ上限に収まる一時ファイル名を作る | 収集後に差し替わりうる入力パス |
| `CompressionOption` / `ArchiveOption` | 圧縮、暗号化、文字コード、filter、保存耐性の表現・検証 | 公開設定と 7-Zip property |
| `Libraries/Cube.Core` | `Io` / `IoController` / `Entity` / `SafePath` などのファイルシステム抽象、dispose 基盤（`DisposableBase` など）、`Query`、Bindable / Observable 基盤、メッセージ、コレクション補助 | OS ファイルシステムの差し替え可能な抽象 |
| `Tests/Core` / `Tests/Private` | API、callback、文字コード、パス安全性、並行進捗、更新復旧の回帰検証 | vendored `7z.dll` と差し替え I/O |

`Cube.Core` は `PrivateAssets="all"` の project reference とし、DLL と XML documentation をメイン NuGet パッケージへ直接収録する。
