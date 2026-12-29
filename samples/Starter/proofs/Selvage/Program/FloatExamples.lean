import Selvage.Program.Floats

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

end Selvage.Program.FloatExamples
