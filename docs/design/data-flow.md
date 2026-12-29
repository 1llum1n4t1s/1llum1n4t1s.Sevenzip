# 実行時データフロー

## 読み取りと展開

1. パスまたは `Stream` から `ArchiveReader` を構築する。
2. `SevenZipLibrary.Acquire()` が native library の lease を取得し、形式に対応する `IInArchive` を生成する。
3. open callback が入力・パスワード・文字コードを提供し、エントリを `ArchiveEntity` として公開する。
4. `Save` / `Extract` は対象 index を昇順・重複なしへ正規化し、`ExtractCallback` 経由でファイルまたは Stream へ書く。`Test` は `Filter` に一致する index を先に除く。solid 書庫では選択外の entry にも skip callback が来るため、列挙位置ではなく archive index で対象を解決する。
5. callback が filter、パス安全性（[path-safety.md](path-safety.md)）、進捗、イベント、属性・時刻の確定を担う。ディレクトリの属性・時刻は、子の作成で変わるため全エントリの展開後に深い順で設定し直す。
6. dispose で COM object、入力 Stream の所有権、library lease を解放する。

## 新規作成

1. 構築時と保存直前に、形式と `CompressionOption` の組み合わせを検証する。暗号化できない形式（`SevenZip` / `Zip` 以外）への `Password` は、平文の書庫を黙って作らないよう拒否する。
2. `Add` がファイル・ディレクトリ・Stream を収集し、filter と安全な相対パスを適用する。Stream 入力は一時ファイルを介する。
3. `IOutArchive` に圧縮 property と `UpdateCallback` を設定して `UpdateItems` を呼ぶ。
4. `VolumeSize` 指定時は完成物を後処理で volume 分割する。
5. `AtomicSave` は同一 volume の一時ファイルへ完成させて置換し（保存先がフォルダーなら中身を失わないよう拒否する）、`FlushToDisk` は OS の flush を追加する。

## 更新と削除

1. 既存エントリと追加・置換・改名・`Remove` 要求から `UpdatePlan` を構築し、`UpdateCallback` が keep / replace / add / rename / remove として提示する。同じパスを複数回 `Add` した場合は最後の 1 件だけを使う。ZIP は `CodePage` / `Encoding` を既存エントリ名の解読にも適用し、名前の照合を一致させる。
2. パス更新では元ファイルを backup し、確定後に設定に従って保持または削除する。
3. 置換・書き戻し失敗時は rollback を試み、rollback 自体の失敗は `ArchiveUpdateException` に元パスと backup パスを保持して通知する。`LastBackupPath` / `BackupPaths` / `LastTempPath` で復旧用の実パスを公開する。
4. rename は null / 空文字だけを削除要求とし、安全化後に空となる非空入力や出力での同名衝突は書き込み前に `ArgumentException`。`Add` との置換判定は rename 後のパスで行い（`Add` 優先）、パス以外のプロパティは元書庫から引き継ぐ。
5. 両立しない option（`AtomicSave` と分割など）は、パス / Stream どちらの入口でも native 呼び出し前に `Validate` で拒否する。
