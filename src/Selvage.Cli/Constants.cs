namespace Selvage.Cli;

/// <summary>Fixed names and values of the command line that more than one place has to spell the same way.</summary>
public static class Constants
{
    /// <summary>
    /// The first argument. Two are internal: with <c>probe</c> the tool starts itself to run the DLL under test, and with <c>optimised-form</c> a build asks for the command line
    /// of its second compilation (ADR-41).
    /// </summary>
    public static class CommandNames
    {
        public const string Accept = "accept";
        public const string Approve = "approve";
        public const string Bind = "bind";
        public const string Candidates = "candidates";
        public const string Catalog = "catalog";
        public const string Check = "check";
        public const string Doctor = "doctor";
        public const string EmitLean = "emit-lean";
        public const string Explain = "explain";
        public const string Init = "init";
        public const string Inspect = "inspect";
        public const string Live = "live";
        public const string Lsp = "lsp";
        public const string OptimisedForm = "optimised-form";
        public const string Probe = "probe";
        public const string Prove = "prove";
        public const string Guide = "guide";
        public const string Mcp = "mcp";
        public const string Method = "method";
        public const string Result = "result";
        public const string Status = "status";
        public const string Setup = "setup";
        public const string Start = "start";
        public const string Verify = "verify";
        public const string Help = "help";
        public const string Version = "--version";
    }

    /// <summary>Options without the leading dashes.</summary>
    public static class OptionNames
    {
        public const string Archive = "archive";
        public const string Assembly = "assembly";
        public const string Catalog = "catalog";
        public const string Check = "check";
        public const string Compilation = "compilation";
        public const string Configuration = "configuration";
        public const string Configure = "configure";
        public const string Contracts = "contracts";
        public const string Cursor = "cursor";
        public const string Delivered = "delivered";
        public const string Editor = "editor";
        public const string Extension = "extension";
        public const string Format = "format";
        public const string Framework = "framework";
        public const string IfPrepared = "if-prepared";
        public const string Lake = "lake";
        public const string Library = "library";
        public const string LocalProofs = "local-proofs";
        public const string Limit = "limit";
        public const string Lock = "lock";
        public const string Method = "method";
        public const string Name = "name";
        public const string NoProbe = "no-probe";
        public const string Out = "out";
        public const string Path = "path";
        public const string Profile = "profile";
        public const string Project = "project";
        public const string Proofs = "proofs";
        public const string Receipt = "receipt";
        public const string Required = "required";
        public const string RequireApproval = "require-approval";
        public const string Reuse = "reuse";
        public const string Sdk = "sdk";
        public const string SecondKernel = "second-kernel";
        public const string Status = "status";
        public const string NoHints = "no-hints";
        public const string HintSeconds = "hint-seconds";
        public const string Root = "root";
        public const string Rule = "rule";
        public const string Run = "run";
        public const string Timeout = "timeout";
        public const string Timings = "timings";
        public const string Trust = "trust";
        public const string Type = "type";
        public const string Verdict = "verdict";
        public const string Yes = "yes";
    }

    /// <summary>Values of <c>--format</c>.</summary>
    public static class Formats
    {
        public const string Text = "text";
        public const string MsBuild = "msbuild";
        public const string Json = "json";
    }

    public static class EnvironmentVariables
    {
        public const string SelvageHome = "SELVAGE_HOME";
        public const string SelvageLake = "SELVAGE_LAKE";
        public const string ElanHome = "ELAN_HOME";
        public const string ElanToolchain = "ELAN_TOOLCHAIN";
        public const string LeanNumThreads = "LEAN_NUM_THREADS";
        public const string DotnetHostPath = "DOTNET_HOST_PATH";
        public const string DotnetRoot = "DOTNET_ROOT";
        public const string Path = "PATH";
    }

    public static class Tools
    {
        public const string Dotnet = "dotnet";
        public const string IfPrepared = "if-prepared";
        public const string Lake = "lake";
    }

    public static class Defaults
    {
        public const string Profile = "net11-release";
        public const string Configuration = "Release";
    }

    /// <summary>Largest value of <c>--timeout</c>: one day.</summary>
    public const int MaxTimeoutSeconds = 86_400;
}
