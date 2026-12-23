import Selvage.Program.Conditions

/-!
# The standard proof about a program (ADR-05)

`sel_program n` proves `Contract.Obligation` for an image. It runs `conditions` and lets the
kernel check that the result is what that function yields. What is left is linear
integer arithmetic for `omega`. `n` bounds the number of instructions on one path. There is no search and no other strategy: a statement
`omega` does not decide stays as an open goal.
-/

namespace Selvage.Program
open Lean Meta Elab Tactic

theorem obligation' {c : Contract} {body : Image} {p : Program} {fuel : Nat} {vc : VC} (hload : load body = some p)
    (hvalid : p.valid = true)
    (htypes : (body.method body.entry).any (fun m => m.params == c.params && m.returns == c.returns) = true)
    (hvc : conditions c p fuel = vc) (h : ∀ E, vc.holds E) : c.Obligation body :=
  obligation p fuel hload hvalid htypes fun _ _ _ => hvc ▸ h _

section
variable (E : Env)
theorem int_lit (n : Int) : E.int (.lit n) = n := by simp only [Env.int]
theorem int_add (a b : Term) : E.int (.add a b) = E.int a + E.int b := by simp only [Env.int]
theorem int_sub (a b : Term) : E.int (.sub a b) = E.int a - E.int b := by simp only [Env.int]
theorem int_mul (a b : Term) : E.int (.mul a b) = E.int a * E.int b := by simp only [Env.int]
theorem int_wrap32 (a : Term) : E.int (.wrap32 a) = (E.int a + 2147483648) % 4294967296 - 2147483648 := by simp only [Env.int]
theorem int_wrap64 (a : Term) : E.int (.wrap64 a) = (E.int a + 9223372036854775808) % 18446744073709551616 - 9223372036854775808 := by
  simp only [Env.int]
theorem int_uns32 (a : Term) : E.int (.uns32 a) = E.int a % 4294967296 := by simp only [Env.int]
theorem int_uns64 (a : Term) : E.int (.uns64 a) = E.int a % 18446744073709551616 := by simp only [Env.int]
open Classical in
theorem int_flag (p : Term) : E.int (.flag p) = if E.prop p then 1 else 0 := by simp only [Env.int]
open Classical in
theorem int_ite (p a b : Term) : E.int (.ite p a b) = if E.prop p then E.int a else E.int b := by simp only [Env.int]
end

/-- What is left of `Env.int` after unfolding is an unknown: an argument, a field, an address, or a place that does not exist
    and whose value does not matter. -/
private def isAtom (e : Lean.Expr) : Bool := e.isAppOfArity ``Env.int 2

/-- Replaces every unknown by a variable, so that `omega` compares names and not terms. -/
elab "sel_unknowns" : tactic => withMainContext do
  let goal ← getMainGoal
  let target ← instantiateMVars (← goal.getType)
  let mut atoms : Array Lean.Expr := #[]
  let mut seen : ExprSet := {}
  let found ← IO.mkRef (#[] : Array Lean.Expr)
  let _ ← Meta.transform target (pre := fun e => do
    if isAtom e then found.modify (·.push e); return .done e else return .continue)
  for e in ← found.get do
    unless seen.contains e do
      seen := seen.insert e
      atoms := atoms.push e
  let (_, goal) ← goal.generalize (atoms.map fun e => { expr := e, xName? := some `x })
  replaceMainGoal [goal]

/-! ## Reading a rule

`conditions` runs in the tactic, so the contract and the image have to be there as values. They are read out of
their terms constructor by constructor. A mistake here cannot prove anything: the kernel evaluates
`conditions` on the terms themselves and compares. -/

/-- A term in normal form: a number, or a constructor with its fields. -/
inductive Data where
  | nat (n : Nat)
  | node (name : Name) (fields : List Data)

partial def readData (e : Lean.Expr) : MetaM Data := do
  let e ← ofExceptKernelException (Kernel.whnf (← getEnv) (← getLCtx) e)
  if let .lit (.natVal n) := e then return .nat n
  let some name := e.getAppFn.constName? | throwError "not a closed term: {e}"
  let .ctorInfo info ← getConstInfo name | throwError "not a constructor: {e}"
  let fields := e.getAppArgs.toList.drop info.numParams
  match name, fields with
  | ``Nat.zero, _ => return .nat 0
  | ``Nat.succ, [n] => match ← readData n with
    | .nat n => return .nat (n + 1)
    | _ => throwError "not a number: {e}"
  | ``BitVec.ofFin, [n] => readData n
  | ``Fin.mk, n :: _ => readData n
  | _, _ => return .node name (← fields.mapM readData)

class FromData (α : Type) where
  get : Data → Option α
export FromData (get)

instance : FromData Nat := ⟨fun | .nat n => some n | _ => none⟩
instance {n : Nat} : FromData (BitVec n) := ⟨fun | .nat b => some (BitVec.ofNat n b) | _ => none⟩
instance : FromData Bool := ⟨fun | .node ``Bool.true _ => some true | .node ``Bool.false _ => some false | _ => none⟩
instance {α : Type} [FromData α] : FromData (Option α) := ⟨fun
  | .node ``Option.none _ => some none
  | .node ``Option.some [v] => (get v).map some
  | _ => none⟩
instance {α β : Type} [FromData α] [FromData β] : FromData (α × β) := ⟨fun
  | .node ``Prod.mk [a, b] => return (← get a, ← get b)
  | _ => none⟩
partial def getList {α : Type} [FromData α] : Data → Option (List α)
  | .node ``List.nil _ => some []
  | .node ``List.cons [v, vs] => return (← get v) :: (← getList vs)
  | _ => none
instance {α : Type} [FromData α] : FromData (List α) := ⟨getList⟩

instance : FromData Kind := ⟨fun
  | .node ``Kind.bool _ => some .bool
  | .node ``Kind.int32 _ => some .int32
  | .node ``Kind.int64 _ => some .int64
  | .node ``Kind.ref [c] => (get c).map .ref
  | .node ``Kind.other _ => some .other
  | _ => none⟩
instance : FromData Field := ⟨fun
  | .node ``Field.mk [t, o, k] => return ⟨← get t, ← get o, ← get k⟩
  | _ => none⟩
instance : FromData Class := ⟨fun
  | .node ``Class.mk [t, b, s] => return ⟨← get t, ← get b, ← get s⟩
  | _ => none⟩
instance : FromData Method := ⟨fun
  | .node ``Method.mk [t, o, s, v, p, r, lt, l, b] =>
    return ⟨← get t, ← get o, ← get s, ← get v, ← get p, ← get r, ← get lt, ← get l, ← get b⟩
  | _ => none⟩
instance : FromData External := ⟨fun
  | .node ``External.objectInit _ => some .objectInit
  | .node ``External.delegateNew _ => some .delegateNew
  | .node ``External.delegateInvoke [p, r] => return .delegateInvoke (← get p) (← get r)
  | .node ``External.opaque [p, r] => return .opaque (← get p) (← get r)
  | _ => none⟩
instance : FromData Static := ⟨fun
  | .node ``Static.cache [m, b] => return .cache (← get m) (← get b)
  | .node ``Static.instance [c] => return .instance (← get c)
  | _ => none⟩
instance : FromData Image := ⟨fun
  | .node ``Image.mk [e, m, x, f, c, o, s] => return ⟨← get e, ← get m, ← get x, ← get f, ← get c, ← get o, ← get s⟩
  | _ => none⟩

instance : FromData Ty := ⟨fun
  | .node ``Ty.bool _ => some .bool
  | .node ``Ty.int32 _ => some .int32
  | .node ``Ty.int64 _ => some .int64
  | _ => none⟩
instance : FromData Val := ⟨fun
  | .node ``Val.bool [b] => (get b).map .bool
  | .node ``Val.int32 [b] => (get b).map .int32
  | .node ``Val.int64 [b] => (get b).map .int64
  | _ => none⟩
instance : FromData Op1 := ⟨fun
  | .node ``Op1.not _ => some .not
  | .node ``Op1.neg _ => some .neg
  | _ => none⟩
instance : FromData Op2 := ⟨fun
  | .node n _ => [(``Op2.add, Op2.add), (``Op2.sub, .sub), (``Op2.mul, .mul), (``Op2.eq, .eq), (``Op2.ne, .ne), (``Op2.lt, .lt), (``Op2.le, .le),
      (``Op2.gt, .gt), (``Op2.ge, .ge), (``Op2.and, .and), (``Op2.or, .or)].lookup n
  | _ => none⟩
partial def getExpr : Data → Option Selvage.Expr
  | .node ``Selvage.Expr.const [v] => return .const (← get v)
  | .node ``Selvage.Expr.param [i, t] => return .param (← get i) (← get t)
  | .node ``Selvage.Expr.result [t] => return .result (← get t)
  | .node ``Selvage.Expr.unary [o, c, a] => return .unary (← get o) (← get c) (← getExpr a)
  | .node ``Selvage.Expr.binary [o, c, a, b] => return .binary (← get o) (← get c) (← getExpr a) (← getExpr b)
  | .node ``Selvage.Expr.cond [c, a, b] => return .cond (← getExpr c) (← getExpr a) (← getExpr b)
  | .node ``Selvage.Expr.widen [a] => return .widen (← getExpr a)
  | _ => none
instance : FromData Selvage.Expr := ⟨getExpr⟩
instance : FromData Root := ⟨fun
  | .node ``Root.arg [i] => (get i).map .arg
  | .node ``Root.result _ => some .result
  | _ => none⟩
instance : FromData Place := ⟨fun
  | .node ``Place.mk [r, f, o] => return ⟨← get r, ← get f, ← get o⟩
  | _ => none⟩
instance : FromData Observation := ⟨fun
  | .node ``Observation.value [p, t] => return .value (← get p) (← get t)
  | .node ``Observation.isNull [p] => return .isNull (← get p)
  | .node ``Observation.same [p, q] => return .same (← get p) (← get q)
  | _ => none⟩
instance : FromData Contract := ⟨fun
  | .node ``Contract.mk [p, r, o, q, e] => return ⟨← get p, ← get r, ← get o, ← get q, ← get e⟩
  | _ => none⟩

private def readValue {α : Type} [FromData α] (e : Lean.Expr) : MetaM α := do
  match get (← readData e) with
  | some v => return v
  | none => throwError "unexpected term: {e}"

instance {n : Nat} : ToExpr (BitVec n) where
  toExpr b := mkApp2 (mkConst ``BitVec.ofNat) (toExpr n) (toExpr b.toNat)
  toTypeExpr := mkApp (mkConst ``BitVec) (toExpr n)

deriving instance ToExpr for Cil.BinOp
deriving instance ToExpr for Cil.Cond
deriving instance ToExpr for Cil.Instr
deriving instance ToExpr for Kind
deriving instance ToExpr for UCond
deriving instance ToExpr for Instr
deriving instance ToExpr for Field
deriving instance ToExpr for Class
deriving instance ToExpr for Method
deriving instance ToExpr for External
deriving instance ToExpr for Static
deriving instance ToExpr for Image
deriving instance ToExpr for Code
deriving instance ToExpr for Program

/-- `rfl` for a closed equation, left to the kernel. -/
private def byKernel (statement value : Lean.Expr) : MetaM Lean.Expr := do
  mkExpectedTypeHint (← mkEqRefl value) statement

elab "sel_conditions " fuel:num : tactic => withMainContext do
  let goal ← getMainGoal
  let target ← whnfR (← instantiateMVars (← goal.getType))
  let some (contract, body) := target.app2? ``Contract.Obligation | throwError "not a rule about a program"
  let rule : Contract ← readValue contract
  let image : Image ← readValue body
  let some decoded := load image | throwError "the body does not decode"
  let loaded ← mkAppM ``load #[body]
  let program := toExpr decoded
  let conds ← mkAppM ``conditions #[contract, program, mkRawNatLit fuel.getNat]
  let vc := toExpr (conditions rule decoded fuel.getNat)
  let hload ← byKernel (← mkEq loaded (← mkAppM ``Option.some #[program])) (← mkAppM ``Option.some #[program])
  let hvc ← byKernel (← mkEq conds vc) vc
  let proof ← mkAppOptM ``obligation' #[contract, body, program, mkRawNatLit fuel.getNat, vc, hload]
  let (args, _, _) ← forallMetaTelescope (← inferType proof)
  let [valid, types, conditions, rest] := args.toList | throwError "unexpected statement"
  conditions.mvarId!.assign hvc
  goal.assign (mkAppN proof args)
  replaceMainGoal [valid.mvarId!, types.mvarId!, rest.mvarId!]

/-- One path after the other. -/
macro "sel_paths" : tactic => `(tactic|
  repeat' first
    | intro _
    | apply And.intro)

macro "sel_program " fuel:num : tactic => `(tactic| (
  sel_conditions $fuel
  · decide +kernel
  · decide +kernel
  · intro E
    simp only [VC.holds, Env.prop, int_lit, int_add, int_sub, int_mul, int_wrap32, int_wrap64, int_uns32, int_uns64, int_flag, int_ite,
      true_iff, iff_true, false_iff, iff_false, not_true_eq_false, not_false_eq_true, true_and, and_true, false_and, and_false,
      true_or, or_true, false_or, or_false, true_implies, false_implies, implies_true, ite_true, ite_false]
    try sel_unknowns
    sel_paths
    all_goals try omega))

end Selvage.Program
