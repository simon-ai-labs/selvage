using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;

namespace Selvage.Backend.Lean;

public enum LeanInstallOutcome
{
    Installed,
    AlreadyPresent,

    /// <summary>The archive could not be fetched, read or unpacked.</summary>
    Unavailable,

    /// <summary>The archive is not the pinned one. Nothing of it was unpacked.</summary>
    WrongArchive,
}

public sealed record LeanInstallResult(LeanInstallOutcome Outcome, string Diagnostic)
{
    public bool Ready => Outcome is LeanInstallOutcome.Installed or LeanInstallOutcome.AlreadyPresent;
}

/// <summary>
/// Puts one pinned Lean distribution into a directory: fetch the archive, compare its SHA-256, unpack.
/// The target directory appears by a rename as the last step, so an interrupted run never leaves a
/// directory that looks installed. Builds that run at the same time wait for each other.
/// </summary>
public sealed class LeanInstaller(HttpMessageHandler? handler = null)
{
    private static readonly TimeSpan StalledAfter = TimeSpan.FromMinutes(2);

    /// <param name="target">Directory that afterwards contains <c>bin/lake</c>.</param>
    /// <param name="url">Address of the archive (https).</param>
    /// <param name="sha256">Digest the archive must have, wherever it comes from.</param>
    /// <param name="localArchive">An archive fetched beforehand, for machines without network access.</param>
    public async Task<LeanInstallResult> InstallAsync(string target, Uri url, string sha256, string? localArchive, TextWriter output, CancellationToken ct = default)
    {
        if (HasLake(target))
        {
            return new LeanInstallResult(LeanInstallOutcome.AlreadyPresent, "");
        }

        try
        {
            var parent = Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target))!).FullName;
            using var only = await EnterAsync(Path.Combine(parent, ".lock"), output, ct).ConfigureAwait(false);
            if (HasLake(target))
            {
                return new LeanInstallResult(LeanInstallOutcome.AlreadyPresent, "");
            }

            // Whoever holds the lock is the only one working here: what lies there is from an interrupted run.
            var work = Path.Combine(parent, ".incomplete");
            if (Directory.Exists(work))
            {
                Directory.Delete(work, recursive: true);
            }

            Directory.CreateDirectory(work);
            try
            {
                return await InstallAsync(work, target, url, sha256, localArchive, output, ct).ConfigureAwait(false);
            }
            finally
            {
                Directory.Delete(work, recursive: true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return new LeanInstallResult(LeanInstallOutcome.Unavailable, $"Lean could not be installed in '{target}': {e.Message}");
        }
    }

    private async Task<LeanInstallResult> InstallAsync(string work, string target, Uri url, string sha256, string? localArchive, TextWriter output, CancellationToken ct)
    {
        var archive = localArchive;
        if (archive is null)
        {
            archive = Path.Combine(work, "lean.zip");
            output.WriteLine($"Selvage: downloading Lean from {url} (once for this machine) ...");
            if (await DownloadAsync(url, archive, ct).ConfigureAwait(false) is { } problem)
            {
                return new LeanInstallResult(LeanInstallOutcome.Unavailable, $"Lean could not be downloaded from {url}: {problem}");
            }
        }

        // The digest is taken from the opened file that is unpacked afterwards, not from a file of the same name.
        await using var stream = new FileStream(archive, FileMode.Open, FileAccess.Read, FileShare.Read);
        var actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false));
        if (!string.Equals(actual, sha256, StringComparison.OrdinalIgnoreCase))
        {
            return new LeanInstallResult(LeanInstallOutcome.WrongArchive, $"The Lean archive from {localArchive ?? url.ToString()} is not the pinned one: SHA-256 {actual}, expected {sha256}.");
        }

        stream.Position = 0;
        output.WriteLine($"Selvage: unpacking Lean to {target} ...");
        var unpacked = Path.Combine(work, "unpacked");
        await using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
        {
            await zip.ExtractToDirectoryAsync(unpacked, ct).ConfigureAwait(false);
        }

        // The archive holds one directory, named after version and platform.
        if (Directory.GetDirectories(unpacked) is not [var root] || !HasLake(root))
        {
            return new LeanInstallResult(LeanInstallOutcome.Unavailable, "The Lean archive has an unknown layout: bin/lake is missing.");
        }

        Directory.Move(root, target);
        return new LeanInstallResult(LeanInstallOutcome.Installed, "");
    }

    /// <summary>True if the directory holds a Lean distribution.</summary>
    public static bool HasLake(string directory)
        => File.Exists(Path.Combine(directory, "bin", OperatingSystem.IsWindows() ? "lake.exe" : "lake"));

    private async Task<string?> DownloadAsync(Uri url, string file, CancellationToken ct)
    {
        using var client = handler is null
            ? new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(30) })
            : new HttpClient(handler, disposeHandler: false);
        client.Timeout = Timeout.InfiniteTimeSpan;
        using var stalled = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            stalled.CancelAfter(StalledAfter);
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stalled.Token).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                return $"the server answered {(int)response.StatusCode}.";
            }

            await using var source = await response.Content.ReadAsStreamAsync(stalled.Token).ConfigureAwait(false);
            await using var destination = File.Create(file);
            var buffer = new byte[1 << 20];
            int read;
            while ((read = await source.ReadAsync(buffer, stalled.Token).ConfigureAwait(false)) > 0)
            {
                await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                stalled.CancelAfter(StalledAfter);
            }

            return null;
        }
        catch (HttpRequestException e)
        {
            return e.Message;
        }
        catch (HttpIOException e)
        {
            return e.Message;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return $"no data for {StalledAfter.TotalMinutes:F0} minutes.";
        }
    }

    /// <summary>A file that only one process can hold open; the others wait until it is released.</summary>
    private static async Task<FileStream> EnterAsync(string path, TextWriter output, CancellationToken ct)
    {
        for (var waiting = false; ; waiting = true)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (File.Exists(path))
            {
                if (!waiting)
                {
                    output.WriteLine("Selvage: another build is installing Lean; waiting for it ...");
                }

                await Task.Delay(TimeSpan.FromMilliseconds(500), ct).ConfigureAwait(false);
            }
        }
    }
}
