namespace Selvage.Cli;

public static class Program
{
    public static Task<int> Main(string[] args) => CommandLine.RunAsync(args, CancellationToken.None);
}
