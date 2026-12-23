/-!
# Contract representation version 1 (LS-12, LS-17)

Typed contract nodes as data and their meaning. The C# side (`Selvage.Frontend.Ir`)
produces the same nodes from resolved Roslyn operations; `spec/contract-ir-v1.md`
describes typing rules and meaning in prose.

Machine values carry their width (`BitVec 32`, `BitVec 64`). Arithmetic and comparisons
compute via the explicit projection `BitVec.toInt` onto mathematical integers:

* `checked` yields the error state `Err.overflow` for a result outside the value
  range;
* without `checked` the computation is modulo 2^width and interpreted as signed;
* `and` and `or` evaluate the right operand only if the left one does not decide;
* `cond` evaluates exactly one branch.

Parameters are bound by their position. A wrong index or type yields
`Err.illTyped`, never a substitute value. This module imports nothing but the core.
-/

namespace Selvage

/-- Scalar types of the first profile. -/
inductive Ty where
  | bool
  | int32
  | int64
  deriving DecidableEq, Repr, Inhabited

/-- A machine value with its width. -/
inductive Val where
  | bool (value : Bool)
  | int32 (bits : BitVec 32)
  | int64 (bits : BitVec 64)
  deriving DecidableEq, Repr, Inhabited

/-- The type of a value. -/
@[simp] def Val.ty : Val → Ty
  | .bool _ => .bool
  | .int32 _ => .int32
  | .int64 _ => .int64

inductive Op1 where
  | not
  | neg
  deriving DecidableEq, Repr

inductive Op2 where
  | add
  | sub
  | mul
  | eq
  | ne
  | lt
  | le
  | gt
  | ge
  | and
  | or
  deriving DecidableEq, Repr

/-- A contract node. `checked` only has meaning for `neg`, `add`, `sub` and `mul`. -/
inductive Expr where
  | const (value : Val)
  | param (index : Nat) (ty : Ty)
  | result (ty : Ty)
  | unary (op : Op1) (checked : Bool) (operand : Expr)
  | binary (op : Op2) (checked : Bool) (left right : Expr)
  | cond (condition whenTrue whenFalse : Expr)
  | widen (operand : Expr)
  deriving Repr, Inhabited

/-- Error states of evaluation. -/
inductive Err where
  /-- A checked overflow (`checked`). -/
  | overflow
  /-- Wrong index, wrong type or an operator on unsuitable operands. -/
  | illTyped
  deriving DecidableEq, Repr

/-- Bring an exact 32-bit result into the value range. -/
def fit32 (checked : Bool) (exact : Int) : Except Err Val :=
  if -2 ^ 31 ≤ exact ∧ exact < 2 ^ 31 then .ok (.int32 (BitVec.ofInt 32 exact))
  else if checked then .error .overflow
  else .ok (.int32 (BitVec.ofInt 32 exact))

/-- Bring an exact 64-bit result into the value range. -/
def fit64 (checked : Bool) (exact : Int) : Except Err Val :=
  if -2 ^ 63 ≤ exact ∧ exact < 2 ^ 63 then .ok (.int64 (BitVec.ofInt 64 exact))
  else if checked then .error .overflow
  else .ok (.int64 (BitVec.ofInt 64 exact))

/-- Unary operators on evaluated operands. -/
def unop (op : Op1) (checked : Bool) : Val → Except Err Val
  | .bool b => match op with
    | .not => .ok (.bool (!b))
    | .neg => .error .illTyped
  | .int32 a => match op with
    | .neg => fit32 checked (-a.toInt)
    | .not => .error .illTyped
  | .int64 a => match op with
    | .neg => fit64 checked (-a.toInt)
    | .not => .error .illTyped

/-- Strict binary operators on evaluated operands. `and` and `or` are handled by `eval`. -/
def binop (op : Op2) (checked : Bool) : Val → Val → Except Err Val
  | .int64 a, .int64 b => match op with
    | .add => fit64 checked (a.toInt + b.toInt)
    | .sub => fit64 checked (a.toInt - b.toInt)
    | .mul => fit64 checked (a.toInt * b.toInt)
    | .eq => .ok (.bool (decide (a.toInt = b.toInt)))
    | .ne => .ok (.bool (decide (a.toInt ≠ b.toInt)))
    | .lt => .ok (.bool (decide (a.toInt < b.toInt)))
    | .le => .ok (.bool (decide (a.toInt ≤ b.toInt)))
    | .gt => .ok (.bool (decide (a.toInt > b.toInt)))
    | .ge => .ok (.bool (decide (a.toInt ≥ b.toInt)))
    | .and | .or => .error .illTyped
  | .int32 a, .int32 b => match op with
    | .add => fit32 checked (a.toInt + b.toInt)
    | .sub => fit32 checked (a.toInt - b.toInt)
    | .mul => fit32 checked (a.toInt * b.toInt)
    | .eq => .ok (.bool (decide (a.toInt = b.toInt)))
    | .ne => .ok (.bool (decide (a.toInt ≠ b.toInt)))
    | .lt => .ok (.bool (decide (a.toInt < b.toInt)))
    | .le => .ok (.bool (decide (a.toInt ≤ b.toInt)))
    | .gt => .ok (.bool (decide (a.toInt > b.toInt)))
    | .ge => .ok (.bool (decide (a.toInt ≥ b.toInt)))
    | .and | .or => .error .illTyped
  | .bool a, .bool b => match op with
    | .eq => .ok (.bool (a == b))
    | .ne => .ok (.bool (a != b))
    | _ => .error .illTyped
  | _, _ => .error .illTyped

/-- Meaning of a contract node. `result` is not bound in the precondition. -/
def eval (params : List Val) (result : Option Val) : Expr → Except Err Val
  | .const value => .ok value
  | .param index ty =>
    match params[index]? with
    | some value => if value.ty = ty then .ok value else .error .illTyped
    | none => .error .illTyped
  | .result ty =>
    match result with
    | some value => if value.ty = ty then .ok value else .error .illTyped
    | none => .error .illTyped
  | .widen operand =>
    match eval params result operand with
    | .ok (.int32 a) => .ok (.int64 (BitVec.ofInt 64 a.toInt))
    | .ok _ => .error .illTyped
    | .error e => .error e
  | .unary op checked operand =>
    match eval params result operand with
    | .ok value => unop op checked value
    | .error e => .error e
  | .cond condition whenTrue whenFalse =>
    match eval params result condition with
    | .ok (.bool true) => eval params result whenTrue
    | .ok (.bool false) => eval params result whenFalse
    | .ok _ => .error .illTyped
    | .error e => .error e
  | .binary .and _ left right =>
    match eval params result left with
    | .ok (.bool false) => .ok (.bool false)
    | .ok (.bool true) =>
      match eval params result right with
      | .ok (.bool b) => .ok (.bool b)
      | .ok _ => .error .illTyped
      | .error e => .error e
    | .ok _ => .error .illTyped
    | .error e => .error e
  | .binary .or _ left right =>
    match eval params result left with
    | .ok (.bool true) => .ok (.bool true)
    | .ok (.bool false) =>
      match eval params result right with
      | .ok (.bool b) => .ok (.bool b)
      | .ok _ => .error .illTyped
      | .error e => .error e
    | .ok _ => .error .illTyped
    | .error e => .error e
  | .binary op checked left right =>
    match eval params result left with
    | .ok a =>
      match eval params result right with
      | .ok b => binop op checked a b
      | .error e => .error e
    | .error e => .error e

/-- A predicate holds exactly when it evaluates to `true` without error. -/
def Holds (params : List Val) (result : Option Val) (predicate : Expr) : Prop :=
  eval params result predicate = .ok (.bool true)

/-- Decidable equality on evaluation results, for `decide` on concrete cases. -/
instance : DecidableEq (Except Err Val) := fun a b =>
  match a, b with
  | .ok x, .ok y => if h : x = y then isTrue (by rw [h]) else isFalse (by intro e; cases e; exact h rfl)
  | .error x, .error y => if h : x = y then isTrue (by rw [h]) else isFalse (by intro e; cases e; exact h rfl)
  | .ok _, .error _ => isFalse (by intro e; cases e)
  | .error _, .ok _ => isFalse (by intro e; cases e)

instance (params : List Val) (result : Option Val) (predicate : Expr) :
    Decidable (Holds params result predicate) := by
  unfold Holds; infer_instance

/-- A contract: signature, precondition and postcondition. -/
structure Contract where
  params : List Ty
  returns : Ty
  requires : Expr
  ensures : Expr
  deriving Repr

end Selvage
