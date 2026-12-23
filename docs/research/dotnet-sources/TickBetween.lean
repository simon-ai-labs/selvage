-- Research note, not part of the product: Selvage neither ships nor reads this file. See ../dotnet-sources.de.md.
import Selvage.Cil
import Selvage.Tactics
open Selvage Selvage.Cil
namespace TickR
def body : List Nat := [0x76,0x02,0x04,0xFE,0x02,0x16,0xFE,0x01,0x03,0x04,0xFE,0x02,0x16,0xFE,0x01,0xFE,0x01,0x02,0x03,0xFE,0x02,0x16,0xFE,0x01,0xFE,0x01,0x16,0xFE,0x01,0x2A]
def method : Method where
  maxStack := 8
  code := [(0,.ldarg 0,1),(1,.ldarg 2,2),(2,.binop .cgt,4),(4,.ldcI4 0,5),(5,.binop .ceq,7),(7,.ldarg 1,8),(8,.ldarg 2,9),(9,.binop .cgt,11),(11,.ldcI4 0,12),(12,.binop .ceq,14),(14,.binop .ceq,16),(16,.ldarg 0,17),(17,.ldarg 1,18),(18,.binop .cgt,20),(20,.ldcI4 0,21),(21,.binop .ceq,23),(23,.binop .ceq,25),(25,.ldcI4 0,26),(26,.binop .ceq,28),(28,.ret,29)]
theorem decoded : decode body = some method := by decide +kernel
/-- 0/1 as pushed by a comparison -/
abbrev b01 (b : Bool) : BitVec 32 := if b then 1 else 0
def n (b : Bool) : Bool := test ((b01 b).toInt = (0 : BitVec 32).toInt)
def q (a b : Bool) : Bool := test ((b01 a).toInt = (b01 b).toInt)
/-- The whole run in one definitional step: the kernel evaluates `run`, the comparisons stay as symbolic flags. -/
theorem symb (s e c : BitVec 32) (k : Nat) :
    run method [.i32 s, .i32 e, .i32 c] (k + 20) 0 [] =
      .returned (flag (n (q (q (n (test (c.toInt < s.toInt))) (n (test (c.toInt < e.toInt)))) (n (test (e.toInt < s.toInt)))))) := rfl
theorem n_eq (b : Bool) : n b = !b := by cases b <;> decide
theorem q_eq (a b : Bool) : q a b = (a == b) := by cases a <;> cases b <;> decide
theorem exec (s e c : BitVec 32) (P : Prop) [Decidable P]
    (h : P ↔ ¬ (((s.toInt ≤ c.toInt) ↔ (e.toInt ≤ c.toInt)) ↔ (s.toInt ≤ e.toInt))) (k : Nat) :
    run method [.i32 s, .i32 e, .i32 c] (k + 20) 0 [] = .returned (flag (decide P)) := by
  rw [symb]; simp only [n_eq, q_eq, test]
  by_cases h1 : c.toInt < s.toInt <;> by_cases h2 : c.toInt < e.toInt <;> by_cases h3 : e.toInt < s.toInt <;>
    first
    | (have hp : P := h.mpr (by omega); simp only [hp, h1, h2, h3, decide_true, decide_false]; rfl)
    | (have hp : ¬P := fun q => absurd (h.mp q) (by omega); simp only [hp, h1, h2, h3, decide_true, decide_false]; rfl)
theorem spec (s e c : BitVec 32) :
    ∃ m, decode body = some m ∧ ∃ fuel, run m [.i32 s, .i32 e, .i32 c] fuel 0 [] = .returned (flag (decide ((c - s).toNat < (e - s).toNat))) := by
  refine ⟨method, decoded, returns_of 20 (fun k => exec s e c _ ?_ k)⟩
  simp only [BitVec.toInt_eq_toNat_cond, BitVec.toNat_sub]
  have := s.isLt; have := e.isLt; have := c.isLt
  omega
#print axioms spec
end TickR
