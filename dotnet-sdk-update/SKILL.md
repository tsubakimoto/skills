---
name: dotnet-sdk-update
description: >
  Use this skill whenever the user wants to update or upgrade installed .NET SDKs on Windows
  with Winget. Run it for requests to install the latest .NET SDK patches, refresh local SDK
  toolchains, update SDK preview releases, or mentions `dotnet --list-sdks`, `winget upgrade`,
  ".NET SDK の更新", or ".NET SDK アップデート". This skill discovers installed SDK versions,
  refreshes Winget sources first, and upgrades only the matching SDK packages.
compatibility: Requires Windows, PowerShell 7, the .NET 10 SDK or later, and Winget
license: Proprietary. LICENSE has complete terms.
---

# .NET SDK Update Skill

Windows マシンにインストール済みの .NET SDK を、Winget で更新します。

## 前提条件

- Windows
- PowerShell 7 (`pwsh`)
- .NET 10 SDK 以降（C# file-based app の実行に必要）
- Winget

このスクリプトはシステム状態を変更します。実行前にユーザーが SDK の更新を求めていることを確認し、まず `--dry-run` で対象パッケージを確認します。

## クイックリファレンス

| タスク | コマンド |
| --- | --- |
| 対象を確認 | `dotnet run --file scripts\update-dotnet-sdks.cs -- --dry-run` |
| SDK を更新 | `dotnet run --file scripts\update-dotnet-sdks.cs` |

## ワークフロー

1. PowerShell 7 からスキルディレクトリを基準にスクリプトを実行する。
2. `--dry-run` で、インストール済み SDK と更新対象の Winget パッケージ ID を確認する。
3. 通常実行では、最初に次のコマンドを実行する。

   ```powershell
   winget source update --disable-interactivity
   ```

4. 次に、ローカルにインストールされた SDK を取得する。

   ```powershell
   dotnet --list-sdks
   ```

5. SDK のバージョンから Winget パッケージ ID を決定し、対象ごとに更新する。

   ```powershell
   winget upgrade --id <package-id> --exact --silent --disable-interactivity --accept-package-agreements --accept-source-agreements
   ```

6. 最後に `dotnet --list-sdks` の結果と、各 Winget パッケージの成否をユーザーへ報告する。

`dotnet --list-sdks` に同じメジャーバージョンが複数含まれていても、同じ Winget パッケージは一度だけ更新します。Preview、RC などのプレリリースは安定版と分けて `Microsoft.DotNet.SDK.Preview` に対応付けます。

## Winget パッケージ ID

| インストール済み SDK | Winget パッケージ ID |
| --- | --- |
| `3.1.x` | `Microsoft.DotNet.SDK.3_1` |
| `5.x` から現在の安定版 | `Microsoft.DotNet.SDK.<major>` |
| Preview または RC を含むバージョン | `Microsoft.DotNet.SDK.Preview` |

対応する Winget パッケージがないバージョンは推測で処理せず、エラーとして停止します。

## ドライラン

```powershell
dotnet run --file scripts\update-dotnet-sdks.cs -- --dry-run
```

`--dry-run` はマシンに変更を加えません。`winget source update` と `winget upgrade` はコマンドだけ表示します。対象を特定するための `dotnet --list-sdks` は実行します。

出力例:

```text
[DRY-RUN] winget source update --disable-interactivity
[RUN] dotnet --list-sdks
[DRY-RUN] winget upgrade --id Microsoft.DotNet.SDK.10 --exact ...
[DRY-RUN] winget upgrade --id Microsoft.DotNet.SDK.Preview --exact ...
```

## エラー処理

- Windows 以外では処理を開始せず終了コード `1` を返す。
- 必要なコマンドが `PATH` にない場合は、欠落している名前を表示して停止する。
- `winget source update` または `dotnet --list-sdks` が失敗した場合は、`winget upgrade` を実行しない。
- `winget upgrade` の「更新なし」終了コード `0x8A15002B` は、対象がすでに最新である成功ケースとして扱う。
- それ以外の更新失敗、または対応しない SDK バージョンがあれば終了コード `1` を返す。

## 実行例

```powershell
Set-Location $env:USERPROFILE\.copilot\skills\dotnet-sdk-update
pwsh -NoProfile -Command 'dotnet run --file scripts\update-dotnet-sdks.cs -- --dry-run'
pwsh -NoProfile -Command 'dotnet run --file scripts\update-dotnet-sdks.cs'
```

`pwsh` 内で直接実行するときは、1 行目の `Set-Location` 後にスクリプトを実行してください。
