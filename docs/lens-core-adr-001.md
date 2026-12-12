# ADR-001: Build the Lens.Core host on the existing HttpLens packages

- **Status:** Accepted
- **Phase:** BMAD phase 3 (architect)
- **Inputs:** [lens-core-gap-analysis.md](lens-core-gap-analysis.md)

## Context

The Lens family needs one host: `AddLens`, a shared recorder, a module registry, a `/lens` dashboard, exporters, and redaction. Today the only shared code is `Lens.Abstractions` (contracts, published as `HttpLens.Abstractions`). The `Lens.` NuGet prefix is reserved by another owner.

## Options considered

| Option | Pros | Cons |
|---|---|---|
| **A. Build on existing packages (selected)** | No new package IDs, so the `Lens.` prefix problem doesn't apply; reuses the stores, SignalR, and security gates directly; fewer packages to release | Other Lenses depend on `HttpLens.Core` and its SQLite and `Microsoft.Extensions.Http` dependencies; other Lenses' releases are tied to HttpLens versions; family-wide features get HTTP naming |
| B. New host and dashboard packages | Cleanest layering | More packages; needs new non-`Lens.` IDs; more release overhead |
| C. Status quo + contributor discovery only | Smallest change | Doesn't solve gaps 1, 2, 5, 6 or 7 |

## Decision

Put each capability in the package that already fits it. Only one new package is needed, `HttpLens.Tool`, because a .NET tool must ship as its own package.

| Package | Adds | Namespace |
|---|---|---|
| `HttpLens.Abstractions` 0.2.0 (additive) | `LensEntry`, `LensSeverity`, `ILensRecorder`, `ILensModule`, `ILensExporter`, `IRedactionPipeline`, `DefaultRedactionPipeline` | `Lens.Abstractions` |
| `HttpLens.Core` 1.4.0 | `AddLens(LensOptions)` + `ILensBuilder`, `LensStorage.InMemory/Sqlite`, `LensRecorder`, the `.lens` file format (`LensFile`), console/JSON-file/OpenTelemetry/Seq exporters with `LensExportService`, the HTTP `ILensModule`, and a bridge that copies HTTP records into the recorder | `Lens.Core`, `Lens.Core.Exporters`; `HttpLens.Core.*` unchanged |
| `HttpLens.Dashboard` 1.4.0 | `MapLens()` at `/lens`: left nav, generic entries/snapshot tab, `.lens` export, HTTP tab embedding the existing SPA | `Lens.Dashboard` |
| `HttpLens.Tool` 1.4.0 (**new**) | `dotnet lens summary/list/show/convert --to har` | `Lens.Tool` |

The Seq exporter lives in `HttpLens.Core`. It uses only `HttpClient` and CLEF, so it adds no dependencies and doesn't need a separate package.

Dependency graph:

```
HttpLens.Abstractions  ◀── JwtLens (contracts only)
        ▲
HttpLens.Core  (host, exporters, HTTP module)  ◀── HttpLens.Tool (dotnet lens)
        ▲
HttpLens.Dashboard  (/_httplens SPA + /lens shell)
        ▲
HttpLens (meta)
```

### HTTP data flow: copy records, don't replace the store

`ITrafficStore` stays the source of truth for `/_httplens`, so 1.x is unchanged. `HttpLensRecorderBridge` (a hosted service) subscribes to `ITrafficStore.OnRecordAdded` and records a `LensEntry` (module `http`) whose payload is a **redacted copy** of the record:
- header values become `[REDACTED]`
- query strings and bodies go through the shared pipeline
- the trace ID becomes the correlation ID
- 5xx responses or exceptions are recorded as Error, 4xx as Warning

Rehosting the SPA under `/lens/http` isn't possible because its `index.html` hardcodes `/_httplens`. Instead, the HTTP tab embeds `HttpLensOptions.DashboardPath` in an iframe. `MapLens()` maps that dashboard automatically if `MapHttpLensDashboard()` wasn't called. When mapped this way, it is also protected by the Lens checks (API key, IPs, policy), so `/lens` security can't be bypassed through the HTTP tab. Since 2.0, for a dashboard mapped this way, the Lens `ApiKey` or `AuthorizationPolicy` also satisfies HttpLens's "authentication required outside Development" rule. A per-application guard stops it being mapped twice.

### Discovery

Modules are registered with `TryAddEnumerable(ILensModule)`; there is no assembly scanning, which keeps it trim/AOT safe. `MapLens()` lists every `ILensModule` **plus any plain `ILensDiagnosticsContributor`**. The tab ID comes from the package ID, e.g. `JwtLens` → `jwt`. So JwtLens 0.2.0, already on NuGet, gets a tab today with no new release.

### Defaults and safety

- `LensOptions.Environments` defaults to `["Development"]`, and `"*"` allows every environment. Outside an allowed environment, or when no `IHostEnvironment` is registered, the recorder is inactive and `MapLens()` maps nothing.
- The recorder redacts `LensEntry.Data` with the shared pipeline before storing or exporting it. HTTP payloads are redacted by the bridge.
- `/lens` has its own `ApiKey`, sent in the `X-Lens-Key` header. Only the SignalR hub accepts `?key=`, and the static shell needs no key, `AllowedIpRanges` and `AuthorizationPolicy` on `LensOptions`. The `/_httplens` gates in `HttpLensOptions` are unchanged.
- Exporters run on a bounded background channel. When the channel is full, new entries are dropped and counted. A failing exporter never affects the app or the other exporters.

## Migration

1. **1.4 (additive):** `AddHttpLens()` also calls `AddLens()` and registers the HTTP module and bridge. Everything under `/_httplens` behaves exactly as before. The only new opt-in for legacy behavior is `HttpLensOptions.FullyRedactSensitiveHeaders`, which applies `[REDACTED]` masking in `/_httplens`.
2. **JwtLens 0.3:** implement `ILensModule` and write `LensEntry`s through an optional `ILensRecorder`. This depends on `HttpLens.Abstractions` 0.2.0 being published first.
3. **2.0:** make `[REDACTED]` masking and the Development-only default the defaults for `/_httplens` too.

## Consequences

- "Install JwtLens and a tab appears" works now with `HttpLens` 1.4 and the JwtLens 0.2.0 already on NuGet (snapshot cards). JwtLens 0.3 adds an entries list.
- Every Lens's release cadence is tied to `HttpLens.Abstractions`, which is acceptable because that package only takes additive changes within a major version.
- If many Lenses later complain about the HTTP naming or the dependency weight, the host can move to new packages (Option B) with type forwarding. The `Lens.Core` and `Lens.Dashboard` namespaces are chosen so that move won't break source code.
