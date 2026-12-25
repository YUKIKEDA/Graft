using System.Text.Json;
using System.Text.Json.Serialization;

namespace SampleApp.Core.Models;

public static class SolverJsonOptions
{
    public static JsonSerializerOptions Default { get; } =
        new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        };
}
