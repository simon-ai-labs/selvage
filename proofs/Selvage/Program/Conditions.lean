import Selvage.Program.Correct

/-!
# Soundness: from the conditions to the obligation (ADR-05)

`obligation` is the theorem every generated proof about a program uses. Proven, not trusted.
-/

namespace Selvage.Program
open Selvage

variable {E : Env}

/-! ## Expressions -/

def ValRep (E : Env) : Ty → Term → Val → Prop
  | .bool, t, v => ∃ b, v = .bool b ∧ (b = true ↔ E.prop t)
  | .int32, t, v => ∃ b, v = .int32 b ∧ E.int t = b.toInt
  | .int64, t, v => ∃ b, v = .int64 b ∧ E.int t = b.toInt
  | .uint32, t, v => ∃ b, v = .uint32 b ∧ E.int t = b.toNat
  | .uint64, t, v => ∃ b, v = .uint64 b ∧ E.int t = b.toNat

def ObsRep (E : Env) : Ty × Option Term → Val → Prop
  | (ty, none), v => v.ty ≠ ty
  | (ty, some t), v => ValRep E ty t v

inductive EnvRep (E : Env) : List (Ty × Option Term) → List Val → Prop where
  | nil : EnvRep E [] []
  | cons {o v os vs} : ObsRep E o v → EnvRep E os vs → EnvRep E (o :: os) (v :: vs)

theorem ValRep.ty {ty : Ty} {t : Term} {v : Val} (h : ValRep E ty t v) : v.ty = ty := by
  cases ty <;> obtain ⟨b, rfl, _⟩ := h <;> rfl

theorem EnvRep.get {env : List (Ty × Option Term)} {vs : List Val} (h : EnvRep E env vs) {n : Nat} {o : Ty × Option Term}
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
  | _, _ => none

def fitTo : Ty → Bool → Int → Except Err Val
  | .bool, _, _ => .error .illTyped
  | .int32, c, n => fit32 c n
  | .int64, c, n => fit64 c n
  | .uint32, c, n => fitU32 c n
  | .uint64, c, n => fitU64 c n

theorem toNat_ofInt_u32 {n : Int} (h : InU32 n) : ((BitVec.ofInt 32 n).toNat : Int) = n := by
  unfold InU32 at h; rw [toNat_ofInt32]; omega
theorem toNat_ofInt_u64 {n : Int} (h : InU64 n) : ((BitVec.ofInt 64 n).toNat : Int) = n := by
  unfold InU64 at h; rw [toNat_ofInt64]; omega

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
  cases ty <;> simp only [translate.arith, Option.some.injEq, reduceCtorEq] at h <;> split at h <;> cases h <;>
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

/-- A value that is not a truth value is a number, and it stays within 65 bits. -/
theorem ValRep.number {ty : Ty} {t : Term} {v : Val} (h : ValRep E ty t v) (hb : ty ≠ .bool) : numberOf ty v = some (E.int t) ∧ In65 (E.int t) := by
  cases ty <;> obtain ⟨b, rfl, hv⟩ := h
  · exact (hb rfl).elim
  · exact ⟨by simp [numberOf, hv], by rw [hv]; exact in65_of32 (in32_toInt b)⟩
  · exact ⟨by simp [numberOf, hv], by rw [hv]; exact in65_of64 (in64_toInt b)⟩
  · have := b.isLt; exact ⟨by simp [numberOf, hv], by rw [hv]; unfold In65; omega⟩
  · have := b.isLt; exact ⟨by simp [numberOf, hv], by rw [hv]; unfold In65; omega⟩

theorem binop_numbers {ty : Ty} {op : Op2} {c : Bool} {x y : Val} {m n : Int} (hx : numberOf ty x = some m) (hy : numberOf ty y = some n) :
    Selvage.binop op c x y = numeric op c (fitTo ty) m n := by
  cases ty <;> cases x <;> simp only [numberOf, Option.some.injEq, reduceCtorEq] at hx <;>
    cases y <;> simp only [numberOf, Option.some.injEq, reduceCtorEq] at hy <;> subst hx <;> subst hy <;> rfl

theorem Means.err {r : Except Err Val} {ty : Ty} {d v : Term} {e : Err} (h : Means E r ty d v) (hr : r = .error e) : ¬ E.prop d := by
  intro hd; obtain ⟨x, hx, _⟩ := h.1 hd; rw [hr] at hx; cases hx

theorem translate_sound {env : List (Ty × Option Term)} {vs : List Val} {result : Option (Ty × Term)} {r : Option Val}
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
  | param n t =>
    simp only [translate] at h
    split at h
    · rename_i ty' t' hn
      split at h
      · cases h; subst_vars
        obtain ⟨x, hx, hr⟩ := he.get hn
        have hr : ValRep E ty' _ x := hr
        refine ⟨fun _ => ⟨x, by simp only [eval, hx, hr.ty, ite_true], hr⟩, fun h => (h (by simp [Env.prop])).elim⟩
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
  | unary op c a ih =>
    cases op with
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
              (hy : ValRep E ty s y) : ValRep E ty (if ty = .bool then (vc.mkAnd va).mkOr (vc.mkNot.mkAnd vb) else .ite vc va vb) y := by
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
            simp only [Means, eval, hx, prop_mkAnd, prop_mkOr, prop_mkNot, hd, hv, not_false_eq_true, true_and, false_and, false_or]
            refine ⟨fun h => ?_, hb.2⟩
            obtain ⟨y, hy, hr⟩ := hb.1 h
            exact ⟨y, hy, hval vb vb (fun h => (hv h).elim) (fun _ => rfl) y hr⟩
          · have hv : E.prop vc := by simpa using ht
            simp only [Means, eval, hx, prop_mkAnd, prop_mkOr, prop_mkNot, hd, hv, not_true_eq_false, true_and, false_and, or_false]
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
            all_goals
              obtain ⟨hp, hpr⟩ := hxr.number (by simp)
              obtain ⟨hq, hqr⟩ := hyr.number (by simp)
              have hbin := binop_numbers (op := op) (c := c) hp hq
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
          cases tb <;> cases op <;> simp only [Option.some.injEq, Prod.mk.injEq, reduceCtorEq] at h
          all_goals first
            | (split at h
               · rename_i hq1
                 obtain ⟨_, h1, _⟩ := fit_sound (E := E) h
                 obtain ⟨_, h3, _⟩ := fit_sound (E := E) hq1
                 exact strict fun h => ((prop_mkAnd E _ _).mp ((prop_mkAnd E _ _).mp (h3 (h1 h))).1).1
               · cases h)
            | (obtain ⟨_, h1, _⟩ := fit_sound (E := E) h
               exact strict fun h => ((prop_mkAnd E _ _).mp ((prop_mkAnd E _ _).mp (h1 h)).1).1)
            | (obtain ⟨_, h1, _⟩ := fit_sound (E := E) h
               exact strict fun h => ((prop_mkAnd E _ _).mp (h1 h)).1)
            | (obtain ⟨rfl, rfl, rfl⟩ := h
               exact strict fun h => ((prop_mkAnd E _ _).mp h).1)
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
    obtain ⟨r, w1, hs, hr1, h, h3⟩ := loadVC_sound hE hr hv h
    cases r with
    | none => exact ⟨none, w1, hs, hr1, (by intro u hu; cases hu), h, by simp only [h3, deref]; rfl⟩
    | some u =>
      obtain ⟨hu, a, ha, hload⟩ := h3
      obtain ⟨r, w2, hs2, hr2, hok, h, hd⟩ := ih hr1 (by rw [hs.news]; exact hu) h
      exact ⟨r, w2, hs.trans hs2, hr2, by rw [hs.news] at hok; exact hok, h, by simp only [ha, deref, hload]; exact hd⟩

/-- The view that belongs to symbolic arguments, a world and a symbolic result. -/
noncomputable def viewOf (E : Env) (args : List SVal) (W : World) (result : Option SVal) : View :=
  ⟨args.map (SVal.den E), E.world.heap, W.heap, result.map (SVal.den E)⟩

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
  · cases h

theorem missing_ty (ty : Ty) : (missing ty).ty ≠ ty := by cases ty <;> simp [missing]

include hi hE in
theorem observe_sound {o : Observation} {w : SWorld} {W : World} {k : Ty × Option Term → SWorld → VC} (hr : Rep E w W)
    (ha : AllOk E w.news.length args) (hres : OptOk E w.news.length result)
    (h : (observeVC E.params p args result w k o).holds E) :
    ∃ t w', w.Same w' ∧ Rep E w' W ∧ (k t w').holds E ∧ ObsRep E t (o.read E.image (viewOf E args W result)) := by
  cases o with
  | value q ty =>
    simp only [observeVC] at h
    obtain ⟨r, w', h1, h2, h3, h, h5⟩ := place_sound hi hE hr ha hres h
    simp only [Observation.read, h5]
    cases r with
    | none => exact ⟨_, w', h1, h2, h, missing_ty ty⟩
    | some v =>
      simp only at h
      split at h
      · rename_i t ht
        obtain ⟨x, hx, hxr⟩ := valueTerm_sound (h3 v rfl) ht
        exact ⟨_, w', h1, h2, h, by simpa [hx, ObsRep] using hxr⟩
      · exact h.elim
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
        exact ⟨_, w', h1, h2, h, by simp only [Option.map_some, hv]; exact ⟨_, rfl, by rw [← hab]; cases a <;> simp⟩⟩
      · exact h.elim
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
        exact ⟨_, w2, h1.trans h1', h2', h, by simp only [Option.map_some, hv, hb]; exact ⟨_, rfl, by simp [hab]⟩⟩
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
theorem observeAll_sound {os : List Observation} {w : SWorld} {W : World} {k : List (Ty × Option Term) → SWorld → VC}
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

theorem scalar_sound {n : Nat} {k : Option Kind} {r : Option SVal} {t : Option (Ty × Term)} (hr : OptOk E n r)
    (h : scalarResult k r = some t) (ty : Ty) (u : Term) (ht : t = some (ty, u)) :
    ∃ v, resultVal k (r.map (SVal.den E)) = some v ∧ ValRep E ty u v := by
  unfold scalarResult at h
  split at h
  case h_5 => cases h; cases ht
  all_goals
    rename_i v
    subst ht
    simp only [Option.map_eq_some_iff, Option.some.injEq, Prod.mk.injEq] at h
    obtain ⟨a, ha, rfl, rfl⟩ := h
    exact valueTerm_sound (hr v rfl) ha
end

/-! ## The start -/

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
          exact ⟨href, by intro k h; simp only [locElem, hkind] at h; cases h⟩
      · obtain ⟨r, rfl, harr⟩ := hk
        have hl : E.loc (.arg n) = r := by simp [Env.loc, hv, Value.address]
        refine ⟨?_, by simp only [List.map_cons, h2, SVal.den, hl], fun m => AllOk.cons ?_ (h3 m)⟩
        · rw [prop_mkAnd]; refine ⟨?_, h1⟩
          simp only [Env.prop, Env.int, hl]; cases r <;> simp [number] <;> omega
        · simp only [SVal.Ok, Env.Knows, locClass, hkind, hl]
          refine ⟨fun a ha => ?_, ?_⟩
          · obtain ⟨items, hi⟩ := harr a ha; exact ⟨_, hi, trivial⟩
          · intro k h; simp only [locElem, hkind, Option.some.injEq] at h; subst h; exact harr
  exact main _ _ 0 vs known hA (by simp) (by simp) h

theorem initial_rep {path : List (Term × Bool)} (hp : PathOk E path) : Rep E ⟨[], [], [], path, []⟩ E.world where
  size := rfl
  old := fun a exact types values h => ⟨values, h, fun _ => rfl⟩
  delegates := fun _ _ _ h => h
  arrays := fun _ _ _ h => h
  news := fun n o h => by simp at h
  statics := fun _ => rfl
  newsOk := fun o h => by cases h
  writesOk := fun e h => by cases h
  staticsOk := fun e h => by cases h
  path := hp

/-- The conditions of a rule give the rule. -/
theorem conditions_sound {c : Contract} {p : Program} (fuel : Nat)
    (h : ∀ args w, w.Ok p.image → (conditions c p fuel).holds { image := p.image, params := c.params, args := args, world := w }) : Holds c p := by
  intro args W hW hA hthis hreq
  have h := h args W hW
  generalize hEdef : ({ image := p.image, params := c.params, args := args, world := W } : Env) = E at h
  have hi : p.image = E.image := by rw [← hEdef]
  have hparams : c.params = E.params := by rw [← hEdef]
  have hargs : args = E.args := by rw [← hEdef]
  have hworld : W = E.world := by rw [← hEdef]
  unfold conditions at h
  split at h
  case h_2 => exact h.elim
  rename_i vs known m hstart hm
  split at h
  · exact h.elim
  rename_i hitems
  have hread (v : View) : c.read p.image v = c.observe.map (·.read p.image v) := by
    simp only [Contract.read]; cases hc : c.items <;> simp_all
  rw [hread] at hreq
  rw [hparams] at hstart
  obtain ⟨hknown, hden, hok⟩ := start_sound (by rw [← hEdef]; exact hA) hstart
  replace h := h hknown
  have htrue : E.prop (thisTerm m.isStatic vs) := by
    unfold thisTerm
    split
    · split
      · simp [Env.prop]
      · rename_i l rest hs
        simp only [Env.prop, isNull_iff]
        intro hl
        have := hthis (by simp [hm, hs])
        rw [hargs, ← hden] at this
        simp [SVal.den, hl] at this
    · simp [Env.prop]
  replace h := h htrue
  have hp0 : PathOk E (learn [] (thisTerm m.isStatic vs) true) :=
    learn_sound (by intro e he; cases he) (by simpa using htrue)
  have hE : E.world.Ok E.image := by rw [← hEdef]; exact hW
  rw [hparams] at h
  obtain ⟨env, w1, hs1, hr1, h, henv⟩ := observeAll_sound hi hE (result := none) (initial_rep hp0) (hok _) (by intro u hu; cases hu) h
  have hview (W' : World) (r : Option SVal) : viewOf E vs W' r = ⟨args, W.heap, W'.heap, r.map (SVal.den E)⟩ := by
    simp only [viewOf, hden, hargs, hworld]
  rw [hview, ← hworld, ← hi] at henv
  split at h
  case h_2 => exact h.elim
  rename_i d v htr
  have hmeans := translate_sound (r := none) henv (by intro ty t h; cases h) c.requires htr
  have hdv : E.prop (d.mkAnd v) := by
    by_cases hd : E.prop d
    · obtain ⟨x, hx, b, rfl, hb⟩ := hmeans.1 hd
      unfold Selvage.Holds at hreq
      simp only [Option.map_none] at hx
      rw [hreq] at hx; cases hx
      simp [hd, ← hb]
    · obtain ⟨e, he⟩ := hmeans.2 hd
      unfold Selvage.Holds at hreq
      simp only [Option.map_none] at he
      rw [hreq] at he; cases he
  replace h := h hdv
  obtain ⟨f, hf, hfok, h⟩ := enterVC_sound (hok w1.news.length) h
  have hs2 : w1.Same { w1 with path := learn w1.path (d.mkAnd v) true } := ⟨rfl, rfl, rfl⟩
  have hr2 := hr1.same hs2 (learn_sound hr1.path (by simpa using hdv))
  obtain ⟨r, w3, W3, hrun, hr3, hrok, _, h⟩ := run_sound hi hE fuel hr2 hfok h
  obtain ⟨env', w4, _, _, h, henv'⟩ := observeAll_sound hi hE hr3 (hok _) hrok h
  rw [hview, ← hi] at henv'
  refine ⟨f.den E, fuel, r.map (SVal.den E), W3, by rw [hargs, ← hden]; exact hf, by rw [hworld]; exact hrun, ?_⟩
  rw [hread]
  split at h
  case h_2 => exact h.elim
  rename_i t ht
  split at h
  case h_2 => exact h.elim
  rename_i d' v' htr'
  have hmeans' := translate_sound henv' (scalar_sound hrok ht) c.ensures htr'
  have hfin := (prop_mkAnd E _ _).mp h
  obtain ⟨x, hx, b, rfl, hb⟩ := hmeans'.1 hfin.1
  unfold Selvage.Holds
  rw [hx, hb.mpr hfin.2]

theorem obligation {c : Contract} {body : Image} (p : Program) (fuel : Nat) (hload : load body = some p)
    (hvalid : p.valid = true)
    (htypes : (body.method body.entry).any (fun m => m.params == c.params && m.returns == c.returns) = true)
    (h : ∀ args w, w.Ok p.image → (conditions c p fuel).holds { image := p.image, params := c.params, args := args, world := w }) : c.Obligation body :=
  ⟨p, hload, hvalid, htypes, conditions_sound fuel h⟩

end Selvage.Program
