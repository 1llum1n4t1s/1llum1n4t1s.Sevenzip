# 変更履歴

Git のバージョン記録・コミット差分と既存の変更履歴をもとに、確認できた版ごとの変更点をまとめています。「Git 記録日」は公開日ではありません。番号の欠番だけから未確認のリリースは補っていません。

## 未リリース

## [1.0.99] — 2026-12-29

**保存・更新**

- **挙動の変更:** `SevenZip` と `Zip` 以外の形式（GZip / BZip2 / XZ / Wim）に `Password` を指定すると、`InvalidOperationException` で拒否するようにしました。従来は指定を黙って無視し、暗号化されていない書庫を作っていました。
- `AtomicSave` の `Save` / `Update` で保存先に既存のフォルダーを指定すると、フォルダーが中身ごと削除されて書庫に置き換わる問題を修正しました。保存先がフォルダー、または末尾が区切り文字の場合は、何も変更せずに `IOException` で拒否します。
- 分割保存に失敗したとき、作成できなかった既存の巻（読み取り専用のファイルなど）を削除する問題を修正しました。
- 既存の長い Stream へ保存・更新すると、書庫の後ろに古いデータが残る問題を修正しました。
- 暗号化されたソリッド 7z を、`sourcePassword` だけを指定して削除・置換できるようにしました。出力パスワードが未指定なら、組み直したデータは `sourcePassword` で暗号化されます。`sourcePassword` と異なる出力パスワードを指定した場合は 7z.dll の制約で失敗し、元の書庫は変更されません。
- ZIP の更新で、`CodePage` / `Encoding` を既存エントリ名の解読にも使うようにしました。名前を指定した削除や同名エントリの置換が、Shift_JIS などの書庫でも一致します。
- `ThreadCount = 0`（自動）が 1 スレッドになる問題を修正しました。
- 圧縮中の `Report.Count` と `ArchiveFileEventArgs.Count` が、最初から総数になる問題を修正しました。処理済みの件数を返します。
- ファイルを開けない場合や圧縮が途中で失敗した場合にも、`FileCompressed` が 1 回発火するようにしました。
- 名前の長いファイルで、`Add(Stream)` とロック中ファイルの圧縮が失敗する問題を修正しました。
- 同じ名前を複数回 `Add` して `Update` すると同名のエントリが複数できる問題を修正しました。最後に追加したものだけを使います（大文字と小文字は区別しません）。元の書庫に完全に同じ名前のエントリが複数ある場合も、置換後は 1 件になります。
- 作業用フォルダーの削除に失敗した場合、そのパスを `LastTempPath` で確認できるようにしました。

**読み取り・展開**

- `ArchiveReader` を `Dispose` せずに手放した後で `Items` を使うと、プロセスがアクセス違反で終了することがある問題を修正しました。
- `Test` と、展開先を指定しない `Save` に `ArchiveOption.Filter` が効かない問題を修正しました。一致するエントリは検査しません。
- 展開したフォルダーの更新日時が、書庫内の並び順によって展開時刻になる問題を修正しました。全エントリの展開後に、フォルダーの日時と属性を設定し直します。
- 展開中のフォルダーと属性設定中の対象を、他のプロセスが改名・削除できないようにしました（対象のファイルが排他で開かれているか、読み取りを拒否されている場合を除く）。展開先のフォルダーには一覧表示の権限が必要です。
- ARJ と CAB で `Length` が常に 0 になる問題を修正しました。
- パスを持たない複数エントリの書庫（`Sample.swf.flv` など）で、エントリ名が重複して片方が上書きされる問題を修正しました。
- 総量が分からない形式（bz2 / gz / lzma）で、進捗の `Bytes` が -1 になる問題を修正しました。
- パスワードが違う・未指定の場合や、破損した 7z の展開に失敗した場合、途中で中断した場合にも、`FileExtracting` を発火したエントリの `FileExtracted` が発火するようにしました。
- 進捗の受け取り側（`IProgress<Report>`）が投げた例外が失われる問題を、圧縮・展開の両方で修正しました。`InnerException` で確認できます。
- 名前が `?` のフォルダーやファイルが展開されずに消える問題を修正しました。`_` に置き換えて展開します。
- `NUL .txt` のように予約名の後ろに空白がある名前も、`_NUL .txt` へ変換するようにしました。

**同梱の `Cube.Core.dll`**

- `Io.Move` / `Io.Copy` で、フォルダーを自分自身・その配下・既存のファイルへ移動またはコピーすると、中身が消えたり無限に入れ子になったりする問題を修正しました。junction などの別表記で同じ場所を指す場合や、大文字と小文字だけが違う改名も含めて、`IOException` で拒否します。
- フォルダーの `Io.Move` 中に移動元へ追加されたファイルを削除する問題を修正しました。ファイルを残して `IOException` を送出します。
- `IoEx.Touch` が既存ファイルの内容を消す問題を修正しました。
- 名前の長いファイルへの上書き `Io.Move` と、読み取り専用の junction・リンクの `Io.Delete` が失敗する問題を修正しました。
- 末尾に区切り文字があるフォルダーで、`Entity` の `BaseName` / `Extension` / `DirectoryName` が誤った値になる問題を修正しました。
- `NumericStringComparer` が数字の直後の 1 文字を比較しない問題を修正しました（`1a` と `1b` を区別します）。
- 戻り値のない `Task` の `Timeout` が元のタスクの失敗とキャンセルを伝えない問題と、変更通知の実行前に購読を解除すると例外になる問題を修正しました。

## [1.0.98] — 2026-12-13

- **非推奨:** NuGet パッケージに同梱される `Cube.Core.dll` の public 型のうち、本ライブラリが使用していない 66 型（Arguments、Events、Messages の大半、Globalization、`Aggregator`、`PresentableBase`、`StreamProxy`、`PathComparer`、`Startup`、`HashCode` など）に `[Obsolete]` を付けました。利用している場合はコンパイル時に `CS0618` 警告が出るだけで、動作は変わりません。これらは将来のメジャーバージョンで削除する予定です。
- ZIP エントリ名などのパスの無害化で、上付き数字の予約デバイス名（`COM¹`〜`COM³`、`LPT¹`〜`LPT³`）を予約名として扱うようにしました。該当する名前は先頭に `_` を付けた名前（例: `COM¹` → `_COM¹`）になるため、`ArchiveEntity.FullName` と `ArchiveWriter` が書庫へ保存する名前がこの場合だけ変わります。
- 7z.dll が返す VT_BOOL（暗号化・ディレクトリ判定など）を、16 ビットの VARIANT_BOOL として下位 16 ビットだけで判定するようにしました。上位ビットに不定値が入っていても、false を true と読まなくなります。
- `Io.Move(..., overwrite: true)` で、移動先の退避が済んだ後にメタデータの再設定が失敗した場合、移動先を元の内容へ戻して元の例外を伝えるようにしました（従来は退避先に残ったままでした）。
- 進捗の `SetCompleted` 並行呼び出しの回帰テストを強化し、`Assume` で Inconclusive になりうるテストを明示的な前提設定に直しました。
- `ArchiveOption.CodePage` / `Encoding` の doc に、Zip 以外を指定したときの挙動を実測に合わせて記載しました（読み取りは `ArgumentException`、書き込みは 7z / GZip / BZip2 / XZ と圧縮付き Tar で保存時に `IOException`、圧縮なしの Tar は無視）。挙動は変更していません。`Readme.md` と `SevenZipLibrary`・`Io.Move` の doc、`DESIGN.md` / `AGENTS.md` の「公開 API」の説明も実態に合わせて直しました。

## [1.0.97] — 2026-12-13

- `Io.Move(..., overwrite: true)` で、移動の完了後に移動先の作成日時・更新日時の設定が失敗したとき、元の例外が別の `IOException` に置き換わり、退避ファイル（`.bak`）が残る問題を修正しました。元の例外をそのまま伝え、退避ファイルも残しません。
- 保存前の空き容量の確認で、容量不足以外の取得失敗（確認の途中でファイルが消えた場合など）は、保存を失敗させずに確認を省略するようにしました。容量不足の場合は従来どおり `IOException` を送出します。
- 7z.dll を読み込めないときの例外メッセージに、試したパスと Win32 エラーコードを含めるようにしました（例外の型は `Win32Exception` のままです）。
- NuGet パッケージに同梱する `Readme.md` のリンクが nuget.org 上でも辿れるよう、GitHub の URL に変更しました。

## [1.0.96] — 2026-12-02

- `ArchiveWriter.Update(Stream, Stream, renameMap, ...)` で、`renameMap` の範囲外・負のキーを黙って無視せず `ArgumentOutOfRangeException` で拒否するようにしました（XML ドキュメントの記述どおりの挙動）。

## [1.0.95] — 2026-11-18

- 利用者に見える変更はありません。配信の起動を release ブランチの push から、main のコミットに付けた版タグ（v1.0.95）の push へ変更しました（ライブラリの動作に変更なし）。

## [1.0.94] — 2026-11-12

- **破壊的変更:** 対象フレームワークを `net10.0-windows8` から `net11.0-windows8` へ変更しました。.NET 10 の利用者は 1.0.93 以前を使用してください。
- `ArchiveWriter.Save(Stream)` / `Update(Stream)` でもオプション検証を行うようにしました。TAR へのパスワード指定や負の `ThreadCount` が黙って無視・誤用されていた問題を修正し、`Update(Stream)` は `VolumeSize` / `AtomicSave` 指定時に `NotSupportedException` を送出します。
- Stream 版の保存・更新で `leaveOpen: false` と `FlushToDisk` を併用すると完了後に例外になる問題、TAR 出力や同一 Stream 更新で `leaveOpen` 系の指定が無視される問題、`LastTempPath` / `LastBackupPath` に前回操作の値が残る問題を修正しました。
- 列挙できないディレクトリの `Add` が `SkipInaccessibleFiles` に従わない問題を修正し、失敗した `Add` で追加済みの項目を取り消すようにしました。
- 更新時の rename で、rename 先を `Add` しても同名エントリが重複する問題と、rename したエントリの時刻・属性・ディレクトリ種別が失われる問題を修正しました。rename によって同名エントリが生じる場合は `ArgumentException` で拒否します。
- `AtomicSave` で圧縮 TAR を作成したとき内包 TAR 名が一時ファイル名になる問題、置換後のメタデータ再設定失敗を保存失敗として扱う問題を修正しました。
- 保存時に、`Add` 後に symlink / junction へ差し替えられたファイルを拒否するようにしました。
- 7z のマルチスレッド圧縮で `FileCompressed` の対象エントリが取り違えられる問題を修正しました。
- 展開で、範囲外のインデックスを native へ渡す前に `ArgumentOutOfRangeException` で拒否し、`.` だけのセグメントを含むエントリ名で展開全体が中断する問題、名前の無いエントリが Stream 入力で出力されない問題、展開先の親ディレクトリを junction 化する競合で展開先外へ書き込める可能性を修正しました。
- 展開中の入力読み取り失敗で元の例外が失われる問題、相対パスで開いた分割書庫の後続ボリュームを解決できない問題、ヘッダー暗号化書庫のパスワード入力キャンセルが `OperationCanceledException` にならない問題、暗号化エントリ混在書庫の破損が誤ったパスワードとして報告される問題を修正しました。
- 7-Zip の COM オブジェクトの参照カウントが残り、ネイティブ側の書庫オブジェクトが解放されない問題を修正しました。

## [1.0.93] — 2026-11-12

- 同梱の 7-Zip を 26.06 に更新し、本家の不具合・脆弱性修正を取り込みました。

## [1.0.92] — 2026-10-24

- 同梱の 7-Zip を 26.05 に更新し、本家の不具合・脆弱性修正を取り込みました。
- 圧縮・展開時の例外通知先を再利用し、多数ファイルを扱う際のメモリ割り当てを削減しました。
- 正常に完了した後始末では例外リストを作らないようにし、元の例外と集約順を保ったままメモリ割り当てを削減しました。

## [1.0.91] — Git 記録日: 2026-10-07

- 同梱の 7-Zip を 26.04 に更新し、本家の不具合・脆弱性修正を取り込みました。
- 破棄しなかったリソースの回収時に、コンテナから通常の COM 解放・DLL アンロードへ入る経路を防止しました。
- 同じ保存先への分割保存でボリューム数が減った場合、前回の上位ボリュームが残る問題を修正しました。削除できない場合は失敗を通知し、新しい出力を保持します。
- 圧縮・更新・展開処理と後始末の両方が失敗した場合、元の例外を保持してまとめて通知し、残りのリソースの解放も続行するようにしました。

## [1.0.90] — Git 記録日: 2026-09-19

- **破壊的変更:** `SuperLightLogger` 依存、`Cube.Logging` プロジェクト、`Cube.Logger` / `ILoggerSource` / `LogLevel` API を削除しました。ライブラリは独自にログを出力せず、処理失敗を例外として呼び出し元へ返します。
- 従来は警告して無視していた未対応オプションと、ログだけに記録していた I/O・フラッシュ・破棄失敗を例外で通知するようにしました。意図的なアクセス不能ファイルのスキップは引き続き `FileSkipped` イベントで通知します。
- COM コールバックとストリーム処理で発生した元の例外を保持し、複数の後始末に失敗した場合も例外を集約して通知するようにしました。
- アーカイブ更新・TAR 出力・分割ボリューム作成の上書き、ディスク同期、早期 EOF 処理を改善し、不完全な出力や無限ループを防止しました。
- 空 ZIP、ZIP64、分割 ZIP と短いストリーム読み取りの形式判定を改善し、任意の `0x78` 先頭データを DMG と誤認しないようにしました。
- Stream から分割書庫を開く場合の `sourceHint` 契約を明確化し、追加ボリュームを解決できない原因を例外として通知するようにしました。
- 7-Zip COM のプロパティ設定結果とアーカイブ項目数の境界を検証し、不正な設定や扱えない項目数を明示的に拒否するようにしました。

## [1.0.89] — Git 記録日: 2026-09-07

- 同梱の 7-Zip を 26.03 に更新し、本家の不具合・脆弱性修正を取り込みました。
- NuGet パッケージに 7-Zip のライセンス情報を同梱しました。

## [1.0.88] — Git 記録日: 2026-08-30

- SuperLightLoggerを1.0.15へ更新

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/29090bb53b0089d12a1b5149697d793864318081) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/23cbf670d6143c5913ae7cf265d65a7c9a88eeef...29090bb53b0089d12a1b5149697d793864318081)。

## [1.0.87] — Git 記録日: 2026-08-30

- アーカイブ更新と展開処理の安全性を強化
- SuperLightLoggerを1.0.14へ更新
- NuGet公開をTrusted Publishingへ移行

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/23cbf670d6143c5913ae7cf265d65a7c9a88eeef) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/e4e84fc224abc0f745f11dd940fe95c8b212d5b0...23cbf670d6143c5913ae7cf265d65a7c9a88eeef)。

## [1.0.86] — Git 記録日: 2026-08-29

- アーカイブ処理のパス安全性を強化
- 依存パッケージを更新
- SuperLightLogger を 1.0.12 へ更新

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/e4e84fc224abc0f745f11dd940fe95c8b212d5b0) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/3ae6a25ee11d31e08db480d00d360f93c6c76482...e4e84fc224abc0f745f11dd940fe95c8b212d5b0)。

## [1.0.85] — Git 記録日: 2026-08-06

- SuperLightLogger を 1.0.11 へ更新

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/3ae6a25ee11d31e08db480d00d360f93c6c76482) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/d7496ca9796cfc3adf096ce62c51cfe2bc136809...3ae6a25ee11d31e08db480d00d360f93c6c76482)。

## [1.0.84] — Git 記録日: 2026-07-27

- 終了処理中の未保護の例外と、ネイティブライブラリの二重解放・参照カウントの競合を修正。
- 同じインスタンスへのアクセスを直列化していれば、異なるスレッドから利用できることを明確化。

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/d7496ca9796cfc3adf096ce62c51cfe2bc136809) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/bfcf4953470a77e1fd0d2366db3774b1c98f7fd1...d7496ca9796cfc3adf096ce62c51cfe2bc136809)。

## [1.0.83] — Git 記録日: 2026-07-26

- ZIP テストの文字コードをサンプルに合わせて明示し、環境のロケールによる失敗を修正。公開処理のテストを再有効化。

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/bfcf4953470a77e1fd0d2366db3774b1c98f7fd1) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/cca44f7e7a6dc50fb22144905057634aa4c818ef...bfcf4953470a77e1fd0d2366db3774b1c98f7fd1)。

## [1.0.82] — Git 記録日: 2026-07-26

- 展開対象の順序や重複による展開漏れ、圧縮失敗の情報欠落を修正。
- パスワード問い合わせのデッドロック防止と例外通知を改善し、I/O 障害と書庫破損を区別。
- 破棄済みインスタンスの操作、不正な日時、展開先への属性注入、更新失敗時のデータ保護を改善。

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/cca44f7e7a6dc50fb22144905057634aa4c818ef) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/f9873a8efdb71a1c6a4dd6e271216cae542ad04f...cca44f7e7a6dc50fb22144905057634aa4c818ef)。

## [1.0.81] — Git 記録日: 2026-07-26

- NuGet 直接依存を最新の安定版へ更新

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/f9873a8efdb71a1c6a4dd6e271216cae542ad04f) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/f4d30c4511d866af0081f5bb13abe231707d5c58...f9873a8efdb71a1c6a4dd6e271216cae542ad04f)。

## [1.0.80] — Git 記録日: 2026-07-01

- 依存ライブラリとベンダー同梱 7z.dll を最新化

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/f4d30c4511d866af0081f5bb13abe231707d5c58) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/c206b18f91ab8860fdfd8394d076ecc4bb8b33db...f4d30c4511d866af0081f5bb13abe231707d5c58)。

## [1.0.79] — Git 記録日: 2026-06-12

- 圧縮進捗が途中で 100% に張り付く問題を修正し、並行した進捗通知でも値が逆行しないよう改善。

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/c206b18f91ab8860fdfd8394d076ecc4bb8b33db) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/c929ca4a14c67d3ca4d418fbf732086f53e2b0b4...c206b18f91ab8860fdfd8394d076ecc4bb8b33db)。

## [1.0.78] — Git 記録日: 2026-06-11

- 圧縮・展開インスタンスの初期化失敗や終了時の資源解放を改善し、項目列挙時のメモリ漏れと破棄後の例外を修正。

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/c929ca4a14c67d3ca4d418fbf732086f53e2b0b4) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/e4aa5b886b137df841058a8da915982aaf1b4f20...c929ca4a14c67d3ca4d418fbf732086f53e2b0b4)。

## [1.0.77] — Git 記録日: 2026-06-10

- ArchiveReader ctor 失敗時のリソースリークと finalizer 競合クラッシュを修正

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/e4aa5b886b137df841058a8da915982aaf1b4f20) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/e4a055f1fd366c1119675f9d0adc02f983bb19c7...e4aa5b886b137df841058a8da915982aaf1b4f20)。

## [1.0.76] — Git 記録日: 2026-06-07

- SkipInaccessibleFiles オプション追加（ロック中ファイルのスキップ続行対応）

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/e4a055f1fd366c1119675f9d0adc02f983bb19c7) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/8f0e1a15081559f1a91bba1b9c8174f47c60e3d7...e4a055f1fd366c1119675f9d0adc02f983bb19c7)。

## [1.0.75] — Git 記録日: 2026-06-06

- 依存ライブラリ更新

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/8f0e1a15081559f1a91bba1b9c8174f47c60e3d7) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/d48c9e7c1fdca2947ab238a7c789a2460d018805...8f0e1a15081559f1a91bba1b9c8174f47c60e3d7)。

## [1.0.74] — Git 記録日: 2026-06-06

- 書庫オープン失敗・中断判別のエラーハンドリング堅牢化

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/d48c9e7c1fdca2947ab238a7c789a2460d018805) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/a04f42e4ad1a6c342e9651f1888095f32786cdb5...d48c9e7c1fdca2947ab238a7c789a2460d018805)。

## [1.0.73] — Git 記録日: 2026-04-29

- 7-Zip 26.01 同梱 + リリースワークフロー統合

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/a04f42e4ad1a6c342e9651f1888095f32786cdb5) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/0af9d03098cb4d75391444905ad533f68110ad0e...a04f42e4ad1a6c342e9651f1888095f32786cdb5)。

## [1.0.72] — Git 記録日: 2026-04-29

- 7-Zip 自動更新ボットのダウンロード元を公式サイト (7-zip.org) に変更

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/0af9d03098cb4d75391444905ad533f68110ad0e) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/18d8a25d6172fa86bfd0856218df5473b26ec36e...0af9d03098cb4d75391444905ad533f68110ad0e)。

## [1.0.71] — Git 記録日: 2026-04-29

- テスト基盤パッケージ更新 (Microsoft.NET.Test.Sdk 18.5.1, NUnit3TestAdapter 6.2.0)

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/18d8a25d6172fa86bfd0856218df5473b26ec36e) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/ec71fc0bf0093d6e04248242cd1e37fc03603e1d...18d8a25d6172fa86bfd0856218df5473b26ec36e)。

## [1.0.70] — Git 記録日: 2026-04-19

- COM オブジェクトの二重解放と例外時の解放漏れを修正。
- 保持したバックアップの一覧を取得できるようにし、保存前の空き容量確認と更新失敗時の保護を強化。

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/ec71fc0bf0093d6e04248242cd1e37fc03603e1d) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/df97bbb047d35dc3d6d982e331e0166ddb5f52b0...ec71fc0bf0093d6e04248242cd1e37fc03603e1d)。

## [1.0.69] — Git 記録日: 2026-04-19

- ディスクへの書き込み同期、原本を保護する一時ファイル経由の保存、更新時のバックアップ保持を任意に有効化できるよう追加。
- 直近のバックアップの保存先を取得できる LastBackupPath を追加。

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/df97bbb047d35dc3d6d982e331e0166ddb5f52b0) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/ede5e36fa679a8ace8cb2f88dda71f57f9ab8aa2...df97bbb047d35dc3d6d982e331e0166ddb5f52b0)。

## [1.0.68] — Git 記録日: 2026-04-19

- 不正なパスワードを拒否し、同一ストリーム更新でメモリ不足になった場合の出力先保護を追加。
- ストリームから書庫を開く際の sourceHint を追加し、COM オブジェクトの管理を改善。

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/ede5e36fa679a8ace8cb2f88dda71f57f9ab8aa2) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/41438dfbb26a6ee318d9fdb8d577a91d426f8cc2...ede5e36fa679a8ace8cb2f88dda71f57f9ab8aa2)。

## [1.0.67] — Git 記録日: 2026-04-19

- ストリームを使った書庫の読み書き・更新・展開と、更新時の項目名変更に対応。
- 非同期パスワード問い合わせ、ZIP の詳細情報、分割書庫と圧縮オプションを拡充。

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/41438dfbb26a6ee318d9fdb8d577a91d426f8cc2) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/bb3123ad50d084e2c1c731bc003c2042d6b91c65...41438dfbb26a6ee318d9fdb8d577a91d426f8cc2)。

## [1.0.66] — Git 記録日: 2026-04-16

- バージョン更新・SuperLightLogger 依存を 1.0.6 に更新

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/bb3123ad50d084e2c1c731bc003c2042d6b91c65) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/cc99d8aa27744db41ac62a45108bb2ab6578f0d5...bb3123ad50d084e2c1c731bc003c2042d6b91c65)。

## [1.0.64] — Git 記録日: 2026-04-16

- ビルド時 auto-update 機構を撤去し決定論的ビルドに回帰 (breaking change)

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/cc99d8aa27744db41ac62a45108bb2ab6578f0d5) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/68779712a8935493cd1ef52959057b34787f2025...cc99d8aa27744db41ac62a45108bb2ab6578f0d5)。

## [1.0.62] — Git 記録日: 2026-04-16

- buildTransitive/*.targets の XML コメント内に含まれる不正な連続ハイフン (--) を修正

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/68779712a8935493cd1ef52959057b34787f2025) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/eded2b115d189fb7465b5e1e4eb24d2788cf17d9...68779712a8935493cd1ef52959057b34787f2025)。

## [1.0.60] — Git 記録日: 2026-04-16

- ARM64 対応・AnyCPU 移行・ビルド時 Auto-update 機構追加・SFX 機能削除 (breaking change)

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/eded2b115d189fb7465b5e1e4eb24d2788cf17d9) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/7392ac265a4b1e6f6e7fca3016cd2dc9251d3eb8...eded2b115d189fb7465b5e1e4eb24d2788cf17d9)。

## [1.0.56] — Git 記録日: 2026-04-15

- 7-Zip 26.00 vendoring・x64 限定化・未使用プロジェクト削除

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/7392ac265a4b1e6f6e7fca3016cd2dc9251d3eb8) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/0424186fdd30da106dc1471fb2ce754abc1c94d6...7392ac265a4b1e6f6e7fca3016cd2dc9251d3eb8)。

## [1.0.54] — Git 記録日: 2026-04-11

- ArchiveReader CodePage 対応・README 新機能ドキュメント追加

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/0424186fdd30da106dc1471fb2ce754abc1c94d6) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/29287b1c6f518e91c42e8a030813426b5fb48bcc...0424186fdd30da106dc1471fb2ce754abc1c94d6)。

## [1.0.52] — Git 記録日: 2026-04-11

- ロックファイル対応・IoController FileShare オーバーロード追加

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/29287b1c6f518e91c42e8a030813426b5fb48bcc) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/52308ad8b4a86233a668f61fe74975187b357298...29287b1c6f518e91c42e8a030813426b5fb48bcc)。

## [1.0.50] — Git 記録日: 2026-04-11

- ロックファイル対応・IoController FileShare オーバーロード追加

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/52308ad8b4a86233a668f61fe74975187b357298) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/a7d4fb92447a64a201244c305bb0757c83d4d933...52308ad8b4a86233a668f61fe74975187b357298)。

## [1.0.48] — Git 記録日: 2026-04-06

- アーカイブ更新機能・コメント書式標準化・パフォーマンス最適化

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/a7d4fb92447a64a201244c305bb0757c83d4d933) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/a417c48b2ba44e7fe5b485d9d34ff0347b0c32e5...a7d4fb92447a64a201244c305bb0757c83d4d933)。

## [1.0.44] — Git 記録日: 2026-03-10

- 書庫形式の初期化をスレッドセーフにし、署名検出時のメモリ割り当てを削減。
- 圧縮方式とエラー処理の重複を整理し、対応方式の取得をキャッシュ化。

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/a417c48b2ba44e7fe5b485d9d34ff0347b0c32e5) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/8ccc6beb789d80ccf410fa3f63a6c560b14b48c0...a417c48b2ba44e7fe5b485d9d34ff0347b0c32e5)。

## [1.0.42] — Git 記録日: 2026-02-10

- AOT対応

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/8ccc6beb789d80ccf410fa3f63a6c560b14b48c0) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/93b3e8378c7c82abaf79ed6ebb86942c7d0e1224...8ccc6beb789d80ccf410fa3f63a6c560b14b48c0)。

## [1.0.38] — Git 記録日: 2026-02-07

- tar.gz・tar.bz2・tar.xz の外側の圧縮層に圧縮オプションが適用されない問題を修正。
- 空の書庫の項目数を 0 として扱い、.tbz2 の内部ファイル名を .tar として認識するよう修正。

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/93b3e8378c7c82abaf79ed6ebb86942c7d0e1224) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/1436f862ad9d959b0717b4aa9c8ed70abc63921c...93b3e8378c7c82abaf79ed6ebb86942c7d0e1224)。

## [1.0.36] — Git 記録日: 2026-02-03

- Aot対応延期

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/1436f862ad9d959b0717b4aa9c8ed70abc63921c) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/b897a455816ca998c0c30ba5753bb4dee6866a18...1436f862ad9d959b0717b4aa9c8ed70abc63921c)。

## [1.0.34] — Git 記録日: 2026-02-03

- Aot対応
- ファイル整理
- Remove .vscode from repository

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/b897a455816ca998c0c30ba5753bb4dee6866a18) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/56388e0ce2034c2014138a9d3617c37e79842d27...b897a455816ca998c0c30ba5753bb4dee6866a18)。

## [1.0.32] — Git 記録日: 2026-02-01

- ファイル整理、ライブラリ更新
- 警告消し

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/56388e0ce2034c2014138a9d3617c37e79842d27) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/c217f408338f942f2ec97350cac49f9e6d26636d...56388e0ce2034c2014138a9d3617c37e79842d27)。

## [1.0.30] — Git 記録日: 2026-01-29

- 対象フレームワークを net10.0-windows へ変更し、ソリューション構成とビルド前のクリーン処理を整理。

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/c217f408338f942f2ec97350cac49f9e6d26636d) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/53c17588f10f094a4e71182aee6f09cf0e3671aa...c217f408338f942f2ec97350cac49f9e6d26636d)。

## [1.0.24] — Git 記録日: 2026-01-28

- 圧縮・展開の進捗報告方法を修正。

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/53c17588f10f094a4e71182aee6f09cf0e3671aa) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/5420b79baf98bdd212343bffacb89d0ab261b2ea...53c17588f10f094a4e71182aee6f09cf0e3671aa)。

## [1.0.18] — Git 記録日: 2026-01-27

- 配布用のバージョン情報を更新。記録された差分は版番号の変更のみ。

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/5420b79baf98bdd212343bffacb89d0ab261b2ea) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/ffdd936cbf9183a57b63e78ec5cde88f9cb6d6c9...5420b79baf98bdd212343bffacb89d0ab261b2ea)。

## [1.0.12] — Git 記録日: 2026-01-26

- 配布用のバージョンと AlphaFS の参照情報を更新。

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/ffdd936cbf9183a57b63e78ec5cde88f9cb6d6c9) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/6e73a84c3c5e4f88c67a817cfb69aa5d2b6e0e14...ffdd936cbf9183a57b63e78ec5cde88f9cb6d6c9)。

## [1.0.8] — Git 記録日: 2026-01-26

- 対象フレームワークを net10.0-windows8.0 に調整し、NuGet パッケージへ README を同梱。

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/6e73a84c3c5e4f88c67a817cfb69aa5d2b6e0e14) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/1c799a535c9457f9ddffdd2cd59071ad11cc1055...6e73a84c3c5e4f88c67a817cfb69aa5d2b6e0e14)。

## [1.0.6] — Git 記録日: 2026-01-25

- x64固定化、アイコン設定

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/1c799a535c9457f9ddffdd2cd59071ad11cc1055) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/d0fd386bc9adbc2deb39fae3cbfc96ee5af21435...1c799a535c9457f9ddffdd2cd59071ad11cc1055)。

## [1.0.5] — Git 記録日: 2026-01-25

- 署名削除、アイコン設定
- Remove .idea from repository tracking
- ファイル整理

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/d0fd386bc9adbc2deb39fae3cbfc96ee5af21435) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/6c2a4f0c3458134ca9f5319c2552d018cea19098...d0fd386bc9adbc2deb39fae3cbfc96ee5af21435)。

## [1.0.1] — Git 記録日: 2026-01-25

- ファイル整理
- コピーライト表記修正

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/6c2a4f0c3458134ca9f5319c2552d018cea19098) / [変更差分](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/compare/904723e34518aa3eb2ed42be2ffc9df473fb2627...6c2a4f0c3458134ca9f5319c2552d018cea19098)。

## [1.0.0] — Git 記録日: 2026-01-25

- 1llum1n4t1s.Sevenzip フォークのパッケージ情報を設定。

出典: [版の記録](https://github.com/1llum1n4t1s/1llum1n4t1s.Sevenzip/commit/904723e34518aa3eb2ed42be2ffc9df473fb2627)。
