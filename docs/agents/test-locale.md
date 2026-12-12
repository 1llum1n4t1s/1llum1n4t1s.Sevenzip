# テストハーネスとロケール非依存性

## ハーネス

- NUnit 5 をコンソールアプリ (`OutputType=Exe`) として実行する。ロガーは初期化せず、ログファイルも生成しない。
- `FileFixture` 継承で `Get()` / `GetSource()` を使える。期待値は `Tests/Core/Examples/Expected/{archive}.txt`（CSV）。

## ロケール

CI runner は ja-JP ではない。7-Zip 26.x は UTF-8 フラグ（bit11）の無い ZIP 名を自動検出しないため、非 ASCII 名を含むテストは `ArchiveOption.CodePage` を明示する。

| アーカイブ | bit11 | 指定 |
|---|---|---|
| `SampleComma.zip` / `SampleKanji.zip` / `SampleFilter.zip` / `SampleUnixSjis.zip` | なし（cp932） | `CodePage.Japanese` |
| `SampleMac.zip` | なし（utf-8 NFD） | `CodePage.Utf8` |
| `SampleUtf8.zip` | あり | 不要 |

- `ArchiveReaderTest.Test` は `TestCases` を `Extract` と共有するため、引数を増やすときは両方のシグネチャを揃える。
- `Items_ExplicitCodePage_ReadsExpectedNames` と `Items_WrongCodePage_DoesNotReadExpectedNames` がデコードは指定値に支配されることを検証している。
- `IgnoreCultureError` は非 ja-JP で `EncryptionException` だけを無視する。ロケール依存を隠す用途に使わない。
