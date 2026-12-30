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

/-! ## Many independent choices (issue 362) -/

section
variable (a b c d e f g : Int)

-- At the limit, and one below it.
example : (if a > 0 then 1 else 0) + (if b > 0 then 2 else 0) + (if c > 0 then 4 else 0) + (if d > 0 then 8 else 0) + (if e > 0 then 16 else 0)
    + (if f > 0 then 32 else 0) ≤ (63 : Int) := by sel_bounds
example : (if a > 0 then 1 else 0) + (if b > 0 then 2 else 0) + (if c > 0 then 4 else 0) + (if d > 0 then 8 else 0) + (if e > 0 then 16 else 0) ≤ (31 : Int) := by
  fail_if_success sel_bounds
  sel_linear
-- A bound that is too small by one is not proven.
example (h : ¬ (if a > 0 then 1 else 0) + (if b > 0 then 2 else 0) + (if c > 0 then 4 else 0) + (if d > 0 then 8 else 0) + (if e > 0 then 16 else 0)
    + (if f > 0 then 32 else 0) ≤ (62 : Int)) : a > 0 := by
  fail_if_success (exfalso; sel_bounds)
  sel_linear
-- Negative constants, choices inside choices, and a choice in an assumption.
example (r : Int) (h : r = (if a > 0 then -1 else 0) + (if b > 0 then -2 else 3) + (if c > 0 then (if d > 0 then -4 else 5) else 6) + (if d > 0 then 8 else -8)
    + (if e > 0 then 16 else 0) + (if f > 0 then 32 else 0)) : -15 ≤ r ∧ r ≤ 65 := by
  sel_bounds
-- One condition for two choices: they are answered alike. The bounds alone would give 0 to 2 for their sum.
example : (if a > 0 then 1 else 0) + (if a > 0 then 0 else 1) + (if b > 0 then 2 else 0) + (if c > 0 then 4 else 0) + (if d > 0 then 8 else 0) + (if e > 0 then 16 else 0)
    + (if f > 0 then 32 else 0) + (if g > 0 then 64 else 0) ≤ (127 : Int) := by sel_bounds
-- A choice of an unknown has no bounds. Few of them are left to `omega`.
example (h : a ≤ b) : (if a > b then a else b) - b + (if b > 0 then 2 else 0) + (if c > 0 then 4 else 0) + (if d > 0 then 8 else 0) + (if e > 0 then 16 else 0)
    + (if f > 0 then 32 else 0) ≤ (62 : Int) := by sel_bounds
-- What needs the side that was taken stays for the steps after this one.
example (h : a = b) : (if a > 0 then 1 else 0) + (if b > 0 then 0 else 1) + (if c > 0 then 4 else 0) + (if d > 0 then 8 else 0) + (if e > 0 then 16 else 0)
    + (if f > 0 then 32 else 0) ≤ (61 : Int) := by
  fail_if_success sel_bounds
  sel_omega
end

end Selvage.Program.Executor
