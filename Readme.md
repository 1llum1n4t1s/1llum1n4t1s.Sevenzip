# 1llum1n4t1s.Sevenzip

[Cube.FileSystem.SevenZip](https://github.com/cube-soft/cube.filesystem.sevenzip) を基にした .NET 11 向け圧縮・解凍ライブラリです。**Windows x64 / arm64** と NativeAOT に対応し、`7z.dll` を NuGet パッケージに同梱します（7-Zip のインストールやビルド時のダウンロードは不要）。

- `ArchiveReader` による展開と、`ArchiveWriter` による圧縮・更新・削除
- パスと Stream の入出力、エントリ単位の進捗・キャンセル
- 暗号化、文字コード指定、分割保存、バックアップと atomic save

変更履歴は [CHANGELOG.md](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/blob/main/CHANGELOG.md)、ビルド手順は [AGENTS.md](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/blob/main/AGENTS.md)、内部構造は [DESIGN.md](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/blob/main/DESIGN.md) を参照してください。

## Usage

対象フレームワークは `net11.0-windows8` です。

```sh
dotnet add package 1llum1n4t1s.Sevenzip
```

### 圧縮

```cs
var options = new CompressionOption
{
    CompressionLevel  = CompressionLevel.Ultra,
    CompressionMethod = CompressionMethod.Lzma, // Tar 系は GZip / BZip2 / XZ / Copy
    EncryptionMethod  = EncryptionMethod.Aes256,
    Password          = "password",
    Filter            = Filter.From(new[] { ".DS_Store", "Thumbs.db" }),
    CodePage          = CodePage.Utf8,
};

using var writer = new ArchiveWriter(Format.Zip, options);
writer.Add(@"path\to\file");
writer.Add(@"path\to\directory");
writer.Save(@"path\to\save.zip", new Progress<Report>(e => DoSomething(e)));
```

### 展開

パスワードには文字列か、対話的に求める `Cube.Query<string>` を渡せます。

```cs
var password = new Cube.Query<string>(e => { e.Value = "password"; e.Cancel = false; });
var options  = new ArchiveOption { Filter = Filter.From(new[] { "__MACOSX" }) };

using var reader = new ArchiveReader(@"path\to\archive", password, options);
reader.Save(@"path\to\directory", new Progress<Report>(e => DoSomething(e)));
```

### 更新と削除

`Update()` で既存書庫にファイルを追加・置換し、`Remove()` でエントリを削除します。暗号化書庫には `sourcePassword` を指定します。

```cs
using var writer = new ArchiveWriter(Format.Zip);
writer.Add(@"path\to\new_file.txt");
writer.Remove("old_file.txt");
writer.Update(@"path\to\existing.zip", @"path\to\updated.zip");
```

### スレッドとエラー

- `ArchiveReader` / `ArchiveWriter` はスレッドセーフではありません。同時に操作するスレッドを常に 1 つにしてください（`lock` / `await` などで直列化すればスレッドを跨いでも構いません）。非同期化は一連の処理を `Task.Run()` で包みます。
- ライブラリはログを出力せず、失敗は例外で返します（旧 `Cube.Logger` 系 API は削除済み）。
- 進捗は `IProgress<Report>`、エントリ単位の状態は `FileCompressing` / `FileCompressed` / `FileExtracting` / `FileExtracted`、`SkipInaccessibleFiles = true` で除外した項目は `FileSkipped` で通知します。

## Upstream からの主な変更点

COM Interop を `[GeneratedComInterface]`、P/Invoke を `[LibraryImport]` へ移行しています。版ごとの詳細は [CHANGELOG.md](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/blob/main/CHANGELOG.md) を参照してください。

- **Stream API**: `ArchiveReader(Stream, ...)`、`Extract(int, Stream)`、`Save(Stream)`、`Add(Stream, name)`、`Update(Stream, Stream, renameMap?)`。`leaveOpen` で所有権を制御します。Stream 保存では `VolumeSize` / `AtomicSave` は使えません。
- **暗号化**: `Password` を指定できる形式は `SevenZip` と `Zip` です。他の形式では `InvalidOperationException` になります。
- **オプション**: `ArchiveOption.Encoding`（`CodePage` より優先）、`CustomParameters`（`mt=<N>` 等）、`IncludeEmptyDirectories`、`VolumeSize`（`dest.001`…）、`FlushToDisk`、`AtomicSave`（同一 NTFS ボリューム前提）、`KeepBackupOnUpdate`、`SkipInaccessibleFiles`。
- **復旧**: `ArchiveUpdateException`（`OriginalPath` / `BackupPath`）、`LastBackupPath` / `BackupPaths` / `LastTempPath`。
- **エントリ情報**: `ZipArchiveEntity`（`Method` / `HostOS` / `PackedSize` / `Comment`）、`ArchiveEntity.IsUnicodeText`（ヒューリスティック）。
- **非同期パスワード**: `AsyncPasswordQuery`。同期コンテキスト捕捉時はデッドロックガードが働き、安全な場合だけ `AllowBlockingOnCapturedContext = true` にします。
- **安全性**: 展開先外への書き込みと再解析ポイント経由の差し替えを拒否し、Filter は Ordinal 比較です。破棄後の呼び出しは `ObjectDisposedException`、書き込み非対応形式はコンストラクタで例外になります。
- **ロック中ファイル**: 共有読み取りできるファイルは `%TEMP%\SevenZip_{GUID}\` へ一時コピーして圧縮し、`Dispose` で削除します。完全排他ファイルは扱えません。
- **ZIP の文字コード**: `CodePage` は展開時にも反映されます（Zip 以外では無効。Zip 以外で指定すると、読み取りは `ArgumentException`、書き込みは `IOException` になる形式があります）。Shift-JIS の ZIP は `CodePage.Japanese` を指定してください。

### 注意事項

- **SFX の削除（v1.0.58, breaking）**: `SfxOption`・`Format.Sfx`・`7z.sfx` の同梱を削除しました。必要なら公式の `7z.sfx` と `.7z` を連結してください。
- **IProgress\<Report\> の要件**: 例外が 7-Zip へ正確に伝わるため、カスタム実装は全ての `ProgressState`（`Prepare` / `Start` / `Progress` / `Success` / `Failed`）を処理してください。未処理だと操作が中断します。

## License

| 由来 | リポジトリ | ライセンス |
|------|------------|------------|
| 7-Zip ラッパー | [cube-soft/cube.filesystem.sevenzip](https://github.com/cube-soft/cube.filesystem.sevenzip) | コア: [LGPLv3](https://www.gnu.org/licenses/lgpl-3.0.html)、その他: [Apache 2.0](https://www.apache.org/licenses/LICENSE-2.0) |
| ユーティリティ等 | [cube-soft/cube.core](https://github.com/cube-soft/cube.core) | [Apache 2.0](https://www.apache.org/licenses/LICENSE-2.0) |

詳細は [License.md](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/blob/main/License.md) と各ライセンスファイルを参照してください。  
Copyright © 2010 [CubeSoft, Inc.](https://www.cube-soft.jp/)  
Copyright © 2026 [ゆろち](https://github.com/1llum1n4t1s/)
