# 検証資産

公開 API の統合テストに加え、次の設計契約を個別に回帰検証する。

- path / Stream の圧縮・展開・更新と所有権
- 暗号化、文字コード、NFC/NFD、Zip Slip・再解析ポイント越境防止と差し替え競合
- atomic save、backup、rollback、分割書き出し
- dispose 後の呼び出し、constructor 失敗時、finalizer safety
- ロック中ファイルの一時コピーと skip 通知
- callback の並行呼び出し、スレッドを跨ぐ `SetOperationResult` と最後に開いた entry の対応、solid 書庫の部分展開、進捗の単調最大・上限
- NuGet package layout（`publish.yml` の公開前検査。arm64 `7z.dll` のロードは arm64 ホストが無いため自動テスト対象外）
