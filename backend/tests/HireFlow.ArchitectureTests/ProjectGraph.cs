using System.Xml.Linq;

namespace HireFlow.ArchitectureTests;

internal sealed record ProjectInfo(
    string Name,
    string FullPath,
    IReadOnlySet<string> ProjectReferences,
    IReadOnlySet<string> PackageReferences);

internal static class ProjectGraph
{
    public static string BackendRoot { get; } = FindBackendRoot();

    public static ProjectInfo Load(string relativePath)
    {
        var fullPath = Path.GetFullPath(Path.Combine(BackendRoot, relativePath));
        var document = XDocument.Load(fullPath);
        var projectDirectory = Path.GetDirectoryName(fullPath)!;

        var projectReferences = document.Descendants("ProjectReference")
            .Select(element => (string?)element.Attribute("Include"))
            .Where(include => !string.IsNullOrWhiteSpace(include))
            .Select(include => Path.GetFullPath(Path.Combine(projectDirectory, include!.Replace('\\', Path.DirectorySeparatorChar))))
            .Select(path => Path.GetFileNameWithoutExtension(path))
            .ToHashSet(StringComparer.Ordinal);

        var packageReferences = document.Descendants("PackageReference")
            .Select(element => (string?)element.Attribute("Include"))
            .Where(include => !string.IsNullOrWhiteSpace(include))
            .Select(include => include!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return new ProjectInfo(Path.GetFileNameWithoutExtension(fullPath), fullPath, projectReferences, packageReferences);
    }

    private static string FindBackendRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "HireFlow.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException($"Could not locate backend/HireFlow.slnx from {AppContext.BaseDirectory}.");
    }
}
