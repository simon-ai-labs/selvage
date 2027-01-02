# Answers in JSON

`selvage status`, `guide`, `explain`, `candidates`, `method`, `bind` and `result` write one JSON document to standard output with `--format json`. `selvage mcp` passes the same document on. None of these commands
proves anything or decides a release. That is what `dotnet build` and [the release](quickstart.md#5-release) do.

An argument that cannot be used is not answered in JSON: the command writes `SEL4022` to standard error and ends with 4. The server turns that into an answer with `code` and `problem`.

## Every answer (`selvage.answer/1`)

| Field | Content |
|---|---|
| `schema` | `selvage.answer/1` |
| `tool` | the name of the tool: `selvage_status`, `selvage_guide`, `selvage_explain`, `selvage_candidates`, `selvage_method`, `selvage_check` (the command `bind`), `selvage_result` |
| `scope` | `method`, `project` or `none` |
| `exitCode` | the exit code of the command: 0, 2, 3 or 4 |
| `release` | always `notDecided` |
| `summary` | one sentence |
| `next` | one next step: `kind` and `text`. The kinds are `addPackage`, `askUser`, `changeProject`, `correctCode`, `correctContract`, `installLean`, `personApproves`, `runBuild`, `splitMethod`, `writeRule` |
| `askUser` | questions that only the requirement or the user can answer |
| `status` | only in `selvage_result`: `Proven`, `Refuted`, `Unknown`, `Unsupported` or `Error` |
| `code`, `problem` | only if the question could not be answered: the diagnostic and its text |

There is no field for success. An answer without a verdict has no `status`. Fields without a value are left out. Places are `file` (relative to the project), `line` and `column`. Values of the program under
test are texts, because JSON readers lose digits of a `long`.

Lists have 20 entries unless `--limit` says otherwise (1 to 500). `matching` is the number of all entries, and `cursor` leads to the next page. A cursor belongs to one list: after a change it is refused.

## `selvage_status`

`usable`, `problems`, `frameworks`, `sdk`, `package`, `packageVersion`, `toolVersion`, `leanInstalled`, `settings` (the properties of Selvage that are set, and the projects in `SelvageProject`), `approvedRules` (the rules in the files that the build compares) and `lastResult` (`status`,
`outdated`, `rules`, `configuration`). MSBuild only evaluates the project; nothing is built and no target runs. It happens in a directory of its own with the installed SDK: of a `global.json`, `version`, `rollForward` and `allowPrerelease` count, and an SDK the repository names itself
(`sdk.paths`) is not started. Response files are ignored. MSBuild still reads every file the project imports and can download the SDK packages it names, so `selvage mcp` does not mark the tool as read-only.

## `selvage_guide`

`topics` with the name and the use of each topic, or `topic` and `text`. The texts are sections of the [skill](../pack/skills/selvage/SKILL.md) and of the [quickstart](quickstart.md).

## `selvage_explain`

`diagnostics` with each code and the first sentence about it, or `explanations`: `diagnostic`, `meaning`, `whatToDo`, `link` and, where there is one, `result` (the status of a rule with this diagnostic). Both are those of [diagnostics.md](diagnostics.md). What a
diagnostic means in one case is in the message of the build and in `selvage_result`.

## `selvage_candidates`

`totals` for each verdict, `matching`, `methods` and `cursor`. A method has `method`, `verdict`, `place`, `signals`, and for `smallChange` and `outside` a `reason` with `reasonPlace`.

| Verdict | Meaning |
|---|---|
| `readable` | Selvage can read the signature and the code. **Not:** a rule about it can be shown to hold |
| `smallChange` | only the outer form prevents a rule; `change` names what to change |
| `hasRule` | carries `[Verify]` or `[Transition]` |
| `outside` | something in the signature or in the code is outside the model |
| `notUseful` | written by the compiler, or only hands on a value |

The order is that of this table, then more branches first, then file, line and column. Names play no part.

## `selvage_method`

`method`, `verdict`, `place`, `signals`, for `smallChange` and `outside` also `reason` and `reasonPlace`, for `smallChange` also `change`, `strategy` (the likely one), `mayName` (what a clause can use), `assumed` (what is taken for granted and not checked) and `frame`. The frame holds the clauses with holes such as
`<<condition: ...>>`. It does not compile until the holes are filled, and they are filled from the requirement: no condition is read off the code.

## `selvage_check`

`findings` with `code`, `place` and `message`, and `rules` with the identifier and the signature of each rule that could be read. Rules that are written correctly need not hold.

## `selvage_result`

`status`, `outdated`, `outdatedReason`, `configuration`, `totals`, `matching`, `rules`, `cursor`, `problems` and `notes`. A rule has `rule`, `method`, `status` and, where they are known, `code`, `place`, `input` (name and
value of each parameter), `actual`, `expected`, `violated` (the clause and its place) and `reason`.

- The status is the worst one of all rules. It is `Proven` only if the run that proved exactly this DLL left its receipt (`verified.txt`). The exit code of the build says less: with
  [`selvage.config`](quickstart.md#selvageconfig) a build can succeed although rules are open.
- **`outdated: true` means that nothing is known about the current files,** and there is no `status`. It is set if the DLL is not the verified one, if a source file does not have the checksum in the PDB, if a file the
  compiler read, a `.cs` that the SDK compiles by itself, the project file or the file with the approved rules (`selvage.required.json`, or the one in `SelvageRequired`) is younger than the build, and if any of this cannot be found
  out. The build writes down what it compiled before the verifier starts, so a file saved while the verifier runs is younger. The SDK takes each `.cs` below the project except those in its own `bin` and `obj` and in directories with a dot in front; files behind a link to another directory count as well. A project with a `BaseOutputPath` of its own also compiles what lies in `bin`, and that is not noticed. A file that only looks younger, for example after a checkout, is enough. The next build
  settles it, also one that finds nothing changed and starts no verifier.
- The result is that of the last build of the named project. Its directory is the one the build used, also with `SelvageOutput`; `--out` names another one. Two projects in one directory have one place for it, and the last
  build wins: for the other one there is no result (`SEL4018`).
- A result with rules of another project (`SelvageProject`) stays outdated, also after a build: the DLLs of the other projects are compared with the one of this project.
- `input`, `violated` and `place` come from `explained.json`, which each run writes beside `result.json`. No decision reads it.
