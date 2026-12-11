using System.Text.Json.Serialization;
using Beam.Core.Diagnostics;
using Beam.Core.History;
using Beam.Core.Settings;

namespace Beam.Core.Serialization;

/// <summary>Trim-safe JSON metadata for persisted documents.</summary>
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(BeamSettings))]
[JsonSerializable(typeof(HistoryIndex))]
[JsonSerializable(typeof(CrashReport))]
public sealed partial class BeamJsonContext : JsonSerializerContext
{
}
