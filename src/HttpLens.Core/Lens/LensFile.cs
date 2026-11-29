using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Lens.Abstractions;

namespace Lens.Core;

/// <summary>
/// The <c>.lens</c> file format: UTF-8 newline-delimited JSON. The first line is a <see cref="LensFileHeader"/>;
/// every following line is a <see cref="LensEntry"/>.
/// </summary>
public static class LensFile
{
    /// <summary>Current format version.</summary>
    public const int FormatVersion = 1;

    /// <summary>Recommended file extension.</summary>
    public const string Extension = ".lens";

    /// <summary>JSON options used for entries and headers.</summary>
    public static JsonSerializerOptions JsonOptions { get; } = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>Creates a header describing the producing application.</summary>
    public static LensFileHeader CreateHeader() => new()
    {
        Format = "lens",
        Version = FormatVersion,
        Created = DateTimeOffset.UtcNow,
        Producer = $"HttpLens.Core {typeof(LensFile).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0]}".TrimEnd()
    };

    /// <summary>Serializes an entry to a single JSON line.</summary>
    public static string SerializeEntry(LensEntry entry) => JsonSerializer.Serialize(entry, JsonOptions);

    /// <summary>Deserializes an entry; <see cref="LensEntry.Payload"/> becomes a <see cref="JsonElement"/>.</summary>
    public static LensEntry? DeserializeEntry(string json) => JsonSerializer.Deserialize<LensEntry>(json, JsonOptions);

    /// <summary>Writes a complete <c>.lens</c> document (header + entries).</summary>
    public static async Task WriteAsync(Stream stream, IEnumerable<LensEntry> entries, CancellationToken cancellationToken = default)
    {
        await using var writer = new StreamWriter(stream, leaveOpen: true);
        await writer.WriteLineAsync(JsonSerializer.Serialize(CreateHeader(), JsonOptions).AsMemory(), cancellationToken);
        foreach (var entry in entries)
            await writer.WriteLineAsync(SerializeEntry(entry).AsMemory(), cancellationToken);
    }

    /// <summary>Reads a <c>.lens</c> file.</summary>
    /// <exception cref="InvalidDataException">The file is not a valid <c>.lens</c> document.</exception>
    public static async Task<(LensFileHeader Header, List<LensEntry> Entries)> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        LensFileHeader? header = null;
        var entries = new List<LensEntry>();
        var lineNumber = 0;

        await foreach (var line in File.ReadLinesAsync(path, cancellationToken))
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line))
                continue;

            try
            {
                if (header is null)
                {
                    header = JsonSerializer.Deserialize<LensFileHeader>(line, JsonOptions);
                    if (header?.Format != "lens")
                        throw new InvalidDataException($"{path} is not a .lens file (missing header).");
                    continue;
                }

                var entry = DeserializeEntry(line);
                if (entry is not null)
                    entries.Add(entry);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"{path}:{lineNumber}: invalid JSON ({ex.Message}).", ex);
            }
        }

        return (header ?? throw new InvalidDataException($"{path} is empty."), entries);
    }
}

/// <summary>First line of a <c>.lens</c> file.</summary>
public sealed class LensFileHeader
{
    /// <summary>Always <c>"lens"</c>.</summary>
    public string Format { get; init; } = "lens";

    /// <summary>Format version.</summary>
    public int Version { get; init; }

    /// <summary>When the file was created.</summary>
    public DateTimeOffset Created { get; init; }

    /// <summary>Producing library and version.</summary>
    public string? Producer { get; init; }
}
