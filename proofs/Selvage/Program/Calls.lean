import Selvage.Program.Cases
import Selvage.Program.Invariants

/-! Preconditions at method entries (ADR-46). The body still executes in the ordinary program model. -/
namespace Selvage.Program
open Selvage

abbrev Calls := List (Nat × Contract)

structure FailedCall where
  caller : Nat
  offset : Nat
  target : Nat
  deriving DecidableEq, Repr

/-- Use the actual target, its receiver and arguments, and the world at entry. -/
def checkEntry (i : Image) (checks : Calls) (fromFrame toFrame : Frame) (w : World) : Option FailedCall :=
  if checks.all (fun (t, c) => t != toFrame.method.token ||
      decide (Selvage.eval (c.read i ⟨toFrame.args, w.heap, w.heap, none, w.texts⟩) none c.requires = .ok (.bool true)))
  then none else some ⟨fromFrame.method.token, fromFrame.pc, toFrame.method.token⟩

/-- Visit exactly the callbacks reached by runAll, including its short circuit and heap check. -/
def auditAll (p : Program) (checks : Calls) (caller : Frame) (fuel : Nat)
    (visit : Frame → World → Option FailedCall) : List Frame → World → Option FailedCall
  | [], _ => none
  | c :: rest, w =>
    checkEntry p.image checks caller c w <|> visit c w <|>
      match run p fuel c w with
      | .returned (some (.num (.i32 b))) w' =>
        if keepsArrays w.heap w'.heap && b != 0 then auditAll p checks caller fuel visit rest w' else none
      | _ => none

def auditHandler (p : Program) (f : Frame) (visit : Frame → World → Option FailedCall) : Res → Option FailedCall
  | .threw e w => match f.code.land p.image f.pc e with
    | .handler code pc exception => visit { f with code, pc, stack := if exception then [.code 0] else [] } w
    | _ => none
  | _ => none

/-- First violated entry on the executed prefix. An exception handler cannot erase it. -/
def audit (p : Program) (checks : Calls) : Nat → Frame → World → Option FailedCall
  | 0, _, _ => none
  | fuel + 1, f, w =>
    let visit := audit p checks fuel
    let handle := auditHandler p f visit
    match step p f w with
    | .next f' w' => visit f' w'
    | .call c w' resume made =>
      checkEntry p.image checks f c w' <|> visit c w' <|>
        match run p fuel c w' with
        | .returned v w'' => visit (resume.push (made.or v)) w''
        | r => handle r
    | .all cs w' resume =>
      auditAll p checks f fuel visit cs w' <|>
        match runAll (run p fuel) cs w' with
        | .returned v w'' => visit (resume.push v) w''
        | r => handle r
    | .done r => handle r

/-- A prefix proves safety only when it contains the whole execution, including any handlers. -/
def Contract.CallsHold (c : Contract) (checks : Calls) (body : Image) : Prop :=
  ∃ p, load body = some p ∧ ∀ args w, Admits c body args w →
    ∃ f fuel, enter p body.entry args = some f ∧
      run p fuel f w ≠ .outOfFuel ∧ run p fuel f w ≠ .stuck ∧ audit p checks fuel f w = none

def Contract.ObligationWithCalls (c : Contract) (checks : Calls) (body : Image) : Prop :=
  c.Obligation body ∧ c.CallsHold checks body

def Contract.ThrowingWithCalls (c : Contract) (asked : Asked) (checks : Calls) (body : Image) : Prop :=
  c.Throwing asked body ∧ c.CallsHold checks body

/-- A concrete violation needs only a prefix, regardless of how the method would finish. -/
def Contract.ViolatesCall (c : Contract) (checks : Calls) (body : Image) (s : Start) (failure : FailedCall) : Prop :=
  Admits c body s.args (s.world body) ∧ ∃ p f fuel, load body = some p ∧
    enter p body.entry s.args = some f ∧ audit p checks fuel f (s.world body) = some failure

/-- The search nominates a concrete prefix. The kernel checks it separately with confirms. -/
def violation (c : Contract) (checks : Calls) (body : Image) (fuel : Nat) (s : Start) : Option FailedCall := do
  let p ← load body
  let f ← enter p body.entry s.args
  if s.check c body then
    audit p checks fuel f (s.world body)
  else none

theorem confirms {c : Contract} {checks : Calls} {body : Image} {s : Start} {failure : FailedCall}
    (fuel : Nat) (h : violation c checks body fuel s = some failure) : c.ViolatesCall checks body s failure := by
  unfold violation at h
  cases hl : load body with
  | none => simp [hl] at h
  | some p =>
    cases he : enter p body.entry s.args with
    | none => simp [hl, he] at h
    | some f =>
      cases hc : s.check c body with
      | false => simp [hl, hc] at h
      | true =>
        refine ⟨s.admits hc, p, f, fuel, hl, he, ?_⟩
        simpa [hl, he, hc] using h

def findViolation (c : Contract) (checks : Calls) (body : Image) (fuel : Nat) (starts : List Start) : String := Id.run do
  for s in starts, index in [:starts.length] do
    if let some bad := violation c checks body fuel s then
      return s!"call {index} {bad.caller} {bad.offset} {bad.target}"
  return ""

def plainCalls (checks : Calls) : Bool :=
  checks.all fun (_, c) => c.items.isEmpty && plainAt 0 c.params c.observe

theorem entry_free {checks : Calls} (hc : plainCalls checks = true) (i : Image) (f c : Frame) (u w : World) :
    checkEntry i checks f c u = checkEntry i checks f c w := by
  unfold checkEntry
  congr 1
  apply propext
  simp only [List.all_eq_true]
  apply forall_congr'
  intro pair
  apply forall_congr'
  intro hm
  obtain ⟨t, r⟩ := pair
  obtain ⟨hi, hp⟩ := Bool.and_eq_true_iff.mp (List.all_eq_true.mp hc (t, r) hm)
  simp only [Contract.read, List.isEmpty_iff.mp hi, List.map_nil, List.append_nil]
  rw [plain_read (i := i) (a := c.args) (b := u.heap) (x := u.heap) (b' := w.heap) (x' := w.heap)
    (r := none) (r' := none) (t := u.texts) (t' := w.texts) hp]

theorem audit_free {p : Program} {checks : Calls} (hc : plainCalls checks = true)
    (hp : p.codes.all (·.2.isFree) = true) (hx : p.image.externals.all (·.2.isFree) = true) (u : World) :
    ∀ (fuel : Nat) {f : Frame}, f.code.isFree = true → ∀ w, audit p checks fuel f u = audit p checks fuel f w := by
  intro fuel
  induction fuel with
  | zero => intro f _ _; rfl
  | succ fuel ih =>
    intro f hf w
    have hstep : step p f u = (step p f w).within u ∧ (step p f w).isFree := by
      unfold step
      split
      · exact ⟨rfl, trivial⟩
      · rename_i i n h; exact exec_free hp hx hf (fetch_free hf h) n w u
    have handled (r : Res) : auditHandler p f (audit p checks fuel) (r.within u) = auditHandler p f (audit p checks fuel) r := by
      cases r with
      | threw e w' =>
        simp only [Res.within, auditHandler]
        split
        · rename_i hl; exact ih (land_free hf hl) w'
        · rfl
      | _ => rfl
    simp only [audit, hstep.1]
    have hfree := hstep.2
    cases h : step p f w with
    | next f' w' => rw [h] at hfree; exact ih hfree w'
    | all cs w' r => rw [h] at hfree; exact hfree.elim
    | done r => exact handled r
    | call c w' r m =>
      rw [h] at hfree
      simp only [Step.within, entry_free hc p.image f c u w', ih hfree.1 w', run_free hp hx u fuel hfree.1 w']
      cases run p fuel c w' with
      | returned v w'' =>
        have hr : (r.push (m.or v)).code.isFree = true := by cases m.or v <;> exact hfree.2
        simp only [Res.within, ih hr w'']
      | threw e w'' =>
        have he := handled (.threw e w'')
        simp only [Res.within] at he ⊢
        rw [he]
      | _ => rfl


def caseCalls (c : Contract) (checks : Calls) (p : Program) (fuel : Nat) (args : List Value) : Bool :=
  let seen := c.observe.map (·.read p.image ⟨args, [], [], none, noWorld.texts⟩)
  if Selvage.Holds seen none c.requires then
    match enter p p.image.entry args with
    | none => false
    | some f => match run p fuel f noWorld with
      | .returned _ _ | .threw _ _ => (audit p checks fuel f noWorld).isNone
      | _ => false
  else true

def allCallCases (c : Contract) (checks : Calls) (p : Program) (fuel : Nat) : Bool :=
  plainCalls checks && c.items.isEmpty && p.codes.all (·.2.isFree) && p.image.externals.all (·.2.isFree) &&
    plainAt 0 c.params c.observe && every (spans c.requires c.params 0) (caseCalls c checks p fuel)

theorem calls_byCases {c : Contract} {checks : Calls} {body : Image} {p : Program} (fuel : Nat)
    (hload : load body = some p) (h : allCallCases c checks p fuel = true) : c.CallsHold checks body := by
  refine ⟨p, hload, ?_⟩
  have heq := load_image hload
  subst body
  simp only [allCallCases, Bool.and_eq_true, List.isEmpty_iff] at h
  obtain ⟨⟨⟨⟨⟨hchecks, hitems⟩, hfree⟩, hext⟩, hplain⟩, hall⟩ := h
  intro args w admitted
  obtain ⟨_, hargs, _, hreq⟩ := admitted
  have read (v : View) : c.read p.image v = c.observe.map (·.read p.image v) := by simp [Contract.read, hitems]
  rw [read] at hreq
  have hcase : caseCalls c checks p fuel args = true := by
    refine every_sound hall (by rw [spans_length, hargs.length]) fun i vs v hvs hv => ?_
    obtain ⟨k, hk, rfl⟩ := spans_get hvs
    obtain ⟨ty, ho, hty, hscalar⟩ := plain_get hplain hk
    obtain ⟨v', hv', hkind⟩ := hargs.get hk
    rw [hv] at hv'; cases hv'
    simp only [Nat.zero_add] at ho ⊢
    have hs := sure_reads (v := ⟨args, w.heap, w.heap, none, w.texts⟩) (old := true) hargs (by rw [hk]; exact hty)
    obtain ⟨x, hx⟩ := Option.isSome_iff_exists.mp hs
    have hread : (c.observe.map (·.read p.image ⟨args, w.heap, w.heap, none, w.texts⟩))[i]? = some x := by
      rw [List.getElem?_map, ho]; simp only [Option.map_some, Observation.read, hx, Option.getD_some]
    refine values_sound hkind hty hscalar ?_ (span_sound hread _ hreq)
    simpa [Place.at, hv, deref] using hx
  have same := fun b x r => plain_read (i := p.image) (a := args) (b := b) (x := x) (b' := []) (x' := []) (r := r) (r' := none) (t := w.texts) (t' := noWorld.texts) hplain
  unfold caseCalls at hcase
  rw [same] at hreq
  simp only [hreq, ↓reduceIte] at hcase
  split at hcase
  · cases hcase
  · rename_i f hf
    have free := enter_free hfree hf
    refine ⟨f, fuel, hf, ?_⟩
    rw [audit_free hchecks hfree hext w fuel free noWorld, run_free hfree hext w fuel free noWorld]
    cases hr : run p fuel f noWorld <;> simp [hr, Res.within] at hcase ⊢ <;> exact hcase

open Lean Meta Elab Tactic in
elab "sel_call_cases " fuel:num : tactic => withMainContext do
  let goal ← getMainGoal
  let some (c, checks, body) := (← whnfR (← instantiateMVars (← goal.getType))).app3? ``Contract.CallsHold
    | throwError "expected call preconditions"
  let some p := load (← readValue body) | throwError "the program lies outside the profile"
  let program := toExpr p
  let loaded ← byKernel (← mkEq (← mkAppM ``load #[body]) (← mkAppM ``Option.some #[program])) (← mkAppM ``Option.some #[program])
  replaceMainGoal (← goal.apply (← mkAppOptM ``calls_byCases #[c, checks, body, program, mkRawNatLit fuel.getNat, loaded]))
  evalTactic (← `(tactic| all_goals decide +kernel))

end Selvage.Program
