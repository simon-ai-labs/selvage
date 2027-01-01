import Selvage.Program.Satisfiable
import Selvage.Program.Terms

/-!
# Two different texts never have the same number (ADR-71)

`decimal` gives the text of a `long` a number, and `load` checks the numbers of the literals (`namesTexts`). Proven here is what both are for: the numbers of two
decimal texts are the same exactly if the texts are, the number of a literal is that of a decimal text exactly if the literal is this text, and two literals with one number
are one. Nothing in the soundness of a proof rests on this file: it says that the numbers of `Model.lean` are numbers of texts.
-/

namespace Selvage.Program

private theorem digits_value : ∀ (fuel n m : Nat), n < 10 ^ (fuel + 1) →
    (digitUnits fuel n).foldl (fun n d => 10 * n + (d - 48)) m = 10 ^ (digitUnits fuel n).length * m + n
  | 0, n, m, h => by simp only [digitUnits, List.foldl_cons, List.foldl_nil, List.length_cons, List.length_nil]; omega
  | fuel + 1, n, m, h => by
    simp only [digitUnits]
    split
    · simp only [List.foldl_cons, List.foldl_nil, List.length_cons, List.length_nil]; omega
    · rw [List.foldl_append, digits_value fuel (n / 10) m (by rw [Nat.pow_succ] at h; omega)]
      simp only [List.foldl_cons, List.foldl_nil, List.length_append, List.length_cons, List.length_nil, Nat.zero_add, Nat.pow_succ]
      rw [Nat.mul_right_comm]; omega

private theorem natAbs_lt (n : BitVec 64) : n.toInt.natAbs < 10 ^ (18 + 1) := by
  have h1 := BitVec.le_toInt n; have h2 := BitVec.toInt_lt (x := n); omega

/-- Read as a number, the text of a `long` is that `long`. -/
theorem said_decimal (n : BitVec 64) : saidBy (decimalUnits n.toInt) = n.toInt := by
  have v := digits_value 18 n.toInt.natAbs 0 (natAbs_lt n)
  have r := digitUnits_range 18 n.toInt.natAbs (natAbs_lt n)
  rw [Nat.mul_zero, Nat.zero_add] at v
  by_cases h : n.toInt < 0
  · simp only [saidBy, decimalUnits, h, ite_true, List.cons_append, List.nil_append, List.headD_cons, List.tail_cons, v]; omega
  · simp only [saidBy, decimalUnits, h, ite_false, List.nil_append]
    rw [ite_eq_right (by omega), v]; omega

/-- Two different `long` have different texts. -/
theorem decimalUnits_same {n m : BitVec 64} : decimalUnits n.toInt = decimalUnits m.toInt ↔ n = m :=
  ⟨fun h => BitVec.eq_of_toInt_eq (by rw [← said_decimal n, h, said_decimal]), fun h => by rw [h]⟩

/-- The three parts of the number of a decimal text: the first character, the mark, the `long`. -/
theorem decimal_parts (n : BitVec 64) : 0 ≤ (decimal n).1 ∧ (decimal n).1 < 2 ^ 96 ∧ (decimal n).1 / firstPlace = (decimalUnits n.toInt).headD 0 ∧
    (decimal n).1 / 18446744073709551616 % 65536 = 1 ∧ (decimal n).1 % 18446744073709551616 = n.toNat := by
  have h := decimalUnits_range n
  have hn := n.isLt
  simp only [decimal, firstPlace]
  omega

/-- The numbers of two decimal texts are the same exactly if the texts are. -/
theorem decimal_same {n m : BitVec 64} : (decimal n).1 = (decimal m).1 ↔ decimalUnits n.toInt = decimalUnits m.toInt := by
  rw [decimalUnits_same]
  refine ⟨fun h => BitVec.eq_of_toNat_eq ?_, fun h => by rw [h]⟩
  have hn := (decimal_parts n).2.2.2.2; have hm := (decimal_parts m).2.2.2.2
  rw [h] at hn; omega

/-- A literal that `load` accepts has the number of a decimal text exactly if it is this text. -/
theorem literal_same {number : Nat} {units : List Nat} (h : marksDecimal (number, units) = true) (n : BitVec 64) :
    (number : Int) = (decimal n).1 ↔ units = decimalUnits n.toInt := by
  have r1 := BitVec.le_toInt n; have r2 := BitVec.toInt_lt (x := n)
  simp only [marksDecimal] at h
  split at h
  · rename_i hc
    obtain ⟨_, h1, h2, hu⟩ := hc
    rw [beq_iff_eq] at h
    have e : (BitVec.ofInt 64 (saidBy units)).toInt = saidBy units := BitVec.toInt_ofInt_eq_self (by decide) (by omega) (by omega)
    rw [h, decimal_same, e, ← hu]
  · rename_i hc
    refine ⟨fun e => ?_, fun e => (hc ?_).elim⟩
    · have := (decimal_parts n).2.2.2.1
      simp only [bne_iff_ne, ne_eq] at h
      omega
    · have := decimalUnits_range n
      subst e; rw [said_decimal]; exact ⟨this.2.1, by omega, by omega, rfl⟩

/-- Two texts of a list `load` accepts that have the same number are the same text. -/
theorem ordered_same {known : List (Nat × List Nat)} (h : ordered known = true) {n : Nat} {u v : List Nat} (hu : (n, u) ∈ known) (hv : (n, v) ∈ known) : u = v :=
  Option.some.inj ((unitsOf_of_mem h hu).symm.trans (unitsOf_of_mem h hv))

end Selvage.Program
