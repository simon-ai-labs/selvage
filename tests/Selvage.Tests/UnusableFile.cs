using System.Net.Sockets;

namespace Selvage.Tests;

/// <summary>A file that exists and that nobody can open, as on a disk that is mounted read-only: a socket. It needs no special rights, and the administrator cannot open it either.</summary>
internal sealed class UnusableFile : IDisposable
{
    private readonly Socket _socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);

    public UnusableFile(string path) => _socket.Bind(new UnixDomainSocketEndPoint(path));

    public void Dispose() => _socket.Dispose();
}
