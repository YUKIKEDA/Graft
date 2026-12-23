# Third-Party Notices

This file lists direct NuGet dependencies declared in [`Directory.Packages.props`](Directory.Packages.props). License identifiers, copyright statements, and URLs come from each package's `.nuspec` metadata or bundled license file. Transitive dependencies are governed by their own licenses distributed via NuGet.

## Shipped libraries and tools

| Package | Version | License | Copyright / Authors | Project / Repository | Used by |
| --- | --- | --- | --- | --- | --- |
| `Lib.Harmony` | `2.4.3` | MIT | Copyright (c) 2017 Andreas Pardeike (`LICENSE` in package) | https://github.com/pardeike/Harmony | `Graft.Instrumentation.Wpf` (`PrivateAssets="all"`, bundled under `grafttest/`) |
| `Microsoft.Extensions.Hosting` | `8.0.1` | MIT | Copyright (c) Microsoft Corporation. All rights reserved. | https://github.com/dotnet/runtime | `Graft.McpServer` |
| `ModelContextProtocol` | `2.2.0` | Apache-2.0 | Copyright (c) Model Context Protocol a Series of LF Projects, LLC. | https://github.com/modelcontextprotocol/csharp-sdk | `Graft.McpServer` |
| `SkiaSharp` | `3.119.4` | MIT | Copyright (c) Microsoft Corporation. All rights reserved. | https://go.microsoft.com/fwlink/?linkid=868515 | `Graft.Docs.Skia` |
| `SkiaSharp.NativeAssets.Linux` | `3.119.4` | MIT | Copyright (c) Microsoft Corporation. All rights reserved. | https://go.microsoft.com/fwlink/?linkid=868515 | `Graft.Docs.Skia` |
| `SkiaSharp.NativeAssets.Win32` | `3.119.4` | MIT | Copyright (c) Microsoft Corporation. All rights reserved. | https://go.microsoft.com/fwlink/?linkid=868515 | `Graft.Docs.Skia` |
| `xunit.extensibility.core` | `2.9.3` | Apache-2.0 | Copyright (C) .NET Foundation | https://github.com/xunit/xunit | `Graft.TestUtilities` |

## Build-time analyzers (`PrivateAssets="all"`)

| Package | Version | License | Copyright / Authors | Project / Repository | Used by |
| --- | --- | --- | --- | --- | --- |
| `Microsoft.CodeAnalysis.Analyzers` | `3.3.4` | MIT | Copyright (c) Microsoft Corporation. All rights reserved. | https://github.com/dotnet/roslyn-analyzers | `Graft.Instrumentation.Analyzer` |
| `Microsoft.CodeAnalysis.CSharp` | `4.8.0` | MIT | Copyright (c) Microsoft Corporation. All rights reserved. | https://github.com/dotnet/roslyn | `Graft.Instrumentation.Analyzer` |
| `StyleCop.Analyzers` | `1.2.0-beta.556` | MIT | Copyright 2015 Tunnel Vision Laboratories, LLC | https://github.com/DotNetAnalyzers/StyleCopAnalyzers | `Directory.Build.props` |

## Test and sample-app dependencies (not shipped in NuGet packages)

| Package | Version | License | Copyright / Authors | Project / Repository |
| --- | --- | --- | --- | --- |
| `coverlet.collector` | `10.0.1` | MIT | (c) 2018 Toni Solarin-Sodara | https://github.com/coverlet-coverage/coverlet |
| `FlaUI.UIA3` | `5.0.0` | MIT | Copyright (c) 2016-2024 (Roemer; `LICENSE.txt` in package) | https://github.com/FlaUI/FlaUI |
| `Microsoft.CodeAnalysis.CSharp.Analyzer.Testing.XUnit` | `1.1.2` | MIT | Copyright (c) Microsoft Corporation. All rights reserved. | https://github.com/dotnet/roslyn-sdk |
| `Microsoft.CodeAnalysis.CSharp.Workspaces` | `4.8.0` | MIT | Copyright (c) Microsoft Corporation. All rights reserved. | https://github.com/dotnet/roslyn |
| `Microsoft.Extensions.DependencyInjection` | `10.0.12` | MIT | Copyright (c) Microsoft Corporation. All rights reserved. | https://github.com/dotnet/dotnet |
| `Microsoft.NET.Test.Sdk` | `18.10.0` | MIT | Copyright (c) Microsoft Corporation. All rights reserved. | https://github.com/microsoft/vstest |
| `Microsoft.Xaml.Behaviors.Wpf` | `1.1.161` | MIT | Copyright (c) Microsoft Corporation. All rights reserved. | https://github.com/Microsoft/XamlBehaviorsWpf |
| `ObservableCollections` | `3.3.4` | MIT | Copyright (c) Cysharp, Inc. | https://github.com/Cysharp/ObservableCollections |
| `R3` | `1.3.1` | MIT | Copyright (c) Cysharp, Inc. | https://github.com/Cysharp/R3 |
| `R3Extensions.WPF` | `1.3.1` | MIT | Copyright (c) Cysharp, Inc. | https://github.com/Cysharp/R3 |
| `xunit` | `2.9.3` | Apache-2.0 | Copyright (C) .NET Foundation | https://github.com/xunit/xunit |
| `xunit.runner.visualstudio` | `2.8.2` | Apache-2.0 | Copyright (C) .NET Foundation | https://github.com/xunit/visualstudio.xunit |
| `Xunit.StaFact` | `1.2.69` | MS-PL | Copyright (c) Andrew Arnott. All rights reserved. | https://github.com/AArnott/Xunit.StaFact |
