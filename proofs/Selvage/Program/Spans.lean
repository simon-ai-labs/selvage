import Selvage.Program.Terms

/-!
The values a parameter can have under a precondition, for `Cases`. A module of its own, so that it is compiled beside the executor and its tactics and not after them.
-/

namespace Selvage.Program
open Selvage

/-! ## What a precondition says about a parameter -/

abbrev Span := Int × Int

def _root_.Selvage.Val.lies (s : Span) : Val → Prop
  | .int32 b => s.1 ≤ b.toInt ∧ b.toInt ≤ s.2
  | .int64 b => s.1 ≤ b.toInt ∧ b.toInt ≤ s.2
  | .uint32 b => s.1 ≤ b.toNat ∧ b.toNat ≤ s.2
  | .uint64 b => s.1 ≤ b.toNat ∧ b.toNat ≤ s.2
  | .bool _ | .big _ | .single _ | .double _ => True

def always : Span := (-2 ^ 63, 2 ^ 64 - 1)

/-- The parameter `i`, also widened. -/
def isParam (i : Nat) : Expr → Bool
  | .param j _ => i == j
  | .widen e | .widenUn e => isParam i e
  | _ => false

def literal : Expr → Option Int
  | .const (.int32 b) => some b.toInt
  | .const (.int64 b) => some b.toInt
  | .const (.uint32 b) | .const (.uint64 b) => some b.toNat
  | .widen e | .widenUn e => literal e
  | _ => none

/-- The values parameter `i` can have if the expression holds: an interval that contains them all. -/
def span (i : Nat) : Expr → Span
  | .binary .and _ a b => (max (span i a).1 (span i b).1, min (span i a).2 (span i b).2)
  | .binary .or _ a b => (min (span i a).1 (span i b).1, max (span i a).2 (span i b).2)
  | .binary op _ a b =>
    if isParam i a then match literal b with
      | some n => side op n
      | none => always
    else if isParam i b then match literal a with
      | some n => side (turn op) n
      | none => always
    else always
  | _ => always
where
  side (op : Op2) (n : Int) : Span := match op with
    | .eq => (n, n)
    | .lt => (always.1, n - 1)
    | .le => (always.1, n)
    | .gt => (n + 1, always.2)
    | .ge => (n, always.2)
    | _ => always
  turn : Op2 → Op2
    | .lt => .gt
    | .le => .ge
    | .gt => .lt
    | .ge => .le
    | op => op

def _root_.Selvage.Val.number : Val → Option Int
  | .int32 b | .int64 b => some b.toInt
  | .uint32 b | .uint64 b => some b.toNat
  | .bool _ | .big _ | .single _ | .double _ => none

theorem lies_always (v : Val) : v.lies always := by
  cases v with
  | bool | big | single | double => trivial
  | int32 b => have := in32_toInt b; unfold In32 at this; simp only [Selvage.Val.lies, always]; omega
  | int64 b => have := in64_toInt b; unfold In64 at this; simp only [Selvage.Val.lies, always]; omega
  | uint32 b => have := b.isLt; simp only [Selvage.Val.lies, always]; omega
  | uint64 b => have := b.isLt; simp only [Selvage.Val.lies, always]; omega

theorem lies_of {v : Val} {s : Span} (h : ∀ n, v.number = some n → s.1 ≤ n ∧ n ≤ s.2) : v.lies s := by
  cases v with
  | bool | big | single | double => trivial
  | int32 b => exact h _ rfl
  | int64 b => exact h _ rfl
  | uint32 b => exact h _ rfl
  | uint64 b => exact h _ rfl

theorem widened {b : BitVec 32} : (BitVec.ofInt 64 b.toInt).toInt = b.toInt := toInt_ofInt64 (by have := in32_toInt b; unfold In32 at this; unfold In64; omega)

theorem widenedUn {b : BitVec 32} : (BitVec.ofInt 64 (b.toNat : Int)).toInt = b.toNat ∧ ((BitVec.ofInt 64 (b.toNat : Int)).toNat : Int) = b.toNat := by
  have := b.isLt; exact ⟨toInt_ofInt64 (by unfold In64; omega), toNat_ofInt_u64 (by unfold InU64; omega)⟩

theorem isParam_sound {i : Nat} {ps : List Val} {v : Val} (hv : ps[i]? = some v) : ∀ (e : Expr) {x : Val}, isParam i e = true →
    eval ps none e = .ok x → x.number = v.number
  | .param j ty, x, h, he => by
    simp only [isParam, beq_iff_eq] at h; subst h
    simp only [eval, hv] at he
    split at he <;> cases he; rfl
  | .widen e, x, h, he => by
    simp only [eval] at he
    split at he
    · rename_i a ha
      cases he
      rw [← isParam_sound hv e h ha]
      simp only [Selvage.Val.number, widened]
    · rename_i a ha
      cases he
      rw [← isParam_sound hv e h ha]
      simp only [Selvage.Val.number, widenedUn]
    · cases he
    · cases he
  | .widenUn e, x, h, he => by
    simp only [eval] at he
    split at he
    · rename_i a ha
      cases he
      rw [← isParam_sound hv e h ha]
      simp only [Selvage.Val.number, widenedUn]
    · cases he
    · cases he
  | .const _, _, h, _ | .result _, _, h, _ | .unary _ _ _, _, h, _ | .binary _ _ _ _, _, h, _ | .cond _ _ _, _, h, _ | .widenBig _, _, h, _ => by simp [isParam] at h

theorem literal_sound {ps : List Val} : ∀ (e : Expr) {n : Int} {x : Val}, literal e = some n → eval ps none e = .ok x → x.number = some n
  | .const (.int32 _), _, _, h, he | .const (.int64 _), _, _, h, he | .const (.uint32 _), _, _, h, he | .const (.uint64 _), _, _, h, he => by cases h; cases he; rfl
  | .const (.bool _), _, _, h, _ | .const (.big _), _, _, h, _ | .const (.single _), _, _, h, _ | .const (.double _), _, _, h, _ => by cases h
  | .widen e, n, x, h, he => by
    simp only [eval] at he
    split at he
    · rename_i a ha
      cases he
      rw [← literal_sound e h ha]
      simp only [Selvage.Val.number, widened]
    · rename_i a ha
      cases he
      rw [← literal_sound e h ha]
      simp only [Selvage.Val.number, widenedUn]
    · cases he
    · cases he
  | .widenUn e, n, x, h, he => by
    simp only [eval] at he
    split at he
    · rename_i a ha
      cases he
      rw [← literal_sound e h ha]
      simp only [Selvage.Val.number, widenedUn]
    · cases he
    · cases he
  | .param _ _, _, _, h, _ | .result _, _, _, h, _ | .unary _ _ _, _, _, h, _ | .binary _ _ _ _, _, _, h, _ | .cond _ _ _, _, _, h, _ | .widenBig _, _, _, h, _ => by cases h

theorem side_sound {op : Op2} {c : Bool} {x y : Val} {m n : Int} (hx : x.number = some m) (hy : y.number = some n)
    (h : Selvage.binop op c x y = .ok (.bool true)) (hm : always.1 ≤ m ∧ m ≤ always.2) : (span.side op n).1 ≤ m ∧ m ≤ (span.side op n).2 := by
  cases x <;> cases y <;> simp only [Selvage.Val.number, reduceCtorEq, Option.some.injEq] at hx hy <;> subst hx <;> subst hy <;>
    cases op <;> simp [Selvage.binop, numeric] at h <;> simp only [span.side] <;> simp only [always] at hm ⊢ <;> omega

theorem turn_sound {op : Op2} {c : Bool} {x y : Val} {m n : Int} (hx : x.number = some m) (hy : y.number = some n)
    (h : Selvage.binop op c y x = .ok (.bool true)) (hm : always.1 ≤ m ∧ m ≤ always.2) : (span.side (span.turn op) n).1 ≤ m ∧ m ≤ (span.side (span.turn op) n).2 := by
  cases x <;> cases y <;> simp only [Selvage.Val.number, reduceCtorEq, Option.some.injEq] at hx hy <;> subst hx <;> subst hy <;>
    cases op <;> simp [Selvage.binop, numeric] at h <;> simp only [span.side, span.turn] <;> simp only [always] at hm ⊢ <;> omega

theorem span_sound {i : Nat} {ps : List Val} {v : Val} (hv : ps[i]? = some v) : ∀ e : Expr, eval ps none e = .ok (.bool true) → v.lies (span i e)
  | .binary .and _ a b, h => by
    simp only [eval] at h
    split at h
    · cases h
    · rename_i ha
      split at h
      · rename_i hb
        cases h
        have ha := span_sound hv a ha
        have hb := span_sound hv b hb
        refine lies_of fun n hn => ?_
        cases v <;> cases hn <;> simp only [Selvage.Val.lies] at ha hb <;> simp only [span] <;> omega
      · cases h
      · cases h
    · cases h
    · cases h
  | .binary .or _ a b, h => by
    simp only [eval] at h
    split at h
    · rename_i ha
      have ha := span_sound hv a ha
      refine lies_of fun n hn => ?_
      cases v <;> cases hn <;> simp only [Selvage.Val.lies] at ha <;> simp only [span] <;> omega
    · split at h
      · rename_i hb
        cases h
        have hb := span_sound hv b hb
        refine lies_of fun n hn => ?_
        cases v <;> cases hn <;> simp only [Selvage.Val.lies] at hb <;> simp only [span] <;> omega
      · cases h
      · cases h
    · cases h
    · cases h
  | .binary .add c a b, h | .binary .sub c a b, h | .binary .mul c a b, h | .binary .div c a b, h | .binary .rem c a b, h | .binary .bitAnd c a b, h | .binary .bitOr c a b, h | .binary .bitXor c a b, h
  | .binary .eq c a b, h | .binary .ne c a b, h | .binary .lt c a b, h
  | .binary .le c a b, h | .binary .gt c a b, h | .binary .ge c a b, h => by
    simp only [eval] at h
    split at h
    case h_2 => cases h
    rename_i x hx
    split at h
    case h_2 => cases h
    rename_i y hy
    simp only [span]
    split
    · rename_i hp
      split
      · rename_i n hn
        have e := isParam_sound hv a hp hx
        refine lies_of fun m hm => side_sound (e.trans hm) (literal_sound b hn hy) h ?_
        have := lies_always v; cases v <;> cases hm <;> exact this
      · exact lies_always v
    · split
      · rename_i hp
        split
        · rename_i n hn
          have e := isParam_sound hv b hp hy
          refine lies_of fun m hm => turn_sound (e.trans hm) (literal_sound a hn hx) h ?_
          have := lies_always v; cases v <;> cases hm <;> exact this
        · exact lies_always v
      · exact lies_always v
  | .const _, _ | .param _ _, _ | .result _, _ | .unary _ _ _, _ | .cond _ _ _, _ | .widen _, _ | .widenUn _, _ | .widenBig _, _ => lies_always v

end Selvage.Program
