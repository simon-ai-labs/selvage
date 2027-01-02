import Selvage.Program

/-!
# Self-tests of the model of programs (ADR-05)

A small program: a class with a number and a link, a class derived from it, and methods that write fields, create
an object, call a virtual method, and create and call a delegate. The kernel runs them, also on null and on two
references to the same object, and `sel_program` proves rules about them. The last part shows bodies and images that
the model refuses.
-/

namespace Selvage.Program.Examples
open Selvage Selvage.Program

-- Only the first read of a field at a new location needs the alias condition.
private def aliasCondition (reads : List (Loc × Nat)) : Term :=
  match readBase (.arg 1) ⟨10, 1, .int64⟩ ⟨[], [], [], [], reads, none⟩ (fun _ _ => .done .tt) with
  | .assume p _ => p
  | .done t => t
  | _ => .ff

example : aliasCondition [(.arg 0, 10), (.arg 1, 11)] =
    .or (.not (.eq (.addr (.arg 1)) (.addr (.arg 0)))) (.eq (.field (.arg 1) 10) (.field (.arg 0) 10)) := by decide +kernel
example : aliasCondition [(.arg 0, 10), (.arg 1, 10)] = .tt := by decide +kernel

-- Joining a call (ADR-38): a path that fails is excluded, what is left to show stands under what the path knows, and otherwise the two answers become one.
private def conditionsOf (yes : Bool) (last : Term → VC) : VC :=
  .fork (.eq (.addr (.arg 0)) (.lit (-1))) .fail (.assume (.le (.lit 0) (.arg 1)) (.fork (.eq (.arg 1) (.lit 3)) (.done (if yes then .tt else .ff)) (last (.eq (.arg 1) (.lit 5)))))

example : answer (conditionsOf true .done) (conditionsOf false fun t => .done t.mkNot) =
    some (.not (.eq (.addr (.arg 0)) (.lit (-1))), .le (.lit 0) (.arg 1), .or (.eq (.arg 1) (.lit 3)) (.eq (.arg 1) (.lit 5))) := by decide +kernel
example : answer (.assume (.eq (.arg 0) (.lit 1)) (.need (.eq (.arg 1) (.lit 1)) (.done .tt))) (.assume (.eq (.arg 0) (.lit 1)) (.need (.eq (.arg 1) (.lit 1)) (.done .ff))) =
    some (.or (.not (.eq (.arg 0) (.lit 1))) (.eq (.arg 1) (.lit 1)), .eq (.arg 0) (.lit 1), .tt) := by decide +kernel
example : answer .fail (.done .tt) = none := by decide +kernel

-- One value for both sides of a branch (ADR-59): `if (arg0) local0 = side;` with these instructions as the side. The frame behind the branch, or none if the sides stay apart.
private def besides (side : List Instr) (path : List (Term × Bool) := []) (regions : List Region := []) : Option (List SVal × List SVal × Nat) :=
  let jump := (List.range side.length).map fun n => (n + 1, side[n]?.getD .ldnull, n + 2)
  let code : List (Nat × Instr × Nat) := (0, .core (.brfalse 90), 1) :: jump ++ [(side.length + 1, .core (.br 90), 80), (90, .core .ret, 91)]
  let frame : SFrame := ⟨⟨1, 1, true, false, [.int32, .int32], some .int32, 0, [.int32], []⟩, ⟨2, code, regions, none⟩, [.i32 (.arg 0), .i32 (.arg 1)], [.i32 (.arg 1)], [.i32 (.arg 0)], 0⟩
  (fuse (fun _ => false) frame ⟨[], [], [], path, [], none⟩ 1 (.core (.brfalse 90))).map fun f => (f.locals, f.stack, f.pc)

private def zero : Term := .eq (.arg 0) (.lit 0)

-- An empty side, and one that leaves the same number: the slot is kept.
example : besides [] = some ([.i32 (.arg 1)], [], 90) := by decide +kernel
example : besides [.core (.ldarg 1), .stloc 0] = some ([.i32 (.arg 1)], [], 90) := by decide +kernel
-- Another number: the slot holds the choice, and what both sides have in common stands in front of it.
example : besides [.core (.ldcI4 5), .stloc 0] = some ([.i32 (.ite zero (.arg 1) (.lit 5))], [], 90) := by decide +kernel
example : besides [.ldloc 0, .core (.ldcI4 5), .core (.binop .sub), .core .pop] = some ([.i32 (.arg 1)], [], 90) := by decide +kernel
-- Neighbours that stay apart: checked arithmetic, a call, a side that returns, a protected region, and a path that already knows the condition.
example : besides [.ldloc 0, .core (.ldcI4 5), .core (.binop .addOvf), .stloc 0] = none := by decide +kernel
example : besides [.core (.ldcI4 5), .call 20, .stloc 0] = none := by decide +kernel
example : besides [.core (.ldcI4 5), .core .ret] = none := by decide +kernel
example : besides [] [(zero, true)] = none := by decide +kernel
-- Two truth values become a truth value, and a sum grows by one choice.
example : Term.mkIte zero (.lit 1) (.lit 0) = .flag zero := by decide +kernel
example : Term.mkIte zero (.add (.arg 1) (.lit 2)) (.arg 1) = .add (.arg 1) (.ite zero (.lit 2) (.lit 0)) := by decide +kernel
-- What the terms and the path decide is not left to show: a sum of choices lies between its least and its greatest value, and a condition that is known makes its choice.
private def points : Term := .add (.ite (.lt (.lit 3) (.arg 0)) (.lit 1) (.lit 0)) (.ite (.lt (.lit 5) (.arg 1)) (.lit 2) (.lit 0))
example : Term.settle [] (.le points (.lit 3)) = .tt := by decide +kernel
example : Term.settle [] (.le points (.lit 2)) = .le points (.lit 2) := by decide +kernel
example : Term.settle [(.lt (.lit 7) (.arg 0), true)] (.le (.lit 1) points) = .tt := by decide +kernel
example : Term.settle [(.lt (.lit 2) (.arg 0), true)] (.le (.lit 1) points) ≠ .tt := by decide +kernel

def cell : Kind := .ref (some 1)

/-- 20 `Pair(a, b) { a.N = 1; b.N = 2; return a.N; }`, 21 `Sub()`, 22 `virtual Id()`, 23 its override in Sub, 24 `new Sub().Id()`,
    25 `v + v` checked, 26 a delegate to 25 called with the argument, 27 `switch`, 28 `a.Id()` on any cell. -/
def image (entry : Nat) : Image where
  entry := entry
  methods := [
    ⟨20, 1, true, false, [cell, cell], some .int64, 0, [],
      [0x5E, 0x02, 0x17, 0x6A, 0x7D, 0x0A, 0x00, 0x00, 0x00, 0x03, 0x18, 0x6A, 0x7D, 0x0A, 0x00, 0x00, 0x00, 0x02, 0x7B, 0x0A, 0x00, 0x00, 0x00, 0x2A]⟩,
    ⟨21, 2, false, false, [.ref (some 2)], none, 0, [], [0x1E, 0x02, 0x28, 0x1E, 0x00, 0x00, 0x00, 0x2A]⟩,
    ⟨22, 1, false, true, [cell], some .int32, 0, [], [0x0A, 0x16, 0x2A]⟩,
    ⟨23, 2, false, false, [.ref (some 2)], some .int32, 0, [], [0x0A, 0x1D, 0x2A]⟩,
    ⟨24, 1, true, false, [], some .int32, 0, [], [0x2E, 0x73, 0x15, 0x00, 0x00, 0x00, 0x6F, 0x16, 0x00, 0x00, 0x00, 0x2A]⟩,
    ⟨25, 1, true, false, [.int32], some .int32, 0, [], [0x12, 0x02, 0x02, 0xD6, 0x2A]⟩,
    ⟨26, 1, true, false, [.int32], some .int32, 0, [],
      [0x4E, 0x14, 0xFE, 0x06, 0x19, 0x00, 0x00, 0x00, 0x73, 0x1F, 0x00, 0x00, 0x00, 0x02, 0x6F, 0x20, 0x00, 0x00, 0x00, 0x2A]⟩,
    ⟨27, 1, true, false, [.int32], some .int32, 0, [],
      [0x52, 0x02, 0x45, 0x02, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00, 0x15, 0x2A, 0x1B, 0x2A, 0x1C, 0x2A]⟩,
    ⟨28, 1, true, false, [cell], some .int32, 0, [], [0x1E, 0x02, 0x6F, 0x16, 0x00, 0x00, 0x00, 0x2A]⟩]
  externals := [(30, .objectInit), (31, .delegateNew), (32, .delegateInvoke [.int32] (some .int32))]
  fields := [⟨10, 1, .int64⟩, ⟨11, 1, cell⟩]
  classes := [⟨1, [1], false⟩, ⟨2, [2, 1], true⟩]
  overrides := [(2, 22, 23)]
  statics := []

/-- The number a run returns, or how it ends otherwise. -/
def outcome : Res → String ⊕ Int
  | .returned (some (.num (.i32 b))) _ => .inr b.toInt
  | .returned (some (.num (.i64 b))) _ => .inr b.toInt
  | .returned (some (.big n)) _ => .inr n
  | .returned _ _ => .inl "returned"
  | .threw _ _ => .inl "threw"
  | .stuck => .inl "stuck"
  | .outOfFuel => .inl "out of fuel"

def start (i : Image) (heap : List Obj) (args : List Value) : String ⊕ Int :=
  match (load i).bind fun p => (enter p i.entry args).map fun f => run p 40 f ⟨heap, fun _ => .ref none, .base⟩ with
  | some r => outcome r
  | none => .inl "no program"

/-- Two objects: one of a class the assembly does not know and that derives from class 1, and one of class 2. -/
def heap : List Obj :=
  [.inst none [1] fun t => if t = 11 then .ref (some 1) else .num (.i64 5), .inst (some 2) [2, 1] fun t => if t = 11 then .ref none else .num (.i64 6)]

def int32 (v : Int) : Value := .num (.i32 (BitVec.ofInt 32 v))

/-! ## Runs -/

example : (load (image 20)).any (·.valid) = true := by decide +kernel

example : start (image 20) heap [.ref (some 0), .ref (some 1)] = .inr 1 := by decide +kernel
-- Two parameters can be the same object; the second store is then seen through the first one.
example : start (image 20) heap [.ref (some 0), .ref (some 0)] = .inr 2 := by decide +kernel
example : start (image 20) heap [.ref none, .ref (some 0)] = .inl "threw" := by decide +kernel
example : start (image 20) heap [.ref (some 0), .ref none] = .inl "threw" := by decide +kernel
-- A virtual call runs the method of the class of the object. For an object of an unknown class there is no answer.
example : start (image 24) [] [] = .inr 7 := by decide +kernel
example : start (image 28) heap [.ref (some 1)] = .inr 7 := by decide +kernel
example : start (image 28) heap [.ref (some 0)] = .inl "stuck" := by decide +kernel
example : start (image 28) heap [.ref none] = .inl "threw" := by decide +kernel
-- `c is Sub`: yes for an object of class 2, no for null and for one of an unknown class derived from class 1.
def asks : Image := { image 29 with methods := ⟨29, 1, true, false, [cell], some .bool, 0, [], [0x2A, 0x02, 0x75, 0x02, 0x00, 0x00, 0x00, 0x14, 0xFE, 0x03, 0x2A]⟩ :: (image 29).methods }
example : [some 0, some 1, none].map (fun a => start asks heap [.ref a]) = [.inr 0, .inr 1, .inr 0] := by decide +kernel
-- `(Sub)c`: the object itself or null; a cast that fails has no answer.
def casts : Image := { image 29 with methods := ⟨29, 1, true, false, [cell], some .bool, 0, [], [0x2A, 0x02, 0x74, 0x02, 0x00, 0x00, 0x00, 0x14, 0xFE, 0x03, 0x2A]⟩ :: (image 29).methods }
example : [some 0, some 1, none].map (fun a => start casts heap [.ref a]) = [.inl "stuck", .inr 1, .inr 0] := by decide +kernel
-- A class the tables do not name has no answer, and the path check refuses it.
example : ((load { asks with classes := [⟨1, [1], false⟩] }).any (·.valid)) = false ∧ ((load asks).any (·.valid)) = true := by decide +kernel
-- A delegate runs its method; an overflow there ends the caller as well.
example : start (image 26) [] [int32 21] = .inr 42 := by decide +kernel
example : start (image 26) [] [int32 (2 ^ 30)] = .inl "threw" := by decide +kernel
-- A switch reads its operand without a sign, so -1 is behind every target.
example : (List.map (fun v => start (image 27) [] [int32 v]) [0, 1, 2, -1]) = [.inr 5, .inr 6, .inr (-1), .inr (-1)] := by decide +kernel
-- An argument of another type does not enter the method.
example : start (image 27) [] [.num (.i64 0)] = .inl "no program" := by decide +kernel

/-! ## Proofs -/

def isTrue (n : Nat) : Expr := .param n .bool
def number (v : Int) : Expr := .const (.int32 (BitVec.ofInt 32 v))

/-- Without null and without two names for one object the first field keeps its 1. -/
def pairRule : Contract where
  params := [cell, cell]
  returns := some .int64
  observe := [.isNull ⟨.arg 0, [], true⟩, .isNull ⟨.arg 1, [], true⟩, .same ⟨.arg 0, [], true⟩ ⟨.arg 1, [], true⟩, .value ⟨.arg 1, [10], false⟩ .int64]
  requires := .binary .and false (.binary .and false (.unary .not false (isTrue 0)) (.unary .not false (isTrue 1))) (.unary .not false (isTrue 2))
  ensures := .binary .and false (.binary .eq false (.result .int64) (.const (.int64 1))) (.binary .eq false (.param 3 .int64) (.const (.int64 2)))

example : pairRule.Obligation (image 20) := by sel_program 40

example : Contract.Obligation ⟨[], some .int32, [], [], .const (.bool true), .binary .eq false (.result .int32) (number 7)⟩ (image 24) := by
  sel_program 40

def twiceRule : Contract where
  params := [.int32]
  returns := some .int32
  observe := [.value ⟨.arg 0, [], true⟩ .int32]
  requires := .binary .and false (.binary .ge false (.param 0 .int32) (number 0)) (.binary .le false (.param 0 .int32) (number 1000))
  ensures := .binary .ge false (.result .int32) (.param 0 .int32)

example : twiceRule.Obligation (image 26) := by sel_program 40

/-! ## Refused images -/

def with28 (locals : List Kind) (token : Nat) (body : List Nat) : Image :=
  { image 28 with methods := [⟨28, 1, true, false, [cell], some .int32, token, locals, body⟩] }

def accepted (i : Image) : Bool := (load i).any (·.valid)

-- A local variable needs its initialisation (0x10 in the header) and the signature the table describes.
def readsLocal (flags token : Nat) : List Nat := [flags, 0x30, 0x01, 0x00, 0x02, 0x00, 0x00, 0x00, token, 0x00, 0x00, 0x11, 0x06, 0x2A]
example : accepted (with28 [.int32] 0x11000003 (readsLocal 0x13 3)) = true := by decide +kernel
example : accepted (with28 [.int32] 0x11000003 (readsLocal 0x03 3)) = false := by decide +kernel
example : accepted (with28 [.int32] 0x11000003 (readsLocal 0x13 4)) = false := by decide +kernel
example : accepted (with28 [.int64] 0x11000003 (readsLocal 0x13 3)) = false := by decide +kernel
-- A call of a method and a field that the tables do not describe; a value where a reference is needed; the end of the body without `ret`.
example : accepted (with28 [] 0 [0x1E, 0x02, 0x6F, 0x16, 0x00, 0x00, 0x00, 0x2A]) = false := by decide +kernel
example : accepted (with28 [] 0 [0x1E, 0x02, 0x7B, 0x63, 0x00, 0x00, 0x00, 0x2A]) = false := by decide +kernel
example : accepted (with28 [] 0 [0x22, 0x16, 0x7B, 0x0A, 0x00, 0x00, 0x00, 0x69, 0x2A]) = false := by decide +kernel
example : accepted (with28 [] 0 [0x06, 0x16]) = false := by decide +kernel
-- The table of a switch must lie inside the body.
example : accepted (with28 [] 0 [0x1E, 0x16, 0x45, 0xFF, 0xFF, 0xFF, 0x7F, 0x2A]) = false := by decide +kernel
-- An opcode outside the profile (0x8C, box).
example : accepted (with28 [] 0 [0x22, 0x02, 0x8C, 0x01, 0x00, 0x00, 0x02, 0x26, 0x2A]) = false := by decide +kernel

/-! ## Two arrays, entry by entry (ADR-10) -/

/-- `static bool Same(int[]? a, int[]? b)`: both null, or the same length and the same numbers. The loop starts at `start` and adds `step`. -/
def numbersImage (start step : Nat) : Image where
  entry := 40
  methods := [⟨40, 1, true, false, [.array .int32, .array .int32], some .bool, 0x11000001, [.int32],
    [0x13, 0x30, 0x03, 0x00, 0x2F, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x11, 0x02, 0x2D, 0x05, 0x03, 0x14, 0xFE, 0x01, 0x2A, 0x03, 0x2C, 0x08,
      0x02, 0x8E, 0x69, 0x03, 0x8E, 0x69, 0x2E, 0x02, 0x16, 0x2A, start, 0x0A, 0x2B, 0x0E, 0x02, 0x06, 0x94, 0x03, 0x06, 0x94, 0x2E, 0x02, 0x16, 0x2A,
      0x06, step, 0x58, 0x0A, 0x06, 0x02, 0x8E, 0x69, 0x32, 0xEC, 0x17, 0x2A]⟩]
  externals := []
  fields := []
  classes := []
  overrides := []
  statics := []

def numbersRule (same : Expr) : Contract where
  params := [.array .int32, .array .int32]
  returns := some .bool
  observe := []
  items := [⟨⟨.arg 0, [], true⟩, ⟨.arg 1, [], true⟩, [.value ⟨.arg 0, [], true⟩ .int32, .value ⟨.arg 1, [], true⟩ .int32], same, false, none, false⟩]
  requires := .const (.bool true)
  ensures := .binary .eq false (.result .bool) (.param 0 .bool)

def equalNumbers : Expr := .binary .eq false (.param 0 .int32) (.param 1 .int32)

example : (numbersRule equalNumbers).Obligation (numbersImage 0x16 0x17) := by sel_program 80

-- A loop that leaves out the first entry, one that leaves out every second, and a rule with another meaning stay open.
private theorem ignore {p : Prop} (_ : p) : True := trivial
example : True := by
  fail_if_success (refine ignore (p := (numbersRule equalNumbers).Obligation (numbersImage 0x17 0x17)) ?_; sel_program 80; done)
  fail_if_success (refine ignore (p := (numbersRule equalNumbers).Obligation (numbersImage 0x16 0x18)) ?_; sel_program 80; done)
  fail_if_success (refine ignore (p := (numbersRule (.binary .le false (.param 0 .int32) (.param 1 .int32))).Obligation (numbersImage 0x16 0x17)) ?_; sel_program 80; done)
  trivial

/-! ## Lists, the comparer that is passed, and any order (ADR-14)

The bodies are what the compiler of the pinned SDK makes of the methods in the comments. -/

def ints : Kind := .list .int32

/-- `for (var i = first; i < a.Count; i++) if (a[i] != b[i]) return false;` after the tests for null and the same length. -/
def positionsImage (first : Nat) : Image where
  entry := 5
  methods := [⟨5, 4, true, false, [ints, ints], some .bool, 0x11000001, [.int32],
    [0x13, 0x30, 0x03, 0x00, 0x40, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x11, 0x02, 0x2C, 0x03, 0x03, 0x2D, 0x05, 0x02, 0x03, 0xFE, 0x01, 0x2A,
      0x02, 0x6F, 0x11, 0x00, 0x00, 0x0A, 0x03, 0x6F, 0x11, 0x00, 0x00, 0x0A, 0x2E, 0x02, 0x16, 0x2A, first, 0x0A, 0x2B, 0x16, 0x02, 0x06, 0x6F,
      0x12, 0x00, 0x00, 0x0A, 0x03, 0x06, 0x6F, 0x12, 0x00, 0x00, 0x0A, 0x2E, 0x02, 0x16, 0x2A, 0x06, 0x17, 0x58, 0x0A, 0x06, 0x02, 0x6F, 0x11,
      0x00, 0x00, 0x0A, 0x32, 0xE1, 0x17, 0x2A]⟩]
  externals := [(0x0A000011, .listCount), (0x0A000012, .listItem .int32 .argumentOutOfRange)]
  fields := []
  classes := []
  overrides := []
  statics := []

/-- `a.SequenceEqual(b, EqualityComparer<int>.Create(Compare))` with `Compare(x, y)` as `ceq` (1) or `clt` (4). -/
def sequenceImage (compare : Nat) : Image where
  entry := 7
  methods := [
    ⟨7, 4, true, false, [ints, ints], some .bool, 0, [],
      [0xA6, 0x02, 0x03, 0x7E, 0x05, 0x00, 0x00, 0x04, 0x25, 0x2D, 0x13, 0x26, 0x14, 0xFE, 0x06, 0x03, 0x00, 0x00, 0x06, 0x73, 0x15, 0x00, 0x00, 0x0A,
        0x25, 0x80, 0x05, 0x00, 0x00, 0x04, 0x14, 0x28, 0x16, 0x00, 0x00, 0x0A, 0x28, 0x01, 0x00, 0x00, 0x2B, 0x2A]⟩,
    ⟨0x06000003, 4, true, false, [.int32, .int32], some .bool, 0, [], [0x16, 0x02, 0x03, 0xFE, compare, 0x2A]⟩]
  externals := [(0x0A000015, .delegateNew), (0x0A000016, .comparerNew), (0x2B000001, .sequenceEqual)]
  fields := []
  classes := []
  overrides := []
  statics := [(0x04000005, .cache 0x06000003 false)]

/-- The same length, and `Count(a, a[i]) == Count(b, a[i])` for every `i`; `Count` begins at `first` and adds `step` for every hit. -/
def anyOrderImage (first step : Nat) : Image where
  entry := 15
  methods := [
    ⟨15, 4, true, false, [ints, ints], some .bool, 0x11000001, [.int32],
      [0x13, 0x30, 0x04, 0x00, 0x41, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x11, 0x02, 0x6F, 0x11, 0x00, 0x00, 0x0A, 0x03, 0x6F, 0x11, 0x00, 0x00, 0x0A,
        0x2E, 0x02, 0x16, 0x2A, 0x16, 0x0A, 0x2B, 0x22, 0x02, 0x02, 0x06, 0x6F, 0x12, 0x00, 0x00, 0x0A, 0x28, 0x0D, 0x00, 0x00, 0x06, 0x03, 0x02, 0x06,
        0x6F, 0x12, 0x00, 0x00, 0x0A, 0x28, 0x0D, 0x00, 0x00, 0x06, 0x2E, 0x02, 0x16, 0x2A, 0x06, 0x17, 0x58, 0x0A, 0x06, 0x02, 0x6F, 0x11, 0x00, 0x00,
        0x0A, 0x32, 0xD5, 0x17, 0x2A]⟩,
    ⟨0x0600000D, 4, true, false, [ints, .int32], some .int32, 0x11000002, [.int32, .int32],
      [0x13, 0x30, 0x02, 0x00, 0x23, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x11, 0x16, 0x0A, first, 0x0B, 0x2B, 0x12, 0x02, 0x07, 0x6F, 0x12, 0x00, 0x00,
        0x0A, 0x03, 0x33, 0x04, 0x06, step, 0x58, 0x0A, 0x07, 0x17, 0x58, 0x0B, 0x07, 0x02, 0x6F, 0x11, 0x00, 0x00, 0x0A, 0x32, 0xE5, 0x06, 0x2A]⟩]
  externals := [(0x0A000011, .listCount), (0x0A000012, .listItem .int32 .argumentOutOfRange)]
  fields := []
  classes := []
  overrides := []
  statics := []

/-- Three lists: 1 2 2, 2 1 2 and 1 1 2. -/
def lists : List Obj := [.list .int32 [int32 1, int32 2, int32 2], .list .int32 [int32 2, int32 1, int32 2], .list .int32 [int32 1, int32 1, int32 2]]

def answers (i : Image) (pairs : List (Option Nat × Option Nat)) : List (String ⊕ Int) :=
  match load i with
  | some p => pairs.map fun (a, b) => match enter p i.entry [.ref a, .ref b] with
    | some f => outcome (run p 400 f ⟨lists, fun _ => .ref none, .base⟩)
    | none => .inl "no program"
  | none => []

example : answers (positionsImage 0x16) [(some 0, some 0), (some 0, some 1), (none, none), (some 0, none)] = [.inr 1, .inr 0, .inr 1, .inr 0] := by
  decide +kernel
-- `SequenceEqual` throws for null. With `clt` the first pair decides.
example : answers (sequenceImage 1) [(some 0, some 0), (some 0, some 1), (none, some 0), (some 0, none)] =
    [.inr 1, .inr 0, .inl "threw", .inl "threw"] := by decide +kernel
example : answers (sequenceImage 4) [(some 0, some 0), (some 0, some 1)] = [.inr 0, .inr 0] := by decide +kernel
-- The same entries, but not equally often, are something else.
example : answers (anyOrderImage 0x16 0x17) [(some 0, some 1), (some 0, some 2), (some 2, some 0), (some 0, none)] =
    [.inr 1, .inr 0, .inr 0, .inl "threw"] := by decide +kernel

/-- The result is the comparison of the lists, for all lists that exist or, with `free`, also for null. -/
def listsRule (same : Expr) (anyOrder : Bool) (free : Bool := false) : Contract where
  params := [ints, ints]
  returns := some .bool
  observe := [.isNull ⟨.arg 0, [], true⟩, .isNull ⟨.arg 1, [], true⟩]
  items := [⟨⟨.arg 0, [], true⟩, ⟨.arg 1, [], true⟩, [.value ⟨.arg 0, [], true⟩ .int32, .value ⟨.arg 1, [], true⟩ .int32], same, anyOrder, none, false⟩]
  requires := if free then .const (.bool true) else .binary .and false (.unary .not false (isTrue 0)) (.unary .not false (isTrue 1))
  ensures := .binary .eq false (.result .bool) (.param 2 .bool)

example : (listsRule equalNumbers false true).Obligation (positionsImage 0x16) := by sel_program 80
example : (listsRule equalNumbers false).Obligation (sequenceImage 1) := by sel_program 40
example : (listsRule (.binary .lt false (.param 0 .int32) (.param 1 .int32)) false).Obligation (sequenceImage 4) := by sel_program 40
example : (listsRule equalNumbers true).Obligation (anyOrderImage 0x16 0x17) := by sel_program 80

-- Open stay: a loop that leaves out the first position; another comparer than the rule; null for `SequenceEqual`; the order where the
-- rule leaves it free, and the other way round; counting without the first entry; and a method that counts two for one.
example : True := by
  fail_if_success (refine ignore (p := (listsRule equalNumbers false true).Obligation (positionsImage 0x17)) ?_; sel_program 80; done)
  fail_if_success (refine ignore (p := (listsRule equalNumbers false).Obligation (sequenceImage 4)) ?_; sel_program 40; done)
  fail_if_success (refine ignore (p := (listsRule equalNumbers false true).Obligation (sequenceImage 1)) ?_; sel_program 40; done)
  fail_if_success (refine ignore (p := (listsRule equalNumbers true).Obligation (sequenceImage 1)) ?_; sel_program 40; done)
  fail_if_success (refine ignore (p := (listsRule equalNumbers true true).Obligation (positionsImage 0x16)) ?_; sel_program 80; done)
  fail_if_success (refine ignore (p := (listsRule equalNumbers false).Obligation (anyOrderImage 0x16 0x17)) ?_; sel_program 80; done)
  fail_if_success (refine ignore (p := (listsRule equalNumbers true).Obligation (anyOrderImage 0x17 0x17)) ?_; sel_program 80; done)
  fail_if_success (refine ignore (p := (listsRule equalNumbers true).Obligation (anyOrderImage 0x16 0x18)) ?_; sel_program 80; done)
  trivial

-- issue 567: no proof is found for a comparison with a bound or for a number of entries, and none for a wrong one.
example : True := by
  fail_if_success (refine ignore (p := { listsRule equalNumbers false true with items := (listsRule equalNumbers false).items.map ({ · with upTo := some (.isNull ⟨.arg 0, [], true⟩) }) }.Obligation (positionsImage 0x16)) ?_; sel_program 80; done)
  fail_if_success (refine ignore (p := { listsRule equalNumbers false true with items := (listsRule equalNumbers false).items.map ({ · with count := true }) }.Obligation (positionsImage 0x16)) ?_; sel_program 80; done)
  trivial

/-! `foreach` over a list (ADR-80). -/

/-- `var n = 0; foreach (var x in a) n = x; return n;` with these bytes in the place of those at some offsets of the code, as C# writes it with optimization. Behind the three variables of the method
    stand the one for the number and the one for the length. -/
private def eachImage (changed : List (Nat × Nat) := []) (maxStack : Nat := 1) (number : Kind := .int32) : Image where
  entry := 1
  methods := [
    ⟨1, 9, true, false, [ints], some .int32, 0x11000001, [.int32, ints, .int32, number, .int32],
      [0x1B, 0x30, maxStack, 0, 48, 0, 0, 0, 1, 0, 0, 0x11] ++
      ([0x16, 0x0A, 0x02, 0x6F, 1, 0, 0, 0x0A, 0x0B, 0x2B, 0x0A, 0x12, 1, 0x28, 2, 0, 0, 0x0A, 0x0C, 0x08, 0x0A, 0x12, 1, 0x28, 3, 0, 0, 0x0A, 0x2D, 0xED, 0xDE, 0x0E,
        0x12, 1, 0xFE, 0x16, 1, 0, 0, 0x1B, 0x6F, 4, 0, 0, 0x0A, 0xDC, 0x06, 0x2A].zipIdx.map fun (b, at') => (assoc changed at').getD b) ++
      [0x01, 0x10, 0, 0, 2, 0, 9, 0, 23, 32, 0, 14, 0, 0, 0, 0]⟩,
    ⟨0x0A000001, 0, false, false, [ints], some .int32, 0, [], [0x1E, 0x02, 0x6F, 0, 0, 0, 0x80, 0x2A]⟩,
    ⟨0x0A000002, 0, true, false, [ints, .int32], some .int32, 0, [], [0x2A, 0x02, 0x03, 0x17, 0x59, 0x6F, 5, 0, 0, 0x80, 0x2A]⟩,
    ⟨0x0A000003, 0, true, false, [ints, .int32, .int32], some .int32, 0, [],
      [0x66, 0x02, 0x6F, 0, 0, 0, 0x80, 0x04, 0x2E, 0x06, 0x73, 1, 0, 0, 0x7C, 0x7A, 0x03, 0x04, 0x32, 0x02, 0x16, 0x2A, 0x03, 0x17, 0x58, 0x2A]⟩]
  externals := [(0x0A000001, .eachStart), (0x0A000002, .eachEntry), (0x0A000003, .eachNext), (0x0A000004, .eachEnd), (0x80000000, .listCount), (0x80000005, .listItem .int32 .other), (0x7C000001, .exception .invalidOperation 0)]
  fields := []
  classes := []
  overrides := []
  statics := []

-- A query makes a fresh sequence, but its append is conservatively refused alongside a list enumerator.
example : External.changesList (.sequenceNew true .int32) = false := by decide +kernel
example : External.changesList (.sequenceAdd .int32) = true := by decide +kernel
example : ({ eachImage with externals := eachImage.externals ++ [(0x74010014, External.sequenceAdd .int32)] }).keepsLists = false := by decide +kernel

private def last (i : Image) (list : Option Nat) : String ⊕ Int :=
  match load i with
  | some p => if !p.valid then .inl "not valid" else match enter p i.entry [.ref list] with
    | some f => outcome (run p 400 f ⟨.list .int32 [] :: lists, fun _ => .ref none, .base⟩)
    | none => .inl "no program"
  | none => .inl "not loaded"

example : [none, some 0, some 1, some 3].map (last eachImage) = [.inl "threw", .inr 0, .inr 2, .inr 2] := by decide +kernel
-- The header allows one value on the stack, and without it the code of the assembly itself is not valid.
example : last (eachImage [] 0) (some 1) = .inl "not valid" := by decide +kernel
-- `MoveNext` after one of three entries and after the last one, and where the list had two entries when the loop began, also at the end.
example : ([(1, 3), (3, 3), (1, 2), (3, 2)].map fun (p, count) => match load eachImage with
  | some q => (enter q 0x0A000003 [.ref (some 0), int32 p, int32 count]).map fun f => outcome (run q 400 f ⟨lists, fun _ => .ref none, .base⟩)
  | none => none) = [some (.inr 2), some (.inr 0), some (.inl "threw"), some (.inl "threw")] := by decide +kernel
-- No variable for the number.
example : last (eachImage [] 1 .int64) (some 1) = .inl "not valid" := by decide +kernel
-- No valid code is any other use of the enumerator: `get_Current` before `MoveNext`; `MoveNext` once more after the end; a jump to the call behind the address; a store to
-- the variable for the number, a load of it, and a load of the enumerator.
example : [[(10, 0x00)], [(31, 0xF5)], [(10, 0x0C)], [(20, 0x0D)], [(19, 0x09)], [(19, 0x07)]].map (fun c => last (eachImage c) (some 1)) = List.replicate 6 (.inl "not valid") := by decide +kernel
-- An entry that is not asked from the first one on: the loop begins without a new enumerator.
example : last (eachImage [(3, 0x00), (4, 0x00), (5, 0x00), (6, 0x00), (7, 0x00)]) (some 1) = .inl "not valid" := by decide +kernel

/-- The same members in another method, which returns 0, with this many enumerators. -/
private def eachOther (enumerators : Nat) (code sections : List Nat) : Image := { eachImage with
  methods := ⟨1, 9, true, false, [ints], some .int32, 0x11000001, .int32 :: List.replicate enumerators ints ++ List.replicate (2 * enumerators) .int32,
    [0x1B, 0x30, 1, 0, code.length, 0, 0, 0, 1, 0, 0, 0x11] ++ code ++ List.replicate ((4 - code.length % 4) % 4) 0 ++ sections⟩ :: eachImage.methods.tail }
/-- `foreach (var x in a) foreach (var y in a) { }`, with the enumerator of the inner loop in this variable. -/
private def eachInside (inner : Nat) : Image := eachOther inner
  [0x02, 0x6F, 1, 0, 0, 0x0A, 0x0B, 0x2B, 0x25, 0x12, 1, 0x28, 2, 0, 0, 0x0A, 0x26, 0x02, 0x6F, 1, 0, 0, 0x0A, 0x0A + inner, 0x2B, 0x08, 0x12, inner, 0x28, 2, 0, 0, 0x0A, 0x26,
    0x12, inner, 0x28, 3, 0, 0, 0x0A, 0x2D, 0xEF, 0xDE, 0x01, 0xDC, 0x12, 1, 0x28, 3, 0, 0, 0x0A, 0x2D, 0xD2, 0xDE, 0x01, 0xDC, 0x16, 0x2A]
  [0x01, 0x1C, 0, 0, 2, 0, 24, 0, 21, 45, 0, 1, 0, 0, 0, 0, 2, 0, 7, 0, 50, 57, 0, 1, 0, 0, 0, 0]
example : last (eachInside 2) (some 1) = .inr 0 := by decide +kernel
-- In the same variable the inner enumerator has come to its end where the outer loop goes on. .NET ends that loop then, and the number would begin again.
example : last (eachInside 1) (some 1) = .inl "not valid" := by decide +kernel
-- Two `try` that begin at one place: the first loop leaves only the inner one, and the second asks the same enumerator again.
example : last (eachOther 1 [0x02, 0x6F, 1, 0, 0, 0x0A, 0x0B, 0x00, 0x12, 1, 0x28, 3, 0, 0, 0x0A, 0x2D, 0xF7, 0xDE, 0x01, 0xDC, 0x12, 1, 0x28, 3, 0, 0, 0x0A, 0x2D, 0xF7, 0xDE, 0x01, 0xDC, 0x16, 0x2A]
  [0x01, 0x1C, 0, 0, 2, 0, 7, 0, 12, 19, 0, 1, 0, 0, 0, 0, 2, 0, 7, 0, 24, 31, 0, 1, 0, 0, 0, 0]) (some 1) = .inl "not valid" := by decide +kernel

/-! ## What a condition over entries means (ADR-73, issue 567)

The call has a list, a number and a second list; `after` is the heap after it. `read` evaluates the comparison of the first list with itself. -/

/-- The first entry is less than what this place has. -/
def lessThan (limit : Place) (list : Place := ⟨.arg 0, [], true⟩) (upTo : Option Observation := none) (count : Bool := false) : Items :=
  ⟨list, list, [.value ⟨.arg 0, [], false⟩ .int32, .value limit .int32], .binary .lt false (.param 0 .int32) (.param 1 .int32), false, upTo, count⟩

def readOf (c : Items) (list : Option Nat) (k : Int) (result : Option Value := none) : Val :=
  c.read (image 20) ⟨[.ref list, int32 k, .ref (some 1)], [.list .int32 [int32 1, int32 5, int32 2], .list .int32 []], [.list .int32 [int32 1, int32 9, int32 2], .list .int32 []], result, .base⟩

-- Argument `n` of the call is argument `n + 2` of the condition: 1, 5 and 2 are all below 6, and not all below 5. No entry is below nothing.
example : [6, 5].map (readOf (lessThan ⟨.arg 3, [], true⟩) (some 0)) = [.bool true, .bool false] := by decide +kernel
example : readOf (lessThan ⟨.arg 3, [], true⟩) (some 1) 0 = .bool true := by decide +kernel
-- Two null references are the same; that null has no entries is said by the length, which the clause reads beside this.
example : readOf (lessThan ⟨.arg 3, [], true⟩) none 0 = .bool true := by decide +kernel
-- The list before the call or after it, where 5 has become 9.
example : [true, false].map (fun old => readOf (lessThan ⟨.arg 3, [], true⟩ ⟨.arg 0, [], old⟩) (some 0) 6) = [.bool true, .bool false] := by decide +kernel
-- The result of the call. Before it there is none, and then the condition has no value, which counts as not met.
example : [some (int32 6), some (int32 5), none].map (fun r => readOf (lessThan ⟨.result, [], false⟩) (some 0) 0 r) = [.bool true, .bool false, .bool false] := by decide +kernel
-- A place that does not exist for an entry: not met, and without an entry nothing is asked. So the frontend refuses what can be missing.
example : [some 0, some 1].map (fun l => readOf (lessThan ⟨.arg 9, [], true⟩) l 0) = [.bool false, .bool true] := by decide +kernel
-- A bound: none or a negative one is no entry, one above the length is all of them; one that is no `int` has no value, and that is no `Bool`.
example : [-2147483648, -1, 0, 1, 2, 3, 2147483647].map (readOf (lessThan ⟨.arg 1, [], false⟩ (upTo := some (.value ⟨.arg 1, [], true⟩ .int32))) (some 0)) =
    [.bool true, .bool true, .bool true, .bool false, .bool false, .bool false, .bool false] := by decide +kernel
example : readOf (lessThan ⟨.arg 3, [], true⟩ (upTo := some (.isNull ⟨.arg 0, [], true⟩))) (some 0) 9 = missing .bool := by decide +kernel
-- How many entries meet it, all or those before the bound. Null has no number of them.
example : [0, 2, 3, 6].map (readOf (lessThan ⟨.arg 3, [], true⟩ (count := true)) (some 0)) = [.int32 0, .int32 1, .int32 2, .int32 3] := by decide +kernel
example : [-1, 0, 2, 3].map (readOf (lessThan ⟨.arg 3, [], true⟩ (upTo := some (.value ⟨.arg 1, [], true⟩ .int32)) (count := true)) (some 0)) = [.int32 0, .int32 0, .int32 1, .int32 2] := by decide +kernel
example : [none, some 1].map (fun l => readOf (lessThan ⟨.arg 3, [], true⟩ (count := true)) l 6) = [missing .int32, .int32 0] := by decide +kernel

/-! ## What an entry at a computed position means (ADR-79, issue 580)

The call has a list, a number and an object whose field 10 holds a number. Before the call the list is 10, 20, 30 and the field is 0;
after it the list is 11, 21, 31 and the field is 2. Entries of the second list are the object and null. -/

def chosen (list : Option Nat) (k : Int) (place position : Place) (fields : List Nat := []) (ty : Option Ty := some .int32) (result : Option Value := none) : Val :=
  (Observation.entry place position fields ty).read { image 20 with fields := [⟨10, 1, .int32⟩] } ⟨[.ref list, int32 k, .ref (some 1)],
    [.list .int32 [int32 10, int32 20, int32 30], .inst (some 1) [1] fun _ => int32 0, .list (.ref (some 1)) [.ref (some 1), .ref none]],
    [.list .int32 [int32 11, int32 21, int32 31], .inst (some 1) [1] fun _ => int32 2, .list (.ref (some 1)) [.ref (some 1), .ref none]], result, .base⟩

-- The entry at the position, and nothing before the first and beyond the last one.
example : [-2147483648, -1, 0, 1, 2, 3, 2147483647].map (chosen (some 0) · ⟨.arg 0, [], true⟩ ⟨.arg 1, [], true⟩) =
    [missing .int32, missing .int32, .int32 10, .int32 20, .int32 30, missing .int32, missing .int32] := by decide +kernel
-- Null has no entry, and an object that is no list has none.
example : [none, some 1, some 9].map (chosen · 0 ⟨.arg 0, [], true⟩ ⟨.arg 1, [], true⟩) = [missing .int32, missing .int32, missing .int32] := by decide +kernel
-- The position before the call is 0 and after it 2. Each of the two places chooses for itself.
example : [(true, true), (true, false), (false, true), (false, false)].map (fun (l, p) => chosen (some 0) 9 ⟨.arg 0, [], l⟩ ⟨.arg 2, [10], p⟩) =
    [.int32 10, .int32 30, .int32 11, .int32 31] := by decide +kernel
-- The result is a position. Before the call there is none.
example : [some (int32 1), none].map (fun r => chosen (some 0) 9 ⟨.arg 0, [], false⟩ ⟨.result, [], false⟩ [] (some .int32) r) = [.int32 21, missing .int32] := by decide +kernel
-- Behind the entry its fields are read in the heap of the list. Null has none, but one can ask whether it is there.
example : [true, false].map (fun l => chosen (some 2) 0 ⟨.arg 0, [], l⟩ ⟨.arg 1, [], true⟩ [10]) = [.int32 0, .int32 2] := by decide +kernel
example : chosen (some 2) 1 ⟨.arg 0, [], true⟩ ⟨.arg 1, [], true⟩ [10] = missing .int32 := by decide +kernel
example : [0, 1, 2, -1].map (chosen (some 2) · ⟨.arg 0, [], true⟩ ⟨.arg 1, [], true⟩ [] none) = [.bool false, .bool true, missing .bool, missing .bool] := by decide +kernel
-- A position that is no `int` and a value of another type have no value.
example : chosen (some 0) 0 ⟨.arg 0, [], true⟩ ⟨.arg 2, [], true⟩ = missing .int32 := by decide +kernel
example : chosen (some 0) 0 ⟨.arg 0, [], true⟩ ⟨.arg 1, [], true⟩ [] (some .int64) = missing .int64 := by decide +kernel
example : chosen (some 0) 0 ⟨.arg 0, [], true⟩ ⟨.arg 1, [], true⟩ [] none = missing .bool := by decide +kernel

/-! ## A condition over the entries of the result (ADR-76, issue 570) -/

-- Null, a list without entries, and the list of the caller, read after the call and not before it. What was not there before the call has no value.
example : [.ref none, .ref (some 1), .ref (some 0)].map (fun r => readOf (lessThan ⟨.arg 3, [], true⟩ ⟨.result, [], false⟩) none 6 (some r)) = [.bool true, .bool true, .bool false] := by decide +kernel
example : readOf (lessThan ⟨.arg 3, [], true⟩ ⟨.result, [], false⟩) none 6 (some (.ref (some 2))) = missing .bool := by decide +kernel
example : readOf (lessThan ⟨.arg 3, [], true⟩ ⟨.result, [], false⟩) none 6 = missing .bool := by decide +kernel

/-- Returns its list. -/
def backImage : Image where
  entry := 40
  methods := [⟨40, 1, true, false, [ints], some ints, 0, [], [0x0A, 0x02, 0x2A]⟩]
  externals := []
  fields := []
  classes := []
  overrides := []
  statics := []

/-- If every entry of the list is above `a`, every entry of the result is above `b`. Null is allowed. -/
def backRule (a b : Int) : Contract :=
  let above := fun (n : Int) (list : Place) => Items.mk list list [.value ⟨.arg 0, [], false⟩ .int32] (.binary .gt false (.param 0 .int32) (.const (.int32 (BitVec.ofInt 32 n)))) false none false
  ⟨[ints], some ints, [], [above a ⟨.arg 0, [], true⟩, above b ⟨.result, [], false⟩], .param 0 .bool, .param 1 .bool⟩

example : (backRule 0 0).Obligation backImage := by sel_program 20
example : (backRule 5 3).Obligation backImage := by sel_program 20
-- A stronger condition for the result stays open.
example : True := by
  fail_if_success (refine ignore (p := (backRule 3 5).Obligation backImage) ?_; sel_program 20; done)
  trivial

-- A method that returns null: a clause that allows null and otherwise asks for a length is proven, and one that only asks for the length is not.
private def nullRule (free : Bool) : Contract :=
  let two := Expr.binary .eq false (.param 1 .int32) (.const (.int32 2))
  ⟨[ints], some ints, [.isNull ⟨.result, [], false⟩, .value ⟨.result, [lengthStep], false⟩ .int32], [], .const (.bool true), if free then .binary .or false (.param 0 .bool) two else two⟩
private def nullImage : Image := { backImage with methods := [⟨40, 1, true, false, [ints], some ints, 0, [], [0x0A, 0x14, 0x2A]⟩] }
example : (nullRule true).Obligation nullImage := by sel_program 20
example : True := by
  fail_if_success (refine ignore (p := (nullRule false).Obligation nullImage) ?_; sel_program 20; done)
  trivial

/-! A start named as data, for `requires a.N > 5` on a cell. -/

private def above (observed : Place) : Contract where
  params := [cell, .bool]
  returns := none
  observe := [.value observed .int64]
  requires := .binary .gt false (.param 0 .int64) (.const (.int64 5))
  ensures := .const (.bool true)
private def anyCell : Contract := ⟨[cell], none, [], [], .const (.bool true), .const (.bool true)⟩
private def withStatics : Image := { image 20 with statics := [(40, .instance 1), (41, .cache 25 true)] }
private def meets (s : Start) (c : Contract := above ⟨.arg 0, [10], true⟩) (i : Image := image 20) : Bool := s.check c i

example : (above ⟨.arg 0, [10], true⟩).Satisfiable (image 20) := Start.satisfies ⟨[.ref (some 0), .num (.i32 1)], [(1, [(10, .num (.i64 6))])], [], [], [], []⟩ (by decide +kernel)
-- The value does not satisfy the clause; null has no field; a derived class will do.
example : meets ⟨[.ref (some 0), .num (.i32 1)], [(1, [(10, .num (.i64 5))])], [], [], [], []⟩ = false := by decide +kernel
example : meets ⟨[.ref none, .num (.i32 1)], [], [], [], [], []⟩ = false := by decide +kernel
example : meets ⟨[.ref (some 0), .num (.i32 1)], [(2, [(10, .num (.i64 6))])], [], [], [], []⟩ = true := by decide +kernel
-- Wrong types: of an argument, of a field, a reference to nothing, too few arguments, an unknown class.
example : meets ⟨[.ref (some 0), .num (.i32 2)], [(1, [(10, .num (.i64 6))])], [], [], [], []⟩ = false := by decide +kernel
example : meets ⟨[.ref (some 0), .num (.i32 1)], [(1, [(10, .num (.i64 6)), (11, .num (.i32 0))])], [], [], [], []⟩ = false := by decide +kernel
example : meets ⟨[.ref (some 0), .num (.i32 1)], [(1, [(10, .num (.i64 6)), (11, .ref (some 1))])], [], [], [], []⟩ = false := by decide +kernel
example : meets ⟨[.ref (some 0)], [(1, [(10, .num (.i64 6))])], [], [], [], []⟩ = false := by decide +kernel
example : meets ⟨[.ref (some 0), .num (.i32 1)], [(3, [(10, .num (.i64 6))])], [], [], [], []⟩ = false := by decide +kernel
-- `this` is never null, and a static field that always holds an object is not null either.
example : meets ⟨[.ref none], [], [], [], [], []⟩ anyCell (image 22) = false := by decide +kernel
example : meets ⟨[.ref none], [], [], [], [], []⟩ anyCell (image 20) = true := by decide +kernel
example : meets ⟨[.ref none], [], [], [], [], []⟩ anyCell withStatics = false := by decide +kernel
example : meets ⟨[.ref none], [(1, [])], [(40, .ref (some 0))], [], [], []⟩ anyCell withStatics = true := by decide +kernel

-- Arrays lie behind the objects: a precondition about the entries, entries of the wrong type, another type of entry, a missing array.
private def sameNumbers : Contract := { numbersRule equalNumbers with requires := .param 0 .bool }
private def arrays (args : List Value) (made : List (Bool × Kind × List Value)) (c : Contract := sameNumbers) : Bool :=
  Start.check ⟨args, [], [], made, [], []⟩ c (numbersImage 0x16 0x17)
private def seven : List Value := [.num (.i32 7)]

example : sameNumbers.Satisfiable (numbersImage 0x16 0x17) :=
  Start.satisfies ⟨[.ref (some 0), .ref (some 1)], [], [], [(false, .int32, [.num (.i32 7)]), (false, .int32, [.num (.i32 7)])], [], []⟩ (by decide +kernel)
example : arrays [.ref none, .ref none] [] = true := by decide +kernel
example : arrays [.ref (some 0), .ref none] [(false, .int32, seven)] = false := by decide +kernel
example : arrays [.ref (some 0), .ref (some 1)] [(false, .int32, seven), (false, .int32, [])] = false := by decide +kernel
example : arrays [.ref (some 0), .ref (some 0)] [(false, .int32, [.num (.i64 7)])] = false := by decide +kernel
example : arrays [.ref (some 0), .ref (some 0)] [(false, .int64, [.num (.i64 7)])] = false := by decide +kernel
example : arrays [.ref (some 0), .ref (some 0)] [] = false := by decide +kernel

-- A list is no array, and the other way round.
private def someLists (list : Bool) : Bool :=
  Start.check ⟨[.ref (some 0), .ref (some 0)], [], [], [(list, .int32, seven)], [], []⟩ (listsRule equalNumbers false) (sequenceImage 1)
example : someLists true = true := by decide +kernel
example : someLists false = false := by decide +kernel
example : arrays [.ref (some 0), .ref (some 0)] [(true, .int32, seven)] = false := by decide +kernel

/-! Comparing contracts: `result = a.N + 1` for `a.N > 5`, stronger and weaker. -/

private def promise (pre post : Expr) : Contract := ⟨[cell], some .int64, [.value ⟨.arg 0, [10], true⟩ .int64, .value ⟨.arg 0, [10], false⟩ .int64], [], pre, post⟩
private def least (n : Int) : Expr := .binary .gt false (.param 0 .int64) (.const (.int64 (BitVec.ofInt 64 n)))
private def next : Expr := .binary .eq false (.result .int64) (.binary .add true (.param 0 .int64) (.const (.int64 1)))
private def unchanged : Expr := .binary .eq false (.param 0 .int64) (.param 1 .int64)

private def old : Contract := promise (least 5) next
private def wider : Contract := promise (least 4) next
private def stronger : Contract := promise (least 5) (.binary .and false next unchanged)
private def readsAfter : Contract := promise (.binary .gt false (.param 1 .int64) (.const (.int64 5))) next
example : Refines wider old := by unfold wider old promise least next; sel_refines
example : Refines stronger old := by unfold stronger old promise least next unchanged; sel_refines
-- The other way round something is missing.
example : ¬ Refines old wider := fun h =>
  absurd (h.2 [.int64 5, .int64 5] none rfl (by intro i o v ho hv; match i, ho, hv with
    | 0, ho, hv => cases ho; cases hv; exact .inl rfl
    | 1, ho, hv => cases ho; cases hv; exact .inl rfl) (by intro v h; cases h) (by decide +kernel)).1 (by decide +kernel)
example : comparable readsAfter old = false := by decide +kernel
-- Contracts about the entries of arrays are not compared.
example : comparable (numbersRule equalNumbers) (numbersRule equalNumbers) = false := by decide +kernel

/-! Every case is run: the intervals a precondition leaves, and what they do not use. -/

private def at0 (op : Op2) (n : Int) : Expr := .binary op false (.param 0 .int32) (.const (.int32 (BitVec.ofInt 32 n)))
example : span 0 (.binary .and false (at0 .ge 1) (at0 .lt 13)) = (1, 12) := by decide +kernel
example : span 0 (.binary .or false (at0 .eq 7) (at0 .eq 3)) = (3, 7) := by decide +kernel
example : span 0 (.binary .lt false (.const (.int32 5)) (.param 0 .int32)) = (6, always.2) := by decide +kernel
example : span 1 (at0 .eq 3) = always := by decide +kernel
example : Kind.int32.values (-1, 1) = [.num (.i32 (-1)), .num (.i32 0), .num (.i32 1)] := by decide +kernel
example : (Kind.int32.values (2 ^ 31 - 1, 2 ^ 40)).length = 1 := by decide +kernel

-- Arrays are no small range, whatever the rule says about them.
example : (load (numbersImage 0x16 0x17)).any (allCases (numbersRule equalNumbers) · 80) = false := by decide +kernel

-- A call that reads the heap is no small range either, although it is a plain `call`.
example : (load (sequenceImage 1)).any (fun p => p.image.externals.all (·.2.isFree)) = false := by decide +kernel

/-! ## Integers of every width and sign (issue 45), division and products (issue 25) -/

/-- A static method on numbers alone: parameters, result, body. -/
def numbers (params : List Kind) (returns : Kind) (body : List Nat) : Image where
  entry := 1
  methods := [⟨1, 9, true, false, params, some returns, 0, [], body⟩]
  externals := []
  fields := []
  classes := []
  overrides := []
  statics := []

private def bin (op : Op2) (a b : Expr) : Expr := .binary op false a b

/-- `(byte)(b & 15)`: the digits are the remainder. -/
def nibble : Contract := ⟨[.num .u8], some (.num .u8), [.value ⟨.arg 0, [], true⟩ .int32], [], .const (.bool true),
  bin .eq (.result .int32) (bin .rem (.param 0 .int32) (.const (.int32 16)))⟩
example : nibble.Obligation (numbers [.num .u8] (.num .u8) [0x16, 0x02, 0x1F, 0x0F, 0x5F, 0x2A]) := by sel_program 20

/-- `a / b` for positive divisors: the product with the divisor does not exceed `a`. -/
def share : Contract := ⟨[.num .u32, .num .u32], some (.num .u32), [.value ⟨.arg 0, [], true⟩ .uint32, .value ⟨.arg 1, [], true⟩ .uint32], [],
  bin .and (bin .gt (.param 1 .uint32) (.const (.uint32 0))) (bin .le (.param 0 .uint32) (.const (.uint32 1000))),
  bin .le (bin .mul (.result .uint32) (.param 1 .uint32)) (.param 0 .uint32)⟩
example : share.Obligation (numbers [.num .u32, .num .u32] (.num .u32) [0x12, 0x02, 0x03, 0x5C, 0x2A]) := by sel_program 20

private def against (op : Op2) (n : BitVec 32) (p : Expr) : Expr := bin op p (.const (.int32 n))
private def within (n : BitVec 32) (p : Expr) : Expr := bin .and (against .ge (-n) p) (against .le n p)
/-- One or two numbers of `int`, and `r op n`. -/
private def squareOf (count : Nat) (pre : Expr) (op : Op2) (n : BitVec 32) : Contract :=
  ⟨List.replicate count .int32, some .int32, (List.range count).map fun i => .value ⟨.arg i, [], true⟩ .int32, [], pre, against op n (.result .int32)⟩
private def oneNumber := squareOf 1 (within 1000 (.param 0 .int32))
private def twoNumbers := squareOf 2 (bin .and (within 1000 (.param 0 .int32)) (within 1000 (.param 1 .int32)))
/-- `x * x`, `checked(x * x)`, `x * x + y * y`, `(x - y) * (x - y)` and `x * x - 2 * x * y + y * y` (issue 175). -/
example : (oneNumber .ge 0).Obligation (numbers [.int32] .int32 [0x12, 0x02, 0x02, 0x5A, 0x2A]) := by sel_program 20
example : (squareOf 1 (within 46340 (.param 0 .int32)) .ge 0).Obligation (numbers [.int32] .int32 [0x12, 0x02, 0x02, 0xD8, 0x2A]) := by sel_program 20
example : (twoNumbers .ge 0).Obligation (numbers [.int32, .int32] .int32 [0x22, 0x02, 0x02, 0x5A, 0x03, 0x03, 0x5A, 0x58, 0x2A]) := by sel_program 20
example : (twoNumbers .ge 0).Obligation (numbers [.int32, .int32] .int32 [0x22, 0x02, 0x03, 0x59, 0x02, 0x03, 0x59, 0x5A, 0x2A]) := by sel_program 20
example : (twoNumbers .ge 0).Obligation (numbers [.int32, .int32] .int32
    [0x3A, 0x02, 0x02, 0x5A, 0x18, 0x02, 0x5A, 0x03, 0x5A, 0x59, 0x03, 0x03, 0x5A, 0x58, 0x2A]) := by sel_program 30

/-- `(long)(a - b) * (a - b)` for two numbers that are not negative. -/
private def square (post : Expr) : Contract := ⟨[.int32, .int32], some .int64, [.value ⟨.arg 0, [], true⟩ .int32, .value ⟨.arg 1, [], true⟩ .int32], [],
  bin .and (against .ge 0 (.param 0 .int32)) (against .ge 0 (.param 1 .int32)), post⟩
private def squareIl : List Nat := [0x2A, 0x02, 0x03, 0x59, 0x6A, 0x02, 0x03, 0x59, 0x6A, 0x5A, 0x2A]
example : (square (bin .ge (.result .int64) (.const (.int64 0)))).Obligation (numbers [.int32, .int32] .int64 squareIl) := by sel_program 20
/-- A square divided by 4 never leaves 2, but no fact says so: the statement stays open, and that is found quickly. -/
example : True := by
  fail_if_success (refine ignore (p := (square (bin .ne (bin .rem (.result .int64) (.const (.int64 4))) (.const (.int64 2)))).Obligation
    (numbers [.int32, .int32] .int64 squareIl)) ?_; sel_program 20; done)
  trivial
example : start (numbers [.int32, .int32] .int64 [0x56, 0x02, 0x6A, 0x02, 0x6A, 0x5A, 0x03, 0x6A, 0x03, 0x6A, 0x5A, 0x58,
    0x02, 0x6A, 0x03, 0x6A, 0x5A, 0x18, 0x6A, 0x5A, 0x59, 0x2A]) [] [.num (.i32 3), .num (.i32 5)] = .inr 4 := by decide +kernel

/-- The signed division is another instruction, and an operand of another width no operand. -/
example : start (numbers [.num .u32, .num .u32] (.num .u32) [0x12, 0x02, 0x03, 0x5C, 0x2A]) [] [.num (.i32 (-2)), .num (.i32 2)] = .inr 2147483647 := by decide +kernel
example : start (numbers [.int32, .int32] .int32 [0x12, 0x02, 0x03, 0x5B, 0x2A]) [] [.num (.i32 (-2)), .num (.i32 2)] = .inr (-1) := by decide +kernel
example : start (numbers [.int32, .int32] .int32 [0x12, 0x02, 0x03, 0x5B, 0x2A]) [] [.num (.i32 (-2147483648)), .num (.i32 (-1))] = .inl "threw" := by decide +kernel
example : start (numbers [.int32, .int32] .int32 [0x12, 0x02, 0x03, 0x5D, 0x2A]) [] [.num (.i32 1), .num (.i32 0)] = .inl "threw" := by decide +kernel

/-! ## Exceptions as a result (issue 47) -/

private def i32 (n : Int) : Expr := .const (.int32 (BitVec.ofInt 32 n))
private def both : List Observation := [.value ⟨.arg 0, [], true⟩ .int32, .value ⟨.arg 1, [], true⟩ .int32]
private theorem refused (p : Prop) (_ : p) : True := trivial

/-- `a / b` throws for a divisor of zero and for the quotient that does not fit, each with its own exception. -/
def quotientRule : Contract := ⟨[.int32, .int32], some .int32, both, [], .const (.bool true), .const (.bool true)⟩
def quotientBody : Image := numbers [.int32, .int32] .int32 [0x12, 0x02, 0x03, 0x5B, 0x2A]
def byZero : Exn × Expr := (.divideByZero, bin .eq (.param 1 .int32) (i32 0))
def tooLarge : Exn × Expr := (.overflow, bin .and (bin .eq (.param 0 .int32) (i32 (-2147483648))) (bin .eq (.param 1 .int32) (i32 (-1))))
example : quotientRule.Throwing [byZero, tooLarge] quotientBody := by sel_outcomes 20 []
/-- An exception that is not named, and one named with another type, leave the rule without a proof. -/
example : True := by fail_if_success (refine refused (quotientRule.Throwing [byZero] quotientBody) ?_; sel_outcomes 20 []; done)
                     trivial
example : True := by fail_if_success (refine refused (quotientRule.Throwing [(.overflow, byZero.2), tooLarge] quotientBody) ?_; sel_outcomes 20 []; done)
                     trivial

/-- `if (n < 0) throw new ArgumentOutOfRangeException("n"); return n;` -/
def guarded : Image := { numbers [.int32] .int32 [0x46, 0x02, 0x16, 0x2F, 0x0B, 0x72, 0x01, 0x00, 0x00, 0x70, 0x73, 0x01, 0x00, 0x00, 0x0A, 0x7A, 0x02, 0x2A] with
  externals := [(0x0A000001, .exception .argumentOutOfRange 1)] }
def guardedRule (post : Expr) : Contract := ⟨[.int32], some .int32, [.value ⟨.arg 0, [], true⟩ .int32], [], .const (.bool true), post⟩
def negative : Expr := bin .lt (.param 0 .int32) (i32 0)
def same : Expr := bin .eq (.result .int32) (.param 0 .int32)
example : (guardedRule same).Throwing [(.argumentOutOfRange, negative)] guarded := by sel_outcomes 20 []
/-- The type is exact: `ArgumentException` is a base class and still another exception. -/
example : True := by fail_if_success (refine refused ((guardedRule same).Throwing [(.argument, negative)] guarded) ?_; sel_outcomes 20 []; done)
                     trivial
/-- An exception the rule asks for and the method does not throw. -/
example : True := by fail_if_success (refine refused ((guardedRule same).Throwing [(.argumentOutOfRange, bin .le (.param 0 .int32) (i32 0))] guarded) ?_; sel_outcomes 20 []; done)
                     trivial

/-- `static int M(string s, int n) { if (n < 0) throw new ArgumentOutOfRangeException(s, "n"); return n; }`: the text is one of the input, and a literal
    comes after it. -/
def guardedText (arguments : Nat) : Image := { numbers [.ref none, .int32] .int32 [0x4A, 0x03, 0x16, 0x2F, 0x0C, 0x02, 0x72, 0x01, 0x00, 0x00, 0x70, 0x73, 0x01, 0x00, 0x00, 0x0A, 0x7A, 0x03, 0x2A] with
  externals := [(0x0A000001, .exception .argumentOutOfRange arguments)] }
def guardedTextRule : Contract := ⟨[.ref none, .int32], some .int32, [.value ⟨.arg 1, [], true⟩ .int32], [], .const (.bool true), same⟩
example : guardedTextRule.Throwing [(.argumentOutOfRange, negative)] (guardedText 2) := by sel_outcomes 20 []
example : True := by fail_if_success (refine refused (guardedTextRule.Throwing [(.argument, negative)] (guardedText 2)) ?_; sel_outcomes 20 []; done)
                     trivial
/-- A constructor that takes more than lies on the stack makes the method invalid, whatever `markThrows` puts there. -/
example : (load (guardedText 2)).any (·.valid) = true ∧ (load (guardedText 3)).any (·.valid) = false := by decide +kernel

/-! ## Nullable (ADR-20) -/

/-- 40 `HasValue`, 41 `GetValueOrDefault(d)`, 42 `.ctor`, as the extractor describes them, and one method that uses them. -/
def optional (locals : List Kind) (body : List Nat) : Image where
  entry := 1
  methods := [⟨1, 9, true, false, [.ref (some 5), .int32], some .int32, if locals.isEmpty then 0 else 0x11000001, locals, body⟩,
    ⟨40, 5, false, false, [.ref (some 5)], some .bool, 0, [], [0x16, 0x02, 0x14, 0xFE, 0x03, 0x2A]⟩,
    ⟨41, 5, false, false, [.ref (some 5), .int32], some .int32, 0, [], [0x32, 0x02, 0x2D, 0x02, 0x03, 0x2A, 0x02, 0x7B, 0x06, 0, 0, 0, 0x2A]⟩,
    ⟨42, 5, false, false, [.ref (some 5), .int32], none, 0, [], [0x22, 0x02, 0x03, 0x7D, 0x06, 0, 0, 0, 0x2A]⟩]
  externals := []
  fields := [⟨6, 5, .int32⟩]
  classes := [⟨5, [5], true⟩]
  overrides := []
  statics := []
  optionals := [5]
/-- `ldarga.s 0; call HasValue`, and the same with `nop` between: only an address whose use follows at once stands for its value. -/
def asked : Image := optional [] [0x22, 0x0F, 0x00, 0x28, 40, 0, 0, 0, 0x2A]
example : start asked [.inst (some 5) [5] fun _ => .num (.i32 3)] [.ref (some 0), .num (.i32 1)] = .inr 1 := by decide +kernel
example : start asked [] [.ref none, .num (.i32 1)] = .inr 0 := by decide +kernel
example : (load asked).any (·.valid) = true := by decide +kernel
example : (load (optional [] [0x26, 0x0F, 0x00, 0x00, 0x28, 40, 0, 0, 0, 0x2A])).any (·.valid) = false := by decide +kernel
/-- The method called on the value itself is no valid code. -/
example : (load (optional [] [0x1E, 0x02, 0x28, 40, 0, 0, 0, 0x2A])).any (·.valid) = false := by decide +kernel
/-- `ldarga.s 0; br +0; call HasValue`: a jump lands between the address and its use. -/
example : (load (optional [] [0x2A, 0x0F, 0x00, 0x2B, 0x00, 0x28, 40, 0, 0, 0, 0x2A])).any (·.valid) = false := by decide +kernel
/-- `ldarg.0; brtrue.s +0; ldc.i4.0; ret`: a `Nullable` is no reference to test. -/
example : (load (optional [] [0x16, 0x02, 0x2D, 0x00, 0x16, 0x2A])).any (·.valid) = false := by decide +kernel
/-- `ldloca.s 0; ldarg.1; call .ctor; ldloca.s 0; ldc.i4.5; call GetValueOrDefault`, and `initobj` in place of the constructor. -/
def made : Image := optional [.ref (some 5)]
  [0x13, 0x30, 0x02, 0, 0x11, 0, 0, 0, 1, 0, 0, 0x11, 0x12, 0x00, 0x03, 0x28, 42, 0, 0, 0, 0x12, 0x00, 0x1B, 0x28, 41, 0, 0, 0, 0x2A]
def emptied : Image := optional [.ref (some 5)]
  [0x13, 0x30, 0x02, 0, 0x11, 0, 0, 0, 1, 0, 0, 0x11, 0x12, 0x00, 0xFE, 0x15, 1, 0, 0, 0x1B, 0x12, 0x00, 0x1B, 0x28, 41, 0, 0, 0, 0x2A]
example : start made [] [.ref none, .num (.i32 8)] = .inr 8 := by decide +kernel
example : start emptied [] [.ref none, .num (.i32 8)] = .inr 5 := by decide +kernel
/-- `ldarga.s 0; ldarg.1; call GetValueOrDefault`, which is `a ?? b` with two variables (issue 233). -/
def orElse : Image := optional [] [0x26, 0x0F, 0x00, 0x03, 0x28, 41, 0, 0, 0, 0x2A]
example : start orElse [.inst (some 5) [5] fun _ => .num (.i32 3)] [.ref (some 0), .num (.i32 8)] = .inr 3 := by decide +kernel
example : start orElse [] [.ref none, .num (.i32 8)] = .inr 8 := by decide +kernel
example : (load orElse).any (·.valid) = true := by decide +kernel
/-- The code between the header of a method with a local variable of `bool` and its end. -/
private def withFlag (code : List Nat) : Image := optional [.bool] ([0x13, 0x30, 0x03, 0, code.length, 0, 0, 0, 1, 0, 0, 0x11] ++ code)
/-- `ldarga.s 0; ldarg.0; call HasValue; stloc.0; pop; ldloc.0; ret`: the method without an argument is called on the value, and the address stays below it. -/
example : (load (withFlag [0x0F, 0x00, 0x02, 0x28, 40, 0, 0, 0, 0x0A, 0x26, 0x06, 0x2A])).any (·.valid) = false := by decide +kernel
/-- The same with `GetValueOrDefault` behind two loads. -/
example : (load (optional [.int32] [0x13, 0x30, 0x03, 0, 13, 0, 0, 0, 1, 0, 0, 0x11, 0x0F, 0x00, 0x03, 0x03, 0x28, 41, 0, 0, 0, 0x0A, 0x26, 0x06, 0x2A])).any (·.valid) = false := by
  decide +kernel
/-- `ldarg.1; brfalse A; ldarga.s 0; L: ldarg.1; call GetValueOrDefault; ret; A: ldarg.0; br L`, and with the jump to the call. -/
example : (load (optional [] [0x3E, 0x03, 0x2C, 0x09, 0x0F, 0x00, 0x03, 0x28, 41, 0, 0, 0, 0x2A, 0x02, 0x2B, 0xF6])).any (·.valid) = false := by decide +kernel
example : (load (optional [] [0x42, 0x03, 0x2C, 0x09, 0x0F, 0x00, 0x03, 0x28, 41, 0, 0, 0, 0x2A, 0x02, 0x03, 0x2B, 0xF6])).any (·.valid) = false := by decide +kernel

/-! ## BigInteger (ADR-36) -/

/-- 50 `IsZero`, 51 `+`, 52 the conversion to `int`, 53 `<` with a `long` on the right, the type under its token, and one method that uses them. -/
def whole (locals : List Kind) (body : List Nat) : Image where
  entry := 1
  methods := [⟨1, 9, true, false, [.big, .int64], some .int32, if locals.isEmpty then 0 else 0x11000001, locals, body⟩]
  externals := [(50, .big (.is 0)), (51, .big .add), (52, .big (.toInt false)), (53, .big (.compare .lt false true)), (0x1B000001, .big (.const 0))]
  fields := []
  classes := []
  overrides := []
  statics := []
/-- `ldarga.s 0; call IsZero`, with `nop` between, and on the value itself: only the first is valid code. -/
def isZero : Image := whole [] [0x22, 0x0F, 0x00, 0x28, 50, 0, 0, 0, 0x2A]
example : start isZero [] [.big 0, .num (.i64 1)] = .inr 1 := by decide +kernel
example : start isZero [] [.big (2 ^ 64), .num (.i64 1)] = .inr 0 := by decide +kernel
example : (load isZero).any (·.valid) = true := by decide +kernel
example : (load (whole [] [0x26, 0x0F, 0x00, 0x00, 0x28, 50, 0, 0, 0, 0x2A])).any (·.valid) = false := by decide +kernel
example : (load (whole [] [0x1E, 0x02, 0x28, 50, 0, 0, 0, 0x2A])).any (·.valid) = false := by decide +kernel
/-- `ldarg.0; ldarg.0; call +; call (int)`: the sum has no width, and the conversion ends in an exception where it does not fit. -/
def doubled : Image := whole [] [0x36, 0x02, 0x02, 0x28, 51, 0, 0, 0, 0x28, 52, 0, 0, 0, 0x2A]
example : start doubled [] [.big (-2 ^ 30), .num (.i64 0)] = .inr (-2 ^ 31) := by decide +kernel
example : start doubled [] [.big (2 ^ 30), .num (.i64 0)] = .inl "threw" := by decide +kernel
/-- `ldarg.0; ldarg.1; call <`. -/
example : start (whole [] [0x22, 0x02, 0x03, 0x28, 53, 0, 0, 0, 0x2A]) [] [.big (2 ^ 63 - 1), .num (.i64 0x7FFFFFFFFFFFFFFF)] = .inr 0 := by decide +kernel
/-- `ldarg.1; ldarg.0; call <` and `ldarg.0; ldarg.0; ceq`: the types do not fit, and no instruction compares two of them. -/
example : (load (whole [] [0x22, 0x03, 0x02, 0x28, 53, 0, 0, 0, 0x2A])).any (·.valid) = false := by decide +kernel
example : (load (whole [] [0x16, 0x02, 0x02, 0xFE, 0x01, 0x2A])).any (·.valid) = false := by decide +kernel
/-- `ldarga.s 0; initobj BigInteger; ldarga.s 0; call IsZero`. -/
example : start (whole [] [0x42, 0x0F, 0x00, 0xFE, 0x15, 1, 0, 0, 0x1B, 0x0F, 0x00, 0x28, 50, 0, 0, 0, 0x2A]) [] [.big 7, .num (.i64 0)] = .inr 1 := by decide +kernel

/-! ## Structs of the assembly (ADR-23) -/

/-- The struct 5 with the field 6: 40 `X`, 42 `.ctor`, what stands for `initobj`, and one method that uses them. -/
def struct (locals : List Kind) (body : List Nat) (reader : List Nat := [0x1E, 0x02, 0x7B, 0x06, 0, 0, 0, 0x2A]) : Image where
  entry := 1
  methods := [⟨1, 9, true, false, [.ref (some 5), .int32], some .int32, if locals.isEmpty then 0 else 0x11000001, locals, body⟩,
    ⟨40, 5, false, false, [.ref (some 5)], some .int32, 0, [], reader⟩,
    ⟨42, 5, false, false, [.ref (some 5), .int32], none, 0, [], [0x22, 0x02, 0x03, 0x7D, 0x06, 0, 0, 0, 0x2A]⟩,
    ⟨zeroOf 5, 5, false, false, [.ref (some 5)], none, 0, [], [0x06, 0x2A]⟩]
  externals := []
  fields := [⟨6, 5, .int32⟩]
  classes := [⟨5, [5], true⟩]
  overrides := []
  statics := []
  structs := [5]
def fat (stack : Nat) (code : List Nat) : List Nat := [0x13, 0x30, stack, 0, code.length, 0, 0, 0, 1, 0, 0, 0x11] ++ code
def one : List Obj := [.inst (some 5) [5] fun _ => .num (.i32 3)]
/-- `ldarga.s 0; call X`, `ldarga.s 0; ldfld` and `ldarg.0; ldfld`. -/
def getter : Image := struct [] [0x22, 0x0F, 0, 0x28, 40, 0, 0, 0, 0x2A]
example : start getter one [.ref (some 0), .num (.i32 1)] = .inr 3 := by decide +kernel
example : start (struct [] [0x22, 0x0F, 0, 0x7B, 6, 0, 0, 0, 0x2A]) one [.ref (some 0), .num (.i32 1)] = .inr 3 := by decide +kernel
example : start (struct [] [0x1E, 0x02, 0x7B, 6, 0, 0, 0, 0x2A]) one [.ref (some 0), .num (.i32 1)] = .inr 3 := by decide +kernel
example : (load getter).any (·.valid) = true := by decide +kernel
/-- `ldloca.s 0; ldarg.1; call .ctor; ldloca.s 0; call X`, and `initobj` in place of the constructor: every field is zero. -/
def built : Image := struct [.ref (some 5)] (fat 2 [0x12, 0, 0x03, 0x28, 42, 0, 0, 0, 0x12, 0, 0x28, 40, 0, 0, 0, 0x2A])
def zeroed : Image := struct [.ref (some 5)] (fat 2 [0x12, 0, 0xFE, 0x15, 5, 0, 0, 0, 0x12, 0, 0x28, 40, 0, 0, 0, 0x2A])
example : start built one [.ref (some 0), .num (.i32 8)] = .inr 8 := by decide +kernel
example : start zeroed one [.ref (some 0), .num (.i32 8)] = .inr 0 := by decide +kernel
example : (load built).any (·.valid) && (load zeroed).any (·.valid) = true := by decide +kernel
/-- `ldloca.s 0; ldfld X`: the variable is read before anything is stored to it (issue 148). IL finds zeros there, the model says nothing. The same for a call on it, for a
    copy that is read, and for the value handed to a method. Where one path stores a value first, the other one alone is stuck. -/
def early : List Image :=
  let handed := struct [.ref (some 5)] (fat 2 [0x06, 0x28, 43, 0, 0, 0, 0x2A])
  [struct [.ref (some 5)] (fat 2 [0x12, 0, 0x7B, 6, 0, 0, 0, 0x2A]), struct [.ref (some 5)] (fat 2 [0x12, 0, 0x28, 40, 0, 0, 0, 0x2A]),
    struct [.ref (some 5), .ref (some 5)] (fat 2 [0x06, 0x0B, 0x12, 1, 0x28, 40, 0, 0, 0, 0x2A]),
    { handed with methods := handed.methods ++ [⟨43, 9, true, false, [.ref (some 5)], some .int32, 0, [], [0x1E, 0x02, 0x7B, 6, 0, 0, 0, 0x2A]⟩] }]
example : early.all (fun i => (load i).any (·.valid)) = true := by decide +kernel
example : early.map (start · one [.ref (some 0), .num (.i32 8)]) = List.replicate 4 (.inl "stuck") := by decide +kernel
/-- `ldarg.1; brfalse.s +8; ldloca.s 0; ldarg.1; call .ctor; ldloca.s 0; ldfld X`. -/
def sometimes : Image := struct [.ref (some 5)] (fat 2 [0x03, 0x2C, 8, 0x12, 0, 0x03, 0x28, 42, 0, 0, 0, 0x12, 0, 0x7B, 6, 0, 0, 0, 0x2A])
example : (load sometimes).any (·.valid) = true := by decide +kernel
example : [0, 8].map (fun n => start sometimes one [.ref (some 0), .num (.i32 n)]) = [.inl "stuck", .inr 8] := by decide +kernel
/-- So no rule about it has a proof: not that it throws a `NullReferenceException`, which was provable, and not that it returns 0, as on .NET. Both rules have one where the
    code does that: the length of null, and the variable that `initobj` has set. -/
def thrown : Contract := ⟨[.ref (some 5), .int32], some .int32, [], [], .const (.bool true), .const (.bool true)⟩
def nought : Contract := { thrown with ensures := bin .eq (.result .int32) (i32 0) }
def isNullReference : Asked := [(.nullReference, .const (.bool true))]
example : thrown.Throwing isNullReference (struct [] [0x12, 0x14, 0x8E, 0x69, 0x2A]) := by sel_outcomes 20 []
example : nought.Obligation zeroed := by sel_program 20
example : True := by fail_if_success (refine refused (thrown.Throwing isNullReference (struct [.ref (some 5)] (fat 2 [0x12, 0, 0x7B, 6, 0, 0, 0, 0x2A]))) ?_; sel_outcomes 20 []; done)
                     trivial
example : True := by fail_if_success (refine refused (nought.Obligation (struct [.ref (some 5)] (fat 2 [0x12, 0, 0x7B, 6, 0, 0, 0, 0x2A]))) ?_; sel_program 20; done)
                     trivial
/-- `ldarga.s 0; ldarg.1; call .ctor; ldarga.s 0; call X`: a new value in a parameter. -/
example : start (struct [] [0x42, 0x0F, 0, 0x03, 0x28, 42, 0, 0, 0, 0x0F, 0, 0x28, 40, 0, 0, 0, 0x2A]) one [.ref (some 0), .num (.i32 8)] = .inr 8 := by decide +kernel
/-- `ldarga.s 0; ldarga.s 0; ldfld X; call .ctor; ldarga.s 0; call X`: the argument still sees the old value of the variable the new one goes to. -/
example : start (struct [] [0x5A, 0x0F, 0, 0x0F, 0, 0x7B, 6, 0, 0, 0, 0x28, 42, 0, 0, 0, 0x0F, 0, 0x28, 40, 0, 0, 0, 0x2A]) one [.ref (some 0), .num (.i32 8)] = .inr 3 := by decide +kernel
/-- `try { <address>; ldarg.1; call .ctor } catch (OverflowException) { } return <value>.X;`, where the constructor stores 1 in `X` and then `checked(a + a)` in the
    field 7. IL finds the 1 in the variable after the exception and not what stood there before (issue 140). The model does not say what stands there. -/
def halfway (before address value : List Nat) : Image := { struct [] [] with
  methods := [⟨1, 9, true, false, [.ref (some 5), .int32], some .int32, 0x11000001, [.ref (some 5)],
      [0x1B, 0x30, 2, 0, 28, 0, 0, 0, 1, 0, 0, 0x11] ++ before ++ address ++ [0x03, 0x28, 42, 0, 0, 0, 0xDE, 0x03, 0x26, 0xDE, 0x00] ++ value ++ [0x7B, 6, 0, 0, 0, 0x2A,
        0x01, 0x10, 0, 0, 0, 0, 8, 0, 10, 18, 0, 3, 2, 0, 0, 0]⟩,
    ⟨42, 5, false, false, [.ref (some 5), .int32], none, 0, [], [0x46, 0x02, 0x17, 0x7D, 6, 0, 0, 0, 0x02, 0x03, 0x03, 0xD6, 0x7D, 7, 0, 0, 0, 0x2A]⟩,
    ⟨zeroOf 5, 5, false, false, [.ref (some 5)], none, 0, [], [0x06, 0x2A]⟩]
  fields := [⟨6, 5, .int32⟩, ⟨7, 5, .int32⟩]
  caught := [(2, [.overflow])] }
/-- The variable is a local one that `initobj` has set, one that nothing has set, and a parameter. -/
def halfways : List Image := [halfway [0x12, 0, 0xFE, 0x15, 5, 0, 0, 0] [0x12, 0] [0x06], halfway (List.replicate 8 0) [0x12, 0] [0x06], halfway (List.replicate 8 0) [0x0F, 0] [0x02]]
example : halfways.all (fun i => (load i).any (·.valid)) = true := by decide +kernel
example : halfways.map (start · one [.ref (some 0), .num (.i32 8)]) = [.inr 1, .inr 1, .inr 1] := by decide +kernel
example : halfways.map (start · one [.ref (some 0), .num (.i32 0x7FFFFFFF)]) = [.inl "stuck", .inl "stuck", .inl "stuck"] := by decide +kernel
/-- What `unset` leaves in the variable goes into no slot. -/
example (k : Kind) : k.accepts (.code 0) = false := by cases k <;> rfl
/-- The method called on the value itself, a write through the address, one of a method that is no constructor, a constructor called on a
    struct that exists already, and a test of the reference: no valid code. -/
example : (load (struct [] [0x1E, 0x02, 0x28, 40, 0, 0, 0, 0x2A])).any (·.valid) = false := by decide +kernel
example : (load (struct [] [0x2E, 0x0F, 0, 0x03, 0x7D, 6, 0, 0, 0, 0x03, 0x2A])).any (·.valid) = false := by decide +kernel
example : (load (struct [] [0x1E, 0x02, 0x7B, 6, 0, 0, 0, 0x2A] [0x26, 0x02, 0x17, 0x7D, 6, 0, 0, 0, 0x17, 0x2A])).any (·.valid) = false := by decide +kernel
example : (load (struct [] [0x1E, 0x02, 0x7B, 6, 0, 0, 0, 0x2A] [0x26, 0x02, 0x17, 0x28, 42, 0, 0, 0, 0x17, 0x2A])).any (·.valid) = false := by decide +kernel
example : (load (struct [] [0x16, 0x02, 0x2D, 0x00, 0x03, 0x2A])).any (·.valid) = false := by decide +kernel
/-- `ldarga.s 0; ldloc.0; starg.s 0; call X`: the address would show the new value. -/
example : (load (struct [.ref (some 5)] (fat 2 [0x0F, 0, 0x06, 0x10, 0, 0x28, 40, 0, 0, 0, 0x2A]))).any (·.valid) = false := by decide +kernel
/-- `ldarga.s 0; ldarg.0; stloc.0; call X`: a store to another variable does not matter. -/
example : (load (struct [.ref (some 5)] (fat 2 [0x0F, 0, 0x02, 0x0A, 0x28, 40, 0, 0, 0, 0x2A]))).any (·.valid) = true := by decide +kernel
/-- The address itself is no result, and `this` of a struct is no value. -/
example : (load { struct [] [0x0E, 0x0F, 0, 0x2A] with methods := [⟨1, 9, true, false, [.ref (some 5)], some (.ref (some 5)), 0, [], [0x0E, 0x0F, 0, 0x2A]⟩] }).any (·.valid) = false := by decide +kernel
example : (load { struct [] [0x0A, 0x02, 0x2A] with methods := [⟨1, 9, true, false, [.ref (some 5)], some (.ref (some 5)), 0, [], [0x0A, 0x02, 0x2A]⟩] }).any (·.valid) = true := by decide +kernel
/-- The rule needs that the struct is not null: that is what `Requires` says about every struct. -/
def structRule (pre : Expr) : Contract := ⟨[.ref (some 5), .int32], some .int32, [.value ⟨.arg 0, [6], true⟩ .int32, .isNull ⟨.arg 0, [], true⟩], [], pre, same⟩
example : (structRule (.unary .not false (.param 1 .bool))).Obligation getter := by sel_outcomes 20 []
example : True := by fail_if_success (refine refused ((structRule (.const (.bool true))).Obligation getter) ?_; sel_outcomes 20 []; done)
                     trivial

/-! ## Loops with an invariant (issue 44) -/

/-- `int i = 0; while (i < n) i += step; return i;` -/
def counting (step : Nat) : Image := { numbers [.int32] .int32 [] with
  methods := [⟨1, 9, true, false, [.int32], some .int32, 0x11000001, [.int32],
    [0x13, 0x30, 0x02, 0x00, 0x0E, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x11,
     0x16, 0x0A, 0x2B, 0x04, 0x06, 0x16 + step, 0x58, 0x0A, 0x06, 0x02, 0x32, 0xF8, 0x06, 0x2A]⟩] }
def countingRule : Contract := ⟨[.int32], some .int32, [.value ⟨.arg 0, [], true⟩ .int32], [], bin .ge (.param 0 .int32) (i32 0), same⟩
/-- What the invariant sees: the argument of the call, the argument at the head, the local variable. -/
def counted (holds measure : Expr) : List Invariant :=
  [⟨8, [.value ⟨.arg 0, [], true⟩ .int32, .value ⟨.arg 1, [], true⟩ .int32, .value ⟨.arg 2, [], true⟩ .int32], holds, measure, []⟩]
def upTo : Expr := bin .and (bin .le (i32 0) (.param 2 .int32)) (bin .le (.param 2 .int32) (.param 0 .int32))
def missing : Expr := bin .sub (.param 0 .int32) (.param 2 .int32)
example : countingRule.Obligation (counting 1) := by sel_outcomes 20 (counted upTo missing)
/-- A step of zero never ends, a step of two leaves the invariant, an invariant can fail after the last round, and a measure can grow. -/
example : True := by fail_if_success (refine refused (countingRule.Obligation (counting 0)) ?_; sel_outcomes 20 (counted upTo missing); done)
                     trivial
example : True := by fail_if_success (refine refused (countingRule.Obligation (counting 2)) ?_; sel_outcomes 20 (counted upTo missing); done)
                     trivial
example : True := by fail_if_success (refine refused (countingRule.Obligation (counting 1)) ?_; sel_outcomes 20 (counted (bin .lt (.param 2 .int32) (.param 0 .int32)) missing); done)
                     trivial
example : True := by fail_if_success (refine refused (countingRule.Obligation (counting 1)) ?_; sel_outcomes 20 (counted upTo (.param 2 .int32)); done)
                     trivial
/-- A head that names no arrival gives nothing. -/
example : True := by fail_if_success (refine refused (countingRule.Obligation (counting 1)) ?_; sel_outcomes 20 ((counted upTo missing).map ({ · with head := 9 })); done)
                     trivial

/-! ### Which condition of a loop is open (issue 215)

Every part is accepted for one loop and refused for another one. -/

/-- The same loop behind `int i = checked(n - n + from)`, with a step that throws when it does not fit. -/
def countingChecked (start step : Nat) : Image := { counting 1 with
  methods := [⟨1, 9, true, false, [.int32], some .int32, 0x11000001, [.int32],
    [0x13, 0x30, 0x02, 0x00, 0x10, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x11,
     0x02, 0x16 + start, 0xD6, 0x0A, 0x2B, 0x04, 0x06, 0x16 + step, 0xD6, 0x0A, 0x06, 0x02, 0x32, 0xF8, 0x06, 0x2A]⟩] }
def small : Contract := { countingRule with requires := bin .and countingRule.requires (bin .le (.param 0 .int32) (i32 1000)) }
/-- The head is two bytes further on. -/
def later : List Invariant := (counted (.const (.bool true)) (.const (.int32 1))).map ({ · with head := 10 })
def positive : Expr := bin .ge (.param 2 .int32) (i32 1)
/-- One less than `missing`, so that it is -1 after the last round. -/
def tooLow : Expr := bin .sub missing (i32 1)
example : PartHolds small [] later (countingChecked 1 1) 20 .before 0 := by sel_part
example : True := by fail_if_success (refine refused (PartHolds countingRule [] later (countingChecked 1 1) 20 .before 0) ?_; sel_part; done)
                     trivial
example : PartHolds countingRule [] (counted upTo missing) (counting 1) 20 .start 0 := by sel_part
example : True := by fail_if_success (refine refused (PartHolds countingRule [] (counted positive missing) (counting 1) 20 .start 0) ?_; sel_part; done)
                     trivial
/-- A round that starts from every number may not fit. -/
example : PartHolds countingRule [] (counted upTo missing) (counting 1) 20 .body 0 := by sel_part
example : True := by fail_if_success (refine refused (PartHolds countingRule [] later (countingChecked 1 2) 20 .body 0) ?_; sel_part; done)
                     trivial
example : PartHolds countingRule [] (counted upTo missing) (counting 1) 20 .kept 0 := by sel_part
example : True := by fail_if_success (refine refused (PartHolds countingRule [] (counted upTo missing) (counting 2) 20 .kept 0) ?_; sel_part; done)
                     trivial
example : PartHolds countingRule [] (counted upTo missing) (counting 1) 20 .bound 0 := by sel_part
example : True := by fail_if_success (refine refused (PartHolds countingRule [] (counted upTo tooLow) (counting 1) 20 .bound 0) ?_; sel_part; done)
                     trivial
example : PartHolds countingRule [] (counted upTo missing) (counting 1) 20 .falls 0 := by sel_part
example : True := by fail_if_success (refine refused (PartHolds countingRule [] (counted upTo (.param 0 .int32)) (counting 1) 20 .falls 0) ?_; sel_part; done)
                     trivial
/-- One wrong clause does not make the others fail. -/
example : PartHolds countingRule [] (counted positive missing) (counting 1) 20 .kept 0 := by sel_part
example : PartHolds countingRule [] (counted positive missing) (counting 1) 20 .falls 0 := by sel_part
example : PartHolds countingRule [] (counted upTo (.param 0 .int32)) (counting 1) 20 .kept 0 := by sel_part

/-! ## Strings (ADR-21) -/

/-- A method on two strings with the described ones: 40 `op_Equality`, 41 the constructor, 42 the second character, 58 compares two numbers, 59 is the number 7, and the literal
    `0x70000001` has it: the character 0. -/
def texts (params : List Kind) (returns : Kind) (body : List Nat) : Image where
  entry := 1
  methods := [⟨1, 9, true, false, params, some returns, 0, [], body⟩,
    ⟨40, 5, true, false, [.ref (some 5), .ref (some 5)], some .bool, 0, [], [0x7E, 0x02, 0x2D, 0x05, 0x03, 0x14, 0xFE, 0x01, 0x2A, 0x03, 0x2D, 0x02, 0x16, 0x2A,
      0x02, 0x7B, 0x06, 0, 0, 0, 0x03, 0x7B, 0x06, 0, 0, 0, 0x28, 58, 0, 0, 0, 0x2A]⟩,
    ⟨41, 5, false, false, [.ref (some 5), .big, .int32], none, 0, [], [0x3E, 0x02, 0x03, 0x7D, 0x06, 0, 0, 0, 0x02, 0x04, 0x7D, 0x08, 0, 0, 0, 0x2A]⟩,
    ⟨42, 5, true, false, [.ref (some 5)], some (.num .u16), 0, [], [0x32, 0x02, 0x7B, 6, 0, 0, 0, 0x28, 52, 0, 0, 0, 0x2A]⟩,
    ⟨0x70000001, 5, true, false, [], some (.ref (some 5)), 0, [], [0x42, 0x28, 59, 0, 0, 0, 0x20, 1, 0, 0, 0, 0x73, 41, 0, 0, 0, 0x2A]⟩]
  externals := [(50, .join 2), (51, .join 3), (52, .character 1), (53, .joinAll), (58, .big (.compare .eq false false)), (59, .big (.const 7))]
  fields := [⟨6, 5, .big⟩, ⟨8, 5, .int32⟩]
  classes := [⟨5, [5], true⟩]
  overrides := []
  statics := []
  text := some 5
  literals := [(7, [0])]
private def string (n : Int) (length : Int := 1) : Obj := .inst (some 5) [5] fun f => if f = 8 then .num (.i32 (BitVec.ofInt 32 length)) else .big n
/-- `a == "..."` compares what the strings hold: another object with the same number is equal, one with another number and null are not. -/
def isSeven : Image := texts [.ref (some 5)] .bool [0x32, 0x02, 0x72, 1, 0, 0, 0x70, 0x28, 40, 0, 0, 0, 0x2A]
example : start isSeven [string 7] [.ref (some 0)] = .inr 1 := by decide +kernel
example : start isSeven [string 8] [.ref (some 0)] = .inr 0 := by decide +kernel
example : start isSeven [] [.ref none] = .inr 0 := by decide +kernel
/-- Valid code compares a string with null, but not with another string, and gives it neither to an object nor to a delegate. -/
private def acceptedText (i : Image) : Bool := match load i with | some p => p.valid | none => false
private def pair : List Kind := [.ref (some 5), .ref (some 5)]
example : acceptedText isSeven = true := by decide +kernel
example : acceptedText (texts pair .bool [0x16, 0x02, 0x14, 0xFE, 0x01, 0x2A]) = true := by decide +kernel
example : acceptedText (texts pair .bool [0x16, 0x02, 0x03, 0xFE, 0x01, 0x2A]) = false := by decide +kernel
example : acceptedText (texts pair (.ref none) [0x0A, 0x02, 0x2A]) = false := by decide +kernel
example : acceptedText (texts pair (.ref (some 5)) [0x0A, 0x14, 0x2A]) = true := by decide +kernel
example : acceptedText (texts pair .bool [0x26, 0xFE, 0x06, 1, 0, 0, 0, 0x26, 0x16, 0x2A]) = false := by decide +kernel

/-! ## Joined texts (ADR-31) -/

/-- The table of literals: a first character that is not that of the number, two texts with one number, a text that is not the one its method makes, and no text for the method. -/
private def named (literals : List (Nat × List Nat)) : Bool := (load { isSeven with literals }).isSome
example : named [(7, [0]), (0x004100000000000000000001, [65, 66])] = true := by decide +kernel
example : named [(7, [1])] = false := by decide +kernel
example : named [(7, [0]), (7, [0, 1])] = false := by decide +kernel
example : named [(7, [0, 1])] = false := by decide +kernel
example : named [] = false := by decide +kernel

/-- The method that stands for a literal: its constant is another number, is none, is a method of the program, or the length is another one. -/
private def says (il : List Nat) (constant : External := .big (.const 7)) : Bool :=
  (load { isSeven with
    methods := isSeven.methods.dropLast ++ [⟨0x70000001, 5, true, false, [], some (.ref (some 5)), 0, [], 0x42 :: il ++ [0x73, 41, 0, 0, 0, 0x2A]⟩]
    externals := isSeven.externals.dropLast ++ [(59, constant)] }).isSome
example : says [0x28, 59, 0, 0, 0, 0x20, 1, 0, 0, 0] = true := by decide +kernel
example : says [0x28, 59, 0, 0, 0, 0x20, 1, 0, 0, 0] (.big (.const 8)) = false := by decide +kernel
example : says [0x28, 59, 0, 0, 0, 0x20, 1, 0, 0, 0] (.opaque [] (some .big)) = false := by decide +kernel
example : says [0x28, 59, 0, 0, 0, 0x20, 2, 0, 0, 0] = false := by decide +kernel
example : says [0x28, 40, 0, 0, 0, 0x20, 1, 0, 0, 0] = false := by decide +kernel
example : (load { isSeven with methods := isSeven.methods ++ [⟨59, 9, true, false, [], some .big, 0, [], [0x0A, 0x28, 59, 0, 0, 0, 0x2A]⟩] }).isSome = false := by decide +kernel

/-- `a + b`, `a + b + a`, the length and the first character of `a + b`. -/
def joins (parts : Nat) : Image := texts pair (.ref (some 5)) (if parts = 2 then [0x22, 0x02, 0x03, 0x28, 50, 0, 0, 0, 0x2A] else [0x26, 0x02, 0x03, 0x02, 0x28, 51, 0, 0, 0, 0x2A])
def joinedLength : Image := texts pair .int32 [0x36, 0x02, 0x03, 0x28, 50, 0, 0, 0, 0x7B, 8, 0, 0, 0, 0x2A]
example : start joinedLength [string 7 2, string 8 3] [.ref (some 0), .ref (some 1)] = .inr 5 := by decide +kernel
example : start joinedLength [string 7 2] [.ref (some 0), .ref none] = .inr 2 := by decide +kernel
example : start joinedLength [] [.ref none, .ref none] = .inr 0 := by decide +kernel
/-- Of the field for the length only the lower 31 bits count, and a sum no `int` can hold becomes the largest one. -/
example : start joinedLength [string 7 (-2147483646), string 8 3] [.ref (some 0), .ref (some 1)] = .inr 5 := by decide +kernel
example : start joinedLength [string 7 (-1), string 8 2] [.ref (some 0), .ref (some 1)] = .inr 2147483647 := by decide +kernel
/-- The first character in the number is that of the first text, unless that is empty. -/
def joinedNumber : Image := texts pair .big [0x36, 0x02, 0x03, 0x28, 50, 0, 0, 0, 0x7B, 6, 0, 0, 0, 0x2A]
example : start joinedNumber [string 0x004100000000000000000005, string 0x004200000000000000000006] [.ref (some 0), .ref (some 1)] = .inr 0x004100000000000000000000 := by decide +kernel
example : start joinedNumber [string 0x004100000000000000000005 0, string 0x004200000000000000000006] [.ref (some 0), .ref (some 1)] = .inr 0x004200000000000000000006 := by decide +kernel
example : acceptedText (joins 2) = true := by decide +kernel
example : acceptedText (joins 3) = true := by decide +kernel
/-- Only strings are joined, and what comes out is one: it is not compared with another. -/
example : acceptedText (texts [.int32, .int32] (.ref (some 5)) [0x22, 0x02, 0x03, 0x28, 50, 0, 0, 0, 0x2A]) = false := by decide +kernel
example : acceptedText (texts pair .bool [0x2E, 0x02, 0x03, 0x28, 50, 0, 0, 0, 0x02, 0xFE, 0x01, 0x2A]) = false := by decide +kernel
example : acceptedText { joins 2 with text := none } = false := by decide +kernel

/-- `string.Concat(xs).Length` for an array of the caller. The model reads its entries; null has no meaning there, and neither has an entry that is no string. -/
def joinedAll : Image := texts [.items false (.ref (some 5))] .int32 [0x32, 0x02, 0x28, 53, 0, 0, 0, 0x7B, 8, 0, 0, 0, 0x2A]
private def three (last : Value) : List Obj := [string 7 2, string 8 3, .items false (.ref (some 5)) [.ref (some 0), last, .ref (some 1)]]
example : start joinedAll (three (.ref none)) [.ref (some 2)] = .inr 5 := by decide +kernel
example : start joinedAll (three (.ref (some 0))) [.ref (some 2)] = .inr 7 := by decide +kernel
example : start joinedAll (three (.ref (some 2))) [.ref (some 2)] = .inl "stuck" := by decide +kernel
example : start joinedAll [.items false (.ref (some 5)) []] [.ref (some 0)] = .inr 0 := by decide +kernel
example : start joinedAll [] [.ref none] = .inl "stuck" := by decide +kernel
/-- To the check of all paths an array of numbers is any reference, which can be null. Here it is no array of strings, also if it is empty. -/
example : start joinedAll [.items false .int32 []] [.ref (some 0)] = .inl "stuck" := by decide +kernel
/-- `string.Concat(xs)`. -/
def joinedParts (params : List Kind := [.items false (.ref (some 5))]) : Image := texts params (.ref (some 5)) [0x1E, 0x02, 0x28, 53, 0, 0, 0, 0x2A]
example : acceptedText joinedParts = true := by decide +kernel
example : acceptedText { joinedParts with text := none } = false := by decide +kernel
example : acceptedText (joinedParts [.ref (some 5)]) = false := by decide +kernel
/-- How many entries an array of the caller has is not known, so nothing is proven, not even that the text is not null. -/
private def isThere (n : Nat) : Expr := .cond (.param n .bool) (.const (.bool false)) (.const (.bool true))
def joinedPartsRule : Contract :=
  ⟨[.items false (.ref (some 5))], some (.ref (some 5)), [.isNull ⟨.arg 0, [], true⟩, .isNull ⟨.result, [], false⟩], [], isThere 0, isThere 1⟩
example : True := by fail_if_success (refine refused (joinedPartsRule.Obligation joinedParts) ?_; sel_program 20; done)
                     trivial

private def textA : Joined := .place ⟨.arg 0, [], true⟩
private def textB : Joined := .place ⟨.arg 1, [], true⟩
/-- `Ensures((string r) => r == <text>)`, where the text is a joined one and so never null. -/
def joinRule (text : Joined) : Contract where
  params := pair
  returns := some (.ref (some 5))
  observe := [.value ⟨.result, [6], false⟩ .big, .value ⟨.result, [8], false⟩ .int32, .joined text false, .joined text true, .isNull ⟨.result, [], false⟩]
  requires := .const (.bool true)
  ensures := .cond (.param 4 .bool) (.const (.bool false)) (.cond (bin .eq (.param 1 .int32) (.param 3 .int32))
    (.cond (bin .eq (.param 3 .int32) (i32 0)) (.const (.bool true)) (bin .eq (.param 0 .big) (.param 2 .big))) (.const (.bool false)))
example : (joinRule (.join textA textB)).Obligation (joins 2) := by sel_program 20
example : (joinRule (.join (.join textA textB) textA)).Obligation (joins 3) := by sel_program 20
/-- Null and an empty text more change nothing. -/
example : (joinRule (.join (.join (.literal 9 0) textA) textB)).Obligation (joins 2) := by sel_program 20
/-- The other order, and the other way to join the same texts: the first is false, the second true in .NET, and both stay open. -/
example : True := by fail_if_success (refine refused ((joinRule (.join textB textA)).Obligation (joins 2)) ?_; sel_program 20; done)
                     trivial
example : True := by fail_if_success (refine refused ((joinRule (.join textA (.join textB textA))).Obligation (joins 3)) ?_; sel_program 20; done)
                     trivial

/-- The second character of `a + b`. The model says nothing about it, so neither that it is the character 0 nor that it is not can be shown. -/
def second : Image := texts pair (.num .u16) [0x36, 0x02, 0x03, 0x28, 50, 0, 0, 0, 0x28, 42, 0, 0, 0, 0x2A]
def secondRule (op : Op2) : Contract := ⟨pair, some (.num .u16), [], [], .const (.bool true), bin op (.result .int32) (i32 0)⟩
example : acceptedText second = true := by decide +kernel
example : (secondRule .ge).Obligation second := by sel_program 20
example : True := by fail_if_success (refine refused ((secondRule .eq).Obligation second) ?_; sel_program 20; done)
                     trivial
example : True := by fail_if_success (refine refused ((secondRule .ne).Obligation second) ?_; sel_program 20; done)
                     trivial

/-- `Requires(a + b == "xy")`. A start meets it only with texts that are joined as .NET joins them: here `x` and `y`. -/
def meetsRule : Contract where
  params := pair
  returns := some (.ref (some 5))
  observe := [.joined (.join textA textB) false, .joined (.join textA textB) true]
  requires := bin .and (bin .eq (.param 1 .int32) (i32 2)) (bin .eq (.param 0 .big) (.const (.big 0x007800000000000000000003)))
  ensures := .const (.bool true)
private def meetsWith (b : Int) (known : List (Nat × List Nat)) : Bool :=
  Start.check ⟨[.ref (some 0), .ref (some 1)], [(5, [(6, .big 0x007800000000000000000001), (8, .num (.i32 1))]), (5, [(6, .big b), (8, .num (.i32 1))])], [], [], known, []⟩ meetsRule (joins 2)
example : meetsRule.Satisfiable (joins 2) :=
  Start.satisfies ⟨[.ref (some 0), .ref (some 1)], [(5, [(6, .big 0x007800000000000000000001), (8, .num (.i32 1))]), (5, [(6, .big 0x007900000000000000000002), (8, .num (.i32 1))])], [], [],
    [(7, [0]), (0x007800000000000000000001, [120]), (0x007800000000000000000003, [120, 121]), (0x007900000000000000000002, [121])], []⟩ (by decide +kernel)
example : meetsWith 0x007900000000000000000002 [(7, [0]), (0x007800000000000000000001, [120]), (0x007800000000000000000003, [120, 121]), (0x007900000000000000000002, [121])] = true := by decide +kernel
/-- The text that is joined is missing; it has the number of another one; the text of an object is missing; one text has two numbers; a literal of the program is missing. -/
example : meetsWith 0x007900000000000000000002 [(7, [0]), (0x007800000000000000000001, [120]), (0x007900000000000000000002, [121])] = false := by decide +kernel
example : meetsWith 0x007900000000000000000002 [(7, [0]), (0x007800000000000000000001, [120]), (0x007800000000000000000003, [120, 122]), (0x007800000000000000000004, [120, 121]), (0x007900000000000000000002, [121])] = false := by decide +kernel
example : meetsWith 0x007900000000000000000009 [(7, [0]), (0x007800000000000000000001, [120]), (0x007800000000000000000003, [120, 121]), (0x007900000000000000000002, [121])] = false := by decide +kernel
example : meetsWith 0x007900000000000000000002 [(7, [0]), (0x007800000000000000000001, [120]), (0x007800000000000000000003, [120, 121]), (0x007800000000000000000004, [120, 121]), (0x007900000000000000000002, [121])] = false := by decide +kernel
example : meetsWith 0x007900000000000000000002 [(0x007800000000000000000001, [120]), (0x007800000000000000000003, [120, 121]), (0x007900000000000000000002, [121])] = false := by decide +kernel

/-! ## Numbers and names as texts (ADR-64) -/

example : decimalUnits 0 = [48] := by decide +kernel
example : decimalUnits (-2147483648) = [45, 50, 49, 52, 55, 52, 56, 51, 54, 52, 56] := by decide +kernel
example : decimalUnits 2147483647 = [50, 49, 52, 55, 52, 56, 51, 54, 52, 55] := by decide +kernel
example : decimalUnits (-9223372036854775808) = [45, 57, 50, 50, 51, 51, 55, 50, 48, 51, 54, 56, 53, 52, 55, 55, 53, 56, 48, 56] := by decide +kernel
example : decimalUnits 9223372036854775807 = [57, 50, 50, 51, 51, 55, 50, 48, 51, 54, 56, 53, 52, 55, 55, 53, 56, 48, 55] := by decide +kernel
/-- `7` has the number of the text of the number 7. No other text may have one of this form, and none that looks like a number but is none .NET writes. -/
example : marksDecimal (0x003700010000000000000007, [55]) = true := by decide +kernel
example : marksDecimal (0x003700000000000000000007, [55]) = false := by decide +kernel
example : marksDecimal (0x003000010000000000000007, [48, 55]) = false := by decide +kernel
example : marksDecimal (0x003000000000000000000007, [48, 55]) = true := by decide +kernel
example : marksDecimal (0x002D00000000000000000007, [45, 48]) = true := by decide +kernel
example : marksDecimal (0x002D0001FFFFFFFFFFFFFFFF, [45, 49]) = true := by decide +kernel
example : marksDecimal (0x003200010000000080000000, [50, 49, 52, 55, 52, 56, 51, 54, 52, 56]) = true := by decide +kernel
example : marksDecimal (0x003200000000000000000007, [50, 49, 52, 55, 52, 56, 51, 54, 52, 56]) = false := by decide +kernel
example : marksDecimal (0x002D0001FFFFFFFF7FFFFFFF, [45, 50, 49, 52, 55, 52, 56, 51, 54, 52, 57]) = true := by decide +kernel
example : marksDecimal (0x003900017FFFFFFFFFFFFFFF, [57, 50, 50, 51, 51, 55, 50, 48, 51, 54, 56, 53, 52, 55, 55, 53, 56, 48, 55]) = true := by decide +kernel
example : marksDecimal (0x002D00018000000000000000, [45, 57, 50, 50, 51, 51, 55, 50, 48, 51, 54, 56, 53, 52, 55, 55, 53, 56, 48, 56]) = true := by decide +kernel
/-- One beyond both ends: no `long`, so a text like any other. -/
example : marksDecimal (0x003900000000000000000007, [57, 50, 50, 51, 51, 55, 50, 48, 51, 54, 56, 53, 52, 55, 55, 53, 56, 48, 56]) = true := by decide +kernel
example : marksDecimal (0x003900018000000000000000, [57, 50, 50, 51, 51, 55, 50, 48, 51, 54, 56, 53, 52, 55, 55, 53, 56, 48, 56]) = false := by decide +kernel
example : marksDecimal (0x002D00017FFFFFFFFFFFFFFF, [45, 57, 50, 50, 51, 51, 55, 50, 48, 51, 54, 56, 53, 52, 55, 55, 53, 56, 48, 57]) = false := by decide +kernel
example : marksDecimal (0x004100010000000000000007, [65]) = false := by decide +kernel
example : named [(7, [0]), (0x003700000000000000000007, [55])] = false := by decide +kernel

/-- `n.ToString(CultureInfo.InvariantCulture)` with 61 for the culture and 62 for the call, and `n.ToString()` for an enum with the type 70, whose value 1 has the name behind the literal.
    `0x7B000005` stands for the number of a value without a name. -/
def written (params : List Kind) (returns : Kind) (body : List Nat) : Image :=
  let i := texts params returns body
  { i with
    methods := i.methods ++ [⟨70, 0, true, false, [.int32], some (.ref (some 5)), 0, [], [0x46, 0x02, 0x17, 0x33, 6, 0x72, 1, 0, 0, 0x70, 0x2A, 0x02, 0x28, 5, 0, 0, 0x7B, 0x2A]⟩]
    externals := i.externals ++ [(61, .invariant), (62, .decimal false), (63, .nameOf), (64, .decimal true), (0x7B000005, .decimal false)] }
def ofInt (tail : List Nat := [0x2A]) (returns : Kind := .ref (some 5)) : Image :=
  let il := [0x0F, 0, 0x28, 61, 0, 0, 0, 0x28, 62, 0, 0, 0] ++ tail
  written [.int32] returns ((il.length * 4 + 2) :: il)
def ofEnum : Image := written [.int32] (.ref (some 5)) [0x3A, 0x0F, 0, 0xFE, 0x16, 70, 0, 0, 0, 0x6F, 63, 0, 0, 0, 0x2A]
private def numberOf : Image := ofInt [0x7B, 6, 0, 0, 0, 0x2A] .big
example : start numberOf [] [.num (.i32 7)] = .inr 0x003700010000000000000007 := by decide +kernel
example : start numberOf [] [.num (.i32 (-1))] = .inr 0x002D0001FFFFFFFFFFFFFFFF := by decide +kernel
example : start (ofInt [0x7B, 8, 0, 0, 0, 0x2A] .int32) [] [.num (.i32 (-120))] = .inr 4 := by decide +kernel
example : acceptedText ofInt = true := by decide +kernel
example : acceptedText ofEnum = true := by decide +kernel
/-- The same for a `long`, with the call 64. It reads 64 bits, and the call for an `int` 32: neither takes the other. -/
def ofLong (tail : List Nat := [0x2A]) (returns : Kind := .ref (some 5)) (call : Nat := 64) (param : Kind := .int64) : Image :=
  let il := [0x0F, 0, 0x28, 61, 0, 0, 0, 0x28, call, 0, 0, 0] ++ tail
  written [param] returns ((il.length * 4 + 2) :: il)
private def numberOfLong : Image := ofLong [0x7B, 6, 0, 0, 0, 0x2A] .big
example : start numberOfLong [] [.num (.i64 7)] = .inr 0x003700010000000000000007 := by decide +kernel
example : start numberOfLong [] [.num (.i64 9223372036854775807)] = .inr 0x003900017FFFFFFFFFFFFFFF := by decide +kernel
example : start numberOfLong [] [.num (.i64 (-9223372036854775808))] = .inr 0x002D00018000000000000000 := by decide +kernel
example : start (ofLong [0x7B, 8, 0, 0, 0, 0x2A] .int32) [] [.num (.i64 (-9223372036854775808))] = .inr 20 := by decide +kernel
example : acceptedText ofLong = true := by decide +kernel
example : acceptedText (ofLong (call := 62)) = false := by decide +kernel
example : acceptedText (ofLong (param := .int32)) = false := by decide +kernel
/-- The call on a value instead of its address, the culture alone, another use of the address, and a jump between the two are no valid code. -/
private def written? (body : List Nat) : Bool := acceptedText (written [.int32] (.ref (some 5)) ((body.length * 4 + 2) :: body))
example : written? [0x02, 0x28, 62, 0, 0, 0, 0x2A] = false := by decide +kernel
example : written? [0x02, 0x28, 61, 0, 0, 0, 0x28, 62, 0, 0, 0, 0x2A] = false := by decide +kernel
example : written? [0x28, 61, 0, 0, 0, 0x2A] = false := by decide +kernel
example : written? [0x0F, 0, 0x14, 0x28, 62, 0, 0, 0, 0x2A] = false := by decide +kernel
example : written? [0x0F, 0, 0x02, 0x2D, 0, 0x28, 61, 0, 0, 0, 0x28, 62, 0, 0, 0, 0x2A] = false := by decide +kernel
example : written? [0x02, 0x6F, 63, 0, 0, 0, 0x2A] = false := by decide +kernel
example : written? [0x0F, 0, 0x6F, 63, 0, 0, 0, 0x2A] = false := by decide +kernel

/-- `Ensures((string r) => r == <text>)`. -/
private def saysRule (text : Joined) : Contract := { joinRule text with params := [.int32] }
example : (saysRule (.decimal ⟨.arg 0, [], true⟩)).Obligation ofInt := by sel_program 20
example : True := by fail_if_success (refine refused ((saysRule (.literal 0x003700010000000000000007 1)).Obligation ofInt) ?_; sel_program 20; done)
                     trivial
/-- The text of an int is never the literal with the number 7. A value of the enum without a name is written as its number. -/
def neverRule : Contract := { saysRule (.literal 7 1) with ensures := .cond (.param 4 .bool) (.const (.bool false)) (bin .ne (.param 0 .big) (.param 2 .big)) }
example : neverRule.Obligation ofInt := by sel_program 20
example : True := by fail_if_success (refine refused (neverRule.Obligation ofEnum) ?_; sel_program 20; done)
                     trivial
def namedRule (name other : Joined) : Contract :=
  { saysRule name with
    observe := (saysRule name).observe ++ [.value ⟨.arg 0, [], true⟩ .int32, .joined other false, .joined other true]
    ensures := .cond (.param 4 .bool) (.const (.bool false)) (.cond (bin .eq (.param 5 .int32) (i32 1)) (bin .eq (.param 0 .big) (.param 2 .big)) (bin .eq (.param 0 .big) (.param 6 .big))) }
example : (namedRule (.literal 7 1) (.decimal ⟨.arg 0, [], true⟩)).Obligation ofEnum := by sel_program 20
/-- Two numbers have the same text only if they are the same: `Requires(b == n.ToString(…))` and `Requires(b == m.ToString(…))` say `n == m`. -/
def sameRule (op : Op2) : Contract where
  params := [.int32, .int32]
  returns := some .bool
  observe := [.joined (.decimal ⟨.arg 0, [], true⟩) false, .joined (.decimal ⟨.arg 1, [], true⟩) false, .value ⟨.arg 0, [], true⟩ .int32, .value ⟨.arg 1, [], true⟩ .int32]
  requires := bin .eq (.param 0 .big) (.param 1 .big)
  ensures := bin op (.param 2 .int32) (.param 3 .int32)
private def anything : Image := texts [.int32, .int32] .bool [0x0A, 0x16, 0x2A]
example : (sameRule .eq).Obligation anything := by sel_program 20
example : True := by fail_if_success (refine refused ((sameRule .ne).Obligation anything) ?_; sel_program 20; done)
                     trivial
/-- The same for every `long`, and the text of an `int` and that of a `long` are the same only for the same number. -/
def sameLongRule (left : Kind) (ty : Ty) (op : Op2) : Contract :=
  let wide (n : Nat) (ty : Ty) : Expr := if ty = .int64 then .param n .int64 else .widen (.param n ty)
  { sameRule op with
    params := [left, .int64]
    observe := [.joined (.decimal ⟨.arg 0, [], true⟩) false, .joined (.decimal ⟨.arg 1, [], true⟩) false, .value ⟨.arg 0, [], true⟩ ty, .value ⟨.arg 1, [], true⟩ .int64]
    ensures := bin op (wide 2 ty) (.param 3 .int64) }
private def anythingLong (left : Kind) : Image := texts [left, .int64] .bool [0x0A, 0x16, 0x2A]
example : (sameLongRule .int64 .int64 .eq).Obligation (anythingLong .int64) := by sel_program 20
example : (sameLongRule .int32 .int32 .eq).Obligation (anythingLong .int32) := by sel_program 20
example : True := by fail_if_success (refine refused ((sameLongRule .int64 .int64 .ne).Obligation (anythingLong .int64)) ?_; sel_program 20; done)
                     trivial
private def saysLongRule (text : Joined) : Contract := { joinRule text with params := [.int64] }
example : (saysLongRule (.decimal ⟨.arg 0, [], true⟩)).Obligation ofLong := by sel_program 20
example : True := by fail_if_success (refine refused ((saysLongRule (.literal 0x003900017FFFFFFFFFFFFFFF 19)).Obligation ofLong) ?_; sel_program 20; done)
                     trivial
/-- The first character of `a` is read out of its number, whatever the rest of the number is. -/
private def firstOf : Image :=
  let i := texts pair (.num .u16) [0x32, 0x02, 0x7B, 6, 0, 0, 0, 0x28, 65, 0, 0, 0, 0x2A]
  { i with externals := i.externals ++ [(65, .character 0)] }
example : start firstOf [string 0x004100000000000000000005] [.ref (some 0), .ref none] = .inr 65 := by decide +kernel
example : start firstOf [string 0xFFFF00010000000000000005] [.ref (some 0), .ref none] = .inr 65535 := by decide +kernel

/-! ## What sets, lists and dictionaries answer (ADR-62) -/

/-- Whether an object has a key, as `Contains` of a set: 60 is the question 0. The answer goes through a comparison with 0, and with `other` the key asked for is one more. -/
def holdsKey (other : Bool) : Image where
  entry := 1
  methods := [⟨1, 9, true, false, [.ref none, .int32], some .bool, 0, [], let il := [0x02, 0x03] ++ (if other then [0x17, 0x58] else []) ++ [0x6A, 0x28, 60, 0, 0, 0, 0x16, 0x6A, 0xFE, 0x03, 0x2A]; (il.length * 4 + 2) :: il⟩]
  externals := [(60, .ask 0)]
  fields := []
  classes := []
  overrides := []
  statics := []

/-- The method says yes exactly if the object has the key. -/
def holdsKeyRule (key : Key := .place ⟨.arg 1, [], true⟩) : Contract where
  params := [.ref none, .int32]
  returns := some .bool
  observe := [.isNull ⟨.arg 0, [], true⟩, .asked ⟨.arg 0, [], true⟩ key .bool]
  requires := .unary .not true (.param 0 .bool)
  ensures := bin .eq (.result .bool) (.param 1 .bool)

theorem holdsKey_ok : (holdsKeyRule).Obligation (holdsKey false) := by sel_program 20
/-- Nothing is known about another key, nor about a key that is only named by the rule. -/
example : True := by
  fail_if_success (refine ignore (p := (holdsKeyRule).Obligation (holdsKey true)) ?_; sel_program 20; done)
  fail_if_success (refine ignore (p := (holdsKeyRule (.literal 5)).Obligation (holdsKey false)) ?_; sel_program 20; done)
  trivial

/-- The object says yes to one key. A list has to be asked for by name, and its answer is that of its entries. -/
private def hasKey (asked : List (Nat × Nat × Int × Int)) (list : Bool) : Bool :=
  Start.check ⟨[.ref (some 0), .num (.i32 7)], if list then [] else [(0, [])], [], if list then [(true, .int32, [.num (.i32 7)])] else [], [], asked⟩
    { holdsKeyRule with requires := .param 1 .bool } (holdsKey false)
example : hasKey [(0, 0, 7, 1)] false = true := by decide +kernel
example : hasKey [(0, 0, 8, 1)] false = false := by decide +kernel
example : hasKey [(0, 0, 7, 1)] true = true := by decide +kernel
example : hasKey [(0, 0, 7, 0)] true = false := by decide +kernel
example : hasKey [(0, 0, 7, 1), (0, 0, 8, 1)] true = false := by decide +kernel
example : hasKey [] true = false := by decide +kernel

/-! ## Texts that are built piece by piece (ADR-40) -/

/-- A method on two strings with local variables that build a text. 54 is the constructor, 55 `AppendLiteral`, 56 `AppendFormatted` and 57 `ToStringAndClear`. -/
def builds (il : List Nat) (returns : Kind := .ref (some 5)) (locals : List Kind := [.builder, .builder]) : Image :=
  let i := texts pair returns []
  { i with
    methods := ⟨1, 9, true, false, pair, some returns, 0x11000001, locals, [0x13, 0x30, 8, 0, il.length, 0, 0, 0, 1, 0, 0, 0x11] ++ il⟩ :: i.methods.tail
    externals := i.externals ++ [(54, .builder .start), (55, .builder .literal), (56, .builder .part), (57, .builder .finish)] }
/-- The constructor on the variable, a part from the parameter, and the text of the variable. -/
private def begun (v : Nat) : List Nat := [0x12, v, 0x16, 0x16, 0x28, 54, 0, 0, 0]
private def part (v arg : Nat) : List Nat := [0x12, v, 0x02 + arg, 0x28, 56, 0, 0, 0]
private def ended (v : Nat) : List Nat := [0x12, v, 0x28, 57, 0, 0, 0]
private def lengthOf : List Nat := [0x7B, 8, 0, 0, 0, 0x2A]
def inOrder : Image := builds (begun 0 ++ part 0 0 ++ part 0 1 ++ ended 0 ++ [0x2A])
def lengthBuilt (il : List Nat) : Image := builds (il ++ ended 0 ++ lengthOf) .int32
example : start (lengthBuilt (begun 0 ++ part 0 0 ++ part 0 1)) [string 7 2, string 8 3] [.ref (some 0), .ref (some 1)] = .inr 5 := by decide +kernel
example : start (lengthBuilt (begun 0 ++ part 0 0 ++ part 0 1)) [string 7 2] [.ref (some 0), .ref none] = .inr 2 := by decide +kernel
/-- The text of a builder nothing was added to is empty and not null. The constructor forgets what was there. -/
example : start (lengthBuilt (begun 0)) [] [.ref none, .ref none] = .inr 0 := by decide +kernel
example : start (lengthBuilt (begun 0 ++ part 0 0 ++ begun 0 ++ part 0 1)) [string 7 2, string 8 3] [.ref (some 0), .ref (some 1)] = .inr 3 := by decide +kernel
/-- Without the constructor, and behind `ToStringAndClear`, the variable has no value. -/
example : start (lengthBuilt (part 0 0)) [string 7 2] [.ref (some 0), .ref none] = .inl "stuck" := by decide +kernel
example : start (lengthBuilt (begun 0 ++ ended 0 ++ [0x26] ++ part 0 0)) [string 7 2] [.ref (some 0), .ref none] = .inl "stuck" := by decide +kernel
/-- The constructor asks for memory: for the numbers of a text in the source there is enough, for these there never is. -/
example : start (lengthBuilt ([0x12, 0, 0x20, 0xFF, 0xFF, 0, 0, 0x20, 0xFF, 0xFF, 0, 0, 0x28, 54, 0, 0, 0])) [] [.ref none, .ref none] = .inr 0 := by decide +kernel
example : start (lengthBuilt ([0x12, 0, 0x16, 0x20, 0, 0, 1, 0, 0x28, 54, 0, 0, 0])) [] [.ref none, .ref none] = .inl "stuck" := by decide +kernel
example : start (lengthBuilt ([0x12, 0, 0x15, 0x16, 0x28, 54, 0, 0, 0])) [] [.ref none, .ref none] = .inl "stuck" := by decide +kernel
/-- `AppendLiteral` throws for null. -/
example : start (lengthBuilt (begun 0 ++ [0x12, 0, 0x02, 0x28, 55, 0, 0, 0])) [] [.ref none, .ref none] = .inl "threw" := by decide +kernel
example : start (lengthBuilt (begun 0 ++ [0x12, 0, 0x02, 0x28, 55, 0, 0, 0])) [string 7 2] [.ref (some 0), .ref none] = .inr 2 := by decide +kernel

example : acceptedText inOrder = true := by decide +kernel
example : (joinRule (.join textA textB)).Obligation inOrder := by sel_program 60
example : True := by fail_if_success (refine refused ((joinRule (.join textB textA)).Obligation inOrder) ?_; sel_program 60; done)
                     trivial
/-- The address stands for the variable and not for what was in it: here `b` is added while the address for `a` lies on the stack. -/
def between : Image := builds (begun 0 ++ [0x12, 0] ++ part 0 1 ++ [0x02, 0x28, 56, 0, 0, 0] ++ ended 0 ++ [0x2A])
example : acceptedText between = true := by decide +kernel
example : (joinRule (.join textB textA)).Obligation between := by sel_program 60
example : True := by fail_if_success (refine refused ((joinRule (.join textA textB)).Obligation between) ?_; sel_program 60; done)
                     trivial
/-- Two variables: each part goes to the one whose address lies there. -/
def apart : Image := builds (begun 0 ++ begun 1 ++ [0x12, 0, 0x12, 1, 0x03, 0x28, 56, 0, 0, 0, 0x02, 0x28, 56, 0, 0, 0] ++ part 0 1 ++ ended 0 ++ [0x2A])
example : (joinRule (.join textA textB)).Obligation apart := by sel_program 60
/-- In a `try` C# makes the builder with `newobj` and stores it. -/
def onStack : List Nat := [0x16, 0x16, 0x73, 54, 0, 0, 0]
def stored : Image := builds (onStack ++ [0x0A] ++ part 0 0 ++ part 0 1 ++ ended 0 ++ [0x2A])
example : acceptedText stored = true := by decide +kernel
example : (joinRule (.join textA textB)).Obligation stored := by sel_program 60
/-- A builder is not copied, neither out of its variable nor on the stack: both would write to the same memory. -/
example : acceptedText (builds (onStack ++ [0x25, 0x0A, 0x0B] ++ ended 0 ++ [0x2A])) = false := by decide +kernel
example : acceptedText (builds (onStack ++ [0x0A, 0x06, 0x0B] ++ ended 0 ++ [0x2A])) = false := by decide +kernel
/-- Its address goes to no method, is not returned, stored, or compared, and stands for no string. -/
example : acceptedText (builds (begun 0 ++ [0x12, 0, 0x02, 0x28, 40, 0, 0, 0, 0x2A]) .bool) = false := by decide +kernel
example : acceptedText (builds (begun 0 ++ [0x12, 0, 0x2A])) = false := by decide +kernel
example : acceptedText (builds (begun 0 ++ [0x12, 0, 0x0B, 0x02, 0x2A])) = false := by decide +kernel
example : acceptedText (builds (begun 0 ++ [0x12, 0, 0x14, 0xFE, 0x01, 0x2A]) .bool) = false := by decide +kernel
example : acceptedText (builds (begun 0 ++ [0x12, 0, 0x12, 0, 0x28, 56, 0, 0, 0] ++ ended 0 ++ [0x2A])) = false := by decide +kernel
/-- Its members are called on nothing else, take only strings, and need the class that stands for them. -/
example : acceptedText (builds ([0x02, 0x03, 0x28, 56, 0, 0, 0] ++ [0x02, 0x2A])) = false := by decide +kernel
example : acceptedText (builds (begun 0 ++ [0x12, 0, 0x16, 0x28, 56, 0, 0, 0] ++ ended 0 ++ [0x2A])) = false := by decide +kernel
example : acceptedText { inOrder with text := none } = false := by decide +kernel
/-- The address of a variable of another type, and a parameter that is a builder. -/
example : acceptedText (builds (begun 0 ++ ended 0 ++ [0x2A]) (locals := [.other])) = false := by decide +kernel
example : acceptedText (texts [.builder, .ref (some 5)] (.ref (some 5)) [0x26, 0x0F, 0x00, 0x03, 0x28, 56, 0, 0, 0, 0x2A]) = false := by decide +kernel

/-! ## Constants in static fields (ADR-22) -/

/-- `return a + F;` with `static readonly int F = 7`, and the same without the method that says what `F` holds. -/
def constant (known : Bool) : Image := { numbers [.int32] .int32 [0x22, 0x02, 0x7E, 1, 0, 0, 0x04, 0x58, 0x2A] with
  methods := (numbers [.int32] .int32 [0x22, 0x02, 0x7E, 1, 0, 0, 0x04, 0x58, 0x2A]).methods ++ if known then [⟨0x04000001, 9, true, false, [], some .int32, 0, [], [0x0A, 0x1D, 0x2A]⟩] else [] }
example : start (constant true) [] [.num (.i32 5)] = .inr 12 := by decide +kernel
example : start (constant false) [] [.num (.i32 5)] = .inl "stuck" := by decide +kernel

/-! ## Protected regions (ADR-26) -/

/-- `try { x = checked(a + 1); } finally { <last> } return x;` in a body of 32 bytes with one small clause, which starts at `start` and is of the given kind. -/
def guarding (kind start : Nat) (last : List Nat) (type : Nat := 0) : Image := { numbers [.int32] .int32 [] with
  methods := [⟨1, 9, true, false, [.int32], some .int32, 0x11000001, [.int32],
    [0x1B, 0x30, 2, 0, 16, 0, 0, 0, 1, 0, 0, 0x11, 0x02, 0x17, 0xD6, 0x0A, 0xDE, 0x08] ++ last ++ [if kind = 0 then 0x00 else 0xDC, 0x06, 0x2A,
      0x01, 0x10, 0, 0, kind, 0, start, 0, 6 - start, 6, 0, 8, type, 0, 0, 0]⟩]
  caught := [(1, [.overflow, .other]), (2, [.overflow]), (3, [.divideByZero])] }
/-- `x = 7 - x;`, then an instruction that does nothing. -/
def changes : List Nat := [0x1D, 0x06, 0x59, 0x0A, 0x00, 0x00, 0x00]
example : start (guarding 2 0 changes) [] [.num (.i32 2)] = .inr 4 := by decide +kernel
example : start (guarding 2 0 changes) [] [.num (.i32 2147483647)] = .inl "threw" := by decide +kernel
/-- A `finally` that divides by zero ends in that exception, whether or not there was one before. -/
def divides : List Nat := [0x1D, 0x16, 0x5B, 0x0A, 0x00, 0x00, 0x00]
example : start (guarding 2 0 divides) [] [.num (.i32 2147483647)] = .inl "threw" := by decide +kernel
/-- `catch { x = 9; }`: for everything, for the exception that is raised, for another one, and for a type nothing is said about. -/
def catches : List Nat := [0x26, 0x1F, 0x09, 0x0A, 0x00, 0x00, 0xDE]
example : start (guarding 0 0 catches 1) [] [.num (.i32 2)] = .inr 3 := by decide +kernel
example : start (guarding 0 0 catches 1) [] [.num (.i32 2147483647)] = .inr 9 := by decide +kernel
example : start (guarding 0 0 catches 2) [] [.num (.i32 2147483647)] = .inr 9 := by decide +kernel
example : start (guarding 0 0 catches 3) [] [.num (.i32 2147483647)] = .inl "threw" := by decide +kernel
example : start (guarding 0 0 catches 4) [] [.num (.i32 2147483647)] = .inl "stuck" := by decide +kernel
private def reads (i : Image) : Bool := match load i with | some p => p.valid | none => false
example : reads (guarding 2 0 changes) = true := by decide +kernel
example : reads (guarding 2 0 divides) = true := by decide +kernel
/-- A filter, a `try` that is entered with a value on the stack, and a handler that runs over its end are not read. -/
example : reads (guarding 1 0 changes) = false := by decide +kernel
example : reads (guarding 2 1 changes) = false := by decide +kernel
example : reads (guarding 0 0 changes 1) = false := by decide +kernel
/-- `throw;` in a `catch` goes on with the exception. In a `finally` there is none to go on with, and a `catch` does not end like a `finally`. -/
example : start (guarding 0 0 [0x26, 0xFE, 0x1A, 0x00, 0x00, 0x00, 0xDE] 1) [] [.num (.i32 2147483647)] = .inl "threw" := by decide +kernel
example : reads (guarding 2 0 [0xFE, 0x1A, 0x00, 0x00, 0x00, 0x00, 0x00]) = false := by decide +kernel
example : reads (guarding 0 0 [0x26, 0xDC, 0x00, 0x00, 0x00, 0x00, 0xDE] 1) = false := by decide +kernel

/-! ## Exception filters (ADR-37) -/

/-- `try { x = checked(a + 1); } catch when (<filter>) { x = 9; } return x;`. The filter is code that starts with the exception on the stack. -/
def filtering (filter : List Nat) : Image := { numbers [.int32] .int32 [] with
  methods := [⟨1, 9, true, false, [.int32], some .int32, 0x11000001, [.int32],
    [0x1B, 0x30, 2, 0, 14 + filter.length, 0, 0, 0, 1, 0, 0, 0x11, 0x02, 0x17, 0xD6, 0x0A, 0xDE, 6 + filter.length] ++ filter ++ [0x26, 0x1F, 0x09, 0x0A, 0xDE, 0x00, 0x06, 0x2A] ++
      List.replicate ((4 - (14 + filter.length) % 4) % 4) 0 ++ [0x01, 0x10, 0, 0, 1, 0, 0, 0, 6, 6 + filter.length, 0, 6, 6, 0, 0, 0]⟩]
  caught := [(0, [.overflow, .other]), (1, [.overflow, .other]), (2, [.overflow]), (3, [.divideByZero])] }
/-- The test of a type in front of a filter, as C# writes it. -/
def typed (type : Nat) (filter : List Nat) : List Nat := [0x75, type, 0, 0, 0, 0x25, 0x2D, 0x04, 0x26, 0x16, 0x2B, filter.length] ++ filter ++ [0xFE, 0x11]
/-- `a > 0` and `a < 0`, behind the `pop` of the exception. -/
def aboveZero : List Nat := [0x26, 0x02, 0x16, 0xFE, 0x02]
def belowZero : List Nat := [0x26, 0x02, 0x16, 0xFE, 0x04]
example : reads (filtering (aboveZero ++ [0xFE, 0x11])) = true := by decide +kernel
example : reads (filtering (typed 2 aboveZero)) = true := by decide +kernel
example : start (filtering (aboveZero ++ [0xFE, 0x11])) [] [.num (.i32 2)] = .inr 3 := by decide +kernel
example : start (filtering (aboveZero ++ [0xFE, 0x11])) [] [.num (.i32 2147483647)] = .inr 9 := by decide +kernel
example : start (filtering (belowZero ++ [0xFE, 0x11])) [] [.num (.i32 2147483647)] = .inl "threw" := by decide +kernel
example : start (filtering (typed 2 aboveZero)) [] [.num (.i32 2147483647)] = .inr 9 := by decide +kernel
example : start (filtering (typed 2 belowZero)) [] [.num (.i32 2147483647)] = .inl "threw" := by decide +kernel
example : start (filtering (typed 3 aboveZero)) [] [.num (.i32 2147483647)] = .inl "threw" := by decide +kernel
/-- `e is T`: the exception that is raised, and another one. A type nothing is said about has no meaning. -/
def whenOf (type : Nat) : List Nat := typed 1 [0x75, type, 0, 0, 0, 0x14, 0xFE, 0x03]
example : start (filtering (whenOf 2)) [] [.num (.i32 2147483647)] = .inr 9 := by decide +kernel
example : start (filtering (whenOf 3)) [] [.num (.i32 2147483647)] = .inl "threw" := by decide +kernel
example : reads (filtering (whenOf 2)) = true := by decide +kernel
example : reads (filtering (whenOf 4)) = false := by decide +kernel
example : start (filtering (typed 4 aboveZero)) [] [.num (.i32 2147483647)] = .inl "stuck" := by decide +kernel
/-- An exception in the filter, here `1 / 0`, is the answer no. -/
example : start (filtering [0x26, 0x17, 0x16, 0x5B, 0xFE, 0x11]) [] [.num (.i32 2147483647)] = .inl "threw" := by decide +kernel
/-- What goes on then is the exception the filter was asked about, not the one of the filter. -/
def raised (i : Image) (args : List Value) : Option Exn :=
  match (load i).bind fun p => (enter p i.entry args).map fun f => run p 40 f ⟨[], fun _ => .ref none, .base⟩ with
  | some (.threw e _) => some e
  | _ => none
example : raised (filtering [0x26, 0x17, 0x16, 0x5B, 0xFE, 0x11]) [.num (.i32 2147483647)] = some .overflow := by decide +kernel
example : raised (filtering (belowZero ++ [0xFE, 0x11])) [.num (.i32 2147483647)] = some .overflow := by decide +kernel
example : reads { guarding 0 0 catches 1 with caught := [(0, [.overflow, .other])] } = true := by decide +kernel
/-- The type 0 stands for a `catch when` without a type. In the metadata it names nothing: neither a clause nor a type test can have it. -/
example : reads (filtering (typed 0 aboveZero)) = false := by decide +kernel
example : reads (filtering (whenOf 0)) = false := by decide +kernel
example : reads { guarding 0 0 catches 0 with caught := [(0, [.overflow, .other])] } = false := by decide +kernel
/-- The exception compared with null, `x++` in the filter, and a filter that ends in another way are not read. -/
example : reads (filtering [0x14, 0xFE, 0x03, 0xFE, 0x11]) = false := by decide +kernel
example : reads (filtering [0x26, 0x06, 0x17, 0x58, 0x0A, 0x17, 0xFE, 0x11]) = false := by decide +kernel
example : reads (filtering [0x26, 0x17, 0x26, 0x2B, 0xFD]) = false := by decide +kernel

/-! ## New arrays (ADR-29) -/

/-- A small body with its header. -/
def tiny (code : List Nat) : List Nat := (4 * code.length + 2) :: code
/-- A method on numbers that makes arrays of the types 21 to 24, and the static 7 that `Array.Empty<int>()` returns. -/
def making (params : List Kind) (returns : Kind) (code : List Nat) : Image := { numbers params returns (tiny code) with
  statics := [(7, .emptyArray .int32)]
  entries := [(21, .int32), (22, .bool), (23, .num .i8), (24, .ref none)] }
private def valid (i : Image) : Bool := match load i with | some p => p.valid | none => false
/-- `new[] { a, b }` as the compiler writes it: 2 entries, `a` at `first` and `b` at `second`. -/
def two (first second : Nat) : Image := making [.int32, .int32] (.array .int32)
  [0x18, 0x8D, 21, 0, 0, 0, 0x25, 0x16 + first, 0x02, 0x9E, 0x25, 0x16 + second, 0x03, 0x9E, 0x2A]
def twoRule (length : Int) : Contract := ⟨[.int32, .int32], some (.array .int32), both ++
  [.value ⟨.result, [lengthStep], false⟩ .int32, .value ⟨.result, [entryStep 0], false⟩ .int32, .value ⟨.result, [entryStep 1], false⟩ .int32], [], .const (.bool true),
  bin .and (bin .eq (.param 2 .int32) (i32 length)) (bin .and (bin .eq (.param 3 .int32) (.param 0 .int32)) (bin .eq (.param 4 .int32) (.param 1 .int32)))⟩
example : (twoRule 2).Obligation (two 0 1) := by sel_outcomes 20 []
/-- Entries in the wrong order, the length one off, and one entry stored twice: no proof. -/
example : True := by fail_if_success (refine refused ((twoRule 2).Obligation (two 1 0)) ?_; sel_outcomes 20 []; done)
                     trivial
example : True := by fail_if_success (refine refused ((twoRule 3).Obligation (two 0 1)) ?_; sel_outcomes 20 []; done)
                     trivial
example : True := by fail_if_success (refine refused ((twoRule 2).Obligation (two 0 0)) ?_; sel_outcomes 20 []; done)
                     trivial
/-- A store beyond the end, a negative length and a store into null end in an exception. -/
example : start (two 0 2) [] [.num (.i32 3), .num (.i32 4)] = .inl "threw" := by decide +kernel
example : start (making [.int32] .int32 [0x02, 0x8D, 21, 0, 0, 0, 0x26, 0x17, 0x2A]) [] [.num (.i32 (-1))] = .inl "threw" := by decide +kernel
example : start (making [.array .int32] .int32 [0x02, 0x16, 0x17, 0x9E, 0x17, 0x2A]) [] [.ref none] = .inl "threw" := by decide +kernel
/-- `new sbyte[1]`: a store keeps the low bits, and the load extends the sign. `ldelem.u1` of the same entry would not, and the model gives no answer. -/
def narrow (load : Nat) : Image := making [.int32] .int32 [0x17, 0x8D, 23, 0, 0, 0, 0x25, 0x16, 0x02, 0x67, 0x9C, 0x16, load, 0x2A]
example : start (narrow 0x90) [] [.num (.i32 255)] = .inr (-1) := by decide +kernel
example : start (narrow 0x91) [] [.num (.i32 255)] = .inl "stuck" := by decide +kernel
/-- `stelem.i1` of 2 into `bool[]`: that is no `bool`. An `int` does not go into `bool[]` with `stelem.i4`. -/
def flag (value store : Nat) : Image := making [] .bool [0x17, 0x8D, 22, 0, 0, 0, 0x25, 0x16, value, store, 0x16, 0x91, 0x2A]
example : start (flag 0x17 0x9C) [] [] = .inr 1 := by decide +kernel
example : start (flag 0x18 0x9C) [] [] = .inl "stuck" := by decide +kernel
example : start (flag 0x17 0x9E) [] [] = .inl "stuck" := by decide +kernel
/-- `Array.Empty<int>()` is the same array every time, and a new empty one is another. -/
def again (second : List Nat) : Image := making [] .bool ([0x28, 7, 0, 0, 0] ++ second ++ [0xFE, 0x01, 0x2A])
def same7 : List Nat := [0x28, 7, 0, 0, 0]
def fresh : List Nat := [0x16, 0x8D, 21, 0, 0, 0]
def isResult (b : Bool) : Contract := ⟨[], some .bool, [], [], .const (.bool true), bin .eq (.result .bool) (.const (.bool b))⟩
example : (isResult true).Obligation (again same7) := by sel_outcomes 20 []
example : (isResult false).Obligation (again fresh) := by sel_outcomes 20 []
example : True := by fail_if_success (refine refused ((isResult true).Obligation (again fresh)) ?_; sel_outcomes 20 []; done)
                     trivial
/-- Nothing is stored into what `Array.Empty` returns: `stsfld` on its token is no valid code. -/
def storing (s : Static) : Image := { making [] .int32 [0x14, 0x80, 7, 0, 0, 0, 0x17, 0x2A] with statics := [(7, s)] }
example : valid (storing (.instance 1)) = true := by decide +kernel
example : valid (storing (.emptyArray .int32)) = false := by decide +kernel
/-- An array of strings: an entry is a string, not a reference, and a string goes into no other array. `ldelem.ref; ldarg.1; ceq` compares two strings. -/
def held (body : List Nat) : Image := { texts [.array (.ref (some 5)), .ref (some 5)] .bool (tiny body) with
  entries := [(24, .ref none), (25, .ref (some 5)), (26, .int32)] }
example : acceptedText (held [0x02, 0x16, 0x9A, 0x14, 0xFE, 0x01, 0x2A]) = true := by decide +kernel
example : acceptedText (held [0x02, 0x16, 0x9A, 0x03, 0xFE, 0x01, 0x2A]) = false := by decide +kernel
private def store (type : Nat) : List Nat := [0x17, 0x8D, type, 0, 0, 0, 0x25, 0x16, 0x03, 0xA2, 0x16, 0x9A, 0x14, 0xFE, 0x01, 0x2A]
example : acceptedText (held (store 25)) = true := by decide +kernel
example : acceptedText (held (store 24)) = false := by decide +kernel
/-- Two arrays of strings may be compared, and one may go on as an object nothing is known about: `ldarg.0; ret`. Then no method of the program reads an entry of such
    an object (`ldarg.2; ldc.i4.0; ldelem.ref`): it could be that array, and the string a mere reference. Each of the two alone is valid. -/
def row : Kind := .array (.ref (some 5))
def handing (returns : Kind) (body : List Nat) : Image := texts [row, row, .ref none] returns (tiny body)
def readsObject : List Nat := [0x04, 0x16, 0x9A, 0x14, 0xFE, 0x01]
example : acceptedText (handing .bool [0x02, 0x03, 0xFE, 0x01, 0x2A]) = true := by decide +kernel
example : acceptedText (handing .bool [0x02, 0x04, 0xFE, 0x01, 0x2A]) = true := by decide +kernel
example : acceptedText (handing (.ref none) [0x02, 0x2A]) = true := by decide +kernel
example : acceptedText (handing .bool (readsObject ++ [0x2A])) = true := by decide +kernel
example : acceptedText (handing (.ref none) (readsObject ++ [0x26, 0x02, 0x2A])) = false := by decide +kernel
example : acceptedText { handing (.ref none) [0x02, 0x2A] with methods := (handing (.ref none) [0x02, 0x2A]).methods ++
  [⟨2, 9, true, false, [row, row, .ref none], some .bool, 0, [], tiny (readsObject ++ [0x2A])⟩] } = false := by decide +kernel
/-- A string itself does not go on, and neither does it come out of an array that did: `ldarg.0; ldc.i4.0; ldelem.ref; ret`. -/
example : acceptedText (handing row [0x02, 0x2A]) = true := by decide +kernel
example : acceptedText (handing (.ref none) [0x02, 0x16, 0x9A, 0x2A]) = false := by decide +kernel
/-- `Enumerable.Reverse` of both arrays, and what follows (ADR-13). The model makes two objects, and .NET returns the same one for two empty arrays. So the results go only
    into `SequenceEqual`, where nothing asks which object they are. -/
def turning (returns : Kind) (body : List Nat) : Image := { numbers [.array .int32, .array .int32] returns [] with
  methods := [⟨1, 9, true, false, [.array .int32, .array .int32], some returns, 0x11000001, [.ref none], fat 3 body⟩, ⟨2, 9, true, false, [.ref none, .ref none], some .bool, 0, [], tiny [0x02, 0x03, 0xFE, 0x01, 0x2A]⟩]
  externals := [(31, .reverseInts), (32, .iteratorEqual)] }
def turned (rest : List Nat) : List Nat := [0x02, 0x28, 31, 0, 0, 0, 0x03, 0x28, 31, 0, 0, 0] ++ rest
def compared : List Nat := [0x28, 32, 0, 0, 0, 0x2A]
def twoEmpty (body : List Nat) : String ⊕ Int := start (turning .bool body) [.array .int32 [], .array .int32 []] [.ref (some 0), .ref (some 1)]
example : valid (turning .bool (turned compared)) = true := by decide +kernel
example : twoEmpty (turned compared) = .inr 1 := by decide +kernel
/-- `ceq`, which is false in the model and true on .NET, `cgt.un`, `beq.s`, `brtrue.s`, `ldlen`, `stloc.0` and the call of a method that compares two objects:
    invalid for the results of `Reverse`, and valid for the two arrays themselves. -/
def asking : List (List Nat) := [[0xFE, 0x01, 0x2A], [0xFE, 0x03, 0x2A], [0x2E, 2, 0x16, 0x2A, 0x17, 0x2A], [0x2D, 3, 0x26, 0x16, 0x2A, 0x26, 0x17, 0x2A],
  [0x8E, 0x69, 0x26, 0x26, 0x17, 0x2A], [0x0A, 0x26, 0x17, 0x2A], [0x28, 2, 0, 0, 0, 0x2A]]
example : twoEmpty (turned [0xFE, 0x01, 0x2A]) = .inr 0 := by decide +kernel
example : asking.any (fun rest => valid (turning .bool (turned rest))) = false := by decide +kernel
example : asking.all (fun rest => valid (turning .bool ([0x02, 0x03] ++ rest))) = true := by decide +kernel
/-- `ret` as well. `pop` and `dup` ask for nothing, so both sides can be one result. An array is none: `pop; ldarg.0`. -/
example : [turned [0x26, 0x2A], turned [0x26, 0x26, 0x02, 0x2A]].map (fun b => valid (turning (.ref none) b)) = [false, true] := by decide +kernel
example : [turned ([0x26, 0x25] ++ compared), turned ([0x26, 0x02] ++ compared), [0x02, 0x03] ++ compared].map (fun b => valid (turning .bool b)) = [true, false, false] := by decide +kernel
/-- Two methods with one token: the image is not valid, because the first would hide the second. -/
example : valid { numbers [.int32] .int32 [0x0A, 0x02, 0x2A] with methods := (numbers [.int32] .int32 [0x0A, 0x02, 0x2A]).methods ++ (numbers [.int32] .int32 [0x0A, 0x17, 0x2A]).methods } = false := by decide +kernel

/-! ## What the path has answered -/

-- The answer of a joined call is found in the rule with its sides exchanged and written in another way, whether it is yes or no. Everything else the path knows is left out.
example (a b x y : Int) (_ : ¬(a % 8 = b % 8 ∧ (a % 8 = 0 ∨ x = y))) : ¬(b % 8 = a % 8 ∧ (b % 8 = 0 ∨ ¬b % 8 = 0 ∧ y = x)) := by sel_answered
example (a b x y : Int) (_ : a % 8 = b % 8 ∧ (a % 8 = 0 ∨ x = y)) : b % 8 = a % 8 ∧ (b % 8 = 0 ∨ ¬b % 8 = 0 ∧ y = x) := by sel_answered
-- issue 171. The path has already removed `a % 8 = b % 8` from the question, so what is left speaks about some of the values of the answer only.
example (a b x y : Int) (_ : ¬(¬a % 8 = b % 8 ∨ (¬a % 8 = 0 ∧ ¬x = y))) : ¬(¬(a % 8 = 0 ∨ ¬a % 8 = 0 ∧ x = y)) := by sel_answered
-- A part about a value the answer does not name stays open.
example (a b c d : Int) (_ : a = b ∨ a = c) (_ : b = 0) (_ : c = 0) (_ : d = 0) : a = b ∨ a = d := by
  fail_if_success sel_answered
  omega

/-! A path that cannot be taken can know `n = n + 1` next to the answer of a joined call. Rewriting with it never ends; the path is decided by its contradiction. -/

example (n a b : Int) (_answer : ¬(a = b ∧ 0 ≤ n)) (_never : n = n + 1) : a = 0 := by
  first
    | sel_or_fail simp_all only []
    | omega

/-! ## An end for `omega`

`sel_linear` answers what `omega` answers, but it gives up before a step that makes too many constraints. -/

example (a b : Int) (h : a ≤ b) : a ≤ b := by sel_linear
example (a : Int) (_ : 0 ≤ a) : a % 8 ≤ a ∧ 8 * (a / 8) ≤ a := by sel_linear
-- Of the two choices the first one says nothing new, and the second one needs both sides.
example (a b : Int) (_ : 0 ≤ a) (_ : 0 ≤ a ∨ 1 ≤ a) (_ : a = b ∨ a = b + 1) (_ : ¬a = b) : b < a := by sel_linear
/-- error: the linear constraints have no contradiction -/
#guard_msgs in example (a b : Int) (_ : a ≤ b) : b ≤ a := by sel_linear
/-- error: the linear constraints have no contradiction -/
#guard_msgs in example (a b : Int) (_ : a = b ∨ a = b + 1) : a = b := by sel_linear

-- Three choices that no one of them decides are eight cases, so three may be too few for them.
example (a b c n : Int) (_ : n = (if 0 < a then 2 else 0) + (if 0 < b then 2 else 0) + (if 0 < c then 2 else 0)) : n % 2 = 0 := by sel_linear
/-- error: too many cases -/
#guard_msgs in example (a b c n : Int) (_ : n = (if 0 < a then 2 else 0) + (if 0 < b then 2 else 0) + (if 0 < c then 2 else 0)) : n % 2 = 0 := by sel_linear 3

/-- What a method knows that returns `x * x - 2 * x * y + y * y` for two numbers from -1000 to 1000, with what `sel_facts` adds about the three products. -/
private def products (x y : Int) : Prop :=
  -1000 ≤ x ∧ x ≤ 1000 ∧ -1000 ≤ y ∧ y ≤ 1000 ∧ 2 * x * y = 2 * (x * y) ∧
  -2000 * x - 1000000 ≤ x * x ∧ 2000 * x - 1000000 ≤ x * x ∧ x * x ≤ 1000000 ∧
  -2000 * y - 1000000 ≤ y * y ∧ 2000 * y - 1000000 ≤ y * y ∧ y * y ≤ 1000000 ∧
  -2000 * y - 2000 * x - 2000000 ≤ 2 * x * y ∧ 2000 * y + 2000 * x - 2000000 ≤ 2 * x * y ∧
  2 * x * y ≤ -2000 * y + 2000 * x + 2000000 ∧ 2 * x * y ≤ 2000 * y - 2000 * x + 2000000

private def wrap (a : Int) : Int := (a + 2147483648) % 4294967296 - 2147483648
private def result (x y : Int) : Int := wrap (wrap (wrap (x * x) - wrap (2 * x * y)) + wrap (y * y))

example (x y : Int) (_ : products x y) : result x y ≤ 4000000 := by simp only [products, result, wrap] at *; sel_linear
/-- error: too many linear constraints -/
#guard_msgs in example (x y : Int) (_ : products x y) : 0 ≤ result x y := by simp only [products, result, wrap] at *; sel_linear
/-- error: too many linear constraints -/
#guard_msgs in example (x y : Int) (_ : products x y) (_ : ¬0 ≤ result x y) : x ≤ 2 * x := by simp only [products, result, wrap] at *; sel_linear
example (x y : Int) (_ : products x y) (_ : ¬0 ≤ result x y) : x ≤ 2 * x + 1000 := by simp only [products, result, wrap] at *; sel_linear

end Selvage.Program.Examples
