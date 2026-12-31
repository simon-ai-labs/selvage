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
      then (t, { c with instrs := c.instrs.map fun (o, i, n) => if o = offset then (o, .ldstr 0, n) else (o, i, n) }) else (t, c) }

/-- The rule without its postcondition: the method returns. -/
def Contract.returning (c : Contract) : Contract := { c with ensures := .const (.bool true) }

def NeverReached (c : Contract) (body : Image) (method offset : Nat) : Prop :=
  ∃ p, load body = some p ∧ Holds c.returning (p.without method offset)

theorem neverReached {c : Contract} {body : Image} {p : Program} {method offset fuel : Nat} {vc : VC} (hload : load body = some p)
    (hvc : conditions c.returning (p.without method offset) fuel = vc) (h : ∀ E, vc.holds E) : NeverReached c body method offset :=
  ⟨p, hload, conditions_sound fuel fun _ _ _ => hvc ▸ h _⟩

theorem neverReached_byCases {c : Contract} {body : Image} {p : Program} {method offset fuel : Nat} (hload : load body = some p)
    (h : allCases c.returning (p.without method offset) fuel = true) : NeverReached c body method offset := ⟨p, hload, byCases fuel h⟩

/-- That decoding `body` gives a program, checked by the kernel. Many questions about one method stand in one file; `sel_never` states the answer once,
    as `loadedEq`, and then it is used. The program is a constant in it, so that no question copies it. -/
private def loaded (body : Lean.Expr) : TacticM (Program × Lean.Expr × Lean.Expr) := do
  let some p := load (← readValue body) | throwError "the body does not decode"
  let space ← getCurrNamespace
  if let some known := (← getEnv).find? (space ++ `loadedEq) then
    let program := mkConst (space ++ `loadedProgram)
    if known.type == (← mkEq (← mkAppM ``load #[body]) (← mkAppM ``Option.some #[program])) then return (p, program, mkConst (space ++ `loadedEq))
  let program := toExpr p
  let value ← mkAppM ``Option.some #[program]
  return (p, program, ← byKernel (← mkEq (← mkAppM ``load #[body]) value) value)

/-- States `loadedProgram` and `loadedEq` in the current namespace. -/
private def loadOnce (body : Lean.Expr) (p : Program) : TermElabM Unit := do
  let space ← getCurrNamespace
  addDecl (.defnDecl { name := space ++ `loadedProgram, levelParams := [], type := mkConst ``Program, value := toExpr p, hints := .abbrev, safety := .safe })
  let value ← mkAppM ``Option.some #[mkConst (space ++ `loadedProgram)]
  addDecl (.thmDecl { name := space ++ `loadedEq, levelParams := [], type := ← mkEq (← mkAppM ``load #[body]) value, value := ← mkEqRefl value })

/-- `sel_reach n` leaves the conditions; `sel_reach n cases` runs every case instead. -/
elab "sel_reach " fuel:num cases:(&" cases")? : tactic => withMainContext do
  let goal ← getMainGoal
  let some (c, body, method, offset) := (← whnfR (← instantiateMVars (← goal.getType))).app4? ``NeverReached | throwError "unexpected statement"
  let (p, program, hload) ← loaded body
  let n := mkRawNatLit fuel.getNat
  if cases.isSome then
    replaceMainGoal (← goal.apply (← mkAppOptM ``neverReached_byCases #[c, body, program, method, offset, n, hload]))
  else
    let vc := toExpr (conditions (← readValue (α := Contract) c).returning (p.without (← readValue method) (← readValue offset)) fuel.getNat)
    let hvc ← byKernel (← mkEq (← mkAppM ``conditions #[← mkAppM ``Contract.returning #[c], ← mkAppM ``Program.without #[program, method, offset], n]) vc) vc
    replaceMainGoal (← goal.apply (← mkAppOptM ``neverReached #[c, body, program, method, offset, n, vc, hload, hvc]))

macro "sel_unreached " fuel:num : tactic => `(tactic| (sel_reach $fuel; intro E; sel_all_terms))
macro "sel_unreached_cases " fuel:num : tactic => `(tactic| (sel_reach $fuel cases; decide +kernel))

/-! ## Which instructions to ask about

Where a run with an admitted input gets, there is nothing to prove, and looking for the proof is what takes time. What follows only
leaves out questions: a mistake here can hide a hint, never cause one. -/

/-- Like `run`, and collects the positions in `method` the run gets to. -/
private def visit (p : Program) (method : Nat) : Nat → Frame → World → StateM (List Nat) Res
  | 0, _, _ => return .outOfFuel
  | fuel + 1, f, w => do
    if f.method.token = method then modify fun seen => if seen.contains f.pc then seen else f.pc :: seen
    match step p f w with
    | .next f' w' => visit p method fuel f' w'
    | .call callee w' resume made => match ← visit p method fuel callee w' with
      | .returned v w'' => visit p method fuel (resume.push (made.or v)) w''
      | r => handled f fuel r
    | .all _ _ _ => return .stuck
    | .done r => handled f fuel r
where
  handled (f : Frame) (fuel : Nat) : Res → StateM (List Nat) Res
    | .threw e w => match f.code.land p.image f.pc e with
      | .handler code pc exception => visit p method fuel { f with code := code, pc := pc, stack := if exception then [.code 0] else [] } w
      | .out e => return .threw e w
      | .unknown => return .stuck
    | r => return r

instance : FromData Cil.SVal := ⟨fun
  | .node ``Cil.SVal.i32 [n] => .i32 <$> get n
  | .node ``Cil.SVal.i64 [n] => .i64 <$> get n
  | _ => none⟩
instance : FromData UInt32 := ⟨fun | .node ``UInt32.ofBitVec [n] => .ofBitVec <$> get n | _ => none⟩
instance : FromData UInt64 := ⟨fun | .node ``UInt64.ofBitVec [n] => .ofBitVec <$> get n | _ => none⟩
instance : FromData Value := ⟨fun
  | .node ``Value.num [n] => .num <$> get n
  | .node ``Value.ref [r] => .ref <$> get r
  | .node ``Value.single [b] => .single <$> get b
  | .node ``Value.double [b] => .double <$> get b
  | .node ``Value.big [n] => .big <$> get n
  | _ => none⟩
instance : FromData Start := ⟨fun
  | .node ``Start.mk [a, o, s, r, t, k] => return ⟨← get a, ← get o, ← get s, ← get r, ← get t, ← get k⟩
  | _ => none⟩

/-- A number as the search writes it. -/
private def argument (k : Kind) (text : String) : Option Value := do
  match k with
  | .bool => return .num (.i32 (if text = "true" then 1 else 0))
  | .int32 => return .num (.i32 (BitVec.ofInt 32 (← text.toInt?)))
  | .int64 => return .num (.i64 (BitVec.ofInt 64 (← text.toInt?)))
  | .num t => return .num (bits t.wide (← text.toInt?))
  | _ => none

private def loadBody : Command.CommandElabM Program := do
  let some p := load (← Command.liftTermElabM do readValue (← Term.elabTerm (mkIdent `Extracted.body) none)) | throwError "the body does not decode"
  return p

/-- States and proves `unreached<offset>` for the offsets that no run from these starts gets to. -/
private def never (p : Program) (method fuel : TSyntax `num) (starts : List (List Value × World)) (each : Bool) (offsets : Array (TSyntax `num)) :
    Command.CommandElabM Unit := do
  let mut left := offsets.toList
  for (args, w) in starts do
    if left.isEmpty then break
    let some frame := enter p p.image.entry args | continue
    let (_, seen) := (visit p method.getNat fuel.getNat frame w).run []
    left := left.filter fun o => !seen.contains o.getNat
  unless left.isEmpty do Command.liftTermElabM do loadOnce (mkConst ((← getCurrNamespace) ++ `Extracted.body)) p
  for offset in left do
    let name := mkIdent (.mkSimple s!"unreached{offset.getNat}")
    let proof ← if each then `(tactic| sel_unreached_cases $fuel) else `(tactic| sel_unreached $fuel)
    Command.elabCommand (← `(theorem $name : NeverReached $(mkIdent `contract) $(mkIdent `Extracted.body) $method $offset := by $proof:tactic))

/-- `sel_never method fuel "inputs" offsets` states and proves `unreached<offset>` for the offsets that no run with these inputs gets to. The
    inputs are separated by `;`, their arguments by a space. -/
elab "sel_never " method:num ppSpace fuel:num ppSpace inputs:str each:(&" cases")? " [" offsets:num,* "]" : command => do
  let p ← loadBody
  let kinds := ((p.image.method p.image.entry).map (·.params)).getD []
  let read := (inputs.getString.splitOn ";").map fun input => (kinds.zip ((input.splitOn " ").filter (· ≠ ""))).mapM fun (k, word) => argument k word
  never p method fuel ((read.takeWhile (·.isSome)).reduceOption.map (·, ⟨[], fun _ => .ref none, .base⟩)) each.isSome offsets.getElems

/-- The same for a method that needs objects (issue 166): `starts` is a `List Start`. A start whose arguments do not fit is passed over. -/
elab "sel_never " method:num ppSpace fuel:num " from " starts:term:max each:(&" cases")? " [" offsets:num,* "]" : command => do
  let p ← loadBody
  let starts : List Start ← Command.liftTermElabM do
    let starts ← Term.elabTermEnsuringType starts (← mkAppM ``List #[mkConst ``Start])
    Term.synthesizeSyntheticMVarsNoPostponing
    readValue (← instantiateMVars starts)
  never p method fuel (starts.map fun s => (s.args, s.world p.image)) each.isSome offsets.getElems

end Selvage.Program
