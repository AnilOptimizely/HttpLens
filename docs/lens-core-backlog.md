# Lens.Core backlog

> BMAD phase 4 (PM). Priority goal: **install JwtLens and a new tab appears in `/lens`.** See [ADR-001](lens-core-adr-001.md).
> Status: ✅ done in HttpLens 1.4 · ⏳ follow-up

## Epic 1: Contracts (`HttpLens.Abstractions` 0.2.0, additive)

- ✅ **S1.1** `LensEntry`, `LensSeverity`, `ILensRecorder`, `ILensModule`, `ILensExporter`, `IRedactionPipeline`, `DefaultRedactionPipeline` (headers, query strings, form bodies, JSON bodies).

## Epic 2: Host in `HttpLens.Core`

- ✅ **S2.1** `AddLens(Action<LensOptions>)`: `DashboardPath="/lens"`, `Environments=["Development"]`, `Storage`. Idempotent; doesn't enable HttpClient capture on its own.
- ✅ **S2.2** `LensStorage.InMemory(maxEntries)`: one ring buffer per module, newest first, `EntryRecorded` event.
- ✅ **S2.3** `LensStorage.Sqlite(path, maxEntries)`: a separate `LensEntries` table with per-module eviction.
- ✅ **S2.4** The recorder redacts entry data with the shared pipeline; the HTTP bridge redacts headers, URLs and bodies.
- ✅ **S2.5** `AddHttpLens()` also registers the host, the `http` module and `HttpLensRecorderBridge`. All existing tests pass unchanged.
- ✅ **S2.6** Opt-in `HttpLensOptions.FullyRedactSensitiveHeaders` for `/_httplens`.

## Epic 3: Unified dashboard in `HttpLens.Dashboard`

- ✅ **S3.1** `MapLens()`: left nav, `/lens/api/modules`, `/modules/{id}/entries`, `/entries/{id}`, `/export`, and `/lens` gated by environment, API key, IP allowlist and authorization policy.
- ✅ **S3.2** Generic tab: snapshot cards plus an entries table and detail view. Plain `ILensDiagnosticsContributor`s (JwtLens 0.2.0) also get a tab.
- ✅ **S3.3** HTTP tab embeds the existing SPA; `MapLens()` maps `/_httplens` automatically.
- ⏳ **S3.4** Live push for `/lens` over SignalR (it currently polls every 3 seconds).

## Epic 4: JwtLens adoption (JwtLens repo)

- ⏳ **S4.1** JwtLens 0.3: implement `ILensModule` (`jwt`, 🔑) and record `LensEntry`s through an optional `ILensRecorder`, never including the raw token. **Blocked on** publishing `HttpLens.Abstractions` 0.2.0.
- ⏳ **S4.2** Custom JWT view (claim diffs, expiry) and JWT↔HTTP correlation by trace ID.

## Epic 5: Exporters (`HttpLens.Core`)

- ✅ **S5.1** Console and `.lens` NDJSON file exporters on a bounded background channel; exporter failures are isolated.
- ✅ **S5.2** OpenTelemetry: `ActivitySource`/`Meter` named `Lens` (BCL only).
- ✅ **S5.3** Seq: CLEF to `/api/events/raw?clef`. Its own requests are excluded from HttpLens capture.

## Epic 6: `dotnet lens` tool

- ✅ **S6.1** `.lens` format: a header line `{"format":"lens","version":1,…}` followed by `LensEntry` NDJSON (`LensFile`).
- ✅ **S6.2** `HttpLens.Tool` (`dotnet lens`): `summary`, `list`, `show`, `convert --to har`.

## Epic 7: Docs

- ✅ **S7.1** README, CHANGELOG, `package-id-decisions.md`, sample.
