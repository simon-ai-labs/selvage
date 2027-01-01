namespace Selvage.Cli;

/// <summary>What <c>selvage --help</c> prints.</summary>
public static class HelpText
{
    public const string Usage = """
        selvage - formal evidence for existing C# projects

          selvage start     [--project <project.csproj>] [--editor vscode|rider|visualstudio|none]... [--extension <file>] [--yes]
                              Sets everything up and asks first: package, tool, Lean, the extension of the editor, an example, one build.
                              --yes takes the suggested answers and writes no example. --extension takes the extension of the one editor from a file fetched beforehand.
          selvage setup     [--lock <file>] [--archive <lean.zip>] [--sdk <version>]
                              Installs the pinned Lean for this user if it is missing; --archive takes a file fetched beforehand.
                              --sdk names the .NET SDK of the build; nothing is installed if the lock does not admit it.
          selvage setup     --check [--lock <file>] [--sdk <version>]
                              Only looks and installs nothing: exit code 0 if the pinned Lean is there, 3 if it still has to be installed.
          selvage init      [--proofs <directory> [--name <Assembly>]] [--lock <file>] [--library <directory>] [--out <directory>]
                              Creates the Lean package of a project and builds the Selvage library. No proof depends on the name.
          selvage doctor    [--lock <file>] [--lake <path>] [--proofs <directory>]
          selvage explain   [<code>...] [--format text|json]
                              Says what a diagnostic such as SEL3001 means and what to do, with an example; without a code it lists all of them.
          selvage inspect   <assembly.dll> [--method <signature>]
          selvage bind      --contracts <project.csproj> [--framework <tfm>] [--configuration <name>] [--out <contract.ir.json>] [--format text|json]
                              Checks how the rules are written (SEL10xx) and lists them. It proves nothing.
          selvage status    --project <project.csproj> [--lock <file>] [--format text|json]
                              Says whether Selvage can be used in this project, what is set up and what to do next. It builds nothing and starts no SDK of the repository.
          selvage result    --project <project.csproj> [--rule <method or ID>] [--status <name>] [--limit <n>] [--cursor <text>] [--out <directory>] [--format text|json]
                              The last result again, and whether it is still about the current files. It builds and proves nothing.
          selvage guide     [<topic>] [--format text|json]
                              One topic of the instructions; without an argument the list of topics.
          selvage emit-lean --contracts <project.csproj> [--framework <tfm>] [--configuration <name>] --rule <ID>
          selvage prove     <method> [--project <project.csproj>] [--proofs <directory>] [--lock <file>] [--timeout <seconds>]
                              Proves one method with [Verify] while you write it: by name (Sign, Checks.Sign), signature or rule ID. Without --project the project file here.
                              This is no release and decides nothing about the project; a Release build does.
          selvage verify    --project <project.csproj>... [--lock <file>] [--proofs <directory>] --out <directory>
                              [--profile <name>] [--format text|msbuild]
                              [--required <file>]   the approved rules; otherwise selvage.required.json next to each project, if it is there
                              [--assembly <Name>=<path.dll>]
                              [--compilation <file>]   compiler inputs that the build target captured; the project is not built again
                              [--configuration <name>]   how a project is read or built whose compiler inputs were not captured; otherwise Release.
                              Only optimised code is verified: of a configuration without Optimize, such as Debug, its optimised form.
                              Rules are written as [Verify] with Spec.Requires/Spec.Ensures in the methods; Selvage generates the proof.
          selvage accept    (like verify) release run: two separate fresh runs over all rules (no --rule), both must prove everything
          selvage approve   --project <project.csproj> [--lock <file>] [--proofs <directory>] --out <directory> --required <file>
                              Records the required rules and their contracts as the required set.
          selvage verify    --catalog <file> [--lock <file>] --profile <name> [--proofs <directory>] --out <directory>
                              --assembly <Name>=<path.dll> [--contracts <project.csproj>] [--delivered <Name>=<path.dll>]
                              [--rule <ID>]... [--timeout <seconds>] [--run <name>] [--no-probe] [--reuse <selvage.proofs.json> | --refresh <selvage.proofs.json>] [--lake <path>]
                              [--second-kernel]   every finished proof is also checked by nanoda, a kernel independent of Lean; accept always does
                              [--require-approval]   a proven rule whose contract is not in the approved set is an error (SEL4034); also for accept and check
                              [--no-hints]   no information about branches that are never taken and checks that never fail (SEL5001, SEL5002) and about a field that is read twice (SEL5003)
                              [--hint-seconds <1-86400>]   how long to search for such branches after all proofs (default 20)
                              [--timings]   prints at the end where the time went; timings.json next to the result has it in any case
                              The catalog names the required rules. --contracts names the project with their [Verify] methods;
                              without it there is no source code to generate a proof from, and no contract rule is checked.
          selvage catalog   --project <project.csproj>... [--profile <name>] [--out <file>]
                              Writes the required set derived from the source code.
          selvage candidates --project <project.csproj> [--path <file or directory>] [--type <Namespace.Type>] [--verdict <name>] [--limit <n>] [--cursor <text>]
                              [--configuration <name>] [--framework <tfm>] [--format text|json]
                              Lists the methods that Selvage can read, and for the others what prevents it. It builds the project but proves nothing.
          selvage method    <name> --project <project.csproj> [--configuration <name>] [--framework <tfm>] [--format text|json]
                              Says what a rule at this method may name, which clauses it needs and what to ask before they are filled.
          selvage mcp       [--root <directory>] [--lock <file>]
                              Gives an AI assistant the commands status, guide, explain, candidates, method, bind and result as tools (MCP over standard input and output).
          selvage mcp       --configure [--root <directory>]
                              Enters this server in .mcp.json, where the assistants of a repository look for it.
          selvage check     (like verify) only decides on existing evidence; re-verifies nothing and builds nothing
          selvage live      start | status | stop | purge
                              The local service that verifies unsaved text for the editors. purge empties the local proof store.
          selvage live      verify --project <project.csproj> --trust
                              Verifies the saved text of a project that has been built once, through the service. This is no evidence: only a build counts.
          selvage lsp       [--stdio] [--trust]
                              Language server on standard input and output. An editor starts it; --trust says that its workspace is trusted.

        --lock names the toolchain lock; without it the one that came with this tool applies.

        Exit codes: 0 satisfied, 2 refuted, 3 open or unsupported, 4 technical error.
        If several states are present, 4 takes precedence over 2, and 2 over 3.
        """;
}
