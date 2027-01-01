import Selvage.Program.Satisfiable

/-!
# What a rule with exceptions or with preconditions at calls says (ADR-12, ADR-46)

Only the definitions, and two lemmas that need nothing else. How such a rule is proven is in `Invariants` and `Calls`. `Renaming` needs what is said and not how it is
proven, so it does not wait for them: Lake compiles a module when all its imports are ready.
-/

namespace Selvage.Program
open Selvage

/-! ## Rules with exceptions -/

/-- The run ends with this result, with enough fuel. -/
def Ends (p : Program) (f : Frame) (w : World) (r : Res) : Prop := r ≠ .outOfFuel ∧ ∃ fuel, run p fuel f w = r

/-- An exception and the condition under which the rule asks for it. -/
abbrev Asked := List (Exn × Expr)

/-- The exception asked for, `some none` if the method has to return, `none` if the rule has no meaning for this input. -/
def outcome (env : List Val) : Asked → Option Exn → Option (Option Exn)
  | [], e => some e
  | (x, c) :: rest, e => match eval env none c with
    | .ok (.bool true) => if e = none ∨ e = some x then outcome env rest (some x) else none
    | .ok (.bool false) => outcome env rest e
    | _ => none

def EndsAs (c : Contract) (p : Program) (args : List Value) (w : World) (frame : Frame) : Option (Option Exn) → Prop
  | some none => ∃ v w', Ends p frame w (.returned v w') ∧
      Selvage.Holds (c.read p.image ⟨args, w.heap, w'.heap, v, w.texts⟩) (resultVal c.returns v) c.ensures
  | some (some e) => ∃ w', Ends p frame w (.threw e w')
  | none => False

def HoldsT (c : Contract) (asked : Asked) (p : Program) : Prop :=
  ∀ (args : List Value) (w : World), w.Ok p.image → ArgsOk p.image w.heap c.params args →
    ((p.image.method p.image.entry).any (!·.isStatic) = true → args.head? ≠ some (.ref none)) →
    Selvage.Holds (c.read p.image ⟨args, w.heap, w.heap, none, w.texts⟩) none c.requires →
    ∃ frame, enter p p.image.entry args = some frame ∧
      EndsAs c p args w frame (outcome (c.read p.image ⟨args, w.heap, w.heap, none, w.texts⟩) asked none)

/-- The required type of a rule with `Spec.Throws`. -/
def Contract.Throwing (c : Contract) (asked : Asked) (body : Image) : Prop :=
  ∃ p, load body = some p ∧ p.valid = true ∧
    (body.method body.entry).any (fun m => m.params == c.params && m.returns == c.returns) = true ∧ HoldsT c asked p

/-- Without exceptions it is the rule as before. -/
theorem HoldsT.plain {c : Contract} {p : Program} (h : HoldsT c [] p) : Holds c p := by
  intro args w hw ha ht hr
  obtain ⟨frame, hf, v, w', ⟨_, fuel, he⟩, hens⟩ := h args w hw ha ht hr
  exact ⟨frame, fuel, v, w', hf, he, hens⟩

theorem load_image {body : Image} {p : Program} (h : load body = some p) : p.image = body := by
  unfold load at h
  split at h
  · cases h
  cases hl : loadAll body body.methods with
  | none => rw [hl] at h; cases h
  | some codes =>
    simp only [hl, Option.bind_some] at h
    cases h; rfl

/-! ## Rules with preconditions at method entries -/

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

end Selvage.Program
