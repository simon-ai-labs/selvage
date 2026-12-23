import Lean
import Selvage.Program.Rule

/-!
# Terms and verification conditions (ADR-05)

The symbolic execution of `Symbolic.lean` works on terms over the unknown start: the integers in the arguments
and in the fields of the objects that exist before the call, and the addresses of those objects. It yields a `VC`, a tree of
linear statements that `omega` decides. Nothing in this file is trusted: `Sound.lean` proves that a `VC` that
holds gives the obligation.
-/

namespace Selvage.Program
open Selvage

/-- A reference that exists before the call. -/
inductive Loc where
  | arg (index : Nat)
  | field (of : Loc) (field : Nat)
  | static (field : Nat)
  | target (static : Nat)
  /-- The entry of an array at the current position of a loop. -/
  | item (of : Loc)
  deriving DecidableEq, Repr, Lean.ToExpr

/-- Integers and propositions in one type; `Env.int` and `Env.prop` read them. -/
inductive Term where
  | lit (n : Int)
  | arg (index : Nat)
  | field (of : Loc) (field : Nat)
  | addr (of : Loc)
  /-- The length of an array or a list. -/
  | len (of : Loc)
  /-- How many entries of `of` are the same as the entry of `at` at the current position. -/
  | count (of at_ : Loc)
  /-- For a method that counts: how many entries of argument 0 before the current position are the same as argument 1. -/
  | tally
  /-- The current position of a loop, and the number in an array there. -/
  | index
  | item (of : Loc)
  /-- 1 if the comparison of the arrays yields `true` on the start, otherwise 0. -/
  | same
  | add (a b : Term)
  | sub (a b : Term)
  | mul (a b : Term)
  | wrap32 (a : Term)
  | wrap64 (a : Term)
  | uns32 (a : Term)
  | uns64 (a : Term)
  | flag (p : Term)
  | ite (p a b : Term)
  | tt
  | ff
  | eq (a b : Term)
  | lt (a b : Term)
  | le (a b : Term)
  | iff (p q : Term)
  | not (p : Term)
  | and (p q : Term)
  | or (p q : Term)
  deriving DecidableEq, Repr, Lean.ToExpr

inductive VC where
  | done (goal : Term)
  | fail
  | need (p : Term) (rest : VC)
  | assume (p : Term) (rest : VC)
  | fork (p : Term) (whenTrue whenFalse : VC)
  /-- `body` for every position, and `rest`. -/
  | all (body rest : VC)
  deriving Repr, Lean.ToExpr

/-- What a run is about besides its start: a comparison of the parameters `left` and `right`, and the methods proven to count. -/
structure Asked where
  items : Items
  left : Nat
  right : Nat
  counters : List Nat
  deriving Repr

/-- The unknown start of a run. -/
structure Env where
  image : Image
  params : List Kind
  args : List Value
  world : World
  /-- Only for loops: the current position, what the slots hold whose value does not matter, and `Term.same`. -/
  index : Nat := 0
  junk : Nat → Value := fun _ => .code 0
  same : Bool := false
  /-- Only for a rule that compares entries: when two are the same, and what is asked. -/
  equal : Value → Value → Bool := fun _ _ => false
  rule : Option Asked := none

def Value.int : Value → Int
  | .num (.i32 b) => b.toInt
  | .num (.i64 b) => b.toInt
  | _ => 0

def Value.address : Value → Option Nat
  | .ref r => r
  | _ => none

def Env.slot (E : Env) (r : Option Nat) (f : Nat) : Value :=
  match r with
  | some a => match E.world.heap[a]? with
    | some (.inst _ _ fields) => fields f
    | _ => .code 0
  | none => .code 0

/-- The entries of an array or a list. -/
def Env.items (E : Env) (r : Option Nat) : List Value :=
  match r with
  | some a => match E.world.heap[a]? with
    | some (.items _ _ items) => items
    | _ => []
  | none => []

def Env.loc (E : Env) : Loc → Option Nat
  | .arg i => (E.args[i]?.map Value.address).join
  | .field l f => (E.slot (E.loc l) f).address
  | .static t => (E.world.statics t).address
  | .target t => match (E.world.statics t).address with
    | some a => match E.world.heap[a]? with
      | some (.delegate t _) => t
      | _ => none
    | none => none
  | .item l => ((E.items (E.loc l))[E.index]?.map Value.address).join

/-- An address as an integer; null is -1. -/
def number : Option Nat → Int
  | none => -1
  | some a => a

open Classical in
mutual
noncomputable def Env.int (E : Env) : Term → Int
  | .lit n => n
  | .arg i => (E.args[i]?.map Value.int).getD 0
  | .field l f => (E.slot (E.loc l) f).int
  | .addr l => number (E.loc l)
  | .len l => (E.items (E.loc l)).length
  | .count l l' => (E.items (E.loc l)).countP (E.equal · (((E.items (E.loc l'))[E.index]?).getD (.code 0)))
  | .tally => ((E.items (E.loc (.arg 0))).take E.index).countP (E.equal · (E.args[1]?.getD (.code 0)))
  | .index => E.index
  | .same => if E.same then 1 else 0
  | .item l => ((E.items (E.loc l))[E.index]?.map Value.int).getD 0
  | .add a b => E.int a + E.int b
  | .sub a b => E.int a - E.int b
  | .mul a b => E.int a * E.int b
  | .wrap32 a => (E.int a + 2147483648) % 4294967296 - 2147483648
  | .wrap64 a => (E.int a + 9223372036854775808) % 18446744073709551616 - 9223372036854775808
  | .uns32 a => E.int a % 4294967296
  | .uns64 a => E.int a % 18446744073709551616
  | .flag p => if E.prop p then 1 else 0
  | .ite p a b => if E.prop p then E.int a else E.int b
  | _ => 0
noncomputable def Env.prop (E : Env) : Term → Prop
  | .tt => True
  | .ff => False
  | .eq a b => E.int a = E.int b
  | .lt a b => E.int a < E.int b
  | .le a b => E.int a ≤ E.int b
  | .iff p q => E.prop p ↔ E.prop q
  | .not p => ¬ E.prop p
  | .and p q => E.prop p ∧ E.prop q
  | .or p q => E.prop p ∨ E.prop q
  | _ => False
end

/-- The same start at another position of a loop. -/
def Env.at (E : Env) (i : Nat) (junk : Nat → Value) : Env := { E with index := i, junk := junk }

noncomputable def VC.holds : VC → Env → Prop
  | .done p, E => E.prop p
  | .fail, _ => False
  | .need p rest, E => E.prop p ∧ (E.prop p → rest.holds E)
  | .assume p rest, E => E.prop p → rest.holds E
  | .fork p a b, E => (E.prop p → a.holds E) ∧ (¬ E.prop p → b.holds E)
  | .all body rest, E => (∀ i junk, body.holds (E.at i junk)) ∧ rest.holds E

/-! ## Constructors that fold constants -/

def Term.mkNot : Term → Term
  | .tt => .ff
  | .ff => .tt
  | .not p => p
  | p => .not p

def Term.mkAnd : Term → Term → Term
  | .tt, q => q
  | p, .tt => p
  | .ff, _ => .ff
  | _, .ff => .ff
  | p, q => .and p q

def Term.mkOr : Term → Term → Term
  | .ff, q => q
  | p, .ff => p
  | .tt, _ => .tt
  | _, .tt => .tt
  | p, q => .or p q

def Term.mkFlag : Term → Term
  | .tt => .lit 1
  | .ff => .lit 0
  | p => .flag p

def Term.mkEq (a b : Term) : Term :=
  match a, b with
  | .lit m, .lit n => if m = n then .tt else .ff
  | .flag p, .lit n => if n = 1 then p else if n = 0 then p.mkNot else .ff
  | .lit n, .flag p => if n = 1 then p else if n = 0 then p.mkNot else .ff
  | .flag p, .flag q => .iff p q
  | a, b => if a = b then .tt else .eq a b

def Term.mkLt : Term → Term → Term
  | .lit m, .lit n => if m < n then .tt else .ff
  | a, b => .lt a b

def Term.mkLe : Term → Term → Term
  | .lit m, .lit n => if m ≤ n then .tt else .ff
  | a, b => .le a b

def Term.mkAdd : Term → Term → Term
  | .lit m, .lit n => .lit (m + n)
  | a, b => .add a b

def Term.mkSub : Term → Term → Term
  | .lit m, .lit n => .lit (m - n)
  | a, b => .sub a b

def Term.mkMul : Term → Term → Term
  | .lit m, .lit n => .lit (m * n)
  | a, b => .mul a b

def Term.mkWrap32 : Term → Term
  | .lit n => .lit ((n + 2147483648) % 4294967296 - 2147483648)
  | a => .wrap32 a

def Term.mkWrap64 : Term → Term
  | .lit n => .lit ((n + 9223372036854775808) % 18446744073709551616 - 9223372036854775808)
  | a => .wrap64 a

def Term.mkUns32 : Term → Term
  | .lit n => .lit (n % 4294967296)
  | a => .uns32 a

def Term.mkUns64 : Term → Term
  | .lit n => .lit (n % 18446744073709551616)
  | a => .uns64 a

def Term.fits32 (t : Term) : Term := (Term.mkLe (.lit (-2147483648)) t).mkAnd (Term.mkLt t (.lit 2147483648))
def Term.fits64 (t : Term) : Term := (Term.mkLe (.lit (-9223372036854775808)) t).mkAnd (Term.mkLt t (.lit 9223372036854775808))

/-- The proposition behind an integer that is 0 or 1. -/
def Term.asFlag : Term → Option Term
  | .flag p => some p
  | .lit n => if n = 1 then some .tt else if n = 0 then some .ff else none
  | _ => none

section
variable (E : Env)

theorem number_inj {a b : Option Nat} : number a = number b ↔ a = b := by
  cases a <;> cases b <;> simp [number] <;> omega
theorem number_none {a : Option Nat} : number a = -1 ↔ a = none := by
  cases a <;> simp [number] <;> omega

@[simp] theorem prop_mkNot (p : Term) : E.prop p.mkNot ↔ ¬ E.prop p := by
  unfold Term.mkNot; split <;> simp [Env.prop]
@[simp] theorem prop_mkAnd (p q : Term) : E.prop (p.mkAnd q) ↔ E.prop p ∧ E.prop q := by
  unfold Term.mkAnd; split <;> simp [Env.prop]
@[simp] theorem prop_mkOr (p q : Term) : E.prop (p.mkOr q) ↔ E.prop p ∨ E.prop q := by
  unfold Term.mkOr; split <;> simp [Env.prop]
open Classical in
@[simp] theorem int_mkFlag (p : Term) : E.int p.mkFlag = if E.prop p then 1 else 0 := by
  unfold Term.mkFlag; split <;> simp [Env.int, Env.prop]
@[simp] theorem prop_mkEq (a b : Term) : E.prop (a.mkEq b) ↔ E.int a = E.int b := by
  unfold Term.mkEq
  split
  · split <;> simp_all [Env.int, Env.prop]
  · rename_i p n
    simp only [Env.int]
    split
    · subst n; by_cases h : E.prop p <;> simp [h]
    · split
      · subst n; by_cases h : E.prop p <;> simp [h]
      · by_cases h : E.prop p <;> simp [h, Env.prop] <;> omega
  · rename_i n p
    simp only [Env.int]
    split
    · subst n; by_cases h : E.prop p <;> simp [h]
    · split
      · subst n; by_cases h : E.prop p <;> simp [h]
      · by_cases h : E.prop p <;> simp [h, Env.prop] <;> omega
  · rename_i p q
    by_cases h : E.prop p <;> by_cases h' : E.prop q <;> simp [h, h', Env.prop, Env.int]
  · split
    · rename_i h; subst h; simp [Env.prop]
    · simp [Env.prop]
@[simp] theorem prop_mkLt (a b : Term) : E.prop (a.mkLt b) ↔ E.int a < E.int b := by
  unfold Term.mkLt; split
  · split <;> simp_all [Env.int, Env.prop]
  · simp [Env.prop]
@[simp] theorem prop_mkLe (a b : Term) : E.prop (a.mkLe b) ↔ E.int a ≤ E.int b := by
  unfold Term.mkLe; split
  · split <;> simp_all [Env.int, Env.prop]
  · simp [Env.prop]
@[simp] theorem int_mkAdd (a b : Term) : E.int (a.mkAdd b) = E.int a + E.int b := by
  unfold Term.mkAdd; split <;> simp [Env.int]
@[simp] theorem int_mkSub (a b : Term) : E.int (a.mkSub b) = E.int a - E.int b := by
  unfold Term.mkSub; split <;> simp [Env.int]
@[simp] theorem int_mkMul (a b : Term) : E.int (a.mkMul b) = E.int a * E.int b := by
  unfold Term.mkMul; split <;> simp [Env.int]
theorem int_mkWrap32 (a : Term) : E.int a.mkWrap32 = (E.int a + 2147483648) % 4294967296 - 2147483648 := by
  unfold Term.mkWrap32; split <;> simp [Env.int]
theorem int_mkWrap64 (a : Term) : E.int a.mkWrap64 = (E.int a + 9223372036854775808) % 18446744073709551616 - 9223372036854775808 := by
  unfold Term.mkWrap64; split <;> simp [Env.int]
theorem int_mkUns32 (a : Term) : E.int a.mkUns32 = E.int a % 4294967296 := by
  unfold Term.mkUns32; split <;> simp [Env.int]
theorem int_mkUns64 (a : Term) : E.int a.mkUns64 = E.int a % 18446744073709551616 := by
  unfold Term.mkUns64; split <;> simp [Env.int]

def In32 (n : Int) : Prop := -2147483648 ≤ n ∧ n < 2147483648
def In64 (n : Int) : Prop := -9223372036854775808 ≤ n ∧ n < 9223372036854775808

@[simp] theorem prop_fits32 (t : Term) : E.prop t.fits32 ↔ In32 (E.int t) := by simp [Term.fits32, Env.int, In32]
@[simp] theorem prop_fits64 (t : Term) : E.prop t.fits64 ↔ In64 (E.int t) := by simp [Term.fits64, Env.int, In64]
theorem in32_wrap (a : Term) : In32 (E.int a.mkWrap32) := by rw [int_mkWrap32]; unfold In32; omega
theorem in64_wrap (a : Term) : In64 (E.int a.mkWrap64) := by rw [int_mkWrap64]; unfold In64; omega

theorem asFlag_int {t p : Term} (h : t.asFlag = some p) : (E.prop p ∧ E.int t = 1) ∨ (¬ E.prop p ∧ E.int t = 0) := by
  unfold Term.asFlag at h
  split at h
  · cases h; by_cases h : E.prop p <;> simp [Env.int, h]
  · split at h
    · cases h; subst_vars; simp [Env.int, Env.prop]
    · split at h
      · cases h; subst_vars; simp [Env.int, Env.prop]
      · cases h
  · cases h

theorem toInt_ofInt32 {n : Int} (h : In32 n) : (BitVec.ofInt 32 n).toInt = n := by
  unfold In32 at h; rw [BitVec.toInt_ofInt]; simp only [Int.bmod_def]; omega
theorem toInt_ofInt64 {n : Int} (h : In64 n) : (BitVec.ofInt 64 n).toInt = n := by
  unfold In64 at h; rw [BitVec.toInt_ofInt]; simp only [Int.bmod_def]; omega
theorem in32_toInt (b : BitVec 32) : In32 b.toInt := by
  have h1 := BitVec.le_toInt b; have h2 := BitVec.toInt_lt (x := b); unfold In32; omega
theorem in64_toInt (b : BitVec 64) : In64 b.toInt := by
  have h1 := BitVec.le_toInt b; have h2 := BitVec.toInt_lt (x := b); unfold In64; omega
theorem ofInt32_of {b : BitVec 32} {n : Int} (h : b.toInt = n) : BitVec.ofInt 32 n = b := by rw [← h, BitVec.ofInt_toInt]
theorem ofInt64_of {b : BitVec 64} {n : Int} (h : b.toInt = n) : BitVec.ofInt 64 n = b := by rw [← h, BitVec.ofInt_toInt]
end

end Selvage.Program
