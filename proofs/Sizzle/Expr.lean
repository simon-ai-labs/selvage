/-!
# Vertragsdarstellung Version 1 (LS-12, LS-17)

Getypte Vertragsknoten als Daten und ihre Bedeutung. Die C#-Seite (`Sizzle.Frontend.Ir`)
erzeugt dieselben Knoten aus aufgeloesten Roslyn-Operationen; `spec/contract-ir-v1.md`
beschreibt Typregeln und Bedeutung in Prosa.

Maschinenwerte tragen ihre Breite (`BitVec 32`, `BitVec 64`). Arithmetik und Vergleiche
rechnen ueber die explizite Projektion `BitVec.toInt` auf mathematische ganze Zahlen:

* `checked` liefert bei einem Ergebnis ausserhalb des Wertebereichs den Fehlerzustand
  `Err.overflow`;
* ohne `checked` wird modulo 2^Breite gerechnet und vorzeichenbehaftet gedeutet;
* `and` und `or` werten den rechten Operanden nur aus, wenn der linke nicht entscheidet;
* `cond` wertet genau einen Zweig aus.

Parameter sind ueber ihre Position gebunden. Ein falscher Index oder Typ ergibt
`Err.illTyped`, niemals einen Ersatzwert. Dieses Modul importiert nichts ausser dem Kern.
-/

namespace Sizzle

/-- Skalare Typen des ersten Profils. -/
inductive Ty where
  | bool
  | int32
  | int64
  deriving DecidableEq, Repr, Inhabited

/-- Ein Maschinenwert mit seiner Breite. -/
inductive Val where
  | bool (value : Bool)
  | int32 (bits : BitVec 32)
  | int64 (bits : BitVec 64)
  deriving DecidableEq, Repr, Inhabited

/-- Der Typ eines Wertes. -/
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
  | eq
  | ne
  | lt
  | le
  | gt
  | ge
  | and
  | or
  deriving DecidableEq, Repr

/-- Ein Vertragsknoten. `checked` hat nur bei `neg`, `add` und `sub` Bedeutung. -/
inductive Expr where
  | const (value : Val)
  | param (index : Nat) (ty : Ty)
  | result (ty : Ty)
  | unary (op : Op1) (checked : Bool) (operand : Expr)
  | binary (op : Op2) (checked : Bool) (left right : Expr)
  | cond (condition whenTrue whenFalse : Expr)
  | widen (operand : Expr)
  deriving Repr, Inhabited

/-- Fehlerzustaende der Auswertung. -/
inductive Err where
  /-- Ein gepruefter Ueberlauf (`checked`). -/
  | overflow
  /-- Falscher Index, falscher Typ oder ein Operator auf unpassenden Operanden. -/
  | illTyped
  deriving DecidableEq, Repr

/-- Ein exaktes 32-Bit-Ergebnis in den Wertebereich bringen. -/
def fit32 (checked : Bool) (exact : Int) : Except Err Val :=
  if -2 ^ 31 ≤ exact ∧ exact < 2 ^ 31 then .ok (.int32 (BitVec.ofInt 32 exact))
  else if checked then .error .overflow
  else .ok (.int32 (BitVec.ofInt 32 exact))

/-- Ein exaktes 64-Bit-Ergebnis in den Wertebereich bringen. -/
def fit64 (checked : Bool) (exact : Int) : Except Err Val :=
  if -2 ^ 63 ≤ exact ∧ exact < 2 ^ 63 then .ok (.int64 (BitVec.ofInt 64 exact))
  else if checked then .error .overflow
  else .ok (.int64 (BitVec.ofInt 64 exact))

/-- Unaere Operatoren auf ausgewerteten Operanden. -/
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

/-- Strikte binaere Operatoren auf ausgewerteten Operanden. `and` und `or` behandelt `eval`. -/
def binop (op : Op2) (checked : Bool) : Val → Val → Except Err Val
  | .int64 a, .int64 b => match op with
    | .add => fit64 checked (a.toInt + b.toInt)
    | .sub => fit64 checked (a.toInt - b.toInt)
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

/-- Bedeutung eines Vertragsknotens. `result` ist in der Vorbedingung nicht gebunden. -/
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

/-- Ein Praedikat gilt genau dann, wenn es fehlerfrei zu `true` auswertet. -/
def Holds (params : List Val) (result : Option Val) (predicate : Expr) : Prop :=
  eval params result predicate = .ok (.bool true)

/-- Entscheidbare Gleichheit auf Auswertungsergebnissen, fuer `decide` auf konkreten Faellen. -/
instance : DecidableEq (Except Err Val) := fun a b =>
  match a, b with
  | .ok x, .ok y => if h : x = y then isTrue (by rw [h]) else isFalse (by intro e; cases e; exact h rfl)
  | .error x, .error y => if h : x = y then isTrue (by rw [h]) else isFalse (by intro e; cases e; exact h rfl)
  | .ok _, .error _ => isFalse (by intro e; cases e)
  | .error _, .ok _ => isFalse (by intro e; cases e)

instance (params : List Val) (result : Option Val) (predicate : Expr) :
    Decidable (Holds params result predicate) := by
  unfold Holds; infer_instance

/-- Ein Vertrag: Signatur, Vorbedingung und Nachbedingung. -/
structure Contract where
  params : List Ty
  returns : Ty
  requires : Expr
  ensures : Expr
  deriving Repr

end Sizzle
