using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.CodeAnalysis.CSharp;
using Selvage.Shapes;

if (args.Length != 2)
{
    Console.Error.WriteLine("usage: dotnet run --project eng/roslyn -c Release [-p:Compiler=<version>] -- <src/Compilers/CSharp/Test of dotnet/roslyn> <result.tsv>");
    return 2;
}

var lines = new ConcurrentBag<string>();
int programs = 0, alone = 0;
Parallel.ForEach(Directory.EnumerateFiles(args[0], "*.cs", SearchOption.AllDirectories), file =>
{
    foreach (var (test, number, code) in Shapes.Programs(File.ReadAllText(file)))
    {
        Interlocked.Increment(ref programs);
        if (Shapes.Methods(code) is not { } methods)
        {
            continue;
        }

        Interlocked.Increment(ref alone);
        foreach (var line in methods)
        {
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"{Path.GetFileNameWithoutExtension(file)}.{test}[{number}] {line}"));
        }
    }
});
File.WriteAllLines(args[1], lines.Order(StringComparer.Ordinal));
var compiler = typeof(CSharpCompilation).Assembly.GetName().Version;
Console.WriteLine($"compiler {compiler}: {programs} programs, {alone} compile alone, {lines.Count} methods, {lines.Count(l => l.EndsWith("\taccepted", StringComparison.Ordinal))} accepted");
return 0;
