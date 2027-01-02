import Selvage.Program.Entries

/-!
# Conditions about every entry, without "every" (issue 580)

`omega` knows numbers and no quantifier. So each `Term.every` of a condition becomes a name for its truth, and the instances that the proof needs become
assumptions: where it is false, there is a position that refutes it, which gets a name as well; where it is true, the condition holds at the positions named here.
Which positions these are is a guess of the tactic. `instances_sound` proves for any choice that the new condition gives the old one: too few instances leave it open.

With a loop that goes from `i` to `i + 1` this is what ADR-70 asks for: that all entries below `i + 1` meet the condition if those below `i` and the one at `i` do
(`below_next`), and that an entry below the bound meets it (`below_entry`).
-/

namespace Selvage.Program
open Selvage

/-- The position as a number. -/
def Loc.number : Loc → Term
  | .lit n => .lit n
  | .arg i => .arg i
  | .field l f => .field l f
  | .len l => .len l
  | .entry l p => .entry l p
  | .plus a b => .add a.number b.number
  | .minus a b => .sub a.number b.number
  | .over a k => .div a.number k
  | .rest a k => .mod a.number k
  | .cut a k => .quot a.number (.lit k)
  | .item l => .item l
  | .static _ | .target _ => .lit 0

/-- The same term about other places, and with `q` in the place of each `every`. -/
def Term.remap (g : Loc → Option Loc) (q : Loc → Term → Term → Option Term) : Term → Option Term
  | .lit n => some (.lit n)
  | .tt => some .tt
  | .ff => some .ff
  | .arg i => (g (.arg i)).map Loc.number
  | .field l f => (g l).map (.field · f)
  | .addr l => (g l).map .addr
  | .len l => (g l).map .len
  | .item l => (g (.item l)).map Loc.number
  | .entry l p => match g l, g p with
    | some l, some p => some (.entry l p)
    | _, _ => none
  | .every l n p => q l n p
  | .index | .same _ | .count _ _ | .tally => none
  | .div a k => (a.remap g q).map (.div · k)
  | .mod a k => (a.remap g q).map (.mod · k)
  | .char a i => (a.remap g q).map (.char · i)
  | .cap a => (a.remap g q).map .cap
  | .written length a => (a.remap g q).map (.written length)
  | .wrap32 a => (a.remap g q).map .wrap32
  | .wrap64 a => (a.remap g q).map .wrap64
  | .uns32 a => (a.remap g q).map .uns32
  | .uns64 a => (a.remap g q).map .uns64
  | .dec a => (a.remap g q).map .dec
  | .flag a => (a.remap g q).map .flag
  | .not a => (a.remap g q).map .not
  | .add a b => both .add (a.remap g q) (b.remap g q)
  | .sub a b => both .sub (a.remap g q) (b.remap g q)
  | .mul a b => both .mul (a.remap g q) (b.remap g q)
  | .quot a b => both .quot (a.remap g q) (b.remap g q)
  | .band a b => both .band (a.remap g q) (b.remap g q)
  | .ask k a b => both (.ask k) (a.remap g q) (b.remap g q)
  | .eq a b => both .eq (a.remap g q) (b.remap g q)
  | .lt a b => both .lt (a.remap g q) (b.remap g q)
  | .le a b => both .le (a.remap g q) (b.remap g q)
  | .iff a b => both .iff (a.remap g q) (b.remap g q)
  | .and a b => both .and (a.remap g q) (b.remap g q)
  | .or a b => both .or (a.remap g q) (b.remap g q)
  | .join a la b lb => match both Prod.mk (a.remap g q) (la.remap g q), both Prod.mk (b.remap g q) (lb.remap g q) with
    | some (a, la), some (b, lb) => some (.join a la b lb)
    | _, _ => none
  | .ite c a b => match c.remap g q, both Prod.mk (a.remap g q) (b.remap g q) with
    | some c, some (a, b) => some (.ite c a b)
    | _, _ => none
where
  both {α β γ : Type} (f : α → β → γ) : Option α → Option β → Option γ
    | some a, some b => some (f a b)
    | _, _ => none

/-- The entry at `p` of `l`. At a number it is written as the code reads it there; that is the same only if the list is so long, which is known for `of`. -/
def Loc.entryAt (of l : Loc) : Loc → Loc
  | .lit n => if l = of ∧ 0 ≤ n ∧ n < 256 then .field l (entryStep n.toNat) else .entry l (.lit n)
  | p => .entry l p

/-- The entry at the current position is the one at `p`. -/
def Loc.put : Loc → Loc → Loc → Loc
  | .item l, of, p => .entryAt of (l.put of p) p
  | .field l f, of, p => .field (l.put of p) f
  | .len l, of, p => .len (l.put of p)
  | .entry l q, of, p => .entry (l.put of p) (q.put of p)
  | .plus a b, of, p => .plus (a.put of p) (b.put of p)
  | .minus a b, of, p => .minus (a.put of p) (b.put of p)
  | .over a k, of, p => .over (a.put of p) k
  | .rest a k, of, p => .rest (a.put of p) k
  | .cut a k, of, p => .cut (a.put of p) k
  | l, _, _ => l

/-- The same place with the entry at `q` of a list for the one at `p`. -/
def Loc.moved : Loc → Loc → Loc → Loc
  | .entry l r, p, q => .entry (l.moved p q) (if r = p then q else r.moved p q)
  | .item l, p, q => .item (l.moved p q)
  | .field l f, p, q => .field (l.moved p q) f
  | .len l, p, q => .len (l.moved p q)
  | .plus a b, p, q => .plus (a.moved p q) (b.moved p q)
  | .minus a b, p, q => .minus (a.moved p q) (b.moved p q)
  | .over a k, p, q => .over (a.moved p q) k
  | .rest a k, p, q => .rest (a.moved p q) k
  | .cut a k, p, q => .cut (a.moved p q) k
  | l, _, _ => l

/-- Only the arguments before the `n`-th are named. -/
def Loc.under (n : Nat) : Loc → Bool
  | .arg i => Nat.blt i n
  | .field l _ | .len l | .over l _ | .rest l _ | .cut l _ | .item l => l.under n
  | .entry a b | .plus a b | .minus a b => a.under n && b.under n
  | .static _ | .target _ | .lit _ => true

def Loc.kept (n : Nat) (l : Loc) : Option Loc := if l.under n = true then some l else none

/-- A condition about every entry of `of` before `below`. -/
structure Every where
  of : Loc
  below : Term
  body : Term
  deriving Repr, DecidableEq, Lean.ToExpr

def noEvery : Loc → Term → Term → Option Term := fun _ _ _ => none

def positionOf (l : Loc) (n b : Term) : Nat → List Every → Option Nat
  | _, [] => none
  | j, q :: qs => if l = q.of ∧ n = q.below ∧ b = q.body then some j else positionOf l n b (j + 1) qs

/-- The names: argument `n + j` is the position that refutes the `j`-th condition, `Term.same j` whether it holds. -/
def Term.named (n : Nat) (qs : List Every) (t : Term) : Option Term := t.remap (Loc.kept n) fun l b p => (positionOf l b p 0 qs).map sameTrue

def VC.named (n : Nat) (qs : List Every) : VC → VC
  | .done p => match p.named n qs with | some p => .done p | none => .fail
  | .need p v => match p.named n qs with | some p => .need p (v.named n qs) | none => .fail
  | .assume p v => match p.named n qs with | some p => .assume p (v.named n qs) | none => v.named n qs
  | .fork p a b => match p.named n qs with | some p => .fork p (a.named n qs) (b.named n qs) | none => .fail
  | .all _ _ | .fail => .fail

def Loc.within (l : Loc) (n : Term) (p : Loc) : Term := .and (.le (.lit 0) p.number) (.and (.lt p.number (.len l)) (.lt p.number n))

/-- Something that is known: of the `j`-th condition, or of two positions. -/
inductive Fact where
  /-- It holds, or its position refutes it. -/
  | refuted (j : Nat)
  /-- It does not hold, or `p` does not count, or the entry there meets it. -/
  | held (j : Nat) (p : Loc)
  /-- It holds, or the position that refutes it is another one than `p`, or the entry at `p` does not meet it. -/
  | apart (j : Nat) (p : Loc)
  /-- Two positions are different, or what stands at the one stands at the other: the object `a` is a reference to (`addr`), or its number. It is for a search that returns a
      variable of its own, which the invariant says to be the number of entries gone through (issue 572). -/
  | moved (p q a : Loc) (addr : Bool)
  deriving Repr, DecidableEq, Lean.ToExpr

/-- The list, the bound and the condition for the entry at `p`. -/
def Every.at (n : Nat) (q : Every) (p : Loc) : Option (Loc × Term × Term) :=
  match q.of.kept n, q.below.remap (Loc.kept n) noEvery, (q.body.remap (Loc.kept n) noEvery).bind (·.remap (fun l => some (l.put q.of p)) noEvery) with
  | some l, some b, some t => some (l, b, t)
  | _, _, _ => none

def Fact.term (n : Nat) (qs : List Every) : Fact → Option Term
  | .refuted j => (qs[j]?.bind (·.at n (.arg (n + j)))).map fun (l, b, t) => .or (sameTrue j) (.and (l.within b (.arg (n + j))) (.not t))
  | .held j p => (qs[j]?.bind (·.at n p)).map fun (l, b, t) => .or (.not (sameTrue j)) (.or (.not (l.within b p)) t)
  | .apart j p => (qs[j]?.bind (·.at n p)).map fun (_, _, t) => .or (sameTrue j) (.or (.not (.eq (.arg (n + j)) p.number)) (.not t))
  | .moved p q a addr => some (.or (.not (.eq p.number q.number)) (if addr then .eq (.addr a) (.addr (a.moved p q)) else .eq a.number (a.moved p q).number))

/-- The condition without `every`. `n`: more than every argument it names. `qs`: what stands below each `every`. -/
def VC.instances (n : Nat) (qs : List Every) (facts : List Fact) (v : VC) : VC := assumeAll (facts.filterMap (·.term n qs)) (v.named n qs)

/-! ## Soundness -/

section
variable {E F : Env}

theorem number_sound (l : Loc) : E.int l.number = E.position l := by
  induction l with
  | plus a b iha ihb | minus a b iha ihb => simp only [Loc.number, Env.int, Env.position, iha, ihb]
  | over a k ih | rest a k ih | cut a k ih => simp only [Loc.number, Env.int, Env.position, ih]
  | _ => simp only [Loc.number, Env.int, Env.position]

theorem number_prop (l : Loc) : E.prop l.number ↔ False := by
  cases l <;> simp [Loc.number, Env.prop]

/-- The two differ only in the arguments, in the current position and in the names. -/
structure Env.Like (E F : Env) : Prop where
  image : F.image = E.image
  world : F.world = E.world

theorem Env.Like.slot (h : E.Like F) (r : Option Nat) (f : Nat) : F.slot r f = E.slot r f := by simp only [Env.slot, h.image, h.world]
theorem Env.Like.items (h : E.Like F) (r : Option Nat) : F.items r = E.items r := by simp only [Env.items, h.world]

theorem both_spec {α β γ : Type} {f : α → β → γ} {a : Option α} {b : Option β} {c : γ} (h : Term.remap.both f a b = some c) :
    ∃ x y, a = some x ∧ b = some y ∧ c = f x y := by
  unfold Term.remap.both at h
  split at h
  · cases h; exact ⟨_, _, rfl, rfl, rfl⟩
  · cases h

theorem remap_sound (hl : E.Like F) {g : Loc → Option Loc} {q : Loc → Term → Term → Option Term}
    (hg : ∀ l l', g l = some l' → F.loc l' = E.loc l ∧ F.position l' = E.position l)
    (hq : ∀ l n b t, q l n b = some t → F.int t = 0 ∧ (F.prop t ↔ E.prop (.every l n b))) {t : Term} : ∀ {t' : Term}, t.remap g q = some t' →
    F.int t' = E.int t ∧ (F.prop t' ↔ E.prop t) := by
  induction t with
  | index | same | count | tally => intro t' h; cases h
  | lit | tt | ff => intro t' h; cases h; simp [Env.int, Env.prop]
  | arg i =>
    intro t' h; obtain ⟨l, h1, rfl⟩ := Option.map_eq_some_iff.mp h
    exact ⟨by rw [number_sound, (hg _ _ h1).2]; simp only [Env.int, Env.position], by rw [number_prop]; simp [Env.prop]⟩
  | field l f =>
    intro t' h; obtain ⟨l', h1, rfl⟩ := Option.map_eq_some_iff.mp h
    exact ⟨by simp only [Env.int, hl.slot, (hg _ _ h1).1], by simp [Env.prop]⟩
  | addr l =>
    intro t' h; obtain ⟨l', h1, rfl⟩ := Option.map_eq_some_iff.mp h
    exact ⟨by simp only [Env.int, (hg _ _ h1).1], by simp [Env.prop]⟩
  | len l =>
    intro t' h; obtain ⟨l', h1, rfl⟩ := Option.map_eq_some_iff.mp h
    exact ⟨by simp only [Env.int, hl.items, (hg _ _ h1).1], by simp [Env.prop]⟩
  | item l =>
    intro t' h; obtain ⟨l, h1, rfl⟩ := Option.map_eq_some_iff.mp h
    exact ⟨by rw [number_sound, (hg _ _ h1).2]; simp only [Env.int, Env.position], by rw [number_prop]; simp [Env.prop]⟩
  | entry l p =>
    intro t' h; simp only [Term.remap] at h
    split at h
    · rename_i l' p' h1 h2; cases h
      exact ⟨by simp only [Env.int, hl.items, (hg _ _ h1).1, (hg _ _ h2).2], by simp [Env.prop]⟩
    · cases h
  | every l n b =>
    intro t' h
    obtain ⟨h1, h2⟩ := hq _ _ _ _ h
    exact ⟨by rw [h1]; simp [Env.int], h2⟩
  | div a k ih | mod a k ih | cap a ih | written _ a ih | wrap32 a ih | wrap64 a ih | uns32 a ih | uns64 a ih | dec a ih | not a ih =>
    intro t' h; obtain ⟨a', h1, rfl⟩ := Option.map_eq_some_iff.mp h
    obtain ⟨h2, h3⟩ := ih h1
    constructor <;> simp [Env.int, Env.prop, h2, h3]
  | char a i ih =>
    intro t' h; obtain ⟨a', h1, rfl⟩ := Option.map_eq_some_iff.mp h
    exact ⟨by simp only [Env.int, (ih h1).1, hl.world], by simp [Env.prop]⟩
  | flag a ih =>
    intro t' h; obtain ⟨a', h1, rfl⟩ := Option.map_eq_some_iff.mp h
    refine ⟨?_, by simp [Env.prop]⟩
    have h3 := (ih h1).2
    by_cases hp : E.prop a
    · simp [Env.int, hp, h3.mpr hp]
    · simp [Env.int, hp, mt h3.mp hp]
  | ask k a b iha ihb =>
    intro t' h; obtain ⟨a', b', h1, h2, rfl⟩ := both_spec h
    exact ⟨by simp only [Env.int, (iha h1).1, (ihb h2).1, hl.world], by simp [Env.prop]⟩
  | add a b iha ihb | sub a b iha ihb | mul a b iha ihb | quot a b iha ihb | band a b iha ihb | eq a b iha ihb | lt a b iha ihb | le a b iha ihb
  | iff a b iha ihb | and a b iha ihb | or a b iha ihb =>
    intro t' h; obtain ⟨a', b', h1, h2, rfl⟩ := both_spec h
    obtain ⟨h3, h4⟩ := iha h1; obtain ⟨h5, h6⟩ := ihb h2
    constructor <;> simp [Env.int, Env.prop, h3, h4, h5, h6]
  | join a la b lb iha ihla ihb ihlb =>
    intro t' h; simp only [Term.remap] at h
    split at h
    · rename_i a' la' b' lb' h1 h2; cases h
      obtain ⟨_, _, h3, h4, e⟩ := both_spec h1; cases e
      obtain ⟨_, _, h5, h6, e⟩ := both_spec h2; cases e
      exact ⟨by simp only [Env.int, (iha h3).1, (ihla h4).1, (ihb h5).1, (ihlb h6).1, hl.world], by simp [Env.prop]⟩
    · cases h
  | ite c a b ihc iha ihb =>
    intro t' h; simp only [Term.remap] at h
    split at h
    · rename_i c' a' b' h1 h2; cases h
      obtain ⟨_, _, h3, h4, e⟩ := both_spec h2; cases e
      refine ⟨?_, by simp [Env.prop]⟩
      have h5 := (ihc h1).2
      by_cases hp : E.prop c
      · simp [Env.int, hp, h5.mpr hp, (iha h3).1]
      · simp [Env.int, hp, mt h5.mp hp, (ihb h4).1]
    · cases h

/-- A number as the position lies in the list. -/
def Env.Reaches (E : Env) (of p : Loc) : Prop := ∀ n, p = .lit n → 0 ≤ n → n < (E.items (E.loc of)).length

theorem entryAt_sound {of l p : Loc} (h : F.Reaches of p) : F.loc (.entryAt of l p) = F.loc (.entry l p) ∧ F.position (.entryAt of l p) = F.position (.entry l p) := by
  unfold Loc.entryAt
  split
  case h_2 => exact ⟨rfl, rfl⟩
  rename_i n
  split
  case isFalse => exact ⟨rfl, rfl⟩
  rename_i hn
  obtain ⟨rfl, h0, h1⟩ := hn
  have hlen := h n rfl h0
  have hslot : F.slot (F.loc l) (entryStep n.toNat) = ((F.items (F.loc l))[n.toNat]?).getD (.code 0) := by
    unfold Env.slot; unfold Env.items at hlen ⊢
    split at hlen
    · split at hlen
      · rename_i e; simp only [e, entryOf_entryStep (show n.toNat < 256 by omega), Option.bind_some]
      · simp at hlen; omega
    · simp at hlen; omega
  simp only [Env.loc, Env.position, hslot]
  cases (F.items (F.loc l))[n.toNat]? <;> simp [Value.int, Value.address]

theorem put_sound {of p : Loc} {k : Nat} (hp : (F.position p).toNat = k) (hof : F.Reaches of p) (l : Loc) :
    F.loc (l.put of p) = Env.loc { F with index := k } l ∧ F.position (l.put of p) = Env.position { F with index := k } l := by
  have slot (r : Option Nat) (f : Nat) : Env.slot { F with index := k } r f = F.slot r f := rfl
  have items (r : Option Nat) : Env.items { F with index := k } r = F.items r := rfl
  induction l with
  | item l ih => simp only [Loc.put, entryAt_sound hof, Env.loc, Env.position, hp, ih.1, items, and_self]
  | field l f ih => simp only [Loc.put, Env.loc, Env.position, ih.1, slot, and_self]
  | len l ih => simp only [Loc.put, Env.loc, Env.position, ih.1, items, and_self]
  | entry l q ihl ihq => simp only [Loc.put, Env.loc, Env.position, ihl.1, ihq.2, items, and_self]
  | plus a b iha ihb | minus a b iha ihb => simp only [Loc.put, Env.loc, Env.position, iha.2, ihb.2, and_self]
  | over a k ih | rest a k ih | cut a k ih => simp only [Loc.put, Env.loc, Env.position, ih.2, and_self]
  | _ => simp only [Loc.put, Env.loc, Env.position, and_self]

theorem moved_sound {p q : Loc} (h : E.position p = E.position q) (l : Loc) : E.loc (l.moved p q) = E.loc l ∧ E.position (l.moved p q) = E.position l := by
  induction l with
  | entry l r ihl ihr =>
    have hr : E.position (if r = p then q else r.moved p q) = E.position r := by
      split
      · rename_i e; rw [e, h]
      · exact ihr.2
    simp only [Loc.moved, Env.loc, Env.position, ihl.1, hr, and_self]
  | item l ih | field l f ih | len l ih => simp only [Loc.moved, Env.loc, Env.position, ih.1, and_self]
  | plus a b iha ihb | minus a b iha ihb => simp only [Loc.moved, Env.loc, Env.position, iha.2, ihb.2, and_self]
  | over a k ih | rest a k ih | cut a k ih => simp only [Loc.moved, Env.loc, Env.position, ih.2, and_self]
  | _ => simp only [Loc.moved, and_self]

/-- What belongs to the names of a condition. -/
structure Named (n : Nat) (qs : List Every) (E F : Env) : Prop where
  like : E.Like F
  index : F.index = E.index
  args : ∀ i, i < n → (F.args[i]?.map Value.int).getD 0 = (E.args[i]?.map Value.int).getD 0 ∧ (F.args[i]?.map Value.address).join = (E.args[i]?.map Value.address).join
  same : ∀ j q, qs[j]? = some q → (F.same j = true ↔ E.prop (.every q.of q.below q.body))
  witness : ∀ j q, qs[j]? = some q → ¬ E.prop (.every q.of q.below q.body) →
    ∃ i : Nat, F.int (.arg (n + j)) = i ∧ i < (E.items (E.loc q.of)).length ∧ (i : Int) < E.int q.below ∧ ¬ Env.prop { E with index := i } q.body

theorem before_sound {n : Nat} (hl : E.Like F) (hi : F.index = E.index)
    (ha : ∀ i, i < n → (F.args[i]?.map Value.int).getD 0 = (E.args[i]?.map Value.int).getD 0 ∧ (F.args[i]?.map Value.address).join = (E.args[i]?.map Value.address).join)
    {l : Loc} (h : l.under n = true) : F.loc l = E.loc l ∧ F.position l = E.position l := by
  induction l with
  | arg i => simp only [Env.loc, Env.position, ha i (Nat.blt_eq.mp h), and_self]
  | field l f ih => simp only [Env.loc, Env.position, hl.slot, (ih h).1, and_self]
  | static t => simp only [Env.loc, Env.position, hl.world, and_self]
  | target t => simp only [Env.loc, Env.position, hl.world, and_self]
  | item l ih => simp only [Env.loc, Env.position, hl.items, (ih h).1, hi, and_self]
  | entry l p ihl ihp =>
    simp only [Loc.under, Bool.and_eq_true] at h
    simp only [Env.loc, Env.position, hl.items, (ihl h.1).1, (ihp h.2).2, and_self]
  | lit n => simp only [Env.loc, Env.position, and_self]
  | len l ih => simp only [Env.loc, Env.position, hl.items, (ih h).1, and_self]
  | plus a b iha ihb | minus a b iha ihb =>
    simp only [Loc.under, Bool.and_eq_true] at h
    simp only [Env.loc, Env.position, (iha h.1).2, (ihb h.2).2, and_self]
  | over a k ih | rest a k ih | cut a k ih => simp only [Env.loc, Env.position, (ih h).2, and_self]

theorem kept_sound {n : Nat} (hl : E.Like F) (hi : F.index = E.index)
    (ha : ∀ i, i < n → (F.args[i]?.map Value.int).getD 0 = (E.args[i]?.map Value.int).getD 0 ∧ (F.args[i]?.map Value.address).join = (E.args[i]?.map Value.address).join)
    (l l' : Loc) (h : l.kept n = some l') : F.loc l' = E.loc l ∧ F.position l' = E.position l := by
  unfold Loc.kept at h
  split at h
  · cases h; exact before_sound hl hi ha (by assumption)
  · cases h

theorem positionOf_spec {l : Loc} {b p : Term} : ∀ {qs : List Every} {j m : Nat}, positionOf l b p j qs = some m → j ≤ m ∧ qs[m - j]? = some ⟨l, b, p⟩
  | [], _, _, h => by cases h
  | q :: qs, j, m, h => by
    simp only [positionOf] at h
    split at h
    · rename_i e; cases h; obtain ⟨rfl, rfl, rfl⟩ := e; simp
    · obtain ⟨h1, h2⟩ := positionOf_spec h
      exact ⟨by omega, by rw [show m - j = (m - (j + 1)) + 1 by omega]; simpa using h2⟩

theorem names_sound {n : Nat} {qs : List Every} (h : Named n qs E F) {t t' : Term} (ht : t.named n qs = some t') : F.int t' = E.int t ∧ (F.prop t' ↔ E.prop t) := by
  refine remap_sound h.like (kept_sound h.like h.index h.args) (fun l b p t hq => ?_) ht
  obtain ⟨j, hj, rfl⟩ := Option.map_eq_some_iff.mp hq
  obtain ⟨_, hj⟩ := positionOf_spec hj
  exact ⟨by simp [sameTrue, Env.int], by rw [prop_same.1]; exact h.same _ _ (by simpa using hj)⟩

theorem named_holds {n : Nat} {qs : List Every} (h : Named n qs E F) : ∀ {v : VC}, (v.named n qs).holds F → v.holds E
  | .fail, hv => hv
  | .all _ _, hv => hv.elim
  | .done p, hv => by
    simp only [VC.named] at hv; split at hv
    · rename_i hp; exact (names_sound h hp).2.mp hv
    · exact hv.elim
  | .need p v, hv => by
    simp only [VC.named] at hv; split at hv
    · rename_i hp; exact ⟨(names_sound h hp).2.mp hv.1, fun hq => named_holds h (hv.2 ((names_sound h hp).2.mpr hq))⟩
    · exact hv.elim
  | .assume p v, hv => by
    simp only [VC.named] at hv; split at hv
    · rename_i hp; exact fun hq => named_holds h (hv ((names_sound h hp).2.mpr hq))
    · exact fun _ => named_holds h hv
  | .fork p a b, hv => by
    simp only [VC.named] at hv; split at hv
    · rename_i hp
      exact ⟨fun hq => named_holds h (hv.1 ((names_sound h hp).2.mpr hq)), fun hq => named_holds h (hv.2 (mt (names_sound h hp).2.mp hq))⟩
    · exact hv.elim

/-- The body at a position, and what the names say about it. -/
theorem body_sound {n : Nat} {qs : List Every} (h : Named n qs E F) {t t' : Term} {of p : Loc} {k : Nat} (hk : (F.position p).toNat = k) (hof : F.Reaches of p)
    (ht : (t.remap (Loc.kept n) noEvery).bind (·.remap (fun l => some (l.put of p)) noEvery) = some t') : F.prop t' ↔ Env.prop { E with index := k } t := by
  obtain ⟨u, h1, h2⟩ := Option.bind_eq_some_iff.mp ht
  rw [(remap_sound (E := { F with index := k }) (F := F) ⟨rfl, rfl⟩ (fun l l' e => by cases e; exact put_sound hk hof l) (by intro _ _ _ _ h; cases h) h2).2]
  exact (remap_sound (E := { E with index := k }) (F := { F with index := k }) ⟨h.like.image, h.like.world⟩
    (kept_sound ⟨h.like.image, h.like.world⟩ rfl h.args) (by intro _ _ _ _ h; cases h) h1).2

theorem inside_prop {l : Loc} {b : Term} {p : Loc} : F.prop (l.within b p) ↔ 0 ≤ F.position p ∧ F.position p < (F.items (F.loc l)).length ∧ F.position p < F.int b := by
  simp only [Loc.within, Env.prop, number_sound]; simp only [Env.int]

theorem bound_sound {n : Nat} {qs : List Every} (h : Named n qs E F) {b b' : Term} (hb : b.remap (Loc.kept n) noEvery = some b') : F.int b' = E.int b :=
  (remap_sound h.like (kept_sound h.like h.index h.args) (by intro _ _ _ _ h; cases h) hb).1

theorem at_sound {n : Nat} {qs : List Every} (h : Named n qs E F) {q : Every} {p l : Loc} {b t : Term} (ht : q.at n p = some (l, b, t)) :
    (F.prop (l.within b p) ↔ 0 ≤ F.position p ∧ F.position p < (E.items (E.loc q.of)).length ∧ F.position p < E.int q.below)
      ∧ ((∀ n, p = .lit n → 0 ≤ n → n < (E.items (E.loc q.of)).length) → (F.prop t ↔ Env.prop { E with index := (F.position p).toNat } q.body)) := by
  unfold Every.at at ht
  split at ht
  case h_2 => cases ht
  rename_i l b t h1 h2 h3
  cases ht
  have hl := (kept_sound h.like h.index h.args _ _ h1).1
  have he : l = q.of := by unfold Loc.kept at h1; split at h1 <;> cases h1; rfl
  subst he
  exact ⟨by rw [inside_prop, hl, h.like.items, bound_sound h h2], fun hr => body_sound h rfl (fun n hn h0 => by rw [h.like.items, hl]; exact hr n hn h0) h3⟩

theorem fact_sound {n : Nat} {qs : List Every} (h : Named n qs E F) {f : Fact} {t : Term} (ht : f.term n qs = some t) : F.prop t := by
  cases f with
  | refuted j =>
    obtain ⟨⟨l, b, t⟩, h0, rfl⟩ := Option.map_eq_some_iff.mp ht
    obtain ⟨q, hq, ha⟩ := Option.bind_eq_some_iff.mp h0
    simp only [Env.prop, prop_same.1, h.same j q hq, (at_sound h ha).1, (at_sound h ha).2 (fun _ hn => by cases hn)]
    by_cases he : E.prop (.every q.of q.below q.body)
    · exact .inl he
    obtain ⟨i, hi, hlen, hb, hp⟩ := h.witness j q hq he
    have hi : F.position (.arg (n + j)) = i := by rw [← hi]; simp only [Env.int, Env.position]
    rw [hi]
    exact .inr ⟨⟨Int.natCast_nonneg i, by omega, hb⟩, hp⟩
  | held j p =>
    obtain ⟨⟨l, b, t⟩, h0, rfl⟩ := Option.map_eq_some_iff.mp ht
    obtain ⟨q, hq, ha⟩ := Option.bind_eq_some_iff.mp h0
    simp only [Env.prop, prop_same.1, h.same j q hq, (at_sound h ha).1]
    by_cases he : E.prop (.every q.of q.below q.body)
    · refine .inr ?_
      by_cases hw : 0 ≤ F.position p ∧ F.position p < (E.items (E.loc q.of)).length ∧ F.position p < E.int q.below
      · simp only [Env.prop] at he
        exact .inr (((at_sound h ha).2 fun n hn _ => by rw [hn] at hw; simpa only [Env.position] using hw.2.1).mpr (he _ (by omega) (by omega)))
      · exact .inl hw
    · exact .inl he
  | apart j p =>
    obtain ⟨⟨l, b, t⟩, h0, rfl⟩ := Option.map_eq_some_iff.mp ht
    obtain ⟨q, hq, ha⟩ := Option.bind_eq_some_iff.mp h0
    simp only [Env.prop, prop_same.1, h.same j q hq, number_sound]
    by_cases he : E.prop (.every q.of q.below q.body)
    · exact .inl he
    obtain ⟨i, hi, hlen, _, hp⟩ := h.witness j q hq he
    rw [hi]
    by_cases hk : (i : Int) = F.position p
    · exact .inr (.inr (by rw [(at_sound h ha).2 fun n hn _ => by rw [hn] at hk; simp only [Env.position] at hk; omega, ← hk]; exact hp))
    · exact .inr (.inl hk)
  | moved p q a addr =>
    cases ht
    simp only [Env.prop, number_sound]
    by_cases hk : F.position p = F.position q
    · refine .inr ?_
      obtain ⟨h1, h2⟩ := moved_sound hk a
      cases addr
      · simp only [Bool.false_eq_true, ite_false, Env.prop, number_sound, h2]
      · simp only [ite_true, Env.prop, Env.int, h1]
    · exact .inl hk

open Classical in
/-- The names exist. -/
theorem named_exists (E : Env) (n : Nat) (qs : List Every) : ∃ F, Named n qs E F := by
  let refutes (j i : Nat) : Prop := ∃ q, qs[j]? = some q ∧ i < (E.items (E.loc q.of)).length ∧ (i : Int) < E.int q.below ∧ ¬ Env.prop { E with index := i } q.body
  let at_ (j : Nat) : Nat := if h : ∃ i, refutes j i then Classical.choose h else 0
  let args : List Value := (List.range n).map (fun i => E.args[i]?.getD (.code 0)) ++ (List.range qs.length).map fun j => .big (at_ j)
  refine ⟨{ E with args, same := fun j => decide (∃ q, qs[j]? = some q ∧ E.prop (.every q.of q.below q.body)) }, ⟨rfl, rfl⟩, rfl, fun i hi => ?_, fun j q hq => ?_, fun j q hq hn => ?_⟩
  · have : args[i]? = some (E.args[i]?.getD (.code 0)) := by
      simp only [args]; rw [List.getElem?_append_left (by simpa using hi)]; simp [List.getElem?_range hi]
    simp only [this]
    cases E.args[i]? <;> simp [Value.int, Value.address]
  · simp only [decide_eq_true_eq, hq, Option.some.injEq, exists_eq_left']
  · have hj : j < qs.length := (List.getElem?_eq_some_iff.mp hq).1
    have : args[n + j]? = some (.big (at_ j)) := by
      simp only [args]; rw [List.getElem?_append_right (by simp)]; simp [List.getElem?_range hj]
    have hex : ∃ i, refutes j i := by
      simp only [Env.prop, Classical.not_forall] at hn
      obtain ⟨i, h1, h2, h3⟩ := hn
      exact ⟨i, q, hq, h1, h2, h3⟩
    have hat : at_ j = Classical.choose hex := by simp only [at_, hex, dite_true]
    obtain ⟨q', hq', h1, h2, h3⟩ := Classical.choose_spec hex
    rw [hq] at hq'; cases hq'
    refine ⟨Classical.choose hex, ?_, h1, h2, h3⟩
    simp only [Env.int, this, hat, Option.map_some, Option.getD_some, Value.int]

theorem instances_sound {n : Nat} {qs : List Every} {facts : List Fact} {v : VC} (h : ∀ F, (v.instances n qs facts).holds F) (E : Env) : v.holds E := by
  obtain ⟨F, hF⟩ := named_exists E n qs
  refine named_holds hF (assumeAll_sound (h F) fun t ht => ?_)
  obtain ⟨f, _, ht⟩ := List.mem_filterMap.mp ht
  exact fact_sound hF ht
end

end Selvage.Program
