import Selvage.Program.Terms
import Selvage.Program.Gathers

/-!
# Symbolic execution of a program (ADR-05)

`conditions` runs a program on an unknown start and yields the statements that are left to show. Every
instruction follows `exec`; a condition the constants do not decide splits the run in two. It is a function in Lean, not
a tactic: `Sound.lean` proves it once for all programs, so the size of a proof does not grow with the
number of instructions.

Two references that existed before the call may be the same object. The run splits on that where it matters: when a field is
read that was written through another reference.
-/

namespace Selvage.Program
open Selvage

inductive SVal where
  | i32 (t : Term)
  | i64 (t : Term)
  | null
  | loc (l : Loc)
  | new (index : Nat)
  | code (method : Nat)
  /-- The length of an array before `conv.i4`. -/
  | size (t : Term)
  /-- A slot whose value does not matter. No instruction uses it; a store replaces it. -/
  | junk (slot : Nat)
  /-- A `BigInteger` (ADR-36). -/
  | big (t : Term)
  | single (bits : UInt32)
  | double (bits : UInt64)
  /-- The address of a local variable that builds a text, and the text built so far with its number and its length (ADR-40). -/
  | place (index : Nat)
  | built (number length : Term)
  deriving DecidableEq, Repr

/-- `fetch`, written for the kernel: it computes `Nat.beq` of two literals in one step, while the `if` of `fetch` goes through `Nat.decEq` and its proof. -/
def find : List (Nat × Instr × Nat) → Nat → Option (Instr × Nat)
  | [], _ => none
  | e :: rest, pc => bif Nat.beq e.1 pc then some e.2 else find rest pc

/-- The instruction at `pc`, for the executor; the model keeps `fetch`. The kernel asks for one in every step of every path, and it remembers what it has
    computed only for a term that comes again as it is written. Here `instrs` is the list of the program, and `n` is a literal, because the kernel evaluates
    what it matches on. So it goes through the list once for each position, and not once for each step. -/
def seek : Code → Nat → Option (Instr × Nat)
  | ⟨_, instrs, _, _⟩, 0 => find instrs 0
  | ⟨_, instrs, _, _⟩, n + 1 => find instrs (n + 1)

theorem find_eq (l : List (Nat × Instr × Nat)) (pc : Nat) : find l pc = fetch l pc := by
  induction l with
  | nil => rfl
  | cons e rest ih =>
    obtain ⟨o, i, n⟩ := e
    by_cases h : o = pc
    · subst h; simp [find, fetch]
    · have : Nat.beq o pc = false := beq_eq_false_iff_ne.mpr h
      simp [find, fetch, h, this, ih]

theorem seek_eq (c : Code) (pc : Nat) : seek c pc = fetch c.instrs pc := by
  cases pc <;> exact find_eq c.instrs _

def Loc.fixed : Loc → Bool
  | .arg _ | .static _ | .target _ => true
  | .field l _ | .len l | .over l _ | .rest l _ | .cut l _ => l.fixed
  | .entry a b | .plus a b | .minus a b => a.fixed && b.fixed
  | .lit _ => true
  | .item l q => q.isSome && l.fixed

/-- The term does not depend on the position. -/
def Term.fixed : Term → Bool
  | .lit _ | .arg _ | .tt | .ff | .same _ | .total _ | .number _ => true
  | .item l q => q.isSome && l.fixed
  | .index | .tally | .count _ _ | .every _ _ _ | .amount _ _ _ => false
  | .field l _ | .addr l | .len l => l.fixed
  | .entry l p => l.fixed && p.fixed
  | .wrap32 a | .wrap64 a | .uns32 a | .uns64 a | .dec a | .flag a | .not a | .div a _ | .mod a _ => a.fixed
  | .char a _ | .cap a | .written _ a => a.fixed
  | .ask _ a k => a.fixed && k.fixed
  | .join a la b lb => a.fixed && la.fixed && b.fixed && lb.fixed
  | .quot a b | .band a b | .add a b | .sub a b | .mul a b | .eq a b | .lt a b | .le a b | .iff a b | .and a b | .or a b => a.fixed && b.fixed
  | .ite a b c => a.fixed && b.fixed && c.fixed

def SVal.fixed : SVal → Bool
  | .i32 t | .i64 t | .big t => t.fixed
  | .null => true
  | .loc l => l.fixed
  | _ => false

/-- The value does not depend on the position. -/
def SVal.steady : SVal → Bool
  | .new _ | .code _ => true
  | v => v.fixed

inductive SObj where
  | inst (cls : Class) (fields : List (Nat × SVal))
  | delegate (target : SVal) (method : Nat)
  | comparer (target : SVal) (method : Nat)
  /-- An array (ADR-29). -/
  | items (elem : Kind) (entries : List SVal)
  /-- The array or the list that the loop of a query fills (ADR-75), while the query is asked for an entry. Of its entries nothing is known. -/
  | growing (list : Bool) (elem : Kind)
  /-- The same once it is complete: of the positions of `of`, those that meet its condition have left `gives` there, in their order. `size` is how many there are. -/
  | gathered (list : Bool) (elem : Kind) (of : Scan) (gives : SVal) (size : Term)
  deriving DecidableEq, Repr

/-- `news`: objects made during the run. `writes`: stores to objects from before, the latest first.
    `path`: what is known on this path. `reads`: fields of old objects used so far.
    `rule`: the comparison the run is about, for the calls that decide it. -/
structure SWorld where
  news : List SObj
  writes : List (Loc × Nat × SVal)
  statics : List (Nat × SVal)
  path : List (Term × Bool)
  reads : List (Loc × Nat)
  rule : Option Compared
  deriving Repr

/-- Nothing was made or changed on the way. -/
def SWorld.pure (w : SWorld) : Bool := w.news.isEmpty && w.writes.isEmpty && w.statics.isEmpty

def SVal.isJunk : SVal → Bool
  | .junk _ => true
  | _ => false

/-- A field whose value is not known (`SVal.junk`) does not say anything, at no position. -/
def SObj.steady : SObj → Bool
  | .inst _ fields => fields.all fun e => e.2.isJunk || e.2.steady
  | .delegate t _ | .comparer t _ => t.steady
  | .items _ vs => vs.all (·.steady)
  | .growing _ _ => false
  | .gathered _ _ s _ size => s.of.fixed && size.fixed

/-- No object from before was changed, and nothing depends on the position. -/
def SWorld.steady (w : SWorld) : Bool := w.writes.isEmpty && w.news.all (·.steady) && w.statics.all (·.2.steady)

structure SFrame where
  method : Method
  code : Code
  args : List SVal
  locals : List SVal
  stack : List SVal
  pc : Nat

/-! ### What the path says about a number (issue 171)

The kernel computes all of this again, at every condition the path does not state word for word. So it goes by `match` and by the comparisons of `Nat` the kernel
has built in, not by `if` and its decision procedures. -/

/-- `≤` of two integers, for the kernel. -/
def leInt : Int → Int → Bool
  | .ofNat m, .ofNat n => Nat.ble m n
  | .negSucc _, .ofNat _ => true
  | .ofNat _, .negSucc _ => false
  | .negSucc m, .negSucc n => Nat.ble n m

def eqInt : Int → Int → Bool
  | .ofNat m, .ofNat n => Nat.beq m n
  | .negSucc m, .negSucc n => Nat.beq m n
  | _, _ => false

/-- Whether both are the current position, or what the same scan has found. -/
def together : Option Nat → Option Nat → Bool
  | none, none => true
  | some m, some n => Nat.beq m n
  | _, _ => false

def Loc.alike : Loc → Loc → Bool
  | .arg i, .arg j | .static i, .static j | .target i, .target j => Nat.beq i j
  | .field l f, .field l' f' => bif Nat.beq f f' then l.alike l' else false
  | .len l, .len l' => l.alike l'
  | .item l q, .item l' q' => bif together q q' then l.alike l' else false
  | .entry a b, .entry a' b' | .plus a b, .plus a' b' | .minus a b, .minus a' b' => bif a.alike a' then b.alike b' else false
  | .over a k, .over a' k' | .rest a k, .rest a' k' | .cut a k, .cut a' k' => bif eqInt k k' then a.alike a' else false
  | .lit m, .lit n => eqInt m n
  | _, _ => false

/-- Whether two terms are written alike, for the kernel. -/
def Term.alike : Term → Term → Bool
  | .lit m, .lit n => eqInt m n
  | .arg i, .arg j => Nat.beq i j
  | .field l f, .field l' f' => bif Nat.beq f f' then l.alike l' else false
  | .addr l, .addr l' | .len l, .len l' => l.alike l'
  | .item l q, .item l' q' => bif together q q' then l.alike l' else false
  | .count l m, .count l' m' | .entry l m, .entry l' m' => bif l.alike l' then m.alike m' else false
  | .same n, .same m | .total n, .total m | .number n, .number m => Nat.beq n m
  | .every l a b, .every l' a' b' | .amount l a b, .amount l' a' b' => bif l.alike l' then bif a.alike a' then b.alike b' else false else false
  | .tally, .tally | .index, .index | .tt, .tt | .ff, .ff => true
  | .add a b, .add a' b' | .sub a b, .sub a' b' | .mul a b, .mul a' b' | .quot a b, .quot a' b' | .band a b, .band a' b'
  | .eq a b, .eq a' b' | .lt a b, .lt a' b' | .le a b, .le a' b' | .iff a b, .iff a' b' | .and a b, .and a' b' | .or a b, .or a' b' =>
    bif a.alike a' then b.alike b' else false
  | .div a k, .div a' k' | .mod a k, .mod a' k' => bif eqInt k k' then a.alike a' else false
  | .join a b c d, .join a' b' c' d' => bif a.alike a' then bif b.alike b' then bif c.alike c' then d.alike d' else false else false else false
  | .char a i, .char a' i' => bif Nat.beq i i' then a.alike a' else false
  | .cap a, .cap a' | .wrap32 a, .wrap32 a' | .wrap64 a, .wrap64 a' | .uns32 a, .uns32 a' | .uns64 a, .uns64 a' | .flag a, .flag a' | .not a, .not a' =>
    a.alike a'
  | .ite p a b, .ite p' a' b' => bif p.alike p' then bif a.alike a' then b.alike b' else false else false
  | _, _ => false

/-- What the path says word for word. -/
def lookup : List (Term × Bool) → Term → Option Bool
  | [], _ => none
  | (p, b) :: rest, q => bif p.alike q then some b else lookup rest q

/-- What is known about a number: not less than the one, not more than the other, and none of these. -/
structure Range where
  lo : Option Int
  hi : Option Int
  others : List Int
  deriving Repr, DecidableEq

def Range.any : Range := ⟨none, none, []⟩

def listed (n : Int) : List Int → Bool
  | [] => false
  | m :: rest => bif eqInt m n then true else listed n rest

def Range.above (r : Range) (n : Int) : Range := match r with
  | ⟨none, hi, no⟩ => ⟨some n, hi, no⟩
  | ⟨some m, hi, no⟩ => bif leInt n m then ⟨some m, hi, no⟩ else ⟨some n, hi, no⟩
def Range.below (r : Range) (n : Int) : Range := match r with
  | ⟨lo, none, no⟩ => ⟨lo, some n, no⟩
  | ⟨lo, some m, no⟩ => bif leInt m n then ⟨lo, some m, no⟩ else ⟨lo, some n, no⟩
/-- Without one number. At an end it moves the end. -/
def Range.except (r : Range) (n : Int) : Range := match r with
  | ⟨some l, h, no⟩ => bif eqInt l n then ⟨some (n + 1), h, no⟩ else match h with
    | some h => bif eqInt h n then ⟨some l, some (n - 1), no⟩ else ⟨some l, some h, n :: no⟩
    | none => ⟨some l, none, n :: no⟩
  | ⟨none, some h, no⟩ => bif eqInt h n then ⟨none, some (n - 1), no⟩ else ⟨none, some h, n :: no⟩
  | ⟨none, none, no⟩ => ⟨none, none, n :: no⟩

/-- What is known about `t` after a statement on the path. -/
def Range.after (t : Term) (r : Range) : Term → Bool → Range
  | .eq a (.lit n), true => bif t.alike a then ⟨some n, some n, []⟩ else r
  | .eq a (.lit n), false => bif t.alike a then r.except n else r
  | .eq (.lit n) a, true => bif t.alike a then ⟨some n, some n, []⟩ else r
  | .eq (.lit n) a, false => bif t.alike a then r.except n else r
  | .le a (.lit n), true => bif t.alike a then r.below n else r
  | .le a (.lit n), false => bif t.alike a then r.above (n + 1) else r
  | .le (.lit n) a, true => bif t.alike a then r.above n else r
  | .le (.lit n) a, false => bif t.alike a then r.below (n - 1) else r
  | .lt a (.lit n), true => bif t.alike a then r.below (n - 1) else r
  | .lt a (.lit n), false => bif t.alike a then r.above n else r
  | .lt (.lit n) a, true => bif t.alike a then r.above (n + 1) else r
  | .lt (.lit n) a, false => bif t.alike a then r.below n else r
  | _, _ => r

/-- The oldest statement first: a number that is not 0, not 1 and not 2 moves the end of `0 .. 3` step by step. What the older ones say is the same term
    as at the condition before, so the kernel remembers it and looks at each statement once. That is why `r` must not depend on the path. -/
def Range.along (t : Term) (r : Range) : List (Term × Bool) → Range
  | [] => r
  | (p, b) :: rest => match Range.along t r rest with
    | ⟨lo, hi, no⟩ => Range.after t ⟨lo, hi, no⟩ p b

def both (f : Int → Int → Int) : Option Int → Option Int → Option Int
  | some a, some b => some (f a b)
  | _, _ => none

/-- One of the two. -/
def Range.hull (r s : Range) : Range := match r, s with
  | ⟨l, h, _⟩, ⟨l', h', _⟩ => ⟨both (fun a b => bif leInt a b then a else b) l l', both (fun a b => bif leInt a b then b else a) h h', []⟩

/-- The range of the operand, if a word or a remainder from `lo` to `hi` has room for it. -/
def Range.kept (r : Range) (lo hi : Int) : Range := match r with
  | ⟨some l, some h, _⟩ => bif leInt lo l && leInt h hi then ⟨some l, some h, []⟩ else ⟨some lo, some hi, []⟩
  | _ => ⟨some lo, some hi, []⟩

/-- The first number from `n` on, in steps of `d`, that is none of `no`. -/
def beyond (d n : Int) (no : List Int) : List Int → Int
  | [] => n
  | _ :: rest => bif listed n no then beyond d (n + d) no rest else n

/-- Both: what the path says about the number, and what follows from its parts. -/
def Range.meet (r s : Range) : Range := match r, s with
  | ⟨l, h, no⟩, ⟨l', h', _⟩ =>
    ⟨match l, l' with
      | some l, some l' => bif leInt l' l then some l else some (beyond 1 l' no no)
      | none, some l' => some (beyond 1 l' no no)
      | l, none => l,
     match h, h' with
      | some h, some h' => bif leInt h h' then some h else some (beyond (-1) h' no no)
      | none, some h' => some (beyond (-1) h' no no)
      | h, none => h, no⟩

/-- Whether a number in this range is at most `n`. -/
def Range.atMost (r : Range) (n : Int) : Option Bool := match r with
  | ⟨lo, some h, _⟩ => bif leInt h n then some true else match lo with
    | some l => bif leInt l n then none else some false
    | none => none
  | ⟨some l, none, _⟩ => bif leInt l n then none else some false
  | _ => none

/-- Whether it is `n`. -/
def Range.is (r : Range) (n : Int) : Option Bool := match r with
  | ⟨some l, some h, no⟩ => bif leInt l n && leInt n h then (bif eqInt l h then some true else bif listed n no then some false else none) else some false
  | ⟨some l, none, no⟩ => bif leInt l n then (bif listed n no then some false else none) else some false
  | ⟨none, some h, no⟩ => bif leInt n h then (bif listed n no then some false else none) else some false
  | ⟨none, none, no⟩ => bif listed n no then some false else none

mutual
/-- What a term and the path say about a number. -/
def Term.range (path : List (Term × Bool)) : Term → Range
  | .lit n => ⟨some n, some n, []⟩
  | .add a b => (Range.along (.add a b) .any path).meet (match a.range path, b.range path with
    | ⟨l, h, _⟩, ⟨l', h', _⟩ => ⟨both (· + ·) l l', both (· + ·) h h', []⟩)
  | .sub a b => (Range.along (.sub a b) .any path).meet (match a.range path, b.range path with
    | ⟨l, h, _⟩, ⟨l', h', _⟩ => ⟨both (· - ·) l h', both (· - ·) h l', []⟩)
  | .mul a (.lit k) => (Range.along (.mul a (.lit k)) .any path).meet (bif leInt 0 k then (match a.range path with
      | ⟨l, h, _⟩ => ⟨l.map (· * k), h.map (· * k), []⟩) else .any)
  | .div a k => (Range.along (.div a k) .any path).meet (bif leInt 1 k then (match a.range path with
      | ⟨l, h, _⟩ => ⟨l.map (· / k), h.map (· / k), []⟩) else .any)
  | .mod a k => bif leInt 1 k then (Range.along (.mod a k) ⟨some 0, some (k - 1), []⟩ path).meet ((a.range path).kept 0 (k - 1))
      else Range.along (.mod a k) .any path
  | .uns32 a => (Range.along (.uns32 a) ⟨some 0, some 4294967295, []⟩ path).meet ((a.range path).kept 0 4294967295)
  | .uns64 a => (Range.along (.uns64 a) ⟨some 0, some 18446744073709551615, []⟩ path).meet ((a.range path).kept 0 18446744073709551615)
  | .wrap32 a => (Range.along (.wrap32 a) ⟨some (-2147483648), some 2147483647, []⟩ path).meet ((a.range path).kept (-2147483648) 2147483647)
  | .wrap64 a => (Range.along (.wrap64 a) ⟨some (-9223372036854775808), some 9223372036854775807, []⟩ path).meet
      ((a.range path).kept (-9223372036854775808) 9223372036854775807)
  | .ite p a b => match p.settled path with
    | some true => a.range path
    | some false => b.range path
    | none => (a.range path).hull (b.range path)
  | t => Range.along t (match t.bounds with
    | some (l, h) => ⟨some l, some h, []⟩
    | none => .any) path

/-- What the bounds say about a comparison with a constant. -/
def Term.settled (path : List (Term × Bool)) : Term → Option Bool
  | .tt => some true
  | .ff => some false
  | .eq a (.lit n) | .eq (.lit n) a => (a.range path).is n
  | .le a (.lit n) => (a.range path).atMost n
  | .le (.lit n) a => ((a.range path).atMost (n - 1)).map (!·)
  | .lt a (.lit n) => (a.range path).atMost (n - 1)
  | .lt (.lit n) a => ((a.range path).atMost n).map (!·)
  | _ => none
end

/-- What the path says about a condition: a comparison with a constant by the bounds of the number, everything else word for word. -/
def verdict (path : List (Term × Bool)) : Term → Option Bool
  | .eq a (.lit n) => (Term.eq a (.lit n)).settled path
  | .eq (.lit n) a => (Term.eq (.lit n) a).settled path
  | .le a (.lit n) => (Term.le a (.lit n)).settled path
  | .le (.lit n) a => (Term.le (.lit n) a).settled path
  | .lt a (.lit n) => (Term.lt a (.lit n)).settled path
  | .lt (.lit n) a => (Term.lt (.lit n) a).settled path
  | p => lookup path p

/-- Whether no other number of this range has the same remainder as `n` by `m`. -/
def Range.near (r : Range) (n m : Int) : Bool := match r with
  | ⟨some l, some h, _⟩ => leInt (n - m + 1) l && leInt (h + 1) (n + m)
  | _ => false

/-- The number behind an equation with a constant: `x - 5 = 2` is `x = 7`, also if the difference is cut to a word that has room for it. -/
def Term.solve (path : List (Term × Bool)) : Term → Int → Option (Term × Int)
  | .add a (.lit k), n => match a.solve path (n - k) with
    | some r => some r
    | none => some (a, n - k)
  | .sub a (.lit k), n => match a.solve path (n + k) with
    | some r => some r
    | none => some (a, n + k)
  | .uns32 a, n => bif leInt 0 n && leInt n 4294967295 && (a.range path).near n 4294967296 then (match a.solve path n with
    | some r => some r
    | none => some (a, n)) else none
  | .wrap32 a, n => bif leInt (-2147483648) n && leInt n 2147483647 && (a.range path).near n 4294967296 then (match a.solve path n with
    | some r => some r
    | none => some (a, n)) else none
  | .uns64 a, n => bif leInt 0 n && leInt n 18446744073709551615 && (a.range path).near n 18446744073709551616 then (match a.solve path n with
    | some r => some r
    | none => some (a, n)) else none
  | .wrap64 a, n => bif leInt (-9223372036854775808) n && leInt n 9223372036854775807 && (a.range path).near n 18446744073709551616 then (match a.solve path n with
    | some r => some r
    | none => some (a, n)) else none
  | _, _ => none

/-- Enters what follows from `p` having this truth value. -/
def learn (path : List (Term × Bool)) : Term → Bool → List (Term × Bool)
  | .not p, b => learn path p !b
  | .and p q, true => learn (learn path p true) q true
  | .or p q, false => learn (learn path p false) q false
  | .eq a (.lit n), b => match a.solve path n with
    | some (x, m) => (.eq x (.lit m), b) :: (.eq a (.lit n), b) :: path
    | none => (.eq a (.lit n), b) :: path
  | p, b => (p, b) :: path

def Term.mkIff : Term → Term → Term
  | .tt, q => q
  | p, .tt => p
  | .ff, q => q.mkNot
  | p, .ff => p.mkNot
  | p, q => .iff p q

/-- A statement without the parts that the path decides. -/
def Term.under (path : List (Term × Bool)) : Term → Term
  | .tt => .tt
  | .ff => .ff
  | .not p => (p.under path).mkNot
  | .and p q => (p.under path).mkAnd (q.under path)
  | .or p q => (p.under path).mkOr (q.under path)
  | .iff p q => (p.under path).mkIff (q.under path)
  | p => match verdict path p with
    | some true => .tt
    | some false => .ff
    | none => p

/-- What the path says about a condition with several parts. -/
def Term.decided (path : List (Term × Bool)) : Term → Option Bool
  | .tt => some true
  | .ff => some false
  | .not p => (p.decided path).map (!·)
  | .and p q => match p.decided path, q.decided path with
    | some false, _ | _, some false => some false
    | some true, some true => some true
    | _, _ => none
  | .or p q => match p.decided path, q.decided path with
    | some true, _ | _, some true => some true
    | some false, some false => some false
    | _, _ => none
  | p => verdict path p

/-- Goes on where the precondition holds. On a path that already excludes it nothing is left to show: a precondition that says of ten references
    that they are not null comes after a thousand ways in which some of them are. -/
def given (w : SWorld) (p : Term) (rest : Unit → VC) : VC := if p.decided w.path = some false then .done .tt else .assume p (rest ())

/-- What a comparison with a constant says about the other number, if it has this truth value: it is at least (`true`) or at most the constant. -/
def Term.limit : Term → Bool → Option (Term × Bool × Int)
  | .lt a (.lit n), true => some (a, false, n - 1)
  | .lt a (.lit n), false => some (a, true, n)
  | .le a (.lit n), true => some (a, false, n)
  | .le a (.lit n), false => some (a, true, n + 1)
  | .lt (.lit n) a, true => some (a, true, n + 1)
  | .lt (.lit n) a, false => some (a, false, n)
  | .le (.lit n) a, true => some (a, true, n)
  | .le (.lit n) a, false => some (a, false, n - 1)
  | _, _ => none

/-- Whether one limit of a number shows another one (`some true`) or excludes it. -/
def implies : Term × Bool × Int → Term × Bool × Int → Option Bool
  | (a, true, m), (b, true, n) => if n ≤ m && a == b then some true else none
  | (a, false, m), (b, false, n) => if m ≤ n && a == b then some true else none
  | (a, true, m), (b, false, n) => if n < m && a == b then some false else none
  | (a, false, m), (b, true, n) => if m < n && a == b then some false else none

/-- What the path says about a condition, also where it compares with another constant. -/
def Term.known (path : List (Term × Bool)) (p : Term) : Option Bool := match p.decided path with
  | some b => some b
  | none => (p.limit true).bind fun l => path.findSome? fun e => (e.1.limit e.2).bind (implies · l)

/-- A choice whose condition has one of the ways to write it, so that the code and the rule make the same choice in the same words. -/
def Term.choose (c a b : Term) : Term := match c with
  | .not (.le x y) => .ite (.lt y x) a b
  | .not (.lt x y) => .ite (.lt x y) b a
  | .not c => .ite c b a
  | .le x y => .ite (.lt y x) b a
  | c => .ite c a b

/-- The number without the choices that the path has made. -/
def Term.plain (path : List (Term × Bool)) : Term → Term
  | .ite c a b => match c.known path with
    | some true => a.plain path
    | some false => b.plain path
    | none => c.choose (a.plain path) (b.plain path)
  | .flag p => match p.known path with
    | some b => .lit (if b then 1 else 0)
    | none => p.choose (.lit 1) (.lit 0)
  | .add a b => (a.plain path).mkAdd (b.plain path)
  | .sub a b => .sub (a.plain path) (b.plain path)
  | .mul a b => .mul (a.plain path) (b.plain path)
  | .wrap32 a => (a.plain path).mkWrap32
  | .wrap64 a => (a.plain path).mkWrap64
  | t => t

/-- The least and the greatest value that the path allows for this number. -/
def leastAndMost (t : Term) : List (Term × Bool) → Option Int × Option Int
  | [] => (none, none)
  | e :: rest => match e.1.limit e.2 with
    | some (u, low, n) => if u = t then
        let (l, h) := leastAndMost t rest
        if low then (some (l.elim n (max n)), h) else (l, some (h.elim n (min n)))
      else leastAndMost t rest
    | none => leastAndMost t rest

/-- `Term.bounds`, where the path bounds what the term leaves open. -/
def Term.extent (path : List (Term × Bool)) (t : Term) : Option (Int × Int) := match t with
  | .add a b => match a.extent path, b.extent path with
    | some (lo, hi), some (lo', hi') => some (lo + lo', hi + hi')
    | _, _ => none
  | .sub a b => match a.extent path, b.extent path with
    | some (lo, hi), some (lo', hi') => some (lo - hi', hi - lo')
    | _, _ => none
  | .mul a (.lit k) => match a.extent path with
    | some (lo, hi) => if 0 ≤ k then some (lo * k, hi * k) else none
    | none => none
  | .div a k => match a.extent path with
    | some (lo, hi) => if 0 < k then some (lo / k, hi / k) else none
    | none => none
  | .ite _ a b => match a.extent path, b.extent path with
    | some (lo, hi), some (lo', hi') => some (min lo lo', max hi hi')
    | _, _ => none
  | t => match t.bounds with
    | some b => some b
    | none => match leastAndMost t path with
      | (some l, some h) => some (l, h)
      | _ => none

/-- Without the comparisons that the path and the terms themselves decide, whatever the unknowns are: a sum of many choices has a least and a greatest
    value (ADR-59). The second of two parts only counts where the first one does not hold. -/
def Term.settle (path : List (Term × Bool)) : Term → Term
  | .and p q => (p.settle path).mkAnd (q.settle path)
  | .or p q => (p.settle path).mkOr (q.settle (learn path p false))
  | .le a b =>
    let a := a.plain path
    let b := b.plain path
    match a.extent path, b.extent path with
    | some (_, h), some (l, _) => if h ≤ l then .tt else .le a b
    | _, _ => .le a b
  | .lt a b =>
    let a := a.plain path
    let b := b.plain path
    match a.extent path, b.extent path with
    | some (_, h), some (l, _) => if h < l then .tt else .lt a b
    | _, _ => .lt a b
  | .eq a b =>
    let a := a.plain path
    let b := b.plain path
    if a = b then .tt else .eq a b
  | p => if p.decided path = some true then .tt else p

/-- Without the paths on which nothing is left to show. What stands under `all` is about other positions, so it knows nothing of the path. -/
def VC.pruned (path : List (Term × Bool)) : VC → VC
  | .done p => .done (p.settle path)
  | .need p v => match p.settle path with
    | .tt => v.pruned (learn path p true)
    | q => .need q (v.pruned (learn path p true))
  | .assume p v => match v.pruned (learn path p true) with
    | .done .tt => .done .tt
    | v => .assume p v
  | .fork p a b => match a.pruned (learn path p true), b.pruned (learn path p false) with
    | .done .tt, .done .tt => .done .tt
    | .done .tt, b => .assume p.mkNot b
    | a, .done .tt => .assume p a
    | a, b => .fork p a b
  | .all b v => .all (b.pruned []) (v.pruned path)
  | v => v

def VC.prune (v : VC) : VC := v.pruned []

/-- Goes on with the truth value of `p`, on both paths if it is not known. -/
def branch (p : Term) (w : SWorld) (k : Bool → SWorld → VC) : VC :=
  match p with
  | .tt => k true w
  | .ff => k false w
  | .not q => match verdict w.path q with
    | some b => k (!b) w
    | none => .fork q (k false { w with path := learn w.path q true }) (k true { w with path := learn w.path q false })
  | p => match verdict w.path p with
    | some b => k b w
    | none => .fork p (k true { w with path := learn w.path p true }) (k false { w with path := learn w.path p false })

def need (p : Term) (rest : VC) : VC := if p = .tt then rest else .need p rest

/-! ## Values -/

def isNull (l : Loc) : Term := .eq (.addr l) (.lit (-1))

/-- The condition under which `brfalse` jumps. -/
def zeroTerm : SVal → Option Term
  | .i32 t | .i64 t => some (t.mkEq (.lit 0))
  | .null => some .tt
  | .new _ => some .ff
  | .loc l => some (isNull l)
  | .single _ | .double _ | .code _ | .size _ | .junk _ | .big _ | .place _ | .built _ _ => none

/-- Identity of references. -/
def sameTerm : SVal → SVal → Option Term
  | .null, .null => some .tt
  | .null, .loc l | .loc l, .null => some (isNull l)
  | .null, .new _ | .new _, .null | .loc _, .new _ | .new _, .loc _ => some .ff
  | .new m, .new n => some (if m = n then .tt else .ff)
  | .loc l, .loc l' => some (Term.mkEq (.addr l) (.addr l'))
  | _, _ => none

def orderTerm (c : Cil.Cond) (a b : Term) : Term :=
  match c with
  | .eq => a.mkEq b
  | .ne => (a.mkEq b).mkNot
  | .lt => a.mkLt b
  | .le => a.mkLe b
  | .gt => b.mkLt a
  | .ge => b.mkLe a

def compareTerm (c : Cil.Cond) : SVal → SVal → Option Term
  | .i32 a, .i32 b | .i64 a, .i64 b => some (orderTerm c a b)
  | a, b => match c with
    | .eq => sameTerm a b
    | .ne => (sameTerm a b).map Term.mkNot
    | _ => none

def orderUn (c : UCond) (a b : Term) : Term :=
  match c with
  | .lt => a.mkLt b
  | .le => a.mkLe b
  | .gt => b.mkLt a
  | .ge => b.mkLe a

def compareUnTerm (c : UCond) : SVal → SVal → Option Term
  | .i32 a, .i32 b => some (orderUn c a.mkUns32 b.mkUns32)
  | .i64 a, .i64 b => some (orderUn c a.mkUns64 b.mkUns64)
  | .loc l, .null => if c = .gt then some (.not (isNull l)) else none
  | .new _, .null => if c = .gt then some .tt else none
  | .null, .null => if c = .gt then some .ff else none
  | _, _ => none

def logic (op : Cil.BinOp) (p q : Term) : Option Term :=
  match op with
  | .and => some (p.mkAnd q)
  | .or => some (p.mkOr q)
  | .xor => some (Term.not (.iff p q))
  | _ => none

def bitTerm (op : Cil.BinOp) (a b : Term) : Option Term :=
  match op with
  | .and => some (a.mkBand b)
  | .or => some (a.mkBor b)
  | .xor => some (a.mkBxor b)
  | _ => none

/-- Two truth values stay truth values under `&`, `|` and `^`; every other operand is a number. -/
def flagTerm (op : Cil.BinOp) (a b : Term) : Option Term :=
  match a.asFlag, b.asFlag with
  | some p, some q => logic op p q
  | _, _ => none

def binopVC (op : Cil.BinOp) (a b : SVal) (k : SVal → VC) : VC :=
  match op, a, b with
  | .add, .i32 a, .i32 b => k (.i32 (a.mkAdd b).mkWrap32)
  | .add, .i64 a, .i64 b => k (.i64 (a.mkAdd b).mkWrap64)
  | .sub, .i32 a, .i32 b => k (.i32 (a.mkSub b).mkWrap32)
  | .sub, .i64 a, .i64 b => k (.i64 (a.mkSub b).mkWrap64)
  | .mul, .i32 a, .i32 b => k (.i32 (a.mkMul b).mkWrap32)
  | .mul, .i64 a, .i64 b => k (.i64 (a.mkMul b).mkWrap64)
  | .addOvf, .i32 a, .i32 b => need (a.mkAdd b).fits32 (k (.i32 (a.mkAdd b)))
  | .addOvf, .i64 a, .i64 b => need (a.mkAdd b).fits64 (k (.i64 (a.mkAdd b)))
  | .subOvf, .i32 a, .i32 b => need (a.mkSub b).fits32 (k (.i32 (a.mkSub b)))
  | .subOvf, .i64 a, .i64 b => need (a.mkSub b).fits64 (k (.i64 (a.mkSub b)))
  | .mulOvf, .i32 a, .i32 b => need (a.mkMul b).fits32 (k (.i32 (a.mkMul b)))
  | .mulOvf, .i64 a, .i64 b => need (a.mkMul b).fits64 (k (.i64 (a.mkMul b)))
  | .ceq, a, b => match compareTerm .eq a b with
    | some p => k (.i32 p.mkFlag)
    | none => .fail
  | .cgt, .i32 a, .i32 b | .cgt, .i64 a, .i64 b => k (.i32 (b.mkLt a).mkFlag)
  | .clt, .i32 a, .i32 b | .clt, .i64 a, .i64 b => k (.i32 (a.mkLt b).mkFlag)
  | op, .i32 a, .i32 b => match flagTerm op a b with
    | some r => k (.i32 r.mkFlag)
    | none => match bitTerm op a b with
      | some r => k (.i32 r)
      | none => .fail
  | op, .i64 a, .i64 b => match bitTerm op a b with
    | some r => k (.i64 r)
    | none => .fail
  | _, _, _ => .fail

/-! ### Integers of every width and sign -/

/-- A number on the stack: its width, and its signed reading. -/
def SVal.num : SVal → Option (Bool × Term)
  | .i32 t => some (false, t)
  | .i64 t => some (true, t)
  | _ => none

def Term.unsigned (wide : Bool) (t : Term) : Term := if wide then t.mkUns64 else t.mkUns32
def Term.low (wide : Bool) (t : Term) : SVal := if wide then .i64 t.mkWrap64 else .i32 t.mkWrap32
def Term.fits (wide : Bool) (t : Term) : Term := if wide then t.fits64 else t.fits32

/-- The condition under which the operation yields a value, and the exact value. -/
def numTerm (op : NumOp) (wide : Bool) (a b : Term) : Term × Term :=
  let ua := a.unsigned wide
  let ub := b.unsigned wide
  let within (t : Term) : Term × Term := ((Term.mkLe (.lit 0) t).mkAnd (Term.mkLt t (.lit (if wide then 18446744073709551616 else 4294967296))), t)
  match op with
  | .addOvfUn => within (ua.mkAdd ub)
  | .subOvfUn => within (ua.mkSub ub)
  | .mulOvfUn => within (ua.mkMul ub)
  | .div => ((b.mkEq (.lit 0)).mkNot.mkAnd ((a.mkQuot b).fits wide), a.mkQuot b)
  | .divUn => ((ub.mkEq (.lit 0)).mkNot, ua.mkQuot ub)
  | .rem => ((b.mkEq (.lit 0)).mkNot.mkAnd ((a.mkQuot b).fits wide), a.mkRem b)
  | .remUn => ((ub.mkEq (.lit 0)).mkNot, ua.mkRem ub)

def shiftTerm (op : Shift) (wide : Bool) (a : Term) (n : Nat) : Term :=
  match op with
  | .shl => a.mkMul (.lit (2 ^ n))
  | .shr => a.mkDiv (2 ^ n)
  | .shrUn => (a.unsigned wide).mkDiv (2 ^ n)

/-- Goes on for each amount from `n` on, `left` of them; every other amount fails. -/
def amountVC (t : Term) (n left : Nat) (w : SWorld) (k : Nat → SWorld → VC) : VC :=
  match left with
  | 0 => .fail
  | left + 1 => branch (t.mkEq (.lit n)) w fun b w => if b then k n w else amountVC t (n + 1) left w k

def convertTerm (to : NumTy) (wide : Bool) (a : Term) : Term := (if to = .u64 then a.unsigned wide else a).mkWrapTo to

/-- When a slot of this type can hold the value; `none` if it never can. -/
def acceptTerm : Kind → SVal → Option Term
  | .bool, .i32 t => some (match t.asFlag with
    | some _ => .tt
    | none => .or (.eq t (.lit 0)) (.eq t (.lit 1)))
  | .int32, .i32 _ => some .tt
  | .int64, .i64 _ => some .tt
  | .num t, .i32 u => if t.wide then none else some (if t.slot = NumTy.slot .i32 ∨ u.within t.slot.1 t.slot.2 then .tt else u.between t.slot)
  | .num t, .i64 _ => if t.wide then some .tt else none
  | .ref _, .null | .ref _, .loc _ | .ref _, .new _ => some .tt
  | .items _ _, .null | .items _ _, .loc _ | .items _ _, .new _ => some .tt
  | .single, .single _ | .double, .double _ => some .tt
  | .big, .big _ | .dec, .big _ => some .tt
  | .builder, .built _ _ => some .tt
  | _, _ => none

def acceptAllTerm : List Kind → List SVal → Option Term
  | [], [] => some .tt
  | k :: ks, v :: vs => match acceptTerm k v, acceptAllTerm ks vs with
    | some p, some q => some (p.mkAnd q)
    | _, _ => none
  | _, _ => none

def szero : Kind → SVal
  | .bool | .int32 => .i32 (.lit 0)
  | .int64 => .i64 (.lit 0)
  | .num t => if t.wide then .i64 (.lit 0) else .i32 (.lit 0)
  | .ref _ | .items _ _ => .null
  | .other => .code 0
  | .single => .single 0
  | .double => .double 0
  | .big | .dec => .big (.lit 0)
  | .builder => .built (.lit 0) (.lit 0)

/-- `Image.unset`. -/
def sunset (i : Image) (k : Kind) : SVal := if k.isStruct i.structs || k == .builder then .code 0 else szero k

/-! ### BigInteger (ADR-36) -/

/-- An operand of a comparison: a `long` with `isLong`, otherwise a `BigInteger`. -/
def SVal.operand (isLong : Bool) : SVal → Option Term
  | .i64 t => if isLong then some t else none
  | .big t => if isLong then none else some t
  | _ => none

/-- A sum of two `decimal`. -/
def sumVC (t : Term) (k : SVal → VC) : VC := need t.fitsDec (k (.big t.mkDec))

/-- The members of `BigInteger` compute exactly, so no term needs a range. -/
def bigVC (op : BigOp) (stack : List SVal) (k : SVal → List SVal → VC) : VC :=
  match op, stack with
  | .const n, s => k (.big (.lit n)) s
  | .ofInt false, .i32 a :: s | .ofInt true, .i64 a :: s => k (.big a) s
  | .toInt wide, .big a :: s => need (a.fits wide) (k (if wide then .i64 a else .i32 a) s)
  | .neg, .big a :: s => k (.big (Term.mkSub (.lit 0) a)) s
  | .add, .big b :: .big a :: s => k (.big (a.mkAdd b)) s
  | .sub, .big b :: .big a :: s => k (.big (a.mkSub b)) s
  | .mul, .big b :: .big a :: s => k (.big (a.mkMul b)) s
  | .compare c left right, b :: a :: s => match a.operand left, b.operand right with
    | some a, some b => k (.i32 (orderTerm c a b).mkFlag) s
    | _, _ => .fail
  | .is n, .big a :: s => k (.i32 (a.mkEq (.lit n)).mkFlag) s
  | .decConst n, s => k (.big (.lit n)) s
  | .decOf false, .i32 a :: s | .decNew false false, .i32 a :: s | .decOf true, .i64 a :: s | .decNew true false, .i64 a :: s => k (.big (a.mkMul (.lit Dec.one))) s
  | .decNew false true, .i32 a :: s => k (.big (a.mkUns32.mkMul (.lit Dec.one))) s
  | .decNew true true, .i64 a :: s => k (.big (a.mkUns64.mkMul (.lit Dec.one))) s
  | .decParts, .i32 (.lit scale) :: .i32 (.lit negative) :: .i32 (.lit hi) :: .i32 (.lit mid) :: .i32 (.lit lo) :: s =>
    if 0 ≤ scale ∧ scale ≤ 28 ∧ (negative = 0 ∨ negative = 1) then k (.big (.lit (Dec.ofParts lo mid hi negative scale))) s else .fail
  | .decNeg, .big a :: s => k (.big (Term.mkSub (.lit 0) a)) s
  | .decAdd, .big b :: .big a :: s => sumVC (a.mkAdd b) (k · s)
  | .decSub, .big b :: .big a :: s => sumVC (a.mkSub b) (k · s)
  | .decCompare c, .big b :: .big a :: s => k (.i32 (orderTerm c a b).mkFlag) s
  | _, _ => .fail

/-! ## Objects -/

section
variable (i : Image) (params : List Kind)

/-- The type of the entries of an array or a list from before the call, with `true` for a list. -/
def locItems : Loc → Option (Bool × Kind)
  | .arg n => match params[n]? with
    | some (.items l k) => some (l, k)
    | _ => none
  | .field _ f => match i.field f with
    | some ⟨_, _, .items l k⟩ => some (l, k)
    | _ => none
  | .static t => match assoc i.statics t with
    | some (.emptyArray k) => some (false, k)
    | _ => none
  | _ => none

/-- The declared class of a reference from before the call. -/
def locClass : Loc → Option Nat
  | .arg n => match params[n]? with
    | some (.ref c) => c
    | _ => none
  | .field l f => match i.field f with
    | some ⟨_, _, .ref c⟩ => c
    | some _ => none
    | none => match entryOf f, locItems i params l with
      | some _, some (_, .ref c) => c
      | _, _ => none
  | .static t => match assoc i.statics t with
    | some (.instance c) => some c
    | _ => none
  | .target _ => none
  | .item l _ | .entry l _ => match locItems i params l with
    | some (_, .ref c) => c
    | _ => none
  | _ => none

/-- The same field of the same object has one value. -/
def congruence (reads : List (Loc × Nat)) (l : Loc) (f : Nat) (x : Loc → Term) : Term :=
  match reads with
  | [] => .tt
  | (l', f') :: rest =>
    if f' = f ∧ l' ≠ l then ((Term.eq (.addr l) (.addr l')).mkNot.mkOr (.eq (x l) (x l'))).mkAnd (congruence rest l f x)
    else congruence rest l f x

/-- What the first read of this field on the path says; every later one says the same. -/
def firstRead (w : SWorld) (l : Loc) (f : Nat) (p : Term) (rest : VC) : VC :=
  if w.reads.contains (l, f) then rest else .assume p rest

/-- The value a field had before the call. -/
def readBase (l : Loc) (f : Field) (w : SWorld) (k : SVal → SWorld → VC) : VC :=
  let first := w.reads.contains (l, f.token)
  let w' := if first then w else { w with reads := (l, f.token) :: w.reads }
  -- The type of a number is what the bounds of everything computed from it start with.
  let typed (p : Term) : SWorld := if first then w else { w with reads := (l, f.token) :: w.reads, path := learn w.path p true }
  let same := congruence w.reads l f.token
  let knows := firstRead w l f.token
  match f.kind with
  | .bool => knows (same (.field · f.token)) (knows (.and (.le (.lit 0) (.field l f.token)) (.le (.field l f.token) (.lit 1)))
      (k (.i32 (.flag (.eq (.field l f.token) (.lit 1)))) w'))
  | .int32 => knows (same (.field · f.token)) (knows (Term.fits32 (.field l f.token)) (k (.i32 (.field l f.token)) (typed (Term.fits32 (.field l f.token)))))
  | .int64 => knows (same (.field · f.token)) (knows (Term.fits64 (.field l f.token)) (k (.i64 (.field l f.token)) (typed (Term.fits64 (.field l f.token)))))
  | .num t => knows (same (.field · f.token)) (knows (Term.between (.field l f.token) t.slot)
      (k (if t.wide then .i64 (.field l f.token) else .i32 (.field l f.token)) (typed (Term.between (.field l f.token) t.slot))))
  | .ref _ | .items _ _ => knows (same fun l => .addr (.field l f.token)) (knows (.le (.lit (-1)) (.addr (.field l f.token))) (k (.loc (.field l f.token)) w'))
  | .single | .double | .other | .builder => .fail
  | .big | .dec => .assume (same (.field · f.token)) (k (.big (.field l f.token)) w')

/-- The value after these stores. -/
def readOld (l : Loc) (f : Field) (writes : List (Loc × Nat × SVal)) (w : SWorld) (k : SVal → SWorld → VC) : VC :=
  match writes with
  | [] => readBase l f w k
  | (l', f', v) :: rest =>
    if f' = f.token then
      if l' = l then k v w
      else branch (.eq (.addr l') (.addr l)) w fun b w => if b then k v w else readOld l f rest w k
    else readOld l f rest w k

/-- The object of a reference from before the call is of this class; `Term.field` with the token of a class, see `Env.slot`. -/
def ofClass (l : Loc) (cls : Nat) : Term := .eq (.field l cls) (.lit 1)

/-- The class of the reference `l`, declared as `c`, has the fields of `owner`: by its declaration, or because the run has tested it. -/
def hasFieldsOf (w : SWorld) (l : Loc) (c : Class) (owner : Nat) : Bool :=
  c.bases.contains owner || ((i.field owner).isNone && lookup w.path (ofClass l owner) == some true)

/-- `isinst`: the reference itself if the object is of this class, otherwise null. -/
def isinstVC (v : SVal) (cls : Nat) (w : SWorld) (k : SVal → SWorld → VC) : VC :=
  match v with
  | .null => k .null w
  | .new n => match w.news[n]? with
    | some (.inst c _) => k (if c.bases.contains cls then .new n else .null) w
    | some (.items _ _) | some (.gathered _ _ _ _ _) => k .null w
    | _ => .fail
  | .loc l => if (locItems i params l).isSome then k .null w else match (locClass i params l).bind i.cls with
    | some c => if c.bases.contains cls then k (.loc l) w
      else if (i.field cls).isNone then
        branch (isNull l) w fun b w => if b then k .null w else
          branch (ofClass l cls) w fun b w => k (if b then .loc l else .null) w
      else .fail
    | none => .fail
  | _ => .fail

/-- `castclass`: what `isinst` leaves, and it is null only for a null reference. -/
def castVC (v : SVal) (cls : Nat) (w : SWorld) (k : SVal → SWorld → VC) : VC :=
  isinstVC i params v cls w fun u w => match u, v with
    | .null, .null => k .null w
    | .null, .loc l => need (isNull l) (k .null w)
    | .null, _ => .fail
    | u, _ => k u w

/-- Reads a field, before the call with `old`; goes on with `none` for a null reference. -/
def loadVC (v : SVal) (f : Nat) (old : Bool) (w : SWorld) (k : Option SVal → SWorld → VC) : VC :=
  match i.field f with
  | none => .fail
  | some fd => match v with
    | .null => k none w
    | .new n => if old then .fail else match w.news[n]? with
      | some (.inst c fields) => if c.bases.contains fd.owner ∧ ((assoc fields f).getD (szero fd.kind)).isJunk = false then k (some ((assoc fields f).getD (szero fd.kind))) w else .fail
      | _ => .fail
    | .loc l => match (locClass i params l).bind i.cls with
      | some c => if hasFieldsOf i w l c fd.owner then
          branch (isNull l) w fun b w => if b then k none w else readOld l fd (if old then [] else w.writes) w fun v w => k (some v) w
        else .fail
      | none => .fail
    | _ => .fail

def storeVC (target : SVal) (f : Nat) (v : SVal) (w : SWorld) (k : SWorld → VC) : VC :=
  match i.field f with
  | none => .fail
  | some fd => match acceptTerm fd.kind v with
    | none => .fail
    | some ok => need ok (match target with
      | .new n => match w.news[n]? with
        | some (.inst c fields) => if c.bases.contains fd.owner then k { w with news := w.news.set n (.inst c ((f, v) :: fields)) } else .fail
        | _ => .fail
      | .loc l => match (locClass i params l).bind i.cls with
        | some c => if hasFieldsOf i w l c fd.owner then
            branch (isNull l) w fun b w => if b then .fail else k { w with writes := (l, f, v) :: w.writes }
          else .fail
        | none => .fail
      | _ => .fail)

/-! ## Texts (ADR-31) -/

/-- `Texts.joined` on terms: the number and the length. That a text can be null or empty makes no path; the number stays one term, and `sel_joins` says what it is. -/
def joinTerm (a b : Term × Term) : Term × Term :=
  if a.2 = .lit 0 then b else (.join a.1 a.2 b.1 b.2, (a.2.mkAdd b.2).mkCap)

/-- `decimal` on terms: the number and the length. -/
def writtenTerm : Term → Term × Term
  | .lit n => (.lit (decimal (.ofInt 64 n)).1, .lit (decimal (.ofInt 64 n)).2.toInt)
  | a => (.add (.add (.mul (.written false a) (.lit 1208925819614629174706176)) (.lit 18446744073709551616)) a.mkUns64, .written true a)

/-- The number whose text a call asks for, as `written`. -/
def writtenOf (wide : Bool) : SVal → Option Term
  | .i32 a => if wide then none else some a
  | .i64 a => if wide then some a else none
  | _ => none

/-- `Texts.at` on terms. -/
def characterTerm (number : Term) (index : Nat) : Term := if index = 0 then (number.mkDiv 1208925819614629174706176).mkMod 65536 else .char number index

/-- What the first reading of a string from before the call says about its two fields. For null both terms are 0, see `Env.slot`; only that of the length counts then. -/
def textKnown (w : SWorld) (l : Loc) (number length : Nat) (rest : VC) : VC :=
  if w.reads.contains (l, number) ∧ w.reads.contains (l, length) then rest else
    .assume (congruence w.reads l number (.field · number)) (.assume (congruence w.reads l length (.field · length))
      (.assume (Term.fits32 (.field l length)) (.assume (.or (.not (isNull l)) (.eq (.field l length) (.lit 0))) rest)))

/-- The world after `textKnown`; a string that was read before is not entered again, as every entry is one more question for each later object. -/
def SWorld.withText (w : SWorld) (l : Loc) (number length : Nat) : SWorld :=
  if w.reads.contains (l, number) ∧ w.reads.contains (l, length) then w else { w with reads := (l, number) :: (l, length) :: w.reads }

/-- `Image.textOf`. The two fields of a string from before the call are read without a path of its own for null, and always yield the same terms. -/
def textVC (v : SVal) (old : Bool) (w : SWorld) (k : Term × Term → SWorld → VC) : VC :=
  match v, i.textFields with
  | .null, _ => k (.lit 0, .lit 0) w
  | .new n, some (number, length) => match i.field number, i.field length, w.news[n]? with
    | some nf, some lf, some (.inst c fields) =>
      if old = false ∧ c.bases.contains nf.owner = true ∧ c.bases.contains lf.owner = true then
        match (assoc fields number).getD (szero nf.kind), (assoc fields length).getD (szero lf.kind) with
        | .big n, .i32 l => k (n, l.mkBand (.lit 2147483647)) w
        | _, _ => .fail
      else .fail
    | _, _, _ => .fail
  | .loc l, some (number, length) => match i.field number, i.field length, (locClass i params l).bind i.cls with
    | some nf, some lf, some c =>
      if c.bases.contains nf.owner = true ∧ c.bases.contains lf.owner = true ∧ nf.kind = .big ∧ lf.kind = .int32 ∧ w.writes.all (fun e => e.2.1 != number && e.2.1 != length) = true then
        textKnown w l number length (k (.field l number, Term.mkBand (.field l length) (.lit 2147483647)) (w.withText l number length))
      else .fail
    | _, _, _ => .fail
  | _, _ => .fail

/-- Joins these values from left to right, behind the texts joined so far. -/
def textsVC (sofar : Term × Term) : List SVal → SWorld → (Term × Term → SWorld → VC) → VC
  | [], w, k => k sofar w
  | v :: vs, w, k => textVC i params v false w fun t w => textsVC (joinTerm sofar t) vs w k

/-- `BuilderOp.asks` for two constants. -/
def asksFor : Term → Term → Bool
  | .lit length, .lit holes => decide ((0 ≤ length ∧ length ≤ 65535) ∧ 0 ≤ holes ∧ holes ≤ 65535)
  | _, _ => false

/-- `BuilderOp.run`: goes on with the local variables, the stack, and the text that was finished. -/
def builderVC (op : BuilderOp) (locals stack : List SVal) (w : SWorld) (k : List SVal → List SVal → Option (Term × Term) → SWorld → VC) : VC :=
  let append (v : SVal) (n : Nat) (s : List SVal) : VC := match locals[n]? with
    | some (.built number length) => textVC i params v false w fun t w => let t := joinTerm (number, length) t
        k (locals.set n (.built t.1 t.2)) s none w
    | _ => .fail
  match op, stack with
  | .start, .i32 holes :: .i32 length :: .place n :: s => if asksFor length holes then k (locals.set n (.built (.lit 0) (.lit 0))) s none w else .fail
  -- C# hands on only literals here, and each of them is an object of this run.
  | .literal, .new v :: .place n :: s => append (.new v) n s
  | .part, v :: .place n :: s => append v n s
  | .finish, .place n :: s => match locals[n]? with
    | some (.built number length) => k (locals.set n (.code 0)) s (some (number, length)) w
    | _ => .fail
  | _, _ => .fail

/-! ### Keys (ADR-62) -/

/-- `Image.keyOf`: the number of the key, or nothing for null. -/
def keyValueVC (v : SVal) (old : Bool) (w : SWorld) (k : Option Term → SWorld → VC) : VC :=
  match v with
  | .i32 t | .i64 t => k (some t) w
  | .null => k none w
  | .new n => textVC i params (.new n) old w fun t w => k (some t.1) w
  | .loc l => branch (isNull l) w fun b w => if b then k none w else textVC i params (.loc l) old w fun t w => k (some t.1) w
  | _ => .fail

/-- The value of a dictionary in the variable `TryGetValue` writes to: 0 where the key is missing. -/
def keptTerm (l : Loc) (key : Term) : Kind → Option SVal
  | .int32 => some (.i32 (.ite (.eq (.ask 0 (.addr l) key) (.lit 0)) (.lit 0) (.wrap32 (.ask 1 (.addr l) key))))
  | .int64 => some (.i64 (.ite (.eq (.ask 0 (.addr l) key) (.lit 0)) (.lit 0) (.ask 1 (.addr l) key)))
  | _ => none

/-! ### Arrays (ADR-29) -/

/-- `Array.MaxLength`. -/
def lengthTerm (l : Loc) : Term := .and (.le (.lit 0) (.len l)) (.le (.len l) (.lit 0x7FFFFFC7))

/-- One step of a place, before the call with `old`: a field, or the length or an entry of an array or a list. Goes on with `none` where there is none. One from
    before the call is never changed. -/
def stepVC (v : SVal) (f : Nat) (old : Bool) (w : SWorld) (k : Option SVal → SWorld → VC) : VC :=
  match v with
  | .new n => match w.news[n]? with
    | some (.items _ vs) => if old then .fail else if f = lengthStep then k (some (.i32 (.lit vs.length))) w else k ((entryOf f).bind (vs[·]?)) w
    | some (.gathered _ _ _ _ size) => if old = false ∧ f = lengthStep then k (some (.i32 size)) w else .fail
    | _ => loadVC i params v f old w k
  | .loc l => match locItems i params l with
    | some (_, elem) => branch (isNull l) w fun b w => if b then k none w else .assume (lengthTerm l)
        (if f = lengthStep then k (some (.i32 (.len l))) w else match entryOf f with
          | some n => if (i.field f).isSome then .fail else branch (Term.mkLt (.lit n) (.len l)) w fun b w => if b then readBase l ⟨f, 0, elem⟩ w fun v w => k (some v) w else k none w
          | none => k none w)
    | _ => loadVC i params v f old w k
  | .null => k none w
  | _ => loadVC i params v f old w k

/-- Whether an array of these entries takes the reference, see `takes`. -/
def takesRef (w : SWorld) (v : SVal) : Kind → Bool
  | .ref c => match v, c with
    | .null, _ => true
    | .new n, some c => match w.news[n]? with
      | some (.inst cls _) => cls.bases.contains c
      | _ => false
    | .loc l, some c => match (locClass i params l).bind i.cls with
      | some cls => hasFieldsOf i w l cls c
      | none => false
    | _, _ => false
  | _ => false

/-- Stores into an array of the run, at a constant index. Any other store fails: an array from before the call can be one the caller sees. -/
def storeEntryVC (target : SVal) (index : Int) (fits : Kind → Bool) (v : SVal) (w : SWorld) (k : SWorld → VC) : VC :=
  match target with
  | .new n => match w.news[n]? with
    | some (.items elem vs) => if 0 ≤ index ∧ index.toNat < vs.length ∧ fits elem = true then match acceptTerm elem v with
        | some ok => need ok (k { w with news := w.news.set n (.items elem (vs.set index.toNat v)) })
        | none => .fail
      else .fail
    | _ => .fail
  | _ => .fail

/-! ## Instructions -/

def spop (n : Nat) (stack : List SVal) : Option (List SVal × List SVal) :=
  if n ≤ stack.length then some ((stack.take n).reverse, stack.drop n) else none

variable (p : Program)

def enterVC (t : Nat) (args : List SVal) (k : SFrame → VC) : VC :=
  match p.image.method t, assoc p.codes t with
  | some m, some c => match acceptAllTerm m.params args with
    | some ok => need ok (k ⟨m, c, args, m.locals.map (sunset p.image), [], 0⟩)
    | none => .fail
  | _, _ => .fail

/-- The method a virtual call on this object runs. -/
def dispatchTo (m : Method) (w : SWorld) (this : SVal) : Option Nat :=
  if m.isVirtual then
    match this with
    | .new n => match w.news[n]? with
      | some (.inst c _) => p.image.target c.token m.token
      | _ => none
    | .loc l => match (locClass p.image params l).bind p.image.cls with
      | some c => if c.isSealed then p.image.target c.token m.token else none
      | none => none
    | _ => none
  else some m.token

/-- Goes on for an object, fails for null. -/
def nonNull (v : SVal) (w : SWorld) (k : SWorld → VC) : VC :=
  match v with
  | .new _ => k w
  | .loc l => branch (isNull l) w fun b w => if b then .fail else k w
  | _ => .fail

/-- The method and the object of a delegate that is not null. -/
def delegateOf (w : SWorld) : SVal → Option (Nat × Option SVal)
  | .new n => match w.news[n]? with
    | some (.delegate .null m) => some (m, none)
    | some (.delegate (.new o) m) => some (m, some (.new o))
    | some (.delegate (.loc l) m) => some (m, some (.loc l))
    | _ => none
  | .loc (.static t) => match assoc p.image.statics t with
    | some (.cache m bound) => some (m, if bound then some (.loc (.target t)) else none)
    | _ => none
  | _ => none

/-- Tests one target of a `switch` after the other. -/
def switchVC (t : Term) (n : Nat) (targets : List Nat) (next : Nat) (w : SWorld) (k : Nat → SWorld → VC) : VC :=
  match targets with
  | [] => k next w
  | target :: rest => branch (t.mkEq (.lit n)) w fun b w => if b then k target w else switchVC t (n + 1) rest next w k

/-- The entry at the current position, or where a scan has found one, with what its type says about it. -/
def itemValue (l : Loc) (k : Kind) (q : Option Nat := none) : Option (SVal × Term) := match k with
  | .int32 => some (.i32 (.item l q), Term.fits32 (.item l q))
  | .int64 => some (.i64 (.item l q), Term.fits64 (.item l q))
  | .ref _ => some (.loc (.item l q), .le (.lit (-1)) (.addr (.item l q)))
  | _ => none

/-- The number as a position, if it is computed from the start by sums, differences and divisions. -/
def Term.position : Term → Option Loc
  | .lit n => some (.lit n)
  | .arg i => some (.arg i)
  | .field l f => some (.field l f)
  | .len l => some (.len l)
  | .entry l p => some (.entry l p)
  | .add a b => match a.position, b.position with
    | some a, some b => some (.plus a b)
    | _, _ => none
  | .sub a b => match a.position, b.position with
    | some a, some b => some (.minus a b)
    | _, _ => none
  | .div a k => a.position.map (.over · k)
  | .mod a k => a.position.map (.rest · k)
  | .uns32 a => a.position.map (.rest · 4294967296)
  | .uns64 a => a.position.map (.rest · 18446744073709551616)
  | .wrap32 a => a.position.map fun a => .minus (.rest (.plus a (.lit 2147483648)) 4294967296) (.lit 2147483648)
  | .wrap64 a => a.position.map fun a => .minus (.rest (.plus a (.lit 9223372036854775808)) 18446744073709551616) (.lit 9223372036854775808)
  -- What `Term.mkQuot` makes of a division by a positive constant: the middle of a range.
  | .ite (.le (.lit 0) b) (.div a k) c => if b = a ∧ c = .sub (.lit 0) (.div (.sub (.lit 0) a) k) then a.position.map (.cut · k) else none
  | _ => none

/-- The entry at a position, with what its type says about it. -/
def entryValue (l at_ : Loc) : Kind → Option (SVal × Term)
  | .bool => some (.i32 (.flag (.eq (.entry l at_) (.lit 1))), .and (.le (.lit 0) (.entry l at_)) (.le (.entry l at_) (.lit 1)))
  | .int32 => some (.i32 (.entry l at_), Term.fits32 (.entry l at_))
  | .int64 => some (.i64 (.entry l at_), Term.fits64 (.entry l at_))
  | .num t => some (if t.wide then .i64 (.entry l at_) else .i32 (.entry l at_), Term.between (.entry l at_) t.slot)
  | .ref _ | .items _ _ => some (.loc (.entry l at_), .le (.lit (-1)) (.addr (.entry l at_)))
  | .big | .dec => some (.big (.entry l at_), .tt)
  | _ => none

/-- Reads the entry of an array or a list from before the call at a position that is no constant. What is shown is that there is one. -/
def atVC (list : Bool) (k : Kind) (number : Term) (l : Loc) (w : SWorld) (goOn : SVal → SWorld → VC) : VC :=
  match locItems p.image params l, number.position with
  | some (l', elem), some at_ => match entryValue l at_ elem with
    | some (v, known) => match (if l' = list ∧ k.size = elem.size then acceptTerm k v else none) with
      | some ok => nonNull (.loc l) w fun w => .assume (lengthTerm l) (need ((Term.mkLe (.lit 0) number).mkAnd (number.mkLt (.len l)))
          (.assume known (need ok (goOn v { w with path := learn w.path known true }))))
      | none => .fail
    | none => .fail
  | _, _ => .fail

/-- Reads the entry of an array or a list at a constant index. The run itself makes no list. -/
def entryVC (list : Bool) (k : Kind) (index : Int) (v : SVal) (w : SWorld) (goOn : SVal → SWorld → VC) : VC :=
  let goOn (elem : Kind) (v : SVal) (w : SWorld) : VC := match acceptTerm k v with
    | some ok => if k.size = elem.size then need ok (goOn v w) else .fail
    | none => .fail
  if 0 ≤ index ∧ index < 256 then match v with
    | .new n => match w.news[n]? with
      | some (.items elem vs) => match (if list then none else vs[index.toNat]?) with
        | some v => goOn elem v w
        | none => .fail
      | _ => .fail
    | .loc l => match locItems p.image params l with
      | some (l', elem) => if l' ≠ list ∨ (p.image.field (entryStep index.toNat)).isSome then .fail else nonNull v w fun w => .assume (lengthTerm l)
          (.need (.lt (.lit index) (.len l)) (readBase l ⟨entryStep index.toNat, 0, elem⟩ w (goOn elem)))
      | _ => .fail
    | _ => .fail
  else .fail

/-- Reads an entry. Where a rule compares two lists as a whole, the index has to be the current position of the loop: with constants the first passes of the
    loop would be followed one by one. -/
def elementVC (list : Bool) (k : Kind) (stack : List SVal) (w : SWorld) (goOn : SVal → List SVal → SWorld → VC) : VC :=
  match stack with
  | .i32 .index :: .loc l :: s => match locItems p.image params l with
    | some (l', e) => match itemValue l e with
      | some (v, known) => match (if l' = list ∧ k.size = e.size then acceptTerm k v else none) with
        | some .tt => nonNull (.loc l) w fun w => .need (.lt .index (.len l)) (.assume known (goOn v s w))
        | _ => .fail
      | none => .fail
    | none => .fail
  | .i32 (.lit n) :: v :: s => if list = true ∧ w.rule.isSome = true then .fail else entryVC params p list k n v w fun v w => goOn v s w
  | .i32 t :: .loc l :: s => if w.rule.isSome = true then .fail else atVC params p list k t l w fun v w => goOn v s w
  | _ => .fail

/-- The value along these fields, `none` if a reference on the way is null. -/
def derefVC (old : Bool) : SVal → List Nat → SWorld → (Option SVal → SWorld → VC) → VC
  | v, [], w, k => k (some v) w
  | v, f :: fs, w, k => stepVC p.image params v f old w fun r w => match r with
    | some v => derefVC old v fs w k
    | none => k none w

def placeVC (args : List SVal) (result : Option SVal) (q : Place) (w : SWorld) (k : Option SVal → SWorld → VC) : VC :=
  match (match q.root with | .arg n => args[n]? | .result => result) with
  | some start => match q.old, start with
    | true, .new _ => .fail
    | _, _ => derefVC params p q.old start q.fields w k
  | none => k none w

def valueTerm : Ty → SVal → Option Term
  | .bool, .i32 t => t.asFlag
  | .int32, .i32 t => some t
  | .int64, .i64 t => some t
  | .uint32, .i32 t => some t.mkUns32
  | .uint64, .i64 t => some t.mkUns64
  | .big, .big t => some t
  | _, _ => none

/-- `Joined.read`. -/
def joinedVC (args : List SVal) (result : Option SVal) : Joined → SWorld → (Option (Term × Term) → SWorld → VC) → VC
  | .place q, w, k => placeVC params p args result q w fun v w => match v with
    | none => k none w
    | some v => textVC p.image params v q.old w fun t w => k (some t) w
  | .literal n l, w, k => k (some (.lit n, .lit (l &&& 0x7FFFFFFF).toInt)) w
  | .join a b, w, k => joinedVC args result a w fun x w => joinedVC args result b w fun y w => k (match x, y with
    | some x, some y => some (joinTerm x y)
    | _, _ => none) w
  | .decimal q, w, k => placeVC params p args result q w fun v w => match v with
    | none => k none w
    | some (.i32 a) | some (.i64 a) => k (some (writtenTerm a)) w
    | _ => .fail

/-- The number or the length of a string. A string from before the call that may be null makes no path: the value is there under the condition that it is not null (ADR-28). -/
def ofTextVC (v : SVal) (f : Nat) (old : Bool) (ty : Ty) (w : SWorld) (k : Ty × Option (Term × Term) → SWorld → VC) : VC :=
  match v, p.image.textFields with
  | .loc l, some (number, length) => match p.image.field number, p.image.field length, (locClass p.image params l).bind p.image.cls with
    | some nf, some lf, some c =>
      if ((f = number ∧ ty = .big) ∨ (f = length ∧ ty = .int32)) ∧ lookup w.path (isNull l) = none ∧ c.bases.contains nf.owner = true ∧ c.bases.contains lf.owner = true ∧ nf.kind = .big ∧ lf.kind = .int32 ∧
          w.writes.all (fun e => e.2.1 != number && e.2.1 != length) = true then
        textKnown w l number length (k (ty, some (.not (isNull l), .field l f)) (w.withText l number length))
      else plain
    | _, _, _ => plain
  | _, _ => plain
where
  plain : VC := stepVC p.image params v f old w fun r w => match r with
    | none => k (ty, none) w
    | some v => match valueTerm ty v with
      | some t => k (ty, some (.tt, t)) w
      | none => .fail

def keyVC (args : List SVal) (result : Option SVal) (key : Key) (w : SWorld) (k : Option Term → SWorld → VC) : VC :=
  match key with
  | .place q => placeVC params p args result q w fun v w => match v with
    | none => k none w
    | some v => keyValueVC p.image params v q.old w k
  | .literal n => k (some (.lit n)) w

/-- What is read of the answer about this key: its condition and its value. -/
def askedTerm (l : Loc) (key : Term) : Ty → Option (Term × Term)
  | .bool => some (.tt, .not (.eq (.ask 0 (.addr l) key) (.lit 0)))
  | .int32 => some (.not (.eq (.ask 0 (.addr l) key) (.lit 0)), .wrap32 (.ask 1 (.addr l) key))
  | .int64 => some (.not (.eq (.ask 0 (.addr l) key) (.lit 0)), .ask 1 (.addr l) key)
  | _ => none

def askedVC (args : List SVal) (result : Option SVal) (w : SWorld) (k : Ty × Option (Term × Term) → SWorld → VC) (q : Place) (key : Key) (ty : Ty) : VC :=
  placeVC params p args result q w fun v w => match v with
    | none | some .null => k (ty, none) w
    | some (.loc l) => branch (isNull l) w fun b w => if b then k (ty, none) w else keyVC params p args result key w fun t w => match t with
      | none => k (ty, none) w
      | some t => match askedTerm l t ty with
        | some a => k (ty, some a) w
        | none => .fail
    | some _ => .fail

/-- The step to the entry at a position that is a constant here. -/
def constantStep : Term → Option Nat
  | .lit n => if 0 ≤ n ∧ n < 256 then some (entryStep n.toNat) else none
  | _ => none

/-- The entry at a computed position, `none` if there is none. One that is constant here, such as that of a variable before its loop, is read as `a[0]` is. -/
def chosenVC (old : Bool) (v n : SVal) (w : SWorld) (k : Option SVal → SWorld → VC) : VC :=
  match v, n with
  | .null, .i32 _ => k none w
  | .loc l, .i32 t => match locItems p.image params l, t.position, constantStep t with
    | some _, _, some f => stepVC p.image params (.loc l) f old w k
    | some (_, elem), some at_, none => match entryValue l at_ elem with
      | some (v, known) => branch (isNull l) w fun b w => if b then k none w else .assume (lengthTerm l)
          (branch (Term.mkLe (.lit 0) t) w fun b w => if b then branch (t.mkLt (.len l)) w fun b w =>
              if b then .assume known (k (some v) { w with path := learn w.path known true }) else k none w
            else k none w)
      | none => .fail
    | _, _, _ => .fail
  | .new m, .i32 (.lit n) => match w.news[m]? with
    | some (.items _ vs) => if old then .fail else k (if n < 0 then none else vs[n.toNat]?) w
    | _ => .fail
  | _, _ => .fail

/-- Where the paths of a short condition were joined, a variable is a choice between two terms. A position is one of them, so the paths part again. -/
def eitherVC (t : Term) (w : SWorld) (k : Term → SWorld → VC) : VC :=
  match t with
  | .ite p a b => if (Term.ite p a b).position.isSome then k (.ite p a b) w else branch p w fun h w => if h then eitherVC a w k else eitherVC b w k
  | t => k t w

/-- What an entry says: its value, or whether it is null. -/
def toldVC (ty : Option Ty) (v : Option SVal) (w : SWorld) (k : Ty × Option (Term × Term) → SWorld → VC) : VC :=
  match v, ty with
  | none, _ => k (ty.getD .bool, none) w
  | some v, some ty => match valueTerm ty v with
    | some t => k (ty, some (.tt, t)) w
    | none => .fail
  | some v, none => match sameTerm v .null with
    | some t => k (.bool, some (.tt, t)) w
    | none => .fail

def observeVC (args : List SVal) (result : Option SVal) (w : SWorld) (k : Ty × Option (Term × Term) → SWorld → VC) : Observation → VC
  | .value q ty => match q.fields.getLast? with
    | some f =>
      if (p.image.textFields.any fun (number, length) => f = number || f = length) then
        placeVC params p args result { q with fields := q.fields.dropLast } w fun v w => match v with
          | none => k (ty, none) w
          | some v => ofTextVC params p v f q.old ty w k
      else whole q ty w
    | none => whole q ty w
  | .isNull q => placeVC params p args result q w fun v w => match v with
    | none => k (.bool, none) w
    | some v => match sameTerm v .null with
      | some t => k (.bool, some (.tt, t)) w
      | none => .fail
  | .joined t length => joinedVC params p args result t w fun t w => k (if length then .int32 else .big, t.map fun t => (.tt, if length then t.2 else t.1)) w
  | .asked q key ty => askedVC params p args result w k q key ty
  | .entry q at_ fields ty => placeVC params p args result q w fun v w => placeVC params p args result at_ w fun n w => match v, n with
    | some v, some (.i32 t) => eitherVC t w fun t w => chosenVC params p q.old v (.i32 t) w fun v w => match v with
      | some v => derefVC params p q.old v fields w fun v w => toldVC ty v w k
      | none => toldVC ty none w k
    | some _, some _ => .fail
    | _, _ => toldVC ty none w k
  | .same q r => placeVC params p args result q w fun v w => placeVC params p args result r w fun u w => match v, u with
    | some v, some u => match sameTerm v u with
      | some t => k (.bool, some (.tt, t)) w
      | none => .fail
    | none, some u => match sameTerm u u with
      | some _ => k (.bool, none) w
      | none => .fail
    | _, none => k (.bool, none) w
where
  whole (q : Place) (ty : Ty) (w : SWorld) : VC := placeVC params p args result q w fun v w => match v with
    | none => k (ty, none) w
    | some v => match valueTerm ty v with
      | some t => k (ty, some (.tt, t)) w
      | none => .fail

def observeAll (args : List SVal) (result : Option SVal) : List Observation → SWorld → (List (Ty × Option (Term × Term)) → SWorld → VC) → VC
  | [], w, k => k [] w
  | o :: rest, w, k => observeVC params p args result w (fun t w => observeAll args result rest w fun ts w => k (t :: ts) w) o

/-- Type, condition under which the expression has a value, and the value. -/
def translate (env : List (Ty × Option (Term × Term))) (result : Option (Ty × Term)) : Expr → Option (Ty × Term × Term)
  | .const (.bool b) => some (.bool, .tt, if b then .tt else .ff)
  | .const (.int32 b) => some (.int32, .tt, .lit b.toInt)
  | .const (.int64 b) => some (.int64, .tt, .lit b.toInt)
  | .const (.uint32 b) => some (.uint32, .tt, .lit b.toNat)
  | .const (.uint64 b) => some (.uint64, .tt, .lit b.toNat)
  | .const (.single _) | .const (.double _) | .unary .isNaN _ _ => none
  | .const (.big n) => some (.big, .tt, .lit n)
  | .param n ty => match env[n]? with
    | some (ty', some (d, t)) => if ty' = ty then some (ty, d, t) else none
    | some (ty', none) => if ty' = ty then some (ty, .ff, .ff) else none
    | none => none
  | .result ty => match result with
    | some (ty', t) => if ty' = ty then some (ty, .tt, t) else none
    | none => none
  | .widen e => match translate env result e with
    | some (.int32, d, v) | some (.uint32, d, v) => some (.int64, d, v)
    | _ => none
  | .widenUn e => match translate env result e with
    | some (.uint32, d, v) => some (.uint64, d, v)
    | _ => none
  | .widenBig e => match translate env result e with
    | some (.int32, d, v) | some (.int64, d, v) => some (.big, d, v)
    | _ => none
  | .unary .not _ e => match translate env result e with
    | some (.bool, d, v) => some (.bool, d, v.mkNot)
    | _ => none
  | .unary .round _ e => match translate env result e with
    | some (.big, d, v) => some (.big, d.mkAnd v.fitsDec, v.mkDec)
    | _ => none
  | .unary .neg c e => match translate env result e with
    | some (.uint32, _, _) | some (.uint64, _, _) | none => none
    | some (ty, d, v) => arith c ty d (Term.mkSub (.lit 0) v)
  | .cond c a b => match translate env result c, translate env result a, translate env result b with
    | some (.bool, dc, vc), some (ta, da, va), some (tb, db, vb) =>
      if ta = tb then
        some (ta, dc.mkAnd (Term.mkChoice vc da db),
          if ta = .bool then Term.mkChoice vc va vb else .ite vc va vb)
      else none
    | _, _, _ => none
  | .binary op c a b => match translate env result a, translate env result b with
    | some (ta, da, va), some (tb, db, vb) =>
      if ta = tb then
        match op, ta with
        | .and, .bool => some (.bool, da.mkAnd (va.mkNot.mkOr db), va.mkAnd vb)
        | .or, .bool => some (.bool, da.mkAnd (va.mkOr db), va.mkOr vb)
        | .eq, .bool => some (.bool, da.mkAnd db, .iff va vb)
        | .ne, .bool => some (.bool, da.mkAnd db, .not (.iff va vb))
        | _, .bool => none
        | .add, ty => arith c ty (da.mkAnd db) (va.mkAdd vb)
        | .sub, ty => arith c ty (da.mkAnd db) (va.mkSub vb)
        | .mul, ty => arith c ty (da.mkAnd db) (va.mkMul vb)
        | .div, .big | .rem, .big | .bitAnd, .big | .bitOr, .big | .bitXor, .big => none
        | .div, ty => arith true ty ((da.mkAnd db).mkAnd (vb.mkEq (.lit 0)).mkNot) (va.mkQuot vb)
        | .rem, ty => match arith true ty ((da.mkAnd db).mkAnd (vb.mkEq (.lit 0)).mkNot) (va.mkQuot vb) with
          | some (_, d, _) => arith true ty d (va.mkRem vb)
          | none => none
        | .bitAnd, ty => arith true ty (da.mkAnd db) (va.mkBand vb)
        | .bitOr, ty => arith true ty (da.mkAnd db) (va.mkBor vb)
        | .bitXor, ty => arith true ty (da.mkAnd db) (va.mkBxor vb)
        | .eq, _ => some (.bool, da.mkAnd db, va.mkEq vb)
        | .ne, _ => some (.bool, da.mkAnd db, (va.mkEq vb).mkNot)
        | .lt, _ => some (.bool, da.mkAnd db, va.mkLt vb)
        | .le, _ => some (.bool, da.mkAnd db, va.mkLe vb)
        | .gt, _ => some (.bool, da.mkAnd db, vb.mkLt va)
        | .ge, _ => some (.bool, da.mkAnd db, vb.mkLe va)
        | .and, _ | .or, _ => none
      else none
    | _, _ => none
where
  arith (c : Bool) (ty : Ty) (d t : Term) : Option (Ty × Term × Term) :=
    match ty with
    | .bool | .single | .double => none
    | .int32 => some (if c then (.int32, d.mkAnd t.fits32, t) else (.int32, d, t.mkWrap32))
    | .int64 => some (if c then (.int64, d.mkAnd t.fits64, t) else (.int64, d, t.mkWrap64))
    | .uint32 => some (if c then (.uint32, d.mkAnd t.fitsU32, t) else (.uint32, d, t.mkUns32))
    | .uint64 => some (if c then (.uint64, d.mkAnd t.fitsU64, t) else (.uint64, d, t.mkUns64))
    | .big => some (.big, d, t)

/-! ### One value for all paths of a call (ADR-38)

A method that only reads and answers yes or no leaves the same world on all of its paths. Then the caller goes on once, with a truth value that says what
every path returns. The paths are read off the conditions of the call themselves: they are computed for the answer and for its opposite. Where a path cannot
return, for example because a reference is null, the caller goes on only with what excludes that path. -/

/-- One way out of the call, for the question whether the answer is this truth value. It fails where the call made or changed something. -/
def answerVC (w : SWorld) (yes : Bool) (r : Option SVal) (w' : SWorld) : VC :=
  if w'.news = w.news ∧ w'.writes = w.writes ∧ w'.statics = w.statics then match r with
    | some (.i32 u) => match u.asFlag with
      | some q => .done (if yes then q else q.mkNot)
      | none => .need (.or (.eq u (.lit 0)) (.eq u (.lit 1))) (.done (if yes then .eq u (.lit 1) else (Term.eq u (.lit 1)).mkNot))
    | _ => .fail
  else .fail

/-- `p` where `c` holds and `q` elsewhere, without repeating `c` where a constant makes that needless. If both say that something is not so, the result does as
    well: then `!=` leaves the opposite of what `==` leaves, and the proof finds the one in the other. -/
def Term.mkPick (c p q : Term) : Term :=
  if p = q then p else
  match p, q with
  | .not p, .not q => .not (pick c p q)
  | .not p, .tt => .not (pick c p .ff)
  | .tt, .not q => .not (pick c .ff q)
  | p, q => pick c p q
where
  pick (c p q : Term) : Term :=
    match p, q with
    | .tt, q => c.mkOr q
    | .ff, q => c.mkNot.mkAnd q
    | p, .tt => c.mkNot.mkOr p
    | p, .ff => c.mkAnd p
    | p, q => Term.mkChoice c p q

/-- When the call returns, what all paths then know, and the answer. The conditions are those for the answer and for its opposite. A path that fails returns
    never; what is left to show on a path is part of the first term. Only a comparison of entries in between gives none. -/
def answer : VC → VC → Option (Term × Term × Term)
  | .done p, .done q => if q = p.mkNot then some (.tt, .tt, p) else none
  | .fail, .fail => some (.ff, .tt, .tt)
  | .need p a, .need p' b => if p = p' then match answer a b with
      | some (returns, known, t) => some (p.mkAnd returns, known, t)
      | none => none
    else none
  | .assume h a, .assume h' b => if h = h' then match answer a b with
      | some (returns, known, t) => some (if returns = .tt then .tt else h.mkNot.mkOr returns, h.mkAnd known, t)
      | none => none
    else none
  | .fork c a a', .fork c' b b' => if c = c' then match answer a b, answer a' b' with
      | some (returns, known, t), some (returns', known', t') =>
        if returns = .ff then some (c.mkNot.mkAnd returns', known', t')
        else if returns' = .ff then some (c.mkAnd returns, known, t)
        else some (Term.mkPick c returns returns', Term.mkPick c known known', Term.mkPick c t t')
      | _, _ => none
    else none
  | _, _ => none

/-! ## Entries of arrays and lists -/

/-- The arguments from position `n` on, and what their types say about them. -/
def start : List Kind → Nat → Option (List SVal × Term)
  | [], _ => some ([], .tt)
  | k :: ks, n => match start ks (n + 1) with
    | none => none
    | some (vs, known) => match k with
      | .bool => some (.i32 (.flag (.eq (.arg n) (.lit 1))) :: vs, (Term.and (.le (.lit 0) (.arg n)) (.le (.arg n) (.lit 1))).mkAnd known)
      | .int32 => some (.i32 (.arg n) :: vs, (Term.fits32 (.arg n)).mkAnd known)
      | .int64 => some (.i64 (.arg n) :: vs, (Term.fits64 (.arg n)).mkAnd known)
      | .num t => some ((if t.wide then .i64 (.arg n) else .i32 (.arg n)) :: vs, (Term.between (.arg n) t.slot).mkAnd known)
      | .ref _ | .items _ _ => some (.loc (.arg n) :: vs, (Term.le (.lit (-1)) (.addr (.arg n))).mkAnd known)
      | .single | .double | .other | .builder => none
      | .big | .dec => some (.big (.arg n) :: vs, known)

/-- Whether these two values are the same in the sense of the comparison, for a call with these arguments and this result. -/
def sameVC (args : List SVal) (result : Option SVal) (it : Items) (x y : SVal) (w : SWorld) (k : Term → SWorld → VC) : VC :=
  observeAll params p (x :: y :: args) result it.observe w fun env w => match translate env none it.same with
    | some (.bool, d, v) => k (d.mkAnd v) w
    | _ => .fail

/-- What the world says at any position. Of the path only the facts stay that do not depend on the position. -/
def SWorld.anywhere (w : SWorld) : SWorld := { w with path := w.path.filter (·.1.fixed), reads := [] }

/-- The entries at the current position, or where a scan has found one, and whether they are the same. -/
def entriesVC (args : List SVal) (result : Option SVal) (it : Items) (la lb : Loc) (w : SWorld) (k : SVal → SVal → Term → SWorld → VC) (q : Option Nat := none) : VC :=
  match locItems p.image params la, locItems p.image params lb with
  | some (_, ka), some (_, kb) => match itemValue la ka q, itemValue lb kb q with
    | some (x, hx), some (y, hy) => .assume hx (.assume hy (sameVC params p args result it x y w (k x y)))
    | _, _ => .fail
  | _, _ => .fail

/-- Every field on the way is one the model describes, so that the place reads the same in every later heap without changes. Of the result only the value itself. -/
def Place.plain (i : Image) (q : Place) : Bool := (q.root != .result || q.fields.isEmpty) && q.fields.all fun f => (entryOf f).isNone && (i.field f).all (·.kind != .other)
def Observation.plain (i : Image) : Observation → Bool
  | .value q _ | .isNull q => q.plain i
  | .same q r => q.plain i && r.plain i
  | .joined _ _ | .asked _ _ _ | .entry .. => false

/-- Where the places of an observation start. A joined text and a question count as the result, which nothing here follows. -/
def Observation.roots : Observation → List Root
  | .value q _ | .isNull q => [q.root]
  | .same q r => [q.root, r.root]
  | .joined _ _ | .asked _ _ _ | .entry .. => [.result]

/-- The condition needs the result of the call, so it has a value only after the return. -/
def Items.late (it : Items) : Bool := it.observe.any (·.roots.contains .result)
/-- The condition reads nothing but the two entries. -/
def Items.own (it : Items) : Bool := it.observe.all (·.roots.all fun r => match r with | .arg n => decide (n < 2) | .result => false)
/-- Every field is one the model describes, and so is the type of every argument of the call it starts at. -/
def Items.plain (i : Image) (params : List Kind) (it : Items) : Bool := it.observe.all fun o => o.plain i && o.roots.all fun r => match r with
  | .arg (n + 2) => params[n]?.all (· != .other)
  | _ => true

/-- The comparison yields `true` or `false` on the start. -/
def sameTrue (n : Nat) : Term := .eq (.same n) (.lit 1)
def sameFalse (n : Nat) : Term := .eq (.same n) (.lit 0)

/-- The method and the object of a comparer made during the run. -/
def comparerOf (w : SWorld) : SVal → Option (Nat × Option SVal)
  | .new n => match w.news[n]? with
    | some (.comparer .null m) => some (m, none)
    | some (.comparer (.new o) m) => some (m, some (.new o))
    | some (.comparer (.loc l) m) => some (m, some (.loc l))
    | _ => none
  | _ => none

/-- The comparisons a call of `SequenceEqual` on these parameters can decide, each with its position. -/
def Compared.candidates (a b : Nat) : Nat → List Pair → List (Nat × Items)
  | _, [] => []
  | n, q :: qs => if q.left = a ∧ q.right = b ∧ q.items.anyOrder = false ∧ q.items.late = false then (n, q.items) :: candidates a b (n + 1) qs else candidates a b (n + 1) qs

/-- What the guess reads: this call decides one of several comparisons, and nobody has said which. It cannot be proven. -/
def undecided (key : List Nat) : VC := .need .ff (.done (key.foldr (fun n t => .add (.lit (n : Nat)) t) .index))

/-- What is known on this path about all entries holds for the one at the current position, or where a scan has found one. -/
def givenVC (args : List SVal) (a b : Nat) (at_ : Option Nat := none) : Nat → List Pair → SWorld → (SWorld → VC) → VC
  | _, [], w, k => k w
  | n, q :: qs, w, k => if q.left = a ∧ q.right = b ∧ q.items.anyOrder = false ∧ q.items.late = false ∧ q.items.plain p.image params = true ∧ verdict w.path (sameTrue n) = some true then
      entriesVC params p args none q.items (.arg a) (.arg b) w (fun _ _ t w => .assume t (givenVC args a b at_ (n + 1) qs { w with path := learn w.path t true } k)) at_
    else givenVC args a b at_ (n + 1) qs w k

/-- `SequenceEqual` on the two parameters a comparison of the rule is about: at every position the comparer returns what the rule says,
    and leaves the world as it was. Then the result is that of the rule. -/
def sequenceVC (stack : List SVal) (w : SWorld) (each : SFrame → SWorld → (Option SVal → SWorld → VC) → VC)
    (goOn : List SVal → SWorld → VC) : VC :=
  match stack, w.rule, start params 0 with
  | c :: .loc (.arg b) :: .loc (.arg a) :: s, some r, some (args, _) => match comparerOf w c with
    | some (m, target) =>
      let key := a :: b :: m :: ((target.bind (delegateOf p w)).map (·.1)).toList
      let found := Compared.candidates a b 0 r.pairs
      match (match found with | [q] => some q | _ => (r.choices.lookup key).bind fun n => found.find? (·.1 == n)) with
      | some (n, it) =>
        if r.pairs[n]?.any (fun q => q.left == a && q.right == b) = true ∧ it.plain p.image params = true ∧ w.steady = true ∧
            (target.all (·.steady)) = true ∧ ((locItems p.image params (.arg a)).any fun e => !p.image.areTexts e.2 && e.2 != .other) = true ∧
            ((locItems p.image params (.arg b)).any fun e => !p.image.areTexts e.2 && e.2 != .other) = true ∧ (p.image.method m).any (·.returns == some .bool) = true then
          nonNull (.loc (.arg a)) w fun w => nonNull (.loc (.arg b)) w fun w =>
            .all (givenVC params p args a b none 0 r.pairs w.anywhere fun g => entriesVC params p args none it (.arg a) (.arg b) g fun x y t w' =>
              enterVC p m (target.toList ++ [x, y]) fun f => each f w' fun v w'' =>
                if w''.news = w.news ∧ w''.writes = w.writes ∧ w''.statics = w.statics then match v with
                  | some (.i32 u) => match u.asFlag with
                    | some q => .done (.iff q t)
                    | none => .fail
                  | _ => .fail
                else .fail)
              (goOn (.i32 (.flag (sameTrue n)) :: s) w)
        else .fail
      | none => if found.isEmpty then .fail else undecided key
    | none => .fail
  | _, _, _ => .fail

/-! ### Scans (ADR-74) -/

def Scan.number (s : Scan) : Nat → List Scan → Option Nat
  | _, [] => none
  | n, s' :: rest => if s'.of == s.of && s'.holds == s.holds then some n else s.number (n + 1) rest

/-- What the guess reads: this call is a scan that nobody has listed. It cannot be proven. -/
def unlisted (s : Scan) : VC := .need .ff (.done (.iff (.addr s.of) s.holds))

/-- The condition of a scan asked about `x`, for the question whether the answer is this truth value. -/
def askVC (m : Nat) (target : Option SVal) (x : SVal) (w : SWorld) (each : SFrame → SWorld → (Option SVal → SWorld → VC) → VC) (yes : Bool) : VC :=
  let run := fun as => enterVC p m as fun f => each f w (answerVC w yes)
  match target with
  | none => run [x]
  | some (.loc l) => .assume (.not (isNull l)) (run [.loc l, x])
  | some o => run [o, x]

/-- The current position is one of the array or the list. -/
def insideTerm (l : Loc) : Term := .lt .index (.len l)
/-- No more entries meet the condition than there are. -/
def numberTerm (l : Loc) (n : Nat) : Term := .and (.le (.lit 0) (.number n)) (.le (.number n) (.len l))
def foundTerm (n : Nat) : Term := .lt (.lit 0) (.number n)

/-- What the rule says about all entries of this array or list, if it is a parameter. -/
def knownVC (args : List SVal) (r : Compared) (l : Loc) (at_ : Option Nat) (w : SWorld) (k : SWorld → VC) : VC := match l with
  | .arg a => if (locItems p.image params l).any (·.2 != .other) then givenVC params p args a a at_ 0 r.pairs w k else k w
  | _ => k w

/-- `Count(p)`, `First(p)` and `FirstOrDefault(p)` on an array or a list from before the call: at every position the condition answers and leaves the world as it was.
    Then the scan has a number, and with it the run knows how many entries meet the condition and where the first one of them is. An array of this run is followed entry by entry (`split`). -/
def scanVC (t : Nat) (stack : List SVal) (w : SWorld) (each : SFrame → SWorld → (Option SVal → SWorld → VC) → VC) (goOn : List SVal → SWorld → VC) (split : Unit → VC) : VC :=
  match scanOf p t, stack with
  | some (kind, elem), c :: .loc l :: s => match w.rule, start params 0, delegateOf p w c, itemValue l elem with
    | some r, some (args, _), some (m, target), some (x, known) =>
      if (locItems p.image params l).map (·.2) = some elem ∧ w.steady = true ∧ target.all (·.steady) = true ∧ (p.image.method m).any (·.returns == some .bool) = true then
        nonNull (.loc l) w fun w => nonNull c w fun w =>
          match answer (askVC p m target x w.anywhere each true) (askVC p m target x w.anywhere each false) with
          | none => .fail
          | some (returns, _, holds) =>
            match (Scan.mk l holds).number 0 r.scans with
            | none => unlisted ⟨l, holds⟩
            | some n =>
              let entry := fun (w : SWorld) => match itemValue l elem (some n) with
                | some (v, known) => .assume known (knownVC params p args r l (some n) w fun w =>
                    .assume (holds.placed (some n)) (goOn (v :: s) { w with path := learn w.path (holds.placed (some n)) true }))
                | none => .fail
              if (Scan.mk l holds).simple = true ∧ l.fixed = true then
                .all (.assume (insideTerm l) (.assume known (knownVC params p args r l none w.anywhere fun _ => .done returns)))
                  (.assume (lengthTerm l) (.assume (numberTerm l n) (match kind with
                    | .count => goOn (.i32 (.number n) :: s) w
                    | .first => .need (foundTerm n) (entry { w with path := learn w.path (foundTerm n) true })
                    | .orDefault => branch (foundTerm n) w fun b w => if b then entry w else goOn (szero elem :: s) w)))
              else .fail
      else .fail
    | _, _, _, _ => .fail
  | _, _ => split ()

/-! ### Queries (ADR-75) -/

/-- The one value or the other, for numbers of the same width; otherwise the first, which then has to do for both. -/
def SVal.choose (c : Term) : SVal → SVal → SVal
  | .i32 a, .i32 b => .i32 (if a = b then a else .ite c a b)
  | .i64 a, .i64 b => .i64 (if a = b then a else .ite c a b)
  | v, _ => v

/-- The fields in which a query leaves the entry it has found: those that an overriding method with a position and a truth value sets. -/
def cells : List Nat := p.image.methods.flatMap fun m =>
  if m.params.tail == [.int32] && m.returns == some .bool && p.image.overrides.any (fun o => o.2.2 == m.token) then
    ((assoc p.codes m.token).map fun c => c.instrs.filterMap fun (_, i, _) => match i with | .stfld f => some f | _ => none).getD []
  else []

/-- The object without what these fields hold. -/
def SObj.forget (cells : List Nat) : SObj → SObj
  | .inst c fields => .inst c (cells.map (·, .junk 0) ++ fields.filter fun e => !cells.contains e.1)
  | o => o

/-- Only the start and the entry at the current position decide the value, see `Term.simple`. -/
def SVal.simple : SVal → Bool
  | .i32 t | .i64 t => t.simple
  | .loc l => l.simple
  | .null => true
  | _ => false

/-- When the two values are the same. Of references it says so only for two that are written the same way. -/
def sameValue : SVal → SVal → Option Term
  | .i32 a, .i32 b | .i64 a, .i64 b => some (if a = b then .tt else .eq a b)
  | .loc l, .loc l' => if l = l' then some .tt else none
  | .null, .null => some .tt
  | _, _ => none

/-- One way out of the query at the current position: it changes nothing but what the cells hold, and says whether there is an entry as `holds` does. If there is one, the cell of the object `m` has the
    value `gives`. -/
def takenVC (cells : List Nat) (m current : Nat) (elem : Kind) (w : SWorld) (holds : Term) (gives : SVal) (v : Option SVal) (w' : SWorld) : VC :=
  if w'.news.map (·.forget cells) = w.news ∧ w'.writes = w.writes ∧ w'.statics = w.statics then match v with
    | some (.i32 (.lit 0)) => .done (holds.mkNot.under w'.path)
    | some (.i32 (.lit 1)) => .need (holds.under w'.path) (loadVC p.image params (.new m) current false w' fun u w' => match u with
      | some u => match acceptTerm elem u, sameValue u gives with
        | some ok, some same => need ok (.done (same.under w'.path))
        | _, _ => .fail
      | none => .fail)
    | _ => .fail
  else .fail

/-- What the guess reads off a way out: whether there is an entry, and its value. -/
def leftVC (m current : Nat) (v : Option SVal) (w' : SWorld) : VC :=
  match v, w'.news[m]? with
  | some (.i32 (.lit 0)), _ => .all (.done .ff) (.done .ff)
  | some (.i32 (.lit 1)), some (.inst _ fields) => match assoc fields current with
    | some (.i32 t) => .all (.done .tt) (.done (.eq t .tt))
    | some (.i64 t) => .all (.done .tt) (.done (.lt t .tt))
    | some (.loc l) => .all (.done .tt) (.done (.addr l))
    | some .null => .all (.done .tt) (.done .tt)
    | _ => .fail
  | _, _ => .fail

/-- The condition and the value, read off all ways out. It is a guess: `takenVC` has to follow for every one of them. -/
def leftOf : VC → Option (Term × Option SVal)
  | .all (.done .ff) _ => some (.ff, none)
  | .all (.done .tt) (.done (.eq t .tt)) => some (.tt, some (.i32 t))
  | .all (.done .tt) (.done (.lt t .tt)) => some (.tt, some (.i64 t))
  | .all (.done .tt) (.done (.addr l)) => some (.tt, some (.loc l))
  | .all (.done .tt) (.done .tt) => some (.tt, some .null)
  | .need _ a | .assume _ a => leftOf a
  | .fork c a b => match leftOf a, leftOf b with
    | some (h, v), some (h', v') => some (Term.mkPick c h h', match v, v' with
      | some v, some v' => some (SVal.choose c v v')
      | none, v' => v'
      | v, none => v)
    | none, r => r
    | r, none => r
  | _ => none

/-- What the path knows, said again where a position has a goal of its own. -/
def pathVC : List (Term × Bool) → VC → VC
  | [], v => v
  | (t, b) :: rest, v => .assume (if b then t else .not t) (pathVC rest v)

/-- The loop that fills the result of a query over `l`. At every position the query answers and changes nothing but its cells; then the result has an entry for each position that meets the condition,
    and how many that are is the number of a scan, or the length where all of them do. -/
def fillVC (g : Gather) (mt : Method) (m : Nat) (l : Loc) (s : List SVal) (w : SWorld) (each : SFrame → SWorld → (Option SVal → SWorld → VC) → VC) (goOn : List SVal → SWorld → VC) : VC :=
  let cs := cells p
  let w0 : SWorld := { w with news := w.news.map (·.forget cs) }
  let inside : SWorld := { w0 with news := w0.news ++ [.growing g.list g.elem] }
  match dispatchTo params p mt inside (.new m) with
  | none => .fail
  | some take =>
  let run := fun (w : SWorld) (k : Option SVal → SWorld → VC) => enterVC p take [.new m, .i32 .index] fun f => each f w k
  match w.rule, start params 0, leftOf (run inside.anywhere (leftVC m g.current)) with
  | some r, some (args, _), some (holds, some gives) =>
    if (locItems p.image params l).isSome = true ∧ w0.steady = true ∧ (Scan.mk l holds).simple = true ∧ l.fixed = true ∧ gives.simple = true then
      let body := .assume (insideTerm l) (pathVC inside.anywhere.path (knownVC params p args r l none inside.anywhere fun w' => run w' (takenVC params p cs m g.current g.elem inside.anywhere holds gives)))
      let after := fun (size : Term) => goOn (.new w0.news.length :: s) { w0 with news := w0.news ++ [.gathered g.list g.elem ⟨l, holds⟩ gives size] }
      if holds = .tt then .all body (.assume (lengthTerm l) (after (.len l)))
      else match (Scan.mk l holds).number 0 r.scans with
        | none => unlisted ⟨l, holds⟩
        | some n => .all body (.assume (lengthTerm l) (.assume (numberTerm l n) (after (.number n))))
    else .fail
  | _, _, _ => .fail

/-- A call of the loop behind `ToArray` and `ToList`, with a query that the run has made. It says first how many positions there are: the length of the array or the list it goes through. -/
def gatherVC (t : Nat) (stack : List SVal) (w : SWorld) (each : SFrame → SWorld → (Option SVal → SWorld → VC) → VC) (goOn : List SVal → SWorld → VC) (split : Unit → VC) : VC :=
  match gatherOf p t, stack with
  | some (g, ml, mt), .new m :: s => match dispatchTo params p ml w (.new m) with
    | some length => enterVC p length [.new m] fun f => each f w fun v w' =>
        if w'.news = w.news ∧ w'.writes = w.writes ∧ w'.statics = w.statics then match v with
          | some (.i32 (.len l)) => fillVC params p g mt m l s w' each goOn
          | _ => .fail
        else .fail
    | none => .fail
  | _, _ => split ()

/-- `0 ≤ count ≤ Array.MaxLength`. -/
def countTerm (l l' : Loc) : Term := .and (.le (.lit 0) (.count l l')) (.le (.count l l') (.lit 0x7FFFFFC7))

/-- The call of a method that is proven to count, for the current entry of the left parameter. -/
def countVC (m : Method) (stack : List SVal) (w : SWorld) (goOn : List SVal → SWorld → VC) : VC :=
  match stack, w.rule.bind (·.counted), m.params with
  | x :: .loc l :: s, some q, [.items b k, kx] =>
    match locItems p.image params (.arg q.left) with
    | some (_, kl) =>
      if locItems p.image params l = some (b, k) ∧ kx = kl ∧ w.pure = true ∧ (itemValue (.arg q.left) kl).map (·.1) = some x then
        nonNull (.loc l) w fun w => .need (.lt .index (.len (.arg q.left)))
          (.assume (countTerm l (.arg q.left)) (goOn (.i32 (.count l (.arg q.left)) :: s) w))
      else .fail
    | none => .fail
  | _, _, _ => .fail

def isCounter (w : SWorld) (t : Nat) : Bool := w.rule.any (·.counters.contains t)

def execVC (f : SFrame) (w : SWorld) (next : Nat) (instr : Instr) (goOn : SFrame → SWorld → VC)
    (call : SFrame → SWorld → SFrame → Option SVal → VC) (ret : Option SVal → SWorld → VC)
    (each : SFrame → SWorld → (Option SVal → SWorld → VC) → VC) : VC :=
  let go (pc : Nat) (stack : List SVal) (w : SWorld) : VC := goOn { f with pc := pc, stack := stack } w
  match instr with
  | .core i => match i, f.stack with
    | .nop, s => go next s w
    | .ldarg n, s => match f.args[n]? with
      | some v => go next (v :: s) w
      | none => .fail
    | .ldcI4 v, s => go next (.i32 (.lit v.toInt) :: s) w
    | .ldcI8 v, s => go next (.i64 (.lit v.toInt) :: s) w
    | .dup, v :: s => go next (v :: v :: s) w
    | .pop, _ :: s => go next s w
    | .convI8, .i32 a :: s => go next (.i64 a :: s) w
    | .convI8, .i64 a :: s => go next (.i64 a :: s) w
    | .binop op, b :: a :: s => binopVC op a b fun v => go next (v :: s) w
    | .br t, s => go t s w
    | .brfalse t, v :: s => match zeroTerm v with
      | some z => branch z w fun b w => go (if b then t else next) s w
      | none => .fail
    | .brtrue t, v :: s => match zeroTerm v with
      | some z => branch z w fun b w => go (if b then next else t) s w
      | none => .fail
    | .bcmp c t, b :: a :: s => match compareTerm c a b with
      | some r => branch r w fun b w => go (if b then t else next) s w
      | none => .fail
    | .ret, s => match f.method.returns, s with
      | none, [] => ret none w
      | some k, [v] => match acceptTerm k v with
        | some ok => need ok (ret (some v) w)
        | none => .fail
      | _, _ => .fail
    | _, _ => .fail
  | .starg n => match f.method.params[n]?, f.stack with
    | some k, v :: s => match acceptTerm k v with
      | some ok => need ok (goOn { f with pc := next, stack := s, args := f.args.set n v } w)
      | none => .fail
    | _, _ => .fail
  | .ldloc n => match f.locals[n]? with
    | some v => go next (v :: f.stack) w
    | none => .fail
  | .stloc n => match f.method.locals[n]?, f.stack with
    | some k, v :: s => match acceptTerm k v with
      | some ok => need ok (goOn { f with pc := next, stack := s, locals := f.locals.set n v } w)
      | none => .fail
    | _, _ => .fail
  | .ldnull => go next (.null :: f.stack) w
  | .neg => match f.stack with
    | .i32 a :: s => go next (.i32 (Term.mkSub (.lit 0) a).mkWrap32 :: s) w
    | .i64 a :: s => go next (.i64 (Term.mkSub (.lit 0) a).mkWrap64 :: s) w
    | _ => .fail
  | .convI4 => match f.stack with
    | .i32 a :: s => go next (.i32 a :: s) w
    | .i64 a :: s => go next (.i32 a.mkWrap32 :: s) w
    | .size t :: s => go next (.i32 t :: s) w
    | _ => .fail
  | .ldlen => match f.stack with
    | .loc l :: s => match locItems p.image params l with
      | some (false, _) => nonNull (.loc l) w fun w => .assume (lengthTerm l) (go next (.size (.len l) :: s) w)
      | _ => .fail
    | .new n :: s => match w.news[n]? with
      | some (.items _ vs) => go next (.size (.lit vs.length) :: s) w
      | some (.gathered false _ _ _ size) => go next (.size size :: s) w
      | _ => .fail
    | _ => .fail
  | .newarr t => match assoc p.image.entries t, f.stack with
    -- A longer array would only make the terms long.
    | some elem, .i32 (.lit n) :: s => if 0 ≤ n ∧ n ≤ 256 then
        go next (.new w.news.length :: s) { w with news := w.news ++ [.items elem (List.replicate n.toNat (szero elem))] } else .fail
    | _, _ => .fail
  | .ldelem t => elementVC params p false (.num t) f.stack w fun v s w => go next (v :: s) w
  | .stelem t => match f.stack with
    | v :: .i32 (.lit n) :: target :: s => storeEntryVC target n (fun e => (Kind.num t).size == e.size) v w fun w => go next s w
    | _ => .fail
  | .stelemRef => match f.stack with
    | v :: .i32 (.lit n) :: target :: s => storeEntryVC target n (takesRef p.image params w v) v w fun w => go next s w
    | _ => .fail
  | .ldelemI4 => elementVC params p false .int32 f.stack w fun v s w => go next (v :: s) w
  | .ldelemI8 => elementVC params p false .int64 f.stack w fun v s w => go next (v :: s) w
  | .ldelemRef => elementVC params p false (.ref none) f.stack w fun v s w => go next (v :: s) w
  | .isinst t => match p.image.cls t, f.stack with
    | some _, v :: s => isinstVC p.image params v t w fun v w => go next (v :: s) w
    | _, _ => .fail
  | .leave t =>
    let to := f.code.leave f.pc t
    goOn { f with code := to.1, pc := to.2, stack := [] } w
  | .endfinally => match f.code.pending with
    | some (.goto t) =>
      let to := f.code.leave f.pc t
      goOn { f with code := to.1, pc := to.2, stack := [] } w
    | _ => .fail
  | .rethrow => .fail
  | .caughtIs t => match f.code.pending, f.stack with
    | some (.filtering e), _ :: s => match p.image.isOf t e with
      | some b => go next (.i32 (.lit (if b then 1 else 0)) :: s) w
      | none => .fail
    | _, _ => .fail
  | .endfilter => match f.code.pending, f.stack, f.code.regions.find? (·.filters f.pc) with
    | some (.filtering e), [.i32 a], some r => branch (a.mkEq (.lit 1)) w fun b w =>
      if b then goOn { f with code := { f.code with pending := some (.caught e) }, pc := r.handler, stack := [.code 0] } w else .fail
    | _, _, _ => .fail
  | .address _ => .fail
  | .noValue | .target | .nothing => go next (.null :: f.stack) w
  | .dropTarget => match f.stack with
    | _ :: s => go next s w
    | [] => .fail
  | .unset (.arg n) => goOn { f with pc := next, args := f.args.set n (.code 0) } w
  | .unset (.loc n) => goOn { f with pc := next, locals := f.locals.set n (.code 0) } w
  | .unset _ => .fail
  | .asThis _ => go next f.stack w
  | .place n => go next (.place n :: f.stack) w
  | .tryGet n kind => match f.stack with
    | key :: .loc l :: s => nonNull (.loc l) w fun w => keyValueVC p.image params key false w fun t w => match t with
      | some t => match keptTerm l t kind with
        | some v => goOn { f with pc := next, stack := .i32 (.ite (.eq (.ask 0 (.addr l) t) (.lit 0)) (.lit 0) (.lit 1)) :: s, locals := f.locals.set n v } w
        | none => .fail
      | none => .fail
    | _ => .fail
  | .castclass t => match p.image.cls t, f.stack with
    | some _, v :: s => castVC p.image params v t w fun v w => go next (v :: s) w
    | _, _ => .fail
  | .convOvfI4 => match f.stack with
    | .i32 a :: s => go next (.i32 a :: s) w
    | .i64 a :: s => need a.fits32 (go next (.i32 a :: s) w)
    | _ => .fail
  | .not => match f.stack with
    | .i32 a :: s => go next (.i32 (Term.mkSub (.lit (-1)) a) :: s) w
    | .i64 a :: s => go next (.i64 (Term.mkSub (.lit (-1)) a) :: s) w
    | _ => .fail
  | .num op => match f.stack with
    | b :: a :: s => match a.num, b.num with
      | some (wa, a), some (wb, b) =>
        if wa = wb then need (numTerm op wa a b).1 (go next ((numTerm op wa a b).2.low wa :: s) w) else .fail
      | _, _ => .fail
    | _ => .fail
  | .shift op => match f.stack with
    | .i32 n :: a :: s => match a.num with
      | some (wide, a) => amountVC n 0 (if wide then 64 else 32) w fun n w => go next ((shiftTerm op wide a n).low wide :: s) w
      | none => .fail
    | _ => .fail
  | .conv t => match f.stack with
    | a :: s => match a.num with
      | some (wide, a) => go next ((convertTerm t wide a).low t.wide :: s) w
      | none => .fail
    | _ => .fail
  | .convOvf t un => match f.stack with
    | a :: s => match a.num with
      | some (wide, a) =>
        let n := if un then a.unsigned wide else a
        need (n.between t.range) (go next (n.low t.wide :: s) w)
      | none => .fail
    | _ => .fail
  | .flagUn c => match f.stack with
    | b :: a :: s => match compareUnTerm c a b with
      | some r => go next (.i32 r.mkFlag :: s) w
      | none => .fail
    | _ => .fail
  | .bcmpUn c t => match f.stack with
    | b :: a :: s => match compareUnTerm c a b with
      | some r => branch r w fun b w => go (if b then t else next) s w
      | none => .fail
    | _ => .fail
  | .switch ts => match f.stack with
    | .i32 v :: s => switchVC v.mkUns32 0 ts next w fun pc w => go pc s w
    | _ => .fail
  | .ldfld t => match f.stack with
    | v :: s => loadVC p.image params v t false w fun r w => match r with
      | some v => go next (v :: s) w
      | none => .fail
    | _ => .fail
  | .stfld t => match f.stack with
    | v :: o :: s => storeVC p.image params o t v w fun w => go next s w
    | _ => .fail
  | .ldsfld t => match assoc p.image.statics t with
    | some s => match assoc w.statics t, s with
      | some v, _ => go next (v :: f.stack) w
      | none, .cache _ _ => go next (.loc (.static t) :: f.stack) w
      | none, .instance _ => .assume (.not (isNull (.static t)))
          (go next (.loc (.static t) :: f.stack) { w with path := (isNull (.static t), false) :: w.path })
      | none, .emptyArray _ => .assume (.not (isNull (.static t))) (.assume (.eq (.len (.static t)) (.lit 0))
          (go next (.loc (.static t) :: f.stack) { w with path := (isNull (.static t), false) :: w.path }))
    | none => .fail
  | .stsfld t => match assoc p.image.statics t, f.stack with
    | some _, v :: s => go next s { w with statics := (t, v) :: w.statics }
    | _, _ => .fail
  | .ldftn t => match p.image.method t with
    | some _ => go next (.code t :: f.stack) w
    | none => .fail
  | .newobj t => match p.image.method t with
    | some m => match p.image.cls m.owner, spop (m.params.length - 1) f.stack with
      | some c, some (args, rest) =>
        let object := SVal.new w.news.length
        enterVC p t (object :: args) fun callee =>
          call callee { w with news := w.news ++ [.inst c []] } { f with pc := next, stack := rest } (some object)
      | _, _ => .fail
    | none => match assoc p.image.externals t, f.stack with
      | some .delegateNew, .code m :: target :: s =>
        let make := fun (bound : Option Nat) w => if p.image.canBind bound m then
            go next (.new w.news.length :: s) { w with news := w.news ++ [.delegate target m] }
          else .fail
        match target with
        | .null => make none w
        | target => nonNull target w (make (some 0))
      | some (.builder .start), .i32 holes :: .i32 length :: s => if asksFor length holes then go next (.built (.lit 0) (.lit 0) :: s) w else .fail
      | some (.big op), stack => if op.makes then bigVC op stack fun v s => go next (v :: s) w else .fail
      | _, _ => .fail
  | .call t => match p.image.method t with
    | some m => if isCounter w t then countVC params p m f.stack w fun s w => go next s w else
      scanVC params p t f.stack w each (fun s w => go next s w) fun _ => gatherVC params p t f.stack w each (fun s w => go next s w) fun _ => match spop m.params.length f.stack with
        | some (args, rest) => enterVC p t args fun callee => call callee w { f with pc := next, stack := rest } none
        | none => .fail
    | none => match assoc p.image.externals t, f.stack with
      | some .objectInit, .loc _ :: s | some .objectInit, .new _ :: s | some .objectInit, .null :: s => go next s w
      | some .comparerNew, hash :: d :: s =>
        if (sameTerm hash hash).isSome then nonNull d w fun w => match delegateOf p w d with
          | some (m, target) => go next (.new w.news.length :: s) { w with news := w.news ++ [.comparer (target.getD .null) m] }
          | none => .fail
        else .fail
      | some .sequenceEqual, stack => sequenceVC params p stack w each fun s w => go next s w
      | some (.join n), stack => match spop n stack, p.image.textClass, p.image.textFields with
        | some (args, rest), some c, some (number, length) => textsVC p.image params (.lit 0, .lit 0) args w fun t w =>
          go next (.new w.news.length :: rest) { w with news := w.news ++ [.inst c [(length, .i32 t.2), (number, .big t.1)]] }
        | _, _, _ => .fail
      -- Only an array of this run: of another one the number of entries is not known.
      | some .joinAll, .new n :: s => match w.news[n]?, p.image.textClass, p.image.textFields with
        | some (.items elem entries), some c, some (number, length) => if elem = .ref (some c.token) then textsVC p.image params (.lit 0, .lit 0) entries w fun t w =>
            go next (.new w.news.length :: s) { w with news := w.news ++ [.inst c [(length, .i32 t.2), (number, .big t.1)]] }
          else .fail
        | _, _, _ => .fail
      | some (.character index), .big n :: s => go next (.i32 (characterTerm n index) :: s) w
      | some (.decimal wide), v :: s => match writtenOf wide v, p.image.textClass, p.image.textFields with
        | some a, some c, some (number, length) => go next (.new w.news.length :: s) { w with news := w.news ++ [.inst c [(length, .i32 (writtenTerm a).2), (number, .big (writtenTerm a).1)]] }
        | _, _, _ => .fail
      | some (.ask q), .i64 k :: .loc l :: s | some (.ask q), .big k :: .loc l :: s => nonNull (.loc l) w fun w => go next (.i64 (.ask q (.addr l) k) :: s) w
      | some (.big op), stack => bigVC op stack fun v s => go next (v :: s) w
      | some (.builder op), stack => builderVC p.image params op f.locals stack w fun locals s text w => match text with
        | none => goOn { f with pc := next, stack := s, locals := locals } w
        | some t => match p.image.textClass, p.image.textFields with
          | some c, some (number, length) => goOn { f with pc := next, stack := .new w.news.length :: s, locals := locals }
              { w with news := w.news ++ [.inst c [(length, .i32 t.2), (number, .big t.1)]] }
          | _, _ => .fail
      | _, _ => .fail
  | .callvirt t => match p.image.method t with
    | some m => match spop m.params.length f.stack with
      | some (this :: args, rest) => nonNull this w fun w => match dispatchTo params p m w this with
        | some target => enterVC p target (this :: args) fun callee => call callee w { f with pc := next, stack := rest } none
        | none => .fail
      | _ => .fail
    | none => match assoc p.image.externals t with
      | some (.delegateInvoke ps returns) => match spop (ps.length + 1) f.stack with
        | some (this :: args, rest) => nonNull this w fun w => match delegateOf p w this with
          | some (m, target) =>
            if (p.image.method m).any (·.returns == returns) then
              match target with
              | some (.loc l) => .assume (.not (isNull l)) (enterVC p m (.loc l :: args) fun callee => call callee w { f with pc := next, stack := rest } none)
              | some o => enterVC p m (o :: args) fun callee => call callee w { f with pc := next, stack := rest } none
              | none => enterVC p m args fun callee => call callee w { f with pc := next, stack := rest } none
            else .fail
          | none => .fail
        | _ => .fail
      | some .listCount => match f.stack with
        | .loc l :: s => match locItems p.image params l with
          | some (true, _) => nonNull (.loc l) w fun w => .assume (lengthTerm l) (go next (.i32 (.len l) :: s) w)
          | _ => .fail
        | .new n :: s => match w.news[n]? with
          | some (.gathered true _ _ _ size) => go next (.i32 size :: s) w
          | _ => .fail
        | _ => .fail
      | some (.listItem k _) => elementVC params p true k f.stack w fun v s w => go next (v :: s) w
      | some .sequenceLength => match f.stack with
        | .loc l :: s => match locItems p.image params l with
          | some _ => nonNull (.loc l) w fun w => .assume (lengthTerm l) (go next (.i32 (.len l) :: s) w)
          | _ => .fail
        | .new n :: s => match w.news[n]? with
          | some (.items _ vs) => go next (.i32 (.lit vs.length) :: s) w
          | some (.gathered _ _ _ _ size) => go next (.i32 size :: s) w
          | _ => .fail
        | _ => .fail
      | some (.sequenceItem k) => elementVC params p (isList f.stack) k f.stack w fun v s w => go next (v :: s) w
      | _ => .fail
  | _ => .fail
where
  /-- Whether the sequence under the index is a list. The run itself makes only arrays. -/
  isList : List SVal → Bool
    | _ :: .loc l :: _ => (locItems p.image params l).any (·.1)
    | _ => false

def SFrame.push (f : SFrame) : Option SVal → SFrame
  | some v => { f with stack := v :: f.stack }
  | none => f

/-- The instruction takes one of several ways. -/
def Instr.forks : Instr → Bool
  | .core (.brfalse _) | .core (.brtrue _) | .core (.bcmp _ _) | .bcmpUn _ _ | .switch _ => true
  | _ => false

/-- The method, and what it calls up to this depth, makes and changes no object, handles no exception, and none of its instructions computes with a check. -/
def quiet : Nat → Nat → Bool
  | 0, _ => false
  | depth + 1, t => (assoc p.codes t).any fun c => c.regions.isEmpty && c.instrs.all fun (_, i, _) => match i with
    | .call u => (match assoc p.image.externals u with
      | some (.character _) | some (.ask _) | some (.big (.const _)) | some (.big (.compare _ _ _)) => true
      | _ => false) || quiet depth u
    | .callvirt u => (p.image.method u).any (!·.isVirtual) && quiet depth u
    | .core (.binop .addOvf) | .core (.binop .subOvf) | .core (.binop .mulOvf) | .num _ | .convOvfI4 | .convOvf _ _
    | .stfld _ | .stsfld _ | .newobj _ | .castclass _ | .ldlen | .ldelemI4 | .ldelemI8 | .ldelemRef
    | .newarr _ | .ldelem _ | .stelem _ | .stelemRef => false
    | _ => true

/-- How many calls inside each other `quiet` follows. The conditions of each are computed twice. -/
def quietDepth : Nat := 3

/-- Whether the paths of this call are joined. `ProgramPaths.cs` counts no other call as joined. -/
def SFrame.joins (f : SFrame) : Bool :=
  f.method.returns == some .bool && f.code.instrs.any (·.2.1.forks) && quiet p quietDepth f.method.token

/-! ### One value for both sides of a branch that only computes (ADR-59) -/

/-- What the number `t` adds to `x`, if it is a sum that starts with it. -/
def Term.beyond (x t : Term) : Option Term := if t = x then some (.lit 0) else match t with
  | .add u v => (x.beyond u).map (·.mkAdd v)
  | _ => none

/-- The condition that a truth value on the stack stands for. -/
def Term.truthValue : Term → Option Term
  | .lit n => if n = 0 then some .ff else if n = 1 then some .tt else none
  | .flag p => some p
  | _ => none

/-- The one number or the other. Of two truth values it is a truth value. What both have in common stands once, in front of the choice: a sum over many choices stays as long as the code. -/
def Term.mkIte (c a b : Term) : Term :=
  if a = b then a else match a.truthValue, b.truthValue with
  | some p, some q => .flag ((c.mkAnd p).mkOr (c.mkNot.mkAnd q))
  | _, _ => match a.beyond b, b.beyond a with
  | some y, _ => .add a (.ite c (.lit 0) y)
  | none, some x => .add b (.ite c x (.lit 0))
  | none, none => match a, b with
    | .add x y, .add x' y' => if x = x' then .add x (.ite c y y') else .ite c a b
    | a, b => .ite c a b

def SVal.pick (c : Term) (a b : SVal) : Option SVal :=
  if a = b then some a else match a, b with
  | .i32 a, .i32 b => some (.i32 (Term.mkIte c a b))
  | .i64 a, .i64 b => some (.i64 (Term.mkIte c a b))
  | _, _ => none

def pickAll (c : Term) : List SVal → List SVal → Option (List SVal)
  | [], [] => some []
  | a :: as, b :: bs => match a.pick c b, pickAll c as bs with
    | some v, some vs => some (v :: vs)
    | _, _ => none
  | _, _ => none

/-- The value of an operation that yields one for all operands. -/
def easyBinop (op : Cil.BinOp) (a b : SVal) : Option SVal :=
  match op, a, b with
  | .add, .i32 a, .i32 b => some (.i32 (a.mkAdd b).mkWrap32)
  | .add, .i64 a, .i64 b => some (.i64 (a.mkAdd b).mkWrap64)
  | .sub, .i32 a, .i32 b => some (.i32 (a.mkSub b).mkWrap32)
  | .sub, .i64 a, .i64 b => some (.i64 (a.mkSub b).mkWrap64)
  | .mul, .i32 a, .i32 b => some (.i32 (a.mkMul b).mkWrap32)
  | .mul, .i64 a, .i64 b => some (.i64 (a.mkMul b).mkWrap64)
  | _, _, _ => none

/-- One instruction that only moves or computes numbers. -/
def easy (f : SFrame) : Option SFrame := match fetch f.code.instrs f.pc with
  | none => none
  | some (instr, next) => match instr, f.stack with
    | .core .nop, s => some { f with pc := next, stack := s }
    | .core (.ldarg n), s => (f.args[n]?).map fun v => { f with pc := next, stack := v :: s }
    | .core (.ldcI4 v), s => some { f with pc := next, stack := .i32 (.lit v.toInt) :: s }
    | .core (.ldcI8 v), s => some { f with pc := next, stack := .i64 (.lit v.toInt) :: s }
    | .core .dup, v :: s => some { f with pc := next, stack := v :: v :: s }
    | .core .pop, _ :: s => some { f with pc := next, stack := s }
    | .core .convI8, .i32 a :: s => some { f with pc := next, stack := .i64 a :: s }
    | .core .convI8, .i64 a :: s => some { f with pc := next, stack := .i64 a :: s }
    | .core (.binop op), b :: a :: s => (easyBinop op a b).map fun v => { f with pc := next, stack := v :: s }
    | .core (.br t), s => some { f with pc := t, stack := s }
    | .ldloc n, s => (f.locals[n]?).map fun v => { f with pc := next, stack := v :: s }
    | .stloc n, v :: s => match f.method.locals[n]? with
      | some k => if acceptTerm k v = some .tt then some { f with pc := next, stack := s, locals := f.locals.set n v } else none
      | none => none
    | .starg n, v :: s => match f.method.params[n]? with
      | some k => if acceptTerm k v = some .tt then some { f with pc := next, stack := s, args := f.args.set n v } else none
      | none => none
    | _, _ => none

/-- How many instructions a side may have. -/
def sideLength : Nat := 16

/-- The frame before each of these instructions and behind the last one. A side may end where a loop starts, but it does not run on from there. -/
def trail (head : Nat → Bool) : Nat → SFrame → List SFrame
  | 0, f => [f]
  | n + 1, f => f :: if head f.pc then [] else match easy f with
    | some g => trail head n g
    | none => []

/-- The frame in which both sides meet. -/
def meet (c : Term) (as bs : List SFrame) : Option SFrame :=
  as.findSome? fun a => (bs.find? (·.pc == a.pc)).bind fun b =>
    match pickAll c a.args b.args, pickAll c a.locals b.locals, pickAll c a.stack b.stack with
    | some args, some locals, some stack => some { a with args, locals, stack }
    | _, _, _ => none

/-- What the branch asks, where it goes if that holds and where otherwise, and the rest of the stack. -/
def forkOf (f : SFrame) (next : Nat) : Instr → Option (Term × Nat × Nat × List SVal)
  | .core (.brfalse t) => match f.stack with
    | v :: s => (zeroTerm v).map (·, t, next, s)
    | _ => none
  | .core (.brtrue t) => match f.stack with
    | v :: s => (zeroTerm v).map (·, next, t, s)
    | _ => none
  | .core (.bcmp c t) => match f.stack with
    | b :: a :: s => (compareTerm c a b).map (·, t, next, s)
    | _ => none
  | .bcmpUn c t => match f.stack with
    | b :: a :: s => (compareUnTerm c a b).map (·, t, next, s)
    | _ => none
  | _ => none

/-- The frame behind a branch whose sides only compute and meet again. -/
def fuse (head : Nat → Bool) (f : SFrame) (w : SWorld) (next : Nat) (instr : Instr) : Option SFrame :=
  if !f.code.regions.isEmpty then none else match forkOf f next instr with
  | some (c, yes, no, s) => if (c.decided w.path).isSome then none else
    meet c (trail head sideLength { f with pc := yes, stack := s }) (trail head sideLength { f with pc := no, stack := s })
  | none => none

/-- A choice in this number: its condition, and the number on each side. -/
def Term.choice : Term → Option (Term × Term × Term)
  | .ite c a b => some (c, a, b)
  | .flag p => some (p, .lit 1, .lit 0)
  | .add x y => match y.choice, x.choice with
    | some (c, a, b), _ => some (c, x.mkAdd a, x.mkAdd b)
    | none, some (c, a, b) => some (c, a.mkAdd y, b.mkAdd y)
    | none, none => none
  | _ => none

/-- The same for a number on the stack. -/
def SVal.choice : SVal → Option (Term × SVal × SVal)
  | .i32 t => t.choice.map fun (c, a, b) => (c, .i32 a, .i32 b)
  | .i64 t => t.choice.map fun (c, a, b) => (c, .i64 a, .i64 b)
  | _ => none

/-- The place on the stack of a number that has to be a constant: the index or the length of an array. One factor of a product, a divisor and the
    amount of a shift need not be one, but only with a constant the result is linear. -/
def Instr.constantAt (stack : List SVal) : Instr → Option Nat
  | .ldelem _ | .ldelemI4 | .ldelemI8 | .ldelemRef | .newarr _ | .num .div | .num .rem | .num .divUn | .num .remUn | .shift _ => some 0
  | .stelem _ | .stelemRef => some 1
  | .core (.binop .mul) | .core (.binop .mulOvf) => match stack with
    | .i32 (.lit _) :: _ | _ :: .i32 (.lit _) :: _ | .i64 (.lit _) :: _ | _ :: .i64 (.lit _) :: _ => none
    | v :: _ => if v.choice.isSome then some 0 else some 1
    | _ => none
  | _ => none

/-- How many choices are taken apart at one instruction. -/
def mostApart : Nat := 9

/-- Goes on once for each side of the choices in the number at this place of the stack. -/
def apartVC (at_ : Nat) : Nat → SFrame → SWorld → (SFrame → SWorld → VC) → VC
  | 0, f, w, k => k f w
  | n + 1, f, w, k => match f.stack[at_]? with
    | some v => match v.choice with
      | some (c, a, b) => branch c w fun yes w => apartVC at_ n { f with stack := f.stack.set at_ (if yes then a else b) } w k
      | none => k f w
    | none => k f w

/-- The instruction finds a constant where it needs one: numbers that two sides of a branch have left differ from path to path again. -/
def constantVC (instr : Instr) (f : SFrame) (w : SWorld) (k : SFrame → SWorld → VC) : VC := match instr.constantAt f.stack with
  | some n => apartVC n mostApart f w k
  | none => k f w

/-- A call: if its paths can be joined, it goes on with `k` once where the call returns, and with `never` where it does not. Otherwise it goes on with `split`,
    once for each path. That is a function so that it is not computed for nothing. -/
def joinVC (callee : SFrame) (w : SWorld) (run : (Option SVal → SWorld → VC) → VC) (never : SWorld → VC) (split : Unit → VC)
    (k : Option SVal → SWorld → VC) : VC :=
  if callee.joins p then match answer (run (answerVC w true)) (run (answerVC w false)) with
    | some (returns, known, t) => branch returns w fun b w => if b then .assume known (k (some (.i32 t.mkFlag)) w) else never w
    | none => split ()
  else split ()

def runVC : Nat → SFrame → SWorld → (Option SVal → SWorld → VC) → VC
  | 0, _, _, _ => .fail
  | fuel + 1, f, w, k => match seek f.code f.pc with
    | none => .fail
    | some (instr, next) => match fuse (fun _ => false) f w next instr with
      | some g => runVC fuel g w k
      | none => constantVC instr f w fun f w => execVC params p f w next instr
        (fun f w => runVC fuel f w k)
        (fun callee w resume made =>
          let goOn := fun v w => runVC fuel (resume.push (made.or v)) w k
          joinVC p callee w (runVC fuel callee w) (fun _ => .fail) (fun _ => runVC fuel callee w goOn) goOn)
        k (runVC fuel)
end

/-! ## The contract -/

def scalarResult : Option Kind → Option SVal → Option (Option (Ty × Term))
  | some .bool, some v => (valueTerm .bool v).map fun t => some (.bool, t)
  | some .int32, some v => (valueTerm .int32 v).map fun t => some (.int32, t)
  | some .int64, some v => (valueTerm .int64 v).map fun t => some (.int64, t)
  | some (.num n), some v => (valueTerm n.ty v).map fun t => some (n.ty, t)
  | some .big, some v | some .dec, some v => (valueTerm .big v).map fun t => some (.big, t)
  | _, _ => some none

/-- `this` is not null. -/
def thisTerm (isStatic : Bool) : List SVal → Term
  | .loc l :: _ => if isStatic then .tt else .not (isNull l)
  | _ => .tt

/-- Everything that is left to show for the rule. -/
def conditions (c : Contract) (p : Program) (fuel : Nat) : VC :=
  match start c.params 0, p.image.method p.image.entry with
  | some (args, types), some m => if c.items.isEmpty = false then .fail else
    VC.prune (.assume types (.assume (thisTerm m.isStatic args) (
      observeAll c.params p args none c.observe ⟨[], [], [], learn (learn [] types true) (thisTerm m.isStatic args) true, [], none⟩ fun env w =>
        match translate env none c.requires with
        | some (.bool, d, v) => given w (d.mkAnd v) fun _ => (
          enterVC p p.image.entry args fun f =>
            runVC c.params p fuel f { w with path := learn w.path (d.mkAnd v) true } fun r w =>
              observeAll c.params p args r c.observe w fun env w => match scalarResult c.returns r with
                | some result => match translate env result c.ensures with
                  | some (.bool, d, v) => .done ((d.mkAnd v).under w.path)
                  | _ => .fail
                | none => .fail)
        | _ => .fail)))
  | _, _ => .fail

end Selvage.Program
