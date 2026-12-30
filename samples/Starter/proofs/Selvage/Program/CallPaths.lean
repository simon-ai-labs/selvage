import Selvage.Program.Calls

/-! Symbolic checks at calls along normal return paths (ADR-46). -/
namespace Selvage.Program
open Selvage

/-- At entry both old and current fields are read from the world of the call. -/
def entryObservation : Observation → Observation
  | .value q ty => .value { q with old := false } ty
  | .isNull q => .isNull { q with old := false }
  | .same q r => .same { q with old := false } { r with old := false }
  | .joined t b => .joined t b

def entrySupported : Observation → Bool
  | .joined .. => false
  | _ => true

theorem entry_read (i : Image) (E : Env) (args : List SVal) (W : World) (o : Observation)
    (h : entrySupported o = true) :
    (entryObservation o).read i (viewOf E args W none) =
      o.read i ⟨args.map (SVal.den E), W.heap, W.heap, none, W.texts⟩ := by
  cases o <;> simp [entrySupported, entryObservation, Observation.read, Place.at, viewOf] at *

def checkEntryVC (params : List Kind) (p : Program) (f : SFrame) (w : SWorld) (rest : VC) : Calls → VC
  | [] => rest
  | (token, c) :: cs =>
    if token != f.method.token then checkEntryVC params p f w rest cs
    else if c.items.isEmpty && c.observe.all entrySupported then
      observeAll params p f.args none (c.observe.map entryObservation) w fun env _ =>
        match translate env none c.requires with
        | some (.bool, d, v) => need (d.mkAnd v) (checkEntryVC params p f w rest cs)
        | _ => .fail
    else .fail

theorem checkEntry_sound {p : Program} {E : Env} (hi : p.image = E.image) (hE : E.world.Ok E.image)
    {f : SFrame} {w : SWorld} {W : World} {rest : VC} {cs : Calls} (hr : Rep E w W) (hf : f.Ok E w.news.length)
    (h : (checkEntryVC E.params p f w rest cs).holds E) (caller : Frame) :
    checkEntry p.image cs caller (f.den E) W = none ∧ rest.holds E := by
  unfold checkEntry
  suffices cs.all (fun (t, c) => t != (f.den E).method.token ||
      decide (Selvage.eval (c.read p.image ⟨(f.den E).args, W.heap, W.heap, none, W.texts⟩) none c.requires = .ok (.bool true))) = true ∧
      rest.holds E by simp only [this.1, ite_true, true_and]; exact this.2
  induction cs with
  | nil => exact ⟨rfl, h⟩
  | cons pair cs ih =>
    obtain ⟨t,c⟩ := pair
    simp only [checkEntryVC] at h
    rw [List.all_cons, Bool.and_eq_true, and_assoc]
    split at h
    · rename_i ht
      exact ⟨by rw [Bool.or_eq_true]; exact .inl ht, ih h⟩
    split at h
    case isFalse => exact h.elim
    rename_i supported
    rw [Bool.and_eq_true] at supported
    obtain ⟨items, obs⟩ := supported
    obtain ⟨env, _, _, _, h, henv⟩ := observeAll_sound hi hE hr hf.args (by intro u hu; cases hu) h
    split at h
    case h_2 => exact h.elim
    rename_i d v htr
    obtain ⟨hdv, hrest⟩ := need_sound h
    rw [prop_mkAnd] at hdv
    have read : (c.observe.map entryObservation).map (·.read E.image (viewOf E f.args W none)) =
        c.read p.image ⟨(f.den E).args, W.heap, W.heap, none, W.texts⟩ := by
      rw [List.map_map, Contract.read, List.isEmpty_iff.mp items, List.map_nil, List.append_nil, hi]
      exact List.map_congr_left fun o ho => entry_read E.image E f.args W o (List.all_eq_true.mp obs o ho)
    rw [read] at henv
    obtain ⟨x, hx, b, rfl, hb⟩ := (translate_sound (r := none) henv (by intro ty t h; cases h) c.requires htr).1 hdv.1
    rw [hb.mpr hdv.2] at hx
    exact ⟨by rw [Bool.or_eq_true]; exact .inr (decide_eq_true hx), ih hrest⟩

/-- A direct call must pass through the call continuation. Shortcuts for counted loops
and array comparisons have no evidence about the individual entries. -/
def continueVC (instr : Instr) (k : VC) : VC :=
  match instr with
  | .call _ => .fail
  | _ => k

theorem continue_sound {E : Env} {instr : Instr} {k : VC} (h : (continueVC instr k).holds E) : k.holds E := by
  unfold continueVC at h
  split at h
  · exact h.elim
  · exact h

def auditVC (params : List Kind) (p : Program) (cs : Calls) : Nat → SFrame → SWorld → (Option SVal → SWorld → VC) → VC
  | 0, _, _, _ => .fail
  | fuel + 1, f, w, k => match fetch f.code.instrs f.pc with
    | none => .fail
    | some (instr, next) => execVC params p f w next instr
        (fun f w => continueVC instr (auditVC params p cs fuel f w k))
        (fun c w r made => checkEntryVC params p c w
          (auditVC params p cs fuel c w fun v w => auditVC params p cs fuel (r.push (made.or v)) w k) cs)
        k (fun _ _ _ => .fail)

theorem audit_sound {p : Program} {cs : Calls} (fuel : Nat) :
    ∀ {E : Env}, p.image = E.image → E.world.Ok E.image → E.RuleOk p →
    ∀ {f : SFrame} {w : SWorld} {W : World} {k : Option SVal → SWorld → VC}, Rep E w W → f.Ok E w.news.length →
    (auditVC E.params p cs fuel f w k).holds E →
    ∃ v w' W', run p fuel (f.den E) W = .returned (v.map (SVal.den E)) W' ∧
      audit p cs fuel (f.den E) W = none ∧ Rep E w' W' ∧ OptOk E w'.news.length v ∧
      w.news.length ≤ w'.news.length ∧ (k v w').holds E := by
  induction fuel with
  | zero => intro E _ _ _ f w W k _ _ h; exact h.elim
  | succ fuel ih =>
    intro E hi hE hR f w W k hr hf h
    simp only [auditVC] at h
    split at h
    · exact h.elim
    rename_i instr next hfetch
    have hstep : step p (f.den E) W = exec p (f.den E) W next instr := by simp only [step, SFrame.den, hfetch]
    have := exec_sound (m := f.method) (code := f.code) (pc := f.pc) (each := fun _ _ _ => .fail)
      hi hE hR instr (fun _ _ _ _ _ _ _ _ h => h.elim) hr hf.args hf.locals hf.stack h
    generalize hs : exec p (f.den E) W next instr = s at this
    rw [hs] at hstep
    cases this with
    | next f' w' W' hr' hf' hn hk =>
      obtain ⟨v, w2, W2, h1, ha, h2, h3, h4, h5⟩ := ih hi hE hR hr' hf' (continue_sound hk)
      exact ⟨v, w2, W2, by simp only [run, hstep]; exact h1, by simp only [audit, hstep]; exact ha, h2, h3, by omega, h5⟩
    | call c w' r made W' hr' hc hres hmade hn hk =>
      obtain ⟨checked, hk⟩ := checkEntry_sound hi hE hr' hc hk (f.den E)
      obtain ⟨v, w2, W2, h1, ha, h2, h3, h4, h5⟩ := ih hi hE hR hr' hc hk
      have hok : (r.push (made.or v)).Ok E w2.news.length := by
        have hr2 := hres.mono h4
        cases made with
        | some o => exact ⟨hr2.args, hr2.locals, AllOk.cons ((hmade o rfl).mono h4) hr2.stack⟩
        | none => cases v with
          | some o => exact ⟨hr2.args, hr2.locals, AllOk.cons (h3 o rfl) hr2.stack⟩
          | none => exact hr2
      obtain ⟨v', w3, W3, h1', ha', h2', h3', h4', h5'⟩ := ih hi hE hR h2 hok h5
      refine ⟨v', w3, W3, ?_, ?_, h2', h3', by omega, h5'⟩
      · simp only [run, hstep, h1]
        rw [push_den] at h1'
        cases made <;> cases v <;> exact h1'
      · simp only [audit, hstep, checked, ha, h1]
        rw [push_den] at ha'
        cases made <;> cases v <;> exact ha'
    | counted _ _ _ _ _ _ _ _ _ hk hcall =>
      obtain ⟨_, rfl⟩ := hcall
      exact hk.elim
    | all _ _ _ _ _ _ _ _ _ _ hk hcall =>
      obtain ⟨_, rfl⟩ := hcall
      exact hk.elim
    | done v w' W' hr' hv hn hk =>
      exact ⟨v, w', W', by simp only [run, hstep, Frame.handle], by simp only [audit, hstep, auditHandler], hr', hv, hn, hk⟩

def callConditions (c : Contract) (cs : Calls) (p : Program) (fuel : Nat) : VC :=
  match start c.params 0, p.image.method p.image.entry with
  | some (args, known), some m => if c.items.isEmpty = false then .fail else
    .assume known (.assume (thisTerm m.isStatic args) (VC.prune (
      observeAll c.params p args none c.observe ⟨[], [], [], learn [] (thisTerm m.isStatic args) true, [], none⟩ fun env w =>
        match translate env none c.requires with
        | some (.bool, d, v) => given w (d.mkAnd v) fun _ => (
          enterVC p p.image.entry args fun f =>
            auditVC c.params p cs fuel f { w with path := learn w.path (d.mkAnd v) true } fun _ _ => .done .tt)
        | _ => .fail)))
  | _, _ => .fail

theorem callConditions_sound {c : Contract} {cs : Calls} {body : Image} {p : Program} (fuel : Nat) (vc : VC)
    (hload : load body = some p) (hvc : callConditions c cs p fuel = vc) (holds : ∀ E, vc.holds E) :
    c.CallsHold cs body := by
  refine ⟨p, hload, ?_⟩
  have heq := load_image hload
  subst body
  subst vc
  intro args W admitted
  obtain ⟨hW, hA, hthis, hreq⟩ := admitted
  have h := holds { image := p.image, params := c.params, args := args, world := W }
  generalize hEdef : ({ image := p.image, params := c.params, args := args, world := W } : Env) = E at h
  have hi : p.image = E.image := by rw [← hEdef]
  have hparams : c.params = E.params := by rw [← hEdef]
  have hargs : args = E.args := by rw [← hEdef]
  have hworld : W = E.world := by rw [← hEdef]
  unfold callConditions at h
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
  replace h := prune_sound (h htrue)
  have hp0 : PathOk E (learn [] (thisTerm m.isStatic vs) true) :=
    learn_sound (by intro e he; cases he) (by simpa using htrue)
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
  obtain ⟨r, w3, W3, hrun, ha, _⟩ := audit_sound fuel hi hE (by intro r h; rw [← hEdef] at h; cases h) hr2 hfok h
  refine ⟨f.den E, fuel, by rw [hargs, ← hden]; exact hf, ?_⟩
  rw [hworld, hrun, ha]
  simp

open Lean Meta Elab Tactic in
elab "sel_call_conditions " fuel:num : tactic => withMainContext do
  let goal ← getMainGoal
  let some (c, checks, body) := (← whnfR (← instantiateMVars (← goal.getType))).app3? ``Contract.CallsHold
    | throwError "expected call preconditions"
  let rule : Contract ← readValue c
  let cs : Calls ← readValue checks
  let some p := load (← readValue body) | throwError "the program lies outside the profile"
  let program := toExpr p
  let steps := mkRawNatLit fuel.getNat
  let loaded ← byKernel (← mkEq (← mkAppM ``load #[body]) (← mkAppM ``Option.some #[program])) (← mkAppM ``Option.some #[program])
  let conds ← mkAppM ``callConditions #[c, checks, program, steps]
  let vc := toExpr (callConditions rule cs p fuel.getNat)
  let hvc ← byKernel (← mkEq conds vc) vc
  replaceMainGoal (← goal.apply (← mkAppOptM ``callConditions_sound #[c, checks, body, program, steps, vc, loaded, hvc]))

macro "sel_call_paths " fuel:num : tactic => `(tactic| (
  sel_call_conditions $fuel
  intro E
  sel_terms))

end Selvage.Program
