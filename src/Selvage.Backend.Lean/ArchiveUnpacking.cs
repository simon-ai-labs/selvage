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
        var root = Directory.CreateDirectory(target).FullName + Path.DirectorySeparatorChar;
        var files = new List<(int Index, long Length)>();
        var directories = new HashSet<string>(StringComparer.Ordinal);
        await using (var zip = Open(archive))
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
                await using var zip = Open(archive);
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

    private static ZipArchive Open(SafeFileHandle archive) => new(new BufferedStream(new View(archive), 1 << 16), ZipArchiveMode.Read);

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

    /// <summary>Reads an open file from a position of its own, so that several can read the same handle at the same time.</summary>
    private sealed class View(SafeFileHandle file) : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => RandomAccess.GetLength(file);

        public override long Position { get; set; }

        public override int Read(Span<byte> buffer)
        {
            var read = RandomAccess.Read(file, buffer, Position);
            Position += read;
            return read;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await RandomAccess.ReadAsync(file, buffer, Position, cancellationToken).ConfigureAwait(false);
            Position += read;
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            var position = offset + origin switch { SeekOrigin.Begin => 0, SeekOrigin.Current => Position, _ => Length };
            // As for a file. For the reader of the archive this is what a file that is too short to be one looks like.
            return Position = position >= 0 ? position : throw new IOException("The position lies before the beginning of the file.");
        }

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
