/-! # Rounding of `System.Decimal` (ADR-48)

A `decimal` is a sign, a number below `2^96` and a power of ten from 0 to 28 to divide by. Every such value is a whole multiple of `10^-28`, and here it is the
integer that counts them. The power itself is not kept: nothing the model describes can see it.

A sum of two values is the exact one, brought to the largest power of ten that leaves a number below `2^96`, and halfway to the even neighbour
(`dotnet/runtime` v11.0.0, `System.Private.CoreLib/src/System/Decimal.DecCalc.cs`, `DecAddSub` and `ScaleResult`; assumption A41). -/

namespace Selvage.Dec

/-- How many units one is. -/
def one : Nat := 10000000000000000000000000000
/-- The largest number that 96 bits hold. -/
def most : Nat := 79228162514264337593543950335
/-- The smallest absolute value that is too large: halfway to the first number that has no 96 bits any more. -/
def limit : Nat := 792281625142643375935439503355000000000000000000000000000

/-- `n / p`, halfway to the even neighbour. -/
def nearest (n p : Nat) : Nat :=
  let q := n / p
  let r := n % p
  if p < 2 * r ∨ (2 * r = p ∧ q % 2 = 1) then q + 1 else q

/-- Rounds to multiples of `p`, and where that needs more than 96 bits to ten times as much. -/
def scale (n : Nat) : Nat → Nat → Option Nat
  | 0, p => if nearest n p ≤ most then some (nearest n p * p) else none
  | k + 1, p => if nearest n p ≤ most then some (nearest n p * p) else scale n k (10 * p)

def toDecimal (n : Nat) : Option Nat := scale n 28 1

/-- The `decimal` nearest to this many units, or `none` where .NET throws an `OverflowException`. -/
def round? (n : Int) : Option Int := (toDecimal n.natAbs).map fun (m : Nat) => if n < 0 then -(m : Int) else m

/-- The same for a number that is in range; for any other one it has no meaning. -/
def round (n : Int) : Int := (round? n).getD 0

/-- The value of `new decimal(lo, mid, hi, isNegative, scale)`; the first three are read without a sign. -/
def ofParts (lo mid hi negative scale : Int) : Int :=
  let n := (hi % 4294967296 * 18446744073709551616 + mid % 4294967296 * 4294967296 + lo % 4294967296) * (10 ^ (28 - scale.toNat) : Nat)
  if negative = 0 then n else -n

theorem nearest_le {n p : Nat} (hp : 0 < p) : 2 * n ≤ (2 * nearest n p + 1) * p := by
  have h := Nat.div_add_mod n p
  have hr := Nat.mod_lt n hp
  unfold nearest
  simp only
  split
  · have : (2 * (n / p + 1) + 1) * p = 2 * (p * (n / p)) + 3 * p := by
      rw [Nat.mul_comm p]; simp only [Nat.add_mul, Nat.mul_add, Nat.mul_assoc]; omega
    omega
  · have : (2 * (n / p) + 1) * p = 2 * (p * (n / p)) + p := by
      rw [Nat.mul_comm p]; simp only [Nat.add_mul, Nat.mul_assoc]; omega
    omega

theorem nearest_cases (n p : Nat) : (nearest n p = n / p + 1 ∧ (p < 2 * (n % p) ∨ (2 * (n % p) = p ∧ n / p % 2 = 1))) ∨
    (nearest n p = n / p ∧ ¬ (p < 2 * (n % p) ∨ (2 * (n % p) = p ∧ n / p % 2 = 1))) := by
  unfold nearest; simp only; split <;> simp_all

theorem nearest_ge (n p : Nat) : (2 * nearest n p - 1) * p ≤ 2 * n := by
  have h := Nat.div_add_mod n p
  have e : (2 * (n / p + 1) - 1) * p = 2 * (p * (n / p)) + p := by
    rw [show 2 * (n / p + 1) - 1 = 2 * (n / p) + 1 by omega, Nat.mul_comm p]; simp only [Nat.add_mul, Nat.mul_assoc]; omega
  have e' : (2 * (n / p) - 1) * p ≤ 2 * (p * (n / p)) := by
    rw [Nat.mul_comm p, ← Nat.mul_assoc]; exact Nat.mul_le_mul_right _ (by omega)
  unfold nearest
  simp only
  split <;> omega

theorem nearest_exact {m p : Nat} (hp : 0 < p) : nearest (m * p) p = m := by
  unfold nearest
  simp only [Nat.mul_mod_left, Nat.mul_div_cancel _ hp]
  rw [ite_eq_right]; omega

theorem scale_isSome {n : Nat} : ∀ (k p : Nat), 0 < p → 10 ^ k * p = one → ((scale n k p).isSome = true ↔ n < limit)
  | 0, p, hp, h => by
    have hp1 : p = one := by simpa using h
    subst hp1
    have hd := Nat.div_add_mod n one
    have hr := Nat.mod_lt n hp
    have hc := nearest_cases n one
    have hs : (scale n 0 one).isSome = true ↔ nearest n one ≤ most := by unfold scale; split <;> simp_all
    rw [hs]
    simp only [one, limit, most] at *
    generalize nearest n 10000000000000000000000000000 = m at *
    omega
  | k + 1, p, hp, h => by
    unfold scale
    split
    · rename_i hq
      simp only [Option.isSome_some, true_iff]
      have h1 := nearest_le (n := n) hp
      have h10 : 10 * p ≤ one := by
        rw [← h, Nat.pow_succ, Nat.mul_assoc]
        exact Nat.le_mul_of_pos_left _ (Nat.pos_of_ne_zero (by simp))
      have h2 : (2 * nearest n p + 1) * p ≤ (2 * most + 1) * p := Nat.mul_le_mul_right _ (by omega)
      have h3 : (2 * most + 1) * (10 * p) ≤ (2 * most + 1) * one := Nat.mul_le_mul_left _ h10
      simp only [most, one, limit] at *
      omega
    · exact scale_isSome k (10 * p) (by omega) (by rw [← h, Nat.pow_succ]; simp only [Nat.mul_assoc])

theorem toDecimal_isSome (n : Nat) : (toDecimal n).isSome = true ↔ n < limit := scale_isSome 28 1 (by decide) (by decide)

/-- A sum is too large exactly from `limit` on. -/
theorem round?_isSome (n : Int) : (round? n).isSome = true ↔ -(limit : Int) < n ∧ n < limit := by
  unfold round?
  rw [Option.isSome_map, toDecimal_isSome]
  omega

theorem round?_eq {n : Int} (h : -(limit : Int) < n ∧ n < limit) : round? n = some (round n) := by
  obtain ⟨m, hm⟩ := Option.isSome_iff_exists.mp ((round?_isSome n).mpr h)
  simp only [round, hm, Option.getD_some]

theorem round?_none {n : Int} (h : ¬ (-(limit : Int) < n ∧ n < limit)) : round? n = none := by
  rw [← round?_isSome] at h
  simpa using h

/-- Nothing is rounded as long as 96 bits hold the number for some power of ten. -/
theorem scale_exact {m p : Nat} (hm : m ≤ most) : ∀ (k q : Nat), 0 < q → (∃ j, j ≤ k ∧ p = 10 ^ j * q) → scale (m * p) k q = some (m * p)
  | 0, q, hq, ⟨j, hj, hp⟩ => by
    obtain rfl : j = 0 := by omega
    simp only [Nat.pow_zero, Nat.one_mul] at hp; subst hp
    unfold scale
    rw [nearest_exact hq, ite_eq_left hm]
  | k + 1, q, hq, ⟨j, hj, hp⟩ => by
    unfold scale
    have hd : m * p = m * 10 ^ j * q := by rw [hp, Nat.mul_assoc]
    split
    · rw [hd, nearest_exact hq]
    · rename_i hn
      cases j with
      | zero => simp only [Nat.pow_zero, Nat.mul_one] at hd; rw [hd, nearest_exact hq] at hn; exact absurd hm hn
      | succ j => exact scale_exact hm k (10 * q) (by omega) ⟨j, by omega, by rw [hp, Nat.pow_succ, Nat.mul_assoc]⟩

theorem round_exact {n : Int} (j : Nat) (hj : j ≤ 28) (hd : n % ((10 ^ j : Nat) : Int) = 0) (hl : -(((most * 10 ^ j : Nat)) : Int) ≤ n)
    (hh : n ≤ ((most * 10 ^ j : Nat) : Int)) : round n = n := by
  have hp : 0 < 10 ^ j := Nat.pos_of_ne_zero (by simp)
  obtain ⟨m, hm⟩ : ∃ m, n.natAbs = m * 10 ^ j := by
    obtain ⟨c, hc⟩ := Int.dvd_of_emod_eq_zero hd
    exact ⟨c.natAbs, by rw [hc, Int.natAbs_mul, Int.natAbs_natCast, Nat.mul_comm]⟩
  have hb : m ≤ most := by
    have : m * 10 ^ j ≤ most * 10 ^ j := by rw [← hm]; omega
    exact Nat.le_of_mul_le_mul_right this hp
  have h := scale_exact (p := 10 ^ j) hb 28 1 (by decide) ⟨j, hj, by simp⟩
  unfold round round? toDecimal
  rw [hm, h, ← hm]
  simp only [Option.map_some, Option.getD_some]
  split <;> omega

theorem nearest_mono {n m : Nat} (p : Nat) (h : n ≤ m) : nearest n p ≤ nearest m p := by
  have hn := Nat.div_add_mod n p
  have hm := Nat.div_add_mod m p
  have hq : n / p ≤ m / p := Nat.div_le_div_right h
  rcases Nat.lt_or_eq_of_le hq with hlt | heq
  · have := nearest_cases n p
    have := nearest_cases m p
    omega
  · have h1 := nearest_cases n p
    have h2 := nearest_cases m p
    rw [heq] at hn h1
    generalize p * (m / p) = x at *
    omega

/-- A number that needs more than 96 bits for the multiple of `p` does not fall below the largest one that does not. -/
theorem most_le_scale {m b : Nat} : ∀ (k p : Nat), 0 < p → most < nearest m p → scale m k (10 * p) = some b → most * p ≤ b := by
  have one (p : Nat) (hp : 0 < p) (h : most < nearest m p) : most * p ≤ nearest m (10 * p) * (10 * p) := by
    have h1 := nearest_ge m p
    have h2 := nearest_le (n := m) (p := 10 * p) (by omega)
    have h3 : (2 * most + 1) * p ≤ (2 * nearest m p - 1) * p := Nat.mul_le_mul_right _ (by omega)
    have h4 : (2 * most + 1) * p ≤ (20 * nearest m (10 * p) + 10) * p := by
      have : (2 * nearest m (10 * p) + 1) * (10 * p) = (20 * nearest m (10 * p) + 10) * p := by
        rw [← Nat.mul_assoc]; congr 1; omega
      omega
    have h5 := Nat.le_of_mul_le_mul_right h4 hp
    have h6 : most ≤ nearest m (10 * p) * 10 := by simp only [most] at *; omega
    calc most * p ≤ nearest m (10 * p) * 10 * p := Nat.mul_le_mul_right _ h6
      _ = nearest m (10 * p) * (10 * p) := Nat.mul_assoc ..
  intro k
  induction k with
  | zero =>
    intro p hp h hs
    unfold scale at hs
    split at hs <;> simp at hs
    exact hs ▸ one p hp h
  | succ k ih =>
    intro p hp h hs
    unfold scale at hs
    split at hs
    · simp at hs; exact hs ▸ one p hp h
    · rename_i hn
      exact Nat.le_trans (Nat.mul_le_mul_left _ (by omega)) (ih (10 * p) (by omega) (by omega) hs)

theorem scale_mono {n m a b : Nat} (h : n ≤ m) : ∀ (k p : Nat), 0 < p → scale n k p = some a → scale m k p = some b → a ≤ b
  | 0, p, hp, ha, hb => by
    unfold scale at ha hb
    split at ha <;> simp at ha
    split at hb <;> simp at hb
    exact ha ▸ hb ▸ Nat.mul_le_mul_right _ (nearest_mono p h)
  | k + 1, p, hp, ha, hb => by
    have hq := nearest_mono p h
    unfold scale at ha hb
    split at ha
    · rename_i hn
      simp at ha
      split at hb
      · simp at hb; exact ha ▸ hb ▸ Nat.mul_le_mul_right _ hq
      · exact ha ▸ Nat.le_trans (Nat.mul_le_mul_right _ hn) (most_le_scale k p hp (by omega) hb)
    · split at hb
      · omega
      · exact scale_mono h k (10 * p) (by omega) ha hb

/-- Rounding keeps an order, as long as nothing overflows. -/
theorem round_mono {n m : Int} (h : n ≤ m) (hn : -(limit : Int) < n) (hm : m < limit) : round n ≤ round m := by
  obtain ⟨a, ha⟩ := Option.isSome_iff_exists.mp ((toDecimal_isSome n.natAbs).mpr (by omega))
  obtain ⟨b, hb⟩ := Option.isSome_iff_exists.mp ((toDecimal_isSome m.natAbs).mpr (by omega))
  unfold round round?
  rw [ha, hb]
  simp only [Option.map_some, Option.getD_some]
  split <;> split
  · have := scale_mono (show m.natAbs ≤ n.natAbs by omega) 28 1 (by decide) hb ha
    omega
  · omega
  · omega
  · have := scale_mono (show n.natAbs ≤ m.natAbs by omega) 28 1 (by decide) ha hb
    omega

/-- A sum that does not go beyond a `decimal` does not go beyond it after the rounding. -/
theorem round_le {n k : Int} (hk : -(limit : Int) < k ∧ k < limit ∧ round k = k) (h : n ≤ k) (hn : -(limit : Int) < n) : round n ≤ k :=
  hk.2.2 ▸ round_mono h hn hk.2.1

theorem le_round {n k : Int} (hk : -(limit : Int) < k ∧ k < limit ∧ round k = k) (h : k ≤ n) (hn : n < limit) : k ≤ round n :=
  hk.2.2 ▸ round_mono h hk.1 hn

/-- Every `decimal` of .NET is left alone by the rounding. A rule may therefore say so about its input. -/
theorem round_ofParts (lo mid hi negative scale : Int) : round (ofParts lo mid hi negative scale) = ofParts lo mid hi negative scale := by
  have h1 := Int.emod_nonneg lo (show (4294967296 : Int) ≠ 0 by decide)
  have h2 := Int.emod_nonneg mid (show (4294967296 : Int) ≠ 0 by decide)
  have h3 := Int.emod_nonneg hi (show (4294967296 : Int) ≠ 0 by decide)
  have h4 := Int.emod_lt_of_pos lo (show (0 : Int) < 4294967296 by decide)
  have h5 := Int.emod_lt_of_pos mid (show (0 : Int) < 4294967296 by decide)
  have h6 := Int.emod_lt_of_pos hi (show (0 : Int) < 4294967296 by decide)
  have key (m : Int) (h : 0 ≤ m) (h' : m ≤ (most : Int)) (j : Nat) (hj : j ≤ 28) (negate : Bool) :
      round (if negate then -(m * (10 ^ j : Nat)) else m * (10 ^ j : Nat)) = if negate then -(m * (10 ^ j : Nat)) else m * (10 ^ j : Nat) := by
    have hp : (0 : Int) ≤ (10 ^ j : Nat) := Int.natCast_nonneg _
    have hu := Int.mul_le_mul_of_nonneg_right h' hp
    have hl := Int.mul_nonneg h hp
    have hd : m * ((10 ^ j : Nat) : Int) % ((10 ^ j : Nat) : Int) = 0 := Int.mul_emod_left ..
    rw [← Int.natCast_mul] at hu
    apply round_exact j hj
    · split
      · exact Int.emod_eq_zero_of_dvd (Int.dvd_neg.mpr (Int.dvd_of_emod_eq_zero hd))
      · exact hd
    · split <;> omega
    · split <;> omega
  have := key (hi % 4294967296 * 18446744073709551616 + mid % 4294967296 * 4294967296 + lo % 4294967296) (by omega) (by simp only [most]; omega)
    (28 - scale.toNat) (by omega) (!decide (negative = 0))
  unfold ofParts
  by_cases hn : negative = 0 <;> simpa [hn] using this

end Selvage.Dec
