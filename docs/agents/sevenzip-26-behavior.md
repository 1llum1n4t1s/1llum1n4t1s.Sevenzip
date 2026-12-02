# 7-Zip 26.00 の既知の挙動変化

25.01 → 26.00 で Cube 時代の Babel パッチ（SJIS 自動検出）が無くなったことが主因で、テストに次の影響がある。

- **SJIS ZIP**: 自動検出されないため `ArchiveOption.CodePage = CodePage.Japanese` を明示する（`Extract_SampleUnixSjis`）。
- **Mac 製 ZIP (NFD)**: 濁点付き文字が NFD のまま展開される。テストの `FindEntity` が NFC/NFD 両方を試す。
- **ZipSlipWin**: バックスラッシュを含むエントリ名は禁止文字を PUA (`U+F02F` / `U+F05C`) にエスケープする。`Extract_ZipSlipWin` は destDir 外に漏れないことだけを検証する。
- **CJK パスワードでの ZIP 作成**: upstream regression で `ZipCrypto` / `AES256` とも `E_INVALIDARG`（7z.exe でも再現）。テストケースから除外済み（`ArchiveWriterTest.cs` のコメント参照）。
