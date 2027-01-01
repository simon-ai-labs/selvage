import Selvage.Program.Correct

/-!
# Soundness: from the conditions to the obligation (ADR-05)

`obligation` is the theorem every generated proof about a program uses. Proven, not trusted.
-/

namespace Selvage.Program
open Selvage

variable {E : Env}

theorem scalar_sound {n : Nat} {k : Option Kind} {r : Option SVal} {t : Option (Ty × Term)} (hr : OptOk E n r)
    (h : scalarResult k r = some t) (ty : Ty) (u : Term) (ht : t = some (ty, u)) :
    ∃ v, resultVal k (r.map (SVal.den E)) = some v ∧ ValRep E ty u v := by
  unfold scalarResult at h
  split at h
  case h_7 => cases h; cases ht
  all_goals
    rename_i v
    subst ht
    simp only [Option.map_eq_some_iff, Option.some.injEq, Prod.mk.injEq] at h
    obtain ⟨a, ha, rfl, rfl⟩ := h
    exact valueTerm_sound (hr v rfl) ha

theorem initial_rep {path : List (Term × Bool)} {rule : Option Compared} (hp : PathOk E path) (hu : ∀ r, rule = some r → E.rule = some r) :
    Rep E ⟨[], [], [], path, [], rule⟩ E.world where
  size := rfl
  old := fun a exact types values h => ⟨values, h, fun _ => rfl⟩
  delegates := fun _ _ _ h => h
  arrays := fun _ _ _ _ h => h
  iterators := fun _ _ h => h
  comparers := fun _ _ _ h => h
  rule := hu
  texts := rfl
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
  replace h := prune_sound h hknown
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
  have hp0 : PathOk E (learn (learn [] known true) (thisTerm m.isStatic vs) true) :=
    learn_sound (learn_sound (by intro e he; cases he) (by simpa using hknown)) (by simpa using htrue)
  have hE : E.world.Ok E.image := by rw [← hEdef]; exact hW
  rw [hparams] at h
  obtain ⟨env, w1, hs1, hr1, h, henv⟩ := observeAll_sound hi hE (result := none) (initial_rep hp0 (by intro r h; cases h)) (hok _) (by intro u hu; cases hu) h
  have hview (W' : World) (r : Option SVal) : viewOf E vs W' r = ⟨args, W.heap, W'.heap, r.map (SVal.den E), W.texts⟩ := by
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
  replace h := given_sound hr1.path h hdv
  obtain ⟨f, hf, hfok, h⟩ := enterVC_sound (hok w1.news.length) h
  have hs2 : w1.Same { w1 with path := learn w1.path (d.mkAnd v) true } := ⟨rfl, rfl, rfl, rfl⟩
  have hr2 := hr1.same hs2 (learn_sound hr1.path (by simpa using hdv))
  obtain ⟨n, r, w3, W3, hrun, hr3, hrok, _, h⟩ := run_sound fuel hi hE (by intro r h; rw [← hEdef] at h; cases h) hr2 hfok h
  obtain ⟨env', w4, _, hr4, h, henv'⟩ := observeAll_sound hi hE hr3 (hok _) hrok h
  rw [hview, ← hi] at henv'
  refine ⟨f.den E, n, r.map (SVal.den E), W3, by rw [hargs, ← hden]; exact hf, by rw [hworld]; exact hrun, ?_⟩
  rw [hread]
  split at h
  case h_2 => exact h.elim
  rename_i t ht
  split at h
  case h_2 => exact h.elim
  rename_i d' v' htr'
  have hmeans' := translate_sound henv' (scalar_sound hrok ht) c.ensures htr'
  have hfin := (prop_mkAnd E _ _).mp ((under_sound hr4.path _).mp h)
  obtain ⟨x, hx, b, rfl, hb⟩ := hmeans'.1 hfin.1
  unfold Selvage.Holds
  rw [hx, hb.mpr hfin.2]

theorem obligation {c : Contract} {body : Image} (p : Program) (fuel : Nat) (hload : load body = some p)
    (hvalid : p.valid = true)
    (htypes : (body.method body.entry).any (fun m => m.params == c.params && m.returns == c.returns) = true)
    (h : ∀ args w, w.Ok p.image → (conditions c p fuel).holds { image := p.image, params := c.params, args := args, world := w }) : c.Obligation body :=
  ⟨p, hload, hvalid, htypes, conditions_sound fuel h⟩

end Selvage.Program
