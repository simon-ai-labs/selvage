import Lean

/-!
A process that checks one proof file after the other with the imports it has loaded once. It exists to be measured
(`eng/benchmark/lean.py`, ADR-51): Selvage does not use it.
-/
open Lean Elab

unsafe def main : IO Unit := do
  initSearchPath (← findSysroot)
  enableInitializersExecution
  let env ← importModules #[{ module := `Init }, { module := `Selvage.Program }] {} (trustLevel := 1024) (loadExts := true)
  let stdin ← IO.getStdin
  repeat
    let line ← stdin.getLine
    if line.isEmpty then break
    let file := line.trimAscii.toString
    let input ← IO.FS.readFile file
    let ctx := Parser.mkInputContext input file
    let (_, parser, messages) ← Parser.parseHeader ctx
    let state ← IO.processCommands ctx parser (Command.mkState (env.setMainModule `_stdin) messages (Elab.async.set {} true))
    for message in state.commandState.messages.toList do
      IO.println (← message.toJson).compress
    IO.println "END"
    (← IO.getStdout).flush
