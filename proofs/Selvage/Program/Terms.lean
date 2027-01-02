import Lean.Elab.Command
import Lean.Elab.Deriving.ToExpr
import Lean.Elab.Tactic.Omega
import Lean.Meta.Tactic.Generalize
import Selvage.Program.Rule
import Selvage.Program.Bits

/-!
# Terms and verification conditions (ADR-05)

The symbolic execution of `Symbolic.lean` works on terms over the unknown start: the integers in the arguments
and in the fields of the objects that exist before the call, and the addresses of those objects. It yields a `VC`, a tree of
linear statements that `omega` decides. Nothing in this file is trusted: `Sound.lean` proves that a `VC` that
holds gives the obligation.
-/

namespace Selvage.Program
open Selvage

/-- A reference that exists before the call. An entry can stand at a position that is no constant, so the same type names the numbers that say
    which entry it is, and neither this type nor `Term` is a mutual one. `Env.loc` reads a reference, `Env.position` a number. -/
inductive Loc where
  | arg (index : Nat)
  | field (of : Loc) (field : Nat)
  | static (field : Nat)
  | target (static : Nat)
  /-- The entry of an array at the current position of a loop, or at the place a scan of the run has found (`Env.place`, ADR-74). -/
  | item (of : Loc) (found : Option Nat := none)
  /-- The entry of an array or a list at a position. -/
  | entry (of position : Loc)
  /-- Only numbers: a constant, the length of an array or a list, and what is computed from others. -/
  | lit (n : Int)
  | len (of : Loc)
  | plus (a b : Loc)
  | minus (a b : Loc)
  /-- Division and remainder by a constant, rounded down. -/
  | over (a : Loc) (by_ : Int)
  | rest (a : Loc) (by_ : Int)
  /-- Division truncated toward zero, as `/` of C#. -/
  | cut (a : Loc) (by_ : Int)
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
  | item (of : Loc) (found : Option Nat := none)
  /-- For a scan of the run through an array or a list: how many entries meet its condition (ADR-74). -/
  | number (scan : Nat)
  /-- How many entries are the same in the comparison of arrays at this position of the rule. -/
  | total (comparison : Nat)
  /-- The number in an array or a list at a position. -/
  | entry (of position : Loc)
  /-- Whether `body` holds at every position of the array or the list that is smaller than `below` (issue 580). `body` reads the entry there as `item`. -/
  | every (of : Loc) (below body : Term)
  /-- At how many of these positions it holds: what `xs.Take(n).Count(p)` says. -/
  | amount (of : Loc) (below body : Term)
  /-- 1 if the comparison of arrays at this position of the rule yields `true` on the start, otherwise 0. -/
  | same (comparison : Nat)
  | add (a b : Term)
  | sub (a b : Term)
  | mul (a b : Term)
  /-- Division and remainder by a constant, rounded down. -/
  | div (a : Term) (by_ : Int)
  | mod (a : Term) (by_ : Int)
  /-- Division truncated toward zero, and bitwise `and`, where the operand is not a constant. -/
  | quot (a b : Term)
  | band (a b : Term)
  /-- The number of two joined texts, each given by its number and its length, and a character of a text (ADR-31). -/
  | join (a la b lb : Term)
  | char (a : Term) (index : Nat)
  /-- What the object at the address answers about the key (ADR-62). -/
  | ask (question : Nat) (object key : Term)
  /-- The number, or 2147483647 if it is greater: the length of a joined text. -/
  | cap (a : Term)
  /-- The first character of the decimal text of an `int` or a `long`, or the length of that text (ADR-64). -/
  | written (length : Bool) (a : Term)
  | wrap32 (a : Term)
  | wrap64 (a : Term)
  | uns32 (a : Term)
  | uns64 (a : Term)
  /-- The `decimal` nearest to the number of units (ADR-48). -/
  | dec (a : Term)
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
  deriving BEq, ReflBEq, LawfulBEq, DecidableEq, Repr, Lean.ToExpr

inductive VC where
  | done (goal : Term)
  | fail
  | need (p : Term) (rest : VC)
  | assume (p : Term) (rest : VC)
  | fork (p : Term) (whenTrue whenFalse : VC)
  /-- `body` for every position, and `rest`. -/
  | all (body rest : VC)
  deriving Repr, Lean.ToExpr

/-- A comparison of a rule and the two parameters it is about. -/
structure Pair where
  items : Items
  left : Nat
  right : Nat
  deriving Repr

/-- A scan of the run (ADR-74): a call that goes through the array or the list `of` and asks a condition about each entry. `holds` is what the condition says about the entry
    at the current position. -/
structure Scan where
  of : Loc
  holds : Term
  deriving DecidableEq, Repr, Lean.ToExpr

/-- The place says the same at every position of an array, and nothing of it depends on what the run finds. -/
def Loc.simple : Loc → Bool
  | .arg _ | .static _ | .target _ => true
  | .field l _ => l.simple
  | .item l q => q.isNone && l.simple
  | _ => false

/-- Only the start and the entry at the current position decide what the term says: what the condition of a scan may be. -/
def Term.simple : Term → Bool
  | .lit _ | .arg _ | .tt | .ff => true
  | .field l _ | .addr l | .len l => l.simple
  | .item l q => q.isNone && l.simple
  | .count _ _ | .tally | .index | .number _ | .total _ | .same _ | .entry _ _ | .every _ _ _ | .amount _ _ _ => false
  | .add a b | .sub a b | .mul a b | .quot a b | .band a b | .eq a b | .lt a b | .le a b | .iff a b | .and a b | .or a b | .ask _ a b => a.simple && b.simple
  | .join a b c d => a.simple && b.simple && c.simple && d.simple
  | .ite a b c => a.simple && b.simple && c.simple
  | .div a _ | .mod a _ | .char a _ | .cap a | .written _ a | .wrap32 a | .wrap64 a | .uns32 a | .uns64 a | .dec a | .flag a | .not a => a.simple

/-- A scan that the proof can follow: its array or list is the same at every position. -/
def Scan.simple (s : Scan) : Bool := s.of.simple && s.holds.simple

/-- The same about the entry that a scan has found. -/
def Loc.placed (q : Option Nat) : Loc → Loc
  | .field l f => .field (l.placed q) f
  | .item l _ => .item (l.placed q) q
  | l => l

def Term.placed (q : Option Nat) : Term → Term
  | .field l f => .field (l.placed q) f
  | .addr l => .addr (l.placed q)
  | .len l => .len (l.placed q)
  | .item l _ => .item (l.placed q) q
  | .add a b => .add (a.placed q) (b.placed q)
  | .sub a b => .sub (a.placed q) (b.placed q)
  | .mul a b => .mul (a.placed q) (b.placed q)
  | .quot a b => .quot (a.placed q) (b.placed q)
  | .band a b => .band (a.placed q) (b.placed q)
  | .eq a b => .eq (a.placed q) (b.placed q)
  | .lt a b => .lt (a.placed q) (b.placed q)
  | .le a b => .le (a.placed q) (b.placed q)
  | .iff a b => .iff (a.placed q) (b.placed q)
  | .and a b => .and (a.placed q) (b.placed q)
  | .or a b => .or (a.placed q) (b.placed q)
  | .ask n a b => .ask n (a.placed q) (b.placed q)
  | .join a b c d => .join (a.placed q) (b.placed q) (c.placed q) (d.placed q)
  | .ite a b c => .ite (a.placed q) (b.placed q) (c.placed q)
  | .div a n => .div (a.placed q) n
  | .mod a n => .mod (a.placed q) n
  | .char a n => .char (a.placed q) n
  | .cap a => .cap (a.placed q)
  | .written l a => .written l (a.placed q)
  | .wrap32 a => .wrap32 (a.placed q)
  | .wrap64 a => .wrap64 (a.placed q)
  | .uns32 a => .uns32 (a.placed q)
  | .uns64 a => .uns64 (a.placed q)
  | .dec a => .dec (a.placed q)
  | .flag a => .flag (a.placed q)
  | .not a => .not (a.placed q)
  | t => t

/-- What a run is about besides its start: the comparisons of the rule, in its order, and the methods proven to count for the one in any order. `choices` says
    which comparison a call of `SequenceEqual` decides, if there are several about the same parameters. It is a guess and proves nothing. `scans` lists the scans of the run, each once. -/
structure Compared where
  pairs : List Pair
  counters : List Nat
  choices : List (List Nat × Nat) := []
  scans : List Scan := []
  deriving Repr

/-- The comparison in any order that the counting methods are about: the first one. -/
def Compared.counted (r : Compared) : Option Pair := r.pairs.find? (·.items.anyOrder)

/-- The unknown start of a run. -/
structure Env where
  image : Image
  params : List Kind
  args : List Value
  world : World
  /-- Only for loops: the current position, what the slots hold whose value does not matter, and `Term.same`. -/
  index : Nat := 0
  junk : Nat → Value := fun _ => .code 0
  same : Nat → Bool := fun _ => false
  /-- `Term.total` and `Term.number`, and the first place that each scan of the run finds. -/
  total : Nat → Nat := fun _ => 0
  hits : Nat → Nat := fun _ => 0
  place : Nat → Nat := fun _ => 0
  /-- Only for a rule that compares entries: what the call returns, when two entries are the same for the methods that count, and what is asked. -/
  result : Option Value := none
  equal : Value → Value → Bool := fun _ _ => false
  rule : Option Compared := none

def Value.int : Value → Int
  | .num (.i32 b) => b.toInt
  | .num (.i64 b) => b.toInt
  | .big n => n
  | _ => 0

def Value.address : Value → Option Nat
  | .ref r => r
  | _ => none

/-- The value of a field, or the entry of an array or a list at a step of a place. For a token that is no field: 1 if the object is of this class, otherwise 0 (`isinst`). -/
def Env.slot (E : Env) (r : Option Nat) (f : Nat) : Value :=
  match r with
  | some a => match E.world.heap[a]? with
    | some (.inst _ types fields) => if (E.image.field f).isSome then fields f else .num (.i32 (if types.contains f then 1 else 0))
    | some (.items _ _ items) => ((entryOf f).bind (items[·]?)).getD (.code 0)
    | _ => .code 0
  | none => .code 0

/-- The entries of an array or a list. -/
def Env.items (E : Env) (r : Option Nat) : List Value :=
  match r with
  | some a => match E.world.heap[a]? with
    | some (.items _ _ items) => items
    | _ => []
  | none => []

/-- The position an entry stands at. -/
def Env.spot (E : Env) (found : Option Nat) : Nat := found.elim E.index E.place

mutual
def Env.loc (E : Env) : Loc → Option Nat
  | .arg i => (E.args[i]?.map Value.address).join
  | .field l f => (E.slot (E.loc l) f).address
  | .static t => (E.world.statics t).address
  | .target t => match (E.world.statics t).address with
    | some a => match E.world.heap[a]? with
      | some (.delegate t _) => t
      | _ => none
    | none => none
  | .item l q => ((E.items (E.loc l))[E.spot q]?.map Value.address).join
  | .entry l p => ((E.items (E.loc l))[(E.position p).toNat]?.map Value.address).join
  | _ => none
/-- The number a position names. -/
def Env.position (E : Env) : Loc → Int
  | .lit n => n
  | .arg i => (E.args[i]?.map Value.int).getD 0
  | .field l f => (E.slot (E.loc l) f).int
  | .len l => (E.items (E.loc l)).length
  | .item l q => ((E.items (E.loc l))[E.spot q]?.map Value.int).getD 0
  | .entry l p => ((E.items (E.loc l))[(E.position p).toNat]?.map Value.int).getD 0
  | .plus a b => E.position a + E.position b
  | .minus a b => E.position a - E.position b
  | .over a k => E.position a / k
  | .rest a k => E.position a % k
  | .cut a k => (E.position a).tdiv k
  | _ => 0
end

/-- The first character and the length of the decimal text of a `long`. Both stay names for `omega`; what is used of them is their range. -/
def leadInt (n : Int) : Int := (decimalUnits (BitVec.ofInt 64 n).toInt).headD 0
def digitsInt (n : Int) : Int := (decimalUnits (BitVec.ofInt 64 n).toInt).length

theorem digitUnits_range : ∀ (fuel n : Nat), n < 10 ^ (fuel + 1) → 1 ≤ (digitUnits fuel n).length ∧ (digitUnits fuel n).length ≤ fuel + 1 ∧ 48 ≤ (digitUnits fuel n).headD 0 ∧ (digitUnits fuel n).headD 0 ≤ 57
  | 0, n, h => by simp only [digitUnits, List.length_cons, List.length_nil, List.headD_cons]; omega
  | fuel + 1, n, h => by
    simp only [digitUnits]
    split
    · simp only [List.length_cons, List.length_nil, List.headD_cons]; omega
    · have := digitUnits_range fuel (n / 10) (by rw [Nat.pow_succ] at h; omega)
      cases hd : digitUnits fuel (n / 10) with
      | nil => rw [hd] at this; simp at this
      | cons d ds => rw [hd] at this; simp only [List.cons_append, List.length_cons, List.length_append, List.length_nil, List.headD_cons] at this ⊢; omega

theorem decimalUnits_range (n : BitVec 64) : 1 ≤ (decimalUnits n.toInt).length ∧ (decimalUnits n.toInt).length ≤ 20 ∧ 45 ≤ (decimalUnits n.toInt).headD 0 ∧ (decimalUnits n.toInt).headD 0 ≤ 57 := by
  have h1 := BitVec.le_toInt n; have h2 := BitVec.toInt_lt (x := n)
  have := digitUnits_range 18 n.toInt.natAbs (by omega)
  unfold decimalUnits
  split
  · simp only [List.cons_append, List.nil_append, List.length_cons, List.headD_cons]; omega
  · simp only [List.nil_append]; omega

theorem lead_range (n : Int) : 45 ≤ leadInt n ∧ leadInt n ≤ 57 := by unfold leadInt; have := decimalUnits_range (BitVec.ofInt 64 n); omega
theorem digits_range (n : Int) : 1 ≤ digitsInt n ∧ digitsInt n ≤ 20 := by unfold digitsInt; have := decimalUnits_range (BitVec.ofInt 64 n); omega
/-- Two numbers are different, or their texts begin and are as long as each other. -/
theorem written_same (n m : Int) : n < m ∨ m < n ∨ (leadInt n = leadInt m ∧ digitsInt n = digitsInt m) := by
  by_cases h : n = m
  · exact .inr (.inr (by rw [h]; exact ⟨rfl, rfl⟩))
  · omega
theorem written_as (n m l d : Int) (h : leadInt m = l ∧ digitsInt m = d) : n < m ∨ m < n ∨ (leadInt n = l ∧ digitsInt n = d) := h.1 ▸ h.2 ▸ written_same n m

/-- An address as an integer; null is -1. -/
def number : Option Nat → Int
  | none => -1
  | some a => a

open Classical in
mutual
noncomputable def Env.int : Env → Term → Int
  | _, .lit n => n
  | E, .arg i => (E.args[i]?.map Value.int).getD 0
  | E, .field l f => (E.slot (E.loc l) f).int
  | E, .addr l => number (E.loc l)
  | E, .len l => (E.items (E.loc l)).length
  | E, .count l l' => (E.items (E.loc l)).countP (E.equal · (((E.items (E.loc l'))[E.index]?).getD (.code 0)))
  | E, .tally => ((E.items (E.loc (.arg 0))).take E.index).countP (E.equal · (E.args[1]?.getD (.code 0)))
  | E, .index => E.index
  | E, .same n => if E.same n then 1 else 0
  | E, .item l q => ((E.items (E.loc l))[E.spot q]?.map Value.int).getD 0
  | E, .entry l p => ((E.items (E.loc l))[(E.position p).toNat]?.map Value.int).getD 0
  | E, .amount l n p => (List.range (E.items (E.loc l)).length).countP fun i : Nat => decide ((i : Int) < E.int n ∧ Env.prop { E with index := i } p)
  | E, .number n => E.hits n
  | E, .total n => E.total n
  | E, .add a b => E.int a + E.int b
  | E, .sub a b => E.int a - E.int b
  | E, .mul a b => E.int a * E.int b
  | E, .div a k => E.int a / k
  | E, .mod a k => E.int a % k
  | E, .quot a b => (E.int a).tdiv (E.int b)
  | E, .band a b => bitAnd (E.int a) (E.int b)
  | E, .join a la b lb => (E.world.texts.joined (E.int a, .ofInt 32 (E.int la)) (E.int b, .ofInt 32 (E.int lb))).1
  | E, .char a i => (E.world.texts.char (E.int a) i).toNat
  | E, .ask q a k => (E.world.texts.ask q (E.int a).toNat (E.int k)).toInt
  | E, .cap a => min (E.int a) 2147483647
  | E, .written length a => if length then digitsInt (E.int a) else leadInt (E.int a)
  | E, .wrap32 a => (E.int a + 2147483648) % 4294967296 - 2147483648
  | E, .wrap64 a => (E.int a + 9223372036854775808) % 18446744073709551616 - 9223372036854775808
  | E, .uns32 a => E.int a % 4294967296
  | E, .uns64 a => E.int a % 18446744073709551616
  | E, .dec a => Dec.round (E.int a)
  | E, .flag p => if E.prop p then 1 else 0
  | E, .ite p a b => if E.prop p then E.int a else E.int b
  | _, _ => 0
noncomputable def Env.prop : Env → Term → Prop
  | _, .tt => True
  | _, .ff => False
  | E, .eq a b => E.int a = E.int b
  | E, .lt a b => E.int a < E.int b
  | E, .le a b => E.int a ≤ E.int b
  | E, .iff p q => E.prop p ↔ E.prop q
  | E, .not p => ¬ E.prop p
  | E, .and p q => E.prop p ∧ E.prop q
  | E, .or p q => E.prop p ∨ E.prop q
  | E, .every l n p => ∀ i : Nat, i < (E.items (E.loc l)).length → (i : Int) < E.int n → Env.prop { E with index := i } p
  | _, _ => False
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

/-- The one or the other, by a condition. If both hold, the condition does not matter. -/
def Term.mkChoice (c p q : Term) : Term := if p = .tt ∧ q = .tt then .tt else (c.mkAnd p).mkOr (c.mkNot.mkAnd q)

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
  -- `==` and not `=`: the kernel evaluates a truth value, not a proof about two terms that are not yet evaluated. That proof can need any amount of memory.
  | a, b => if a == b then .tt else .eq a b

def Term.mkLt : Term → Term → Term
  | .lit m, .lit n => if m < n then .tt else .ff
  -- `cgt.un` against zero, with which C# ends every exception filter.
  | .lit 0, .flag p => p
  | a, b => .lt a b

def Term.mkLe : Term → Term → Term
  | .lit m, .lit n => if m ≤ n then .tt else .ff
  | a, b => .le a b

def Term.mkAdd : Term → Term → Term
  | .lit m, .lit n => .lit (m + n)
  | .lit 0, b => b
  | a, .lit 0 => a
  | a, b => .add a b

def Term.mkSub : Term → Term → Term
  | .lit m, .lit n => .lit (m - n)
  | a, .lit 0 => a
  | a, b => .sub a b

def Term.mkMul : Term → Term → Term
  | .lit m, .lit n => .lit (m * n)
  | .lit 0, _ | _, .lit 0 => .lit 0
  | a, b => .mul a b

/-- An interval that contains the number whatever the unknowns are, if the term shows one. -/
def Term.bounds : Term → Option (Int × Int)
  | .lit n => some (n, n)
  | .flag _ => some (0, 1)
  | .char _ _ => some (0, 65535)
  | .written length _ => some (if length then (1, 20) else (45, 57))
  | .cap a => match a.bounds with
    | some (lo, hi) => some (min lo 2147483647, min hi 2147483647)
    | none => none
  | .mod _ k => if 0 < k then some (0, k - 1) else none
  | .uns32 _ => some (0, 4294967295)
  | .uns64 _ => some (0, 18446744073709551615)
  | .wrap32 _ => some (-2147483648, 2147483647)
  | .wrap64 _ => some (-9223372036854775808, 9223372036854775807)
  | .div a k => match a.bounds with
    | some (lo, hi) => if 0 < k then some (lo / k, hi / k) else none
    | none => none
  | .add a b => match a.bounds, b.bounds with
    | some (lo, hi), some (lo', hi') => some (lo + lo', hi + hi')
    | _, _ => none
  | .sub a b => match a.bounds, b.bounds with
    | some (lo, hi), some (lo', hi') => some (lo - hi', hi - lo')
    | _, _ => none
  | .mul a (.lit k) => match a.bounds with
    | some (lo, hi) => if 0 ≤ k then some (lo * k, hi * k) else none
    | none => none
  | .ite _ a b => match a.bounds, b.bounds with
    | some (lo, hi), some (lo', hi') => some (min lo lo', max hi hi')
    | _, _ => none
  | _ => none

/-- The number lies between these, as the term shows. -/
def Term.within (t : Term) (lo hi : Int) : Bool := match t.bounds with
  | some (l, h) => decide (lo ≤ l ∧ h ≤ hi)
  | none => false

def Term.mkWrap32 : Term → Term
  | .lit n => .lit ((n + 2147483648) % 4294967296 - 2147483648)
  | a => if a.within (-2147483648) 2147483647 then a else .wrap32 a

def Term.mkWrap64 : Term → Term
  | .lit n => .lit ((n + 9223372036854775808) % 18446744073709551616 - 9223372036854775808)
  | a => if a.within (-9223372036854775808) 9223372036854775807 then a else .wrap64 a

def Term.mkUns32 : Term → Term
  | .lit n => .lit (n % 4294967296)
  | a => if a.within 0 4294967295 then a else .uns32 a

def Term.mkUns64 : Term → Term
  | .lit n => .lit (n % 18446744073709551616)
  | a => if a.within 0 18446744073709551615 then a else .uns64 a

def Term.mkCap : Term → Term
  | .lit n => .lit (min n 2147483647)
  | a => if a.within (-9223372036854775808) 2147483647 then a else .cap a

def Term.mkDiv (a : Term) (k : Int) : Term := match a with
  | .lit n => .lit (n / k)
  | a => if k = 1 then a else .div a k

def Term.mkMod (a : Term) (k : Int) : Term := match a with
  | .lit n => .lit (n % k)
  | a => if a.within 0 (k - 1) then a else .mod a k

/-- Division truncated toward zero. By a positive constant it is a division rounded down of the absolute value. -/
def Term.mkQuot (a b : Term) : Term := match b with
  | .lit k => match a with
    | .lit n => .lit (n.tdiv k)
    | a => if 0 < k then
        if a.within 0 18446744073709551615 then a.mkDiv k else .ite (.le (.lit 0) a) (a.mkDiv k) (.sub (.lit 0) (.div (.sub (.lit 0) a) k))
      else .quot a (.lit k)
  | b => .quot a b

/-- The remainder with the sign of the dividend. -/
def Term.mkRem (a b : Term) : Term := match b with
  | .lit k => match a with
    | .lit n => .lit (n.tmod k)
    | a => if 0 < k then
        if a.within 0 18446744073709551615 then a.mkMod k else .ite (.le (.lit 0) a) (a.mkMod k) (.sub (.lit 0) (.mod (.sub (.lit 0) a) k))
      else a.mkSub (.mul (.lit k) (.quot a (.lit k)))
  | b => a.mkSub (.mul b (.quot a b))

/-- The digits of `a` that the mask selects: runs of ones and of zeros, from the lowest. -/
def Term.mask : Nat → Term → Nat → Term
  | 0, a, m => .band a (.lit m)
  | fuel + 1, a, m =>
    if m = 0 then .lit 0 else
      let zeros := (List.range 64).takeWhile (fun k => m % 2 ^ (k + 1) = 0) |>.length
      let ones := (List.range 64).takeWhile (fun k => m % 2 ^ (k + 1) = 2 ^ (k + 1) - 1) |>.length
      if 0 < zeros ∧ m % 2 ^ zeros = 0 then ((a.mkDiv (2 ^ zeros)).mask fuel (m / 2 ^ zeros)).mkMul (.lit (2 ^ zeros))
      else if 0 < ones ∧ m % 2 ^ ones = 2 ^ ones - 1 then
        (a.mkMod (2 ^ ones)).mkAdd (((a.mkDiv (2 ^ ones)).mask fuel (m / 2 ^ ones)).mkMul (.lit (2 ^ ones)))
      else .band a (.lit m)

/-- A number the term is a multiple of, as the term shows. -/
def Term.step : Term → Int
  | .lit n => n
  | .mul a b => a.step * b.step
  | .add a b | .sub a b | .ite _ a b => Int.gcd a.step b.step
  | .uns32 a | .wrap32 a => Int.gcd a.step 4294967296
  | .uns64 a | .wrap64 a => Int.gcd a.step 18446744073709551616
  | _ => 1

/-- No binary digit is one in both, as the terms show. -/
def Term.disjoint (a b : Term) : Bool := (List.range 65).any fun k => decide (a.step % 2 ^ k = 0) && b.within 0 (2 ^ k - 1)

def Term.mkBand (a b : Term) : Term := match a, b with
  | .lit m, .lit n => .lit (bitAnd m n)
  | a, .lit m | .lit m, a => if 0 ≤ m then a.mask 64 m.toNat else a.mkSub (a.mask 64 (-1 - m).toNat)
  | a, b => if a.disjoint b || b.disjoint a then .lit 0 else .band a b

def Term.mkBor (a b : Term) : Term := (a.mkAdd b).mkSub (a.mkBand b)
def Term.mkBxor (a b : Term) : Term := (a.mkAdd b).mkSub (Term.mkMul (.lit 2) (a.mkBand b))

/-- The number of the type with the same low bits. -/
def Term.mkWrapTo (t : NumTy) (a : Term) : Term :=
  if a.within t.range.1 t.range.2 then a
  else ((a.mkSub (.lit t.range.1)).mkMod (t.range.2 - t.range.1 + 1)).mkAdd (.lit t.range.1)

def Term.between (t : Term) (r : Int × Int) : Term := (Term.mkLe (.lit r.1) t).mkAnd (Term.mkLe t (.lit r.2))

/-- Nothing is rounded where 96 bits hold the number as a multiple of the power of ten that the term shows. -/
def Term.mkDec : Term → Term
  | .lit n => .lit (Dec.round n)
  | t =>
    let j := ((List.range 29).reverse.find? fun j => t.step % (10 ^ j : Nat) = 0).getD 0
    let top : Int := (Dec.most * 10 ^ j : Nat)
    if t.step % (10 ^ j : Nat) = 0 ∧ j ≤ 28 ∧ 0 < j then if t.within (-top) top then t else .ite (t.between (-top, top)) t (.dec t) else .dec t

/-- The sum is a `decimal`, and no `OverflowException`. -/
def Term.fitsDec (t : Term) : Term :=
  if t.within (-(Dec.limit : Int) + 1) (Dec.limit - 1) then .tt else (Term.mkLt (.lit (-(Dec.limit : Int))) t).mkAnd (Term.mkLt t (.lit Dec.limit))

def Term.fits32 (t : Term) : Term := if t.within (-2147483648) 2147483647 then .tt else (Term.mkLe (.lit (-2147483648)) t).mkAnd (Term.mkLt t (.lit 2147483648))
def Term.fits64 (t : Term) : Term :=
  if t.within (-9223372036854775808) 9223372036854775807 then .tt else (Term.mkLe (.lit (-9223372036854775808)) t).mkAnd (Term.mkLt t (.lit 9223372036854775808))

def Term.fitsU32 (t : Term) : Term := if t.within 0 4294967295 then .tt else (Term.mkLe (.lit 0) t).mkAnd (Term.mkLt t (.lit 4294967296))
def Term.fitsU64 (t : Term) : Term := if t.within 0 18446744073709551615 then .tt else (Term.mkLe (.lit 0) t).mkAnd (Term.mkLt t (.lit 18446744073709551616))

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
@[simp] theorem prop_mkChoice (c p q : Term) : E.prop (Term.mkChoice c p q) ↔ (E.prop c ∧ E.prop p) ∨ (¬ E.prop c ∧ E.prop q) := by
  unfold Term.mkChoice; split
  · rename_i h; simp [h.1, h.2, Env.prop, Classical.em]
  · simp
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
    · rename_i h; obtain rfl := eq_of_beq h; simp [Env.prop]
    · simp [Env.prop]
@[simp] theorem prop_mkLt (a b : Term) : E.prop (a.mkLt b) ↔ E.int a < E.int b := by
  unfold Term.mkLt; split
  · split <;> simp_all [Env.int, Env.prop]
  · rename_i p; by_cases h : E.prop p <;> simp [h, Env.int]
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
theorem bounds_sound {t : Term} {lo hi : Int} (h : t.bounds = some (lo, hi)) : lo ≤ E.int t ∧ E.int t ≤ hi := by
  induction t generalizing lo hi with
  | lit n => cases h; simp [Env.int]
  | flag p => cases h; simp only [Env.int]; split <;> simp
  | char a i => cases h; simp only [Env.int]; have := (E.world.texts.char (E.int a) i).isLt; omega
  | written length a =>
    have h1 := lead_range (E.int a); have h2 := digits_range (E.int a)
    cases length <;> (cases h; simp only [Env.int, Bool.false_eq_true, ite_true, ite_false]; omega)
  | mod a k => simp only [Term.bounds] at h; split at h <;> cases h; simp only [Env.int]
               have h1 := Int.emod_nonneg (E.int a) (b := k) (by omega); have h2 := Int.emod_lt_of_pos (E.int a) (b := k) (by omega); omega
  | cap a ih =>
    simp only [Term.bounds] at h; split at h <;> cases h
    rename_i ha; have := ih ha; simp only [Env.int]; omega
  | uns32 a => cases h; simp only [Env.int]; omega
  | uns64 a => cases h; simp only [Env.int]; omega
  | wrap32 a => cases h; simp only [Env.int]; omega
  | wrap64 a => cases h; simp only [Env.int]; omega
  | div a k ih =>
    simp only [Term.bounds] at h; split at h
    · rename_i ha; split at h <;> cases h
      have := ih ha
      simp only [Env.int]; exact ⟨Int.ediv_le_ediv (by omega) this.1, Int.ediv_le_ediv (by omega) this.2⟩
    · cases h
  | add a b iha ihb =>
    simp only [Term.bounds] at h; split at h <;> cases h
    rename_i ha hb; have := iha ha; have := ihb hb; simp only [Env.int]; omega
  | sub a b iha ihb =>
    simp only [Term.bounds] at h; split at h <;> cases h
    rename_i ha hb; have := iha ha; have := ihb hb; simp only [Env.int]; omega
  | mul a b iha ihb =>
    cases b <;> simp only [Term.bounds, reduceCtorEq] at h
    split at h
    · rename_i ha; split at h <;> cases h
      have := iha ha; simp only [Env.int]
      exact ⟨Int.mul_le_mul_of_nonneg_right this.1 (by omega), Int.mul_le_mul_of_nonneg_right this.2 (by omega)⟩
    · cases h
  | ite p a b _ iha ihb =>
    simp only [Term.bounds] at h; split at h <;> cases h
    rename_i ha hb; have := iha ha; have := ihb hb; simp only [Env.int]; split <;> omega
  | _ => cases h

theorem within_sound {t : Term} {lo hi : Int} (h : t.within lo hi = true) : lo ≤ E.int t ∧ E.int t ≤ hi := by
  unfold Term.within at h; split at h
  · rename_i hb; have := bounds_sound E hb; simp only [decide_eq_true_eq] at h; omega
  · cases h

theorem int_mkWrap32 (a : Term) : E.int a.mkWrap32 = (E.int a + 2147483648) % 4294967296 - 2147483648 := by
  unfold Term.mkWrap32; split
  · simp [Env.int]
  · split
    · rename_i h; have := within_sound E h; omega
    · simp [Env.int]
theorem int_mkWrap64 (a : Term) : E.int a.mkWrap64 = (E.int a + 9223372036854775808) % 18446744073709551616 - 9223372036854775808 := by
  unfold Term.mkWrap64; split
  · simp [Env.int]
  · split
    · rename_i h; have := within_sound E h; omega
    · simp [Env.int]
theorem int_mkUns32 (a : Term) : E.int a.mkUns32 = E.int a % 4294967296 := by
  unfold Term.mkUns32; split
  · simp [Env.int]
  · split
    · rename_i h; have := within_sound E h; omega
    · simp [Env.int]
theorem int_mkUns64 (a : Term) : E.int a.mkUns64 = E.int a % 18446744073709551616 := by
  unfold Term.mkUns64; split
  · simp [Env.int]
  · split
    · rename_i h; have := within_sound E h; omega
    · simp [Env.int]

theorem int_mkCap (a : Term) : E.int a.mkCap = min (E.int a) 2147483647 := by
  unfold Term.mkCap; split
  · simp only [Env.int]
  · split
    · rename_i h; have := within_sound E h; omega
    · simp only [Env.int]

@[simp] theorem int_mkDiv (a : Term) (k : Int) : E.int (a.mkDiv k) = E.int a / k := by
  unfold Term.mkDiv; split
  · simp [Env.int]
  · split
    · subst_vars; simp
    · simp [Env.int]
@[simp] theorem int_mkMod (a : Term) (k : Int) : E.int (a.mkMod k) = E.int a % k := by
  unfold Term.mkMod; split
  · simp [Env.int]
  · split
    · rename_i h; have := within_sound E h; rw [Int.emod_eq_of_lt this.1 (by omega)]
    · simp [Env.int]

theorem tdiv_neg_side {a k : Int} (h : ¬ 0 ≤ a) : a.tdiv k = 0 - (0 - a) / k := by
  have := Int.tdiv_eq_ediv_of_nonneg (a := 0 - a) (b := k) (by omega)
  rw [← this, Int.zero_sub, Int.zero_sub, Int.neg_tdiv, Int.neg_neg]
theorem tmod_neg_side {a k : Int} (h : ¬ 0 ≤ a) : a.tmod k = 0 - (0 - a) % k := by
  have := Int.tmod_eq_emod_of_nonneg (a := 0 - a) (b := k) (by omega)
  rw [← this, Int.zero_sub, Int.zero_sub, Int.neg_tmod, Int.neg_neg]

@[simp] theorem int_mkQuot (a b : Term) : E.int (a.mkQuot b) = (E.int a).tdiv (E.int b) := by
  unfold Term.mkQuot; split
  · split
    · simp [Env.int]
    · split
      · split
        · rename_i h; have := within_sound E h
          rw [int_mkDiv, Int.tdiv_eq_ediv_of_nonneg this.1]; simp [Env.int]
        · simp only [Env.int, Env.prop, int_mkDiv]
          split
          · rename_i h; rw [Int.tdiv_eq_ediv_of_nonneg h]
          · rename_i h; rw [tdiv_neg_side h]
      · simp [Env.int]
  · simp [Env.int]

@[simp] theorem int_mkRem (a b : Term) : E.int (a.mkRem b) = (E.int a).tmod (E.int b) := by
  unfold Term.mkRem; split
  · split
    · simp [Env.int]
    · split
      · split
        · rename_i h; have := within_sound E h
          rw [int_mkMod, Int.tmod_eq_emod_of_nonneg this.1]; simp [Env.int]
        · simp only [Env.int, Env.prop, int_mkMod]
          split
          · rename_i h; rw [Int.tmod_eq_emod_of_nonneg h]
          · rename_i h; rw [tmod_neg_side h]
      · rw [int_mkSub, Int.tmod_def]; simp [Env.int]
  · rw [int_mkSub, Int.tmod_def]; simp [Env.int]

theorem mask_sound {n : Nat} (fuel : Nat) {a : Term} {m : Nat} (hm : m < 2 ^ n) (hn : n ≤ 64) :
    E.int (a.mask fuel m) = ((E.int a % 2 ^ (n + 1)).toNat &&& m : Nat) := by
  have base (a : Term) (m : Nat) (hm : m < 2 ^ n) : E.int (.band a (.lit m)) = ((E.int a % 2 ^ (n + 1)).toNat &&& m : Nat) := by
    have h64 : (2 : Nat) ^ n ≤ 2 ^ 64 := Nat.pow_le_pow_right (by decide) hn
    simp only [Env.int]
    rw [bitAnd_mask (by omega)]
    have e (k : Nat) (hk : n ≤ k) : ((E.int a % 2 ^ k).toNat &&& m) = ((E.int a % 2 ^ n).toNat &&& m) := by
      have h1 : m = m % 2 ^ n := (Nat.mod_eq_of_lt hm).symm
      have h2 := Nat.and_mod_two_pow (a := (E.int a % 2 ^ k).toNat) (b := m) (n := n)
      have h3 : (E.int a % 2 ^ k).toNat % 2 ^ n = (E.int a % 2 ^ n).toNat := by
        have := mod_down (a := E.int a) hk; omega
      have h4 : (E.int a % 2 ^ k).toNat &&& m < 2 ^ n := Nat.lt_of_le_of_lt (and_bound _ _) hm
      rw [Nat.mod_eq_of_lt h4, h3, ← h1] at h2; exact h2
    rw [e 65 (by omega), e (n + 1) (by omega)]
  induction fuel generalizing a m n with
  | zero => exact base a m hm
  | succ fuel ih =>
    simp only [Term.mask]
    split
    · subst_vars; simp [Env.int]
    · generalize ((List.range 64).takeWhile _).length = z
      generalize ((List.range 64).takeWhile _).length = o
      have pow (k : Nat) : (((2 ^ k : Nat)) : Int) = 2 ^ k := by simp
      have rest (k : Nat) (h0 : 0 < k) (hk : k ≤ n) : E.int ((a.mkDiv (2 ^ k)).mask fuel (m / 2 ^ k)) =
          ((E.int a % 2 ^ (n + 1)).toNat / 2 ^ k &&& m / 2 ^ k : Nat) := by
        have hlt : m / 2 ^ k < 2 ^ (n - k) := by
          rw [Nat.div_lt_iff_lt_mul (Nat.two_pow_pos k), ← Nat.pow_add]; rwa [Nat.sub_add_cancel hk]
        rw [ih (n := n - k) hlt (by omega) (fun a m hm => ?_), int_mkDiv, div_down (by omega), show n + 1 - k = n - k + 1 by omega]
        · have h64 : (2 : Nat) ^ (n - k) ≤ 2 ^ n := Nat.pow_le_pow_right (by decide) (by omega)
          rw [base a m (by omega)]
          have h1 : m = m % 2 ^ (n - k) := (Nat.mod_eq_of_lt hm).symm
          have hb (j : Nat) (hj : n - k ≤ j) : ((E.int a % 2 ^ j).toNat &&& m) = ((E.int a % 2 ^ (n - k)).toNat &&& m) := by
            have h2 := Nat.and_mod_two_pow (a := (E.int a % 2 ^ j).toNat) (b := m) (n := n - k)
            have h3 : (E.int a % 2 ^ j).toNat % 2 ^ (n - k) = (E.int a % 2 ^ (n - k)).toNat := by
              have := mod_down (a := E.int a) hj; omega
            have h4 : (E.int a % 2 ^ j).toNat &&& m < 2 ^ (n - k) := Nat.lt_of_le_of_lt (and_bound _ _) hm
            rw [Nat.mod_eq_of_lt h4, h3, ← h1] at h2; exact h2
          rw [hb (n + 1) (by omega), hb (n - k + 1) (by omega)]
      have small (k : Nat) (h : m % 2 ^ k ≠ m) : k ≤ n := by
        apply Classical.byContradiction; intro hk
        have : (2 : Nat) ^ n ≤ 2 ^ k := Nat.pow_le_pow_right (by decide) (by omega)
        exact h (Nat.mod_eq_of_lt (by omega))
      split
      · rename_i h
        have hz : z ≤ n := small z (by omega)
        rw [int_mkMul, rest z h.1 hz, and_zeros h.2]
        simp only [Env.int, Int.natCast_mul, pow]; exact Int.mul_comm _ _
      · split
        · rename_i h
          have ho : o ≤ n := by
            apply Classical.byContradiction; intro hk
            have h1 : (2 : Nat) ^ n * 2 ≤ 2 ^ o := by rw [← Nat.pow_succ]; exact Nat.pow_le_pow_right (by decide) (by omega)
            have h2 := Nat.mod_eq_of_lt (a := m) (b := 2 ^ o) (by omega)
            have := Nat.two_pow_pos n
            omega
          rw [int_mkAdd, int_mkMul, rest o h.1 ho, and_ones h.2, int_mkMod]
          simp only [Env.int, Int.natCast_mul, Int.natCast_add, pow]
          rw [mod_down (by omega)]; congr 1; exact Int.mul_comm _ _
        · exact base a m hm

theorem bitAnd_comm (a b : Int) : bitAnd a b = bitAnd b a := by unfold bitAnd; rw [BitVec.and_comm]

theorem step_sound (t : Term) : t.step ∣ E.int t := by
  have cut {n m k : Int} (h : n ∣ m) (hk : (Int.gcd n k : Int) ∣ k := Int.gcd_dvd_right ..) : (Int.gcd n k : Int) ∣ m % k := by
    have := Int.dvd_trans (Int.gcd_dvd_left (a := n) (b := k)) h
    have e := Int.mul_ediv_add_emod m k
    have : m % k = m - k * (m / k) := by omega
    rw [this]; exact Int.dvd_sub ‹_› (Int.dvd_mul_of_dvd_left hk)
  induction t with
  | lit n => exact Int.dvd_refl _
  | mul a b iha ihb => simp only [Term.step, Env.int]; exact Int.mul_dvd_mul iha ihb
  | add a b iha ihb =>
    simp only [Term.step, Env.int]
    exact Int.dvd_add (Int.dvd_trans (Int.gcd_dvd_left ..) iha) (Int.dvd_trans (Int.gcd_dvd_right ..) ihb)
  | sub a b iha ihb =>
    simp only [Term.step, Env.int]
    exact Int.dvd_sub (Int.dvd_trans (Int.gcd_dvd_left ..) iha) (Int.dvd_trans (Int.gcd_dvd_right ..) ihb)
  | ite c a b _ iha ihb =>
    simp only [Term.step, Env.int]
    split
    · exact Int.dvd_trans (Int.gcd_dvd_left ..) iha
    · exact Int.dvd_trans (Int.gcd_dvd_right ..) ihb
  | uns32 a ih => simp only [Term.step, Env.int]; exact cut ih
  | uns64 a ih => simp only [Term.step, Env.int]; exact cut ih
  | wrap32 a ih =>
    have h := cut (k := 4294967296) ih
    have k := Int.gcd_dvd_right (a := a.step) (b := 4294967296)
    simp only [Term.step, Env.int]
    have e : (E.int a + 2147483648) % 4294967296 - 2147483648 = E.int a % 4294967296 ∨
        (E.int a + 2147483648) % 4294967296 - 2147483648 = E.int a % 4294967296 - 4294967296 := by omega
    rcases e with e | e <;> rw [e]
    · exact h
    · exact Int.dvd_sub h k
  | wrap64 a ih =>
    have h := cut (k := 18446744073709551616) ih
    have k := Int.gcd_dvd_right (a := a.step) (b := 18446744073709551616)
    simp only [Term.step, Env.int]
    have e : (E.int a + 9223372036854775808) % 18446744073709551616 - 9223372036854775808 = E.int a % 18446744073709551616 ∨
        (E.int a + 9223372036854775808) % 18446744073709551616 - 9223372036854775808 = E.int a % 18446744073709551616 - 18446744073709551616 := by omega
    rcases e with e | e <;> rw [e]
    · exact h
    · exact Int.dvd_sub h k
  | _ => exact Int.one_dvd _

@[simp] theorem prop_fitsDec (a : Term) : E.prop a.fitsDec ↔ -(Dec.limit : Int) < E.int a ∧ E.int a < Dec.limit := by
  unfold Term.fitsDec; split
  · rename_i h; have := within_sound E h; simp only [Env.prop, true_iff]; omega
  · simp [Env.int]

theorem int_mkDec (a : Term) : E.int a.mkDec = Dec.round (E.int a) := by
  unfold Term.mkDec
  split
  · simp only [Env.int]
  · simp only
    generalize ((List.range 29).reverse.find? fun j => a.step % ((10 ^ j : Nat) : Int) = 0).getD 0 = j
    have exact {h1 : a.step % ((10 ^ j : Nat) : Int) = 0} {h2 : j ≤ 28} (h : -((Dec.most * 10 ^ j : Nat) : Int) ≤ E.int a ∧ E.int a ≤ ((Dec.most * 10 ^ j : Nat) : Int)) :
        E.int a = Dec.round (E.int a) :=
      (Dec.round_exact j h2 (Int.emod_eq_zero_of_dvd (Int.dvd_trans (Int.dvd_of_emod_eq_zero h1) (step_sound E a))) h.1 h.2).symm
    split
    · rename_i hc
      split
      · rename_i h; exact exact (h1 := hc.1) (h2 := hc.2.1) (within_sound E h)
      · simp only [Env.int]
        split
        · rename_i h; exact exact (h1 := hc.1) (h2 := hc.2.1) (by simp only [Term.between, prop_mkAnd, prop_mkLe, Env.int] at h; exact h)
        · rfl
    · simp only [Env.int]

theorem round_fits {a : Term} (h : E.prop a.fitsDec) : Dec.round? (E.int a) = some (Dec.round (E.int a)) := Dec.round?_eq ((prop_fitsDec E a).mp h)

theorem disjoint_sound {a b : Term} (h : a.disjoint b = true) : bitAnd (E.int a) (E.int b) = 0 := by
  obtain ⟨k, hk, h⟩ := List.any_eq_true.mp h
  simp only [Bool.and_eq_true, decide_eq_true_eq] at h
  have hb := within_sound E h.2
  have hk := List.mem_range.mp hk
  exact bitAnd_disjoint (k := k) (by omega) (Int.emod_eq_zero_of_dvd (Int.dvd_trans (Int.dvd_of_emod_eq_zero h.1) (step_sound E a))) hb.1 (by omega)

theorem int_mkBand {a b : Term} (ha : In65 (E.int a)) (hb : In65 (E.int b)) : E.int (a.mkBand b) = bitAnd (E.int a) (E.int b) := by
  have main (a : Term) (m : Int) (ha : In65 (E.int a)) (hm : In65 m) :
      E.int (if 0 ≤ m then a.mask 64 m.toNat else a.mkSub (a.mask 64 (-1 - m).toNat)) = bitAnd (E.int a) m := by
    have pos (k : Int) (h0 : 0 ≤ k) (h1 : k < 2 ^ 64) : E.int (a.mask 64 k.toNat) = bitAnd (E.int a) k := by
      rw [mask_sound E 64 (n := 64) (by omega) (Nat.le_refl _), ← bitAnd_mask (by omega), Int.toNat_of_nonneg h0]
    unfold In65 at hm
    split
    · exact pos m (by assumption) hm.2
    · rw [int_mkSub, pos _ (by omega) (by omega), bitAnd_not ha hm]
  unfold Term.mkBand; split
  · simp [Env.int]
  · exact main _ _ ha hb
  · rw [bitAnd_comm]; exact main _ _ hb ha
  · split
    · rename_i h
      rcases Bool.or_eq_true_iff.mp h with h | h
      · simp [Env.int, disjoint_sound E h]
      · rw [bitAnd_comm]; simp [Env.int, disjoint_sound E h]
    · simp [Env.int]

theorem int_mkBor {a b : Term} (ha : In65 (E.int a)) (hb : In65 (E.int b)) : E.int (a.mkBor b) = bitOr (E.int a) (E.int b) := by
  rw [Term.mkBor, int_mkSub, int_mkAdd, int_mkBand E ha hb, bitOr_eq ha hb]
theorem int_mkBxor {a b : Term} (ha : In65 (E.int a)) (hb : In65 (E.int b)) : E.int (a.mkBxor b) = bitXor (E.int a) (E.int b) := by
  rw [Term.mkBxor, int_mkSub, int_mkAdd, int_mkMul, int_mkBand E ha hb, bitXor_eq ha hb]; simp [Env.int]

theorem int_mkWrapTo (t : NumTy) (a : Term) : E.int (a.mkWrapTo t) = t.wrap (E.int a) := by
  unfold Term.mkWrapTo NumTy.wrap; split
  · rename_i h; have := within_sound E h
    rw [Int.emod_eq_of_lt (by omega) (by omega)]; omega
  · simp [Env.int]

@[simp] theorem prop_between (t : Term) (r : Int × Int) : E.prop (t.between r) ↔ r.1 ≤ E.int t ∧ E.int t ≤ r.2 := by
  simp [Term.between, Env.int]

def In32 (n : Int) : Prop := -2147483648 ≤ n ∧ n < 2147483648
def In64 (n : Int) : Prop := -9223372036854775808 ≤ n ∧ n < 9223372036854775808

def InU32 (n : Int) : Prop := 0 ≤ n ∧ n < 4294967296
def InU64 (n : Int) : Prop := 0 ≤ n ∧ n < 18446744073709551616

@[simp] theorem prop_fits32 (t : Term) : E.prop t.fits32 ↔ In32 (E.int t) := by
  unfold Term.fits32 In32; split
  · rename_i h; have := within_sound E h; simp only [Env.prop, true_iff]; omega
  · simp [Env.int]
@[simp] theorem prop_fits64 (t : Term) : E.prop t.fits64 ↔ In64 (E.int t) := by
  unfold Term.fits64 In64; split
  · rename_i h; have := within_sound E h; simp only [Env.prop, true_iff]; omega
  · simp [Env.int]
@[simp] theorem prop_fitsU32 (t : Term) : E.prop t.fitsU32 ↔ InU32 (E.int t) := by
  unfold Term.fitsU32 InU32; split
  · rename_i h; have := within_sound E h; simp only [Env.prop, true_iff]; omega
  · simp [Env.int]
@[simp] theorem prop_fitsU64 (t : Term) : E.prop t.fitsU64 ↔ InU64 (E.int t) := by
  unfold Term.fitsU64 InU64; split
  · rename_i h; have := within_sound E h; simp only [Env.prop, true_iff]; omega
  · simp [Env.int]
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
theorem toNat_ofInt32 (n : Int) : ((BitVec.ofInt 32 n).toNat : Int) = n % 4294967296 := by
  rw [BitVec.toNat_ofInt]; omega
theorem toNat_ofInt64 (n : Int) : ((BitVec.ofInt 64 n).toNat : Int) = n % 18446744073709551616 := by
  rw [BitVec.toNat_ofInt]; omega
theorem toNat_ofInt_u64 {n : Int} (h : InU64 n) : ((BitVec.ofInt 64 n).toNat : Int) = n := by
  unfold InU64 at h; rw [toNat_ofInt64]; omega
end

end Selvage.Program
