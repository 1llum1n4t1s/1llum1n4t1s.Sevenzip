# UpdateCallback の進捗と並行呼び出し

## SetCompleted のセマンティクス

completeValue は `SetTotal` と同尺度のグローバル累積値（ヘッダ定数込み）で、ファイル毎に 0 リセットされない。MT 圧縮ではまれに直前より小さい値が届くため、`UpdateCallback.SetCompleted` は単調最大値のみを採用する。旧実装（〜1.0.78）は値の減少をファイル切替とみなして二重加算し、大規模アーカイブで進捗が早期に 100% へ張り付いた。回帰テスト: `UpdateCallbackProgressTest`。

## 入力ストリームの保持

GetStream で開いた入力は Dispose まで保持する（早期解放は ZIP Ultra MT で COM 違反）。圧縮中は全対象ファイルが FileShare.Read でロックされ、`Io.Open` の既定バッファ (4096B) 分のメモリも線形に増える既知の制約がある。

## 並行呼び出しとロック

MT 圧縮（`ThreadCount > 1`）では `SetCompleted` が並行に呼ばれる。`GetStream` / `SetOperationResult` は直列化されるが呼び出しスレッドは対にならない。

- `_completedLock` — `_maxCompletedBytes` / `Bytes`
- `_stateLock` — `_streams` / `_tempDir`
- `_openedIndex` — 最後に `GetStream` したエントリ（`Volatile`）。`ThreadLocal` にしない（`SetOperationResult_FromOtherThread_UsesLastOpenedEntry`、`WriterRegressionTest.Save_SevenZipWithMultipleThreads_FiresEachFileEventPairInOrder`）。
- 例外は `CallbackBase.PushException()` で積み、`Exceptions.Push` を直接呼ばない。

解決済みインデックスを持つ呼び出し元は `Current(int)` を使う。`SetOperationResult` は開始時に index と entity をローカルへ確定する。失敗を `Exceptions` へ積み忘れると、`ThrowIfError` が利用者キャンセルと判定して `OperationCanceledException` になる。
