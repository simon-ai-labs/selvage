-- Research note, not part of the product: Selvage neither ships nor reads this file. See ../dotnet-sources.de.md.
/-!
Bit tricks of the .NET base library (dotnet/runtime 9ab2f025), stated over all inputs and proven with the three
axioms Selvage allows. These are theorems about the formulas, not about the bytes of the shipped DLL; the one over
shipped bytes is TickBetween.lean.
-/

-- Span.cs:407 — Span<T>.Slice(start, length): (uint)start > (uint)_length || (uint)length > (uint)(_length - start)
theorem slice_ok (start length len : BitVec 32) (h : 0 ≤ len.toInt) :
    (¬ (len.toNat < start.toNat) ∧ ¬ ((len - start).toNat < length.toNat)) ↔
    (0 ≤ start.toInt ∧ 0 ≤ length.toInt ∧ start.toInt + length.toInt ≤ len.toInt) := by
  simp only [BitVec.toInt_eq_toNat_cond, BitVec.toNat_sub] at *
  have := start.isLt; have := length.isLt; have := len.isLt; omega
#print axioms slice_ok

-- HexConverter.ToCharsBuffer, all 256 bytes, both casings
def hexSpec (n : Nat) (lower : Bool) : Nat := if n < 10 then 48 + n else (if lower then 87 else 55) + n
def hexImpl (v : BitVec 32) (casing : BitVec 32) : BitVec 32 :=
  let d := ((v &&& 0xF0) <<< 4) + (v &&& 0x0F) - 0x8989
  ((((0 - d) &&& 0x7070) >>> 4) + d + 0xB9B9) ||| casing
theorem hex_ok : ∀ b : BitVec 8, ∀ lower : Bool,
    let p := hexImpl (b.setWidth 32) (if lower then 0x2020 else 0)
    ((p >>> 8).setWidth 16 = BitVec.ofNat 16 (hexSpec (b.toNat / 16) lower)) ∧ ((p &&& 0xFF).setWidth 16 = BitVec.ofNat 16 (hexSpec (b.toNat % 16) lower)) := by decide +kernel
#print axioms hex_ok

-- DateTime.cs:102, 1360 — the multiplier 2939745 replaces two divisions
theorem eafq (r : Nat) (h : r < 146100) : r * 2939745 / 2^32 = r / 1461 := by omega
theorem eafr (r : Nat) (h : r < 146100) : (r * 2939745 % 2^32) / 11758980 = r % 1461 / 4 := by
  have q := eafq r h
  have e : r * 2939745 % 2^32 = r * 2939745 - 2^32 * (r / 1461) := by omega
  rw [e, Nat.div_eq_iff (by omega)]; omega
#print axioms eafr
#print axioms eafq

-- Lock.MultiThreading.cs:777 — the 3-bit spinner counter never carries into its neighbours
theorem spinner (s : BitVec 32) (h : (s + 4).toNat / 4 % 8 ≠ 0) :
    ((s + 4).toNat % 4 = s.toNat % 4) ∧ ((s + 4).toNat / 32 = s.toNat / 32) ∧ ((s+4).toNat / 4 % 8 = s.toNat / 4 % 8 + 1) := by
  have := s.isLt; have e : (s+4).toNat = (s.toNat + 4) % 2^32 := by simp [BitVec.toNat_add]
  generalize (s+4).toNat = t at *; omega
#print axioms spinner

/-- Common/src/System/Collections/HashHelpers.cs:174 — FastMod with GetFastModMultiplier, for every value and every divisor the runtime
    admits (`Debug.Assert(divisor <= int.MaxValue)`), no overflow in the 64-bit product. -/
theorem fastmod (v d : Nat) (hv : v < 2^32) (hd : 0 < d) (hd2 : d < 2^31) :
    ((((2^64-1) / d + 1) * v % 2^64 / 2^32 + 1) * d) / 2^32 = v % d ∧ (((2^64-1) / d + 1) * v % 2^64 / 2^32 + 1) * d < 2^64 := by
  have hdiv := Nat.div_add_mod (2^64-1) d
  have hmod := Nat.mod_lt (2^64-1) hd
  generalize hM' : (2^64-1) / d = M' at *
  generalize (2^64-1) % d = r at *
  have hv' := Nat.div_add_mod v d
  have hs := Nat.mod_lt v hd
  generalize v / d = q at *
  generalize v % d = s at *
  -- M * d = 2^64 + e with e < d
  obtain ⟨e, he⟩ : ∃ e, (M' + 1) * d = 2^64 + e := ⟨(M'+1)*d - 2^64, by rw [Nat.add_mul, Nat.mul_comm M']; omega⟩
  have he' : e < d := by rw [Nat.add_mul, Nat.mul_comm M'] at he; omega
  generalize hM : M' + 1 = M at *
  have h1 : M * v = 2^64 * q + (e * q + M * s) := by
    have : M * v = (M * d) * q + M * s := by rw [← hv']; grind
    rw [this, he]; grind
  have hMd : 2^64 ≤ M * d := by omega
  have hMbig : 2^33 ≤ M := by
    apply Nat.le_of_not_lt; intro hlt
    have : M * d ≤ (2^33 - 1) * (2^31 - 1) := Nat.mul_le_mul (by omega) (by omega)
    omega
  have heq : e * q ≤ v := by
    have : e * q ≤ d * q := Nat.mul_le_mul_right _ (by omega)
    omega
  have hMs : M * s + M ≤ 2^64 + e := by
    have : M * (s + 1) ≤ M * d := Nat.mul_le_mul_left _ (by omega)
    rw [Nat.mul_add, Nat.mul_one] at this; omega
  have hfrac : e * q + M * s < 2^64 := by omega
  have h2 : M * v % 2^64 = e * q + M * s := by rw [h1, Nat.mul_add_mod]; exact Nat.mod_eq_of_lt hfrac
  rw [h2]
  have hfd : (e * q + M * s) * d = 2^64 * s + e * v := by
    have : (e * q + M * s) * d = e * (d * q) + (M * d) * s := by grind
    rw [this, he]
    have : e * v = e * (d * q) + e * s := by rw [← hv']; grind
    rw [this]; grind
  generalize e * q + M * s = f at *
  have hF := Nat.div_add_mod f (2^32)
  have hFm := Nat.mod_lt f (show 0 < 2^32 by omega)
  generalize f / 2^32 = F at *
  generalize f % 2^32 = g at *
  have hev : e * v ≤ (2^31 - 1) * (2^32 - 1) := Nat.mul_le_mul (by omega) (by omega)
  have hev2 : e * v < d * 2^32 := by
    have a : e * v ≤ e * 2^32 := Nat.mul_le_mul_left _ (by omega)
    have b : e * 2^32 < d * 2^32 := Nat.mul_lt_mul_of_pos_right he' (by omega)
    omega
  have hfd' : 2^32 * (F * d) + g * d = 2^64 * s + e * v := by rw [← hfd, ← hF]; grind
  have hgd : g * d < 2^32 * d := Nat.mul_lt_mul_of_pos_right hFm hd
  have hFd : (F + 1) * d = F * d + d := by grind
  rw [hFd]
  generalize F * d = X at *; generalize g * d = Y at *; generalize e * v = Z at *
  constructor
  · rw [Nat.div_eq_iff (by omega)]; omega
  · omega
#print axioms fastmod

/-- SQLInt64.cs:106 — `SameSignLong(x,y) && !SameSignLong(x, x+y)` is exactly signed overflow. -/
def sameSign (x y : BitVec 64) : Bool := decide ((x ^^^ y).toNat < 2^63)
theorem sameSign_iff (x y : BitVec 64) : sameSign x y = true ↔ (x.toInt < 0 ↔ y.toInt < 0) := by
  have h : (x ^^^ y).msb = (x.msb ^^ y.msb) := BitVec.msb_xor
  have a : (x ^^^ y).msb = decide (2^63 ≤ (x ^^^ y).toNat) := by simp [BitVec.msb_eq_decide]
  have b := BitVec.msb_eq_toInt (x := x); have c := BitVec.msb_eq_toInt (x := y)
  unfold sameSign; rw [h, b, c] at a
  by_cases p : x.toInt < 0 <;> by_cases q : y.toInt < 0 <;> simp [p, q] at a ⊢ <;> omega
theorem add_overflow (x y : BitVec 64) :
    (sameSign x y && !sameSign x (x + y)) = true ↔ ¬ (-2^63 ≤ x.toInt + y.toInt ∧ x.toInt + y.toInt < 2^63) := by
  have hx := BitVec.toInt_lt (x := x); have hx' := BitVec.le_toInt x
  have hy := BitVec.toInt_lt (x := y); have hy' := BitVec.le_toInt y
  have hs : (x + y).toInt = (x.toInt + y.toInt).bmod (2^64) := BitVec.toInt_add x y
  rw [Int.bmod_def] at hs
  simp only [Bool.and_eq_true, Bool.not_eq_true', ← Bool.not_eq_true, sameSign_iff]; simp at *; omega
theorem sub_overflow (x y : BitVec 64) :
    (!sameSign x y && sameSign y (x - y)) = true ↔ ¬ (-2^63 ≤ x.toInt - y.toInt ∧ x.toInt - y.toInt < 2^63) := by
  have hx := BitVec.toInt_lt (x := x); have hx' := BitVec.le_toInt x
  have hy := BitVec.toInt_lt (x := y); have hy' := BitVec.le_toInt y
  have hs : (x - y).toInt = (x.toInt - y.toInt).bmod (2^64) := BitVec.toInt_sub ..
  rw [Int.bmod_def] at hs
  simp only [Bool.and_eq_true, Bool.not_eq_true', ← Bool.not_eq_true, sameSign_iff]; simp at *; omega
#print axioms add_overflow
#print axioms sub_overflow
