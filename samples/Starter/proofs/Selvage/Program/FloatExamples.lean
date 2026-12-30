import Selvage.Program.Floats
import Selvage.Program.Cases

open Selvage.Program.Floats
-- issue 361
namespace Selvage.Program.FloatExamples

-- issue 351
namespace ContractTests

-- An integer range must never stand in for all encodings of a floating-point slot.
example : Cil.supportedType .single = false ∧ Cil.supportedType .double = false := by decide +kernel
example : plainAt 0 [.single] [.value ⟨.arg 0, [], true⟩ .single] = false := rfl
example : translate [] none (.const (.double 0)) = none := rfl

private def identity : Contract where
  params := [.double]
  returns := some .double
  observe := [.value ⟨.arg 0, [], true⟩ .double]
  requires := .const (.bool true)
  ensures := .binary .eq false (.result .double) (.param 0 .double)

example : comparable identity identity = false := rfl

example (x : UInt32) : toVal .single (.single x) = some (.single x) := rfl
example (x : UInt64) : resultVal (some .double) (some (.double x)) = some (.double x) := rfl
example : toVal .double (.single 0) = none := rfl
example : resultVal (some .single) (some (.double 0)) = none := rfl

example : eval [.single 0x7fc00000] none (.unary .isNaN false (.param 0 .single)) =
    .ok (.bool true) := by rfl
example : eval [] (some (.double 0)) (.unary .neg false (.result .double)) =
    .ok (.double 0x8000000000000000) := by rfl
example : Selvage.binop .eq false (.single 0) (.single 0x80000000) = .ok (.bool true) := by rfl
example : Selvage.binop .ne false (.double 0x7ff8000000000000) (.double 0x7ff8000000000000) =
    .ok (.bool true) := by rfl
example : Selvage.binop .ge false (.single 0x7fc00000) (.single 0) = .ok (.bool false) := by rfl
example : Selvage.binop .gt false (.double 1) (.double 0) = .ok (.bool true) := by rfl
example : Selvage.binop .le false (.single 0xff800000) (.single 0) = .ok (.bool true) := by rfl
example : Selvage.binop .lt false (.double 0) (.double 0x7ff0000000000000) = .ok (.bool true) := by rfl
example : Selvage.binop .lt false (.single 0) (.double 0) = .error .illTyped := rfl
example : Selvage.binop .add false (.single 0) (.single 0) = .error .illTyped := rfl
example : unop .isNaN false (.int32 0) = .error .illTyped := rfl

end ContractTests

namespace FloatTests

private abbrev F := Float.Model
private def lo : F := .ofBits 0
private def hi : F := .ofBits 0x3ff0000000000000
private def clamp (x : F) := if x.lt lo then lo else if hi.lt x then hi else x

example (x : F) (h : x.isNaN = false) : lo.le (clamp x) ∧ (clamp x).le hi := by
  unfold clamp
  split
  · decide +kernel
  · split
    · decide +kernel
    · exact ⟨double.total _ _ h (by decide +kernel) (by simp_all),
        double.total _ _ (by decide +kernel) h (by simp_all)⟩

example : ¬ (lo.le (clamp .nan) = true) := by decide +kernel

private def ordered (x y : F) : Bool :=
  x.lt y && x.le y && !x.beq y && !y.lt x && !y.le x && !y.beq x

example : ordered (.ofBits 0xfff0000000000000) lo := by decide +kernel
example : ordered lo (.ofBits 1) := by decide +kernel
example : ordered (.ofBits 0x7fefffffffffffff) (.ofBits 0x7ff0000000000000) := by decide +kernel
example : let z : F := .ofBits 0x8000000000000000
          !z.lt lo && !lo.lt z && z.le lo && lo.le z && z.beq lo && lo.beq z := by decide +kernel
example : let n : F := .nan
          !n.lt n && !n.le n && !n.beq n && !n.lt lo && !lo.le n && !lo.beq n := by decide +kernel

end FloatTests

namespace Float32Tests

private abbrev F := Float32.Model
private def lo : F := .ofBits 0
private def hi : F := .ofBits 0x3f800000
private def clamp (x : F) := if x.lt lo then lo else if hi.lt x then hi else x

example (x : F) (h : x.isNaN = false) : lo.le (clamp x) ∧ (clamp x).le hi := by
  unfold clamp
  split
  · decide +kernel
  · split
    · decide +kernel
    · exact ⟨single.total _ _ h (by decide +kernel) (by simp_all),
        single.total _ _ (by decide +kernel) h (by simp_all)⟩

example : ¬ (lo.le (clamp .nan) = true) := by decide +kernel

private def ordered (x y : F) : Bool :=
  x.lt y && x.le y && !x.beq y && !y.lt x && !y.le x && !y.beq x

example : ordered (.ofBits 0xff800000) lo := by decide +kernel
example : ordered lo (.ofBits 1) := by decide +kernel
example : ordered (.ofBits 0x7f7fffff) (.ofBits 0x7f800000) := by decide +kernel
example : let z : F := .ofBits 0x80000000
          !z.lt lo && !lo.lt z && z.le lo && lo.le z && z.beq lo && lo.beq z := by decide +kernel
example : let n : F := .nan
          !n.lt n && !n.le n && !n.beq n && !n.lt lo && !lo.le n && !lo.beq n := by decide +kernel

end Float32Tests

-- issue 351
open Float.Model

example : decodeOne 1 [0x22, 1, 0, 0x80, 0xff, 0x26] =
    some (.ldcR4 0xff800001, 6, [0x26]) := by decide +kernel
example : decodeOne 1 [0x23, 1, 0, 0x80, 0xff, 0, 0, 0xf0, 0xff, 0x26] =
    some (.ldcR8 0xfff00000ff800001, 10, [0x26]) := by decide +kernel
example : decodeOne 0 [0x22, 0, 0, 0] = none := by decide +kernel
example : decodeOne 0 [0x23, 0, 0, 0, 0, 0, 0, 0] = none := by decide +kernel

example (x y z : UnpackedFloat) (h : x.le y) (k : y.lt z) : x.lt z := by sel_float
example (x y : UnpackedFloat) (h : x.beq y) : x.le y ∧ y.le x := by sel_float
example (x y : UnpackedFloat) (hn : x.isNaN) : ¬ x.lt y ∧ ¬ y.le x ∧ ¬ x.beq y := by sel_float

-- Both unordered branches are taken for a NaN, so this path returns the input.
example (x lo hi : UnpackedFloat) (hn : x.isNaN) :
    comparisonResult x lo (.bcmpUn .ge 7) = some true ∧
    comparisonResult x hi (.bcmpUn .le 12) = some true ∧ ¬ lo.le x := by sel_float

-- Bounds can be variables. The branch decisions alone do not imply that x is a number.
example (x lo hi : Float.Model) (hx : x.isNaN = false) (bounds : lo.le hi) :
    let r := if comparisonResult x.unpack lo.unpack (.bcmpUn .ge 7) = some true then
               if comparisonResult x.unpack hi.unpack (.bcmpUn .le 12) = some true then x else hi
             else lo
    lo.le r ∧ r.le hi := by
  sel_float

example (x lo hi : Float32.Model) (hx : x.isNaN = false) (bounds : lo.le hi) :
    let r := if comparisonResult x.unpack lo.unpack (.bcmpUn .ge 7) = some true then
               if comparisonResult x.unpack hi.unpack (.bcmpUn .le 12) = some true then x else hi
             else lo
    lo.le r ∧ r.le hi := by
  sel_float

-- issue 351. Run both the path checker and the concrete interpreter on a tiny body.
private def body (il : List Nat) : Image :=
  let m : Method := ⟨1, 1, true, false, [], some .int32, 0, [], (4 * il.length + 2) :: il⟩
  { entry := 1, methods := [m], externals := [], fields := [], classes := [], overrides := [], statics := [] }

def stackFlag (il : List Nat) : Option Nat := do
  let p ← load (body il)
  guard p.valid
  let f ← enter p 1 []
  match run p 32 f ⟨[], fun _ => .ref none, .base⟩ with
  | .returned (some (.num (.i32 n))) _ => some n.toNat
  | _ => none

private def nan32 := [0x22, 1, 0, 0x80, 0x7f]
private def zero32 := [0x22, 0, 0, 0, 0]
private def zero64 := [0x23, 0, 0, 0, 0, 0, 0, 0, 0]
private def branch (op : Nat) := [op, 2, 0x16, 0x2a, 0x17, 0x2a]

example : stackFlag (nan32 ++ zero32 ++ branch 0x34) = some 1 := by decide +kernel
example : stackFlag (nan32 ++ zero32 ++ branch 0x2f) = some 0 := by decide +kernel
example : stackFlag (zero64 ++ [0x25, 0x65, 0xfe, 1, 0x2a]) = some 1 := by decide +kernel
example : stackFlag ([0x22, 1, 0, 0, 0, 0x65] ++ zero32 ++ [0xfe, 4, 0x2a]) = some 1 := by decide +kernel

-- Invalid pairs and operations must fail even when their result is discarded.
private def rejects (il : List Nat) : Bool :=
  match load (body (il ++ [0x26, 0x16, 0x2a])) with
  | none => false
  | some p => !p.valid && (enter p 1 []).any fun f =>
    match run p 32 f ⟨[], fun _ => .ref none, .base⟩ with
    | .stuck => true
    | _ => false

example : rejects (zero32 ++ zero64 ++ [0xfe, 1]) := by decide +kernel
example : rejects (zero64 ++ [0x16, 0xfe, 5]) := by decide +kernel
example : rejects (zero32 ++ [0x25, 0x58]) := by decide +kernel
example : rejects (zero64 ++ [0x66]) := by decide +kernel

-- issue 351. Store the argument in a local, copy it back and return the argument.
private def throughLocal (k localKind : Kind) (v : Value) : Option Value := do
  let m : Method := ⟨1, 1, true, false, [k], some k, 0x11000001, [localKind],
    [0x13, 0x30, 1, 0, 7, 0, 0, 0, 1, 0, 0, 0x11, 2, 0x0a, 6, 0x10, 0, 2, 0x2a]⟩
  let p ← load { entry := 1, methods := [m], externals := [], fields := [], classes := [], overrides := [], statics := [] }
  guard p.valid
  let f ← enter p 1 [v]
  match run p 16 f ⟨[], fun _ => .ref none, .base⟩ with
  | .returned r _ => r
  | _ => none

example : throughLocal .single .single (.single 0x80000000) = some (.single 0x80000000) := by decide +kernel
example : throughLocal .double .double (.double 0xfff0000000000001) = some (.double 0xfff0000000000001) := by decide +kernel
example : throughLocal .single .double (.single 0) = none := by decide +kernel
example : throughLocal .double .double (.single 0) = none := by decide +kernel
example : throughLocal .single .single (.num (.i32 0)) = none := by decide +kernel
example : Kind.single.zero = .single 0 ∧ Kind.double.zero = .double 0 := by decide +kernel

-- issue 351. The minimum of two variable operands needs no literal bounds.
private def minimumBody : Image :=
  let m : Method := ⟨1, 1, true, false, [.single, .single], some .single, 0, [],
    [0x22, 0x02, 0x03, 0x34, 2, 0x02, 0x2a, 0x03, 0x2a]⟩
  { entry := 1, methods := [m], externals := [], fields := [], classes := [], overrides := [], statics := [] }

private def minimumRule : Contract where
  params := [.single, .single]
  returns := some .single
  observe := [.value ⟨.arg 0, [], true⟩ .single, .value ⟨.arg 1, [], true⟩ .single]
  requires := .binary .and false
    (.unary .not false (.unary .isNaN false (.param 0 .single)))
    (.unary .not false (.unary .isNaN false (.param 1 .single)))
  ensures := .binary .and false
    (.binary .le false (.result .single) (.param 0 .single))
    (.binary .le false (.result .single) (.param 1 .single))

example : minimumRule.Obligation minimumBody := by sel_float_program minimumRule

end Selvage.Program.FloatExamples
