import Lean.Elab.Tactic.Omega

/-!
# `omega` with an end

`omega` removes one unknown after the other. A step replaces the constraints about the unknown by one new constraint for each pair of a lower and an
upper bound, so the number of them can grow without a limit that matters in practice, and the loop of the pinned Lean asks neither for the time
nor for the heartbeats. `sel_linear` is the same procedure, made of the functions of `Lean.Elab.Tactic.Omega`, but it fails before a step that would
make too many constraints. The limit counts constraints and never time, so the same goal has the same answer on every machine.

Only how a proof is searched for stands here. What `sel_linear` finds is a term as `omega` builds it, and the kernel checks it; a mistake here can
leave a goal open and proves nothing. The scripts for generated goals use it everywhere; the proofs of this library that are written by hand use `omega`.
-/

namespace Selvage.Program
open Lean Meta Elab Tactic
open Lean.Elab.Tactic.Omega (Problem MetaProblem OmegaM)

/-- One step may make at most this many new constraints. Ordinary rules about two or three products need some thousands, and a step of this size ends
    within seconds. The questions that never ended went on to steps of millions. -/
private def mostPairs := 25000

/-- One goal may be taken apart into at most this many cases. A choice inside a number (`if p then 1 else 0`, ADR-59) is one more case distinction for `omega`, so
    twenty of them that a goal needs all together would be a million cases, and Lean runs out of memory before it is through. -/
private def mostCases := 2000

/-- `Problem.elimination` with the limit. -/
private partial def eliminate (p : Problem) : OmegaM Problem := do
  if !p.possible || p.isEmpty then return p
  -- The step is chosen again inside `fourierMotzkin`, from the same data and so with the same answer.
  if (← Problem.fourierMotzkinSelect p.fourierMotzkinData).size > mostPairs then throwError "too many linear constraints"
  let p ← p.fourierMotzkin
  if p.possible then eliminate (← p.solveEqualities) else return p

mutual

/-- `splitDisjunction` of `omega`: both sides of the next disjunction, if the first one says something new. -/
private partial def bySides (more : IO.Ref Nat) (m : MetaProblem) : OmegaM Lean.Expr := do
  let h :: rest := m.disjunctions | throwError "the linear constraints have no contradiction"
  if (← more.modifyGet fun n => (n, n - 1)) = 0 then throwError "too many cases"
  let type ← whnfD (← inferType h)
  let_expr Or left right := type | throwError "unexpected disjunction {type}"
  let first ← Omega.withoutModifyingState do withLocalDeclD `h₁ left fun h₁ => do
    let (m, news) ← { m with facts := [h₁], disjunctions := rest }.processFacts
    if news = 0 then return none
    return some (← mkLambdaFVars #[h₁] (← byConstraints more m))
  let some first := first | bySides more { m with disjunctions := rest }
  withLocalDeclD `h₂ right fun h₂ => do
    let second ← mkLambdaFVars #[h₂] (← byConstraints more { m with facts := [h₂], disjunctions := rest })
    return mkApp6 (mkConst ``Or.elim) left right (mkConst ``False) h first second

/-- `omegaImpl` of `omega`: a proof of `False` from the facts. -/
private partial def byConstraints (more : IO.Ref Nat) (m : MetaProblem) : OmegaM Lean.Expr := do
  let (m, _) ← m.processFacts
  let p ← eliminate m.problem
  if p.possible then bySides more m
  else match p.proveFalse? with
    | some proof => instantiateMVars (← proof)
    | none => throwError "a contradiction without a proof"

end

/-- `omega` that gives up before a step with too many constraints, and after so many cases, `mostCases` if no number is given. -/
elab "sel_linear" most:(ppSpace num)? : tactic => do
  -- As `omega` does, without a proof of its own where the goal is an assumption.
  Meta.withReducibleAndInstances (evalAssumption (← getRef)) <|> liftMetaFinishingTactic fun goal => do
    let some goal ← goal.falseOrByContra | return
    goal.withContext do
      let type ← goal.getType
      let facts := (← getLocalHyps).toList
      let proof ← OmegaM.run (byConstraints (← IO.mkRef (most.elim mostCases (·.getNat))) { facts }) {}
      goal.assign (← mkAuxTheorem type (← instantiateMVars proof) (zetaDelta := true))

end Selvage.Program
