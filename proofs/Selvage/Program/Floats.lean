import Selvage.Program.Model

/-!
# Comparisons of the two IEEE formats (issue 361)

Use Lean's unpacked comparison directly. Its five ordered groups are negative infinity,
negative finite, zero, positive finite and positive infinity. Within the negative group
the exponent and significand are ordered in reverse. NaN is excluded before using the order.
-/
namespace Selvage.Program.Floats
open Float.Model
attribute [local instance] lexOrd

private def group : UnpackedFloat → Nat
  | .infinity .negative => 0
  | .finite .negative .. => 1
  | .zero _ => 2
  | .finite .positive .. => 3
  | .infinity .positive => 4
  | .notANumber => 5

private def negative : UnpackedFloat → Int × Nat
  | .finite .negative m e _ => (e, m)
  | _ => (0, 0)

private def positive : UnpackedFloat → Int × Nat
  | .finite .positive m e _ => (e, m)
  | _ => (0, 0)

private abbrev cmp := compareLex (compareOn group)
  (compareLex (fun a b => compareOn negative b a) (compareOn positive))

private instance : Std.TransCmp cmp := by
  unfold cmp
  infer_instance

private theorem comparison (a b : UnpackedFloat) :
    a.compare b = if a.isNaN || b.isNaN then none else some (cmp a b) := by
  rcases a with s | _ | s | ⟨s, m, e, p⟩ <;> rcases b with t | _ | t | ⟨t, n, f, q⟩ <;>
    (try cases s) <;> (try cases t) <;> first | rfl | skip
  have swap : Ord.compare (f, n) (e, m) = (Ord.compare (e, m) (f, n)).swap := Std.OrientedCmp.eq_swap
  change some (Ord.compare (e, m) (f, n)).swap = some ((Ord.compare (f, n) (e, m)).then .eq)
  rw [swap]
  cases Ord.compare (e, m) (f, n) <;> rfl

private theorem le_iff (a b : UnpackedFloat) :
    a.le b ↔ a.isNaN = false ∧ b.isNaN = false ∧ (cmp a b).isLE := by
  rw [UnpackedFloat.le, comparison]
  cases a.isNaN <;> cases b.isNaN <;> simp

private theorem lt_iff (a b : UnpackedFloat) :
    a.lt b ↔ a.isNaN = false ∧ b.isNaN = false ∧ cmp a b = .lt := by
  rw [UnpackedFloat.lt, comparison]
  cases a.isNaN <;> cases b.isNaN <;> simp

-- ECMA-335 III.1.5. On floating-point operands the .un form accepts an unordered pair.
theorem not_le (a b : UnpackedFloat) :
    (!a.le b) = (b.lt a || a.isNaN || b.isNaN) := by
  rw [UnpackedFloat.le, UnpackedFloat.lt, comparison, comparison,
    Std.OrientedCmp.eq_swap (cmp := cmp) (a := b) (b := a)]
  cases a.isNaN <;> cases b.isNaN <;> cases cmp a b <;> decide

theorem not_lt (a b : UnpackedFloat) :
    (!a.lt b) = (b.le a || a.isNaN || b.isNaN) := by
  rw [UnpackedFloat.lt, UnpackedFloat.le, comparison, comparison,
    Std.OrientedCmp.eq_swap (cmp := cmp) (a := b) (b := a)]
  cases a.isNaN <;> cases b.isNaN <;> cases cmp a b <;> decide

/-- Boolean result of a comparison or the decision to take a branch, once both operands
    have been unpacked from the same format. The target offset does not affect the decision.
    The decoder represents bne.un by .ne. No other instruction is a comparison. -/
def comparisonResult (a b : UnpackedFloat) : Instr → Option Bool
  | .core (.binop .ceq) | .core (.bcmp .eq _) => some (a.beq b)
  | .core (.bcmp .ne _) => some (!a.beq b)
  | .core (.binop .clt) | .core (.bcmp .lt _) => some (a.lt b)
  | .core (.binop .cgt) | .core (.bcmp .gt _) => some (b.lt a)
  | .core (.bcmp .le _) => some (a.le b)
  | .core (.bcmp .ge _) => some (b.le a)
  | .flagUn .lt | .bcmpUn .lt _ => some (!b.le a)
  | .flagUn .gt | .bcmpUn .gt _ => some (!a.le b)
  | .bcmpUn .le _ => some (!b.lt a)
  | .bcmpUn .ge _ => some (!a.lt b)
  | _ => none

structure Laws {α : Type} (nan : α → Bool) (lt le beq : α → α → Bool) : Prop where
  total (a b : α) : nan a = false → nan b = false → lt a b = false → le b a
  weak {a b : α} : lt a b → le a b
  asymmetric {a b : α} : lt a b → le b a = false
  trans {a b c : α} : le a b → le b c → le a c
  lt_le {a b c : α} : lt a b → le b c → lt a c
  le_lt {a b c : α} : le a b → lt b c → lt a c
  le_numbers {a b : α} : le a b → nan a = false ∧ nan b = false
  lt_numbers {a b : α} : lt a b → nan a = false ∧ nan b = false
  unordered (a b : α) : nan a ∨ nan b → lt a b = false ∧ le a b = false ∧ beq a b = false
  refl (a : α) : nan a = false → le a a

private theorem laws : Laws UnpackedFloat.isNaN UnpackedFloat.lt UnpackedFloat.le UnpackedFloat.beq where
  total a b ha hb h := by
    refine (le_iff _ _).mpr ⟨hb, ha, ?_⟩
    have ne : cmp a b ≠ .lt := fun e => Bool.false_ne_true (h.symm.trans ((lt_iff _ _).mpr ⟨ha, hb, e⟩))
    rw [Std.OrientedCmp.eq_swap (cmp := cmp)]
    revert ne
    cases cmp a b <;> decide
  weak h := by
    obtain ⟨ha, hb, e⟩ := (lt_iff _ _).mp h
    exact (le_iff _ _).mpr ⟨ha, hb, by rw [e]; rfl⟩
  asymmetric h := by
    obtain ⟨ha, hb, e⟩ := (lt_iff _ _).mp h
    apply Bool.eq_false_iff.mpr
    intro rev
    have bad := ((le_iff _ _).mp rev).2.2
    rw [Std.OrientedCmp.eq_swap (cmp := cmp), e] at bad
    contradiction
  trans h k := by
    obtain ⟨ha, _, ab⟩ := (le_iff _ _).mp h
    obtain ⟨_, hc, bc⟩ := (le_iff _ _).mp k
    exact (le_iff _ _).mpr ⟨ha, hc, Std.TransCmp.isLE_trans ab bc⟩
  lt_le h k := by
    obtain ⟨ha, _, ab⟩ := (lt_iff _ _).mp h
    obtain ⟨_, hc, bc⟩ := (le_iff _ _).mp k
    exact (lt_iff _ _).mpr ⟨ha, hc, Std.TransCmp.lt_of_lt_of_isLE ab bc⟩
  le_lt h k := by
    obtain ⟨ha, _, ab⟩ := (le_iff _ _).mp h
    obtain ⟨_, hc, bc⟩ := (lt_iff _ _).mp k
    exact (lt_iff _ _).mpr ⟨ha, hc, Std.TransCmp.lt_of_isLE_of_lt ab bc⟩
  le_numbers h := by
    obtain ⟨ha, hb, _⟩ := (le_iff _ _).mp h
    exact ⟨ha, hb⟩
  lt_numbers h := by
    obtain ⟨ha, hb, _⟩ := (lt_iff _ _).mp h
    exact ⟨ha, hb⟩
  unordered a b h := by
    have e : a.compare b = none := by rw [comparison, ite_eq_left (Bool.or_eq_true _ _ |>.mpr h)]
    simp [UnpackedFloat.lt, UnpackedFloat.le, UnpackedFloat.beq, e]
  refl a h := (le_iff _ _).mpr ⟨h, h, by rw [Std.ReflCmp.compare_self (cmp := cmp)]; rfl⟩

private theorem liftLaws {α : Type} (u : α → UnpackedFloat) :
    Laws (fun a => (u a).isNaN) (fun a b => (u a).lt (u b))
      (fun a b => (u a).le (u b)) (fun a b => (u a).beq (u b)) where
  total a b := laws.total (u a) (u b)
  weak h := laws.weak h
  asymmetric h := laws.asymmetric h
  trans h k := laws.trans h k
  lt_le h k := laws.lt_le h k
  le_lt h k := laws.le_lt h k
  le_numbers h := laws.le_numbers h
  lt_numbers h := laws.lt_numbers h
  unordered a b := laws.unordered (u a) (u b)
  refl a := laws.refl (u a)

theorem double : Laws Float.Model.isNaN Float.Model.lt Float.Model.le Float.Model.beq :=
  liftLaws Float.Model.unpack

theorem single : Laws Float32.Model.isNaN Float32.Model.lt Float32.Model.le Float32.Model.beq :=
  liftLaws Float32.Model.unpack

-- Rules used only by sel_float. Comparisons are observations, never Lean equality.
theorem eq_bounds (a b : UnpackedFloat) : a.beq b ↔ a.le b ∧ b.le a := by
  rw [UnpackedFloat.beq, UnpackedFloat.le, UnpackedFloat.le, comparison, comparison,
    Std.OrientedCmp.eq_swap (cmp := cmp) (a := b) (b := a)]
  cases a.isNaN <;> cases b.isNaN <;> cases cmp a b <;> decide

theorem numbers {a b : UnpackedFloat} (h : a.le b) : a.isNaN = false ∧ b.isNaN = false :=
  laws.le_numbers h

theorem strict_iff (a b : UnpackedFloat) : a.lt b ↔ a.le b ∧ b.le a = false := by
  rw [UnpackedFloat.lt, UnpackedFloat.le, UnpackedFloat.le, comparison, comparison,
    Std.OrientedCmp.eq_swap (cmp := cmp) (a := b) (b := a)]
  cases a.isNaN <;> cases b.isNaN <;> cases cmp a b <;> decide

theorem ordered (a b : UnpackedFloat) : a.le b ∨ b.le a ∨ a.isNaN ∨ b.isNaN := by
  rw [UnpackedFloat.le, UnpackedFloat.le, comparison, comparison,
    Std.OrientedCmp.eq_swap (cmp := cmp) (a := b) (b := a)]
  cases a.isNaN <;> cases b.isNaN <;> cases cmp a b <;> decide

theorem chain {a b c : UnpackedFloat} (h : a.le b) (k : b.le c) : a.le c := laws.trans h k

/-- Solve comparison goals on a path after unpacking each operand at its own width.
    The two directions of ≤ suffice for equality, even for zeros of opposite signs.
    Totality retains both NaN alternatives until the path rules them out. -/
macro "sel_float" : tactic =>
  `(tactic| (
    simp (config := { failIfUnchanged := false }) only [comparisonResult,
      Float.Model.lt, Float.Model.le, Float.Model.beq, Float.Model.isNaN,
      Float32.Model.lt, Float32.Model.le, Float32.Model.beq, Float32.Model.isNaN] at *
    grind only [= eq_bounds, = strict_iff, → numbers, → chain, ordered]))

end Selvage.Program.Floats
