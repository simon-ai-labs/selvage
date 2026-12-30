import Selvage.Program

/-!
# Self-tests of the executor and the tactics (ADR-15)

What makes a proof fast must not change what is proven. These examples pin the functions the kernel computes and the steps of the tactics
at their limits. `Selvage.Program.Conformance` imports this file; it is not part of the library a project builds.
-/

namespace Selvage.Program.Executor
open Selvage Selvage.Program

/-! ## The next instruction (issue 360) -/

private def code : Code := { maxStack := 8, instrs := [(0, .ldstr 0, 5), (5, .ldlen, 6), (6, .throw, 7)] }

-- At the beginning, in the middle and at the end of a body.
example : seek code 0 = some (.ldstr 0, 5) := by decide +kernel
example : seek code 5 = some (.ldlen, 6) := by decide +kernel
example : seek code 6 = some (.throw, 7) := by decide +kernel
-- Between two instructions, behind the last one, and in an empty body.
example : seek code 3 = none := by decide +kernel
example : seek code 7 = none := by decide +kernel
example : seek { maxStack := 8, instrs := [] } 0 = none := by decide +kernel
example : (List.range 9).all (fun pc => seek code pc = fetch code.instrs pc) := by decide +kernel

end Selvage.Program.Executor
