# 宣言的なシナリオと MCP を実行する

このチュートリアルでは、`v: 1` のシナリオ JSON ファイルを作成して C# から構造化された結果付きで実行し、同じアプリをディレクトリ制限付きの `graft-mcp`（`Graft.McpServer`）経由で操作します。

## 前提条件

- [最初の WPF アプリをテストする](test-your-first-wpf-app.md)で作成した計装済み WPF アプリ（`NameInput`、`GreetButton`、`GreetingText` を備えたもの）。
- `Graft.Core` を参照するテストプロジェクトまたはコンソールプロジェクト。

## 1. シナリオ JSON ファイルを書く

`greet.scenario.json` というファイルを作成します。ルートオブジェクトには `v: 1` と空でない `steps` 配列が必須です。関連する操作は `group` でまとめると、実行結果上で名前付きの論理ステップとして扱えます。

<!-- scenario-sample -->
```json
{
  "v": 1,
  "name": "Greet user",
  "description": "Launches the app, enters a name, verifies the greeting, and checks binding diagnostics.",
  "waitOptions": {
    "actionTimeoutMs": 5000,
    "expectTimeoutMs": 10000,
    "pollIntervalMs": 100
  },
  "steps": [
    {
      "action": "launch",
      "appPath": "MyApp/MyApp.csproj",
      "configuration": "GraftTest",
      "timeoutSeconds": 60,
      "environment": {
        "SAMPLE_MODE": "tutorial"
      }
    },
    {
      "action": "group",
      "name": "Submit greeting",
      "steps": [
        {
          "action": "setValue",
          "automationId": "NameInput",
          "value": "Ada",
          "redact": false
        },
        {
          "action": "invoke",
          "automationId": "GreetButton"
        },
        {
          "action": "expectName",
          "automationId": "GreetingText",
          "name": "Hello, Ada"
        }
      ]
    },
    {
      "action": "expectNoBindingErrors"
    }
  ]
}
```

`launch.environment` に `GRAFT_ENABLE`、`GRAFT_PIPE_NAME`、`GRAFT_CONNECT_TOKEN` は入れないでください。`ScenarioJson` は予約済みの Graft 環境変数と空のキーを拒否します。全 75 アクションと検証ルールは[シナリオ JSON](../reference/scenario-json.md)を参照してください。

## 2. シナリオを実行して結果ファイルを出力する

`ScenarioJson.ParseFile` で `greet.scenario.json` を読み込み、`ScenarioRunner.RunWithResultAsync` で実行します。`ScenarioRunOptions` に `ResultOutputPath` を指定すると、途中ステップが失敗しても `v: 1` の `ScenarioRunResult` JSON が保存されます。

<!-- sample: tests/Graft.Guide.Tests/Snippets/TutorialSnippets.cs#scenario-run-with-result -->
```csharp
var scenario = ScenarioJson.ParseFile(scenarioPath);
var result = await ScenarioRunner.RunWithResultAsync(
    scenario,
    new ScenarioRunOptions
    {
        AppPath = appPath,
        ResultOutputPath = resultPath,
        Environment = new Dictionary<string, string> { ["SAMPLE_MODE"] = "tutorial" },
    }
);

Console.WriteLine($"Status: {result.Status} ({result.PassedSteps}/{result.TotalSteps} passed)");
result.ThrowIfFailed();
```

`ScenarioRunOptions.Environment` は大文字小文字を区別せずに `launch.environment` を上書きします。`AppPath` を渡すと `launch.appPath` を上書きできるため、テスト実行時にプロジェクトパスを動的解決できます。

プログラムを実行すると、標準出力に `Status: passed (5/5 passed)` と表示され（`group` コンテナーはリーフステップ数に含めません）、`resultPath` にコンパクトな UTF-8 の JSON ファイルが書き出されます。

## 3. 構造化された実行結果を読み込む

CI のサマリー作成や後続チェックでは、`ScenarioRunResultJson.Deserialize` で保存済みの JSON を復元します。

<!-- sample: tests/Graft.Guide.Tests/Snippets/TutorialSnippets.cs#scenario-read-result -->
```csharp
var json = await File.ReadAllTextAsync(resultPath);
var loaded = ScenarioRunResultJson.Deserialize(json);
foreach (var step in loaded.Steps)
{
    Console.WriteLine($"{step.Action}: {step.Status} ({step.DurationMs:0.#} ms)");
}
```

このコードを実行すると、トップレベルの各ステップ（`launch`、`group`、`expectNoBindingErrors`）ごとに、ステータス `passed` と所要時間（ミリ秒）が 1 行ずつ出力されます。

## 4. `graft-mcp` をインストールしてアクセス範囲を制限する

Model Context Protocol クライアントへ stdio 経由で Graft のアクションを公開するため、`Graft.McpServer` をグローバル .NET ツールとしてインストールします。

```powershell
dotnet tool install -g Graft.McpServer
```

`PATH` が通っているか確認します。

```powershell
Get-Command graft-mcp
```

インストール済みの `graft-mcp.exe` のパスが表示されれば成功です。次に、サーバーに読み書きを許可するディレクトリを `;` 区切り（Windows）で `GRAFT_MCP_ALLOWED_ROOTS` に指定し、MCP クライアント設定へ追加します。

```json
{
  "mcpServers": {
    "graft": {
      "command": "graft-mcp",
      "env": {
        "GRAFT_MCP_ALLOWED_ROOTS": "C:\\work\\MyApp;C:\\work\\artifacts"
      }
    }
  }
}
```

`GRAFT_MCP_ALLOWED_ROOTS` が未設定の場合、`graft-mcp` はすべてのパスを現在の作業ディレクトリ配下に制限します。パス検証ルールと全 82 ツールの一覧は[MCP サーバー](../reference/mcp-server.md)を参照してください。

## 5. 対象アプリに対して MCP ツールを呼び出す

MCP クライアントから疎通確認、シナリオ実行、個別セッション操作を順に試します。

1. `graft_ping` を呼びます。`{"ok":true,"server":"Graft.McpServer"}` が返れば正常です。
2. 許可ルート内にある `greet.scenario.json` のパスを `scenarioPath` に指定し、`graft_run_scenario` を呼びます。`"ok": true` と `v: 1` の `ScenarioRunResult` フィールドを含む JSON が返ります。
3. 1 ステップずつ対話的に試す場合は、`appPath` 付きで `graft_launch` を呼び、続けて `graft_get_tree`、`graft_set_value`、`graft_invoke`、`graft_expect_name` を実行します。最後に `graft_dispose` を呼んで終了します。

`graft_launch` で開いた個別セッションが残っている間は `graft_run_scenario` を実行できません。シナリオモードへ切り替える前に、必ず `graft_dispose` を呼んでください。

## 次のステップ

次は[注釈付きドキュメントスクリーンショットを撮影する](capture-annotated-documentation-screenshots.md)に進み、SVG オーバーレイ、サイドカー JSON、マスキング焼き込み済み PNG の生成方法を学びましょう。
