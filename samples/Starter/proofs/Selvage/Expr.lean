import Selvage.Decimal

/-!
# Contract representation version 1 (LS-12, LS-17)

Typed contract nodes as data and their meaning. The C# side (`Selvage.Frontend.Ir`)
produces the same nodes from resolved Roslyn operations; `spec/contract-ir-v1.md`
describes typing rules and meaning in prose.

Integer values carry their width (`BitVec 32`, `BitVec 64`). Integer arithmetic and comparisons
compute via the explicit projection `BitVec.toInt` onto mathematical integers:

  (`BitVec.toNat` for the unsigned types);
* `checked` yields the error state `Err.overflow` for a result outside the value
  range;
* without `checked` the computation is modulo 2^width, in the range of the type;
* division truncates toward zero, as in C#; a divisor of zero and the quotient that does not fit are errors, for the remainder too;
* `and` and `or` evaluate the right operand only if the left one does not decide;
* `cond` evaluates exactly one branch.

The internal program model also reads IEEE bit patterns for comparisons, sign changes and NaN checks.
Parameters are bound by their position. A wrong index or type yields
`Err.illTyped`, never a substitute value. This module imports nothing but the core.
-/

namespace Selvage

/-- Scalar types of the first profile. -/
inductive Ty where
  | bool
  | int32
  | int64
  | uint32
  | uint64
  /-- `System.Numerics.BigInteger` (ADR-36). -/
  | big
  | single
  | double
  deriving DecidableEq, Repr, Inhabited

/-- A machine value with its width. -/
inductive Val where
  | bool (value : Bool)
  | int32 (bits : BitVec 32)
  | int64 (bits : BitVec 64)
  | uint32 (bits : BitVec 32)
  | uint64 (bits : BitVec 64)
  /-- An integer without a width. -/
  | big (value : Int)
  | single (bits : UInt32)
  | double (bits : UInt64)
  deriving DecidableEq, Repr, Inhabited

/-- The type of a value. -/
@[simp] def Val.ty : Val → Ty
  | .bool _ => .bool
  | .int32 _ => .int32
  | .int64 _ => .int64
  | .uint32 _ => .uint32
  | .uint64 _ => .uint64
  | .big _ => .big
  | .single _ => .single
  | .double _ => .double

inductive Op1 where
  | not
  | neg
  | isNaN
  /-- An exact sum in units of `10^-28` brought to a `decimal` (ADR-48), or `overflow` where there is none. -/
  | round
  deriving DecidableEq, Repr

inductive Op2 where
  | add
  | sub
  | mul
  | div
  | rem
  | bitAnd
  | bitOr
  | bitXor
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
  /-- The same number in a wider type: to `int64`, and with `widenUn` from `uint32` to `uint64`. -/
  | widen (operand : Expr)
  | widenUn (operand : Expr)
  /-- The same number as a `BigInteger`, from `int32` and `int64`. -/
  | widenBig (operand : Expr)
  deriving Repr, Inhabited

/-- Error states of evaluation. -/
inductive Err where
  /-- A checked overflow (`checked`). -/
  | overflow
  /-- Wrong index, wrong type or an operator on unsuitable operands. -/
  | illTyped
  /-- A divisor of zero. -/
  | divideByZero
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

/-- As `fit32`, for `uint`. -/
def fitU32 (checked : Bool) (exact : Int) : Except Err Val :=
  if 0 ≤ exact ∧ exact < 2 ^ 32 then .ok (.uint32 (BitVec.ofInt 32 exact))
  else if checked then .error .overflow
  else .ok (.uint32 (BitVec.ofInt 32 exact))

/-- As `fit64`, for `ulong`. -/
def fitU64 (checked : Bool) (exact : Int) : Except Err Val :=
  if 0 ≤ exact ∧ exact < 2 ^ 64 then .ok (.uint64 (BitVec.ofInt 64 exact))
  else if checked then .error .overflow
  else .ok (.uint64 (BitVec.ofInt 64 exact))

/-- Unary operators on evaluated operands. C# has no negation of an unsigned value. -/
def unop (op : Op1) (checked : Bool) : Val → Except Err Val
  | .bool b => match op with
    | .not => .ok (.bool (!b))
    | .neg | .isNaN | .round => .error .illTyped
  | .int32 a => match op with
    | .neg => fit32 checked (-a.toInt)
    | .not | .isNaN | .round => .error .illTyped
  | .int64 a => match op with
    | .neg => fit64 checked (-a.toInt)
    | .not | .isNaN | .round => .error .illTyped
  | .single a => match op with
    | .neg => .ok (.single (a ^^^ 0x80000000))
    | .isNaN => .ok (.bool (Float32.Model.ofBits a).isNaN)
    | .not | .round => .error .illTyped
  | .double a => match op with
    | .neg => .ok (.double (a ^^^ 0x8000000000000000))
    | .isNaN => .ok (.bool (Float.Model.ofBits a).isNaN)
    | .not | .round => .error .illTyped
  | .uint32 _ | .uint64 _ => .error .illTyped
  | .big a => match op with
    | .neg => .ok (.big (-a))
    | .round => match Dec.round? a with
      | some n => .ok (.big n)
      | none => .error .overflow
    | .not | .isNaN => .error .illTyped

/-- Bitwise operations on numbers in two's complement. 65 bits hold every signed and every unsigned 64-bit number, so the result is the
    one of the narrower type. -/
def bitAnd (a b : Int) : Int := (BitVec.ofInt 65 a &&& BitVec.ofInt 65 b).toInt
def bitOr (a b : Int) : Int := (BitVec.ofInt 65 a ||| BitVec.ofInt 65 b).toInt
def bitXor (a b : Int) : Int := (BitVec.ofInt 65 a ^^^ BitVec.ofInt 65 b).toInt

/-- Operators on two numbers of one type; `fit` brings an exact result into it. -/
def numeric (op : Op2) (checked : Bool) (fit : Bool → Int → Except Err Val) (a b : Int) : Except Err Val :=
  match op with
  | .add => fit checked (a + b)
  | .sub => fit checked (a - b)
  | .mul => fit checked (a * b)
  | .div => if b = 0 then .error .divideByZero else fit true (a.tdiv b)
  | .rem => if b = 0 then .error .divideByZero else match fit true (a.tdiv b) with
    | .ok _ => fit true (a.tmod b)
    | .error e => .error e
  | .bitAnd => fit true (Selvage.bitAnd a b)
  | .bitOr => fit true (Selvage.bitOr a b)
  | .bitXor => fit true (Selvage.bitXor a b)
  | .eq => .ok (.bool (decide (a = b)))
  | .ne => .ok (.bool (decide (a ≠ b)))
  | .lt => .ok (.bool (decide (a < b)))
  | .le => .ok (.bool (decide (a ≤ b)))
  | .gt => .ok (.bool (decide (a > b)))
  | .ge => .ok (.bool (decide (a ≥ b)))
  | .and | .or => .error .illTyped

/-- Operators on two integers without a width: there is no overflow, and `checked` has no meaning. Division and bitwise operations are outside the
    profile (ADR-36). -/
def bigOp (op : Op2) (a b : Int) : Except Err Val :=
  match op with
  | .div | .rem | .bitAnd | .bitOr | .bitXor => .error .illTyped
  | op => numeric op false (fun _ n => .ok (.big n)) a b

/-- Ordered relations use the IEEE comparison directly. Negating a strict
    comparison would give the wrong answer for NaN (issue 351). -/
def floatOp (op : Op2) (a b : Float.Model.UnpackedFloat) : Except Err Val :=
  match op with
  | .eq => .ok (.bool (a.beq b))
  | .ne => .ok (.bool (!a.beq b))
  | .lt => .ok (.bool (a.lt b))
  | .le => .ok (.bool (a.le b))
  | .gt => .ok (.bool (b.lt a))
  | .ge => .ok (.bool (b.le a))
  | _ => .error .illTyped

/-- Strict binary operators on evaluated operands. `and` and `or` are handled by `eval`. -/
def binop (op : Op2) (checked : Bool) : Val → Val → Except Err Val
  | .int64 a, .int64 b => numeric op checked fit64 a.toInt b.toInt
  | .int32 a, .int32 b => numeric op checked fit32 a.toInt b.toInt
  | .uint64 a, .uint64 b => numeric op checked fitU64 a.toNat b.toNat
  | .uint32 a, .uint32 b => numeric op checked fitU32 a.toNat b.toNat
  | .big a, .big b => bigOp op a b
  | .single a, .single b => floatOp op (Float32.Model.ofBits a).unpack (Float32.Model.ofBits b).unpack
  | .double a, .double b => floatOp op (Float.Model.ofBits a).unpack (Float.Model.ofBits b).unpack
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
    | .ok (.uint32 a) => .ok (.int64 (BitVec.ofInt 64 a.toNat))
    | .ok _ => .error .illTyped
    | .error e => .error e
  | .widenUn operand =>
    match eval params result operand with
    | .ok (.uint32 a) => .ok (.uint64 (BitVec.ofInt 64 a.toNat))
    | .ok _ => .error .illTyped
    | .error e => .error e
  | .widenBig operand =>
    match eval params result operand with
    | .ok (.int32 a) => .ok (.big a.toInt)
    | .ok (.int64 a) => .ok (.big a.toInt)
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
