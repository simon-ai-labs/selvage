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

/-! ## Conditions that the path decides (issue 171) -/

/-- What `branch` goes on with on this path: the truth value, or nothing if it follows both. -/
private def taken (path : List (Term × Bool)) (p : Term) : Option Bool :=
  match branch p ⟨[], [], [], path, [], none⟩ fun b _ => .done (if b then .tt else .ff) with
  | .done .tt => some true
  | .done .ff => some false
  | _ => none

section
private def x : Term := .arg 0
private def y : Term := .arg 1
private def path (l : List Term) : List (Term × Bool) := l.foldl (fun path p => learn path p true) []

-- By a bound, by none, and at the borders.
example : taken (path [.eq x (.lit 2)]) (.le x (.lit 3)) = some true := by decide +kernel
example : taken (path [.le x (.lit 5)]) (.le x (.lit 3)) = none := by decide +kernel
example : taken (path [.le x (.lit 2)]) (.lt x (.lit 3)) = some true := by decide +kernel
example : taken (path [.le x (.lit 3)]) (.lt x (.lit 3)) = none := by decide +kernel
example : taken (path [.le x (.lit 3), .not (.eq x (.lit 3))]) (.eq x (.lit 3)) = some false := by decide +kernel
example : taken (path [.le x (.lit 3), .not (.eq x (.lit 3))]) (.le x (.lit 2)) = some true := by decide +kernel
example : taken (path [.le x (.lit 3), .not (.eq x (.lit 3))]) (.eq x (.lit 2)) = none := by decide +kernel
example : taken (path [.eq x (.lit 3)]) (.eq x (.lit 4)) = some false := by decide +kernel
-- The constant on the other side, and both truth values of a condition on the path.
example : taken (path [.lt (.lit 2) x]) (.le (.lit 3) x) = some true := by decide +kernel
example : taken (path [.lt (.lit 2) x]) (.le (.lit 4) x) = none := by decide +kernel
example : taken (path [.not (.lt (.lit 2) x)]) (.le (.lit 3) x) = some false := by decide +kernel
example : taken (path [.not (.le x (.lit 2))]) (.lt x (.lit 3)) = some false := by decide +kernel
example : taken (path [.not (.le x (.lit 2))]) (.lt x (.lit 4)) = none := by decide +kernel
-- A number without a neighbour among the ones that are left, and one of the ones in the middle.
example : taken (path [.le (.lit 0) x, .le x (.lit 3), .not (.eq x (.lit 0)), .not (.eq x (.lit 1)), .not (.eq x (.lit 2))]) (.eq x (.lit 3)) = some true := by decide +kernel
example : taken (path [.le (.lit 0) x, .le x (.lit 3), .not (.eq x (.lit 0)), .not (.eq x (.lit 1))]) (.eq x (.lit 3)) = none := by decide +kernel
example : taken (path [.not (.eq x (.lit 1))]) (.eq x (.lit 1)) = some false := by decide +kernel
example : taken (path [.not (.eq x (.lit 1))]) (.eq x (.lit 2)) = none := by decide +kernel
-- What is known about another number says nothing.
example : taken (path [.eq y (.lit 2)]) (.le x (.lit 3)) = none := by decide +kernel
example : taken (path [.le x y]) (.le x (.lit 3)) = none := by decide +kernel
-- The bounds of the parts. A quotient and a remainder round down, also below zero.
example : taken (path [.le (.lit 0) x, .le x (.lit 999)]) (.le (.mod (.div x 250) 32) (.lit 3)) = some true := by decide +kernel
example : taken (path [.le (.lit 0) x, .le x (.lit 1000)]) (.le (.mod (.div x 250) 32) (.lit 3)) = none := by decide +kernel
example : taken (path [.le (.lit (-1)) x, .le x (.lit 0)]) (.le (.lit 0) (.div x 2)) = none := by decide +kernel
example : taken (path [.le (.lit (-1)) x, .le x (.lit 0)]) (.le (.lit (-1)) (.div x 2)) = some true := by decide +kernel
example : taken (path [.le (.lit (-1)) x, .le x (.lit 0)]) (.le (.mod x 32) (.lit 0)) = none := by decide +kernel
example : taken (path [.le (.lit 1) x, .le y (.lit 4)]) (.lt (.sub y x) (.lit 4)) = some true := by decide +kernel
example : taken (path [.le (.lit 1) x, .le y (.lit 4)]) (.lt (.sub y x) (.lit 3)) = none := by decide +kernel
example : taken (path [.le (.lit 1) x]) (.le (.mul x (.lit (-2))) (.lit (-2))) = none := by decide +kernel
example : taken (path [.le (.lit 1) x]) (.le (.lit 2) (.mul x (.lit 2))) = some true := by decide +kernel
-- A word that has room for the number keeps its bounds, one that has not does not.
example : taken (path [.le (.lit 0) x, .le x (.lit 2147483647)]) (.le (.lit 0) (.wrap32 x)) = some true := by decide +kernel
example : taken (path [.le (.lit 0) x, .le x (.lit 2147483648)]) (.le (.lit 0) (.wrap32 x)) = none := by decide +kernel
example : taken (path [.le (.lit (-1)) x, .le x (.lit 5)]) (.le (.uns32 x) (.lit 5)) = none := by decide +kernel
example : taken (path [.le (.lit 0) x, .le x (.lit 5)]) (.le (.uns32 x) (.lit 5)) = some true := by decide +kernel
-- The number behind an equation: `(uint)(x - 5) == 2` is `x == 7` for a word, but not for every number.
example : taken (path [.fits32 x, .eq (.uns32 (.wrap32 (.sub x (.lit 5)))) (.lit 2)]) (.eq x (.lit 7)) = some true := by decide +kernel
example : taken (path [.fits32 x, .not (.eq (.uns32 (.wrap32 (.sub x (.lit 5)))) (.lit 2))]) (.eq x (.lit 7)) = some false := by decide +kernel
example : taken (path [.eq (.uns32 (.wrap32 (.sub x (.lit 5)))) (.lit 2)]) (.eq x (.lit 7)) = none := by decide +kernel
example : taken (path [.eq (.uns32 x) (.lit (-1))]) (.eq x (.lit (-1))) = none := by decide +kernel
example : taken (path [.eq (.add x (.lit 5)) (.lit 2)]) (.eq x (.lit (-3))) = some true := by decide +kernel
-- A choice whose condition the path decides has the bounds of one side, otherwise of both.
example : taken (path [.le x (.lit 3)]) (.le (.ite (.lt x (.lit 4)) (.lit 1) (.lit 9)) (.lit 1)) = some true := by decide +kernel
example : taken (path [.le x (.lit 4)]) (.le (.ite (.lt x (.lit 4)) (.lit 1) (.lit 9)) (.lit 1)) = none := by decide +kernel
example : taken (path [.le x (.lit 4)]) (.le (.ite (.lt x (.lit 4)) (.lit 1) (.lit 9)) (.lit 9)) = some true := by decide +kernel
-- What is left of a statement: only the part the path does not decide.
example : Term.under (path [.eq x (.lit 2)]) (.and (.le x (.lit 3)) (.or (.eq x (.lit 5)) (.le y (.lit 1)))) = .le y (.lit 1) := by decide +kernel
example : Term.under (path [.eq x (.lit 2)]) (.iff (.eq x (.lit 3)) (.le y (.lit 1))) = .not (.le y (.lit 1)) := by decide +kernel
example : Term.under (path [.eq x (.lit 4)]) (.le x (.lit 3)) = .ff := by decide +kernel
end

/-! ## Instructions no input reaches -/

/-- `static int F(int x) { if (x > 3) return 1; if (x > 5) return 2; return 0; }`. The returns are at 4, 10 and 12. -/
private def twoTests : Image where
  entry := 1
  methods := [⟨1, 1, true, false, [.int32], some .int32, 0, [],
    [0x3A, 0x02, 0x19, 0x31, 0x02, 0x17, 0x2A, 0x02, 0x1B, 0x31, 0x02, 0x18, 0x2A, 0x16, 0x2A]⟩]
  externals := []
  fields := []
  classes := []
  overrides := []
  statics := []

private def upTo (n : Int) : Contract where
  params := [.int32]
  returns := some .int32
  observe := [.value ⟨.arg 0, [], true⟩ .int32]
  requires := .binary .le false (.param 0 .int32) (.const (.int32 n))
  ensures := .const (.bool true)

-- issue 169. Both are never reached, and the kernel loads the program once for both.
namespace Both
def Extracted.body : Image := twoTests
def contract : Contract := upTo 3
sel_never 1 10 "" [4, 10]
example : NeverReached contract Extracted.body 1 4 := unreached4
example : NeverReached contract Extracted.body 1 10 := unreached10
example : load Extracted.body = some loadedProgram := loadedEq
end Both

-- The first one is reached, for 4. The second is still proven.
namespace Second
def Extracted.body : Image := twoTests
def contract : Contract := upTo 5
#guard_msgs(drop error) in
sel_never 1 10 "" [4, 10]
example : NeverReached contract Extracted.body 1 10 := unreached10
/-- info: 'Selvage.Program.Executor.Second.unreached10' depends on axioms: [propext, Classical.choice, Quot.sound] -/
#guard_msgs in #print axioms unreached10
end Second

-- An input that gets there takes the first question away, and without a question nothing is loaded.
namespace Tried
def Extracted.body : Image := twoTests
def contract : Contract := upTo 5
sel_never 1 10 "0;4" [4, 10]
example : NeverReached contract Extracted.body 1 10 := unreached10
/-- error: Unknown identifier `unreached4` -/
#guard_msgs in example : NeverReached contract Extracted.body 1 4 := unreached4
end Tried
namespace Neither
def Extracted.body : Image := twoTests
def contract : Contract := upTo 9
sel_never 1 10 "0;4" [4, 12]
/-- error: Unknown identifier `loadedEq` -/
#guard_msgs in example : load Extracted.body = none := loadedEq
end Neither

/-- `static int G(C c, bool b) { if (c == null) return 1; if (c.N > 3) return 2; return 3; }`, where `N` is a `long`; `c` also holds a `float` and a `double`. The returns are at 3, 15 and 17. -/
private def onObjects : Image where
  entry := 1
  methods := [⟨1, 1, true, false, [.ref (some 1), .bool], some .int32, 0, [],
    [0x4E, 0x02, 0x2D, 0x02, 0x17, 0x2A, 0x02, 0x7B, 0x0A, 0x00, 0x00, 0x00, 0x19, 0x6A, 0x31, 0x02, 0x18, 0x2A, 0x19, 0x2A]⟩]
  externals := []
  fields := [⟨10, 1, .int64⟩, ⟨11, 1, .single⟩, ⟨12, 1, .double⟩]
  classes := [⟨1, [1], false⟩]
  overrides := []
  statics := []

private def notNull : Contract where
  params := [.ref (some 1), .bool]
  returns := some .int32
  observe := [.isNull ⟨.arg 0, [], true⟩]
  requires := .unary .not false (.param 0 .bool)
  ensures := .const (.bool true)

-- issue 166. A start with an object gets to the third return, the one for null to no other. Only the first question is left, and the start that does not fit is no end.
namespace Object
def Extracted.body : Image := onObjects
def contract : Contract := notNull
sel_never 1 10 from [⟨[.ref none], [], [], [], [], []⟩, ⟨[.ref (some 0), .num (.i32 1)], [(1, [(10, .num (.i64 3)), (11, .single 1), (12, .double 2)])], [], [], [], []⟩,
  ⟨[.ref (some 0), .num (.i32 1)], [(1, [(10, .num (.i64 4))])], [], [], [], []⟩] [3, 15, 17]
example : NeverReached contract Extracted.body 1 3 := unreached3
/-- error: Unknown identifier `unreached15` -/
#guard_msgs in example : NeverReached contract Extracted.body 1 15 := unreached15
/-- error: Unknown identifier `unreached17` -/
#guard_msgs in example : NeverReached contract Extracted.body 1 17 := unreached17
end Object

-- Without the command around it the tactic loads the program itself.
example : NeverReached (upTo 3) twoTests 1 4 := by sel_unreached 10

end Selvage.Program.Executor
