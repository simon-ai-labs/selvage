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

/-! ## Many comparisons on one path (issue 170) -/

-- The path cannot be taken. One question closes it, although each comparison could be decided either way.
example (x y : Int) (h : x = 3) (h' : x = 4) : y = 1 ∨ y = 2 ∨ y = 3 ∨ y = 4 ∨ y = 5 ∨ y = 6 := by sel_decided
-- The same with a comparison less is left to `omega`.
example (x y : Int) (h : x = 3) (h' : x = 4) : y = 1 ∨ y = 2 ∨ y = 3 ∨ y = 4 ∨ y = 5 := by
  fail_if_success sel_decided
  omega
-- What the path refutes is gone from the question, and what it leaves open stays.
example (x y : Int) (h : x = 3) (h' : y = 6) : x = 4 ∨ y = 1 ∨ y = 2 ∨ y = 3 ∨ y = 4 ∨ y ≤ x + 3 := by
  sel_decided
example (x y : Int) (h : x = 3) (h' : 5 ≤ y ∧ y ≤ 6) : x = 4 ∨ y = 1 ∨ y = 2 ∨ y = 3 ∨ y = 4 ∨ y = 5 ∨ y = 6 := by
  sel_decided
  guard_target = y = 5 ∨ y = 6
  omega

end Selvage.Program.Executor
