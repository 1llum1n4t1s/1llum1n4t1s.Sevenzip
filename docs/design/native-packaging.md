# Native binary の同梱とビルド・配布

## 同梱方式

x64 / arm64 の `7z.dll` を runtime asset（`runtimes/win-{x64,arm64}/native/7z.dll`）として同梱し、別途インストールを不要にする。パッケージサイズと対応 OS を限定する代わりに、managed assembly と検証済み native binary の組み合わせを固定する。managed assembly は AnyCPU。

RID 指定ビルド / publish ではアセンブリ隣の `7z.dll`、RID なしでは `SevenZipLibrary` が `runtimes/win-{x64,arm64}/native/` も探索する。`Libraries/Core/Native/{x64,arm64}/7z.dll` はローカル開発用 fallback。

## 公開 workflow

- `Directory.Build.props` が .NET 11 target、`Version`（製品 version の単一正本）、AOT compatibility、lockfile 生成、Platform 別 output を定義する。`.slnx` が x64 / arm64 の project mapping を明示する。
- `.github/workflows/publish.yml` は軽量タグ `vX.Y.Z` の push で、タグの形・実行 commit・既定ブランチの祖先・`Version` との一致を検査し、native binary 取得 → locked restore → Release build → 実 DLL でのテスト → pack → layout 検査 → NuGet publish の順に実行する。
- 7-zip.org からの取得は HTTPS と配信元 host allowlist を検査する。upstream binary は未署名のため署名を必須にせず、SHA256 を job summary に記録する。
- DLL と同じ配布物から `License.txt` を取得して `Libraries/Core/Native/License.txt` に置き、パッケージの `licenses/7-Zip/License.txt` に収録する。見つからなければ失敗する。layout 検査では両 RID の DLL とライセンスの存在、取得元との SHA256 一致を確認する。
- .NET SDK は `publish.yml` と `dependency-validation.yml` で同じ版に固定し、`packages.lock.json` と同時に更新する。CI と公開前検証は `--locked-mode` で restore する。
