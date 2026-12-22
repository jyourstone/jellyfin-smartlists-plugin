using System.Reflection;
using MediaBrowser.Controller;

namespace Jellyfin.Plugin.SmartLists.Tests.Support;

/// <summary>
/// A Jellyfin data folder of the test's own, under the system temp folder, deleted again by
/// <see cref="Dispose"/>. <see cref="Paths"/> answers only <c>DataPath</c> (see
/// <see cref="ControllerHarness.TempDataPath"/>), which is all the stores, the image service, the backup
/// service and the storage migration read. Nothing is written outside <see cref="DataPath"/>.
/// </summary>
public sealed class TempDataFolder : IDisposable
{
    public TempDataFolder()
    {
        DataPath = Directory.CreateTempSubdirectory("smartlists-unit-tests-").FullName;
        var paths = DispatchProxy.Create<IServerApplicationPaths, ControllerHarness.TempDataPath>();
        ((ControllerHarness.TempDataPath)(object)paths).DataPath = DataPath;
        Paths = paths;
    }

    /// <summary>The Jellyfin data folder.</summary>
    public string DataPath { get; }

    /// <summary>{DataPath}/smartlists, where the plugin keeps one folder per list.</summary>
    public string SmartListsPath => Path.Combine(DataPath, "smartlists");

    public IServerApplicationPaths Paths { get; }

    /// <summary>A path under <see cref="DataPath"/>, from forward-slash separated segments.</summary>
    public string PathOf(string relativePath)
        => Path.Combine([DataPath, .. relativePath.Split('/')]);

    /// <summary>Writes a file under <see cref="DataPath"/>, creating its folders, and returns its full path.</summary>
    public string Write(string relativePath, string content)
    {
        var path = PathOf(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    /// <summary>Every file under <see cref="DataPath"/>, as forward-slash relative paths in ordinal order.</summary>
    public IReadOnlyList<string> Files()
        => [.. Directory.GetFiles(DataPath, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(DataPath, file).Replace(Path.DirectorySeparatorChar, '/'))
            .Order(StringComparer.Ordinal)];

    public void Dispose()
    {
        if (Directory.Exists(DataPath))
        {
            Directory.Delete(DataPath, recursive: true);
        }
    }
}
