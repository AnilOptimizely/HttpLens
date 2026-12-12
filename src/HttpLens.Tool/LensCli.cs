using System.Globalization;
using System.Text.Json;
using HttpLens.Core.Export;
using HttpLens.Core.Models;
using Lens.Abstractions;
using Lens.Core;

namespace Lens.Tool;

/// <summary>Command-line entry point for <c>dotnet lens</c>.</summary>
internal static class LensCli
{
    private const string Usage = """
        dotnet lens — analyse .lens files exported by the Lens family.

        Usage:
          dotnet lens summary <file.lens>
          dotnet lens list <file.lens> [--module <id>] [--take <n>]
          dotnet lens show <file.lens> <entry-id>
          dotnet lens convert <file.lens> --to har [-o <output.har>]
        """;

    public static async Task<int> RunAsync(string[] args, TextWriter stdout, TextWriter stderr)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            await stdout.WriteLineAsync(Usage);
            return args.Length == 0 ? 1 : 0;
        }

        if (args.Length < 2)
        {
            await stderr.WriteLineAsync("Missing <file.lens> argument.\n\n" + Usage);
            return 1;
        }

        var command = args[0];
        var options = ParseOptions(args.Skip(2).ToArray(), out var positional);

        List<LensEntry> entries;
        try
        {
            (_, entries) = await LensFile.ReadAsync(args[1]);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            await stderr.WriteLineAsync($"Cannot read '{args[1]}': {ex.Message}");
            return 2;
        }

        switch (command)
        {
            case "summary":
                await WriteSummaryAsync(entries, stdout);
                return 0;

            case "list":
                var take = options.TryGetValue("take", out var t) && int.TryParse(t, out var n) ? n : 50;
                var filtered = options.TryGetValue("module", out var module)
                    ? entries.Where(e => string.Equals(e.Module, module, StringComparison.OrdinalIgnoreCase))
                    : entries;
                foreach (var entry in filtered.OrderByDescending(e => e.Timestamp).Take(take))
                    await stdout.WriteLineAsync($"{entry.Id}  {entry.Timestamp.ToString("u", CultureInfo.InvariantCulture)}  {entry.Module,-8} {entry.Severity,-7} {entry.Summary}");
                return 0;

            case "show":
                if (positional.Count == 0 || !Guid.TryParse(positional[0], out var id))
                {
                    await stderr.WriteLineAsync("Usage: dotnet lens show <file.lens> <entry-id>");
                    return 1;
                }

                var match = entries.FirstOrDefault(e => e.Id == id);
                if (match is null)
                {
                    await stderr.WriteLineAsync($"Entry {id} not found.");
                    return 3;
                }

                await stdout.WriteLineAsync(JsonSerializer.Serialize(match, new JsonSerializerOptions(LensFile.JsonOptions) { WriteIndented = true }));
                return 0;

            case "convert":
                if (!options.TryGetValue("to", out var format) || !string.Equals(format, "har", StringComparison.OrdinalIgnoreCase))
                {
                    await stderr.WriteLineAsync("Only '--to har' is supported.");
                    return 1;
                }

                var har = HarExporter.Export(ToHttpRecords(entries));
                if (options.TryGetValue("o", out var output) || options.TryGetValue("output", out output))
                {
                    await File.WriteAllTextAsync(output, har);
                    await stdout.WriteLineAsync($"Wrote {output}");
                }
                else
                {
                    await stdout.WriteLineAsync(har);
                }

                return 0;

            default:
                await stderr.WriteLineAsync($"Unknown command '{command}'.\n\n" + Usage);
                return 1;
        }
    }

    internal static List<HttpTrafficRecord> ToHttpRecords(IEnumerable<LensEntry> entries)
    {
        var records = new List<HttpTrafficRecord>();
        foreach (var entry in entries.Where(e => e.Module == "http").OrderBy(e => e.Timestamp))
        {
            if (entry.Payload is JsonElement { ValueKind: JsonValueKind.Object } payload &&
                payload.Deserialize<HttpTrafficRecord>(LensFile.JsonOptions) is { } record)
            {
                records.Add(record);
            }
        }

        return records;
    }

    private static async Task WriteSummaryAsync(IReadOnlyList<LensEntry> entries, TextWriter stdout)
    {
        if (entries.Count == 0)
        {
            await stdout.WriteLineAsync("No entries.");
            return;
        }

        var first = entries.Min(e => e.Timestamp).ToString("u", CultureInfo.InvariantCulture);
        var last = entries.Max(e => e.Timestamp).ToString("u", CultureInfo.InvariantCulture);
        await stdout.WriteLineAsync($"{entries.Count} entries  {first} → {last}");
        await stdout.WriteLineAsync();
        await stdout.WriteLineAsync($"{"Module",-10}{"Entries",8}{"Warn",8}{"Error",8}{"Avg ms",10}");
        foreach (var group in entries.GroupBy(e => e.Module).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            var durations = group.Where(e => e.Duration.HasValue).Select(e => e.Duration!.Value.TotalMilliseconds).ToList();
            var avg = durations.Count > 0 ? durations.Average().ToString("0", CultureInfo.InvariantCulture) : "-";
            await stdout.WriteLineAsync(
                $"{group.Key,-10}{group.Count(),8}{group.Count(e => e.Severity == LensSeverity.Warning),8}{group.Count(e => e.Severity == LensSeverity.Error),8}{avg,10}");
        }
    }

    private static Dictionary<string, string> ParseOptions(string[] args, out List<string> positional)
    {
        var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        positional = [];
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i].StartsWith('-') && i + 1 < args.Length)
                options[args[i].TrimStart('-')] = args[++i];
            else
                positional.Add(args[i]);
        }

        return options;
    }
}
