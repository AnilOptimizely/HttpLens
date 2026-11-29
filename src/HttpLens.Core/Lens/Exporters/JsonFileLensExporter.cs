using System.Text;
using System.Text.Json;
using Lens.Abstractions;

namespace Lens.Core.Exporters;

/// <summary>Appends entries to a <c>.lens</c> NDJSON file, writing the header when the file is new.</summary>
public sealed class JsonFileLensExporter : ILensExporter
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Creates the exporter.</summary>
    /// <param name="path">Target file path.</param>
    public JsonFileLensExporter(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Path = System.IO.Path.GetFullPath(path);
    }

    /// <summary>Full path of the output file.</summary>
    public string Path { get; }

    /// <inheritdoc />
    public string Name => "json-file";

    /// <inheritdoc />
    public async Task ExportAsync(IReadOnlyList<LensEntry> entries, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var directory = System.IO.Path.GetDirectoryName(Path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var isNew = !File.Exists(Path) || new FileInfo(Path).Length == 0;
            var builder = new StringBuilder();
            if (isNew)
                builder.AppendLine(JsonSerializer.Serialize(LensFile.CreateHeader(), LensFile.JsonOptions));
            foreach (var entry in entries)
                builder.AppendLine(LensFile.SerializeEntry(entry));

            await File.AppendAllTextAsync(Path, builder.ToString(), cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }
}
