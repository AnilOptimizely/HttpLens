# HttpLens.Tool — `dotnet lens`

Offline analysis of `.lens` files exported by the Lens family (HttpLens, JwtLens, …).

```bash
dotnet tool install -g HttpLens.Tool
dotnet lens summary diagnostics.lens
dotnet lens list diagnostics.lens --module http --take 20
dotnet lens show diagnostics.lens <entry-id>
dotnet lens convert diagnostics.lens --to har -o traffic.har
```

`.lens` files come from the `/lens` dashboard's **Export .lens** button (`GET /lens/api/export`) or from
`AddLens().AddJsonFileExporter("diagnostics.lens")`. The format is NDJSON: a header line followed by one
`LensEntry` per line. All data is already redacted by the shared Lens redaction pipeline.
