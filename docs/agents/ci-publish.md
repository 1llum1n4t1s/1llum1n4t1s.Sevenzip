# CI/CD と公開

- main のコミットに付けた軽量タグ `vX.Y.Z` の push で `.github/workflows/publish.yml` が 7z.dll 取得 → ビルド → テスト → NuGet 公開を行う。release ブランチ・GitHub Release は使わず、main への push では公開しない。
- workflow はタグの厳密形、軽量タグが実行 commit を指すこと、既定ブランチの祖先であること、`Directory.Build.props` の `<Version>` との一致を検査する。やり直しは `gh workflow run publish.yml --ref vX.Y.Z`。
- `publish.yml` と `dependency-validation.yml` の .NET SDK は同じ版に完全固定する。浮動指定だと新しい SDK の公開時に暗黙参照の `Microsoft.NET.ILLink.Tasks` の版が変わり、`--locked-mode` の restore が失敗する。SDK を上げるときは両 workflow と `packages.lock.json` を同時に更新する。
- バージョンは `<Version>` で一元管理し、patch を +1（`/vava`）。コミットメッセージは日本語。
- 本家 7-Zip バイナリは Authenticode 未署名（26.02 で実測）。`Test-7zSignature` は「署名があれば厳密検証、無ければ警告して続行」とし、未署名で失敗させない（リリースが全て止まる）。
- 代わりに `Assert-AllowedUrl` で HTTPS と配信元 allowlist（`www.7-zip.org` / `7-zip.org` / `github.com` / `objects.githubusercontent.com`）を強制し、同梱 DLL の FileVersion と SHA256 を job summary に記録する。
- `.github/workflows/dependabot-auto-merge.yml` には `pull_request_target` を追加しない。GitHub が公開リポジトリでは既定で拒否し、実行が起動に失敗するため。判定は検証 workflow の完了などで起こる。
