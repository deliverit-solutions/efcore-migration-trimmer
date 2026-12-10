using System.Text.Json.Serialization;
using MigrationTrimmer.Sql;

namespace MigrationTrimmer;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(HarnessIndex))]
[JsonSerializable(typeof(string))]
internal sealed partial class TrimmerJson : JsonSerializerContext;
