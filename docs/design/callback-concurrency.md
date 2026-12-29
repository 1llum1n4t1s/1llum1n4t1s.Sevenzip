# コールバックの並行性と例外・進捗

- 同一 `ArchiveReader` / `ArchiveWriter` を触る operation は常に 1 つ。スレッド固定は要求せず、`lock` / `SemaphoreSlim` / `await` で直列化された受け渡しを許す。
- multi-thread 圧縮では `SetCompleted` が並行に呼ばれるため、進捗状態・入力 Stream 一覧・一時ディレクトリをそれぞれの lock で保護する。
- `GetStream` / `SetOperationResult` は全形式で `GetStream(k)` → `SetOperationResult(k)` → `GetStream(k+1)` と直列化されるが、呼び出しスレッドは対にならない（7z LZMA2 MT）。処理中 entry はインスタンスで 1 つの「最後に開いた entry」として保持する。
- ZIP MT の `SetOperationResult` は入力を圧縮スレッドへ渡した時点で呼ばれるため、`FileCompressed` は入力受け取り時点を表す。7z の空ファイル・ディレクトリ、ZIP の新規ディレクトリでは呼ばれずイベントも出ない。入力を開けない場合と圧縮が途中で失敗した場合は、`FileCompressing` を発火済みのエントリごとに `FileCompressed` を 1 回だけ補う。
- callback 内の失敗は共通の exception stack へ保存する。`CallbackBase.ErrorHandler` は callback 構築時に生成して操作の COM Stream 間で共有し、open 用 callback で作られた入力 Stream（分割ボリューム含む）は展開・更新中だけ通知先を付け替える。stack が空のときだけ利用者キャンセルとみなす。
- 後始末の例外リストは最初の失敗時に確保し、残りの解放を続ける。単一失敗は元の例外、複数は処理順の `AggregateException`。finalizer では例外を外へ返さない。
- 圧縮進捗の completed は書庫全体の累積値で、後退値を再加算せず単調最大値を total 上限で採用する。
- `UpdateCallback` が開いた入力 Stream は dispose まで保持する（MT 圧縮の COM 違反防止。write lock とメモリが対象数に比例するトレードオフ）。
- 更新元の open 失敗は reader と同様に callback 例外、`S_FALSE`、負の HRESULT を区別する。
