using System.Text.Json;

namespace Shared;

public static class ConfigLoader
{
    public static AssignmentConfig Load(string path)
    {
        string json = File.ReadAllText(path);

        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        };

        return JsonSerializer.Deserialize<AssignmentConfig>(json, options)
            ?? throw new InvalidOperationException("Invalid configuration.");
    }
}
