import Selvage.Program.Floats
import Selvage.Program.Decode

open Selvage.Program.Floats
-- issue 361
namespace Selvage.Program.FloatExamples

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

end Selvage.Program.FloatExamples
