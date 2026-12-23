import Selvage.Program.Cases

/-!
# Instructions a rule never reaches

The model stops at `ldstr` (`stuck`). If the method still returns for every admitted input after one instruction was replaced by it,
no admitted run gets to that instruction. No rule rests on this file; it is for the hint SEL5001.
-/

namespace Selvage.Program
open Lean Meta Elab Tactic

/-- The program with `ldstr` in place of the instruction at `offset` of `method`. -/
def Program.without (p : Program) (method offset : Nat) : Program :=
  { p with codes := p.codes.map fun (t, c) => if t = method
      then (t, { c with instrs := c.instrs.map fun (o, i, n) => if o = offset then (o, .ldstr, n) else (o, i, n) }) else (t, c) }

/-- The rule without its postcondition: the method returns. -/
def Contract.returning (c : Contract) : Contract := { c with ensures := .const (.bool true) }

def NeverReached (c : Contract) (body : Image) (method offset : Nat) : Prop :=
  ∃ p, load body = some p ∧ Holds c.returning (p.without method offset)

theorem neverReached {c : Contract} {body : Image} {p : Program} {method offset fuel : Nat} {vc : VC} (hload : load body = some p)
    (hvc : conditions c.returning (p.without method offset) fuel = vc) (h : ∀ E, vc.holds E) : NeverReached c body method offset :=
  ⟨p, hload, conditions_sound fuel fun _ _ _ => hvc ▸ h _⟩

theorem neverReached_byCases {c : Contract} {body : Image} {p : Program} {method offset fuel : Nat} (hload : load body = some p)
    (h : allCases c.returning (p.without method offset) fuel = true) : NeverReached c body method offset := ⟨p, hload, byCases fuel h⟩

/-- `sel_reach n` leaves the conditions; `sel_reach n cases` runs every case instead. -/
elab "sel_reach " fuel:num cases:(" cases")? : tactic => withMainContext do
  let goal ← getMainGoal
  let some (c, body, method, offset) := (← whnfR (← instantiateMVars (← goal.getType))).app4? ``NeverReached | throwError "unexpected statement"
  let some p := load (← readValue body) | throwError "the body does not decode"
  let program := toExpr p
  let hload ← byKernel (← mkEq (← mkAppM ``load #[body]) (← mkAppM ``Option.some #[program])) (← mkAppM ``Option.some #[program])
  let n := mkRawNatLit fuel.getNat
  if cases.isSome then
    replaceMainGoal (← goal.apply (← mkAppOptM ``neverReached_byCases #[c, body, program, method, offset, n, hload]))
  else
    let vc := toExpr (conditions (← readValue (α := Contract) c).returning (p.without (← readValue method) (← readValue offset)) fuel.getNat)
    let hvc ← byKernel (← mkEq (← mkAppM ``conditions #[← mkAppM ``Contract.returning #[c], ← mkAppM ``Program.without #[program, method, offset], n]) vc) vc
    replaceMainGoal (← goal.apply (← mkAppOptM ``neverReached #[c, body, program, method, offset, n, vc, hload, hvc]))

macro "sel_unreached " fuel:num : tactic => `(tactic| (sel_reach $fuel; intro E; sel_terms))
macro "sel_unreached_cases " fuel:num : tactic => `(tactic| (sel_reach $fuel cases; decide +kernel))

end Selvage.Program
