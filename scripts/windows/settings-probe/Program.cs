using System.Text.Json;
using Windows.Storage;

// SettingsProbe <result.json> [seed.json]: writes the seed's strings and yes/no values into the
// package's settings, then writes every setting to the result file.
var result = new SortedDictionary<string, string>();
try
{
    var values = ApplicationData.Current.LocalSettings.Values;
    if (args.Length > 1)
    {
        using var seed = JsonDocument.Parse(File.ReadAllText(args[1]));
        foreach (var item in seed.RootElement.EnumerateObject())
            values[item.Name] = item.Value.ValueKind == JsonValueKind.String ? item.Value.GetString() : item.Value.GetBoolean();
    }
    foreach (var item in values) result[item.Key] = $"{item.Value?.GetType().Name}:{item.Value}";
}
catch (Exception exception)
{
    result["error"] = exception.ToString();
}
File.WriteAllText(args[0] + ".tmp", JsonSerializer.Serialize(result));
File.Move(args[0] + ".tmp", args[0]);
