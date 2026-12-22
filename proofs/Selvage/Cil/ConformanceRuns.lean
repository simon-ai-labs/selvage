import Selvage.Cil.Decode
import Selvage.Cil.ConformancePrograms

/-!
# Whole programs in the CIL model

The model has to end every run of `ConformancePrograms` as the independent interpreter in
`eng/conformance/programs.py` recorded it: with the same value, with an overflow, or stuck. It has to call a program valid code
exactly when that script does. The unit
test `ConformanceTests` runs the valid programs on the .NET runtime as well.

Not part of the library a project builds; `Conformance` imports it.
-/

namespace Selvage.Cil.Conformance
open Selvage.Cil

def argument (width n : Nat) : SVal := if width = 64 then .i64 (BitVec.ofNat 64 n) else .i32 (BitVec.ofNat 32 n)

def Outcome.res : Outcome → Res
  | .i32 n => .returned (.i32 (BitVec.ofNat 32 n))
  | .i64 n => .returned (.i64 (BitVec.ofNat 64 n))
  | .threw => .threw
  | .stuck => .stuck
  | .running => .outOfFuel

def type (width : Nat) : Selvage.Ty := if width = 64 then .int64 else .int32

def Program.agrees (p : Program) : Bool :=
  match decode p.body with
  | none => false
  | some m => decide (Valid (p.parameters.map type) (type p.returns) m) == p.valid && p.cases.all fun (args, expected) =>
      args.length == p.parameters.length && run m (List.zipWith argument p.parameters args) fuel 0 [] == expected.res

/-- A list that lost entries does not pass unnoticed. -/
theorem programCount : (valid.length, (valid.map (·.cases.length)).sum, damaged.length, (damaged.map (·.cases.length)).sum,
    rejected.length) = (160, 1280, 240, 960, 80) := by decide +kernel

theorem validConform : ∀ p ∈ valid, p.agrees = true := by decide +kernel

theorem damagedConform : ∀ p ∈ damaged, p.agrees = true := by decide +kernel

theorem rejectedConform : ∀ body ∈ rejected, decode body = none := by decide +kernel

end Selvage.Cil.Conformance
