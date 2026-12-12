# HttpLens.Abstractions

Shared contracts for the Lens family for .NET.

> **Most application developers should install a product package such as [`HttpLens`](https://www.nuget.org/packages/HttpLens) or `JwtLens`, not `HttpLens.Abstractions` directly.** Install this package when you are building a Lens-family producer, consumer, or integration that needs the shared contract types.

## Installation

```shell
dotnet add package HttpLens.Abstractions
```

## What's Inside

| Type | Purpose |
|---|---|
| `ILensDiagnosticsContributor` | Shared contract for packages that publish diagnostics into a Lens dashboard or host |
| `ILensModule` | (0.2.0) A diagnostics contributor that gets its own tab in the unified `/lens` dashboard: id, icon, order, optional dashboard URL |
| `ILensRecorder` / `LensEntry` | (0.2.0) The shared store every Lens writes to: a common entry envelope with module, kind, summary, severity, duration, correlation ID, data and payload |
| `ILensExporter` | (0.2.0) A sink that receives recorded entries in batches (console, `.lens` file, OpenTelemetry, Seq, custom) |
| `IRedactionPipeline` / `DefaultRedactionPipeline` | (0.2.0) The shared `[REDACTED]` policy for keys, headers, query strings, and form/JSON bodies |
| `LensDiagnosticsSnapshot` | Standard snapshot payload for package diagnostics: key-value `Data`, `EventCount`, and optional structured `Sections` (0.2+) |
| `LensSection` | A titled table (`Title`, `Columns`, `Rows`) inside a snapshot; values must already be redacted (0.2+) |
| `LensPackageMetadata` | Shared package identity and display metadata, including an optional relative `DetailsPath` to the package's own detail page or API (0.2+) |
| `IRedactor` / `DefaultRedactor` | Shared redaction abstraction and default implementation |
| `EnvironmentGuard` | Shared environment matching helper |

## Compatibility

- `HttpLens.Abstractions` (namespace `Lens.Abstractions`) is the shared package boundary for Lens-family producers and consumers.
- While it remains in the HttpLens monorepo, package metadata and releases follow the same tag-based workflow as the other published packages.
- Contract changes are versioned conservatively: additive changes stay within the current major version, while breaking contract changes require a major version bump and coordinated downstream updates.

For family-wide architecture and package conventions, see the [Lens family architecture](https://github.com/AnilOptimizely/HttpLens/blob/main/docs/lens-family-architecture.md).
