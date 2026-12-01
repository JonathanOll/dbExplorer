using System.Text.Json.Serialization;

namespace DbExplorer.Core.Updates;

// Source-generated like the other start-up files (Config/StartupJsonContexts.cs): the changelog is read right after
// first paint and reflection-built metadata would cost JIT time for a file that is parsed once.
[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(List<ChangelogRelease?>))]
internal partial class ChangelogJsonContext : JsonSerializerContext;
