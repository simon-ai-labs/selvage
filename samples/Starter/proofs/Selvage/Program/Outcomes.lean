import Selvage.Program.Conditions
import Selvage.Program.Statements

/-!
# Exceptions as a result, and loops with an invariant (ADR-12)

`runVC` knows one good end of a run: the method returns. This layer adds two things on top of it and leaves it as it is.

A run may end in an exception that the rule asks for, or a handler of the program goes on after it (ADR-26). Before each instruction, `raises` lists what makes it raise an
exception; that `exec` then ends so is `raise_sound`, and everything else is `exec_sound`.

A run may be cut at the head of a loop of the method itself. The invariant is shown there, and a second run starts at the
head from any state with the invariant, see `Invariants.lean`.
-/

namespace Selvage.Program
open Selvage

/-! ## What raises an exception -/

/-- The instruction raises `exn` if the term has this truth value. -/
structure Raise where
  term : Term
  value : Bool
  exn : Exn

def nullAt : SVal → List Raise
  | .null => [⟨.tt, true, .nullReference⟩]
  | .loc l => [⟨isNull l, true, .nullReference⟩]
  | _ => []

def numRaises (op : NumOp) (wide : Bool) (a b : Term) : List Raise :=
  match op with
  | .div => [⟨b.mkEq (.lit 0), true, .divideByZero⟩, ⟨(a.mkQuot b).fits wide, false, .overflow⟩]
  | .rem => [⟨b.mkEq (.lit 0), true, .divideByZero⟩]
  | .divUn | .remUn => [⟨(b.unsigned wide).mkEq (.lit 0), true, .divideByZero⟩]
  | _ => [⟨(numTerm op wide a b).1, false, .overflow⟩]

def binRaises : Cil.BinOp → SVal → SVal → List Raise
  | .addOvf, .i32 a, .i32 b => [⟨(a.mkAdd b).fits32, false, .overflow⟩]
  | .addOvf, .i64 a, .i64 b => [⟨(a.mkAdd b).fits64, false, .overflow⟩]
  | .subOvf, .i32 a, .i32 b => [⟨(a.mkSub b).fits32, false, .overflow⟩]
  | .subOvf, .i64 a, .i64 b => [⟨(a.mkSub b).fits64, false, .overflow⟩]
  | .mulOvf, .i32 a, .i32 b => [⟨(a.mkMul b).fits32, false, .overflow⟩]
  | .mulOvf, .i64 a, .i64 b => [⟨(a.mkMul b).fits64, false, .overflow⟩]
  | _, _, _ => []

/-- How many entries there are, where the instruction asks for the length: an array, or with `list` a list. -/
def lengthOf (params : List Kind) (p : Program) (w : SWorld) (list : Bool) : SVal → Option (Term × Kind)
  | .loc l => match locItems p.image params l with
    | some (b, e) => if b = list then some (.len l, e) else none
    | none => none
  | .new n => match w.news[n]? with
    | some (.items b e vs) => if b = list then some (.lit vs.length, e) else none
    | some (.grown e length _) => if list then some (length, e) else none
    | _ => none
  | _ => none

/-- Reading an entry (ADR-61): null comes before the index. -/
def entryRaises (params : List Kind) (p : Program) (w : SWorld) (list : Bool) (outside : Exn) (k : Kind) : List SVal → List Raise
  | .i32 t :: v :: _ => nullAt v ++ match lengthOf params p w list v with
    | some (n, e) => if k.size = e.size then [⟨(Term.mkLe (.lit 0) t).mkAnd (t.mkLt n), false, outside⟩] else []
    | none => []
  | _ => []

/-- Replacing an entry of a list (ADR-81): null comes before the index. -/
def listSetRaises (params : List Kind) (p : Program) (w : SWorld) (k : Kind) : List SVal → List Raise
  | _ :: .i32 t :: v :: _ => nullAt v ++ match lengthOf params p w true v with
    | some (n, e) => if e = k then [⟨(Term.mkLe (.lit 0) t).mkAnd (t.mkLt n), false, .argumentOutOfRange⟩] else []
    | none => []
  | _ => []

/-- In the order in which the instruction checks. Not complete: what is missing here is not proven. -/
def raises (params : List Kind) (p : Program) (w : SWorld) (pending : Option Pending) (stack : List SVal) : Instr → List Raise
  | .core (.binop op) => match stack with
    | b :: a :: _ => binRaises op a b
    | _ => []
  | .convOvfI4 => match stack with
    | .i64 a :: _ => [⟨a.fits32, false, .overflow⟩]
    | _ => []
  | .num op => match stack with
    | b :: a :: _ => match a.num, b.num with
      | some (wa, a), some (wb, b) => if wa = wb then numRaises op wa a b else []
      | _, _ => []
    | _ => []
  | .convOvf t un => match stack with
    | a :: _ => match a.num with
      | some (wide, a) => [⟨(if un then a.unsigned wide else a).between t.range, false, .overflow⟩]
      | none => []
    | _ => []
  | .ldfld _ | .ldlen => match stack with
    | v :: _ => nullAt v
    | _ => []
  | .stfld _ => match stack with
    | _ :: o :: _ => nullAt o
    | _ => []
  | .callvirt t => match p.image.method t with
    | some m => match spop m.params.length stack with
      | some (this :: _, _) => nullAt this
      | _ => []
    | none => match assoc p.image.externals t with
      | some (.delegateInvoke ps _) => match spop (ps.length + 1) stack with
        | some (this :: _, _) => nullAt this
        | _ => []
      | some .listCount => match stack with
        | v :: _ => nullAt v
        | _ => []
      | some (.listItem k outside) => entryRaises params p w true outside k stack
      | some (.listAdd _) => match stack with
        | _ :: v :: _ => nullAt v
        | _ => []
      | some (.listSet k) => listSetRaises params p w k stack
      | _ => []
  | .newobj t => match p.image.method t, assoc p.image.externals t, stack with
    | none, some (.listNew _ true), .i32 n :: _ => [⟨n.mkLt (.lit 0), true, .argumentOutOfRange⟩]
    | _, _, _ => []
  | .ldelem t => entryRaises params p w false .indexOutOfRange (.num t) stack
  | .ldelemI4 => entryRaises params p w false .indexOutOfRange .int32 stack
  | .ldelemI8 => entryRaises params p w false .indexOutOfRange .int64 stack
  | .ldelemRef => entryRaises params p w false .indexOutOfRange (.ref none) stack
  | .call t => match p.image.method t, assoc p.image.externals t, stack with
    | none, some (.big (.toInt wide)), .big a :: _ => [⟨a.fits wide, false, .overflow⟩]
    | none, some (.big .decAdd), .big b :: .big a :: _ => [⟨(a.mkAdd b).fitsDec, false, .overflow⟩]
    | none, some (.big .decSub), .big b :: .big a :: _ => [⟨(a.mkSub b).fitsDec, false, .overflow⟩]
    | _, _, _ => []
  | .tryGet _ _ => match stack with
    | key :: .loc l :: _ => ⟨isNull l, true, .nullReference⟩ :: (match key with
      | .null => [⟨.tt, true, .argumentNull⟩]
      | .loc q => [⟨isNull q, true, .argumentNull⟩]
      | _ => [])
    | _ :: .null :: _ => [⟨.tt, true, .nullReference⟩]
    | _ => []
  | .throwNew e => [⟨.tt, true, e⟩]
  | .throw => [⟨.tt, true, .other⟩]
  | .endfinally => match pending with
    | some (.raising e) => [⟨.tt, true, e⟩]
    | _ => []
  | .rethrow => match pending with
    | some (.caught e) => [⟨.tt, true, e⟩]
    | _ => []
  | .endfilter => match pending, stack with
    | some (.filtering e), [.i32 a] => [⟨a.mkEq (.lit 0), true, e⟩]
    | _, _ => []
  | _ => []

/-- The first entry whose term has its value decides. -/
inductive Raised (E : Env) : List Raise → Exn → Prop where
  | here {r : Raise} {rs : List Raise} : (r.value = true ↔ E.prop r.term) → Raised E (r :: rs) r.exn
  | there {r : Raise} {rs : List Raise} {e : Exn} : ¬ (r.value = true ↔ E.prop r.term) → Raised E rs e → Raised E (r :: rs) e

/-- Goes on where nothing is raised, and ends in `thrown` where something is. -/
def raisesVC (thrown : Exn → SWorld → VC) : List Raise → SWorld → (SWorld → VC) → VC
  | [], w, k => k w
  | r :: rs, w, k => branch r.term w fun b w => if b = r.value then thrown r.exn w else raisesVC thrown rs w k

section
variable {E : Env} {p : Program}

theorem raisesVC_sound {thrown : Exn → SWorld → VC} {W : World} {k : SWorld → VC} (rs : List Raise) {w : SWorld} (hr : Rep E w W)
    (h : (raisesVC thrown rs w k).holds E) :
    (∃ e w', Raised E rs e ∧ w.Same w' ∧ Rep E w' W ∧ (thrown e w').holds E) ∨ ∃ w', w.Same w' ∧ Rep E w' W ∧ (k w').holds E := by
  induction rs generalizing w with
  | nil => exact .inr ⟨w, .refl w, hr, h⟩
  | cons r rs ih =>
    obtain ⟨b, w1, hs, hp, hb, h⟩ := branch_sound hr.path h
    have hr1 := hr.same hs hp
    split at h
    · rename_i hv; exact .inl ⟨_, w1, .here (by rw [← hv]; exact hb), hs, hr1, h⟩
    · rename_i hv
      have hn : ¬ (r.value = true ↔ E.prop r.term) := by
        intro hc; apply hv; rw [Bool.eq_iff_iff]; exact hb.trans hc.symm
      rcases ih hr1 h with ⟨e, w2, h1, h2, h3, h4⟩ | ⟨w2, h1, h2, h3⟩
      · exact .inl ⟨e, w2, .there hn h1, hs.trans h2, h3, h4⟩
      · exact .inr ⟨w2, hs.trans h1, h2, h3⟩

theorem Raised.nil {e : Exn} (h : Raised E [] e) : False := by cases h

theorem Raised.one {r : Raise} {e : Exn} (h : Raised E [r] e) : e = r.exn ∧ (r.value = true ↔ E.prop r.term) := by
  cases h with
  | here h => exact ⟨rfl, h⟩
  | there _ h => exact h.nil.elim

theorem null_raised {v : SVal} {e : Exn} (h : Raised E (nullAt v) e) : e = .nullReference ∧ v.den E = .ref none := by
  unfold nullAt at h
  split at h
  · exact ⟨h.one.1, rfl⟩
  · rename_i l
    have h' := h.one
    refine ⟨h'.1, ?_⟩
    have := h'.2.mp rfl
    rw [isNull_iff] at this
    simp [SVal.den, this]
  · exact h.nil.elim

theorem numTerm_raised {op : NumOp} {w : Bool} {a b : Term} {x y : Cil.SVal} (hx : wide x = w) (hy : wide y = w) (ha : signed x = E.int a)
    (hb : signed y = E.int b) (hua : unsigned x = E.int (a.unsigned w)) (hub : unsigned y = E.int (b.unsigned w)) {e : Exn}
    (h : Raised E (numRaises op w a b) e) : numOp op x y = .error .overflow ∧ op.fault y = e := by
  have zero (t : Term) : E.prop (t.mkEq (.lit 0)) ↔ E.int t = 0 := by rw [prop_mkEq]; simp [Env.int]
  have range (t : Term) (h : ¬ E.prop ((Term.mkLe (.lit 0) t).mkAnd (Term.mkLt t (.lit (if w then 18446744073709551616 else 4294967296))))) :
      unsignedRange w (E.int t) = false := by
    rw [prop_mkAnd, prop_mkLe, prop_mkLt] at h
    rw [← Bool.not_eq_true]
    simpa [unsignedRange, Env.int] using h
  unfold numOp NumOp.fault
  rw [hx, hy, ha, hb, hua, hub]
  cases op <;> simp only [numRaises, numTerm] at h ⊢
  iterate 3
    obtain ⟨he, h⟩ := h.one
    have := range _ (fun hp => Bool.false_ne_true (h.mpr hp))
    simp only [int_mkAdd, int_mkSub, int_mkMul] at this
    simp [this, he]
  · cases h with
    | here h => have := (zero b).mp (h.mp rfl); simp [this]
    | there hz h =>
      obtain ⟨he, h⟩ := h.one
      have hz : ¬ E.int b = 0 := by rw [← zero b]; simpa using hz
      have : signedRange w ((E.int a).tdiv (E.int b)) = false := by
        rw [← Bool.not_eq_true, ← int_mkQuot, ← fits_sound]; simpa using h
      simp [hz, this, he]
  all_goals
    obtain ⟨he, h⟩ := h.one
    have := (zero _).mp (h.mp rfl)
    simp [this, he]

theorem binop_raised {n : Nat} {op : Cil.BinOp} {a b : SVal} (hv : a.Ok E n) (hu : b.Ok E n) {e : Exn} (h : Raised E (binRaises op a b) e) :
    binop op (a.den E) (b.den E) = .error .overflow ∧ e = .overflow := by
  have f32 {n : Int} (h : ¬ In32 n) : Cil.test (Cil.Fits32 n) = false := by simp only [Cil.test, decide_eq_false_iff_not]; unfold In32 at h; unfold Cil.Fits32; omega
  have f64 {n : Int} (h : ¬ In64 n) : Cil.test (Cil.Fits64 n) = false := by simp only [Cil.test, decide_eq_false_iff_not]; unfold In64 at h; unfold Cil.Fits64; omega
  unfold binRaises at h
  split at h
  case h_7 => exact h.nil.elim
  all_goals
    obtain ⟨he, h⟩ := h.one
    refine ⟨?_, he⟩
    simp only [Bool.false_eq_true, false_iff, prop_fits32, prop_fits64, int_mkAdd, int_mkSub, int_mkMul] at h
    first
      | (simp only [SVal.den, binop, Cil.binop, toInt_ofInt32 hv, toInt_ofInt32 hu, f32 h]; rfl)
      | (simp only [SVal.den, binop, Cil.binop, toInt_ofInt64 hv, toInt_ofInt64 hu, f64 h]; rfl)

theorem Raised.append {as bs : List Raise} {e : Exn} (h : Raised E (as ++ bs) e) : Raised E as e ∨ Raised E bs e := by
  induction as with
  | nil => exact .inr h
  | cons a as ih =>
    cases h with
    | here h => exact .inl (.here h)
    | there hn h => exact (ih h).imp (.there hn) id

/-- An index outside of an array or a list whose length is known, or null in its place, which is the first question. -/
theorem outside_raised {w : SWorld} {W : World} (hi : p.image = E.image) (hE : E.world.Ok E.image) (hr : Rep E w W) {list : Bool} {outside : Exn} {el : Kind} {t n : Term} {v : SVal}
    (ht : In32 (E.int t)) (hv : v.Ok E w.news.length) (hl : lengthOf E.params p w list v = some (n, el)) {e : Exn}
    (h : Raised E (nullAt v ++ [⟨(Term.mkLe (.lit 0) t).mkAnd (t.mkLt n), false, outside⟩]) e) :
    v.den E = .ref none ∧ e = .nullReference ∨
      ∃ a vs, v.den E = .ref (some a) ∧ W.heap[a]? = some (.items list el vs) ∧ vs.length ≤ (BitVec.ofInt 32 (E.int t)).toNat ∧ e = outside := by
  have hfirst := h
  rcases h.append with h | h
  · exact .inl ⟨(null_raised h).2, (null_raised h).1⟩
  obtain ⟨he, h⟩ := h.one
  simp only [Bool.false_eq_true, false_iff, prop_mkAnd, prop_mkLe, prop_mkLt] at h
  have h0 : E.int (.lit 0) = 0 := by simp only [Env.int]
  rw [h0] at h
  have hidx (m : Nat) (hm : m ≤ 0x7FFFFFC7) (hn : E.int n = m) : m ≤ (BitVec.ofInt 32 (E.int t)).toNat := by
    have := toNat_ofInt32 (E.int t); unfold In32 at ht; omega
  unfold lengthOf at hl
  split at hl
  · rename_i l
    split at hl
    case h_2 => cases hl
    rename_i b el' hli
    split at hl
    case isFalse => cases hl
    rename_i hb
    subst hb
    simp only [Option.some.injEq, Prod.mk.injEq] at hl; obtain ⟨rfl, rfl⟩ := hl
    cases ha : E.loc l with
    | none =>
      simp only [nullAt, List.cons_append, List.nil_append] at hfirst
      cases hfirst with
      | here _ => exact .inl ⟨by simp [SVal.den, ha], rfl⟩
      | there hq _ => exact absurd ((isNull_iff ..).mpr ha) (by simpa using hq)
    | some a =>
      rw [hi] at hli
      obtain ⟨vs, hvs⟩ := hv.2 _ _ hli a ha
      exact .inr ⟨a, vs, by simp [SVal.den, ha], hr.arrays a _ _ _ hvs, hidx _ (hE.arrays a _ _ _ hvs).1 (by simp only [Env.int, items_eq ha hvs]), he⟩
  · rename_i m
    split at hl
    case h_3 => cases hl
    · rename_i b el' vs hm
      split at hl
      case isFalse => cases hl
      rename_i hb; subst hb
      simp only [Option.some.injEq, Prod.mk.injEq] at hl; obtain ⟨rfl, rfl⟩ := hl
      obtain ⟨O, hO, rfl⟩ := hr.news m _ hm
      exact .inr ⟨_, _, rfl, hO, by rw [List.length_map]; exact hidx _ (hr.newsOk _ (List.mem_of_getElem? hm)).1 (by simp only [Env.int]), he⟩
    · rename_i el' length front hm
      split at hl
      case isFalse => cases hl
      rename_i hb; subst hb
      simp only [Option.some.injEq, Prod.mk.injEq] at hl; obtain ⟨rfl, rfl⟩ := hl
      obtain ⟨O, hO, vs, rfl, hlen, hmax, _⟩ := hr.news m _ hm
      exact .inr ⟨_, _, rfl, hO, hidx _ hmax hlen.symm, he⟩
  · cases hl

theorem entry_raised {w : SWorld} {W : World} (hi : p.image = E.image) (hE : E.world.Ok E.image) (hr : Rep E w W) {list : Bool} {outside : Exn} {k : Kind} {stack : List SVal}
    (hs : AllOk E w.news.length stack) {e : Exn} (h : Raised E (entryRaises E.params p w list outside k stack) e) :
    ∃ n v s, stack.map (SVal.den E) = .num (.i32 n) :: v :: s ∧ (v = .ref none ∧ e = .nullReference ∨
      ∃ a, v = .ref (some a) ∧ element W.heap list k a n = some none ∧ e = outside) := by
  unfold entryRaises at h
  split at h
  case h_2 => exact h.nil.elim
  refine ⟨_, _, _, rfl, ?_⟩
  split at h
  · rename_i hl
    split at h
    · rename_i hsize
      rcases outside_raised hi hE hr hs.head hs.tail.head hl h with h | ⟨a, vs, h1, h2, h3, h4⟩
      · exact .inl h
      · exact .inr ⟨a, h1, by simp only [element, h2, hsize, and_self, ite_true, List.getElem?_eq_none h3], h4⟩
    · rw [List.append_nil] at h; exact .inl ⟨(null_raised h).2, (null_raised h).1⟩
  · rw [List.append_nil] at h; exact .inl ⟨(null_raised h).2, (null_raised h).1⟩

theorem listSet_raised {w : SWorld} {W : World} (hi : p.image = E.image) (hE : E.world.Ok E.image) (hr : Rep E w W) {k : Kind} {stack : List SVal}
    (hs : AllOk E w.news.length stack) {e : Exn} (h : Raised E (listSetRaises E.params p w k stack) e) :
    ∃ x n v s, stack.map (SVal.den E) = x :: .num (.i32 n) :: v :: s ∧ (v = .ref none ∧ e = .nullReference ∨
      ∃ a vs, v = .ref (some a) ∧ listEntries W.heap a k = some vs ∧ ¬ n.toNat < vs.length ∧ e = .argumentOutOfRange) := by
  unfold listSetRaises at h
  split at h
  case h_2 => exact h.nil.elim
  refine ⟨_, _, _, _, rfl, ?_⟩
  split at h
  · rename_i hl
    split at h
    · rename_i he; subst he
      rcases outside_raised hi hE hr hs.tail.head hs.tail.tail.head hl h with h | ⟨a, vs, h1, h2, h3, h4⟩
      · exact .inl h
      · exact .inr ⟨a, vs, h1, by simp only [listEntries, h2, ite_true], by omega, h4⟩
    · rw [List.append_nil] at h; exact .inl ⟨(null_raised h).2, (null_raised h).1⟩
  · rw [List.append_nil] at h; exact .inl ⟨(null_raised h).2, (null_raised h).1⟩

theorem raise_sound {m : Method} {code : Code} {args locals stack : List SVal} {pc : Nat} {w : SWorld} {W : World} {next : Nat} {i : Instr} {e : Exn}
    (hi : p.image = E.image) (hE : E.world.Ok E.image) (hr : Rep E w W) (hs : AllOk E w.news.length stack) (h : Raised E (raises E.params p w code.pending stack i) e) :
    exec p (SFrame.den E ⟨m, code, args, locals, stack, pc⟩) W next i = .done (.threw e W) := by
  unfold raises at h
  split at h
  · split at h
    · rename_i op _ b a s
      obtain ⟨h1, h2⟩ := binop_raised hs.tail.head hs.head h
      simp only [exec, SFrame.den, List.map_cons, h1, h2]
    · exact h.nil.elim
  · split at h
    · rename_i a s
      obtain ⟨he, h⟩ := h.one
      have hf : ¬ Cil.Fits32 (BitVec.ofInt 64 (E.int a)).toInt := by
        rw [toInt_ofInt64 hs.head]
        simp only [Bool.false_eq_true, false_iff, prop_fits32] at h
        unfold In32 at h; unfold Cil.Fits32; omega
      simp only [exec, SFrame.den, List.map_cons, SVal.den, hf, ite_false, he]
    · exact h.nil.elim
  · split at h
    · rename_i op _ b a s
      split at h
      · rename_i wa ta wb tb ha' hb'
        split at h
        · rename_i hww; subst hww
          obtain ⟨x, hx, hxw, hxs, hxu⟩ := num_sound hs.tail.head ha'
          obtain ⟨y, hy, hyw, hys, hyu⟩ := num_sound hs.head hb'
          obtain ⟨h1, h2⟩ := numTerm_raised hxw hyw hxs hys hxu hyu h
          simp only [exec, SFrame.den, List.map_cons, hx, hy, h1, h2]
        · exact h.nil.elim
      · exact h.nil.elim
    · exact h.nil.elim
  · split at h
    · rename_i t un _ a s
      split at h
      · rename_i wd ta ha'
        obtain ⟨x, hx, hxw, hxs, hxu⟩ := num_sound hs.head ha'
        obtain ⟨he, h⟩ := h.one
        have hn : (if un = true then unsigned x else signed x) = E.int (if un then ta.unsigned wd else ta) := by cases un <;> simp [hxs, hxu]
        simp only [Bool.false_eq_true, false_iff, prop_between] at h
        simp only [exec, SFrame.den, List.map_cons, hx, convertChecked, hn, h, ite_false, he]
      · exact h.nil.elim
    · exact h.nil.elim
  · split at h
    · obtain ⟨he, h⟩ := null_raised h
      simp only [exec, SFrame.den, List.map_cons, h, he]
    · exact h.nil.elim
  · split at h
    · obtain ⟨he, h⟩ := null_raised h
      simp only [exec, SFrame.den, List.map_cons, h, he]
    · exact h.nil.elim
  · split at h
    · obtain ⟨he, h⟩ := null_raised h
      simp only [exec, SFrame.den, List.map_cons, h, he]
    · exact h.nil.elim
  · split at h
    · rename_i m' hm
      split at h
      · rename_i this as rest hpop
        obtain ⟨h1, h2, h3⟩ := spop_sound hs hpop
        obtain ⟨he, h⟩ := null_raised h
        simp only [exec, SFrame.den, hm, h1, List.map_cons, h, he]
      · exact h.nil.elim
    · rename_i hm
      split at h
      · rename_i ps returns hx
        split at h
        · rename_i this as rest hpop
          obtain ⟨h1, h2, h3⟩ := spop_sound hs hpop
          obtain ⟨he, h⟩ := null_raised h
          simp only [exec, SFrame.den, hm, hx, h1, List.map_cons, h, he]
        · exact h.nil.elim
      · rename_i hx
        split at h
        · obtain ⟨he, h⟩ := null_raised h
          simp only [exec, SFrame.den, hm, hx, List.map_cons, h, he]
        · exact h.nil.elim
      · rename_i k outside hx
        obtain ⟨n, v, s, hst, hq⟩ := entry_raised hi hE hr hs h
        rcases hq with ⟨rfl, rfl⟩ | ⟨a, rfl, hq, rfl⟩
        · simp only [exec, SFrame.den, hm, hx, hst]
        · simp only [exec, SFrame.den, hm, hx, hst, hq]
      · rename_i hx
        split at h
        · obtain ⟨he, h⟩ := null_raised h
          simp only [exec, SFrame.den, hm, hx, List.map_cons, h, he]
        · exact h.nil.elim
      · rename_i k hx
        obtain ⟨x, n, v, s, hst, hq⟩ := listSet_raised hi hE hr hs h
        rcases hq with ⟨rfl, rfl⟩ | ⟨a, vs, rfl, h1, h2, rfl⟩
        · simp only [exec, SFrame.den, hm, hx, hst]
        · simp only [exec, SFrame.den, hm, hx, hst, h1, h2, ite_false]
      · exact h.nil.elim
  · split at h
    · rename_i k n s hm hx
      obtain ⟨he, h⟩ := h.one
      have hneg : (BitVec.ofInt 32 (E.int n)).toInt < 0 := by
        rw [toInt_ofInt32 hs.head]
        have := h.mp rfl
        rw [prop_mkLt] at this; simpa only [Env.int] using this
      simp only [exec, SFrame.den, hm, hx, List.map_cons, SVal.den, hneg, ite_true, he]
    · exact h.nil.elim
  iterate 4
    · obtain ⟨n, v, s, hst, hq⟩ := entry_raised hi hE hr hs h
      rcases hq with ⟨rfl, rfl⟩ | ⟨a, rfl, hq, rfl⟩
      · simp only [exec, SFrame.den, hst]
      · simp only [exec, SFrame.den, hst, hq]
  · split at h
    · rename_i wide a s hm hx
      obtain ⟨he, h⟩ := h.one
      have hf : signedRange wide (E.int a) = false := by
        rw [← Bool.not_eq_true, ← fits_sound]; simpa using h
      simp only [exec, SFrame.den, hm, hx, BigOp.run, BigOp.covers, BigOp.params, List.length_cons, List.length_nil, List.map_cons, SVal.den]
      simp [popArgs, acceptAll, Kind.accepts, BigOp.apply, Value.number, hf, he]
    · rename_i b a s hm hx
      obtain ⟨he, h⟩ := h.one
      have hf : Dec.round? (E.int a + E.int b) = none := by
        apply Dec.round?_none
        have : ¬ E.prop (a.mkAdd b).fitsDec := by simpa using h
        rwa [prop_fitsDec, int_mkAdd] at this
      simp only [exec, SFrame.den, hm, hx, BigOp.run, BigOp.covers, BigOp.params, List.length_cons, List.length_nil, List.map_cons, SVal.den]
      simp [popArgs, acceptAll, Kind.accepts, BigOp.apply, Value.number, hf, he]
    · rename_i b a s hm hx
      obtain ⟨he, h⟩ := h.one
      have hf : Dec.round? (E.int a - E.int b) = none := by
        apply Dec.round?_none
        have : ¬ E.prop (a.mkSub b).fitsDec := by simpa using h
        rwa [prop_fitsDec, int_mkSub] at this
      simp only [exec, SFrame.den, hm, hx, BigOp.run, BigOp.covers, BigOp.params, List.length_cons, List.length_nil, List.map_cons, SVal.den]
      simp [popArgs, acceptAll, Kind.accepts, BigOp.apply, Value.number, hf, he]
    · exact h.nil.elim
  · split at h
    · rename_i n kind _ key l s
      cases h with
      | here hq =>
        have ha := (isNull_iff ..).mp (hq.mp rfl)
        simp only [exec, SFrame.den, List.map_cons, SVal.den, ha]
      | there hq h =>
        cases ha : E.loc l with
        | none => exact absurd ((isNull_iff ..).mpr ha) (by simpa using hq)
        | some a =>
          split at h
          · rw [h.one.1]; simp only [exec, SFrame.den, List.map_cons, SVal.den, ha]
          · obtain ⟨he, h⟩ := h.one
            have hb := (isNull_iff ..).mp (h.mp rfl)
            simp only [exec, SFrame.den, List.map_cons, SVal.den, ha, hb, he]
          · exact h.nil.elim
    · rw [h.one.1]; simp only [exec, SFrame.den, List.map_cons, SVal.den]
    · exact h.nil.elim
  · rw [h.one.1]; rfl
  · rw [h.one.1]; rfl
  · split at h
    · rename_i hp; rw [h.one.1]; simp only [exec, SFrame.den, hp]
    · exact h.nil.elim
  · split at h
    · rename_i hp; rw [h.one.1]; simp only [exec, SFrame.den, hp]
    · exact h.nil.elim
  · split at h
    · rename_i a hp
      obtain ⟨he, h⟩ := h.one
      have h0 : E.int a = 0 := by have := h.mp rfl; rw [prop_mkEq] at this; simpa [Env.int] using this
      simp only [exec, SFrame.den, List.map_cons, List.map_nil, SVal.den, hp, h0, he]
      rfl
    · exact h.nil.elim
  · exact h.nil.elim
end

/-! ## Runs -/

theorem Ends.returned {p : Program} {f : Frame} {w w' : World} {v : Option Value} (h : step p f w = .done (.returned v w')) : Ends p f w (.returned v w') :=
  ⟨by simp, 1, by simp only [run, h, Frame.handle]⟩

theorem Ends.next {p : Program} {f f' : Frame} {w w' : World} {r : Res} (h : step p f w = .next f' w') (he : Ends p f' w' r) : Ends p f w r := by
  obtain ⟨hne, fuel, he⟩ := he
  exact ⟨hne, fuel + 1, by simp only [run, h, he]⟩

/-- The instruction raises the exception, or the method it calls ends in it. -/
inductive Throws (p : Program) (f : Frame) (w : World) (e : Exn) (w1 : World) : Prop where
  | here : step p f w = .done (.threw e w1) → Throws p f w e w1
  | call {c g : Frame} {w' : World} {made : Option Value} : step p f w = .call c w' g made → Ends p c w' (.threw e w1) → Throws p f w e w1

theorem Throws.run {p : Program} {f : Frame} {w w1 : World} {e : Exn} (h : Throws p f w e w1) :
    ∃ n, ∀ m, Program.run p (n + m + 1) f w = f.handle p (Program.run p (n + m)) (.threw e w1) := by
  cases h with
  | here h => exact ⟨0, fun m => by simp only [Program.run, h]⟩
  | call h he =>
    obtain ⟨_, n, he⟩ := he
    exact ⟨n, fun m => by simp only [Program.run, h, ends_more m n (by simp) he]⟩

theorem Throws.out {p : Program} {f : Frame} {w w1 : World} {e e1 : Exn} (h : Throws p f w e w1) (hl : f.code.land p.image f.pc e = .out e1) :
    Ends p f w (.threw e1 w1) := by
  obtain ⟨n, h⟩ := h.run
  exact ⟨by simp, n + 0 + 1, (h 0).trans (by simp only [Frame.handle, hl])⟩

theorem Throws.handled {p : Program} {f : Frame} {w w1 : World} {e : Exn} {code : Code} {pc : Nat} {x : Bool} {r : Res} (h : Throws p f w e w1)
    (hl : f.code.land p.image f.pc e = .handler code pc x)
    (hr : Ends p { f with code := code, pc := pc, stack := if x then [.code 0] else [] } w1 r) : Ends p f w r := by
  obtain ⟨n, h⟩ := h.run
  obtain ⟨hne, m, hr⟩ := hr
  refine ⟨hne, n + m + 1, ?_⟩
  rw [h m]; simp only [Frame.handle, hl]
  rw [Nat.add_comm]; exact ends_more n m hne hr

theorem Ends.call {p : Program} {f c g : Frame} {w w' w'' : World} {made v : Option Value} {r : Res} (h : step p f w = .call c w' g made)
    (he : Ends p c w' (.returned v w'')) (hr : Ends p (g.push (made.or v)) w'' r) : Ends p f w r := by
  obtain ⟨_, n, he⟩ := he
  obtain ⟨hne, m, hr⟩ := hr
  refine ⟨hne, n + m + 1, ?_⟩
  simp only [run, h, ends_more m n (by simp) he]
  rw [Nat.add_comm]; exact ends_more n m hne hr

theorem Ends.all {p : Program} {f g : Frame} {cs : List Frame} {w w' w'' : World} {v : Option Value} {r : Res} {n : Nat}
    (h : step p f w = .all cs w' g) (he : runAll (run p n) cs w' = .returned v w'') (hr : Ends p (g.push v) w'' r) : Ends p f w r := by
  obtain ⟨hne, m, hr⟩ := hr
  refine ⟨hne, n + m + 1, ?_⟩
  simp only [run, h, runAll_ends (go' := run p (n + m)) (fun f w r hne h => ends_more m n hne h) cs w' _ (by simp) he]
  rw [Nat.add_comm]; exact ends_more n m hne hr

/-- `wanted` are the exceptions after which `thrown` says what is left, any other must not happen. `head`: where the run is cut, except at its first
    instruction if `first`. -/
def runX (params : List Kind) (p : Program) : (wanted : Exn → Bool) → (thrown : Exn → SWorld → VC) →
    (head : Nat → Bool) → (cut : SFrame → SWorld → VC) → (first : Bool) → Nat → SFrame → SWorld → (Option SVal → SWorld → VC) → VC
  | _, _, _, _, _, 0, _, _, _ => .fail
  | wanted, thrown, head, cut, first, fuel + 1, f, w, k =>
    if !first && head f.pc then cut f w else
    match seek f.code f.pc with
    | none => .fail
    | some (instr, next) => match fuse head f w next instr with
      | some g => runX params p wanted thrown head cut false fuel g w k
      | none =>
      let wants (e : Exn) : Bool := match f.code.land p.image f.pc e with
        | .out e => wanted e
        | .handler .. => true
        | .unknown => false
      let caught (e : Exn) (w : SWorld) : VC := match f.code.land p.image f.pc e with
        | .out e => thrown e w
        | .handler code pc x => runX params p wanted thrown head cut false fuel { f with code := code, pc := pc, stack := if x then [.code 0] else [] } w k
        | .unknown => .fail
      let go (w : SWorld) : VC := constantVC instr f w fun f w => execVC params p f w next instr
        (fun f w => runX params p wanted thrown head cut false fuel f w k)
        (fun callee w resume made =>
          let goOn := fun v w => runX params p wanted thrown head cut false fuel (resume.push (made.or v)) w k
          let inside := fun w k => runX params p wants caught (fun _ => false) (fun _ _ => .fail) false fuel callee w k
          -- Where a joined call does not return, only the exception it ends in is left.
          joinVC p callee w (runVC params p fuel callee w) (fun w => inside w fun _ _ => .fail) (fun _ => inside w goOn) goOn)
        k (fun _ _ _ => .fail)
      let rs := raises params p w f.code.pending f.stack instr
      if rs.any (wants ·.exn) then raisesVC caught rs w go else go w

section
variable {E : Env} {p : Program}

/-- How a cut run ends: it returns, it ends in an exception, or it comes to a head, from where on every end is one of the whole run. -/
inductive Ran (E : Env) (p : Program) (thrown : Exn → SWorld → VC) (cut : SFrame → SWorld → VC) (k : Option SVal → SWorld → VC) (n : Nat)
    (f : Frame) (W : World) : Prop where
  | returned (v : Option SVal) (w' : SWorld) (W' : World) : Ends p f W (.returned (v.map (SVal.den E)) W') → Rep E w' W' →
      OptOk E w'.news.length v → n ≤ w'.news.length → (k v w').holds E → Ran E p thrown cut k n f W
  | threw (e : Exn) (w' : SWorld) (W' : World) : Ends p f W (.threw e W') → Rep E w' W' → n ≤ w'.news.length → (thrown e w').holds E → Ran E p thrown cut k n f W
  | cut (f' : SFrame) (w' : SWorld) (W' : World) : (∀ r, Ends p (f'.den E) W' r → Ends p f W r) → Rep E w' W' →
      f'.Ok E w'.news.length → n ≤ w'.news.length → (cut f' w').holds E → Ran E p thrown cut k n f W

theorem Ran.before {thrown : Exn → SWorld → VC} {cut : SFrame → SWorld → VC} {k : Option SVal → SWorld → VC} {n m : Nat} {f g : Frame} {W V : World}
    (hn : n ≤ m) (h : ∀ r, Ends p g V r → Ends p f W r) (hr : Ran E p thrown cut k m g V) : Ran E p thrown cut k n f W := by
  cases hr with
  | returned v w' W' h1 h2 h3 h4 h5 => exact .returned v w' W' (h _ h1) h2 h3 (by omega) h5
  | threw e w' W' h1 h2 h3 h4 => exact .threw e w' W' (h _ h1) h2 (by omega) h4
  | cut f' w' W' h1 h2 h3 h4 h5 => exact .cut f' w' W' (fun r hr => h r (h1 r hr)) h2 h3 (by omega) h5

theorem Steps.ends {p : Program} {f g : Frame} {W U : World} (h : Steps p f W g U) {r : Res} (he : Ends p g U r) : Ends p f W r := by
  induction h with
  | refl => exact he
  | next hs _ ih => exact (ih he).next hs

theorem runX_sound (hi : p.image = E.image) (hE : E.world.Ok E.image) (hR : E.RuleOk p) (fuel : Nat) {wanted : Exn → Bool} {thrown : Exn → SWorld → VC} {head : Nat → Bool}
    {cut : SFrame → SWorld → VC} {first : Bool} {f : SFrame} {w : SWorld} {W : World} {k : Option SVal → SWorld → VC} (hr : Rep E w W)
    (hf : f.Ok E w.news.length) (h : (runX E.params p wanted thrown head cut first fuel f w k).holds E) :
    Ran E p thrown cut k w.news.length (f.den E) W := by
  induction fuel generalizing wanted thrown head cut first f w W k with
  | zero => simp only [runX] at h; exact h.elim
  | succ fuel ih =>
    simp only [runX, seek_eq] at h
    split at h
    · exact .cut f w W (fun _ hr => hr) hr hf (Nat.le_refl _) h
    split at h
    · exact h.elim
    rename_i instr next hfetch
    split at h
    · rename_i g hg
      obtain ⟨hok, hreach⟩ := fuse_sound (p := p) hf hfetch hg W
      exact (ih hr hok h).before (Nat.le_refl _) fun _ he => hreach.ends he
    have hstep : step p (f.den E) W = exec p (f.den E) W next instr := by simp only [step, SFrame.den, hfetch]
    -- An exception of this instruction or of the method it calls.
    have land : ∀ e w1 W1, Throws p (f.den E) W e W1 → Rep E w1 W1 → w.news.length ≤ w1.news.length →
        (match f.code.land p.image f.pc e with
          | .out e => thrown e w1
          | .handler code pc x => runX E.params p wanted thrown head cut false fuel { f with code := code, pc := pc, stack := if x then [.code 0] else [] } w1 k
          | .unknown => .fail).holds E → Ran E p thrown cut k w.news.length (f.den E) W := by
      intro e w1 W1 ht hr1 hn h
      split at h
      · rename_i e1 hl; exact .threw e1 w1 W1 (ht.out hl) hr1 hn h
      · rename_i code pc x hl
        refine (ih (f := { f with code := code, pc := pc, stack := if x then [.code 0] else [] }) hr1 ⟨hf.args.mono hn, hf.locals.mono hn, ?_⟩ h).before hn fun r he => ht.handled hl ?_
        · cases x
          · intro v hv; cases hv
          · exact AllOk.cons (v := .code 0) trivial (by intro v hv; cases hv)
        · cases x <;> exact he
      · exact h.elim
    have main : ∀ (wants : Exn → Bool) w1, w.Same w1 → Rep E w1 W → (constantVC instr f w1 fun g w1 => execVC E.params p g w1 next instr
        (fun f w => runX E.params p wanted thrown head cut false fuel f w k)
        (fun callee w resume made => joinVC p callee w (runVC E.params p fuel callee w)
          (fun w => runX E.params p wants (fun e w => match f.code.land p.image f.pc e with
            | .out e => thrown e w
            | .handler code pc x => runX E.params p wanted thrown head cut false fuel { f with code := code, pc := pc, stack := if x then [.code 0] else [] } w k
            | .unknown => .fail) (fun _ => false) (fun _ _ => .fail) false fuel callee w fun _ _ => .fail)
          (fun _ => runX E.params p wants (fun e w => match f.code.land p.image f.pc e with
            | .out e => thrown e w
            | .handler code pc x => runX E.params p wanted thrown head cut false fuel { f with code := code, pc := pc, stack := if x then [.code 0] else [] } w k
            | .unknown => .fail) (fun _ => false) (fun _ _ => .fail) false fuel callee w fun v w =>
          runX E.params p wanted thrown head cut false fuel (resume.push (made.or v)) w k) fun v w =>
          runX E.params p wanted thrown head cut false fuel (resume.push (made.or v)) w k) k (fun _ _ _ => .fail)).holds E →
        Ran E p thrown cut k w.news.length (f.den E) W := by
      intro wants w1 hs1 hr1 h
      obtain ⟨g, w2, hs2, hr1, hg, hden, _, _, h⟩ := constantVC_sound hr1 (by rw [hs1.news]; exact hf) h
      replace hs1 := hs1.trans hs2
      rw [← hs2.news] at hg
      clear hr
      generalize w2 = w1 at *
      rw [← hs1.news] at hf land
      have := exec_sound (m := g.method) (code := g.code) (pc := g.pc) (each := fun _ _ _ => .fail) hi hE hR instr (fun _ _ _ _ _ _ _ _ h => h.elim) hr1 hg.args hg.locals hg.stack h
      change Outcome p E _ _ _ _ instr (exec p (g.den E) W next instr) at this
      rw [hden, ← hstep] at this
      rw [← hs1.news]
      generalize hst : step p (f.den E) W = s at this
      cases this with
      | next f' w' W' hr' hf' hn hk => exact (ih hr' hf' hk).before hn fun r he => he.next hst
      | counted c r v w' _ hr' hok hn hc hk _ =>
        obtain ⟨m, hc⟩ := hc
        refine (ih hr' hok hk).before hn fun q he => Ends.call hst ⟨by simp, m, hc⟩ (r := q) ?_
        rw [push_den] at he; exact he
      | all cs r v w' _ W' hr' hok hn hc hk _ =>
        obtain ⟨m, hc⟩ := hc
        refine (ih hr' hok hk).before hn fun q he => Ends.all hst hc (r := q) ?_
        rw [push_den] at he; exact he
      | done v w' W' hr' hv hn hk => exact .returned v w' W' (.returned hst) hr' hv hn hk
      | call c w' r made W' hr' hc hres hmade hn hk =>
        have goOn : ∀ (v : Option SVal) w2 W2, Ends p (c.den E) W' (.returned (v.map (SVal.den E)) W2) → Rep E w2 W2 → OptOk E w2.news.length v →
            w'.news.length ≤ w2.news.length → (runX E.params p wanted thrown head cut false fuel (r.push (made.or v)) w2 k).holds E →
            Ran E p thrown cut k w1.news.length (f.den E) W := by
          intro v w2 W2 h1 h2 h3 h4 h5
          have hok : (r.push (made.or v)).Ok E w2.news.length := by
            have hr2 := hres.mono h4
            cases made with
            | some o => exact ⟨hr2.args, hr2.locals, AllOk.cons ((hmade o rfl).mono h4) hr2.stack⟩
            | none => cases v with
              | some o => exact ⟨hr2.args, hr2.locals, AllOk.cons (h3 o rfl) hr2.stack⟩
              | none => exact hr2
          refine (ih h2 hok h5).before (by omega) fun q he => h1.call hst (r := q) ?_
          rw [push_den] at he
          cases made <;> cases v <;> exact he
        rcases joinVC_sound hr' (fun k h => run_sound fuel hi hE hR hr' hc h) hk with hk | ⟨w3, h5, h6, hk⟩ | ⟨n, v, w2, W2, h1, h2, h3, h4, h5⟩
        · cases ih hr' hc hk with
          | threw e w2 W2 h1 h2 h3 h4 => exact land e w2 W2 (.call hst h1) h2 (by omega) h4
          | cut _ _ _ _ _ _ _ h => exact h.elim
          | returned v w2 W2 h1 h2 h3 h4 h5 => exact goOn v w2 W2 h1 h2 h3 h4 h5
        · rw [← h5.news] at hc hn
          cases ih h6 hc hk with
          | threw e w2 W2 h1 h2 h3 h4 => exact land e w2 W2 (.call hst h1) h2 (by omega) h4
          | cut _ _ _ _ _ _ _ h => exact h.elim
          | returned _ _ _ _ _ _ _ h => exact h.elim
        · exact goOn v w2 W2 ⟨by simp, n, h1⟩ h2 h3 h4 h5
    split at h
    · rcases raisesVC_sound _ hr h with ⟨e, w1, h1, h2, h3, h4⟩ | ⟨w1, h1, h2, h3⟩
      · refine land e w1 W (.here ?_) h3 (by rw [h2.news]; exact Nat.le_refl _) h4
        rw [hstep]
        exact raise_sound (m := f.method) (code := f.code) (pc := f.pc) hi hE hr hf.stack h1
      · exact main _ w1 h1 h2 h3
    · exact main _ w (.refl w) hr h
end

end Selvage.Program
