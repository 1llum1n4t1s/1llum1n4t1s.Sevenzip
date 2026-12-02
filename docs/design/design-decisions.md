# 採用済み設計判断

- **Source-generated interop**: NativeAOT / trimming のため COM は generated interop、P/Invoke は `LibraryImport`。lifetime と HRESULT が明示的になる代わりに、callback interface・wrapper・例外伝播を自前で厳密に管理する。COM object は `StrategyBasedComWrappers` と参照カウント付き lease で管理し、DLL unload 後に wrapper や finalizer が native code へ触れない順序を守る。
- **x64 / arm64 限定**: それ以外のプロセスでは library をロードせず `PlatformNotSupportedException` で fail-fast する。
- **ログを出さない**: 失敗は例外で返し、進捗と意図的なスキップは progress / event API で通知する。finalizer 経路は全処理を例外境界内で実行する。
- **I/O を `Io` / `IoController` に集約**: production とテスト用 controller を同じ呼び出し面で扱う。global configuration のため、テスト teardown で標準 controller へ戻す。
- **クラッシュ耐性は option**: atomic rename・flush・backup 保持は追加 I/O・同一 volume 制約・時間増を伴うため、`CompressionOption` で選択する。
- **ZIP の文字コードは host locale に依存させない**: 必要な入力では `ArchiveOption.CodePage` または `Encoding` を明示する。
- **SFX を提供しない**: SFX module の同梱と連結は責務外。必要なら 7-Zip の module を別途管理する。
