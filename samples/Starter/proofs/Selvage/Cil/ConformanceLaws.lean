import Selvage.Cil.Decode
import Selvage.Cil.Check
import Selvage.Cil.ConformanceExamples

/-!
# Laws of the CIL model

What `Conformance` and `ConformanceRuns` check for recorded values, this file proves for all of them: what each
instruction computes, what it refuses, and which rules can never be proven. A law states the meaning
in terms of integers and not in terms of the definition it checks, wherever the two differ.

Not part of the library a project builds; `Conformance` imports it.
-/

namespace Selvage.Cil.Laws
open Selvage Selvage.Cil

/-! ## Arithmetic: the exact result, or an overflow -/

theorem fits32_bmod {n : Int} (h : Fits32 n) : n.bmod (2 ^ 32) = n := by
  unfold Fits32 at h; simp only [Int.bmod_def]; omega
theorem fits64_bmod {n : Int} (h : Fits64 n) : n.bmod (2 ^ 64) = n := by
  unfold Fits64 at h; simp only [Int.bmod_def]; omega

/-- A checked operation that returns has computed the exact integer. -/
def Exact (op : BinOp) (f : Int → Int → Int) : Prop :=
  (∀ a b : BitVec 32, Fits32 (f a.toInt b.toInt) → ∃ r, binop op (.i32 a) (.i32 b) = .ok (.i32 r) ∧ r.toInt = f a.toInt b.toInt) ∧
  (∀ a b : BitVec 64, Fits64 (f a.toInt b.toInt) → ∃ r, binop op (.i64 a) (.i64 b) = .ok (.i64 r) ∧ r.toInt = f a.toInt b.toInt)

/-- A checked operation whose exact result does not fit throws; it never returns a wrapped value. -/
def Overflows (op : BinOp) (f : Int → Int → Int) : Prop :=
  (∀ a b : BitVec 32, ¬ Fits32 (f a.toInt b.toInt) → binop op (.i32 a) (.i32 b) = .error .overflow) ∧
  (∀ a b : BitVec 64, ¬ Fits64 (f a.toInt b.toInt) → binop op (.i64 a) (.i64 b) = .error .overflow)

/-- An unchecked operation returns the exact result modulo 2^width, read as signed. -/
def Wraps (op : BinOp) (f : Int → Int → Int) : Prop :=
  (∀ a b : BitVec 32, ∃ r, binop op (.i32 a) (.i32 b) = .ok (.i32 r) ∧ r.toInt = (f a.toInt b.toInt).bmod (2 ^ 32)) ∧
  (∀ a b : BitVec 64, ∃ r, binop op (.i64 a) (.i64 b) = .ok (.i64 r) ∧ r.toInt = (f a.toInt b.toInt).bmod (2 ^ 64))

theorem add_wraps : Wraps .add (· + ·) := ⟨fun a b => ⟨a + b, rfl, BitVec.toInt_add a b⟩, fun a b => ⟨a + b, rfl, BitVec.toInt_add a b⟩⟩
theorem sub_wraps : Wraps .sub (· - ·) := ⟨fun a b => ⟨a - b, rfl, BitVec.toInt_sub⟩, fun a b => ⟨a - b, rfl, BitVec.toInt_sub⟩⟩
theorem mul_wraps : Wraps .mul (· * ·) := ⟨fun a b => ⟨a * b, rfl, BitVec.toInt_mul a b⟩, fun a b => ⟨a * b, rfl, BitVec.toInt_mul a b⟩⟩

theorem addOvf_exact : Exact .addOvf (· + ·) :=
  ⟨fun a b h => ⟨a + b, by simp [binop, checked, test, h], by rw [BitVec.toInt_add, fits32_bmod h]⟩,
   fun a b h => ⟨a + b, by simp [binop, checked, test, h], by rw [BitVec.toInt_add, fits64_bmod h]⟩⟩
theorem subOvf_exact : Exact .subOvf (· - ·) :=
  ⟨fun a b h => ⟨a - b, by simp [binop, checked, test, h], by rw [BitVec.toInt_sub, fits32_bmod h]⟩,
   fun a b h => ⟨a - b, by simp [binop, checked, test, h], by rw [BitVec.toInt_sub, fits64_bmod h]⟩⟩
theorem mulOvf_exact : Exact .mulOvf (· * ·) :=
  ⟨fun a b h => ⟨a * b, by simp [binop, checked, test, h], by rw [BitVec.toInt_mul, fits32_bmod h]⟩,
   fun a b h => ⟨a * b, by simp [binop, checked, test, h], by rw [BitVec.toInt_mul, fits64_bmod h]⟩⟩

theorem addOvf_overflows : Overflows .addOvf (· + ·) := ⟨fun a b h => by simp [binop, checked, test, h], fun a b h => by simp [binop, checked, test, h]⟩
theorem subOvf_overflows : Overflows .subOvf (· - ·) := ⟨fun a b h => by simp [binop, checked, test, h], fun a b h => by simp [binop, checked, test, h]⟩
theorem mulOvf_overflows : Overflows .mulOvf (· * ·) := ⟨fun a b h => by simp [binop, checked, test, h], fun a b h => by simp [binop, checked, test, h]⟩

/-- The value range is the one of `int` and `long`: both ends fit, one step further does not. -/
theorem range32 : Fits32 2147483647 ∧ ¬ Fits32 2147483648 ∧ Fits32 (-2147483648) ∧ ¬ Fits32 (-2147483649) := by decide
theorem range64 : Fits64 9223372036854775807 ∧ ¬ Fits64 9223372036854775808 ∧ Fits64 (-9223372036854775808) ∧
    ¬ Fits64 (-9223372036854775809) := by decide

/-- `and`, `or` and `xor` work bit by bit. -/
def Bitwise (op : BinOp) (f : Bool → Bool → Bool) : Prop :=
  (∀ a b : BitVec 32, ∃ r, binop op (.i32 a) (.i32 b) = .ok (.i32 r) ∧ ∀ i : Nat, r.getLsbD i = f (a.getLsbD i) (b.getLsbD i)) ∧
  (∀ a b : BitVec 64, ∃ r, binop op (.i64 a) (.i64 b) = .ok (.i64 r) ∧ ∀ i : Nat, r.getLsbD i = f (a.getLsbD i) (b.getLsbD i))
theorem and_bitwise : Bitwise .and (· && ·) := ⟨fun a b => ⟨a &&& b, rfl, fun _ => BitVec.getLsbD_and⟩, fun a b => ⟨a &&& b, rfl, fun _ => BitVec.getLsbD_and⟩⟩
theorem or_bitwise : Bitwise .or (· || ·) := ⟨fun a b => ⟨a ||| b, rfl, fun _ => BitVec.getLsbD_or⟩, fun a b => ⟨a ||| b, rfl, fun _ => BitVec.getLsbD_or⟩⟩
theorem xor_bitwise : Bitwise .xor (· ^^ ·) := ⟨fun a b => ⟨a ^^^ b, rfl, fun _ => BitVec.getLsbD_xor⟩, fun a b => ⟨a ^^^ b, rfl, fun _ => BitVec.getLsbD_xor⟩⟩

/-- `conv.i8` keeps the number, also a negative one. -/
theorem conv_keeps_value (limit next : Nat) (args rest : List SVal) (a : BitVec 32) (room : rest.length < limit) :
    ∃ r : BitVec 64, exec limit args next (.i32 a :: rest) .convI8 = .next next (.i64 r :: rest) ∧ r.toInt = a.toInt :=
  ⟨a.signExtend 64, by simp [exec, goto]; omega, BitVec.toInt_signExtend_of_le (by decide)⟩

/-! ## Comparisons are signed, and the two forms agree -/

def relation : Cond → Int → Int → Prop
  | .eq, x, y => x = y
  | .ne, x, y => x ≠ y
  | .lt, x, y => x < y
  | .le, x, y => x ≤ y
  | .gt, x, y => x > y
  | .ge, x, y => x ≥ y

theorem compare32 (c : Cond) (a b : BitVec 32) : ∃ r, compare c (.i32 a) (.i32 b) = some r ∧ (r = true ↔ relation c a.toInt b.toInt) := by
  cases c <;> exact ⟨_, rfl, by simp [test, relation]⟩
theorem compare64 (c : Cond) (a b : BitVec 64) : ∃ r, compare c (.i64 a) (.i64 b) = some r ∧ (r = true ↔ relation c a.toInt b.toInt) := by
  cases c <;> exact ⟨_, rfl, by simp [test, relation]⟩

/-- `ceq`, `cgt` and `clt` leave the 1 or 0 that belongs to the branch of the same name, or refuse as it does. -/
theorem flags_agree (a b : SVal) :
    (binop .ceq a b).toOption = (compare .eq a b).map flag ∧
    (binop .cgt a b).toOption = (compare .gt a b).map flag ∧
    (binop .clt a b).toOption = (compare .lt a b).map flag := by
  cases a <;> cases b <;> exact ⟨rfl, rfl, rfl⟩
theorem flag_values : flag true = .i32 1 ∧ flag false = .i32 0 := ⟨rfl, rfl⟩

/-- Zero is the only value `brfalse` jumps for; `brtrue` jumps for every other one. -/
theorem isZero_iff : (∀ a : BitVec 32, isZero (.i32 a) = true ↔ a = 0) ∧ (∀ a : BitVec 64, isZero (.i64 a) = true ↔ a = 0) :=
  ⟨fun a => by simp [isZero, test, ← BitVec.toInt_inj], fun a => by simp [isZero, test, ← BitVec.toInt_inj]⟩

/-! ## What the model refuses -/

/-- No operation and no comparison accepts operands of different widths, in either order. -/
theorem mixed_widths (op : BinOp) (c : Cond) (a : BitVec 32) (b : BitVec 64) :
    binop op (.i32 a) (.i64 b) = .error .invalid ∧ binop op (.i64 b) (.i32 a) = .error .invalid ∧
    compare c (.i32 a) (.i64 b) = none ∧ compare c (.i64 b) (.i32 a) = none := by
  cases op <;> cases c <;> exact ⟨rfl, rfl, rfl, rfl⟩

/-- Operands of the same width are never refused; only the checked operations can throw. -/
theorem same_width (op : BinOp) : (∀ a b : BitVec 32, binop op (.i32 a) (.i32 b) ≠ .error .invalid) ∧
    (∀ a b : BitVec 64, binop op (.i64 a) (.i64 b) ≠ .error .invalid) := by
  constructor <;> intro a b <;> cases op <;> simp [binop, checked] <;> split <;> simp

/-- How many values an instruction takes from the stack. -/
def takes : Instr → Nat
  | .nop | .ldarg _ | .ldcI4 _ | .ldcI8 _ | .br _ => 0
  | .dup | .pop | .convI8 | .brfalse _ | .brtrue _ | .ret => 1
  | .binop _ | .bcmp _ _ => 2

/-- An instruction that finds too few values gets stuck. -/
theorem too_few_values (limit next : Nat) (args stack : List SVal) (i : Instr) (h : stack.length < takes i) :
    exec limit args next stack i = .done .stuck := by
  cases i <;> simp only [takes] at h <;> first
  | omega
  | (cases stack with
      | nil => rfl
      | cons _ rest => cases rest <;> first | rfl | (simp only [List.length_cons] at h; omega))

/-- No instruction leaves a stack deeper than `maxStack`. -/
theorem stack_limit (limit next : Nat) (args stack : List SVal) (i : Instr) {pc : Nat} {after : List SVal}
    (h : exec limit args next stack i = .next pc after) : after.length ≤ limit := by
  have key : ∀ {p s}, goto limit p s = .next pc after → after.length ≤ limit := by
    intro p s h; unfold goto at h; split at h
    · injection h with _ e; subst e; assumption
    · exact absurd h (by simp)
  cases i <;> simp only [exec] at h <;> repeat (first | exact key h | (exact absurd h (by simp)) | split at h)

theorem missing_argument (limit next : Nat) (args stack : List SVal) (i : Nat) (h : args.length ≤ i) :
    exec limit args next stack (.ldarg i) = .done .stuck := by
  simp [exec, List.getElem?_eq_none h]

/-- `ret` returns only the single value on the stack. -/
theorem ret_needs_one (limit next : Nat) (args stack : List SVal) (h : stack.length ≠ 1) :
    exec limit args next stack .ret = .done .stuck := by
  match stack, h with
  | [], _ => rfl
  | _ :: _ :: _, _ => rfl

/-- An offset at which no instruction starts, the end of the method included, gets stuck. -/
theorem no_instruction (m : Method) (args stack : List SVal) (n pc : Nat) (h : ∀ e ∈ m.code, e.1 ≠ pc) :
    run m args (n + 1) pc stack = .stuck := by
  have key : ∀ code : List (Nat × Instr × Nat), (∀ e ∈ code, e.1 ≠ pc) → fetch code pc = none := by
    intro code; induction code with
    | nil => intro _; rfl
    | cons e rest ih =>
      intro h; obtain ⟨o, i, k⟩ := e
      simp only [fetch, ite_eq_right (h (o, i, k) (List.mem_cons_self ..))]
      exact ih fun e he => h e (List.mem_cons_of_mem _ he)
  simp [run, step, key m.code h, Step.andThen]

/-! ## Decoder: every opcode that is not listed, and every operand that is cut off -/

/-- The first bytes of the profile and the size of the operand behind them. -/
def operandSize : List (Nat × Nat) :=
  [0x00, 0x02, 0x03, 0x04, 0x05, 0x15, 0x16, 0x17, 0x18, 0x19, 0x1A, 0x1B, 0x1C, 0x1D, 0x1E, 0x25, 0x26, 0x2A, 0x58, 0x59, 0x5A, 0x5F,
    0x60, 0x61, 0x6A, 0xD6, 0xD8, 0xDA].map (·, 0) ++
  [0x0E, 0x1F, 0x2B, 0x2C, 0x2D, 0x2E, 0x2F, 0x30, 0x31, 0x32, 0x33].map (·, 1) ++
  [0x20, 0x38, 0x39, 0x3A, 0x3B, 0x3C, 0x3D, 0x3E, 0x3F, 0x40].map (·, 4) ++ [(0x21, 8)]

/-- Of the 256 one-byte opcodes exactly the listed ones decode, and only with their whole operand. -/
theorem one_byte_opcodes : ∀ b < 256, b ≠ 0xFE → ∀ size < 10,
    (decodeOne 0 (b :: List.replicate size 0)).isSome = operandSize.any (fun (code, n) => code == b && decide (n ≤ size)) := by
  decide +kernel

/-- Of the 256 opcodes behind 0xFE exactly `ceq`, `cgt` and `clt` decode; `cgt.un` (0x03) and `clt.un` (0x05) do not. -/
theorem two_byte_opcodes : (∀ b < 256, (decodeOne 0 (0xFE :: b :: List.replicate 8 0)).isSome = [0x01, 0x02, 0x04].contains b) ∧
    decodeOne 0 [0xFE] = none := by decide +kernel

/-- A jump before the start of the method is refused at every offset; the start itself is allowed. -/
theorem jump_before_start (next : Nat) (delta : Int) (h : next + delta < 0) : jump next delta = none := by
  simp only [jump]; rw [ite_eq_right (by omega)]
theorem jump_lands (next : Nat) (delta : Int) (h : 0 ≤ next + delta) : ∃ t : Nat, jump next delta = some t ∧ (t : Int) = next + delta :=
  ⟨(next + delta).toNat, by simp only [jump]; rw [ite_eq_left h], by omega⟩

/-- Signed operands: both ends of the range and the change of sign. -/
theorem signed_operands : (int8 0, int8 127, int8 128, int8 255) = (0, 127, -128, -1) ∧
    (int32LE [0, 0, 0, 0], int32LE [0xFF, 0xFF, 0xFF, 0x7F], int32LE [0, 0, 0, 0x80], int32LE [0xFF, 0xFF, 0xFF, 0xFF], int32LE [1, 2, 0, 0]) =
      (0, 2147483647, -2147483648, -1, 513) := by decide

/-- A tiny header names the exact size of the code: of all 256 first bytes only one fits a body. -/
theorem tiny_header : ∀ h < 256, (decode [h, 0x02, 0x2A]).isSome = (h == 0x0A) := by decide +kernel

/-- `ret` behind a fat header with one byte changed. -/
def fatWith (i b : Nat) : List Nat := [0x13, 0x30, 0x01, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x2A].set i b
/-- The low four flag bits have to be 3 (fat, no further sections); the size of the header is three words. -/
theorem fat_header_flags : ∀ b < 256, (decode (fatWith 0 b)).isSome = (b % 16 == 3) ∧ (decode (fatWith 1 b)).isSome = (b / 16 == 3) := by
  decide +kernel
/-- Every other code size and every local signature is refused. -/
theorem fat_header_size_and_locals : ∀ b < 256, (∀ i ∈ [4, 5, 6, 7], (decode (fatWith i b)).isSome = (b == if i = 4 then 1 else 0)) ∧
    (∀ i ∈ [8, 9, 10, 11], (decode (fatWith i b)).isSome = (b == 0)) := by decide +kernel
/-- The stack limit is read with both bytes; a header that is cut off and a number that is no byte are refused. -/
theorem fat_header_limit : (decode (fatWith 3 2)).map (·.maxStack) = some 513 ∧
    (∀ n < 12, decode ((fatWith 0 0x13).take n) = none) ∧ decode [0x0E, 0x1F, 0x100, 0x2A] = none ∧ decode [] = none := by decide +kernel

/-! ## The end of a run is unique -/

theorem more_fuel {m : Method} {args : List SVal} {r : Res} (h : r ≠ .outOfFuel) :
    ∀ (n k pc : Nat) (stack : List SVal), run m args n pc stack = r → run m args (n + k) pc stack = r := by
  intro n; induction n with
  | zero => intro k pc stack e; exact absurd e.symm h
  | succ n ih =>
    intro k pc stack e
    rw [Nat.add_right_comm]
    simp only [run] at e ⊢
    cases hs : step m args pc stack with
    | next pc' stack' => rw [hs] at e; exact ih k pc' stack' e
    | done d => rw [hs] at e; exact e

theorem unique_end {m : Method} {args : List SVal} {r s : Res} {n k : Nat} (hr : r ≠ .outOfFuel) (hs : s ≠ .outOfFuel)
    (e1 : run m args n 0 [] = r) (e2 : run m args k 0 [] = s) : r = s := by
  rw [← more_fuel hr n k 0 [] e1, Nat.add_comm, more_fuel hs k n 0 [] e2]

/-! ## Rules that must not be provable

`checkAt_refutes` is the counterpart of `checkAt_sound`: if the check fails for one input on which the
run ends, no proof of the rule exists. Each example below is a rule about real bytes that a wrong model
could let through. -/

theorem ofSVal_complete (r : Val) (h : supportedType r.ty = true) : ofSVal r.ty r.toSVal = some r := by
  cases r with
  | bool b => cases b <;> rfl
  | int32 _ => rfl
  | int64 _ => rfl
  | uint32 _ => rfl
  | uint64 _ => rfl
  | big _ | single _ | double _ => contradiction

theorem checkAt_refutes {c : Contract} {body : List Nat} {m : Method} {fuel : Nat} {args : List Val} (decoded : decode body = some m)
    (typed : args.map Val.ty = c.params) (ends : run m (args.map Val.toSVal) fuel 0 [] ≠ .outOfFuel)
    (fails : checkAt c m fuel args = false) : ¬ Obligation c body := by
  rintro ⟨m', d, valid, holds⟩
  obtain rfl : m = m' := Option.some.inj (decoded.symm.trans d)
  by_cases pre : Selvage.Holds args none c.requires
  · obtain ⟨result, ⟨k, e⟩, ty, post⟩ := holds args typed pre
    have same := unique_end ends (by simp) rfl e
    have back := ofSVal_complete result (by rw [ty]; have := valid.2; simp only [List.all_cons, Bool.and_eq_true] at this; exact this.1)
    rw [ty] at back
    simp [checkAt, pre, same, back, post] at fails
  · simp [checkAt, pre] at fails

/-- A contract without precondition. -/
def rule (params : List Ty) (returns : Ty) (post : Expr) : Contract := ⟨params, returns, .const (.bool true), post⟩
def anything : Expr := .const (.bool true)

/-- Shows for one input that the rule has no proof. -/
macro "refute " args:term : tactic =>
  `(tactic| exact checkAt_refutes (fuel := 20) (args := $args) (Option.some_get (by decide +kernel)).symm (by decide +kernel) (by decide +kernel) (by decide +kernel))

/-- The bytes are right, and the true rule about them holds (`Examples.subHolds`): `a - b`. The same rule for `b - a` does not. -/
example : ¬ Obligation ⟨[.int64, .int64], .int64, Examples.subContract.requires,
    .binary .eq false (.result .int64) (.binary .sub false (.param 1 .int64) (.param 0 .int64))⟩
    Examples.subBody := by refute [.int64 7, .int64 3]
/-- Without its precondition the rule fails: `long.MinValue - 1` throws, and a method that throws satisfies nothing. -/
example : ¬ Obligation (rule [.int64, .int64] .int64 anything) Examples.subBody := by
  refute [.int64 (BitVec.ofInt 64 (-2 ^ 63)), .int64 1]
/-- `sub` instead of `sub.ovf` wraps: `result ≤ a` for `b ≥ 0` is false for the wrapped value. -/
example : ¬ Obligation ⟨[.int32, .int32], .int32, .binary .ge false (.param 1 .int32) (.const (.int32 0)),
    .binary .le false (.result .int32) (.param 0 .int32)⟩ [0x12, 0x02, 0x03, 0x59, 0x2A] := by
  refute [.int32 (BitVec.ofInt 32 (-2 ^ 31)), .int32 1]
/-- `bge` instead of `bgt` differs only when both are equal. -/
example : ¬ Obligation (rule [.int32, .int32] .bool (.binary .eq false (.result .bool) (.binary .gt false (.param 0 .int32) (.param 1 .int32))))
    [0x22, 0x02, 0x03, 0x2F, 0x02, 0x16, 0x2A, 0x17, 0x2A] := by refute [.int32 5, .int32 5]
/-- An `int` where the rule promises a `long`, and a `bool` that is neither 0 nor 1. -/
example : ¬ Obligation (rule [.int32] .int64 anything) [0x0A, 0x02, 0x2A] := by refute [.int32 0]
example : ¬ Obligation (rule [] .bool anything) [0x0A, 0x18, 0x2A] := by refute []
/-- Mixed widths, an empty stack at `ret`, two values at `ret`, no `ret` at all, a missing parameter. -/
example : ¬ Obligation (rule [.int32, .int64] .int64 anything) [0x12, 0x02, 0x03, 0x58, 0x2A] := by refute [.int32 1, .int64 1]
example : ¬ Obligation (rule [] .int32 anything) [0x06, 0x2A] := by refute []
example : ¬ Obligation (rule [.int32] .int32 anything) [0x0E, 0x02, 0x02, 0x2A] := by refute [.int32 1]
example : ¬ Obligation (rule [.int32] .int32 anything) [0x06, 0x02] := by refute [.int32 1]
example : ¬ Obligation (rule [.int32] .int32 anything) [0x0A, 0x03, 0x2A] := by refute [.int32 1]
/-- A fat header with room for one value, and code that needs two. -/
example : ¬ Obligation (rule [.int32] .int32 anything) [0x13, 0x30, 0x01, 0x00, 0x04, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x02, 0x02, 0x58, 0x2A] := by
  refute [.int32 1]
/-- Only one path is wrong: the rule fails although the other path returns. -/
example : ¬ Obligation (rule [.bool] .int32 anything) [0x1A, 0x02, 0x2D, 0x02, 0x16, 0x2A, 0x2A] := by refute [.bool true]

/-- A body outside the profile satisfies no rule, not even one with a contradictory precondition. -/
theorem undecodable {c : Contract} {body : List Nat} (h : decode body = none) : ¬ Obligation c body := by
  rintro ⟨m, d, _⟩; rw [h] at d; cases d
example : ¬ Obligation ⟨[], .int32, .const (.bool false), anything⟩ [0x0A, 0x06, 0x2A] := undecodable (by decide +kernel)

/-- `br.s` to itself never ends, whatever the fuel, so it satisfies no rule either. -/
def loop : Method := { maxStack := 8, code := [(0, .br 0, 2)] }
theorem loop_runs_on (args : List SVal) : ∀ fuel, run loop args fuel 0 [] = .outOfFuel := by
  intro fuel; induction fuel with
  | zero => rfl
  | succ n ih => exact ih
example : ¬ Obligation (rule [] .int32 anything) [0x0A, 0x2B, 0xFE] := by
  rintro ⟨m, d, _, holds⟩
  obtain rfl : loop = m := Option.some.inj ((by decide +kernel : decode [0x0A, 0x2B, 0xFE] = some loop).symm.trans d)
  obtain ⟨result, ⟨k, e⟩, _⟩ := holds [] rfl rfl
  rw [loop_runs_on] at e; cases e

/-! ## Valid methods

`Valid` stands in the obligation because the runtime refuses a method with an invalid path as a whole. -/

/-- One step from a shape that `follow` accepts: it goes on at one of the followers with the shape stated there,
    throws on overflow, or returns a value of the result type. It does not get stuck. -/
theorem step_of_follow {limit next : Nat} {args : List SVal} {returns : Width} {stack : List SVal} {i : Instr} {after : List (Nat × List Width)}
    (h : follow (args.map SVal.width) returns next (stack.map SVal.width) i = some after) (room : ∀ e ∈ after, e.2.length ≤ limit) :
    (∃ pc s, exec limit args next stack i = .next pc s ∧ (pc, s.map SVal.width) ∈ after) ∨ exec limit args next stack i = .done .threw ∨
      ∃ v, exec limit args next stack i = .done (.returned v) ∧ v.width = returns := by
  have move : ∀ {pc : Nat} {s : List SVal}, (pc, s.map SVal.width) ∈ after → goto limit pc s = .next pc s := by
    intro pc s m; have := room _ m; simp only [List.length_map] at this; simp [goto, this]
  cases i with
  | nop => simp only [follow, Option.some.injEq] at h; subst h; exact .inl ⟨_, _, move (List.mem_singleton_self _), List.mem_singleton_self _⟩
  | ldcI4 v => simp only [follow, Option.some.injEq] at h; subst h; exact .inl ⟨next, .i32 v :: stack, move (List.mem_singleton_self _), List.mem_singleton_self _⟩
  | ldcI8 v => simp only [follow, Option.some.injEq] at h; subst h; exact .inl ⟨next, .i64 v :: stack, move (List.mem_singleton_self _), List.mem_singleton_self _⟩
  | br t => simp only [follow, Option.some.injEq] at h; subst h; exact .inl ⟨_, _, move (List.mem_singleton_self _), List.mem_singleton_self _⟩
  | ldarg k =>
    simp only [follow, List.getElem?_map] at h
    cases e : args[k]? with
    | none => simp [e] at h
    | some v =>
      simp only [e, Option.map_some, Option.some.injEq] at h; subst h
      exact .inl ⟨next, v :: stack, by simp only [exec, e]; exact move (List.mem_singleton_self _), List.mem_singleton_self _⟩
  | dup =>
    cases stack with
    | nil => simp [follow] at h
    | cons v rest =>
      simp only [follow, List.map_cons, Option.some.injEq] at h; subst h
      exact .inl ⟨next, v :: v :: rest, move (List.mem_singleton_self _), List.mem_singleton_self _⟩
  | pop =>
    cases stack with
    | nil => simp [follow] at h
    | cons v rest =>
      simp only [follow, List.map_cons, Option.some.injEq] at h; subst h
      exact .inl ⟨next, rest, move (List.mem_singleton_self _), List.mem_singleton_self _⟩
  | convI8 =>
    cases stack with
    | nil => simp [follow] at h
    | cons v rest =>
      simp only [follow, List.map_cons, Option.some.injEq] at h; subst h
      cases v with
      | i32 a => exact .inl ⟨next, .i64 (a.signExtend 64) :: rest, move (List.mem_singleton_self _), List.mem_singleton_self _⟩
      | i64 a => exact .inl ⟨next, .i64 a :: rest, move (List.mem_singleton_self _), List.mem_singleton_self _⟩
  | brfalse t =>
    cases stack with
    | nil => simp [follow] at h
    | cons v rest =>
      simp only [follow, List.map_cons, Option.some.injEq] at h; subst h
      cases z : isZero v
      · exact .inl ⟨next, rest, by simp only [exec, z]; exact move (by simp), by simp⟩
      · exact .inl ⟨t, rest, by simp only [exec, z]; exact move (by simp), by simp⟩
  | brtrue t =>
    cases stack with
    | nil => simp [follow] at h
    | cons v rest =>
      simp only [follow, List.map_cons, Option.some.injEq] at h; subst h
      cases z : isZero v
      · exact .inl ⟨t, rest, by simp only [exec, z]; exact move (by simp), by simp⟩
      · exact .inl ⟨next, rest, by simp only [exec, z]; exact move (by simp), by simp⟩
  | bcmp c t =>
    match stack, h with
    | [], h => simp [follow] at h
    | [_], h => simp [follow] at h
    | b :: a :: rest, h =>
      simp only [follow, List.map_cons] at h
      split at h
      · rename_i same
        simp only [Option.some.injEq] at h; subst h
        have ⟨r, e⟩ : ∃ r, compare c a b = some r := by
          cases a <;> cases b <;> first | (cases c <;> exact ⟨_, rfl⟩) | (simp [SVal.width] at same)
        cases r
        · exact .inl ⟨next, rest, by simp only [exec, e]; exact move (by simp), by simp⟩
        · exact .inl ⟨t, rest, by simp only [exec, e]; exact move (by simp), by simp⟩
      · cases h
  | binop op =>
    match stack, h with
    | [], h => simp [follow] at h
    | [_], h => simp [follow] at h
    | b :: a :: rest, h =>
      simp only [follow, List.map_cons] at h
      split at h
      · rename_i same
        simp only [Option.some.injEq] at h; subst h
        have : (∃ v, binop op a b = .ok v ∧ v.width = op.width a.width) ∨ binop op a b = .error .overflow := by
          cases a <;> cases b <;> first
          | (simp [SVal.width] at same; done)
          | (cases op <;> first
              | exact .inl ⟨_, rfl, rfl⟩
              | (simp only [binop, checked]; split
                 · exact .inl ⟨_, rfl, rfl⟩
                 · exact .inr rfl))
        rcases this with ⟨v, e, w⟩ | e
        · have m : (next, (v :: rest).map SVal.width) ∈ [(next, op.width a.width :: rest.map SVal.width)] := by simp [w]
          exact .inl ⟨next, v :: rest, by simp only [exec, e]; exact move m, m⟩
        · exact .inr (.inl (by simp only [exec, e]))
      · cases h
  | ret =>
    simp only [follow] at h
    split at h
    · rename_i one
      match stack, one with
      | [v], one => exact .inr (.inr ⟨v, rfl, by simpa using one⟩)
    · cases h

theorem shapeAt_mem {table : Shapes} {pc : Nat} {s : List Width} (h : shapeAt table pc = some s) : (pc, s) ∈ table := by
  induction table with
  | nil => cases h
  | cons e rest ih =>
    obtain ⟨o, t⟩ := e
    simp only [shapeAt] at h
    split at h
    · rename_i same; subst same; cases h; exact List.mem_cons_self ..
    · exact List.mem_cons_of_mem _ (ih h)

/-- With a consistent table, whoever computed it, a run never gets stuck and returns only the result type. -/
theorem consistent_never_stuck {m : Method} {args : List SVal} {returns : Width} {table : Shapes}
    (h : consistent m (args.map SVal.width) returns table = true) :
    ∀ fuel, run m args fuel 0 [] ≠ .stuck ∧ ∀ v, run m args fuel 0 [] = .returned v → v.width = returns := by
  simp only [consistent, Bool.and_eq_true, beq_iff_eq, List.all_eq_true] at h
  obtain ⟨start, entries⟩ := h
  have key : ∀ fuel pc (stack : List SVal), shapeAt table pc = some (stack.map SVal.width) →
      run m args fuel pc stack ≠ .stuck ∧ ∀ v, run m args fuel pc stack = .returned v → v.width = returns := by
    intro fuel
    induction fuel with
    | zero => intro pc stack _; exact ⟨by simp [run], by simp [run]⟩
    | succ n ih =>
      intro pc stack here
      have entry := entries _ (shapeAt_mem here)
      simp only [followAt] at entry
      cases f : fetch m.code pc with
      | none => simp [f] at entry
      | some found =>
        obtain ⟨i, next⟩ := found
        simp only [f] at entry
        cases g : follow (args.map SVal.width) returns next (stack.map SVal.width) i with
        | none => simp [g] at entry
        | some after =>
          simp only [g, List.all_eq_true, Bool.and_eq_true, decide_eq_true_eq, beq_iff_eq] at entry
          rcases step_of_follow g (fun e m => (entry e m).1) with ⟨pc', s, e, mem⟩ | e | ⟨v, e, w⟩
          · simp only [run, step, f, e, Step.andThen]; exact ih pc' s (entry _ mem).2
          · simp [run, step, f, e, Step.andThen]
          · simp only [run, step, f, e, Step.andThen]; exact ⟨by simp, fun u eq => by cases eq; exact w⟩
  exact fun fuel => key fuel 0 [] start

/-- A valid method never gets stuck, for any arguments of its parameter types; the precondition plays no part. -/
theorem valid_never_stuck {params : List Ty} {returns : Ty} {m : Method} (h : Valid params returns m) (args : List Val)
    (typed : args.map Val.ty = params) (fuel : Nat) : run m (args.map Val.toSVal) fuel 0 [] ≠ .stuck := by
  have widths : (args.map Val.toSVal).map SVal.width = params.map Ty.width := by
    subst typed; simp only [List.map_map]; congr 1; funext v; cases v <;> rfl
  simp only [Valid] at h
  have h := h.1
  rw [← widths] at h
  exact (consistent_never_stuck h fuel).1

theorem invalid_path {c : Contract} {body : List Nat} {m : Method} (decoded : decode body = some m) (h : ¬ Valid c.params c.returns m) :
    ¬ Obligation c body := by
  rintro ⟨m', d, v, _⟩
  obtain rfl : m = m' := Option.some.inj (decoded.symm.trans d)
  exact h v

/-- `ldarg.0; brtrue.s +2; ldc.i4.5; ret; ret`: for an argument other than 0 the last `ret` finds an empty stack. -/
def invalidPath : List Nat := [0x1A, 0x02, 0x2D, 0x02, 0x1B, 0x2A, 0x2A]
/-- The precondition excludes the invalid path, the run for 0 returns 5, and still the rule has no proof. -/
theorem invalid_path_is_refused : ¬ Obligation ⟨[.int32], .int32, .binary .eq false (.param 0 .int32) (.const (.int32 0)),
    .binary .eq false (.result .int32) (.const (.int32 5))⟩ invalidPath :=
  invalid_path (Option.some_get (by decide +kernel)).symm (by decide +kernel)

/-- Whether the bytes are valid code for the types. -/
def accepts (params : List Ty) (returns : Ty) (body : List Nat) : Bool :=
  match decode body with
  | some m => decide (Valid params returns m)
  | none => false

/-- Two paths that meet with stacks of different depth, or of different widths, although each alone would run. -/
example : accepts [.int32] .int32 [0x22, 0x02, 0x2D, 0x02, 0x17, 0x17, 0x18, 0x2A, 0x00] = false := by decide +kernel
example : accepts [.int32] .int64 [0x2A, 0x02, 0x2D, 0x04, 0x17, 0x6A, 0x2B, 0x01, 0x17, 0x6A, 0x2A] = false := by decide +kernel
/-- The same with equal shapes is valid. -/
example : accepts [.int32] .int64 [0x2A, 0x02, 0x2D, 0x03, 0x17, 0x2B, 0x02, 0x00, 0x17, 0x6A, 0x2A] = true := by decide +kernel
/-- An invalid instruction that no path reaches is not looked at; the same one behind a branch is. -/
example : accepts [.int32] .int32 [0x12, 0x02, 0x2A, 0x26, 0x2A] = true := by decide +kernel
example : accepts [.int32] .int32 [0x1A, 0x02, 0x2D, 0x02, 0x17, 0x2A, 0x26] = false := by decide +kernel
/-- The types of the contract count: result, parameter and number of parameters. -/
example : (accepts [.int32] .int32 [0x0A, 0x02, 0x2A], accepts [.bool] .int32 [0x0A, 0x02, 0x2A], accepts [.int32] .int64 [0x0A, 0x02, 0x2A],
    accepts [.int64] .int32 [0x0A, 0x02, 0x2A], accepts [] .int32 [0x0A, 0x02, 0x2A]) = (true, true, false, false, false) := by decide +kernel
/-- A loop is valid code; that it never returns is what `Holds` refuses. -/
example : accepts [] .int32 [0x0A, 0x2B, 0xFE] = true := by decide +kernel

end Selvage.Cil.Laws
