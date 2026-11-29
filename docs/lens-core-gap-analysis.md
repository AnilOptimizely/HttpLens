# Lens.Core gap analysis

> BMAD phases 1–2 (project context + analyst). Baseline: `AnilOptimizely/HttpLens@9dbd709`, `AnilOptimizely/JwtLens@a756339`.
> Decision: [lens-core-adr-001.md](lens-core-adr-001.md) · Backlog: [lens-core-backlog.md](lens-core-backlog.md)
>
> **Status (HttpLens 1.4):** gaps 1–7 are addressed on the HttpLens side. See the backlog for status and the remaining JwtLens 0.3 follow-up. The rest of this document describes the baseline before 1.4.

## 1. Project context

| Package (NuGet ID) | Repo | Role | Depends on |
|---|---|---|---|
| `HttpLens.Core` 1.3.0 | HttpLens | Outbound HttpClient capture, stores, HAR/cURL/C# exporters | Microsoft.Extensions.*, Microsoft.Data.Sqlite |
| `HttpLens.Dashboard` 1.3.0 | HttpLens | Embedded SPA + JSON API + SignalR hub | HttpLens.Core |
| `HttpLens` 1.3.0 | HttpLens | Meta-package | HttpLens.Dashboard |
| `HttpLens.Abstractions` 0.1.0 (namespace `Lens.Abstractions`) | HttpLens | Shared contracts: `IRedactor`, `ILensDiagnosticsContributor`, `LensPackageMetadata`, `LensDiagnosticsSnapshot`, `EnvironmentGuard` | Hosting.Abstractions |
| `JwtLens` 0.2.0 | JwtLens | Inbound middleware + outbound handler, JWT decode/analysis, own store | HttpLens.Abstractions |

Key observations:

- **`HttpLens.Core` does not reference `Lens.Abstractions` at all.** It has its own environment gating (`src/HttpLens.Core/Extensions/ServiceCollectionExtensions.cs:67-83`) and its own masking (`Interceptors/SensitiveHeaderMasker.cs`). Only JwtLens uses the shared contracts.
- **The two Lenses don't share any runtime infrastructure.** Each has its own options, `Add*` method, environment check, store, and redaction.
- **The dashboard is HTTP-only.** It's mounted at `/_httplens` (`HttpLens.Dashboard/Extensions/EndpointRouteBuilderExtensions.cs:24-26`), and the API exposes only `/traffic*` routes (`Api/TrafficApiEndpoints.cs:36-88`). Nothing resolves `ILensDiagnosticsContributor`, and the SPA bundle has no tab or nav concept. The architecture doc lists contributor discovery as unfinished follow-ups #5 and #6 (`docs/lens-family-architecture.md:216-217`).
- **JwtLens has no HTTP surface.** Its data is reachable only through DI (`IJwtEventStore`, `JwtLensDiagnosticsContributor`). As a result, installing JwtLens today shows nothing in any dashboard.
- **Naming constraint:** the `Lens.` NuGet ID prefix is reserved by another owner (`docs/package-id-decisions.md`). A package literally called `Lens.Core` can't be published.

## 2. Gap matrix

Legend: ✅ Present · 🟡 Partial · ❌ Missing

| # | Capability | Status | Evidence | Gap |
|---|---|---|---|---|
| 1a | Single `AddLens(options => …)` call that registers every installed Lens | ❌ | Only `AddHttpLens` (`HttpLens.Core/Extensions/ServiceCollectionExtensions.cs:21`) and `AddJwtLens` (`JwtLens/Extensions/ServiceCollectionExtensions.cs:22`) exist | No host entry point and no module registry |
| 1b | `options.DashboardPath` (shared) | 🟡 | `HttpLensOptions.DashboardPath = "/_httplens"` (`HttpLensOptions.cs:13`); `MapHttpLensDashboard(path)` ignores the option and takes a parameter (`EndpointRouteBuilderExtensions.cs:24-26`) | HTTP-only; the option and the mapped path can disagree |
| 1c | `options.Environments`, Development-only by default | 🟡 | `EnvironmentGuard` defaults to `["Development"]` (`Lens.Abstractions/EnvironmentGuard.cs:14`), but both Lenses default `AllowedEnvironments = []`, which means **all environments** (`HttpLensOptions.cs:48`, `JwtLensOptions.cs:67`). Gating applies only through the `IHostEnvironment` overload | Contradicts the family's "Development only / silent in production" rule (`lens-family-architecture.md:105-110`); HttpLens.Core duplicates the logic |
| 1d | `options.Storage = LensStorage.InMemory(maxEntries)` | ❌ | Each Lens configures its own: `MaxStoredRecords=500` / `EnableSqlitePersistence` (HttpLens), `MaxStoredEvents=200` (JwtLens) | No shared storage option or factory |
| 2 | `ILensRecorder`: unified ring buffer / SQLite store | 🟡 | Ring buffer (`InMemoryTrafficStore.cs:8-31`) and SQLite with schema versioning and trimming (`SqliteTrafficStore.cs:190-261`), but both are typed to `HttpTrafficRecord` via `ITrafficStore`. JwtLens has a separate `IJwtEventStore` with in-memory storage only | The building blocks exist but are HTTP-typed. No common entry envelope, no shared store, no SQLite for JWT |
| 3 | `ILensModule` (name, icon, tab, exporter) | 🟡 | `ILensDiagnosticsContributor` + `LensPackageMetadata(PackageId, DisplayName, Description, Version)` (`Lens.Abstractions/*`). JwtLens implements it; HttpLens doesn't | No icon, tab route, API endpoints, UI asset, or exporter hooks. The snapshot is a flat `Dictionary<string,string>` summary, not an event stream |
| 4 | Shared `/lens` dashboard with left nav and tabs that appear automatically | ❌ | SPA is HTTP-only (`wwwroot/js/httplens.bundle.js`, no nav or tab code). No code resolves `IEnumerable<ILensDiagnosticsContributor>` | Biggest gap, and the main "sticky" experience the plan depends on |
| 5 | Shared exporters (OpenTelemetry, JSON file, Seq, console) | ❌ | Only per-record "copy as" exporters: cURL, C#, HAR (`HttpLens.Core/Export/*`, `TrafficApiEndpoints.cs:72-88`). No ActivitySource, Meter, OTel, Seq, or console sink in either repo | No `ILensExporter` contract and no sink pipeline. HAR stays an HTTP-specific exporter |
| 6 | Shared redaction pipeline across all Lenses | 🟡 | `IRedactor`/`DefaultRedactor` exist, and JwtLens uses them for claims (`JwtEventBuilder.cs:48,85-87`). HttpLens ignores them and uses `SensitiveHeaderMasker`, which keeps the first and last 4 characters (`SensitiveHeaderMasker.cs:34-39`), contradicting the family's `[REDACTED]` rule (`lens-family-architecture.md:101`). Bodies, query strings, and cookies in HTTP traffic aren't redacted (`BodyCapture.cs`). JwtLens stores `RawToken` (truncated) and `Subject` unredacted, and `Subject` reaches the contributor snapshot (`JwtLensDiagnosticsContributor.cs:52`) | Two policies; no central pipeline applied before storage or export; the same secret can be visible in one Lens but not another |
| 7 | `dotnet lens` global tool for `.lens` files | ❌ | No `PackAsTool`/`ToolCommandName` in either repo; no `.lens` format | Requires the shared envelope (#2) and file exporter (#5) first |

### Summary

`HttpLens.Core` **does not** yet account for these gaps. It's a mature single-domain HTTP package. The family plumbing that exists today (`Lens.Abstractions`) is a minimal contract set that only JwtLens consumes, and nothing on the dashboard side consumes it. Reusable assets: the ring-buffer and SQLite store implementations, SignalR live updates, dashboard security gates (API key, IP allowlist, auth policy, enabled guard), and the `EnvironmentGuard`/`IRedactor` contracts.

### Additional risks found

- **Unsafe default:** both Lenses run in all environments unless configured otherwise.
- **Inconsistent masking:** HTTP shows partial secrets, JWT shows `[REDACTED]`.
- **nuget.org naming constraint:** shared packages need a package ID that doesn't start with `Lens.`, so building on the existing `HttpLens.*` IDs avoids the problem.
- **Security options are HTTP-specific** (`HttpLensOptions.ApiKey`, `AllowedIpRanges`, `AuthorizationPolicy`). A shared dashboard needs them at host level.
