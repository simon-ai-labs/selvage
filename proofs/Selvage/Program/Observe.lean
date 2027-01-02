import Selvage.Program.Texts

/-!
# Soundness: expressions, observations and entries (ADR-05, ADR-14)

What the expressions of a rule see on the symbolic side, and what the comparison of two arrays or lists yields. Proven, not trusted.
-/

namespace Selvage.Program
open Selvage

variable {E : Env}

def OptOk (E : Env) (n : Nat) (v : Option SVal) : Prop := ∀ u, v = some u → u.Ok E n

theorem AllOk.cons {n : Nat} {v : SVal} {vs : List SVal} (h : v.Ok E n) (hs : AllOk E n vs) : AllOk E n (v :: vs) := by
  intro u hu; rcases List.mem_cons.mp hu with rfl | hu
  · exact h
  · exact hs u hu
theorem AllOk.head {n : Nat} {v : SVal} {vs : List SVal} (h : AllOk E n (v :: vs)) : v.Ok E n := h v (List.mem_cons_self ..)
theorem AllOk.tail {n : Nat} {v : SVal} {vs : List SVal} (h : AllOk E n (v :: vs)) : AllOk E n vs :=
  fun u hu => h u (List.mem_cons_of_mem _ hu)
theorem AllOk.get {n i : Nat} {v : SVal} {vs : List SVal} (h : AllOk E n vs) (hi : vs[i]? = some v) : v.Ok E n :=
  h v (List.mem_of_getElem? hi)
theorem AllOk.set {n i : Nat} {v : SVal} {vs : List SVal} (h : AllOk E n vs) (hv : v.Ok E n) : AllOk E n (vs.set i v) := by
  intro u hu; rcases List.mem_or_eq_of_mem_set hu with hu | rfl
  · exact h u hu
  · exact hv

theorem In32.wide {n : Int} (h : In32 n) : In64 n := by unfold In32 at h; unfold In64; omega

/-! ## Expressions -/

def ValRep (E : Env) : Ty → Term → Val → Prop
  | .bool, t, v => ∃ b, v = .bool b ∧ (b = true ↔ E.prop t)
  | .int32, t, v => ∃ b, v = .int32 b ∧ E.int t = b.toInt
  | .int64, t, v => ∃ b, v = .int64 b ∧ E.int t = b.toInt
  | .uint32, t, v => ∃ b, v = .uint32 b ∧ E.int t = b.toNat
  | .uint64, t, v => ∃ b, v = .uint64 b ∧ E.int t = b.toNat
  | .single, _, _ | .double, _, _ => False
  | .big, t, v => ∃ b, v = .big b ∧ E.int t = b

def ObsRep (E : Env) : Ty × Option (Term × Term) → Val → Prop
  | (ty, none), v => v.ty ≠ ty
  | (ty, some (d, t)), v => (E.prop d → ValRep E ty t v) ∧ (¬ E.prop d → v.ty ≠ ty)

theorem ObsRep.sure {ty : Ty} {t : Term} {v : Val} (h : ValRep E ty t v) : ObsRep E (ty, some (.tt, t)) v := ⟨fun _ => h, fun h => (h trivial).elim⟩

inductive EnvRep (E : Env) : List (Ty × Option (Term × Term)) → List Val → Prop where
  | nil : EnvRep E [] []
  | cons {o v os vs} : ObsRep E o v → EnvRep E os vs → EnvRep E (o :: os) (v :: vs)

theorem ValRep.ty {ty : Ty} {t : Term} {v : Val} (h : ValRep E ty t v) : v.ty = ty := by
  cases ty <;> obtain ⟨b, rfl, _⟩ := h <;> rfl

theorem EnvRep.get {env : List (Ty × Option (Term × Term))} {vs : List Val} (h : EnvRep E env vs) {n : Nat} {o : Ty × Option (Term × Term)}
    (ho : env[n]? = some o) : ∃ v, vs[n]? = some v ∧ ObsRep E o v := by
  induction h generalizing n with
  | nil => simp at ho
  | cons h _ ih => cases n with
    | zero => simp at ho; subst ho; exact ⟨_, rfl, h⟩
    | succ n => simp at ho; simpa using ih ho

/-- The value of the expression if `d` holds, an error if not. -/
def Means (E : Env) (r : Except Err Val) (ty : Ty) (d v : Term) : Prop :=
  (E.prop d → ∃ x, r = .ok x ∧ ValRep E ty v x) ∧ (¬ E.prop d → ∃ e, r = .error e)

/-- The number of a contract value, and the function that brings a number into its type. -/
def numberOf : Ty → Val → Option Int
  | .int32, .int32 b => some b.toInt
  | .int64, .int64 b => some b.toInt
  | .uint32, .uint32 b => some b.toNat
  | .uint64, .uint64 b => some b.toNat
  | .big, .big b => some b
  | _, _ => none

def fitTo : Ty → Bool → Int → Except Err Val
  | .bool, _, _ | .single, _, _ | .double, _, _ => .error .illTyped
  | .int32, c, n => fit32 c n
  | .int64, c, n => fit64 c n
  | .uint32, c, n => fitU32 c n
  | .uint64, c, n => fitU64 c n
  | .big, _, n => .ok (.big n)

theorem toNat_ofInt_u32 {n : Int} (h : InU32 n) : ((BitVec.ofInt 32 n).toNat : Int) = n := by
  unfold InU32 at h; rw [toNat_ofInt32]; omega

theorem fit_sound {c : Bool} {ty ty' : Ty} {d t d' v : Term} (h : translate.arith c ty d t = some (ty', d', v)) :
    ty' = ty ∧ (E.prop d' → E.prop d) ∧ (E.prop d → Means E (fitTo ty c (E.int t)) ty d' v) := by
  have fits {p : Prop} {ty : Ty} {t f : Term} {x : Val} {r : Except Err Val} (hf : E.prop f ↔ p) (hx : p → r = .ok x ∧ ValRep E ty t x)
      (he : ¬ p → r = .error .overflow) : ((E.prop (d.mkAnd f) → E.prop d) ∧ (E.prop d → Means E r ty (d.mkAnd f) t)) := by
    refine ⟨fun h => ((prop_mkAnd E _ _).mp h).1, fun hd => ⟨fun h => ?_, fun h => ?_⟩⟩
    · exact ⟨x, hx (hf.mp ((prop_mkAnd E _ _).mp h).2)⟩
    · exact ⟨_, he fun hp => h ((prop_mkAnd E _ _).mpr ⟨hd, hf.mpr hp⟩)⟩
  have wraps {ty : Ty} {t : Term} {x : Val} {r : Except Err Val} (hx : r = .ok x ∧ ValRep E ty t x) :
      ((E.prop d → E.prop d) ∧ (E.prop d → Means E r ty d t)) :=
    ⟨id, fun hd => ⟨fun _ => ⟨x, hx⟩, fun h => (h hd).elim⟩⟩
  by_cases hbig : ty = .big
  · subst hbig
    simp only [translate.arith, Option.some.injEq, Prod.mk.injEq] at h
    obtain ⟨rfl, rfl, rfl⟩ := h
    exact ⟨rfl, wraps ⟨rfl, _, rfl, rfl⟩⟩
  cases ty <;> first | exact (hbig rfl).elim | skip <;> simp only [translate.arith, Option.some.injEq, reduceCtorEq] at h <;> split at h <;> cases h <;>
    refine ⟨rfl, ?_⟩ <;> subst_vars
  · refine fits (prop_fits32 E t) (fun hf => ⟨?_, _, rfl, (toInt_ofInt32 hf).symm⟩) (fun hf => ?_)
    · simp only [fitTo, fit32]; rw [ite_eq_left (by unfold In32 at hf; omega)]
    · simp only [fitTo, fit32]; rw [ite_eq_right (by unfold In32 at hf; omega)]; rfl
  · refine wraps ⟨(by simp only [fitTo, fit32]; split <;> first | rfl | (rw [ite_eq_right (by assumption)])), _, rfl, ?_⟩
    have := toInt_ofInt32 (in32_wrap E t); rw [int_mkWrap32, ofInt32_wrap] at this
    rw [int_mkWrap32]; exact this.symm
  · refine fits (prop_fits64 E t) (fun hf => ⟨?_, _, rfl, (toInt_ofInt64 hf).symm⟩) (fun hf => ?_)
    · simp only [fitTo, fit64]; rw [ite_eq_left (by unfold In64 at hf; omega)]
    · simp only [fitTo, fit64]; rw [ite_eq_right (by unfold In64 at hf; omega)]; rfl
  · refine wraps ⟨(by simp only [fitTo, fit64]; split <;> first | rfl | (rw [ite_eq_right (by assumption)])), _, rfl, ?_⟩
    have := toInt_ofInt64 (in64_wrap E t); rw [int_mkWrap64, ofInt64_wrap] at this
    rw [int_mkWrap64]; exact this.symm
  · refine fits (prop_fitsU32 E t) (fun hf => ⟨?_, _, rfl, (toNat_ofInt_u32 hf).symm⟩) (fun hf => ?_)
    · simp only [fitTo, fitU32]; rw [ite_eq_left (by unfold InU32 at hf; omega)]
    · simp only [fitTo, fitU32]; rw [ite_eq_right (by unfold InU32 at hf; omega)]; rfl
  · exact wraps ⟨(by simp only [fitTo, fitU32]; split <;> first | rfl | (rw [ite_eq_right (by assumption)])), _, rfl, by rw [int_mkUns32, toNat_ofInt32]⟩
  · refine fits (prop_fitsU64 E t) (fun hf => ⟨?_, _, rfl, (toNat_ofInt_u64 hf).symm⟩) (fun hf => ?_)
    · simp only [fitTo, fitU64]; rw [ite_eq_left (by unfold InU64 at hf; omega)]
    · simp only [fitTo, fitU64]; rw [ite_eq_right (by unfold InU64 at hf; omega)]; rfl
  · exact wraps ⟨(by simp only [fitTo, fitU64]; split <;> first | rfl | (rw [ite_eq_right (by assumption)])), _, rfl, by rw [int_mkUns64, toNat_ofInt64]⟩

/-- A value that is neither a truth value nor a `BigInteger` is a number that stays within 65 bits. -/
theorem ValRep.number {ty : Ty} {t : Term} {v : Val} (h : ValRep E ty t v) (hb : ty ≠ .bool) (hl : ty ≠ .big) : numberOf ty v = some (E.int t) ∧ In65 (E.int t) := by
  cases ty <;> obtain ⟨b, rfl, hv⟩ := h
  · exact (hb rfl).elim
  · exact ⟨by simp [numberOf, hv], by rw [hv]; exact in65_of32 (in32_toInt b)⟩
  · exact ⟨by simp [numberOf, hv], by rw [hv]; exact in65_of64 (in64_toInt b)⟩
  · have := b.isLt; exact ⟨by simp [numberOf, hv], by rw [hv]; unfold In65; omega⟩
  · have := b.isLt; exact ⟨by simp [numberOf, hv], by rw [hv]; unfold In65; omega⟩
  · exact (hl rfl).elim

theorem ValRep.numberOf {ty : Ty} {t : Term} {v : Val} (h : ValRep E ty t v) (hb : ty ≠ .bool) : numberOf ty v = some (E.int t) := by
  by_cases hl : ty = .big
  · subst hl; obtain ⟨b, rfl, hv⟩ := h; rw [hv]; rfl
  · exact (h.number hb hl).1

theorem binop_numbers {ty : Ty} {op : Op2} {c : Bool} {x y : Val} {m n : Int} (hl : ty ≠ .big) (hx : numberOf ty x = some m) (hy : numberOf ty y = some n) :
    Selvage.binop op c x y = numeric op c (fitTo ty) m n := by
  cases ty <;> first | exact (hl rfl).elim | skip <;> cases x <;> simp only [numberOf, Option.some.injEq, reduceCtorEq] at hx <;>
    cases y <;> simp only [numberOf, Option.some.injEq, reduceCtorEq] at hy <;> subst hx <;> subst hy <;> rfl

theorem Means.err {r : Except Err Val} {ty : Ty} {d v : Term} {e : Err} (h : Means E r ty d v) (hr : r = .error e) : ¬ E.prop d := by
  intro hd; obtain ⟨x, hx, _⟩ := h.1 hd; rw [hr] at hx; cases hx

theorem translate_sound {env : List (Ty × Option (Term × Term))} {vs : List Val} {result : Option (Ty × Term)} {r : Option Val}
    (he : EnvRep E env vs) (hres : ∀ ty t, result = some (ty, t) → ∃ v, r = some v ∧ ValRep E ty t v) (e : Expr) {ty : Ty}
    {d v : Term} (h : translate env result e = some (ty, d, v)) : Means E (eval vs r e) ty d v := by
  induction e generalizing ty d v with
  | const c =>
    cases c <;> simp only [translate, Option.some.injEq, Prod.mk.injEq] at h <;> obtain ⟨rfl, rfl, rfl⟩ := h <;>
      refine ⟨fun _ => ⟨_, rfl, _, rfl, ?_⟩, fun h => (h (by simp [Env.prop])).elim⟩
    · rename_i b _; cases b <;> simp [Env.prop]
    · simp [Env.int]
    · simp [Env.int]
    · simp [Env.int]
    · simp [Env.int]
    · simp [Env.int]
  | param n t =>
    simp only [translate] at h
    split at h
    · rename_i ty' d' t' hn
      split at h
      · cases h; subst_vars
        obtain ⟨x, hx, hr⟩ := he.get hn
        refine ⟨fun hd => ⟨x, by simp only [eval, hx, (hr.1 hd).ty, ite_true], hr.1 hd⟩, fun hd => ⟨.illTyped, by simp only [eval, hx, hr.2 hd, ite_false]⟩⟩
      · cases h
    · rename_i ty' hn
      split at h
      · cases h; subst_vars
        obtain ⟨x, hx, hr⟩ := he.get hn
        have hr : x.ty ≠ ty' := hr
        exact ⟨fun h => by simp [Env.prop] at h, fun _ => ⟨.illTyped, by simp only [eval, hx, hr, ite_false]⟩⟩
      · cases h
    · cases h
  | result t =>
    simp only [translate] at h
    split at h
    · rename_i ty' t' hn
      split at h
      · cases h; subst_vars
        obtain ⟨x, rfl, hr⟩ := hres _ _ rfl
        refine ⟨fun _ => ⟨x, by simp only [eval, hr.ty, ite_true], hr⟩, fun h => (h (by simp [Env.prop])).elim⟩
      · cases h
    · cases h
  | widen a ih =>
    simp only [translate] at h
    split at h
    · rename_i d' v' ha
      cases h
      have := ih ha
      refine ⟨fun hd => ?_, fun hd => ?_⟩
      · obtain ⟨x, hx, b, rfl, hb⟩ := this.1 hd
        refine ⟨_, by simp only [eval, hx]; rfl, _, rfl, ?_⟩
        rw [toInt_ofInt64 (In32.wide (in32_toInt b)), hb]
      · obtain ⟨e, hx⟩ := this.2 hd; exact ⟨e, by simp only [eval, hx]⟩
    · rename_i d' v' ha
      cases h
      have := ih ha
      refine ⟨fun hd => ?_, fun hd => ?_⟩
      · obtain ⟨x, hx, b, rfl, hb⟩ := this.1 hd
        refine ⟨_, by simp only [eval, hx]; rfl, _, rfl, ?_⟩
        have := b.isLt
        rw [toInt_ofInt64 (by unfold In64; omega), hb]
      · obtain ⟨e, hx⟩ := this.2 hd; exact ⟨e, by simp only [eval, hx]⟩
    · cases h
  | widenUn a ih =>
    simp only [translate] at h
    split at h
    · rename_i d' v' ha
      cases h
      have := ih ha
      refine ⟨fun hd => ?_, fun hd => ?_⟩
      · obtain ⟨x, hx, b, rfl, hb⟩ := this.1 hd
        refine ⟨_, by simp only [eval, hx]; rfl, _, rfl, ?_⟩
        have := b.isLt
        rw [toNat_ofInt_u64 (by unfold InU64; omega), hb]
      · obtain ⟨e, hx⟩ := this.2 hd; exact ⟨e, by simp only [eval, hx]⟩
    · cases h
  | widenBig a ih =>
    simp only [translate] at h
    split at h
    · rename_i d' v' ha
      cases h
      have := ih ha
      refine ⟨fun hd => ?_, fun hd => ?_⟩
      · obtain ⟨x, hx, b, rfl, hb⟩ := this.1 hd
        exact ⟨_, by simp only [eval, hx], _, rfl, hb⟩
      · obtain ⟨e, hx⟩ := this.2 hd; exact ⟨e, by simp only [eval, hx]⟩
    · rename_i d' v' ha
      cases h
      have := ih ha
      refine ⟨fun hd => ?_, fun hd => ?_⟩
      · obtain ⟨x, hx, b, rfl, hb⟩ := this.1 hd
        exact ⟨_, by simp only [eval, hx], _, rfl, hb⟩
      · obtain ⟨e, hx⟩ := this.2 hd; exact ⟨e, by simp only [eval, hx]⟩
    · cases h
  | unary op c a ih =>
    cases op with
    | isNaN => cases h
    | round =>
      simp only [translate] at h
      split at h
      · rename_i d' v' ha
        cases h
        have := ih ha
        refine ⟨fun hd => ?_, fun hd => ?_⟩
        · rw [prop_mkAnd] at hd
          obtain ⟨x, hx, b, rfl, hb⟩ := this.1 hd.1
          have hr := round_fits E hd.2
          rw [hb] at hr
          exact ⟨.big (Dec.round b), by simp only [eval, hx, unop, hr], _, rfl, by rw [int_mkDec, hb]⟩
        · rw [prop_mkAnd] at hd
          by_cases hp : E.prop d'
          · obtain ⟨x, hx, b, rfl, hb⟩ := this.1 hp
            have hn : ¬ E.prop v'.fitsDec := fun h => hd ⟨hp, h⟩
            rw [prop_fitsDec, hb] at hn
            exact ⟨.overflow, by simp only [eval, hx, unop, Dec.round?_none hn]⟩
          · obtain ⟨e, hx⟩ := this.2 hp; exact ⟨e, by simp only [eval, hx]⟩
      · cases h
    | not =>
      simp only [translate] at h
      split at h
      · rename_i d' v' ha
        cases h
        have := ih ha
        refine ⟨fun hd => ?_, fun hd => ?_⟩
        · obtain ⟨x, hx, b, rfl, hb⟩ := this.1 hd
          exact ⟨.bool (!b), by simp only [eval, hx, unop], _, rfl, by rw [prop_mkNot, ← hb]; cases b <;> simp⟩
        · obtain ⟨e, hx⟩ := this.2 hd; exact ⟨e, by simp only [eval, hx]⟩
      · cases h
    | neg =>
      simp only [translate] at h
      split at h
      · cases h
      · cases h
      · cases h
      · rename_i ty' d' v' hu1 hu2 ha
        have := ih ha
        obtain ⟨rfl, h1, h2⟩ := fit_sound (E := E) h
        by_cases hd : E.prop d'
        · obtain ⟨x, hx, hr⟩ := this.1 hd
          have h2 := h2 hd
          cases ty
          · simp [translate.arith] at h
          · obtain ⟨b, rfl, hb⟩ := hr
            simp only [int_mkSub, hb, fitTo] at h2
            simpa [eval, hx, unop, Env.int] using h2
          · obtain ⟨b, rfl, hb⟩ := hr
            simp only [int_mkSub, hb, fitTo] at h2
            simpa [eval, hx, unop, Env.int] using h2
          · exact (hu1 rfl).elim
          · exact (hu2 rfl).elim
          · obtain ⟨b, rfl, hb⟩ := hr
            simp only [int_mkSub, hb, fitTo] at h2
            simpa [eval, hx, unop, Env.int] using h2
          · cases hr
          · cases hr
        · obtain ⟨e, hx⟩ := this.2 hd
          exact ⟨fun h => (hd (h1 h)).elim, fun _ => ⟨e, by simp only [eval, hx]⟩⟩
  | cond c a b ihc iha ihb =>
    simp only [translate] at h
    split at h
    · rename_i dc vc ta da va tb db vb hc ha hb
      split at h
      · subst_vars; cases h
        have hc := ihc hc; have ha := iha ha; have hb := ihb hb
        by_cases hd : E.prop dc
        · obtain ⟨x, hx, t, rfl, ht⟩ := hc.1 hd
          have hval (s : Term) (u : Term) (hs : E.prop vc → s = va) (hs' : ¬ E.prop vc → s = vb) (y : Val)
              (hy : ValRep E ty s y) : ValRep E ty (if ty = .bool then Term.mkChoice vc va vb else .ite vc va vb) y := by
            have _ := u
            cases ty <;> obtain ⟨z, rfl, hz⟩ := hy <;> refine ⟨z, rfl, ?_⟩
            · by_cases h : E.prop vc
              · rw [hz, hs h]; simp [h]
              · rw [hz, hs' h]; simp [h]
            all_goals
              by_cases h : E.prop vc
              · rw [← hz, hs h]; simp [Env.int, h]
              · rw [← hz, hs' h]; simp [Env.int, h]
          cases t
          · have hv : ¬ E.prop vc := by simpa using ht
            simp only [Means, eval, hx, prop_mkAnd, prop_mkChoice, hd, hv, not_false_eq_true, true_and, false_and, false_or]
            refine ⟨fun h => ?_, hb.2⟩
            obtain ⟨y, hy, hr⟩ := hb.1 h
            exact ⟨y, hy, hval vb vb (fun h => (hv h).elim) (fun _ => rfl) y hr⟩
          · have hv : E.prop vc := by simpa using ht
            simp only [Means, eval, hx, prop_mkAnd, prop_mkChoice, hd, hv, not_true_eq_false, true_and, false_and, or_false]
            refine ⟨fun h => ?_, ha.2⟩
            obtain ⟨y, hy, hr⟩ := ha.1 h
            exact ⟨y, hy, hval va va (fun _ => rfl) (fun h => (h hv).elim) y hr⟩
        · obtain ⟨e, hx⟩ := hc.2 hd
          exact ⟨fun h => (hd ((prop_mkAnd E _ _).mp h).1).elim, fun _ => ⟨e, by simp only [eval, hx]⟩⟩
      · cases h
    · cases h
  | binary op c a b iha ihb =>
    simp only [translate] at h
    split at h
    · rename_i ta da va tb db vb ha hb
      split at h
      · subst_vars
        have ha := iha ha; have hb := ihb hb
        by_cases hda : E.prop da
        · obtain ⟨x, hx, hxr⟩ := ha.1 hda
          by_cases hdb : E.prop db
          · obtain ⟨y, hy, hyr⟩ := hb.1 hdb
            have hdd : E.prop (da.mkAnd db) := by simp [hda, hdb]
            have cmp (t : Term) (z : Bool) (ht : z = true ↔ E.prop t) (hev : eval vs r (.binary op c a b) = .ok (.bool z)) :
                Means E (eval vs r (.binary op c a b)) .bool (da.mkAnd db) t :=
              ⟨fun _ => ⟨_, hev, z, rfl, ht⟩, fun h => (h hdd).elim⟩
            cases tb
            · obtain ⟨p, rfl, hp⟩ := hxr
              obtain ⟨q, rfl, hq⟩ := hyr
              cases op <;> simp only [Option.some.injEq, Prod.mk.injEq, reduceCtorEq] at h <;> obtain ⟨rfl, rfl, rfl⟩ := h
              · refine cmp _ _ ?_ (by simp only [eval, hx, hy, Selvage.binop]; rfl)
                simp only [Env.prop, ← hp, ← hq]; cases p <;> cases q <;> simp
              · refine cmp _ _ ?_ (by simp only [eval, hx, hy, Selvage.binop]; rfl)
                simp only [Env.prop, ← hp, ← hq]; cases p <;> cases q <;> simp
              · refine ⟨fun _ => ⟨.bool (p && q), ?_, _, rfl, ?_⟩, fun h => (h (by simp [hda, hdb])).elim⟩
                · cases p <;> cases q <;> simp [eval, hx, hy]
                · simp [← hp, ← hq]
              · refine ⟨fun _ => ⟨.bool (p || q), ?_, _, rfl, ?_⟩, fun h => (h (by simp [hda, hdb])).elim⟩
                · cases p <;> cases q <;> simp [eval, hx, hy]
                · simp [← hp, ← hq]
            case big =>
              obtain ⟨p, rfl, hp⟩ := hxr
              obtain ⟨q, rfl, hq⟩ := hyr
              cases op <;> simp only [translate.arith, Option.some.injEq, Prod.mk.injEq, reduceCtorEq] at h <;> obtain ⟨rfl, rfl, rfl⟩ := h
              case add | sub | mul =>
                refine ⟨fun _ => ⟨.big _, ?_, _, rfl, rfl⟩, fun h => (h hdd).elim⟩
                simp only [eval, hx, hy, Selvage.binop, bigOp, numeric, int_mkAdd, int_mkSub, int_mkMul, hp, hq]
              all_goals
                refine cmp _ _ ?_ (by simp only [eval, hx, hy, Selvage.binop, bigOp, numeric]; rfl)
                simp [hp, hq]
            all_goals
              obtain ⟨hp, hpr⟩ := hxr.number (by simp) (by simp)
              obtain ⟨hq, hqr⟩ := hyr.number (by simp) (by simp)
              have hbin := binop_numbers (op := op) (c := c) (by simp) hp hq
              have zero : E.prop (vb.mkEq (.lit 0)).mkNot ↔ E.int vb ≠ 0 := by rw [prop_mkNot, prop_mkEq]; simp [Env.int]
              have hev (h1 : op ≠ .and) (h2 : op ≠ .or) : eval vs r (.binary op c a b) = Selvage.binop op c x y := by
                cases op <;> first | exact (h1 rfl).elim | exact (h2 rfl).elim | simp only [eval, hx, hy]
              cases op <;> simp only [Option.some.injEq, Prod.mk.injEq, reduceCtorEq] at h
              · obtain ⟨rfl, _, h2⟩ := fit_sound (E := E) h
                rw [hev (by simp) (by simp), hbin]; simpa only [numeric, int_mkAdd] using h2 hdd
              · obtain ⟨rfl, _, h2⟩ := fit_sound (E := E) h
                rw [hev (by simp) (by simp), hbin]; simpa only [numeric, int_mkSub] using h2 hdd
              · obtain ⟨rfl, _, h2⟩ := fit_sound (E := E) h
                rw [hev (by simp) (by simp), hbin]; simpa only [numeric, int_mkMul] using h2 hdd
              · obtain ⟨rfl, h1, h2⟩ := fit_sound (E := E) h
                rw [hev (by simp) (by simp), hbin]
                by_cases hz : E.int vb = 0
                · exact ⟨fun h => (zero.mp ((prop_mkAnd E _ _).mp (h1 h)).2 hz).elim, fun _ => ⟨.divideByZero, by simp only [numeric, hz, ite_true]⟩⟩
                · have := h2 ((prop_mkAnd E _ _).mpr ⟨hdd, zero.mpr hz⟩)
                  simpa only [numeric, hz, ite_false, int_mkQuot] using this
              · split at h
                case h_2 => cases h
                rename_i d1 v1 hq1
                obtain ⟨rfl, h1, h2⟩ := fit_sound (E := E) h
                obtain ⟨_, h3, h4⟩ := fit_sound (E := E) hq1
                rw [hev (by simp) (by simp), hbin]
                by_cases hz : E.int vb = 0
                · exact ⟨fun h => (zero.mp ((prop_mkAnd E _ _).mp (h3 (h1 h))).2 hz).elim, fun _ => ⟨.divideByZero, by simp only [numeric, hz, ite_true]⟩⟩
                · have hm := h4 ((prop_mkAnd E _ _).mpr ⟨hdd, zero.mpr hz⟩)
                  rw [int_mkQuot] at hm
                  simp only [numeric, hz, ite_false]
                  by_cases hd1 : E.prop d1
                  · obtain ⟨z, hz', _⟩ := hm.1 hd1
                    have := h2 hd1
                    rw [int_mkRem] at this
                    simpa only [hz'] using this
                  · obtain ⟨z, hz'⟩ := hm.2 hd1
                    exact ⟨fun h => (hd1 (h1 h)).elim, fun _ => ⟨z, by simp only [hz']⟩⟩
              · obtain ⟨rfl, _, h2⟩ := fit_sound (E := E) h
                rw [hev (by simp) (by simp), hbin]; simpa only [numeric, int_mkBand E hpr hqr] using h2 hdd
              · obtain ⟨rfl, _, h2⟩ := fit_sound (E := E) h
                rw [hev (by simp) (by simp), hbin]; simpa only [numeric, int_mkBor E hpr hqr] using h2 hdd
              · obtain ⟨rfl, _, h2⟩ := fit_sound (E := E) h
                rw [hev (by simp) (by simp), hbin]; simpa only [numeric, int_mkBxor E hpr hqr] using h2 hdd
              all_goals
                obtain ⟨rfl, rfl, rfl⟩ := h
                refine cmp _ _ ?_ (by rw [hev (by simp) (by simp), hbin]; rfl)
                simp
          · obtain ⟨e, hy⟩ := hb.2 hdb
            have strict (hd : E.prop d → E.prop db) (h1 : op ≠ .and) (h2 : op ≠ .or) :
                Means E (eval vs r (.binary op c a b)) ty d v :=
              ⟨fun h => (hdb (hd h)).elim, fun _ => ⟨e, by
                cases op <;> first | exact (h1 rfl).elim | exact (h2 rfl).elim | simp only [eval, hx, hy]⟩⟩
            cases tb
            · obtain ⟨p, rfl, hp⟩ := hxr
              cases op <;> simp only [Option.some.injEq, Prod.mk.injEq, reduceCtorEq] at h <;> obtain ⟨rfl, rfl, rfl⟩ := h
              · exact strict (fun h => ((prop_mkAnd E _ _).mp h).2) (by simp) (by simp)
              · exact strict (fun h => ((prop_mkAnd E _ _).mp h).2) (by simp) (by simp)
              · cases p
                · have hv : ¬ E.prop va := by simpa using hp
                  exact ⟨fun _ => ⟨.bool false, by simp only [eval, hx], _, rfl, by simp [hv]⟩, fun h => (h (by simp [hda, hv])).elim⟩
                · have hv : E.prop va := by simpa using hp
                  exact ⟨fun h => by simp [hda, hv, hdb] at h, fun _ => ⟨e, by simp only [eval, hx, hy]⟩⟩
              · cases p
                · have hv : ¬ E.prop va := by simpa using hp
                  exact ⟨fun h => by simp [hda, hv, hdb] at h, fun _ => ⟨e, by simp only [eval, hx, hy]⟩⟩
                · have hv : E.prop va := by simpa using hp
                  exact ⟨fun _ => ⟨.bool true, by simp only [eval, hx], _, rfl, by simp [hv]⟩, fun h => (h (by simp [hda, hv])).elim⟩
            case big =>
              cases op <;> simp only [translate.arith, Option.some.injEq, Prod.mk.injEq, reduceCtorEq] at h <;> obtain ⟨rfl, rfl, rfl⟩ := h <;>
                exact strict (fun h => ((prop_mkAnd E _ _).mp h).2) (by simp) (by simp)
            all_goals
              cases op <;> simp only [Option.some.injEq, Prod.mk.injEq, reduceCtorEq] at h
              case rem =>
                split at h
                case h_2 => cases h
                rename_i hq1
                obtain ⟨_, h1, _⟩ := fit_sound (E := E) h
                obtain ⟨_, h3, _⟩ := fit_sound (E := E) hq1
                exact strict (fun h => ((prop_mkAnd E _ _).mp ((prop_mkAnd E _ _).mp (h3 (h1 h))).1).2) (by simp) (by simp)
              case div =>
                obtain ⟨_, h1, _⟩ := fit_sound (E := E) h
                exact strict (fun h => ((prop_mkAnd E _ _).mp ((prop_mkAnd E _ _).mp (h1 h)).1).2) (by simp) (by simp)
              case add | sub | mul | bitAnd | bitOr | bitXor =>
                obtain ⟨_, h1, _⟩ := fit_sound (E := E) h
                exact strict (fun h => ((prop_mkAnd E _ _).mp (h1 h)).2) (by simp) (by simp)
              all_goals
                obtain ⟨rfl, rfl, rfl⟩ := h
                exact strict (fun h => ((prop_mkAnd E _ _).mp h).2) (by simp) (by simp)
        · obtain ⟨e, hx⟩ := ha.2 hda
          have strict (hd : E.prop d → E.prop da) : Means E (eval vs r (.binary op c a b)) ty d v :=
            ⟨fun h => (hda (hd h)).elim, fun _ => ⟨e, by cases op <;> simp only [eval, hx]⟩⟩
          -- Each case by its name: a wrong proof tried first unfolds the terms on both sides before it fails (issue 177).
          cases tb
          case bool =>
            cases op <;> simp only [Option.some.injEq, Prod.mk.injEq, reduceCtorEq] at h <;> obtain ⟨rfl, rfl, rfl⟩ := h <;>
              exact strict fun h => ((prop_mkAnd E _ _).mp h).1
          case big =>
            cases op <;> simp only [translate.arith, Option.some.injEq, Prod.mk.injEq, reduceCtorEq] at h <;> obtain ⟨rfl, rfl, rfl⟩ := h <;>
              exact strict fun h => ((prop_mkAnd E _ _).mp h).1
          all_goals
            cases op <;> simp only [Option.some.injEq, Prod.mk.injEq, reduceCtorEq] at h
            case rem =>
              split at h
              case h_2 => cases h
              rename_i hq1
              obtain ⟨_, h1, _⟩ := fit_sound (E := E) h
              obtain ⟨_, h3, _⟩ := fit_sound (E := E) hq1
              exact strict fun h => ((prop_mkAnd E _ _).mp ((prop_mkAnd E _ _).mp (h3 (h1 h))).1).1
            case div =>
              obtain ⟨_, h1, _⟩ := fit_sound (E := E) h
              exact strict fun h => ((prop_mkAnd E _ _).mp ((prop_mkAnd E _ _).mp (h1 h)).1).1
            case add | sub | mul | bitAnd | bitOr | bitXor =>
              obtain ⟨_, h1, _⟩ := fit_sound (E := E) h
              exact strict fun h => ((prop_mkAnd E _ _).mp (h1 h)).1
            all_goals
              obtain ⟨rfl, rfl, rfl⟩ := h
              exact strict fun h => ((prop_mkAnd E _ _).mp h).1
      · cases h
    · cases h

/-! ## Observations -/

section
variable {p : Program} (hi : p.image = E.image) (hE : E.world.Ok E.image)

include hi hE in
theorem deref_sound {old : Bool} (fs : List Nat) {v : SVal} {w : SWorld} {W : World} {k : Option SVal → SWorld → VC}
    (hr : Rep E w W) (hv : v.Ok E w.news.length) (h : (derefVC E.params p old v fs w k).holds E) :
    ∃ r w', w.Same w' ∧ Rep E w' W ∧ OptOk E w.news.length r ∧ (k r w').holds E ∧
      deref E.image (if old then E.world.heap else W.heap) (v.den E) fs = r.map (SVal.den E) := by
  induction fs generalizing v w with
  | nil => exact ⟨some v, w, .refl w, hr, by intro u hu; cases hu; exact hv, h, by simp [deref]⟩
  | cons f fs ih =>
    simp only [derefVC, hi] at h
    obtain ⟨r, w1, hs, hr1, h, hu, h3⟩ := stepVC_sound hE hr hv h
    rcases h3 with ⟨ha, rfl⟩ | ⟨a, ha, hload⟩
    · exact ⟨none, w1, hs, hr1, (by intro u hu; cases hu), h, by simp only [ha, deref]; rfl⟩
    cases r with
    | none => exact ⟨none, w1, hs, hr1, (by intro u hu; cases hu), h, by simp only [ha, deref, hload, Option.map_none]⟩
    | some u =>
      obtain ⟨r, w2, hs2, hr2, hok, h, hd⟩ := ih hr1 (by rw [hs.news]; exact hu u rfl) h
      exact ⟨r, w2, hs.trans hs2, hr2, by rw [hs.news] at hok; exact hok, h, by simp only [ha, deref, hload, Option.map_some]; exact hd⟩

/-- The view that belongs to symbolic arguments, a world and a symbolic result. -/
noncomputable def viewOf (E : Env) (args : List SVal) (W : World) (result : Option SVal) : View :=
  ⟨args.map (SVal.den E), E.world.heap, W.heap, result.map (SVal.den E), E.world.texts⟩

variable {args : List SVal} {result : Option SVal}

include hi hE in
theorem place_sound {q : Place} {w : SWorld} {W : World} {k : Option SVal → SWorld → VC} (hr : Rep E w W)
    (ha : AllOk E w.news.length args) (hres : OptOk E w.news.length result)
    (h : (placeVC E.params p args result q w k).holds E) :
    ∃ r w', w.Same w' ∧ Rep E w' W ∧ OptOk E w.news.length r ∧ (k r w').holds E ∧
      q.at E.image (viewOf E args W result) = r.map (SVal.den E) := by
  unfold placeVC at h
  split at h
  · rename_i start hstart
    have hok : start.Ok E w.news.length := by
      split at hstart
      · exact ha.get hstart
      · exact hres _ hstart
    have hat : (match q.root with | .arg n => (viewOf E args W result).args[n]? | .result => (viewOf E args W result).result) = some (start.den E) := by
      split at hstart <;> simp only [viewOf, *, List.getElem?_map, Option.map_some]
    split at h
    · exact h.elim
    · obtain ⟨r, w', h1, h2, h3, h4, h5⟩ := deref_sound hi hE q.fields hr hok h
      refine ⟨r, w', h1, h2, h3, h4, ?_⟩
      revert hat; unfold Place.at
      cases q.root <;> intro hat <;> simp only at hat ⊢ <;> rw [hat] <;> exact h5
  · rename_i hstart
    refine ⟨none, w, .refl w, hr, (by intro u hu; cases hu), h, ?_⟩
    have hat : (match q.root with | .arg n => (viewOf E args W result).args[n]? | .result => (viewOf E args W result).result) = none := by
      split at hstart <;> simp only [viewOf, *, List.getElem?_map, Option.map_none]
    revert hat; unfold Place.at
    cases q.root <;> intro hat <;> simp only at hat ⊢ <;> rw [hat] <;> rfl

theorem valueTerm_sound {n : Nat} {ty : Ty} {v : SVal} {t : Term} (hv : v.Ok E n) (h : valueTerm ty v = some t) :
    ∃ x, toVal ty (v.den E) = some x ∧ ValRep E ty t x := by
  unfold valueTerm at h
  split at h
  · rename_i u
    rcases asFlag_int E h with ⟨h1, h2⟩ | ⟨h1, h2⟩
    · exact ⟨.bool true, by simp [SVal.den, toVal, h2], _, rfl, by simp [h1]⟩
    · exact ⟨.bool false, by simp [SVal.den, toVal, h2], _, rfl, by simp [h1]⟩
  · cases h; exact ⟨_, rfl, _, rfl, (toInt_ofInt32 hv).symm⟩
  · cases h; exact ⟨_, rfl, _, rfl, (toInt_ofInt64 hv).symm⟩
  · cases h; exact ⟨_, rfl, _, rfl, by rw [int_mkUns32, toNat_ofInt32]⟩
  · cases h; exact ⟨_, rfl, _, rfl, by rw [int_mkUns64, toNat_ofInt64]⟩
  · cases h; exact ⟨_, rfl, _, rfl, rfl⟩
  · cases h

theorem missing_ty (ty : Ty) : (missing ty).ty ≠ ty := by cases ty <;> simp [missing]

include hi hE in
theorem joined_sound {t : Joined} : ∀ {w : SWorld} {W : World} {k : Option (Term × Term) → SWorld → VC}, Rep E w W → AllOk E w.news.length args → OptOk E w.news.length result →
    (joinedVC E.params p args result t w k).holds E →
    ∃ r w', w.Same w' ∧ Rep E w' W ∧ (k r w').holds E ∧ match r with
      | some u => ∃ x, t.read E.image (viewOf E args W result) = some x ∧ TextRep E u x
      | none => t.read E.image (viewOf E args W result) = none := by
  induction t with
  | place q =>
    intro w W k hr ha hres h
    simp only [joinedVC] at h
    obtain ⟨r, w1, h1, h2, h3, h, h5⟩ := place_sound hi hE hr ha hres h
    cases r with
    | none => exact ⟨none, w1, h1, h2, h, by simp only [Joined.read, h5, Option.map_none, Option.bind_none]⟩
    | some v =>
      simp only [hi] at h
      obtain ⟨t, w2, x, h1', h2', h, h6, h7⟩ := textVC_sound hE h2 (by rw [h1.news]; exact h3 v rfl) h
      exact ⟨some t, w2, h1.trans h1', h2', h, x, by simp only [Joined.read, h5, Option.map_some, Option.bind_some]; exact h6, h7⟩
  | literal n l => intro w W k hr _ _ h; exact ⟨_, w, .refl w, hr, h, _, rfl, literal_text n l⟩
  | decimal q =>
    intro w W k hr ha hres h
    simp only [joinedVC] at h
    obtain ⟨r, w1, h1, h2, h3, h, h5⟩ := place_sound hi hE hr ha hres h
    split at h
    · exact ⟨none, w1, h1, h2, h, by simp only [Joined.read, h5, Option.map_none]⟩
    · rename_i a
      have ha' : In32 (E.int a) := h3 _ rfl
      exact ⟨some (writtenTerm a), w1, h1, h2, h, _, by simp only [Joined.read, h5, Option.map_some, SVal.den, signExtend_ofInt ha'], writtenTerm_sound a⟩
    · rename_i a
      exact ⟨some (writtenTerm a), w1, h1, h2, h, _, by simp only [Joined.read, h5, Option.map_some, SVal.den], writtenTerm_sound a⟩
    · exact h.elim
  | join a b iha ihb =>
    intro w W k hr ha hres h
    simp only [joinedVC] at h
    obtain ⟨x, w1, h1, h2, h, hx⟩ := iha hr ha hres h
    obtain ⟨y, w2, h1', h2', h, hy⟩ := ihb h2 (by rw [h1.news]; exact ha) (by rw [h1.news]; exact hres) h
    refine ⟨_, w2, h1.trans h1', h2', h, ?_⟩
    cases x with
    | none => simp only at hx; simp only [Joined.read, hx]
    | some x =>
      obtain ⟨x', hx, hx'⟩ := hx
      cases y with
      | none => simp only at hy; simp only [Joined.read, hx, hy]
      | some y =>
        obtain ⟨y', hy, hy'⟩ := hy
        exact ⟨_, by simp only [Joined.read, hx, hy]; rfl, joinTerm_sound hx' hy'⟩

theorem deref_append (i : Image) (heap : List Obj) (fs : List Nat) : ∀ (v : Value) (f : Nat), deref i heap v (fs ++ [f]) = (deref i heap v fs).bind fun v => deref i heap v [f] := by
  induction fs with
  | nil => intro v f; simp only [List.nil_append, deref, Option.bind_some]
  | cons g fs ih =>
    intro v f
    cases v with
    | ref r => cases r with
      | none => simp only [List.cons_append, deref, Option.bind_none]
      | some a =>
        simp only [List.cons_append, deref]
        split
        · exact ih _ _
        · rfl
    | _ => simp only [List.cons_append, deref, Option.bind_none]

include hi hE in
/-- What is read of a string is what the place reads there, or nothing where the string is null. -/
theorem ofText_sound {v : SVal} {f : Nat} {old : Bool} {ty : Ty} {w : SWorld} {W : World} {k : Ty × Option (Term × Term) → SWorld → VC} (hr : Rep E w W)
    (hv : v.Ok E w.news.length) (h : (ofTextVC E.params p v f old ty w k).holds E) :
    ∃ t w', w.Same w' ∧ Rep E w' W ∧ (k t w').holds E ∧ ObsRep E t (((deref E.image (if old then E.world.heap else W.heap) (v.den E) [f]).bind (toVal ty)).getD (missing ty)) := by
  have plain (h : (ofTextVC.plain E.params p v f old ty w k).holds E) :
      ∃ t w', w.Same w' ∧ Rep E w' W ∧ (k t w').holds E ∧ ObsRep E t (((deref E.image (if old then E.world.heap else W.heap) (v.den E) [f]).bind (toVal ty)).getD (missing ty)) := by
    simp only [ofTextVC.plain, hi] at h
    obtain ⟨r, w', h1, h2, h, hu, h3⟩ := stepVC_sound hE hr hv h
    have hd : deref E.image (if old then E.world.heap else W.heap) (v.den E) [f] = r.map (SVal.den E) := by
      rcases h3 with ⟨ha, rfl⟩ | ⟨a, ha, hstep⟩
      · simp only [ha, deref, Option.map_none]
      · simp only [ha, deref, hstep]; cases r <;> rfl
    rw [hd]
    cases r with
    | none => exact ⟨_, w', h1, h2, h, missing_ty ty⟩
    | some v =>
      simp only at h
      split at h
      · rename_i t ht
        obtain ⟨x, hx, hxr⟩ := valueTerm_sound (hu v rfl) ht
        exact ⟨_, w', h1, h2, h, .sure (by simpa [hx] using hxr)⟩
      · exact h.elim
  unfold ofTextVC at h
  simp only [hi] at h
  split at h
  case h_2 => exact plain h
  rename_i l number length htf
  split at h
  case h_2 => exact plain h
  rename_i nf lf c hnf hlf hcls
  split at h
  case isFalse => exact plain h
  rename_i hc
  obtain ⟨hf, _, hc1, hc2, hk1, hk2, hwr⟩ := hc
  obtain ⟨w', h1, h2, h, h3⟩ := textFields_sound hE hr hv hcls hnf hlf hc1 hc2 hk1 hk2 hwr h
  refine ⟨_, w', h1, h2, h, ?_⟩
  have hprop : E.prop (.not (isNull l)) ↔ E.loc l ≠ none := by simp only [Env.prop, isNull_iff]
  refine ⟨fun hd => ?_, fun hd => ?_⟩
  · rw [hprop] at hd
    cases hl : E.loc l with
    | none => exact (hd hl).elim
    | some a =>
      obtain ⟨n, m, hn, hm, en, em⟩ := h3 old a hl
      rcases hf with ⟨rfl, rfl⟩ | ⟨rfl, rfl⟩
      · simp only [SVal.den, hl, deref, step_of_load hn, Option.bind_some, toVal, Option.getD_some]; exact ⟨n, rfl, en⟩
      · simp only [SVal.den, hl, deref, step_of_load hm, Option.bind_some, toVal, Option.getD_some]; exact ⟨m, rfl, em⟩
  · have hl : E.loc l = none := Classical.byContradiction fun h => hd (hprop.mpr h)
    simp only [SVal.den, hl, deref, Option.bind_none, Option.getD_none]; exact missing_ty ty

include hE in
theorem keyValue_sound {v : SVal} {old : Bool} {w : SWorld} {W : World} {k : Option Term → SWorld → VC} (hr : Rep E w W) (hv : v.Ok E w.news.length)
    (h : (keyValueVC E.image E.params v old w k).holds E) :
    ∃ r w', w.Same w' ∧ Rep E w' W ∧ (k r w').holds E ∧ match r with
      | some t => ∃ b, E.image.keyOf (if old then E.world.heap else W.heap) (v.den E) = some b ∧ E.int t = b
      | none => E.image.keyOf (if old then E.world.heap else W.heap) (v.den E) = none := by
  unfold keyValueVC at h
  split at h
  · rename_i t
    refine ⟨some t, w, .refl w, hr, h, _, rfl, ?_⟩
    exact (toInt_ofInt32 hv).symm
  · rename_i t; exact ⟨some t, w, .refl w, hr, h, _, rfl, (toInt_ofInt64 hv).symm⟩
  · exact ⟨none, w, .refl w, hr, h, rfl⟩
  · rename_i n
    obtain ⟨t, w', x, h1, h2, h, h3, h4⟩ := textVC_sound hE hr hv h
    refine ⟨some t.1, w', h1, h2, h, x.1, ?_, h4.1⟩
    simp only [SVal.den] at h3 ⊢
    simp only [Image.keyOf, h3, Option.map_some]
  · rename_i l
    obtain ⟨b, w1, h1, hp, hb, h⟩ := branch_sound hr.path h
    rw [isNull_iff] at hb
    have hr1 := hr.same h1 hp
    split at h
    · rename_i hb'
      exact ⟨none, w1, h1, hr1, h, by simp only [SVal.den, hb.mp hb', Image.keyOf]⟩
    · rename_i hb'
      obtain ⟨t, w', x, h1', h2, h, h3, h4⟩ := textVC_sound hE hr1 (by rw [h1.news]; exact hv) h
      refine ⟨some t.1, w', h1.trans h1', h2, h, x.1, ?_, h4.1⟩
      cases hl : E.loc l with
      | none => exact (hb' (hb.mpr hl)).elim
      | some a => simp only [SVal.den, hl] at h3 ⊢; simp only [Image.keyOf, h3, Option.map_some]
  · exact h.elim

include hi hE in
theorem key_sound {key : Key} {w : SWorld} {W : World} {k : Option Term → SWorld → VC} (hr : Rep E w W) (ha : AllOk E w.news.length args) (hres : OptOk E w.news.length result)
    (h : (keyVC E.params p args result key w k).holds E) :
    ∃ r w', w.Same w' ∧ Rep E w' W ∧ (k r w').holds E ∧ match r with
      | some t => ∃ b, key.read E.image (viewOf E args W result) = some b ∧ E.int t = b
      | none => key.read E.image (viewOf E args W result) = none := by
  cases key with
  | place q =>
    simp only [keyVC] at h
    obtain ⟨r, w1, h1, h2, h3, h, h5⟩ := place_sound hi hE hr ha hres h
    cases r with
    | none => exact ⟨none, w1, h1, h2, h, by simp only [Key.read, h5, Option.map_none, Option.bind_none]⟩
    | some v =>
      obtain ⟨r, w2, h1', h2', h, h6⟩ := keyValue_sound hE h2 (by rw [h1.news]; exact h3 v rfl) (hi ▸ h)
      refine ⟨r, w2, h1.trans h1', h2', h, ?_⟩
      cases r with
      | none => simp only [Key.read, h5, Option.map_some, Option.bind_some]; exact h6
      | some t => simp only [Key.read, h5, Option.map_some, Option.bind_some]; exact h6
  | literal n => exact ⟨some (.lit n), w, .refl w, hr, h, n, rfl, by simp only [Env.int]⟩

/-- A position is the number it is made from. -/
theorem position_sound {t : Term} {l : Loc} (h : t.position = some l) : E.position l = E.int t := by
  fun_induction Term.position t generalizing l
  case case16 b a k c hc ih =>
    obtain ⟨rfl, rfl⟩ := hc
    obtain ⟨x, hx, rfl⟩ := Option.map_eq_some_iff.mp h
    have e0 : E.int (.lit 0) = 0 := by simp only [Env.int]
    simp only [Env.position, Env.int, Env.prop, ih hx]
    by_cases hb : 0 ≤ E.int b
    · rw [Int.tdiv_eq_ediv_of_nonneg hb]; exact (ite_eq_left hb).symm
    · rw [tdiv_neg_side hb]; exact (ite_eq_right hb).symm
  all_goals first
    | (cases h; done)
    | (cases h; simp only [Env.position, Env.int]; done)
    | (cases h; simp_all only [Env.position, Env.int]; done)
    | (obtain ⟨x, hx, rfl⟩ := Option.map_eq_some_iff.mp h; rename_i ih; simp only [Env.position, Env.int, ih hx]; done)

/-- An entry at a position is what its type says. -/
theorem entryValue_sound (hE : E.world.Ok E.image) {l p : Loc} {a : Nat} {b : Bool} {k : Kind} {vs : List Value} {v : SVal} {known : Term}
    (hl : E.loc l = some a) (hk : locItems E.image E.params l = some (b, k)) (ha : E.world.heap[a]? = some (.items b k vs))
    (hi : (E.position p).toNat < vs.length) (h : entryValue l p k = some (v, known)) :
    vs[(E.position p).toNat]? = some (v.den E) ∧ (∀ n, v.Ok E n) ∧ E.prop known := by
  have hget : vs[(E.position p).toNat]? = some vs[(E.position p).toNat] := List.getElem?_eq_getElem hi
  have hkind := (hE.arrays a b k vs ha).2 _ (List.getElem_mem hi)
  have hit : (E.items (E.loc l))[(E.position p).toNat]? = some vs[(E.position p).toNat] := by rw [items_eq hl ha, hget]
  generalize vs[(E.position p).toNat] = x at hget hkind hit
  have hint : E.int (.entry l p) = x.int := by simp only [Env.int, hit, Option.map_some, Option.getD_some]
  have hloc : E.loc (.entry l p) = x.address := by simp only [Env.loc, hit, Option.map_some, Option.join_some]
  have e0 : E.int (.lit 0) = 0 := by simp only [Env.int]
  have e1 : E.int (.lit 1) = 1 := by simp only [Env.int]
  rw [hget]
  cases k <;> simp only [entryValue, Option.some.injEq, Prod.mk.injEq, reduceCtorEq] at h <;> obtain ⟨rfl, rfl⟩ := h
  · refine ⟨?_, ?_, ?_⟩
    · simp only [SVal.den, Env.int, Env.prop, hit]; rcases hkind with rfl | rfl <;> simp [Value.int]
    · intro n; simp only [SVal.Ok, Env.int]; split <;> simp [In32]
    · simp only [Env.prop, e0, e1, hint]; rcases hkind with rfl | rfl <;> simp [Value.int]
  · obtain ⟨n, rfl⟩ := hkind
    have hr : In32 (E.int (.entry l p)) := by rw [hint]; exact in32_toInt n
    exact ⟨by rw [den_i32 hint], fun _ => hr, by simpa using hr⟩
  · obtain ⟨n, rfl⟩ := hkind
    have hr : In64 (E.int (.entry l p)) := by rw [hint]; exact in64_toInt n
    exact ⟨by rw [den_i64 hint], fun _ => hr, by simpa using hr⟩
  · obtain ⟨n, rfl, hw, hlo, hhi⟩ := hkind
    have hr : E.int (.entry l p) = signed n := by rw [hint]; cases n <;> rfl
    refine ⟨?_, ?_, by rw [prop_between, hr]; exact ⟨hlo, hhi⟩⟩
    · cases n with
      | i32 n => rw [← hw]; simp only [wide, Bool.false_eq_true, ite_false]; rw [den_i32 hint]
      | i64 n => rw [← hw]; simp only [wide, ite_true]; rw [den_i64 hint]
    · intro _
      cases n with
      | i32 n => rw [← hw]; simp only [wide, Bool.false_eq_true, ite_false, SVal.Ok, hr]; exact in32_toInt n
      | i64 n => rw [← hw]; simp only [wide, ite_true, SVal.Ok, hr]; exact in64_toInt n
  · obtain ⟨r, rfl, href⟩ := hkind
    refine ⟨by simp only [SVal.den, hloc, Value.address], fun _ => ⟨?_, by intro b k h; cases h⟩, ?_⟩
    · simp only [locClass, hk, hloc, Value.address]; exact href
    · simp only [Env.prop, Env.int, hloc, Value.address]; cases r <;> simp [number] <;> omega
  · obtain ⟨r, rfl, harr⟩ := hkind
    refine ⟨by simp only [SVal.den, hloc, Value.address], fun _ => ⟨?_, by intro b k h; cases h⟩, ?_⟩
    · simp only [locClass, hk, hloc, Value.address]; intro a ha; obtain ⟨items, hi⟩ := harr a ha; exact ⟨_, hi, trivial⟩
    · simp only [Env.prop, Env.int, hloc, Value.address]; cases r <;> simp [number] <;> omega
  · obtain ⟨n, rfl⟩ := hkind
    exact ⟨by simp only [SVal.den, hint, Value.int], fun _ => trivial, by simp [Env.prop]⟩
  · obtain ⟨n, rfl⟩ := hkind
    exact ⟨by simp only [SVal.den, hint, Value.int], fun _ => trivial, by simp [Env.prop]⟩

theorem constantStep_sound {t : Term} {f : Nat} (h : constantStep t = some f) : ∃ n : Nat, n < 256 ∧ E.int t = n ∧ f = entryStep n := by
  unfold constantStep at h
  split at h
  · split at h
    · rename_i c hc; cases h
      exact ⟨c.toNat, by omega, by simp only [Env.int]; omega, rfl⟩
    · cases h
  · cases h

theorem eitherVC_sound {t : Term} {w : SWorld} {W : World} {k : Term → SWorld → VC} (hr : Rep E w W) (h : (eitherVC t w k).holds E) :
    ∃ u w', w.Same w' ∧ Rep E w' W ∧ E.int u = E.int t ∧ (k u w').holds E := by
  induction t generalizing w with
  | ite p a b _ iha ihb =>
    unfold eitherVC at h
    split at h
    · exact ⟨_, _, .refl _, hr, rfl, h⟩
    obtain ⟨d, w1, s1, p1, hd, h⟩ := branch_sound hr.path h
    have r1 := hr.same s1 p1
    split at h
    · rename_i hd'
      obtain ⟨u, w2, s2, r2, hu, h⟩ := iha r1 h
      exact ⟨u, w2, s1.trans s2, r2, by simp only [hu, Env.int, hd.mp hd', ite_true], h⟩
    · rename_i hd'
      obtain ⟨u, w2, s2, r2, hu, h⟩ := ihb r1 h
      exact ⟨u, w2, s1.trans s2, r2, by simp only [hu, Env.int, mt hd.mpr hd', ite_false], h⟩
  | _ => exact ⟨_, _, .refl _, hr, rfl, h⟩

/-- What stands at the position, and behind it along the fields. -/
theorem told_sound {ty : Option Ty} {r : Option SVal} {n : Nat} {w w' : SWorld} {W : World} {k : Ty × Option (Term × Term) → SWorld → VC} (hs : w.Same w') (hr : Rep E w' W)
    (hv : OptOk E n r) (h : (toldVC ty r w' k).holds E) (q at_ : Place) (fields : List Nat) (v : View) (he : q.entryAt E.image v at_ fields = r.map (SVal.den E)) :
    ∃ t w', w.Same w' ∧ Rep E w' W ∧ (k t w').holds E ∧ ObsRep E t ((Observation.entry q at_ fields ty).read E.image v) := by
  cases r with
  | none =>
    simp only [toldVC] at h
    refine ⟨_, w', hs, hr, h, ?_⟩
    cases ty with
    | none => simp only [Observation.read, he, Option.map_none]; exact missing_ty .bool
    | some ty => simp only [Observation.read, he, Option.map_none, Option.bind_none]; exact missing_ty ty
  | some u =>
    cases ty with
    | some ty =>
      simp only [toldVC] at h
      split at h
      · rename_i t ht
        obtain ⟨x, hx, hxr⟩ := valueTerm_sound (hv _ rfl) ht
        exact ⟨_, w', hs, hr, h, by simp only [Observation.read, he, Option.map_some, Option.bind_some, hx]; exact .sure hxr⟩
      · exact h.elim
    | none =>
      simp only [toldVC] at h
      split at h
      · rename_i t ht
        obtain ⟨a, b, ha, hb, hab⟩ := same_sound (hv _ rfl) (n := n) (u := .null) trivial ht
        simp only [SVal.den, Value.ref.injEq] at hb; subst hb
        exact ⟨_, w', hs, hr, h, by simp only [Observation.read, he, Option.map_some, ha]; exact .sure ⟨_, rfl, by rw [← hab]; cases a <;> simp⟩⟩
      · exact h.elim

include hi hE in
theorem entry_sound {q at_ : Place} {fields : List Nat} {ty : Option Ty} {w : SWorld} {W : World} {k : Ty × Option (Term × Term) → SWorld → VC} (hr : Rep E w W)
    (ha : AllOk E w.news.length args) (hres : OptOk E w.news.length result)
    (h : (placeVC E.params p args result q w fun v w => placeVC E.params p args result at_ w fun n w => match v, n with
      | some v, some (.i32 t) => eitherVC t w fun t w => chosenVC E.params p q.old v (.i32 t) w fun v w => match v with
        | some v => derefVC E.params p q.old v fields w fun v w => toldVC ty v w k
        | none => toldVC ty none w k
      | some _, some _ => .fail
      | _, _ => toldVC ty none w k).holds E) :
    ∃ t w', w.Same w' ∧ Rep E w' W ∧ (k t w').holds E ∧ ObsRep E t ((Observation.entry q at_ fields ty).read E.image (viewOf E args W result)) := by
  obtain ⟨v, w1, s1, r1, o1, g, e1⟩ := place_sound hi hE hr ha hres h
  clear h
  obtain ⟨n, w2, s2, r2, o2, h, e2⟩ := place_sound hi hE r1 (by rw [s1.news]; exact ha) (by rw [s1.news]; exact hres) g
  clear g
  have nothing {w' : SWorld} (hs : w.Same w') (hr : Rep E w' W) (h : (toldVC ty none w' k).holds E) (he : q.entryAt E.image (viewOf E args W result) at_ fields = none) :=
    told_sound (n := 0) hs hr (by intro u hu; cases hu) h q at_ fields _ he
  cases v with
  | none => exact nothing (s1.trans s2) r2 h (by simp only [Place.entryAt, e1, Option.map_none])
  | some v =>
  cases n with
  | none =>
    refine nothing (s1.trans s2) r2 h ?_
    simp only [Place.entryAt, e1, e2, Option.map_none]
    split <;> first | rfl | (rename_i h; cases h)
  | some n =>
  have number : ∃ t, n = .i32 t := by cases n <;> first | exact ⟨_, rfl⟩ | exact h.elim
  obtain ⟨t0, rfl⟩ := number
  obtain ⟨t, w3, s3, r3, ht, g⟩ := eitherVC_sound r2 h
  clear h
  replace s2 := s2.trans s3
  replace o2 : OptOk E w1.news.length (some (.i32 t)) := by intro u hu; cases hu; have := o2 _ rfl; simpa only [SVal.Ok, ht] using this
  replace e2 : at_.at E.image (viewOf E args W result) = Option.map (SVal.den E) (some (.i32 t)) := by rw [e2]; simp only [Option.map_some, SVal.den, ht]
  clear s3 r2 ht
  replace r2 := r3
  clear r3
  revert o2 e2 g
  generalize SVal.i32 t = n
  intro h o2 e2
  have hv : v.Ok E w.news.length := o1 v rfl
  have hn : n.Ok E w.news.length := by have := o2 n rfl; rwa [s1.news] at this
  simp only [Option.map_some] at e1 e2
  -- Once the entry is found, the fields follow.
  have found {a : Nat} {b : BitVec 32} {l : Bool} {elem : Kind} {vs : List Value} {u : SVal} {w' : SWorld} (ha : v.den E = .ref (some a)) (hb : n.den E = .num (.i32 b))
      (hO : (if q.old then E.world.heap else W.heap)[a]? = some (.items l elem vs)) (h0 : ¬ b.toInt < 0) (hget : vs[b.toInt.toNat]? = some (u.den E))
      (hs : w.Same w') (hr : Rep E w' W) (hu : u.Ok E w.news.length) (h : (derefVC E.params p q.old u fields w' fun v w => toldVC ty v w k).holds E) :
      ∃ t w', w.Same w' ∧ Rep E w' W ∧ (k t w').holds E ∧ ObsRep E t ((Observation.entry q at_ fields ty).read E.image (viewOf E args W result)) := by
    obtain ⟨r, w3, s3, r3, o3, h, e3⟩ := deref_sound hi hE fields hr (by rw [hs.news]; exact hu) h
    exact told_sound (hs.trans s3) r3 o3 h q at_ fields (viewOf E args W result)
      (by simp only [Place.entryAt, e1, e2, ha, hb]; simp only [viewOf, hO, h0, ite_false, hget, Option.bind_some]; exact e3)
  change (chosenVC E.params p q.old v n w3 _).holds E at h
  unfold chosenVC at h
  split at h
  · refine nothing (s1.trans s2) r2 h ?_
    simp only [Place.entryAt, e1, e2, SVal.den]
  · rename_i l t
    split at h
    case h_3 => exact h.elim
    · rename_i x f hl hf
      obtain ⟨l', elem⟩ := x
      rw [hi] at hl
      obtain ⟨c, hc, ht, rfl⟩ := constantStep_sound (E := E) hf
      rw [hi] at h
      obtain ⟨r, w3, s3, r3, h, hr, h3⟩ := stepVC_sound hE r2 (by rw [s2.news, s1.news]; exact hv) h
      have s3 := (s1.trans s2).trans s3
      have hbits : (BitVec.ofInt 32 (E.int t)).toInt = c := by rw [toInt_ofInt32 hn, ht]
      have hc0 : ¬ (c : Int) < 0 := by omega
      rcases h3 with ⟨ha, rfl⟩ | ⟨a, ha, hload⟩
      · refine nothing s3 r3 h ?_
        simp only [Place.entryAt, e1, e2, ha]
      obtain ⟨vs, hvs⟩ := hv.2 _ _ hl a (by simpa [SVal.den] using ha)
      have hO : (if q.old then E.world.heap else W.heap)[a]? = some (.items l' elem vs) := by split; exact hvs; exact r2.arrays a _ _ _ hvs
      have hget : vs[c]? = r.map (SVal.den E) := by
        rw [← hload]; simp only [Image.step, hO, entryOf_entryStep hc, Option.bind_some]
        rw [ite_eq_right]; unfold entryStep lengthStep; omega
      cases r with
      | none =>
        refine nothing s3 r3 h ?_
        simp only [Place.entryAt, e1, e2, ha]; simp only [SVal.den, viewOf, hO, hbits, hc0, ite_false, Int.toNat_natCast, hget, Option.map_none, Option.bind_none]
      | some u =>
        exact found ha rfl hO (by rw [hbits]; exact hc0) (by rw [hbits, Int.toNat_natCast]; exact hget) s3 r3 (by have := hr u rfl; rwa [s2.news, s1.news] at this) h
    rename_i l' elem pos hl hpos _
    rw [hi] at hl
    split at h
    case h_2 => exact h.elim
    rename_i u known hu
    obtain ⟨b, w3, s3, p3, hb, h⟩ := branch_sound r2.path h
    have r3 := r2.same s3 p3
    have s3 := (s1.trans s2).trans s3
    rw [isNull_iff] at hb
    split at h
    · rename_i hb'; refine nothing s3 r3 h ?_
      simp only [Place.entryAt, e1, e2, SVal.den, hb.mp hb']
    rename_i hb'
    cases hloc : E.loc l with
    | none => exact (hb' (hb.mpr hloc)).elim
    | some a =>
    obtain ⟨vs, hvs⟩ := hv.2 _ _ hl a hloc
    have hO : (if q.old then E.world.heap else W.heap)[a]? = some (.items l' elem vs) := by split; exact hvs; exact hr.arrays a _ _ _ hvs
    have hlen : E.int (.len l) = vs.length := by simp only [Env.int, items_eq hloc hvs]
    have h0 : E.int (.lit 0) = 0 := by simp only [Env.int]
    have hbits : (BitVec.ofInt 32 (E.int t)).toInt = E.int t := toInt_ofInt32 hn
    obtain ⟨b2, w4, s4, p4, hb2, h⟩ := branch_sound r3.path (h (lengthTerm_holds hE))
    have r4 := r3.same s4 p4
    have s4 := s3.trans s4
    rw [prop_mkLe, h0] at hb2
    split at h
    case isFalse hb2' =>
      refine nothing s4 r4 h ?_
      have : E.int t < 0 := by have := mt hb2.mpr hb2'; omega
      simp only [Place.entryAt, e1, e2, SVal.den, hloc]; simp only [viewOf, hO, hbits, this, ite_true]
    rename_i hb2'
    have hpos0 := hb2.mp hb2'
    obtain ⟨b3, w5, s5, p5, hb3, h⟩ := branch_sound r4.path h
    have r5 := r4.same s5 p5
    have s5 := s4.trans s5
    rw [prop_mkLt, hlen] at hb3
    split at h
    case isFalse hb3' =>
      refine nothing s5 r5 h ?_
      have : vs.length ≤ (E.int t).toNat := by have := mt hb3.mpr hb3'; omega
      simp only [Place.entryAt, e1, e2, SVal.den, hloc]; simp only [viewOf, hO, hbits, List.getElem?_eq_none this, Option.bind_none, ite_self]
    rename_i hb3'
    have hlt := hb3.mp hb3'
    have hat := position_sound (E := E) hpos
    obtain ⟨hget, hok, hknown⟩ := entryValue_sound (p := pos) hE hloc hl hvs (by omega) hu
    have h := h hknown
    have hp : PathOk E (learn w5.path known true) := learn_sound r5.path (by simpa using hknown)
    exact found (w' := { w5 with path := learn w5.path known true }) (by simp only [SVal.den, hloc]) rfl hO (by rw [hbits]; omega) (by rw [hbits, ← hat]; exact hget) (s5.trans ⟨rfl, rfl, rfl, rfl⟩)
      (r5.same ⟨rfl, rfl, rfl, rfl⟩ hp) (hok _) h
  · rename_i m i
    split at h
    case h_2 => exact h.elim
    rename_i elem vs hm
    split at h
    · exact h.elim
    rename_i hold
    simp only [Bool.not_eq_true] at hold
    rw [s2.news, s1.news] at hm
    obtain ⟨O, hO, rfl⟩ := hr.news m _ hm
    have hi32 : In32 i := by have := hn; simpa only [SVal.Ok, Env.int] using this
    have hbits : (BitVec.ofInt 32 i).toInt = i := toInt_ofInt32 hi32
    by_cases h0 : i < 0
    · simp only [h0, ite_true] at h
      refine nothing (s1.trans s2) r2 h ?_
      simp only [Place.entryAt, e1, e2, SVal.den]; simp only [viewOf, hold, Bool.false_eq_true, ite_false, hO, Env.int, hbits, h0, ite_true]
    simp only [h0, ite_false] at h
    cases hu : vs[i.toNat]? with
    | some u =>
      rw [hu] at h
      exact found rfl rfl (by rw [hold]; exact hO) (by simp only [Env.int, hbits]; exact h0) (by simp only [Env.int, hbits]; rw [List.getElem?_map, hu]; rfl) (s1.trans s2) r2
        ((hr.newsOk _ (List.mem_of_getElem? hm)).2 u (List.mem_of_getElem? hu)) h
    | none =>
      rw [hu] at h
      refine nothing (s1.trans s2) r2 h ?_
      simp only [Place.entryAt, e1, e2, SVal.den]; simp only [viewOf, hold, Bool.false_eq_true, ite_false, hO, Env.int, hbits, h0, List.getElem?_map, hu, Option.map_none, Option.bind_none]
  · exact h.elim

include hi hE in
theorem asked_sound {q : Place} {key : Key} {ty : Ty} {w : SWorld} {W : World} {k : Ty × Option (Term × Term) → SWorld → VC} (hr : Rep E w W)
    (ha : AllOk E w.news.length args) (hres : OptOk E w.news.length result)
    (h : (askedVC E.params p args result w k q key ty).holds E) :
    ∃ t w', w.Same w' ∧ Rep E w' W ∧ (k t w').holds E ∧ ObsRep E t ((Observation.asked q key ty).read E.image (viewOf E args W result)) := by
  unfold askedVC at h
  obtain ⟨r, w1, h1, h2, h3, h, h5⟩ := place_sound hi hE hr ha hres h
  split at h
  · exact ⟨_, w1, h1, h2, h, by simp only [Observation.read, h5, Option.map_none]; exact missing_ty ty⟩
  · exact ⟨_, w1, h1, h2, h, by simp only [Observation.read, h5, Option.map_some, SVal.den]; exact missing_ty ty⟩
  · rename_i l
    obtain ⟨b, w2, h1', hp, hb, h⟩ := branch_sound h2.path h
    rw [isNull_iff] at hb
    have hr2 := h2.same h1' hp
    split at h
    · rename_i hb'
      exact ⟨_, w2, h1.trans h1', hr2, h, by simp only [Observation.read, h5, Option.map_some, SVal.den, hb.mp hb']; exact missing_ty ty⟩
    · rename_i hb'
      have hn : w2.news = w.news := h1'.news.trans h1.news
      obtain ⟨r, w3, h1'', h2'', h, h6⟩ := key_sound hi hE hr2 (by rw [hn]; exact ha) (by rw [hn]; exact hres) h
      cases hl : E.loc l with
      | none => exact (hb' (hb.mpr hl)).elim
      | some a =>
        cases r with
        | none => exact ⟨_, w3, (h1.trans h1').trans h1'', h2'', h, by simp only [Observation.read, h5, Option.map_some, SVal.den, hl, h6]; exact missing_ty ty⟩
        | some t =>
          obtain ⟨b, h6, h7⟩ := h6
          simp only at h
          split at h
          case h_2 => exact h.elim
          rename_i u hu
          refine ⟨_, w3, (h1.trans h1').trans h1'', h2'', h, ?_⟩
          have hint (x : Nat) : E.int (.ask x (.addr l) t) = (E.world.texts.ask x a b).toInt := by simp only [Env.int, hl, number, Int.toNat_natCast, h7]
          have hzero : E.prop (.eq (.ask 0 (.addr l) t) (.lit 0)) ↔ E.world.texts.ask 0 a b = 0 := by
            simp only [Env.prop, hint]
            show _ = E.int (.lit 0) ↔ _
            simp only [Env.int]
            exact ⟨fun h => BitVec.eq_of_toInt_eq (by simpa using h), fun h => by rw [h]; rfl⟩
          have htx : (viewOf E args W result).texts = E.world.texts := rfl
          simp only [Observation.read, h5, Option.map_some, SVal.den, hl, h6, htx]
          unfold askedTerm at hu
          split at hu
          · cases hu
            exact .sure ⟨E.world.texts.ask 0 a b != 0, by simp only [ite_true], by rw [Env.prop, hzero]; simp only [bne_iff_ne, ne_eq]⟩
          · cases hu
            refine ⟨fun hd => ?_, fun hd => ?_⟩
            · rw [Env.prop, hzero] at hd
              simp only [reduceCtorEq, ite_false, hd, keptVal]
              refine ⟨_, rfl, ?_⟩
              have e : (E.world.texts.ask 1 a b).setWidth 32 = BitVec.ofInt 32 (E.world.texts.ask 1 a b).toInt := by
                apply BitVec.eq_of_toNat_eq
                rw [BitVec.toNat_setWidth, BitVec.toNat_ofInt, BitVec.toInt_eq_toNat_cond]; split <;> omega
              rw [Env.int, hint, e, ← ofInt32_wrap, toInt_ofInt32 (by unfold In32; omega)]
            · rw [Env.prop, hzero, Classical.not_not] at hd
              simp only [reduceCtorEq, ite_false, hd, ite_true]; exact missing_ty .int32
          · cases hu
            refine ⟨fun hd => ?_, fun hd => ?_⟩
            · rw [Env.prop, hzero] at hd
              simp only [reduceCtorEq, ite_false, hd, keptVal]
              exact ⟨_, rfl, hint 1⟩
            · rw [Env.prop, hzero, Classical.not_not] at hd
              simp only [reduceCtorEq, ite_false, hd, ite_true]; exact missing_ty .int64
          · cases hu
  · exact h.elim

include hi hE in
theorem observe_sound {o : Observation} {w : SWorld} {W : World} {k : Ty × Option (Term × Term) → SWorld → VC} (hr : Rep E w W)
    (ha : AllOk E w.news.length args) (hres : OptOk E w.news.length result)
    (h : (observeVC E.params p args result w k o).holds E) :
    ∃ t w', w.Same w' ∧ Rep E w' W ∧ (k t w').holds E ∧ ObsRep E t (o.read E.image (viewOf E args W result)) := by
  have whole {q : Place} {ty : Ty} (h : (observeVC.whole E.params p args result k q ty w).holds E) :
      ∃ t w', w.Same w' ∧ Rep E w' W ∧ (k t w').holds E ∧ ObsRep E t ((Observation.value q ty).read E.image (viewOf E args W result)) := by
    simp only [observeVC.whole] at h
    obtain ⟨r, w', h1, h2, h3, h, h5⟩ := place_sound hi hE hr ha hres h
    simp only [Observation.read, h5]
    cases r with
    | none => exact ⟨_, w', h1, h2, h, missing_ty ty⟩
    | some v =>
      simp only at h
      split at h
      · rename_i t ht
        obtain ⟨x, hx, hxr⟩ := valueTerm_sound (h3 v rfl) ht
        exact ⟨_, w', h1, h2, h, .sure (by simpa [hx] using hxr)⟩
      · exact h.elim
  cases o with
  | value q ty =>
    simp only [observeVC] at h
    split at h
    · rename_i f hf
      split at h
      · obtain ⟨r, w1, h1, h2, h3, h, h5⟩ := place_sound hi hE hr ha hres h
        have hq : q.fields = q.fields.dropLast ++ [f] := by
          obtain ⟨ys, hys⟩ := List.getLast?_eq_some_iff.mp hf
          rw [hys, List.dropLast_concat]
        have hat : q.at E.image (viewOf E args W result) =
            (Place.at E.image (viewOf E args W result) { q with fields := q.fields.dropLast }).bind fun v => deref E.image (if q.old then E.world.heap else W.heap) v [f] := by
          simp only [Place.at, viewOf]
          split
          · conv => lhs; rw [hq]
            exact deref_append _ _ _ _ _
          · rfl
        rw [h5] at hat
        cases r with
        | none => exact ⟨_, w1, h1, h2, h, by simp only [Observation.read, hat, Option.map_none, Option.bind_none]; exact missing_ty ty⟩
        | some v =>
          obtain ⟨t, w2, h1', h2', h, h6⟩ := ofText_sound hi hE h2 (by rw [h1.news]; exact h3 v rfl) h
          exact ⟨t, w2, h1.trans h1', h2', h, by simp only [Observation.read, hat, Option.map_some, Option.bind_some]; exact h6⟩
      · exact whole h
    · exact whole h
  | isNull q =>
    simp only [observeVC] at h
    obtain ⟨r, w', h1, h2, h3, h, h5⟩ := place_sound hi hE hr ha hres h
    simp only [Observation.read, h5]
    cases r with
    | none => exact ⟨_, w', h1, h2, h, missing_ty .bool⟩
    | some v =>
      simp only at h
      split at h
      · rename_i t ht
        obtain ⟨a, b, hv, hb, hab⟩ := same_sound (h3 v rfl) (n := w.news.length) (u := .null) trivial ht
        simp only [SVal.den, Value.ref.injEq] at hb; subst hb
        exact ⟨_, w', h1, h2, h, by simp only [Option.map_some, hv]; exact .sure ⟨_, rfl, by rw [← hab]; cases a <;> simp⟩⟩
      · exact h.elim
  | asked q key ty => simp only [observeVC] at h; exact asked_sound hi hE hr ha hres h
  | entry q at_ fields ty => simp only [observeVC] at h; exact entry_sound hi hE hr ha hres h
  | joined t length =>
    simp only [observeVC] at h
    obtain ⟨r, w', h1, h2, h, h5⟩ := joined_sound hi hE hr ha hres h
    refine ⟨_, w', h1, h2, h, ?_⟩
    cases r with
    | none => simp only at h5; simp only [Observation.read, h5, Option.map_none]; exact missing_ty _
    | some u =>
      obtain ⟨x, h5, h6, h7, _⟩ := h5
      simp only [Observation.read, h5, Option.map_some]
      cases length with
      | true => exact .sure ⟨_, rfl, h7⟩
      | false => exact .sure ⟨_, rfl, h6⟩
  | same q q' =>
    simp only [observeVC] at h
    obtain ⟨r, w', h1, h2, h3, h, h5⟩ := place_sound hi hE hr ha hres h
    obtain ⟨r', w2, h1', h2', h3', h, h5'⟩ := place_sound hi hE h2 (by rw [h1.news]; exact ha) (by rw [h1.news]; exact hres) h
    rw [h1.news] at h3'
    simp only [Observation.read, h5, h5']
    split at h
    · rename_i v u _
      split at h
      · rename_i t ht
        obtain ⟨a, b, hv, hb, hab⟩ := same_sound (h3 v rfl) (h3' u rfl) ht
        exact ⟨_, w2, h1.trans h1', h2', h, by simp only [Option.map_some, hv, hb]; exact .sure ⟨_, rfl, by simp [hab]⟩⟩
      · exact h.elim
    · split at h
      · exact ⟨_, w2, h1.trans h1', h2', h, by simp only [Option.map_none]; exact missing_ty .bool⟩
      · exact h.elim
    · refine ⟨_, w2, h1.trans h1', h2', h, ?_⟩
      simp only [Option.map_none]
      split
      · simp_all
      · exact missing_ty .bool

include hi hE in
theorem observeAll_sound {os : List Observation} {w : SWorld} {W : World} {k : List (Ty × Option (Term × Term)) → SWorld → VC}
    (hr : Rep E w W) (ha : AllOk E w.news.length args) (hres : OptOk E w.news.length result)
    (h : (observeAll E.params p args result os w k).holds E) :
    ∃ ts w', w.Same w' ∧ Rep E w' W ∧ (k ts w').holds E ∧
      EnvRep E ts (os.map (·.read E.image (viewOf E args W result))) := by
  induction os generalizing w k with
  | nil => exact ⟨[], w, .refl w, hr, h, .nil⟩
  | cons o os ih =>
    simp only [observeAll] at h
    obtain ⟨t, w1, h1, h2, h, h4⟩ := observe_sound hi hE hr ha hres h
    obtain ⟨ts, w2, h1', h2', h, h4'⟩ := ih h2 (by rw [h1.news]; exact ha) (by rw [h1.news]; exact hres) h
    exact ⟨t :: ts, w2, h1.trans h1', h2', h, .cons h4 h4'⟩
end

/-! ## Entries -/

/-- An entry is what its type says. -/
theorem itemValue_sound (hE : E.world.Ok E.image) {l : Loc} {a : Nat} {b : Bool} {k : Kind} {vs : List Value} {v : SVal} {known : Term} {q : Option Nat}
    (hl : E.loc l = some a) (hk : locItems E.image E.params l = some (b, k)) (ha : E.world.heap[a]? = some (.items b k vs))
    (hi : E.spot q < vs.length) (h : itemValue l k q = some (v, known)) :
    vs[E.spot q]? = some (v.den E) ∧ (∀ n, v.Ok E n) ∧ E.prop known := by
  have hget : vs[E.spot q]? = some vs[E.spot q] := List.getElem?_eq_getElem hi
  have hkind := (hE.arrays a b k vs ha).2 _ (List.getElem_mem hi)
  have hit : (E.items (E.loc l))[E.spot q]? = some vs[E.spot q] := by rw [items_eq hl ha, hget]
  generalize vs[E.spot q] = x at hget hkind hit
  cases k <;> simp only [itemValue, Option.some.injEq, Prod.mk.injEq, reduceCtorEq] at h <;> obtain ⟨rfl, rfl⟩ := h
  · obtain ⟨n, rfl⟩ := hkind
    have hr : E.int (.item l q) = n.toInt := by simp only [Env.int, hit, Option.map_some, Option.getD_some, Value.int]
    have hr' : In32 (E.int (.item l q)) := by rw [hr]; exact in32_toInt n
    exact ⟨by rw [hget, den_i32 hr], fun _ => hr', by simpa using hr'⟩
  · obtain ⟨n, rfl⟩ := hkind
    have hr : E.int (.item l q) = n.toInt := by simp only [Env.int, hit, Option.map_some, Option.getD_some, Value.int]
    have hr' : In64 (E.int (.item l q)) := by rw [hr]; exact in64_toInt n
    exact ⟨by rw [hget, den_i64 hr], fun _ => hr', by simpa using hr'⟩
  · obtain ⟨r, rfl, href⟩ := hkind
    have hloc : E.loc (.item l q) = r := by simp only [Env.loc, hit, Option.map_some, Value.address, Option.join_some]
    refine ⟨by rw [hget]; simp only [SVal.den, hloc], fun _ => ⟨?_, ?_⟩, ?_⟩
    · simp only [locClass, hk, hloc]; exact href
    · intro b k h; cases h
    · simp only [Env.prop, Env.int, hloc]; cases r <;> simp [number] <;> omega

/-! ## The position changes, the start does not -/


section
variable (E : Env) (i : Nat) (junk : Nat → Value)

theorem place_fixed {l : Loc} (h : l.fixed = true) : (E.at i junk).loc l = E.loc l ∧ (E.at i junk).position l = E.position l := by
  have items (r : Option Nat) : (E.at i junk).items r = E.items r := rfl
  induction l with
  | arg n => exact ⟨rfl, rfl⟩
  | field l f ih => simp only [Env.loc, Env.position, Env.slot, (ih h).1]; exact ⟨rfl, rfl⟩
  | static t => exact ⟨rfl, rfl⟩
  | target t => exact ⟨rfl, rfl⟩
  | item l q ih =>
    simp only [Loc.fixed, Bool.and_eq_true] at h
    obtain ⟨n, rfl⟩ := Option.isSome_iff_exists.mp h.1
    simp only [Env.loc, Env.position, (ih h.2).1]; exact ⟨rfl, rfl⟩
  | entry l p ihl ihp =>
    simp only [Loc.fixed, Bool.and_eq_true] at h
    simp only [Env.loc, Env.position, items, (ihl h.1).1, (ihp h.2).2, and_self]
  | lit n => simp only [Env.loc, Env.position, and_self]
  | len l ih => simp only [Env.loc, Env.position, items, (ih h).1, and_self]
  | plus a b iha ihb =>
    simp only [Loc.fixed, Bool.and_eq_true] at h
    simp only [Env.loc, Env.position, (iha h.1).2, (ihb h.2).2, and_self]
  | minus a b iha ihb =>
    simp only [Loc.fixed, Bool.and_eq_true] at h
    simp only [Env.loc, Env.position, (iha h.1).2, (ihb h.2).2, and_self]
  | over a k ih => simp only [Env.loc, Env.position, (ih h).2, and_self]
  | rest a k ih => simp only [Env.loc, Env.position, (ih h).2, and_self]
  | cut a k ih => simp only [Env.loc, Env.position, (ih h).2, and_self]

theorem loc_fixed {l : Loc} (h : l.fixed = true) : (E.at i junk).loc l = E.loc l := (place_fixed E i junk h).1

theorem term_fixed (t : Term) (h : t.fixed = true) : (E.at i junk).int t = E.int t ∧ ((E.at i junk).prop t ↔ E.prop t) := by
  induction t with
  | field l f => exact ⟨by simp only [Env.int, Env.slot, loc_fixed E i junk h]; rfl, by simp [Env.prop]⟩
  | addr l => exact ⟨by simp only [Env.int, loc_fixed E i junk h], by simp [Env.prop]⟩
  | len l => exact ⟨by simp only [Env.int, Env.items, loc_fixed E i junk h]; rfl, by simp [Env.prop]⟩
  | index | tally | count | every | amount => cases h
  | item l q =>
    simp only [Term.fixed, Bool.and_eq_true] at h
    obtain ⟨n, rfl⟩ := Option.isSome_iff_exists.mp h.1
    exact ⟨by simp only [Env.int, loc_fixed E i junk h.2]; rfl, by simp [Env.prop]⟩
  | same | number | total => exact ⟨by simp only [Env.int]; rfl, by simp [Env.prop]⟩
  | entry l p =>
    simp only [Term.fixed, Bool.and_eq_true] at h
    exact ⟨by simp only [Env.int, Env.items, loc_fixed E i junk h.1, (place_fixed E i junk h.2).2]; rfl, by simp [Env.prop]⟩
  | lit | arg | tt | ff => constructor <;> simp [Env.int, Env.prop, Env.at]
  | flag a ih =>
    have := (ih h).2
    refine ⟨?_, by simp [Env.prop]⟩
    by_cases hp : E.prop a
    · simp [Env.int, hp, this.mpr hp]
    · simp [Env.int, hp, mt this.mp hp]
  | dec a ih | wrap32 a ih | wrap64 a ih | uns32 a ih | uns64 a ih | not a ih | div a _ ih | mod a _ ih =>
    have := ih h; constructor <;> simp [Env.int, Env.prop, this]
  | cap a ih | written _ a ih => have := (ih h).1; exact ⟨by simp only [Env.int, this], by simp [Env.prop]⟩
  | char a i ih => have := (ih h).1; exact ⟨by simp only [Env.int, this]; rfl, by simp [Env.prop]⟩
  | ask q a k iha ihk =>
    simp only [Term.fixed, Bool.and_eq_true] at h
    exact ⟨by simp only [Env.int, (iha h.1).1, (ihk h.2).1]; rfl, by simp [Env.prop]⟩
  | join a la b lb iha ihla ihb ihlb =>
    simp only [Term.fixed, Bool.and_eq_true] at h
    exact ⟨by simp only [Env.int, (iha h.1.1.1).1, (ihla h.1.1.2).1, (ihb h.1.2).1, (ihlb h.2).1]; rfl, by simp [Env.prop]⟩
  | add a b iha ihb | sub a b iha ihb | mul a b iha ihb | eq a b iha ihb | lt a b iha ihb | le a b iha ihb | iff a b iha ihb
  | and a b iha ihb | or a b iha ihb | quot a b iha ihb | band a b iha ihb =>
    simp only [Term.fixed, Bool.and_eq_true] at h
    have h1 := iha h.1; have h2 := ihb h.2; constructor <;> simp [Env.int, Env.prop, h1, h2]
  | ite a b c iha ihb ihc =>
    simp only [Term.fixed, Bool.and_eq_true] at h
    have h1 := iha h.1.1; have h2 := ihb h.1.2; have h3 := ihc h.2
    refine ⟨?_, by simp [Env.prop]⟩
    by_cases hp : E.prop a
    · simp [Env.int, hp, h1.2.mpr hp, h2]
    · simp [Env.int, hp, mt h1.2.mp hp, h3]

theorem sval_fixed {v : SVal} (h : v.fixed = true) (n m : Nat) : v.den (E.at i junk) = v.den E ∧ (v.Ok E n → v.Ok (E.at i junk) m) := by
  cases v <;> simp only [SVal.fixed, reduceCtorEq] at h
  · have := (term_fixed E i junk _ h).1; exact ⟨by simp only [SVal.den, this], by simp only [SVal.Ok, this]; exact id⟩
  · have := (term_fixed E i junk _ h).1; exact ⟨by simp only [SVal.den, this], by simp only [SVal.Ok, this]; exact id⟩
  · exact ⟨rfl, fun _ => trivial⟩
  · have := loc_fixed E i junk h
    exact ⟨by simp only [SVal.den, this], by simp only [SVal.Ok, Env.Knows, this]; exact id⟩
  · have := (term_fixed E i junk _ h).1; exact ⟨by simp only [SVal.den, this], fun _ => trivial⟩
end


/-! ## Scans (ADR-74) -/

section
variable {E E' : Env} {q : Option Nat} (hi : E'.image = E.image) (ha : E'.args = E.args) (hw : E'.world = E.world) (hq : E'.index = E.spot q)

include hi ha hw hq in
theorem loc_placed {l : Loc} (h : l.simple = true) : E.loc (l.placed q) = E'.loc l := by
  induction l with
  | arg n => simp only [Loc.placed, Env.loc, ha]
  | field l f ih => simp only [Loc.placed, Env.loc, Env.slot, ih h, hi, hw]
  | static t | target t => simp only [Loc.placed, Env.loc, hw]
  | item l r ih =>
    simp only [Loc.simple, Bool.and_eq_true, Option.isNone_iff_eq_none] at h
    obtain ⟨rfl, h⟩ := h
    simp only [Loc.placed, Env.loc, Env.items, ih h, hw, Env.spot, Option.elim_none, hq]
  | entry | lit | len | plus | minus | over | rest | cut => cases h

include hi ha hw hq in
theorem term_placed {t : Term} (h : t.simple = true) : E.int (t.placed q) = E'.int t ∧ (E.prop (t.placed q) ↔ E'.prop t) := by
  induction t with
  | field l f => exact ⟨by simp only [Term.placed, Env.int, Env.slot, loc_placed hi ha hw hq h, hi, hw], by simp [Term.placed, Env.prop]⟩
  | addr l => exact ⟨by simp only [Term.placed, Env.int, loc_placed hi ha hw hq h], by simp [Term.placed, Env.prop]⟩
  | len l => exact ⟨by simp only [Term.placed, Env.int, Env.items, loc_placed hi ha hw hq h, hw], by simp [Term.placed, Env.prop]⟩
  | item l r =>
    simp only [Term.simple, Bool.and_eq_true, Option.isNone_iff_eq_none] at h
    obtain ⟨rfl, h⟩ := h
    exact ⟨by simp only [Term.placed, Env.int, Env.items, loc_placed hi ha hw hq h, hw, Env.spot, Option.elim_none, hq], by simp [Term.placed, Env.prop]⟩
  | index | tally | count | number | total | same | entry | every | amount => cases h
  | lit | tt | ff => constructor <;> simp [Term.placed, Env.int, Env.prop]
  | arg => constructor <;> simp [Term.placed, Env.int, Env.prop, ha]
  | flag a ih =>
    have := (ih h).2
    refine ⟨?_, by simp [Term.placed, Env.prop]⟩
    by_cases hp : E'.prop a
    · simp [Term.placed, Env.int, hp, this.mpr hp]
    · simp [Term.placed, Env.int, hp, mt this.mp hp]
  | dec a ih | wrap32 a ih | wrap64 a ih | uns32 a ih | uns64 a ih | not a ih | div a _ ih | mod a _ ih =>
    have := ih h; constructor <;> simp [Term.placed, Env.int, Env.prop, this]
  | cap a ih | written _ a ih => have := (ih h).1; exact ⟨by simp only [Term.placed, Env.int, this], by simp [Term.placed, Env.prop]⟩
  | char a i ih => have := (ih h).1; exact ⟨by simp only [Term.placed, Env.int, this, hw], by simp [Term.placed, Env.prop]⟩
  | ask n a k iha ihk =>
    simp only [Term.simple, Bool.and_eq_true] at h
    exact ⟨by simp only [Term.placed, Env.int, (iha h.1).1, (ihk h.2).1, hw], by simp [Term.placed, Env.prop]⟩
  | join a la b lb iha ihla ihb ihlb =>
    simp only [Term.simple, Bool.and_eq_true] at h
    exact ⟨by simp only [Term.placed, Env.int, (iha h.1.1.1).1, (ihla h.1.1.2).1, (ihb h.1.2).1, (ihlb h.2).1, hw], by simp [Term.placed, Env.prop]⟩
  | add a b iha ihb | sub a b iha ihb | mul a b iha ihb | eq a b iha ihb | lt a b iha ihb | le a b iha ihb | iff a b iha ihb
  | and a b iha ihb | or a b iha ihb | quot a b iha ihb | band a b iha ihb =>
    simp only [Term.simple, Bool.and_eq_true] at h
    have h1 := iha h.1; have h2 := ihb h.2; constructor <;> simp [Term.placed, Env.int, Env.prop, h1, h2]
  | ite a b c iha ihb ihc =>
    simp only [Term.simple, Bool.and_eq_true] at h
    have h1 := iha h.1.1; have h2 := ihb h.1.2; have h3 := ihc h.2
    refine ⟨?_, by simp [Term.placed, Env.prop]⟩
    by_cases hp : E'.prop a
    · simp [Term.placed, Env.int, hp, h1.2.mpr hp, h2]
    · simp [Term.placed, Env.int, hp, mt h1.2.mp hp, h3]
end

theorem loc_placed_none {l : Loc} (h : l.simple = true) : l.placed none = l := by
  induction l with
  | item l r ih => simp only [Loc.simple, Bool.and_eq_true, Option.isNone_iff_eq_none] at h; simp only [Loc.placed, ih h.2, h.1]
  | field l f ih => simp only [Loc.placed, ih h]
  | _ => rfl

theorem term_placed_none {t : Term} (h : t.simple = true) : t.placed none = t := by
  induction t <;> simp_all [Term.simple, Term.placed, loc_placed_none]

/-- The number and the place are those of the scan. -/
def Env.Scanned (E : Env) (n : Nat) (s : Scan) : Prop :=
  E.hits n = (List.range (E.items (E.loc s.of)).length).countP (E.meets s) ∧
    (0 < E.hits n → E.place n < (E.items (E.loc s.of)).length ∧ E.meets s (E.place n) = true ∧ ∀ i < E.place n, E.meets s i = false)

theorem scanned_at {n : Nat} {s : Scan} (h : E.Scanned n s) (hf : s.of.fixed = true) (i : Nat) (junk : Nat → Value) : (E.at i junk).Scanned n s := by
  unfold Env.Scanned at h ⊢
  rw [loc_fixed E i junk hf]; exact h

/-! ## The world at another position -/

theorem sval_steady {v : SVal} (h : v.steady = true) (i : Nat) (junk : Nat → Value) (n : Nat) :
    v.den (E.at i junk) = v.den E ∧ (v.Ok E n → v.Ok (E.at i junk) n) := by
  cases v with
  | new m => exact ⟨rfl, id⟩
  | code m => exact ⟨rfl, id⟩
  | _ => exact sval_fixed E i junk (by simpa only [SVal.steady] using h) n n

theorem gathered_at {s : Scan} {gives : SVal} (hf : s.of.fixed = true) (i : Nat) (junk : Nat → Value) : (E.at i junk).gathered s gives = E.gathered s gives := by
  unfold Env.gathered
  rw [loc_fixed E i junk hf]; rfl

theorem rep_at {w : SWorld} {W : World} (hs : w.steady = true) (hr : Rep E w W) (i : Nat) (junk : Nat → Value) :
    Rep (E.at i junk) w.anywhere W := by
  unfold SWorld.anywhere
  simp only [SWorld.steady, Bool.and_eq_true, List.isEmpty_iff, List.all_eq_true] at hs
  obtain ⟨⟨h1, h2⟩, h3⟩ := hs
  exact {
    size := hr.size
    old := fun a exact types values h => by
      obtain ⟨values', h4, h5⟩ := hr.old a exact types values h
      exact ⟨values', h4, fun f => by have := h5 f; simp only [h1, applyWrites] at this ⊢; exact this⟩
    delegates := hr.delegates
    arrays := hr.arrays
    iterators := hr.iterators
    comparers := hr.comparers
    news := fun n o hn => by
      obtain ⟨O, hO, ho⟩ := hr.news n o hn
      refine ⟨O, hO, ?_⟩
      have hst := h2 o (List.mem_of_getElem? hn)
      cases o with
      | inst c fields =>
        obtain ⟨values, rfl, hv⟩ := ho
        refine ⟨values, rfl, fun f fd hf hj => ?_⟩
        rw [hv f fd hf hj]
        cases ha : assoc fields f with
        | none => simp only [Option.getD_none, den_szero]
        | some u =>
          rw [ha, Option.getD_some] at hj
          simp only [SObj.steady, List.all_eq_true, Bool.or_eq_true] at hst
          exact (sval_steady ((hst _ (assoc_mem ha)).resolve_left (by simp [hj])) i junk 0).1.symm
      | delegate t m | comparer t m => simp only [SObj.Rep] at ho ⊢; rw [ho, (sval_steady hst i junk 0).1]
      | items elem vs =>
        simp only [SObj.Rep] at ho ⊢; rw [ho]
        simp only [SObj.steady, List.all_eq_true] at hst
        exact congrArg _ (List.map_congr_left fun v hv => (sval_steady (hst v hv) i junk 0).1.symm)
      | growing => cases hst
      | gathered l elem s gives size =>
        simp only [SObj.steady, Bool.and_eq_true] at hst
        simp only [SObj.Rep] at ho ⊢; rw [ho, gathered_at hst.1]
    statics := fun t => by
      rw [hr.statics t]
      cases ha : assoc w.statics t with
      | none => rfl
      | some u => exact (sval_steady (h3 _ (assoc_mem ha)) i junk 0).1.symm
    newsOk := fun o ho => by
      have hst := h2 o ho
      have hok := hr.newsOk o ho
      cases o with
      | inst c fields =>
        simp only [SObj.steady, List.all_eq_true, Bool.or_eq_true] at hst
        intro e he
        rcases hst e he with hj | hst
        · have := hok e he
          cases hv : e.2 <;> rw [hv] at hj <;> first | trivial | cases hj
        · exact (sval_steady hst i junk _).2 (hok e he)
      | delegate t m | comparer t m =>
        refine ⟨(sval_steady hst i junk _).2 hok.1, fun l hl => ?_⟩
        subst hl; rw [loc_fixed E i junk hst]; exact hok.2 l rfl
      | items elem vs =>
        simp only [SObj.steady, List.all_eq_true] at hst
        exact ⟨hok.1, fun v hv => (sval_steady (hst v hv) i junk _).2 (hok.2 v hv)⟩
      | growing => trivial
      | gathered l elem s gives size =>
        simp only [SObj.steady, Bool.and_eq_true] at hst
        obtain ⟨h1, h2, h3, h4, h5, h7, h8⟩ := hok
        have hl := loc_fixed E i junk hst.1
        have ht := (term_fixed E i junk size hst.2).1
        refine ⟨by rw [ht, gathered_at hst.1]; exact h1, by rw [ht]; exact h2, h3, h4, h5, h7, ?_⟩
        rw [hl]; exact h8
    writesOk := by simp only [h1]; intro e he; cases he
    staticsOk := fun e he => (sval_steady (h3 e he) i junk _).2 (hr.staticsOk e he)
    path := fun e he => by
      obtain ⟨he, hf⟩ := List.mem_filter.mp he
      exact (hr.path e he).trans (term_fixed E i junk e.1 hf).2.symm
    rule := hr.rule
    texts := hr.texts }

/-! ## A later heap without changes -/

/-- The value names nothing, or an object from before the call. -/
def Env.Known (E : Env) (v : Value) : Prop := ∀ a, v = .ref (some a) → a < E.world.heap.length

theorem known_of_kind {k : Kind} {v : Value} (h : HasKind E.image E.world.heap k v) (hk : k ≠ .other) : E.Known v := by
  intro a ha; subst ha
  cases k with
  | bool => rcases h with h | h <;> cases h
  | int32 | int64 => obtain ⟨b, h⟩ := h; cases h
  | num t => obtain ⟨b, h, _⟩ := h; cases h
  | ref c => obtain ⟨r, h, hr⟩ := h; cases h; obtain ⟨o, ho, _⟩ := hr a rfl; exact (List.getElem?_eq_some_iff.mp ho).1
  | items l e => obtain ⟨r, h, hr⟩ := h; cases h; obtain ⟨o, ho⟩ := hr a rfl; exact (List.getElem?_eq_some_iff.mp ho).1
  | other => exact (hk rfl).elim
  | single | double | big | dec | builder => obtain ⟨b, h⟩ := h; cases h

section
variable (hE : E.world.Ok E.image) {w : SWorld} {W : World} (hr : Rep E w W) (hw : w.writes = [])

include hr hw in
theorem load_later {a : Nat} (ha : a < E.world.heap.length) (f : Nat) : E.image.load W.heap a f = E.image.load E.world.heap a f := by
  have hget : E.world.heap[a]? = some E.world.heap[a] := List.getElem?_eq_getElem ha
  generalize E.world.heap[a] = o at hget
  unfold Image.load
  cases o with
  | inst exact types values =>
    obtain ⟨values', h1, h2⟩ := hr.old a _ _ _ hget
    have := h2 f; rw [hw] at this; simp only [applyWrites] at this
    simp only [h1, hget]
    cases E.image.field f with
    | none => rfl
    | some fd => simp only [this]
  | delegate t m => rw [hr.delegates a t m hget, hget]
  | items l k vs => rw [hr.arrays a l k vs hget, hget]
  | reverseIterator xs => rw [hr.iterators a xs hget, hget]
  | comparer t m => rw [hr.comparers a t m hget, hget]

include hE in
theorem load_known {a f : Nat} {v : Value} (hf : (E.image.field f).all (·.kind != .other) = true)
    (h : E.image.load E.world.heap a f = some v) : E.Known v := by
  unfold Image.load at h
  split at h
  · rename_i fd _ types fields h1 h2
    split at h
    · cases h
      obtain ⟨hm, ht⟩ := field_mem h1
      have := hE.fields a _ _ _ h2 fd hm
      rw [ht] at this
      rw [h1] at hf
      exact known_of_kind this (by simpa using hf)
    · cases h
  · cases h

include hr hw in
theorem step_later {a : Nat} (ha : a < E.world.heap.length) (f : Nat) : E.image.step W.heap a f = E.image.step E.world.heap a f := by
  have hget : E.world.heap[a]? = some E.world.heap[a] := List.getElem?_eq_getElem ha
  have hload := load_later hr hw ha f
  generalize E.world.heap[a] = o at hget
  unfold Image.step
  rw [hload]
  cases o with
  | inst exact types values =>
    obtain ⟨values', h1, _⟩ := hr.old a _ _ _ hget
    simp only [h1, hget]
  | delegate t m => rw [hr.delegates a t m hget, hget]
  | items l k vs => rw [hr.arrays a l k vs hget, hget]
  | reverseIterator xs => rw [hr.iterators a xs hget, hget]
  | comparer t m => rw [hr.comparers a t m hget, hget]

include hE in
/-- A step that is no entry leads to a number or to what a field holds. -/
theorem step_known {a f : Nat} {v : Value} (hf : ((entryOf f).isNone && (E.image.field f).all (·.kind != .other)) = true)
    (h : E.image.step E.world.heap a f = some v) : E.Known v := by
  simp only [Bool.and_eq_true, Option.isNone_iff_eq_none] at hf
  unfold Image.step at h
  split at h
  · split at h
    · cases h; intro a ha; cases ha
    · rw [hf.1] at h; cases h
  · exact load_known hE hf.2 h

include hE hr hw in
theorem deref_later : ∀ (fs : List Nat) {v : Value}, E.Known v → (fs.all fun f => (entryOf f).isNone && (E.image.field f).all (·.kind != .other)) = true →
    deref E.image W.heap v fs = deref E.image E.world.heap v fs
  | [], _, _, _ => by simp [deref]
  | f :: fs, v, hv, hp => by
    simp only [List.all_cons, Bool.and_eq_true] at hp
    unfold deref
    split
    · rfl
    · rename_i a f' fs' e; cases e
      rw [step_later hr hw (hv a rfl)]
      cases hl : E.image.step E.world.heap a f with
      | none => rfl
      | some u => exact deref_later fs (step_known hE (by simpa using hp.1) hl) hp.2
    · rfl

/-- Whether two entries of the start are the same. -/
def Env.entries (E : Env) (it : Items) (x y : Value) : Bool := it.entries E.image ⟨E.args, E.world.heap, E.world.heap, E.result, E.world.texts⟩ x y

theorem args_get {i : Image} {heap : List Obj} {ks : List Kind} {vs : List Value} (h : ArgsOk i heap ks vs) {n : Nat} {v : Value} (hv : vs[n]? = some v) :
    ∃ k, ks[n]? = some k ∧ HasKind i heap k v := by
  induction h generalizing n with
  | nil => simp at hv
  | cons hk _ ih => cases n with
    | zero => simp at hv; subst hv; exact ⟨_, rfl, hk⟩
    | succ n => simpa using ih (by simpa using hv)

theorem plain_mem {it : Items} {i : Image} {params : List Kind} (hp : it.plain i params = true) {o : Observation} (ho : o ∈ it.observe) :
    o.plain i = true ∧ ∀ r ∈ o.roots, ∀ n, r = .arg (n + 2) → params[n]?.all (· != .other) = true := by
  have := List.all_eq_true.mp hp o ho
  simp only [Bool.and_eq_true, List.all_eq_true] at this
  exact ⟨this.1, fun r hr n e => by subst e; exact this.2 _ hr⟩

theorem late_mem {it : Items} (h : it.late = false) {o : Observation} (ho : o ∈ it.observe) : Root.result ∉ o.roots := by
  intro hr
  have : it.late = true := List.any_eq_true.mpr ⟨o, ho, by simpa using hr⟩
  rw [h] at this; cases this

/-- What the entries are compared by reads the same places for two calls that agree where it looks. -/
theorem entries_congr {it : Items} {i : Image} {v v' : View} {x y : Value} (hp : ∀ o ∈ it.observe, o.plain i = true)
    (h : ∀ o ∈ it.observe, ∀ q : Place, q.plain i = true → q.root ∈ o.roots → q.at i { v with args := x :: y :: v.args } = q.at i { v' with args := x :: y :: v'.args }) :
    it.entries i v x y = it.entries i v' x y := by
  have hmap : it.observe.map (·.read i { v with args := x :: y :: v.args }) = it.observe.map (·.read i { v' with args := x :: y :: v'.args }) := by
    apply List.map_congr_left
    intro o ho
    have hq := h o ho
    have hp := hp o ho
    cases o with
    | value q ty => simp only [Observation.read, hq q hp (by simp [Observation.roots])]
    | isNull q => simp only [Observation.read, hq q hp (by simp [Observation.roots])]
    | same q r =>
      simp only [Observation.plain, Bool.and_eq_true] at hp
      simp only [Observation.read, hq q hp.1 (by simp [Observation.roots]), hq r hp.2 (by simp [Observation.roots])]
    | joined t length => simp [Observation.plain] at hp
    | asked q key ty => simp [Observation.plain] at hp
    | entry => simp [Observation.plain] at hp
  simp only [Items.entries, hmap]

/-- A condition about nothing but the entries does not see the call. -/
theorem entries_own {it : Items} (ho : it.own = true) {i : Image} {heap : List Obj} (hp : ∀ o ∈ it.observe, o.plain i = true) {texts : Texts} (args args' : List Value)
    (r r' : Option Value) (x y : Value) : it.entries i ⟨args, heap, heap, r, texts⟩ x y = it.entries i ⟨args', heap, heap, r', texts⟩ x y := by
  refine entries_congr hp fun o hm q _ hr => ?_
  have := List.all_eq_true.mp (List.all_eq_true.mp ho o hm) _ hr
  unfold Place.at
  cases hq : q.root with
  | result => rw [hq] at this; cases this
  | arg n => rcases n with _ | _ | n
             · rfl
             · rfl
             · rw [hq] at this; simp at this; omega

include hE hr hw in
theorem entries_later (hA : ArgsOk E.image E.world.heap E.params E.args) {it : Items} (hp : it.plain E.image E.params = true) {x y : Value} (hx : E.Known x) (hy : E.Known y)
    {r : Option Value} (hl : it.late = true → r = E.result) : it.entries E.image ⟨E.args, E.world.heap, W.heap, r, E.world.texts⟩ x y = E.entries it x y := by
  refine entries_congr (fun o ho => (plain_mem hp ho).1) fun o ho q hq hroot => ?_
  simp only [Place.plain, Bool.and_eq_true] at hq
  unfold Place.at
  cases hqr : q.root with
  | result =>
    have hlate : it.late = true := List.any_eq_true.mpr ⟨o, ho, by rw [hqr] at hroot; simpa using hroot⟩
    have hnil : q.fields = [] := by have := hq.1; rw [hqr] at this; simpa using this
    simp only [hl hlate, hnil]
    cases E.result <;> simp [deref]
  | arg n =>
    simp only
    split
    · rename_i start hs
      have hk : E.Known start := by
        rcases n with _ | _ | n
        · simp at hs; subst hs; exact hx
        · simp at hs; subst hs; exact hy
        · obtain ⟨k, hk, hv⟩ := args_get hA (n := n) (by simpa using hs)
          have := (plain_mem hp ho).2 _ hroot n hqr
          rw [hk] at this
          exact known_of_kind hv (by simpa using this)
      cases q.old with
      | true => rfl
      | false => simp only [Bool.false_eq_true, ite_false]; exact deref_later hE hr hw q.fields hk hq.2
    · rfl
end

/-! ## The start -/

section
variable {E : Env}

theorem start_sound (hA : ArgsOk E.image E.world.heap E.params E.args) {vs : List SVal} {known : Term}
    (h : start E.params 0 = some (vs, known)) :
    E.prop known ∧ vs.map (SVal.den E) = E.args ∧ ∀ n, AllOk E n vs := by
  have main : ∀ (ks : List Kind) (as : List Value) (n : Nat) (vs : List SVal) (known : Term),
      ArgsOk E.image E.world.heap ks as → (∀ i, ks[i]? = E.params[n + i]?) → (∀ i, as[i]? = E.args[n + i]?) →
      start ks n = some (vs, known) → E.prop known ∧ vs.map (SVal.den E) = as ∧ ∀ m, AllOk E m vs := by
    intro ks as n vs known hA
    induction hA generalizing n vs known with
    | nil => intro _ _ h; cases h; exact ⟨by simp [Env.prop], rfl, fun _ => by intro v hv; cases hv⟩
    | @cons k v ks as hk _ ih =>
      intro hp ha h
      simp only [start] at h
      split at h
      · cases h
      rename_i vs' known' hrest
      obtain ⟨h1, h2, h3⟩ := ih (n + 1) vs' known' (fun i => by have := hp (i + 1); simpa [Nat.add_assoc, Nat.add_comm 1] using this)
        (fun i => by have := ha (i + 1); simpa [Nat.add_assoc, Nat.add_comm 1] using this) hrest
      have hv : E.args[n]? = some v := by have := ha 0; simpa using this.symm
      have hkind : E.params[n]? = some k := by have := hp 0; simpa using this.symm
      have hint : E.int (.arg n) = v.int := by simp [Env.int, hv]
      split at h <;> cases h
      · have hr : E.int (.arg n) = 0 ∨ E.int (.arg n) = 1 := by
          rw [hint]; rcases hk with rfl | rfl <;> simp [Value.int]
        have e0 : E.int (.lit 0) = 0 := by simp [Env.int]
        have e1 : E.int (.lit 1) = 1 := by simp [Env.int]
        refine ⟨by rw [prop_mkAnd]; exact ⟨by simp only [Env.prop, e0, e1]; omega, h1⟩, ?_, fun m => AllOk.cons ?_ (h3 m)⟩
        · simp only [List.map_cons, h2, List.cons.injEq, and_true]
          simp only [SVal.den, Env.int, Env.prop, hv]
          rcases hk with rfl | rfl <;> simp [Value.int]
        · simp only [SVal.Ok, Env.int]; split <;> simp [In32]
      · obtain ⟨b, rfl⟩ := hk
        have hr : In32 (E.int (.arg n)) := by rw [hint]; exact in32_toInt b
        exact ⟨by rw [prop_mkAnd, prop_fits32]; exact ⟨hr, h1⟩, by simp only [List.map_cons, h2, den_i32 hint],
          fun m => AllOk.cons hr (h3 m)⟩
      · obtain ⟨b, rfl⟩ := hk
        have hr : In64 (E.int (.arg n)) := by rw [hint]; exact in64_toInt b
        exact ⟨by rw [prop_mkAnd, prop_fits64]; exact ⟨hr, h1⟩, by simp only [List.map_cons, h2, den_i64 hint],
          fun m => AllOk.cons hr (h3 m)⟩
      · obtain ⟨b, rfl, hw, hlo, hhi⟩ := hk
        rename_i t
        have hr : E.int (.arg n) = signed b := by rw [hint]; cases b <;> rfl
        refine ⟨by rw [prop_mkAnd, prop_between, hr]; exact ⟨⟨hlo, hhi⟩, h1⟩, ?_⟩
        cases b with
        | i32 b =>
          have hw : t.wide = false := hw.symm
          simp only [hw, Bool.false_eq_true, ite_false]
          exact ⟨by simp only [List.map_cons, h2, den_i32 hr], fun m => AllOk.cons (by simp only [SVal.Ok, hr]; exact in32_toInt b) (h3 m)⟩
        | i64 b =>
          have hw : t.wide = true := hw.symm
          simp only [hw, ite_true]
          exact ⟨by simp only [List.map_cons, h2, den_i64 hr], fun m => AllOk.cons (by simp only [SVal.Ok, hr]; exact in64_toInt b) (h3 m)⟩
      · obtain ⟨r, rfl, href⟩ := hk
        have hl : E.loc (.arg n) = r := by simp [Env.loc, hv, Value.address]
        refine ⟨?_, by simp only [List.map_cons, h2, SVal.den, hl], fun m => AllOk.cons ?_ (h3 m)⟩
        · rw [prop_mkAnd]; refine ⟨?_, h1⟩
          simp only [Env.prop, Env.int, hl]; cases r <;> simp [number] <;> omega
        · simp only [SVal.Ok, Env.Knows, locClass, hkind, hl]
          exact ⟨href, by intro b k h; simp only [locItems, hkind] at h; cases h⟩
      · obtain ⟨r, rfl, harr⟩ := hk
        have hl : E.loc (.arg n) = r := by simp [Env.loc, hv, Value.address]
        refine ⟨?_, by simp only [List.map_cons, h2, SVal.den, hl], fun m => AllOk.cons ?_ (h3 m)⟩
        · rw [prop_mkAnd]; refine ⟨?_, h1⟩
          simp only [Env.prop, Env.int, hl]; cases r <;> simp [number] <;> omega
        · simp only [SVal.Ok, Env.Knows, locClass, hkind, hl]
          refine ⟨fun a ha => ?_, ?_⟩
          · obtain ⟨items, hi⟩ := harr a ha; exact ⟨_, hi, trivial⟩
          · intro b k h; simp only [locItems, hkind, Option.some.injEq, Prod.mk.injEq] at h; obtain ⟨rfl, rfl⟩ := h; exact harr
      · obtain ⟨b, rfl⟩ := hk
        exact ⟨h1, by simp only [List.map_cons, h2, SVal.den, hint, Value.int], fun m => AllOk.cons trivial (h3 m)⟩
      · obtain ⟨b, rfl⟩ := hk
        exact ⟨h1, by simp only [List.map_cons, h2, SVal.den, hint, Value.int], fun m => AllOk.cons trivial (h3 m)⟩
  exact main _ _ 0 vs known hA (by simp) (by simp) h
end

/-! ## The comparison -/

theorem pure_world {w : SWorld} {W : World} (hr : Rep E w W) (h : w.pure = true) : W = E.world := by
  simp only [SWorld.pure, Bool.and_eq_true, List.isEmpty_iff] at h
  obtain ⟨⟨h1, h2⟩, h3⟩ := h
  have hs : W.statics = E.world.statics := by funext t; rw [hr.statics t, h3]; rfl
  have hh : W.heap = E.world.heap := by
    apply List.ext_getElem?
    intro a
    cases ha : E.world.heap[a]? with
    | none =>
      have := hr.size; rw [h1] at this
      have := List.getElem?_eq_none_iff.mp ha
      exact List.getElem?_eq_none_iff.mpr (by simp at *; omega)
    | some o => cases o with
      | inst exact types values =>
        obtain ⟨values', h4, h5⟩ := hr.old a _ _ _ ha
        rw [h4]; congr 2; funext f; rw [h5 f, h2]; rfl
      | delegate t m => exact hr.delegates a t m ha
      | items b k vs => exact hr.arrays a b k vs ha
      | reverseIterator xs => exact hr.iterators a xs ha
      | comparer t m => exact hr.comparers a t m ha
  have ht := hr.texts
  cases W; cases hw : E.world; simp_all

/-- What has to hold of the two entries at one position. -/
def Env.matched (E : Env) (it : Items) (xs ys : List Value) (x y : Value) : Bool :=
  if it.anyOrder then xs.countP (E.entries it · x) == ys.countP (E.entries it · x) else E.entries it x y

/-- What the comparison yields on the start. -/
def Env.compares (E : Env) (it : Items) (a b : Nat) : Bool :=
  match E.loc (.arg a), E.loc (.arg b) with
  | none, none => true
  | some _, some _ => (E.items (E.loc (.arg a))).length == (E.items (E.loc (.arg b))).length &&
      ((E.items (E.loc (.arg a))).zip (E.items (E.loc (.arg b)))).all fun e =>
        E.matched it (E.items (E.loc (.arg a))) (E.items (E.loc (.arg b))) e.1 e.2
  | _, _ => false

/-- The method counts: for a list and a value it returns how many entries are the same as the value, and changes nothing. -/
def Counts (p : Program) (W : World) (equal : Value → Value → Bool) (t : Nat) : Prop :=
  ∀ m b k kx, p.image.method t = some m → m.params = [.items b k, kx] → ∀ r ys x, W.heap[r]? = some (.items b k ys) →
    HasKind p.image W.heap kx x → ∃ f n, enter p t [.ref (some r), x] = some f ∧
      run p n f W = .returned (some (.num (.i32 (.ofNat 32 (ys.countP (equal · x)))))) W

/-- What a run may use about the comparisons it decides. -/
def Env.RuleOk (E : Env) (p : Program) : Prop :=
  ∀ r, E.rule = some r → ArgsOk E.image E.world.heap E.params E.args ∧
    (∀ (n : Nat) (q : Pair), r.pairs[n]? = some q → E.same n = E.compares q.items q.left q.right ∧ E.Knows (.arg q.left) ∧ E.Knows (.arg q.right)) ∧
    (∀ q, r.counted = some q → E.equal = E.entries q.items ∧ ∀ t ∈ r.counters, Counts p E.world E.equal t) ∧
    ∀ (n : Nat) (s : Scan), r.scans[n]? = some s → s.simple = true → s.of.fixed = true → E.Scanned n s

theorem Env.RuleOk.at {p : Program} (h : E.RuleOk p) (i : Nat) (junk : Nat → Value) : (E.at i junk).RuleOk p := fun r hr =>
  have ⟨h1, h2, h3, h4⟩ := h r hr
  ⟨h1, h2, h3, fun n s hs hp hf => scanned_at (h4 n s hs hp hf) hf i junk⟩

section
variable {p : Program} (hi : p.image = E.image) (hE : E.world.Ok E.image)

include hi hE in
theorem sameVC_sound {args : List SVal} {res : Option SVal} {it : Items} {x y : SVal} {w : SWorld} {W : World} {k : Term → SWorld → VC} (hr : Rep E w W)
    (hok : AllOk E w.news.length (x :: y :: args)) (hres : OptOk E w.news.length res) (h : (sameVC E.params p args res it x y w k).holds E) :
    ∃ t w', w.Same w' ∧ Rep E w' W ∧ (k t w').holds E ∧
      (E.prop t ↔ it.entries E.image ⟨args.map (SVal.den E), E.world.heap, W.heap, res.map (SVal.den E), E.world.texts⟩ (x.den E) (y.den E) = true) := by
  unfold sameVC at h
  obtain ⟨env, w', h1, h2, h, henv⟩ := observeAll_sound hi hE hr hok hres h
  split at h
  case h_2 => exact h.elim
  rename_i d v htr
  refine ⟨_, w', h1, h2, h, ?_⟩
  have hm := translate_sound (r := none) henv (by intro ty t h; cases h) it.same htr
  simp only [Items.entries]
  simp only [viewOf, List.map_cons] at hm
  rw [prop_mkAnd]
  by_cases hd : E.prop d
  · obtain ⟨z, hz, q, rfl, hq⟩ := hm.1 hd
    rw [hz]; simp [hd, hq]
  · obtain ⟨e, he⟩ := hm.2 hd
    rw [he]; simp [hd]

include hi hE in
theorem entriesVC_sound {args : List SVal} {res : Option SVal} (hargs : ∀ n, AllOk E n args) {it : Items} {la lb : Loc} {w : SWorld} {W : World} {k : SVal → SVal → Term → SWorld → VC} {q : Option Nat} (hr : Rep E w W)
    (hres : OptOk E w.news.length res) (hka : E.Knows la) (hkb : E.Knows lb)
    (ha : E.spot q < (E.items (E.loc la)).length) (hb : E.spot q < (E.items (E.loc lb)).length)
    (h : (entriesVC E.params p args res it la lb w k q).holds E) :
    ∃ x y t w', (E.items (E.loc la))[E.spot q]? = some (x.den E) ∧ (E.items (E.loc lb))[E.spot q]? = some (y.den E) ∧
      (∀ n, x.Ok E n) ∧ (∀ n, y.Ok E n) ∧
      (E.prop t ↔ it.entries E.image ⟨args.map (SVal.den E), E.world.heap, W.heap, res.map (SVal.den E), E.world.texts⟩ (x.den E) (y.den E) = true) ∧
      w.Same w' ∧ Rep E w' W ∧ (k x y t w').holds E := by
  unfold entriesVC at h
  rw [hi] at h
  split at h
  case h_2 => exact h.elim
  rename_i ba ka bb kb hla hlb
  split at h
  case h_2 => exact h.elim
  rename_i x hx y hy hvx hvy
  obtain ⟨ra, hra⟩ : ∃ r, E.loc la = some r := by
    cases hq : E.loc la with
    | none => rw [hq] at ha; simp [Env.items] at ha
    | some r => exact ⟨r, rfl⟩
  obtain ⟨rb, hrb⟩ : ∃ r, E.loc lb = some r := by
    cases hq : E.loc lb with
    | none => rw [hq] at hb; simp [Env.items] at hb
    | some r => exact ⟨r, rfl⟩
  obtain ⟨xs, hxs⟩ := hka.2 ba ka hla ra hra
  obtain ⟨ys, hys⟩ := hkb.2 bb kb hlb rb hrb
  rw [items_eq hra hxs] at ha; rw [items_eq hrb hys] at hb
  obtain ⟨gx, okx, knx⟩ := itemValue_sound hE hra hla hxs ha hvx
  obtain ⟨gy, oky, kny⟩ := itemValue_sound hE hrb hlb hys hb hvy
  obtain ⟨t, w', h1, h2, h3, h4⟩ := sameVC_sound hi hE hr (AllOk.cons (okx _) (AllOk.cons (oky _) (hargs _))) hres (h knx kny)
  exact ⟨x, y, t, w', by rw [items_eq hra hxs]; exact gx, by rw [items_eq hrb hys]; exact gy, okx, oky, h4, h1, h2, h3⟩

/-- The entries of an array or a list from before the call fit its type. -/
theorem entry_known (hE : E.world.Ok E.image) {l : Loc} (hk : E.Knows l) {b : Bool} {k : Kind} (hl : locItems E.image E.params l = some (b, k))
    (hko : k ≠ .other) {x : Value} (hx : x ∈ E.items (E.loc l)) : E.Known x := by
  cases hq : E.loc l with
  | none => rw [hq] at hx; simp [Env.items] at hx
  | some r =>
    obtain ⟨xs, hxs⟩ := hk.2 b k hl r hq
    rw [items_eq hq hxs] at hx
    exact known_of_kind ((hE.arrays r b k xs hxs).2 x hx) hko
end

end Selvage.Program
