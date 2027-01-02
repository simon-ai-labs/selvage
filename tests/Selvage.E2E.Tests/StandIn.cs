namespace Selvage.E2E.Tests;

/// <summary>A program that a test puts in the place of another one: a script for the shell of the system.</summary>
internal static class StandIn
{
    /// <summary>Writes a program with this name: the first text for a shell, on Windows the second one for cmd. Returns its path.</summary>
    public static string Write(string directory, string name, string shell, string cmd)
    {
        if (OperatingSystem.IsWindows())
        {
            var script = Path.Combine(directory, name + ".cmd");
            // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - a fixed name in a directory that the test made
            File.WriteAllText(script, "@echo off\r\n" + cmd.ReplaceLineEndings("\r\n"));
            return script;
        }

        var file = Path.Combine(directory, name);
        // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - a fixed name in a directory that the test made
        File.WriteAllText(file, "#!/bin/sh\n" + shell);
        File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return file;
    }
}
