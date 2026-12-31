using System.IO.MemoryMappedFiles;
using Microsoft.Win32.SafeHandles;

namespace Selvage.Backend.Lean;

/// <summary>
/// Unpacks a zip archive with several workers. It keeps the rules of <see cref="ZipFileExtensions.ExtractToDirectory(ZipArchive, string)"/>: a path that leaves the target and a name that occurs twice
/// end it, and the entries keep their time and, except on Windows, their mode. The Lean archive holds about 20000 files, of which each is written for itself.
/// </summary>
internal static class ArchiveUnpacking
{
    private const int MostWorkers = 8;

    /// <param name="archive">The open file. Its digest was taken from the same handle, so that no other file of that name can take its place.</param>
    public static async Task UnpackAsync(SafeFileHandle archive, string target, CancellationToken ct)
    {
        var length = RandomAccess.GetLength(archive);
        if (length == 0)
        {
            throw new InvalidDataException("The archive is empty.");
        }

        // The handle belongs to the caller. Every reader gets a view, and with it a position, of its own.
        using var file = MemoryMappedFile.CreateFromFile(archive, null, 0, MemoryMappedFileAccess.Read, HandleInheritability.None, leaveOpen: true);
        var root = Directory.CreateDirectory(target).FullName + Path.DirectorySeparatorChar;
        var files = new List<(int Index, long Length)>();
        var directories = new HashSet<string>(StringComparer.Ordinal);
        await using (var zip = Open(file, length))
        {
            for (var i = 0; i < zip.Entries.Count; i++)
            {
                var path = PathOf(zip.Entries[i], root);
                directories.Add(Path.GetDirectoryName(path)!);
                if (!Path.EndsInDirectorySeparator(path))
                {
                    files.Add((i, zip.Entries[i].Length));
                }
                else if (zip.Entries[i].Length != 0)
                {
                    throw new InvalidDataException($"The entry {zip.Entries[i].FullName} of the archive is a directory with content.");
                }
            }
        }

        foreach (var directory in directories)
        {
            Directory.CreateDirectory(directory);
        }

        // The largest first: a worker that began with one of them at the end would be alone at work.
        var waiting = new ConcurrentQueue<int>(files.OrderByDescending(f => f.Length).Select(f => f.Index));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        // If one fails, the others are cancelled. What is thrown is the failure, because a cancelled task never hides one that failed.
        await Task.WhenAll(Enumerable.Range(0, Math.Min(Environment.ProcessorCount, MostWorkers)).Select(_ => Task.Run(WorkAsync, CancellationToken.None))).ConfigureAwait(false);

        async Task WorkAsync()
        {
            var finished = false;
            try
            {
                // An archive must not be read by two threads.
                await using var zip = Open(file, length);
                while (waiting.TryDequeue(out var index))
                {
                    // Never over a file that is there: that would be a name that occurs twice.
                    await zip.Entries[index].ExtractToFileAsync(PathOf(zip.Entries[index], root), overwrite: false, stop.Token).ConfigureAwait(false);
                }

                finished = true;
            }
            finally
            {
                if (!finished)
                {
                    await stop.CancelAsync().ConfigureAwait(false);
                }
            }
        }
    }

    /// <param name="length">Without it a view ends with its last page and not with the file.</param>
    private static ZipArchive Open(MemoryMappedFile file, long length) => new(file.CreateViewStream(0, length, MemoryMappedFileAccess.Read), ZipArchiveMode.Read);

    private static string PathOf(ZipArchiveEntry entry, string root)
    {
        // Nothing is renamed. Of the characters that no name can have, the archive needs the separators.
        if (entry.FullName.Split('/', Path.DirectorySeparatorChar).Any(part => part.AsSpan().ContainsAny(Path.GetInvalidFileNameChars())))
        {
            throw new InvalidDataException($"The archive names a file that this system cannot have: {entry.FullName.Replace('\0', '?')}.");
        }

        var path = Path.GetFullPath(Path.Combine(root, entry.FullName));
        return path.StartsWith(root, StringComparison.Ordinal) ? path : throw new InvalidDataException($"The entry {entry.FullName} of the archive lies outside of it.");
    }
}
