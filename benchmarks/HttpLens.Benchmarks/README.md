# HttpLens.Benchmarks

BenchmarkDotNet suite measuring the per-request overhead of `HttpLensDelegatingHandler` against an
in-memory inner handler (no network I/O), so results isolate capture cost:

| Benchmark | What it measures |
|---|---|
| No HttpLens handler | Baseline `HttpMessageInvoker` round trip |
| Capture disabled | Handler attached with `IsEnabled = false` (pass-through) |
| Capture enabled, bodies off | Headers, timing and redacted URL captured; `CaptureRequestBody`/`CaptureResponseBody = false` |
| Capture enabled, bodies on | Full capture, including JSON body redaction |

Run (Release is required):

```bash
dotnet run -c Release --project benchmarks/HttpLens.Benchmarks -- --filter '*'
```
