namespace Selvage.Tests;

/// <summary>A directory of one test, removed at its end.</summary>
internal sealed class TempDirectory : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("selvage-test-").FullName;

    public void Dispose() => Directory.Delete(Path, recursive: true);
}
