import Selvage.Program.Symbolic

/-!
# Symbolic values mean what the semantics computes (ADR-05)

First part of the soundness proof: comparisons, arithmetic, slots and the choice of a path. Proven, not trusted.
-/

namespace Selvage.Program
open Selvage

variable {E : Env}

noncomputable def SVal.den (E : Env) : SVal → Value
  | .i32 t => .num (.i32 (BitVec.ofInt 32 (E.int t)))
  | .i64 t => .num (.i64 (BitVec.ofInt 64 (E.int t)))
  | .null => .ref none
  | .loc l => .ref (E.loc l)
  | .new n => .ref (some (E.world.heap.length + n))
  | .code m => .code m
  | .size t => .size (E.int t).toNat
  | .junk n => E.junk n
  | .single b => .single b
  | .double b => .double b
  | .big t => .big (E.int t)
  | .place n => .place n
  | .built n l => .built (BitVec.ofInt 64 (E.int n), BitVec.ofInt 32 (E.int l))

/-- The reference names nothing, or an object from before the call that fits its class, or an array or a list of its type. -/
def Env.Knows (E : Env) (l : Loc) : Prop := Refers E.image E.world.heap (locClass E.image E.params l) (E.loc l) ∧
  ∀ b k, locItems E.image E.params l = some (b, k) → ∀ a, E.loc l = some a → ∃ items, E.world.heap[a]? = some (.items b k items)

/-- The term stays in the range of its type, and the object exists; `n` is the number of new objects. -/
def SVal.Ok (E : Env) (n : Nat) : SVal → Prop
  | .i32 t => In32 (E.int t)
  | .i64 t => In64 (E.int t)
  | .loc l => E.Knows l
  | .new m => m < n
  | .size t => 0 ≤ E.int t ∧ E.int t ≤ 0x7FFFFFC7
  | .built n l => In64 (E.int n) ∧ 0 ≤ E.int l ∧ E.int l ≤ 0x7FFFFFFF
  | _ => True

def AllOk (E : Env) (n : Nat) (vs : List SVal) : Prop := ∀ v ∈ vs, v.Ok E n

theorem SVal.Ok.mono {n m : Nat} {v : SVal} (h : v.Ok E n) (hm : n ≤ m) : v.Ok E m := by
  cases v <;> simp only [SVal.Ok] at * <;> first | assumption | omega
theorem AllOk.mono {n m : Nat} {vs : List SVal} (h : AllOk E n vs) (hm : n ≤ m) : AllOk E m vs :=
  fun v hv => (h v hv).mono hm

theorem Env.Knows.lt {l : Loc} (h : E.Knows l) {a : Nat} (ha : E.loc l = some a) : a < E.world.heap.length := by
  obtain ⟨o, ho, _⟩ := h.1 a ha
  exact (List.getElem?_eq_some_iff.mp ho).1

theorem isNull_iff (l : Loc) : E.prop (isNull l) ↔ E.loc l = none := by
  simp [isNull, Env.prop, Env.int, number_none]

theorem in32_flag (p : Term) : In32 (E.int p.mkFlag) := by
  rw [int_mkFlag]; split <;> simp [In32]

open Classical in
theorem den_flag (p : Term) (b : Bool) (h : b = true ↔ E.prop p) : (SVal.i32 p.mkFlag).den E = .num (Cil.flag b) := by
  simp only [SVal.den, int_mkFlag, Cil.flag]
  cases b <;> simp_all <;> rfl

theorem den_i32 {t : Term} {b : BitVec 32} (h : E.int t = b.toInt) : (SVal.i32 t).den E = .num (.i32 b) := by
  simp [SVal.den, h]
theorem den_i64 {t : Term} {b : BitVec 64} (h : E.int t = b.toInt) : (SVal.i64 t).den E = .num (.i64 b) := by
  simp [SVal.den, h]

/-! ## Comparisons -/

theorem zero_sound {n : Nat} {v : SVal} {z : Term} (hv : v.Ok E n) (h : zeroTerm v = some z) :
    ∃ b, isZero (v.den E) = some b ∧ (b = true ↔ E.prop z) := by
  cases v <;> simp only [zeroTerm, Option.some.injEq, reduceCtorEq] at h <;> subst h
  · refine ⟨_, rfl, ?_⟩
    simp only [Cil.isZero, Cil.test, decide_eq_true_eq, prop_mkEq, toInt_ofInt32 hv]; simp [Env.int]
  · refine ⟨_, rfl, ?_⟩
    simp only [Cil.isZero, Cil.test, decide_eq_true_eq, prop_mkEq, toInt_ofInt64 hv]; simp [Env.int]
  · exact ⟨true, rfl, by simp [Env.prop]⟩
  · refine ⟨_, rfl, ?_⟩; simp [isNull_iff]
  · exact ⟨false, rfl, by simp [Env.prop]⟩

theorem same_sound {n : Nat} {v u : SVal} {z : Term} (hv : v.Ok E n) (hu : u.Ok E n) (h : sameTerm v u = some z) :
    ∃ a b, v.den E = .ref a ∧ u.den E = .ref b ∧ (a = b ↔ E.prop z) := by
  cases v <;> cases u <;> simp only [sameTerm, Option.some.injEq, reduceCtorEq] at h <;> subst h <;>
    refine ⟨_, _, rfl, rfl, ?_⟩
  · simp [Env.prop]
  · rw [isNull_iff]; exact eq_comm
  · simp [Env.prop]
  · rw [isNull_iff]
  · simp [Env.int, number_inj]
  · simp only [Env.prop, iff_false]; intro h; have := Env.Knows.lt hv h; omega
  · simp [Env.prop]
  · simp only [Env.prop, iff_false]; intro h; have := Env.Knows.lt hu h.symm; omega
  · rename_i a b
    by_cases h : a = b
    · simp [h, Env.prop]
    · simp [h, Env.prop]

theorem order_sound (c : Cil.Cond) {a b : Term} {x y : Int} (ha : E.int a = x) (hb : E.int b = y) :
    E.prop (orderTerm c a b) ↔ (match c with
      | .eq => x = y | .ne => x ≠ y | .lt => x < y | .le => x ≤ y | .gt => y < x | .ge => y ≤ x) := by
  subst ha hb; cases c <;> simp [orderTerm]

theorem compare_sound {n : Nat} {c : Cil.Cond} {v u : SVal} {z : Term} (hv : v.Ok E n) (hu : u.Ok E n)
    (h : compareTerm c v u = some z) : ∃ b, compare c (v.den E) (u.den E) = some b ∧ (b = true ↔ E.prop z) := by
  unfold compareTerm at h
  split at h
  · cases h
    simp only [SVal.den, compare]
    cases c <;> refine ⟨_, rfl, ?_⟩ <;>
      simp only [Cil.test, decide_eq_true_eq, order_sound _ rfl rfl, toInt_ofInt32 hv, toInt_ofInt32 hu]
  · cases h
    simp only [SVal.den, compare]
    cases c <;> refine ⟨_, rfl, ?_⟩ <;>
      simp only [Cil.test, decide_eq_true_eq, order_sound _ rfl rfl, toInt_ofInt64 hv, toInt_ofInt64 hu]
  · split at h
    · obtain ⟨a, b, ha, hb, hab⟩ := same_sound hv hu h
      rw [ha, hb]; exact ⟨_, rfl, by simp [hab]⟩
    · cases hs : sameTerm v u with
      | none => simp [hs] at h
      | some s =>
        simp only [hs, Option.map_some, Option.some.injEq] at h; subst h
        obtain ⟨a, b, ha, hb, hab⟩ := same_sound hv hu hs
        rw [ha, hb]; exact ⟨_, rfl, by simp [hab]⟩
    · cases h

theorem toNat_ofInt32 (n : Int) : ((BitVec.ofInt 32 n).toNat : Int) = n % 4294967296 := by
  rw [BitVec.toNat_ofInt]; omega
theorem toNat_ofInt64 (n : Int) : ((BitVec.ofInt 64 n).toNat : Int) = n % 18446744073709551616 := by
  rw [BitVec.toNat_ofInt]; omega

theorem orderUn_sound (c : UCond) {a b : Term} {x y : Nat} (ha : E.int a = x) (hb : E.int b = y) :
    (compareUn.rel c x y = true ↔ E.prop (orderUn c a b)) := by
  cases c <;> simp only [compareUn.rel, orderUn, decide_eq_true_eq, prop_mkLe, prop_mkLt, ha, hb] <;> omega

theorem compareUn_sound {n : Nat} {c : UCond} {v u : SVal} {z : Term} (hv : v.Ok E n)
    (h : compareUnTerm c v u = some z) : ∃ b, compareUn c (v.den E) (u.den E) = some b ∧ (b = true ↔ E.prop z) := by
  have _ := hv
  unfold compareUnTerm at h
  split at h
  · cases h; simp only [SVal.den, compareUn]
    exact ⟨_, rfl, orderUn_sound c (by rw [int_mkUns32, toNat_ofInt32]) (by rw [int_mkUns32, toNat_ofInt32])⟩
  · cases h; simp only [SVal.den, compareUn]
    exact ⟨_, rfl, orderUn_sound c (by rw [int_mkUns64, toNat_ofInt64]) (by rw [int_mkUns64, toNat_ofInt64])⟩
  · split at h
    · subst_vars; cases h; refine ⟨_, rfl, ?_⟩
      simp only [Env.prop, isNull_iff]; cases E.loc _ <;> simp
    · cases h
  · split at h
    · subst_vars; cases h; exact ⟨_, rfl, by simp [Env.prop]⟩
    · cases h
  · split at h
    · subst_vars; cases h; exact ⟨_, rfl, by simp [Env.prop]⟩
    · cases h
  · cases h

/-! ## Arithmetic -/

theorem need_sound {p : Term} {rest : VC} (h : (need p rest).holds E) : E.prop p ∧ rest.holds E := by
  unfold need at h
  split at h
  · subst_vars; exact ⟨by simp [Env.prop], h⟩
  · exact ⟨h.1, h.2 h.1⟩

theorem ofInt32_wrap (n : Int) : BitVec.ofInt 32 ((n + 2147483648) % 4294967296 - 2147483648) = BitVec.ofInt 32 n := by
  apply BitVec.eq_of_toInt_eq; simp only [BitVec.toInt_ofInt, Int.bmod_def]; omega
theorem ofInt64_wrap (n : Int) :
    BitVec.ofInt 64 ((n + 9223372036854775808) % 18446744073709551616 - 9223372036854775808) = BitVec.ofInt 64 n := by
  apply BitVec.eq_of_toInt_eq; simp only [BitVec.toInt_ofInt, Int.bmod_def]; omega

theorem ofInt_sub' {w : Nat} (a b : Int) : BitVec.ofInt w a - BitVec.ofInt w b = BitVec.ofInt w (a - b) := by
  rw [Int.sub_eq_add_neg, BitVec.ofInt_add, BitVec.ofInt_neg, BitVec.sub_eq_add_neg]

theorem fits32_test {n : Int} (h : In32 n) : Cil.test (Cil.Fits32 n) = true := by
  unfold In32 at h; simp only [Cil.test, Cil.Fits32, decide_eq_true_eq]; omega
theorem fits64_test {n : Int} (h : In64 n) : Cil.test (Cil.Fits64 n) = true := by
  unfold In64 at h; simp only [Cil.test, Cil.Fits64, decide_eq_true_eq]; omega

theorem logic_sound {op : Cil.BinOp} {a b p q r : Term} (ha : a.asFlag = some p) (hb : b.asFlag = some q)
    (h : logic op p q = some r) :
    Cil.binop op (.i32 (BitVec.ofInt 32 (E.int a))) (.i32 (BitVec.ofInt 32 (E.int b))) =
      .ok (.i32 (BitVec.ofInt 32 (E.int r.mkFlag))) := by
  rcases asFlag_int E ha with ⟨hp, ha⟩ | ⟨hp, ha⟩ <;> rcases asFlag_int E hb with ⟨hq, hb⟩ | ⟨hq, hb⟩ <;>
    cases op <;> simp only [logic, Option.some.injEq, reduceCtorEq] at h <;> subst h <;>
    simp [Cil.binop, int_mkFlag, Env.prop, ha, hb, hp, hq]

/-! ### Bits -/

theorem in65_of32 {n : Int} (h : In32 n) : In65 n := by unfold In32 at h; unfold In65; omega
theorem in65_of64 {n : Int} (h : In64 n) : In65 n := by unfold In64 at h; unfold In65; omega

theorem extend_eq {v : Nat} (x : BitVec v) : BitVec.ofInt 65 x.toInt = x.signExtend 65 := rfl
theorem bitAnd_toInt {v : Nat} (hv : v ≤ 65) (x y : BitVec v) : (x &&& y).toInt = bitAnd x.toInt y.toInt := by
  unfold bitAnd; rw [extend_eq, extend_eq, ← BitVec.signExtend_and, BitVec.toInt_signExtend_of_le hv]
theorem bitOr_toInt {v : Nat} (hv : v ≤ 65) (x y : BitVec v) : (x ||| y).toInt = bitOr x.toInt y.toInt := by
  unfold bitOr; rw [extend_eq, extend_eq, ← BitVec.signExtend_or, BitVec.toInt_signExtend_of_le hv]
theorem bitXor_toInt {v : Nat} (hv : v ≤ 65) (x y : BitVec v) : (x ^^^ y).toInt = bitXor x.toInt y.toInt := by
  unfold bitXor; rw [extend_eq, extend_eq, ← BitVec.signExtend_xor, BitVec.toInt_signExtend_of_le hv]

theorem bit_sound32 {op : Cil.BinOp} {a b r : Term} (ha : In32 (E.int a)) (hb : In32 (E.int b)) (h : bitTerm op a b = some r) :
    Cil.binop op (.i32 (BitVec.ofInt 32 (E.int a))) (.i32 (BitVec.ofInt 32 (E.int b))) = .ok (.i32 (BitVec.ofInt 32 (E.int r))) ∧ In32 (E.int r) := by
  have ea := toInt_ofInt32 ha; have eb := toInt_ofInt32 hb
  cases op <;> simp only [bitTerm, Option.some.injEq, reduceCtorEq] at h <;> subst h
  · have e : E.int (a.mkBand b) = (BitVec.ofInt 32 (E.int a) &&& BitVec.ofInt 32 (E.int b)).toInt := by
      rw [bitAnd_toInt (by omega), ea, eb, int_mkBand E (in65_of32 ha) (in65_of32 hb)]
    rw [e, BitVec.ofInt_toInt]; exact ⟨rfl, in32_toInt _⟩
  · have e : E.int (a.mkBor b) = (BitVec.ofInt 32 (E.int a) ||| BitVec.ofInt 32 (E.int b)).toInt := by
      rw [bitOr_toInt (by omega), ea, eb, int_mkBor E (in65_of32 ha) (in65_of32 hb)]
    rw [e, BitVec.ofInt_toInt]; exact ⟨rfl, in32_toInt _⟩
  · have e : E.int (a.mkBxor b) = (BitVec.ofInt 32 (E.int a) ^^^ BitVec.ofInt 32 (E.int b)).toInt := by
      rw [bitXor_toInt (by omega), ea, eb, int_mkBxor E (in65_of32 ha) (in65_of32 hb)]
    rw [e, BitVec.ofInt_toInt]; exact ⟨rfl, in32_toInt _⟩

theorem bit_sound64 {op : Cil.BinOp} {a b r : Term} (ha : In64 (E.int a)) (hb : In64 (E.int b)) (h : bitTerm op a b = some r) :
    Cil.binop op (.i64 (BitVec.ofInt 64 (E.int a))) (.i64 (BitVec.ofInt 64 (E.int b))) = .ok (.i64 (BitVec.ofInt 64 (E.int r))) ∧ In64 (E.int r) := by
  have ea := toInt_ofInt64 ha; have eb := toInt_ofInt64 hb
  cases op <;> simp only [bitTerm, Option.some.injEq, reduceCtorEq] at h <;> subst h
  · have e : E.int (a.mkBand b) = (BitVec.ofInt 64 (E.int a) &&& BitVec.ofInt 64 (E.int b)).toInt := by
      rw [bitAnd_toInt (by omega), ea, eb, int_mkBand E (in65_of64 ha) (in65_of64 hb)]
    rw [e, BitVec.ofInt_toInt]; exact ⟨rfl, in64_toInt _⟩
  · have e : E.int (a.mkBor b) = (BitVec.ofInt 64 (E.int a) ||| BitVec.ofInt 64 (E.int b)).toInt := by
      rw [bitOr_toInt (by omega), ea, eb, int_mkBor E (in65_of64 ha) (in65_of64 hb)]
    rw [e, BitVec.ofInt_toInt]; exact ⟨rfl, in64_toInt _⟩
  · have e : E.int (a.mkBxor b) = (BitVec.ofInt 64 (E.int a) ^^^ BitVec.ofInt 64 (E.int b)).toInt := by
      rw [bitXor_toInt (by omega), ea, eb, int_mkBxor E (in65_of64 ha) (in65_of64 hb)]
    rw [e, BitVec.ofInt_toInt]; exact ⟨rfl, in64_toInt _⟩

theorem binop_sound {n : Nat} {op : Cil.BinOp} {a b : SVal} {k : SVal → VC} (hv : a.Ok E n) (hu : b.Ok E n)
    (h : (binopVC op a b k).holds E) :
    ∃ v, binop op (a.den E) (b.den E) = .ok (v.den E) ∧ v.Ok E n ∧ (k v).holds E := by
  unfold binopVC at h
  split at h
  · refine ⟨_, ?_, ?_, h⟩
    rotate_left
    · exact in32_wrap E _
    simp only [SVal.den, binop, Cil.binop, int_mkWrap32, int_mkAdd, ofInt32_wrap, BitVec.ofInt_add]; rfl
  · refine ⟨_, ?_, ?_, h⟩
    rotate_left
    · exact in64_wrap E _
    simp only [SVal.den, binop, Cil.binop, int_mkWrap64, int_mkAdd, ofInt64_wrap, BitVec.ofInt_add]; rfl
  · refine ⟨_, ?_, ?_, h⟩
    rotate_left
    · exact in32_wrap E _
    simp only [SVal.den, binop, Cil.binop, int_mkWrap32, int_mkSub, ofInt32_wrap, ofInt_sub']; rfl
  · refine ⟨_, ?_, ?_, h⟩
    rotate_left
    · exact in64_wrap E _
    simp only [SVal.den, binop, Cil.binop, int_mkWrap64, int_mkSub, ofInt64_wrap, ofInt_sub']; rfl
  · refine ⟨_, ?_, ?_, h⟩
    rotate_left
    · exact in32_wrap E _
    simp only [SVal.den, binop, Cil.binop, int_mkWrap32, int_mkMul, ofInt32_wrap, BitVec.ofInt_mul]; rfl
  · refine ⟨_, ?_, ?_, h⟩
    rotate_left
    · exact in64_wrap E _
    simp only [SVal.den, binop, Cil.binop, int_mkWrap64, int_mkMul, ofInt64_wrap, BitVec.ofInt_mul]; rfl
  · obtain ⟨hf, h⟩ := need_sound h; rw [prop_fits32, int_mkAdd] at hf
    refine ⟨_, ?_, by simpa [SVal.Ok] using hf, h⟩
    simp only [SVal.den, binop, Cil.binop, toInt_ofInt32 hv, toInt_ofInt32 hu, fits32_test hf, int_mkAdd, BitVec.ofInt_add]; rfl
  · obtain ⟨hf, h⟩ := need_sound h; rw [prop_fits64, int_mkAdd] at hf
    refine ⟨_, ?_, by simpa [SVal.Ok] using hf, h⟩
    simp only [SVal.den, binop, Cil.binop, toInt_ofInt64 hv, toInt_ofInt64 hu, fits64_test hf, int_mkAdd, BitVec.ofInt_add]; rfl
  · obtain ⟨hf, h⟩ := need_sound h; rw [prop_fits32, int_mkSub] at hf
    refine ⟨_, ?_, by simpa [SVal.Ok] using hf, h⟩
    simp only [SVal.den, binop, Cil.binop, toInt_ofInt32 hv, toInt_ofInt32 hu, fits32_test hf, int_mkSub, ofInt_sub']; rfl
  · obtain ⟨hf, h⟩ := need_sound h; rw [prop_fits64, int_mkSub] at hf
    refine ⟨_, ?_, by simpa [SVal.Ok] using hf, h⟩
    simp only [SVal.den, binop, Cil.binop, toInt_ofInt64 hv, toInt_ofInt64 hu, fits64_test hf, int_mkSub, ofInt_sub']; rfl
  · obtain ⟨hf, h⟩ := need_sound h; rw [prop_fits32, int_mkMul] at hf
    refine ⟨_, ?_, by simpa [SVal.Ok] using hf, h⟩
    simp only [SVal.den, binop, Cil.binop, toInt_ofInt32 hv, toInt_ofInt32 hu, fits32_test hf, int_mkMul, BitVec.ofInt_mul]; rfl
  · obtain ⟨hf, h⟩ := need_sound h; rw [prop_fits64, int_mkMul] at hf
    refine ⟨_, ?_, by simpa [SVal.Ok] using hf, h⟩
    simp only [SVal.den, binop, Cil.binop, toInt_ofInt64 hv, toInt_ofInt64 hu, fits64_test hf, int_mkMul, BitVec.ofInt_mul]; rfl
  · split at h
    · rename_i p hp
      obtain ⟨r, hr, hrp⟩ := compare_sound hv hu hp
      refine ⟨_, ?_, ?_, h⟩
      rotate_left
      · exact in32_flag p
      rw [den_flag p r hrp]
      generalize a.den E = x at hr ⊢
      generalize b.den E = y at hr ⊢
      cases x <;> cases y <;> simp only [compare, Floats.compareValues, Floats.comparisonResult, Option.some.injEq, reduceCtorEq] at hr
      · rename_i x y
        cases x <;> cases y <;> simp only [Cil.compare, Option.some.injEq, reduceCtorEq] at hr <;> subst hr <;> rfl
      all_goals subst hr; rfl
    · exact h.elim
  · rename_i a b
    refine ⟨_, ?_, ?_, h⟩
    rotate_left
    · exact in32_flag _
    rw [den_flag _ (Cil.test (E.int b < E.int a)) (by simp [Cil.test])]
    simp only [SVal.den, binop, Cil.binop, toInt_ofInt32 hv, toInt_ofInt32 hu]; rfl
  · rename_i a b
    refine ⟨_, ?_, ?_, h⟩
    rotate_left
    · exact in32_flag _
    rw [den_flag _ (Cil.test (E.int b < E.int a)) (by simp [Cil.test])]
    simp only [SVal.den, binop, Cil.binop, toInt_ofInt64 hv, toInt_ofInt64 hu]; rfl
  · rename_i a b
    refine ⟨_, ?_, ?_, h⟩
    rotate_left
    · exact in32_flag _
    rw [den_flag _ (Cil.test (E.int a < E.int b)) (by simp [Cil.test])]
    simp only [SVal.den, binop, Cil.binop, toInt_ofInt32 hv, toInt_ofInt32 hu]; rfl
  · rename_i a b
    refine ⟨_, ?_, ?_, h⟩
    rotate_left
    · exact in32_flag _
    rw [den_flag _ (Cil.test (E.int a < E.int b)) (by simp [Cil.test])]
    simp only [SVal.den, binop, Cil.binop, toInt_ofInt64 hv, toInt_ofInt64 hu]; rfl
  · split at h
    · rename_i r hf
      unfold flagTerm at hf
      split at hf
      · rename_i p q hp hq
        refine ⟨_, ?_, ?_, h⟩
        rotate_left
        · exact in32_flag r
        simp only [SVal.den, binop, logic_sound hp hq hf]; rfl
      · cases hf
    · split at h
      · rename_i r hr
        obtain ⟨e, ok⟩ := bit_sound32 hv hu hr
        exact ⟨_, by simp only [SVal.den, binop, e]; rfl, (show SVal.Ok E n (.i32 r) from ok), h⟩
      · exact h.elim
  · split at h
    · rename_i r hr
      obtain ⟨e, ok⟩ := bit_sound64 hv hu hr
      exact ⟨_, by simp only [SVal.den, binop, e]; rfl, (show SVal.Ok E n (.i64 r) from ok), h⟩
    · exact h.elim
  · exact h.elim

/-! ### Every width and sign -/

/-- `a` is the number on the stack with this signed reading. -/
theorem num_sound {n : Nat} {v : SVal} {w : Bool} {t : Term} (hv : v.Ok E n) (h : v.num = some (w, t)) :
    ∃ a, v.den E = .num a ∧ wide a = w ∧ signed a = E.int t ∧ unsigned a = E.int (t.unsigned w) := by
  cases v <;> simp only [SVal.num, Option.some.injEq, Prod.mk.injEq, reduceCtorEq] at h <;> obtain ⟨rfl, rfl⟩ := h
  · exact ⟨_, rfl, rfl, toInt_ofInt32 hv, by simp only [unsigned, Term.unsigned, Bool.false_eq_true, ite_false, int_mkUns32, toNat_ofInt32]⟩
  · exact ⟨_, rfl, rfl, toInt_ofInt64 hv, by simp only [unsigned, Term.unsigned, ite_true, int_mkUns64, toNat_ofInt64]⟩

theorem low_sound (n : Nat) (w : Bool) (t : Term) : (t.low w).den E = .num (bits w (E.int t)) ∧ (t.low w).Ok E n := by
  cases w
  · simp only [Term.low, bits, Bool.false_eq_true, ite_false, SVal.den, SVal.Ok, int_mkWrap32, ofInt32_wrap, true_and]
    unfold In32; omega
  · simp only [Term.low, bits, ite_true, SVal.den, SVal.Ok, int_mkWrap64, ofInt64_wrap, true_and]
    unfold In64; omega

theorem fits_sound (w : Bool) (t : Term) : E.prop (t.fits w) ↔ signedRange w (E.int t) = true := by
  cases w <;> simp [Term.fits, signedRange, In32, In64]

theorem numTerm_sound {op : NumOp} {w : Bool} {a b : Term} {x y : Cil.SVal} (hx : wide x = w) (hy : wide y = w) (ha : signed x = E.int a)
    (hb : signed y = E.int b) (hua : unsigned x = E.int (a.unsigned w)) (hub : unsigned y = E.int (b.unsigned w))
    (h : E.prop (numTerm op w a b).1) : numOp op x y = .ok (bits w (E.int (numTerm op w a b).2)) := by
  have zero (t : Term) : E.prop (t.mkEq (.lit 0)).mkNot ↔ E.int t ≠ 0 := by rw [prop_mkNot, prop_mkEq]; simp [Env.int]
  have range (t : Term) (h : E.prop ((Term.mkLe (.lit 0) t).mkAnd (Term.mkLt t (.lit (if w then 18446744073709551616 else 4294967296))))) :
      unsignedRange w (E.int t) = true := by
    rw [prop_mkAnd, prop_mkLe, prop_mkLt] at h
    simpa [unsignedRange, Env.int] using h
  unfold numOp
  rw [hx, hy, ha, hb, hua, hub]
  cases op <;> simp only [numTerm] at h ⊢
  · have := range _ h; rw [int_mkAdd] at this ⊢; simp only [this, ite_true]
  · have := range _ h; rw [int_mkSub] at this ⊢; simp only [this, ite_true]
  · have := range _ h; rw [int_mkMul] at this ⊢; simp only [this, ite_true]
  · rw [prop_mkAnd, zero, fits_sound, int_mkQuot] at h
    simp only [h.1, h.2, ite_true, ite_false, int_mkQuot]
  · rw [zero] at h; simp only [h, ite_true, ite_false, int_mkQuot]
  · rw [prop_mkAnd, zero, fits_sound, int_mkQuot] at h
    simp only [h.1, h.2, ite_true, ite_false, int_mkRem]
  · rw [zero] at h; simp only [h, ite_true, ite_false, int_mkRem]

theorem shiftTerm_sound {op : Shift} {w : Bool} {a : Term} {x : Cil.SVal} {n : Nat} (hx : wide x = w) (ha : signed x = E.int a)
    (hua : unsigned x = E.int (a.unsigned w)) (hn : n < if w then 64 else 32) :
    shiftOp op x n = some (bits w (E.int (shiftTerm op w a n))) := by
  unfold shiftOp
  rw [hx, ha, hua, ite_eq_left hn]
  cases op <;> simp [shiftTerm, Env.int]

theorem convertTerm_sound (to : NumTy) {w : Bool} {a : Term} {x : Cil.SVal} (ha : signed x = E.int a)
    (hua : unsigned x = E.int (a.unsigned w)) : convert to x = bits to.wide (E.int (convertTerm to w a)) := by
  unfold convert convertTerm
  rw [int_mkWrapTo]; split <;> simp [ha, hua]

/-! ## Slots -/

theorem accept_sound {k : Kind} {v : SVal} {ok : Term} (h : acceptTerm k v = some ok) (hp : E.prop ok) :
    k.accepts (v.den E) = true := by
  unfold acceptTerm at h
  split at h <;> try simp only [Option.some.injEq, reduceCtorEq] at h
  · rename_i t
    have : E.int t = 0 ∨ E.int t = 1 := by
      subst h; split at hp
      · rename_i p hf; rcases asFlag_int E hf with ⟨_, h⟩ | ⟨_, h⟩ <;> simp [h]
      · simpa [Env.prop, Env.int] using hp
    rcases this with h | h <;> simp [SVal.den, Kind.accepts, h]
  · rfl
  · rfl
  · rename_i t u
    split at h <;> cases h
    rename_i hw
    have hw : t.wide = false := by simpa using hw
    have full (hs : t.slot = NumTy.slot .i32) (b : BitVec 32) : t.slot.1 ≤ b.toInt ∧ b.toInt ≤ t.slot.2 := by
      rw [hs]; have := in32_toInt b; unfold In32 at this; simp only [NumTy.slot, NumTy.range]; omega
    have small (h : t.slot.1 ≤ E.int u ∧ E.int u ≤ t.slot.2) : t.slot.1 ≤ (BitVec.ofInt 32 (E.int u)).toInt ∧ (BitVec.ofInt 32 (E.int u)).toInt ≤ t.slot.2 := by
      rw [toInt_ofInt32]; exact h
      cases t <;> simp only [NumTy.wide, reduceCtorEq] at hw <;> simp only [NumTy.slot, NumTy.range] at h <;> unfold In32 <;> omega
    simp only [SVal.den, Kind.accepts, hw, Bool.not_false, Bool.true_and, decide_eq_true_eq]
    split at hp
    · rename_i h; rcases h with h | h
      · exact full h _
      · exact small (within_sound E h)
    · exact small ((prop_between E _ _).mp hp)
  · rename_i t u
    split at h <;> cases h
    rename_i hw
    have := in64_toInt (BitVec.ofInt 64 (E.int u)); unfold In64 at this
    simp only [SVal.den, Kind.accepts, hw, Bool.true_and, decide_eq_true_eq]
    cases t <;> simp only [NumTy.wide, reduceCtorEq] at hw <;> simp only [NumTy.slot, NumTy.range] <;> omega
  all_goals rfl

theorem acceptAll_sound {ks : List Kind} {vs : List SVal} {ok : Term} (h : acceptAllTerm ks vs = some ok) (hp : E.prop ok) :
    acceptAll ks (vs.map (SVal.den E)) = true := by
  induction ks generalizing vs ok with
  | nil => cases vs <;> simp_all [acceptAllTerm, acceptAll]
  | cons k ks ih =>
    cases vs with
    | nil => simp [acceptAllTerm] at h
    | cons v vs =>
      simp only [acceptAllTerm] at h
      split at h <;> simp only [Option.some.injEq, reduceCtorEq] at h
      rename_i p q h1 h2
      subst h; rw [prop_mkAnd] at hp
      simp [acceptAll, accept_sound h1 hp.1, ih h2 hp.2]

theorem den_szero (k : Kind) : (szero k).den E = k.zero := by
  cases k <;> simp only [szero, Kind.zero] <;> try split
  all_goals simp [SVal.den, Env.int]
theorem ok_szero (k : Kind) (n : Nat) : (szero k).Ok E n := by
  cases k <;> simp only [szero] <;> try split
  all_goals simp [SVal.Ok, Env.int, In32, In64]

theorem den_sunset (i : Image) (k : Kind) : (sunset i k).den E = i.unset k := by
  unfold sunset Image.unset; split
  · rfl
  · exact den_szero k
theorem ok_sunset (i : Image) (k : Kind) (n : Nat) : (sunset i k).Ok E n := by
  unfold sunset; split
  · trivial
  · exact ok_szero k n

/-! ## BigInteger -/

theorem AllOk.rest {n : Nat} {v : SVal} {vs : List SVal} (h : AllOk E n (v :: vs)) : AllOk E n vs := fun u hu => h u (List.mem_cons_of_mem _ hu)

theorem operand_sound {n : Nat} {b : Bool} {v : SVal} {t : Term} (hv : v.Ok E n) (h : v.operand b = some t) :
    (long b).accepts (v.den E) = true ∧ (v.den E).number = E.int t := by
  unfold SVal.operand at h
  split at h
  · split at h <;> cases h
    rename_i hb; subst hb
    exact ⟨rfl, toInt_ofInt64 hv⟩
  · split at h <;> cases h
    rename_i hb; simp only [Bool.not_eq_true] at hb; subst hb
    exact ⟨rfl, rfl⟩
  · cases h

/-- The members compute what the terms say. -/
theorem bigVC_sound {n : Nat} {op : BigOp} {stack : List SVal} {k : SVal → List SVal → VC} (hs : AllOk E n stack) (h : (bigVC op stack k).holds E) :
    ∃ v s, op.run (stack.map (SVal.den E)) = some (some (v.den E), s.map (SVal.den E)) ∧ v.Ok E n ∧ AllOk E n s ∧ (k v s).holds E := by
  have pop1 (x : Value) (s : List Value) : popArgs 1 (x :: s) = some ([x], s) := by simp [popArgs]
  have pop2 (x y : Value) (s : List Value) : popArgs 2 (y :: x :: s) = some ([x, y], s) := by simp [popArgs]
  unfold bigVC at h
  split at h
  · refine ⟨_, _, ?_, ?_, hs, h⟩ <;> simp [BigOp.run, BigOp.params, popArgs, acceptAll, BigOp.apply, SVal.den, SVal.Ok, Env.int]
  · have ha : In32 _ := hs _ (List.mem_cons_self ..)
    refine ⟨_, _, ?_, ?_, hs.rest, h⟩ <;>
      simp [BigOp.run, BigOp.params, pop1, acceptAll, Kind.accepts, BigOp.apply, SVal.den, SVal.Ok, Value.number, signed, toInt_ofInt32 ha]
  · have ha : In64 _ := hs _ (List.mem_cons_self ..)
    refine ⟨_, _, ?_, ?_, hs.rest, h⟩ <;>
      simp [BigOp.run, BigOp.params, pop1, acceptAll, Kind.accepts, BigOp.apply, SVal.den, SVal.Ok, Value.number, signed, toInt_ofInt64 ha]
  · rename_i wide a s
    obtain ⟨hf, h⟩ := need_sound h
    have hr := (fits_sound wide a).mp hf
    refine ⟨_, _, ?_, ?_, hs.rest, h⟩
    · cases wide <;> simp [BigOp.run, BigOp.params, pop1, acceptAll, Kind.accepts, BigOp.apply, SVal.den, Value.number, hr, bits]
    · cases wide <;> simpa [Term.fits, SVal.Ok] using hf
  · refine ⟨_, _, ?_, ?_, hs.rest, h⟩ <;>
      simp [BigOp.run, BigOp.params, pop1, acceptAll, Kind.accepts, BigOp.apply, SVal.den, SVal.Ok, Value.number, Env.int]
  · refine ⟨_, _, ?_, ?_, hs.rest.rest, h⟩ <;> simp [BigOp.run, BigOp.params, pop2, acceptAll, Kind.accepts, BigOp.apply, SVal.den, SVal.Ok, Value.number]
  · refine ⟨_, _, ?_, ?_, hs.rest.rest, h⟩ <;> simp [BigOp.run, BigOp.params, pop2, acceptAll, Kind.accepts, BigOp.apply, SVal.den, SVal.Ok, Value.number]
  · refine ⟨_, _, ?_, ?_, hs.rest.rest, h⟩ <;> simp [BigOp.run, BigOp.params, pop2, acceptAll, Kind.accepts, BigOp.apply, SVal.den, SVal.Ok, Value.number]
  · rename_i c left right b a s
    split at h
    · rename_i ta tb ha hb
      obtain ⟨a1, a2⟩ := operand_sound (hs a (by simp)) ha
      obtain ⟨b1, b2⟩ := operand_sound (hs b (by simp)) hb
      refine ⟨_, _, ?_, ?_, hs.rest.rest, h⟩
      rotate_left
      · exact in32_flag (orderTerm c ta tb)
      rw [den_flag (orderTerm c ta tb) (match c with
        | .eq => decide (E.int ta = E.int tb) | .ne => decide (E.int ta ≠ E.int tb) | .lt => decide (E.int ta < E.int tb)
        | .le => decide (E.int ta ≤ E.int tb) | .gt => decide (E.int ta > E.int tb) | .ge => decide (E.int ta ≥ E.int tb))
        (by cases c <;> simp [orderTerm])]
      simp only [BigOp.run, BigOp.params, List.length_cons, List.length_nil, List.map_cons, pop2, acceptAll, a1, b1, Bool.and_self, ite_true, BigOp.apply, a2, b2,
        List.map_nil, Nat.zero_add]
      cases c <;> rfl
    · exact h.elim
  · rename_i m a s
    refine ⟨_, _, ?_, ?_, hs.rest, h⟩
    rotate_left
    · exact in32_flag (a.mkEq (.lit m))
    rw [den_flag _ (decide (E.int a = m)) (by simp [Env.int])]
    simp [BigOp.run, BigOp.params, pop1, acceptAll, Kind.accepts, BigOp.apply, SVal.den, Value.number]
  · exact h.elim

/-! ## The path -/

def PathOk (E : Env) (path : List (Term × Bool)) : Prop := ∀ e ∈ path, (e.2 = true ↔ E.prop e.1)

theorem excludes_sound {p q : Term} (h : p.excludes q = true) (hp : E.prop p) : ¬ E.prop q := by
  unfold Term.excludes at h
  split at h
  · simp only [Bool.and_eq_true, bne_iff_ne, beq_iff_eq] at h
    obtain ⟨hne, rfl⟩ := h
    simp only [Env.prop, Env.int] at hp ⊢
    omega
  · cases h

theorem lookup_sound {path : List (Term × Bool)} (hp : PathOk E path) {q : Term} {b : Bool} (h : lookup path q = some b) :
    b = true ↔ E.prop q := by
  induction path with
  | nil => simp [lookup] at h
  | cons e rest ih =>
    obtain ⟨p, c⟩ := e
    simp only [lookup] at h
    split at h
    · cases h; subst_vars; exact hp _ (List.mem_cons_self ..)
    · split at h
      · rename_i hx
        cases h
        simp only [Bool.and_eq_true] at hx
        have := (hp _ (List.mem_cons_self ..)).mp hx.1
        simp [excludes_sound hx.2 this]
      · exact ih (fun e he => hp e (List.mem_cons_of_mem _ he)) h

theorem learn_sound {path : List (Term × Bool)} (hp : PathOk E path) {q : Term} {b : Bool} (h : b = true ↔ E.prop q) :
    PathOk E (learn path q b) := by
  induction q generalizing path b with
  | not p ih =>
    simp only [learn]; refine ih hp ?_
    simp only [Env.prop] at h
    cases b <;> simp_all
  | and p q ih1 ih2 =>
    cases b
    · exact entry hp h
    · simp only [Env.prop, true_iff] at h
      exact ih2 (ih1 hp (by simp [h.1])) (by simp [h.2])
  | or p q ih1 ih2 =>
    cases b
    · simp only [Env.prop, Bool.false_eq_true, false_iff, not_or] at h
      exact ih2 (ih1 hp (by simp [h.1])) (by simp [h.2])
    · exact entry hp h
  | _ => exact entry hp h
where
  entry {path : List (Term × Bool)} {q : Term} {b : Bool} (hp : PathOk E path) (h : b = true ↔ E.prop q) :
      PathOk E ((q, b) :: path) := by
    intro e he
    rcases List.mem_cons.mp he with rfl | he
    · exact h
    · exact hp e he

theorem decided_sound {path : List (Term × Bool)} (hp : PathOk E path) {q : Term} {b : Bool} (h : q.decided path = some b) : b = true ↔ E.prop q := by
  induction q generalizing b with
  | tt | ff => simp only [Term.decided] at h; cases h; simp [Env.prop]
  | not p ih =>
    simp only [Term.decided, Option.map_eq_some_iff] at h
    obtain ⟨a, ha, rfl⟩ := h
    have := ih ha
    cases a <;> simp_all [Env.prop]
  | and p q ih1 ih2 | or p q ih1 ih2 =>
    simp only [Term.decided] at h
    rcases hx : p.decided path with _ | _ | _ <;> rcases hy : q.decided path with _ | _ | _ <;> simp_all [Env.prop]
  | _ => exact lookup_sound hp h

theorem given_sound {w : SWorld} (hw : PathOk E w.path) {p : Term} {rest : Unit → VC} (h : (given w p rest).holds E) (hp : E.prop p) : (rest ()).holds E := by
  unfold given at h
  split at h
  · rename_i hf
    exact (Bool.false_ne_true ((decided_sound hw hf).mpr hp)).elim
  · exact h hp

theorem limit_sound {p t : Term} {b low : Bool} {n : Int} (h : p.limit b = some (t, low, n)) (hb : b = true ↔ E.prop p) : if low then n ≤ E.int t else E.int t ≤ n := by
  revert hb
  unfold Term.limit at h
  split at h <;> cases h <;> simp [Env.prop, Env.int] <;> omega

/-- The limits hold or do not hold together with the comparisons they come from. -/
theorem limit_complete {p t : Term} {low : Bool} {n : Int} (h : p.limit true = some (t, low, n)) (ht : if low then n ≤ E.int t else E.int t ≤ n) : E.prop p := by
  unfold Term.limit at h
  split at h <;> cases h <;> simp [Env.prop, Env.int] at ht ⊢ <;> first | contradiction | omega

theorem known_sound {path : List (Term × Bool)} (hp : PathOk E path) {q : Term} {b : Bool} (h : q.known path = some b) : b = true ↔ E.prop q := by
  unfold Term.known at h
  split at h
  · rename_i hd; cases h; exact decided_sound hp hd
  simp only [Option.bind_eq_some_iff] at h
  obtain ⟨⟨t, low, n⟩, hq, h⟩ := h
  obtain ⟨⟨p, c⟩, he, h⟩ := List.exists_of_findSome?_eq_some h
  simp only [Option.bind_eq_some_iff] at h
  obtain ⟨⟨u, low', m⟩, hl, h⟩ := h
  have h1 := limit_sound hl (hp _ he)
  unfold implies at h
  split at h <;> (rename_i ha hb; cases ha; cases hb; split at h <;> cases h; rename_i hc; simp only [Bool.and_eq_true, decide_eq_true_eq, beq_iff_eq] at hc; obtain ⟨hc, rfl⟩ := hc; simp at h1)
  · simp only [true_iff]; exact limit_complete hq (by simp; omega)
  · simp only [true_iff]; exact limit_complete hq (by simp; omega)
  · simp only [Bool.false_eq_true, false_iff]; intro hx; have := limit_sound hq (b := true) (by simpa using hx); simp at this; omega
  · simp only [Bool.false_eq_true, false_iff]; intro hx; have := limit_sound hq (b := true) (by simpa using hx); simp at this; omega

theorem choose_sound (c a b : Term) : E.int (c.choose a b) = E.int (.ite c a b) := by
  have turned {p q : Term} (h : E.prop q ↔ ¬ E.prop p) {x y : Term} : E.int (.ite q x y) = E.int (.ite p y x) := by
    by_cases hp : E.prop p <;> simp [Env.int, h, hp]
  unfold Term.choose
  split
  · rename_i x y
    exact (turned (q := .lt y x) (p := .le x y) (by simp only [Env.prop]; omega)).trans (turned (by simp [Env.prop])).symm
  · exact (turned (by simp [Env.prop])).symm
  · exact (turned (by simp [Env.prop])).symm
  · exact turned (by simp only [Env.prop]; omega)
  · rfl

theorem under_sound {path : List (Term × Bool)} (hp : PathOk E path) (t : Term) : E.int (t.under path) = E.int t := by
  induction t with
  | ite c a b _ ha hb =>
    simp only [Term.under]
    split
    · rename_i h; have := (known_sound hp h).mp rfl; simp only [Env.int, ha, this, ite_true]
    · rename_i h; have : ¬ E.prop c := fun hc => Bool.false_ne_true ((known_sound hp h).mpr hc)
      simp only [Env.int, hb, this, ite_false]
    · rw [choose_sound]; simp only [Env.int, ha, hb]
  | flag p =>
    simp only [Term.under]
    split
    · rename_i b h; have := known_sound hp h; cases b <;> simp_all [Env.int]
    · rw [choose_sound]; simp only [Env.int]
  | add a b ha hb => simp only [Term.under, int_mkAdd, ha, hb, Env.int]
  | sub a b ha hb => simp only [Term.under, ha, hb, Env.int]
  | mul a b ha hb => simp only [Term.under, ha, hb, Env.int]
  | wrap32 a ha => simp only [Term.under, int_mkWrap32, ha, Env.int]
  | wrap64 a ha => simp only [Term.under, int_mkWrap64, ha, Env.int]
  | _ => rfl

theorem leastAndMost_sound {t : Term} {path : List (Term × Bool)} (hp : PathOk E path) :
    (∀ l, (leastAndMost t path).1 = some l → l ≤ E.int t) ∧ (∀ h, (leastAndMost t path).2 = some h → E.int t ≤ h) := by
  induction path with
  | nil => simp [leastAndMost]
  | cons e rest ih =>
    obtain ⟨ih1, ih2⟩ := ih (fun e he => hp e (List.mem_cons_of_mem _ he))
    simp only [leastAndMost]
    split
    · rename_i u low n hl
      have hn := limit_sound hl (hp e (List.mem_cons_self ..))
      split
      · rename_i hu; subst hu
        split <;> rename_i hlow <;> simp [hlow] at hn
        · refine ⟨fun l h => ?_, ih2⟩
          cases h; cases hx : (leastAndMost u rest).1 with
          | none => exact hn
          | some x => have := ih1 x hx; simp only [Option.elim]; omega
        · refine ⟨ih1, fun l h => ?_⟩
          cases h; cases hx : (leastAndMost u rest).2 with
          | none => exact hn
          | some x => have := ih2 x hx; simp only [Option.elim]; omega
      · exact ⟨ih1, ih2⟩
    · exact ⟨ih1, ih2⟩

theorem range_sound {path : List (Term × Bool)} (hp : PathOk E path) {t : Term} {lo hi : Int} (h : t.range path = some (lo, hi)) : lo ≤ E.int t ∧ E.int t ≤ hi := by
  have other {t : Term} {lo hi : Int} (h : (match t.bounds with
      | some b => some b
      | none => match leastAndMost t path with
        | (some l, some h) => some (l, h)
        | _ => none) = some (lo, hi)) : lo ≤ E.int t ∧ E.int t ≤ hi := by
    split at h
    · rename_i hb; cases h; exact bounds_sound E hb
    · split at h
      · rename_i hl; cases h
        have := leastAndMost_sound (t := t) hp; rw [hl] at this
        exact ⟨this.1 _ rfl, this.2 _ rfl⟩
      · cases h
  induction t generalizing lo hi with
  | div a k ih =>
    simp only [Term.range] at h; split at h
    · rename_i ha; split at h <;> cases h
      have := ih ha
      simp only [Env.int]; exact ⟨Int.ediv_le_ediv (by omega) this.1, Int.ediv_le_ediv (by omega) this.2⟩
    · cases h
  | add a b iha ihb =>
    simp only [Term.range] at h; split at h <;> cases h
    rename_i ha hb; have := iha ha; have := ihb hb; simp only [Env.int]; omega
  | sub a b iha ihb =>
    simp only [Term.range] at h; split at h <;> cases h
    rename_i ha hb; have := iha ha; have := ihb hb; simp only [Env.int]; omega
  | mul a b iha ihb =>
    cases b
    case lit =>
      simp only [Term.range] at h
      split at h
      · rename_i ha; split at h <;> cases h
        have := iha ha; simp only [Env.int]
        exact ⟨Int.mul_le_mul_of_nonneg_right this.1 (by omega), Int.mul_le_mul_of_nonneg_right this.2 (by omega)⟩
      · cases h
    all_goals exact other h
  | ite p a b _ iha ihb =>
    simp only [Term.range] at h; split at h <;> cases h
    rename_i ha hb; have := iha ha; have := ihb hb; simp only [Env.int]; split <;> omega
  | _ => exact other h

/-- What the path and the terms decide holds. -/
theorem settle_sound {p : Term} : ∀ {path : List (Term × Bool)}, PathOk E path → E.prop (p.settle path) → E.prop p := by
  induction p with
  | and p q hp hq => intro path hk; simp only [Term.settle, prop_mkAnd, Env.prop]; exact fun ⟨h, h'⟩ => ⟨hp hk h, hq hk h'⟩
  | or p q hp hq =>
    intro path hk; simp only [Term.settle, prop_mkOr, Env.prop]
    intro h
    by_cases h' : E.prop p
    · exact .inl h'
    · exact .inr (hq (learn_sound hk (by simp [h'])) (h.resolve_left fun h => h' (hp hk h)))
  | le a b =>
    intro path hk
    have ha' := under_sound hk a; have hb' := under_sound hk b
    simp only [Term.settle]
    split
    · split
      · rename_i ha hb h; intro _; have := range_sound hk ha; have := range_sound hk hb; simp only [Env.prop]; omega
      · simp only [Env.prop, ha', hb']; exact id
    · simp only [Env.prop, ha', hb']; exact id
  | lt a b =>
    intro path hk
    have ha' := under_sound hk a; have hb' := under_sound hk b
    simp only [Term.settle]
    split
    · split
      · rename_i ha hb h; intro _; have := range_sound hk ha; have := range_sound hk hb; simp only [Env.prop]; omega
      · simp only [Env.prop, ha', hb']; exact id
    · simp only [Env.prop, ha', hb']; exact id
  | eq a b =>
    intro path hk
    have ha' := under_sound hk a; have hb' := under_sound hk b
    simp only [Term.settle]
    split
    · rename_i h; intro _; rw [h] at ha'; simp only [Env.prop]; exact ha'.symm.trans hb'
    · simp only [Env.prop, ha', hb']; exact id
  | _ =>
    intro path hk; simp only [Term.settle]
    split
    · rename_i h; exact fun _ => (decided_sound hk h).mp rfl
    · exact id

theorem pruned_sound : ∀ {v : VC} {E : Env} {path : List (Term × Bool)}, PathOk E path → (v.pruned path).holds E → v.holds E := by
  intro v
  induction v with
  | done => intro E path hk h; exact settle_sound hk h
  | fail => intro E path hk h; exact h
  | need p v ih =>
    intro E path hk h
    have next (hp : E.prop p) := learn_sound hk (q := p) (b := true) (by simp [hp])
    simp only [VC.pruned] at h
    split at h
    · rename_i hs; have hp := settle_sound (p := p) hk (by rw [hs]; trivial); exact ⟨hp, fun _ => ih (next hp) h⟩
    · have hp := settle_sound hk h.1; exact ⟨hp, fun _ => ih (next hp) (h.2 h.1)⟩
  | assume p v ih =>
    intro E path hk h hp
    refine ih (learn_sound hk (q := p) (b := true) (by simp [hp])) ?_
    simp only [VC.pruned] at h
    split at h
    · rename_i hv; rw [hv]; exact h
    · exact h hp
  | fork p a b iha ihb =>
    intro E path hk h
    have yes (hp : E.prop p) := learn_sound hk (q := p) (b := true) (by simp [hp])
    have no (hp : ¬ E.prop p) := learn_sound hk (q := p) (b := false) (by simp [hp])
    simp only [VC.pruned] at h
    split at h
    · rename_i ha hb; exact ⟨fun hp => iha (yes hp) (by rw [ha]; exact h), fun hp => ihb (no hp) (by rw [hb]; exact h)⟩
    · rename_i ha _; exact ⟨fun hp => iha (yes hp) (by rw [ha]; trivial), fun hp => ihb (no hp) (h ((prop_mkNot ..).mpr hp))⟩
    · rename_i hb _; exact ⟨fun hp => iha (yes hp) (h hp), fun hp => ihb (no hp) (by rw [hb]; trivial)⟩
    · exact ⟨fun hp => iha (yes hp) (h.1 hp), fun hp => ihb (no hp) (h.2 hp)⟩
  | all b v hb ih => intro E path hk h; exact ⟨fun i hi => hb (path := []) (fun _ he => absurd he List.not_mem_nil) (h.1 i hi), ih hk h.2⟩

theorem prune_sound {v : VC} {E : Env} (h : v.prune.holds E) : v.holds E := pruned_sound (path := []) (fun _ he => absurd he List.not_mem_nil) h

end Selvage.Program
