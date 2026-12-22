namespace RetakeV4.Adapters;

// Spawns saved by the editor live next to the configs, so an update of the plugin folder never overwrites them.
// A map saved there replaces the shipped file of the same name.
public sealed record SpawnDirectories(string Custom, string Shipped)
{
    public static SpawnDirectories Of(string moduleDirectory) => new(
        Path.GetFullPath(Path.Combine(moduleDirectory, "..", "..", "configs", "plugins", "RetakeV4", "spawns")),
        Path.Combine(moduleDirectory, "spawns"));

    public IReadOnlyList<string> Maps() =>
        new[] { Custom, Shipped }
            .Where(Directory.Exists)
            .SelectMany(directory => Directory.GetFiles(directory, "*.json"))
            .Select(Path.GetFileNameWithoutExtension)
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
}
