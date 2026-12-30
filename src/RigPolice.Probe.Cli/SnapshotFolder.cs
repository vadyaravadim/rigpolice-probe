using System.Text.RegularExpressions;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Cli;

/// <summary>A folder with saved snapshots. An AI client can read and save them only here.</summary>
internal sealed partial class SnapshotFolder(string path)
{
    public static SnapshotFolder OpenDefault() => new(Directory.CreateDirectory(ProbeHome.Snapshots).FullName);

    /// <summary>Snapshots with their names, newest first. Other JSON files are skipped.</summary>
    public IEnumerable<(string Name, Snapshot Snapshot)> ReadAll()
    {
        foreach (var file in new DirectoryInfo(path).EnumerateFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc))
        {
            Snapshot snapshot;
            try
            {
                snapshot = Snapshot.Load(file.FullName);
            }
            catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                continue;
            }

            yield return (Path.GetFileNameWithoutExtension(file.Name), snapshot);
        }
    }

    public string FindLast() => ReadAll().Select(s => Path.Combine(path, s.Name + ".json")).FirstOrDefault()
        ?? throw new InvalidDataException($"There are no snapshots in {path}. Run rigprobe snapshot first.");

    public (string Before, string After) FindLastTwo() => ReadAll().Take(2).Select(s => Path.Combine(path, s.Name + ".json")).ToList() is [var after, var before]
        ? (before, after)
        : throw new InvalidDataException($"There are fewer than two snapshots in {path}. Run rigprobe snapshot before and after a change.");

    /// <exception cref="FileNotFoundException">The folder has no snapshot with this name.</exception>
    public Snapshot Load(string name)
    {
        var file = GetFile(name);
        if (!File.Exists(file))
            throw new FileNotFoundException($"There is no snapshot \"{name}\".");

        return Snapshot.Load(file);
    }

    /// <summary>Checks the name before a long measurement. An existing snapshot is never replaced.</summary>
    public string GetNewFile(string name)
    {
        var file = GetFile(name);
        return File.Exists(file) ? throw new InvalidOperationException($"Snapshot \"{name}\" already exists. Choose another name.") : file;
    }

    private string GetFile(string name) => ValidName().IsMatch(name)
        ? Path.Combine(path, name + ".json")
        : throw new ArgumentException("A snapshot name can hold only letters, digits, hyphens and underscores, up to 64.");

    // No dots or slashes, so a name can never point outside the folder.
    [GeneratedRegex(@"\A[\p{L}\p{Nd}_-]{1,64}\z")]
    private static partial Regex ValidName();
}
