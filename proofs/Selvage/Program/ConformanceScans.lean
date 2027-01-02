import Selvage.Program

/-!
# `Count(p)`, `First(p)` and `FirstOrDefault(p)` over an array or a list (ADR-74)

The bytes are the ones the extractor writes (`DescribedCodeTests`). `scanOf` recognises them, `scan_sound` says what they return, and `sel_program` proves rules of methods
that call them. A wrong rule stays open.
-/

namespace Selvage.Program.ScanExamples
open Selvage Selvage.Program

private def refusals : List Nat := [0x02, 0x2D, 0x06, 0x73, 32, 0, 0, 0, 0x7A, 0x03, 0x2D, 0x06, 0x73, 32, 0, 0, 0, 0x7A, 0x02, 0x6F, 33, 0, 0, 0, 0x0A, 0x16, 0x0B]

def countBody : List Nat := [0x13, 0x30, 8, 0, 60, 0, 0, 0, 1, 0, 0, 0x11] ++ refusals ++ [
  0x16, 0x0C, 0x07, 0x06, 0x2F, 25, 0x03, 0x02, 0x07, 0x6F, 34, 0, 0, 0, 0x6F, 31, 0, 0, 0, 0x2C, 4, 0x08, 0x17, 0x58, 0x0C, 0x07, 0x17, 0x58, 0x0B, 0x2B, 0xE3, 0x08, 0x2A]

private def search (last : List Nat) : List Nat := [0x13, 0x30, 8, 0, 56 + last.length, 0, 0, 0, 1, 0, 0, 0x11] ++ refusals ++ [
  0x07, 0x06, 0x2F, 25, 0x02, 0x07, 0x6F, 34, 0, 0, 0, 0x0C, 0x03, 0x08, 0x6F, 31, 0, 0, 0, 0x2C, 2, 0x08, 0x2A, 0x07, 0x17, 0x58, 0x0B, 0x2B, 0xE3] ++ last
def firstBody : List Nat := search [0x73, 35, 0, 0, 0, 0x7A]
def orDefaultBody : List Nat := search [0x09, 0x2A]

/-- 2, 3 and 4 are the described methods, 5 is `x => x > 0` and 1 calls the method `t` with it. -/
def image (source : Kind) (returns : Kind) (t : Nat) : Image where
  entry := 1
  methods := [
    ⟨1, 0, true, false, [source], some returns, 0, [], [0x4E, 0x02, 0x14, 0xFE, 0x06, 5, 0, 0, 0, 0x73, 30, 0, 0, 0, 0x28, t, 0, 0, 0, 0x2A]⟩,
    ⟨2, 0, true, false, [.ref none, .ref none], some .int32, 0x11000001, [.int32, .int32, .int32], countBody⟩,
    ⟨3, 0, true, false, [.ref none, .ref none], some .int32, 0x11000001, [.int32, .int32, .int32], firstBody⟩,
    ⟨4, 0, true, false, [.ref none, .ref none], some .int32, 0x11000001, [.int32, .int32, .int32, .int32], orDefaultBody⟩,
    ⟨5, 0, true, false, [.int32], some .bool, 0, [], [0x16, 0x02, 0x16, 0xFE, 0x02, 0x2A]⟩]
  externals := [(30, .delegateNew), (31, .delegateInvoke [.int32] (some .bool)), (32, .exception .argumentNull 0), (33, .sequenceLength), (34, .sequenceItem .int32),
    (35, .exception .invalidOperation 0)]
  fields := []
  classes := []
  overrides := []
  statics := []
  optionals := []

example : ((load (image (.array .int32) .int32 2)).map fun p => [2, 3, 4, 5].map (scanOf p)) =
    some [some (.count, .int32), some (.first, .int32), some (.orDefault, .int32), none] := by decide +kernel

private def positive (negated count : Bool) : Items :=
  let e := Expr.binary .lt false (.const (.int32 0)) (.param 0 .int32)
  ⟨⟨.arg 0, [], true⟩, ⟨.arg 0, [], true⟩, [.value ⟨.arg 0, [], true⟩ .int32], if negated then .unary .not false e else e, false, none, count⟩
private def rule (source : Kind) (items : List Items) (pre post : Expr) : Contract :=
  ⟨[source], some .int32, [.isNull ⟨.arg 0, [], true⟩, .value ⟨.arg 0, [lengthStep], true⟩ .int32], items, .binary .and false (.unary .not false (.param 0 .bool)) pre, post⟩
private def true' : Expr := .const (.bool true)
private def result : Expr := .result .int32
private def zero : Expr := .const (.int32 0)

-- `r == xs.Count(x => x > 0)`, and `r <= xs.Length && (r == xs.Length) == xs.All(x => x > 0)`
private def counted : Expr := .binary .eq false result (.param 2 .int32)
private def bounded : Expr := .binary .and false (.binary .le false result (.param 1 .int32)) (.binary .eq false (.binary .eq false result (.param 1 .int32)) (.param 2 .bool))
example : (rule (.array .int32) [positive false true] true' counted).Obligation (image (.array .int32) .int32 2) := by sel_program 80
example : (rule (.list .int32) [positive false true] true' counted).Obligation (image (.list .int32) .int32 2) := by sel_program 80
example : (rule (.list .int32) [positive false false] true' bounded).Obligation (image (.list .int32) .int32 2) := by sel_program 80
-- `Requires(xs.Any(x => x > 0))`, `r > 0`
private def some' : Expr := .unary .not false (.param 2 .bool)
example : (rule (.array .int32) [positive true false] some' (.binary .lt false zero result)).Obligation (image (.array .int32) .int32 3) := by sel_program 80
-- and `xs.Any(x => x == r)`
private def same : Items := ⟨⟨.arg 0, [], true⟩, ⟨.arg 0, [], true⟩, [.value ⟨.arg 0, [], true⟩ .int32, .value ⟨.result, [], false⟩ .int32], .unary .not false (.binary .eq false (.param 0 .int32) (.param 1 .int32)), false, none, false⟩
example : (rule (.array .int32) [positive true false, same] some' (.unary .not false (.param 3 .bool))).Obligation (image (.array .int32) .int32 3) := by sel_program 80
-- `xs.Any(x => x > 0) ? r > 0 : r == 0`, and without a comparison `r >= 0`
example : (rule (.array .int32) [positive true false] true' (.binary .and false (.binary .le false zero result) (.binary .eq false (.binary .eq false result zero) (.param 2 .bool)))).Obligation
    (image (.array .int32) .int32 4) := by sel_program 80
example : (rule (.list .int32) [] true' (.binary .le false zero result)).Obligation (image (.list .int32) .int32 4) := by sel_program 80

theorem ignore {p : Prop} (_ : p) : True := trivial
-- Wrong rules stay open: one too few, `First` without a match, and a result that is not the entry.
example : True := by
  fail_if_success (refine ignore (p := (rule (.array .int32) [positive false true] true' (.binary .lt false result (.param 2 .int32))).Obligation (image (.array .int32) .int32 2)) ?_; sel_program 80; done)
  fail_if_success (refine ignore (p := (rule (.array .int32) [positive true true] true' counted).Obligation (image (.array .int32) .int32 2)) ?_; sel_program 80; done)
  fail_if_success (refine ignore (p := (rule (.array .int32) [] true' true').Obligation (image (.array .int32) .int32 3)) ?_; sel_program 80; done)
  fail_if_success (refine ignore (p := (rule (.array .int32) [] true' (.binary .lt false zero result)).Obligation (image (.array .int32) .int32 4)) ?_; sel_program 80; done)
  trivial

end Selvage.Program.ScanExamples
