# ビルド・テストコマンド

```bash
dotnet restore Cube.FileSystem.SevenZip.slnx --locked-mode
dotnet build Cube.FileSystem.SevenZip.slnx -c Debug -p:Platform=AnyCPU   # Release は -c Release
dotnet test Tests/Core/Cube.FileSystem.SevenZip.Tests.csproj -c Debug -p:Platform=AnyCPU --no-build
dotnet test Tests/Core/Cube.FileSystem.SevenZip.Tests.csproj -c Debug -p:Platform=AnyCPU --no-build --filter "FullyQualifiedName~TestMethodName"
# NoDefaultExcludes=true がないとネイティブアセットが pack されない
dotnet pack Libraries/Core/Cube.FileSystem.SevenZip.csproj -c Release -p:Platform=AnyCPU -o Libraries/Core/bin -p:NoDefaultExcludes=true
```

## Platform と出力先

- Platform の既定は `AnyCPU`（`Directory.Build.props` の `<Platforms>AnyCPU;x64;arm64</Platforms>`）。出力は `bin\$(Configuration)\`、x64 / arm64 明示時は `bin\x64\...` / `bin\arm64\...`。
- `-p:Platform` の伝播には `.slnx` の per-project `<Platform Solution="*|x64" Project="x64" />` mapping が必要。プロジェクト追加時は mapping も追加する。
- Tests/Core は RID を Platform に追従させ、`bin\Debug\net11.0-windows8\win-x64\` または `bin\arm64\Debug\net11.0-windows8\win-arm64\` に出力する。RID を `win-x64` 固定にすると arm64 で `NETSDK1032`。arm64 のテスト実行には arm64 ホストが必要。
- pack は AnyCPU で十分（両アーキの 7z.dll を常に同梱）。
- arm64 で restore / build すると `Tests/Core/packages.lock.json` の RID セクションが `win-arm64` に書き換わる。試した後は開始時の未コミット変更を保護しつつ今回の RID 差分だけを戻し、AnyCPU の `--locked-mode` restore を確認する。

## スモーク確認

圧縮→展開の疎通は、リポジトリ直下で `dotnet run .claude/skills/run-1llum1n4t1s-sevenzip/smoke.cs` を実行し、終了コード 0 と `PASS` で確かめる。
