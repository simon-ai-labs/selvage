import Selvage.Program.Tactic

/-!
# Which condition of a loop is open

`allVC` puts everything that has to hold for a loop into few conditions. If they are not proven, the parts here are asked about one by one, so that
the message can say what is missing: before the first round, kept, never negative, falling. No rule rests on this file, and no proof
refers to it. An answer names what is open; the rule stays unproven whatever it is.
-/

namespace Selvage.Program
open Lean Meta Elab Tactic

/-- What a question is about. It decides no rule. -/
inductive Part
  /-- The code before the first loop ends without an exception that is not asked for. -/
  | before
  /-- Where the loop is reached for the first time, the invariant holds and the measure is not negative. -/
  | start
  /-- The same as `before` for a round, and for the way from this loop to the next one or to the end of the method. -/
  | body
  /-- The invariant holds after a round. -/
  | kept
  /-- The measure is not negative after a round. -/
  | bound
  /-- The measure is smaller after a round. -/
  | falls
  deriving Repr, DecidableEq, Lean.ToExpr

/-- Only that the run comes to its end. -/
def VC.ends : VC → VC
  | .done _ => .done .tt
  | .fail => .fail
  | .need p v => .need p v.ends
  | .assume p v => .assume p v.ends
  | .fork p a b => .fork p a.ends b.ends
  | .all b v => .all b v.ends

/-- What is asked at the end, for the runs that come to one. -/
def VC.reached : VC → VC
  | .done t => .done t
  | .fail => .done .tt
  | .need p v => .assume p v.reached
  | .assume p v => .assume p v.reached
  | .fork p a b => .fork p a.reached b.reached
  | .all _ v => v.reached

/-- The question at the head of the `n`-th loop. Every other end answers it. -/
def Ending.part (part : Part) (n : Nat) (loops : List Invariant) (p : Program) : Ending where
  arrive := fun m _ kinds args last f w => match loopAt f.pc loops 0 with
    | none => .done .tt
    | some (j, l) =>
      -- A round comes back to its own loop; the others come to it for the first time.
      if j ≠ n ∨ (part = .start) = (last.any (·.1 = n) = true) then .done .tt else
      match acceptAllTerm m.params f.args, acceptAllTerm m.locals f.locals with
      | some a, some b => .need (a.mkAnd b) (observeAll kinds p (args ++ (f.args ++ f.locals)) none l.observe w fun env _ => match annotation l env with
        | some (d, v, t) =>
          let holds := d.mkAnd v
          let low := Term.mkLe (.lit 0) t
          match part with
          | .start => .done (holds.mkAnd low)
          | .kept => .done holds
          | .bound => .assume holds (.done low)
          | .falls => .assume (holds.mkAnd low) (.done (match last with
            | some (_, t0) => t.mkLt t0
            | none => .tt))
          | _ => .done .tt
        | none => .fail)
      | _, _ => .fail
  close := fun _ _ _ _ _ => .done .tt
  raise := fun _ _ _ => .done .tt

/-- The run up to a loop, of which nothing is asked there. -/
def Ending.run (c : Contract) (p : Program) : Ending := ⟨fun _ _ _ _ _ _ _ => .done .tt, closing c p, raising⟩

/-- The conditions for one part of the `n`-th loop. -/
def partVC (c : Contract) (asked : Asked) (loops : List Invariant) (p : Program) (fuel n : Nat) : Part → List VC
  | .before => [(firstWith (.run c p) c asked loops p fuel).ends.prune]
  | .body => [(roundWith (.run c p) c asked loops p fuel n).ends.prune]
  | .start => (firstWith (.part .start n loops p) c asked loops p fuel :: (List.range n).map (roundWith (.part .start n loops p) c asked loops p fuel)).map (·.reached.prune)
  | part => [(roundWith (.part part n loops p) c asked loops p fuel n).reached.prune]

def PartHolds (c : Contract) (asked : Asked) (loops : List Invariant) (body : Image) (fuel : Nat) (part : Part) (n : Nat) : Prop :=
  ∃ p, load body = some p ∧ AllHold (partVC c asked loops p fuel n part)

instance : FromData Part := ⟨fun
  | .node ``Part.before [] => some .before
  | .node ``Part.start [] => some .start
  | .node ``Part.body [] => some .body
  | .node ``Part.kept [] => some .kept
  | .node ``Part.bound [] => some .bound
  | .node ``Part.falls [] => some .falls
  | _ => none⟩

/-- Leaves one goal for each condition of the part. -/
elab "sel_part_conditions" : tactic => withMainContext do
  let goal ← getMainGoal
  let (``PartHolds, #[c, asked, loops, body, fuel, part, n]) := (← whnfR (← instantiateMVars (← goal.getType))).getAppFnArgs | throwError "unexpected statement"
  let some p := load (← readValue body) | throwError "the body does not decode"
  let program := toExpr p
  let hload ← byKernel (← mkEq (← mkAppM ``load #[body]) (← mkAppM ``Option.some #[program])) (← mkAppM ``Option.some #[program])
  let found := partVC (← readValue c) (← readValue asked) (← readValue loops) p (← readValue fuel) (← readValue n) (← readValue part)
  let vcs := toExpr found
  let hvc ← byKernel (← mkEq (← mkAppM ``partVC #[c, asked, loops, program, fuel, n, part]) vcs) vcs
  let mut goals := []
  let mut proof := mkConst ``AllHold.nil
  for vc in found.reverse do
    let left ← mkFreshExprSyntheticOpaqueMVar (← withLocalDeclD `E (mkConst ``Env) fun E => do mkForallFVars #[E] (← mkAppM ``VC.holds #[toExpr vc, E]))
    goals := left.mvarId! :: goals
    proof ← mkAppM ``AllHold.cons #[left, proof]
  let holds ← mkAppM ``all_of_eq #[hvc, proof]
  let motive ← withLocalDeclD `p (mkConst ``Program) fun q => do
    mkLambdaFVars #[q] (← mkAppM ``And #[← mkEq (← mkAppM ``load #[body]) (← mkAppM ``Option.some #[q]), ← mkAppM ``AllHold #[← mkAppM ``partVC #[c, asked, loops, q, fuel, n, part]]])
  goal.assign (← mkAppOptM ``Exists.intro #[mkConst ``Program, motive, program, ← mkAppM ``And.intro #[hload, holds]])
  replaceMainGoal goals

macro "sel_part" : tactic => `(tactic| (sel_part_conditions <;> (intro E; sel_all_terms)))

end Selvage.Program
