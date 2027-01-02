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
  | .built n l => .built (E.int n, BitVec.ofInt 32 (E.int l))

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
  | .built _ l => 0 ≤ E.int l ∧ E.int l ≤ 0x7FFFFFFF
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
  · refine ⟨_, _, ?_, ?_, hs, h⟩ <;> simp [BigOp.run, BigOp.covers, BigOp.params, popArgs, acceptAll, BigOp.apply, SVal.den, SVal.Ok, Env.int]
  · have ha : In32 _ := hs _ (List.mem_cons_self ..)
    refine ⟨_, _, ?_, ?_, hs.rest, h⟩ <;>
      simp [BigOp.run, BigOp.covers, BigOp.params, pop1, acceptAll, Kind.accepts, BigOp.apply, SVal.den, SVal.Ok, Value.number, signed, toInt_ofInt32 ha]
  · have ha : In64 _ := hs _ (List.mem_cons_self ..)
    refine ⟨_, _, ?_, ?_, hs.rest, h⟩ <;>
      simp [BigOp.run, BigOp.covers, BigOp.params, pop1, acceptAll, Kind.accepts, BigOp.apply, SVal.den, SVal.Ok, Value.number, signed, toInt_ofInt64 ha]
  · rename_i wide a s
    obtain ⟨hf, h⟩ := need_sound h
    have hr := (fits_sound wide a).mp hf
    refine ⟨_, _, ?_, ?_, hs.rest, h⟩
    · cases wide <;> simp [BigOp.run, BigOp.covers, BigOp.params, pop1, acceptAll, Kind.accepts, BigOp.apply, SVal.den, Value.number, hr, bits]
    · cases wide <;> simpa [Term.fits, SVal.Ok] using hf
  · refine ⟨_, _, ?_, ?_, hs.rest, h⟩ <;>
      simp [BigOp.run, BigOp.covers, BigOp.params, pop1, acceptAll, Kind.accepts, BigOp.apply, SVal.den, SVal.Ok, Value.number, Env.int]
  · refine ⟨_, _, ?_, ?_, hs.rest.rest, h⟩ <;> simp [BigOp.run, BigOp.covers, BigOp.params, pop2, acceptAll, Kind.accepts, BigOp.apply, SVal.den, SVal.Ok, Value.number]
  · refine ⟨_, _, ?_, ?_, hs.rest.rest, h⟩ <;> simp [BigOp.run, BigOp.covers, BigOp.params, pop2, acceptAll, Kind.accepts, BigOp.apply, SVal.den, SVal.Ok, Value.number]
  · refine ⟨_, _, ?_, ?_, hs.rest.rest, h⟩ <;> simp [BigOp.run, BigOp.covers, BigOp.params, pop2, acceptAll, Kind.accepts, BigOp.apply, SVal.den, SVal.Ok, Value.number]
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
      simp only [BigOp.run, BigOp.covers, BigOp.params, List.length_cons, List.length_nil, List.map_cons, pop2, acceptAll, a1, b1, Bool.and_self, ite_true, BigOp.apply, a2, b2,
        List.map_nil, Nat.zero_add]
      cases c <;> rfl
    · exact h.elim
  · rename_i m a s
    refine ⟨_, _, ?_, ?_, hs.rest, h⟩
    rotate_left
    · exact in32_flag (a.mkEq (.lit m))
    rw [den_flag _ (decide (E.int a = m)) (by simp [Env.int])]
    simp [BigOp.run, BigOp.covers, BigOp.params, pop1, acceptAll, Kind.accepts, BigOp.apply, SVal.den, Value.number]
  · refine ⟨_, _, ?_, ?_, hs, h⟩ <;> simp [BigOp.run, BigOp.covers, BigOp.params, popArgs, acceptAll, BigOp.apply, SVal.den, SVal.Ok, Env.int]
  · have ha : In32 _ := hs _ (List.mem_cons_self ..)
    refine ⟨_, _, ?_, ?_, hs.rest, h⟩ <;>
      simp [BigOp.run, BigOp.covers, BigOp.params, pop1, acceptAll, Kind.accepts, BigOp.apply, SVal.den, SVal.Ok, Value.number, signed, toInt_ofInt32 ha, Env.int]
  · have ha : In32 _ := hs _ (List.mem_cons_self ..)
    refine ⟨_, _, ?_, ?_, hs.rest, h⟩ <;>
      simp [BigOp.run, BigOp.covers, BigOp.params, pop1, acceptAll, Kind.accepts, BigOp.apply, SVal.den, SVal.Ok, Value.number, signed, toInt_ofInt32 ha, Env.int]
  · have ha : In64 _ := hs _ (List.mem_cons_self ..)
    refine ⟨_, _, ?_, ?_, hs.rest, h⟩ <;>
      simp [BigOp.run, BigOp.covers, BigOp.params, pop1, acceptAll, Kind.accepts, BigOp.apply, SVal.den, SVal.Ok, Value.number, signed, toInt_ofInt64 ha, Env.int]
  · have ha : In64 _ := hs _ (List.mem_cons_self ..)
    refine ⟨_, _, ?_, ?_, hs.rest, h⟩ <;>
      simp [BigOp.run, BigOp.covers, BigOp.params, pop1, acceptAll, Kind.accepts, BigOp.apply, SVal.den, SVal.Ok, Value.number, signed, toInt_ofInt64 ha, Env.int]
  · have ha : In32 _ := hs _ (List.mem_cons_self ..)
    refine ⟨_, _, ?_, ?_, hs.rest, h⟩ <;>
      simp [BigOp.run, BigOp.covers, BigOp.params, pop1, acceptAll, Kind.accepts, BigOp.apply, SVal.den, SVal.Ok, Value.number, signed, toInt_ofInt32 ha, Env.int, int_mkUns32]
  · have ha : In64 _ := hs _ (List.mem_cons_self ..)
    refine ⟨_, _, ?_, ?_, hs.rest, h⟩ <;>
      simp [BigOp.run, BigOp.covers, BigOp.params, pop1, acceptAll, Kind.accepts, BigOp.apply, SVal.den, SVal.Ok, Value.number, signed, toInt_ofInt64 ha, Env.int, int_mkUns64]
  · rename_i scale negative hi mid lo s
    split at h
    · rename_i hc
      have h5 : In32 _ := hs _ (List.mem_cons_self ..)
      have h4 : In32 _ := hs.rest _ (List.mem_cons_self ..)
      have h3 : In32 _ := hs.rest.rest _ (List.mem_cons_self ..)
      have h2 : In32 _ := hs.rest.rest.rest _ (List.mem_cons_self ..)
      have h1 : In32 _ := hs.rest.rest.rest.rest _ (List.mem_cons_self ..)
      simp only [Env.int] at h1 h2 h3 h4 h5
      have pop5 (a b c d e : Value) (s : List Value) : popArgs 5 (e :: d :: c :: b :: a :: s) = some ([a, b, c, d, e], s) := by simp [popArgs]
      refine ⟨_, _, ?_, ?_, hs.rest.rest.rest.rest.rest, h⟩
      · have hb : (BitVec.ofInt 32 negative == 0 || BitVec.ofInt 32 negative == 1) = true := by rcases hc.2.2 with rfl | rfl <;> decide
        have h255 : scale ≤ 255 := by omega
        simp [BigOp.run, BigOp.covers, BigOp.params, pop5, acceptAll, Kind.accepts, NumTy.wide, NumTy.slot, NumTy.range, BigOp.apply, SVal.den, Value.number, signed, Env.int,
          toInt_ofInt32 h1, toInt_ofInt32 h2, toInt_ofInt32 h3, toInt_ofInt32 h4, toInt_ofInt32 h5, hc.1, hc.2.1, h255]
        exact fun hn => (by simpa using hb : BitVec.ofInt 32 negative = 0#32 ∨ BitVec.ofInt 32 negative = 1#32).resolve_left hn
      · trivial
    · exact h.elim
  · refine ⟨_, _, ?_, ?_, hs.rest, h⟩ <;>
      simp [BigOp.run, BigOp.covers, BigOp.params, pop1, acceptAll, Kind.accepts, BigOp.apply, SVal.den, SVal.Ok, Value.number, Env.int]
  · obtain ⟨hf, h⟩ := need_sound h
    have hr := round_fits E hf
    rw [int_mkAdd] at hr
    refine ⟨_, _, ?_, ?_, hs.rest.rest, h⟩ <;>
      simp [BigOp.run, BigOp.covers, BigOp.params, pop2, acceptAll, Kind.accepts, BigOp.apply, SVal.den, SVal.Ok, Value.number, int_mkDec, hr]
  · obtain ⟨hf, h⟩ := need_sound h
    have hr := round_fits E hf
    rw [int_mkSub] at hr
    refine ⟨_, _, ?_, ?_, hs.rest.rest, h⟩ <;>
      simp [BigOp.run, BigOp.covers, BigOp.params, pop2, acceptAll, Kind.accepts, BigOp.apply, SVal.den, SVal.Ok, Value.number, int_mkDec, hr]
  · rename_i c b a s
    refine ⟨_, _, ?_, ?_, hs.rest.rest, h⟩
    rotate_left
    · exact in32_flag (orderTerm c a b)
    rw [den_flag (orderTerm c a b) (orders c (E.int a) (E.int b)) (by cases c <;> simp [orderTerm, orders])]
    simp [BigOp.run, BigOp.covers, BigOp.params, pop2, acceptAll, Kind.accepts, BigOp.apply, SVal.den, Value.number]
  · exact h.elim

/-! ## The path -/

def PathOk (E : Env) (path : List (Term × Bool)) : Prop := ∀ e ∈ path, (e.2 = true ↔ E.prop e.1)

theorem PathOk.entry {path : List (Term × Bool)} {q : Term} {b : Bool} (hp : PathOk E path) (h : b = true ↔ E.prop q) : PathOk E ((q, b) :: path) := by
  intro e he
  rcases List.mem_cons.mp he with rfl | he
  · exact h
  · exact hp e he

theorem leInt_iff {a b : Int} : leInt a b = true ↔ a ≤ b := by
  cases a <;> cases b <;> simp only [leInt, Nat.ble_eq, Bool.false_eq_true, false_iff, true_iff, Int.ofNat_eq_natCast, Int.negSucc_eq] <;> omega
theorem leInt_false {a b : Int} : leInt a b = false ↔ b < a := by
  rw [← Bool.not_eq_true, leInt_iff]; omega
theorem eqInt_iff {a b : Int} : eqInt a b = true ↔ a = b := by
  cases a <;> cases b <;> simp only [eqInt, Nat.beq_eq, Bool.false_eq_true, false_iff, Int.ofNat_eq_natCast, Int.negSucc_eq] <;> omega
theorem eqInt_false {a b : Int} : eqInt a b = false ↔ a ≠ b := by
  rw [← Bool.not_eq_true, eqInt_iff]

theorem bif_false {a b : Bool} : (bif a then b else false) = true ↔ a = true ∧ b = true := by cases a <;> simp

theorem together_sound {a b : Option Nat} (h : together a b = true) : a = b := by
  cases a <;> cases b <;> simp_all [together]

theorem loc_alike {a b : Loc} (h : a.alike b = true) : a = b := by
  fun_induction Loc.alike a b <;> simp_all [eqInt_iff]
  exact together_sound ‹_›

theorem alike_sound {a b : Term} (h : a.alike b = true) : a = b := by
  fun_induction Term.alike a b <;> grind [loc_alike, together_sound, eqInt_iff, Nat.eq_of_beq_eq_true]

theorem lookup_sound {path : List (Term × Bool)} (hp : PathOk E path) {q : Term} {b : Bool} (h : lookup path q = some b) :
    b = true ↔ E.prop q := by
  induction path with
  | nil => simp [lookup] at h
  | cons e rest ih =>
    obtain ⟨p, c⟩ := e
    simp only [lookup] at h
    cases hx : p.alike q <;> simp only [hx, Bool.cond_true, Bool.cond_false] at h
    · exact ih (fun e he => hp e (List.mem_cons_of_mem _ he)) h
    · cases h; rw [← alike_sound hx]; exact hp _ (List.mem_cons_self ..)

/-! ## The bounds of a number on a path -/

/-- The number is in the range. -/
def Range.Has (r : Range) (x : Int) : Prop := (∀ l, r.lo = some l → l ≤ x) ∧ (∀ h, r.hi = some h → x ≤ h) ∧ ∀ n ∈ r.others, x ≠ n

theorem has_any (x : Int) : Range.any.Has x := by simp [Range.Has, Range.any]
theorem has_one (x : Int) : (⟨some x, some x, []⟩ : Range).Has x := by simp [Range.Has]
theorem has_two {l h x : Int} (h1 : l ≤ x) (h2 : x ≤ h) : (⟨some l, some h, []⟩ : Range).Has x := by simp [Range.Has, h1, h2]

theorem listed_sound {n : Int} {no : List Int} (h : listed n no = true) : n ∈ no := by
  induction no with
  | nil => simp [listed] at h
  | cons m rest ih =>
    simp only [listed] at h
    cases hx : eqInt m n <;> simp only [hx, Bool.cond_true, Bool.cond_false] at h
    · exact List.mem_cons_of_mem _ (ih h)
    · rw [eqInt_iff.mp hx]; exact List.mem_cons_self ..

theorem has_above {r : Range} {n x : Int} (h : r.Has x) (hn : n ≤ x) : (r.above n).Has x := by
  obtain ⟨lo, hi, no⟩ := r
  unfold Range.above
  split
  · rename_i e; cases e; simp_all [Range.Has]
  · rename_i e; cases e
    cases leInt n _ <;> simp_all [Range.Has]

theorem has_below {r : Range} {n x : Int} (h : r.Has x) (hn : x ≤ n) : (r.below n).Has x := by
  obtain ⟨lo, hi, no⟩ := r
  unfold Range.below
  split
  · rename_i e; cases e; simp_all [Range.Has]
  · rename_i e; cases e
    cases leInt _ n <;> simp_all [Range.Has]

theorem has_except {r : Range} {n x : Int} (h : r.Has x) (hn : x ≠ n) : (r.except n).Has x := by
  obtain ⟨lo, hi, no⟩ := r
  obtain ⟨h1, h2, h3⟩ := h
  have h3' : ∀ m ∈ n :: no, x ≠ m := fun m hm => (List.mem_cons.mp hm).elim (fun e => e ▸ hn) (h3 m)
  unfold Range.except
  split
  · rename_i l hi no e; cases e
    have hl := h1 l rfl
    cases hx : eqInt l n <;> simp only [Bool.cond_true, Bool.cond_false]
    · split
      · rename_i h
        have hh := h2 h rfl
        cases hy : eqInt h n <;> simp only [Bool.cond_true, Bool.cond_false]
        · exact ⟨h1, h2, h3'⟩
        · rw [eqInt_iff] at hy; exact ⟨h1, by intro m hm; cases hm; omega, h3⟩
      · exact ⟨h1, h2, h3'⟩
    · rw [eqInt_iff] at hx; exact ⟨by intro m hm; cases hm; omega, h2, h3⟩
  · rename_i h no e; cases e
    have hh := h2 h rfl
    cases hy : eqInt h n <;> simp only [Bool.cond_true, Bool.cond_false]
    · exact ⟨h1, h2, h3'⟩
    · rw [eqInt_iff] at hy; exact ⟨h1, by intro m hm; cases hm; omega, h3⟩
  · rename_i e; cases e; exact ⟨h1, h2, h3'⟩

theorem has_after {t p : Term} {r : Range} {b : Bool} (h : r.Has (E.int t)) (hp : b = true ↔ E.prop p) : (Range.after t r p b).Has (E.int t) := by
  unfold Range.after
  split
  case h_13 => exact h
  all_goals
    rename_i a n
    cases hx : t.alike a <;> simp only [Bool.cond_true, Bool.cond_false]
    · exact h
    · cases alike_sound hx
      simp only [Env.prop, Env.int, true_iff, Bool.false_eq_true, false_iff] at hp
      first
        | (rw [hp]; exact has_one _)
        | (rw [← hp]; exact has_one _)
        | exact has_except h (by omega)
        | exact has_below h (by omega)
        | exact has_above h (by omega)

theorem has_along {path : List (Term × Bool)} (hp : PathOk E path) {t : Term} {r : Range} (h : r.Has (E.int t)) : (Range.along t r path).Has (E.int t) := by
  induction path with
  | nil => exact h
  | cons e rest ih =>
    have := ih (fun e he => hp e (List.mem_cons_of_mem _ he))
    unfold Range.along
    exact has_after this (hp e (List.mem_cons_self ..))

theorem both_some {f : Int → Int → Int} {a b : Option Int} {n : Int} (h : both f a b = some n) : ∃ x y, a = some x ∧ b = some y ∧ f x y = n := by
  cases a <;> cases b <;> simp_all [both]

theorem has_hull {r s : Range} {x : Int} (h : r.Has x ∨ s.Has x) : (r.hull s).Has x := by
  obtain ⟨l, u, no⟩ := r; obtain ⟨l', u', no'⟩ := s
  refine ⟨fun n hn => ?_, fun n hn => ?_, by intro n hn; cases hn⟩
  all_goals
    obtain ⟨a, b, rfl, rfl, rfl⟩ := both_some hn
    cases hx : leInt a b <;> simp only [Bool.cond_true, Bool.cond_false] <;> first | rw [leInt_iff] at hx | rw [leInt_false] at hx
    all_goals
      rcases h with h | h
      all_goals
        first
          | (have := h.1 _ rfl; omega)
          | (have := h.2.1 _ rfl; omega)

theorem has_kept {r : Range} {lo hi x y : Int} (h : r.Has x) (h1 : lo ≤ y) (h2 : y ≤ hi) (he : lo ≤ x → x ≤ hi → y = x) : (r.kept lo hi).Has y := by
  unfold Range.kept
  split
  · rename_i l u no
    cases hx : (leInt lo l && leInt u hi) <;> simp only [Bool.cond_true, Bool.cond_false]
    · exact has_two h1 h2
    · rw [Bool.and_eq_true, leInt_iff, leInt_iff] at hx
      have hl := h.1 _ rfl; have hu := h.2.1 _ rfl
      rw [he (by omega) (by omega)]; exact has_two hl hu
  · exact has_two h1 h2

theorem beyond_up {no : List Int} {x : Int} (hx : ∀ n ∈ no, x ≠ n) {count : List Int} {n : Int} (h : n ≤ x) : beyond 1 n no count ≤ x := by
  induction count generalizing n with
  | nil => exact h
  | cons _ rest ih =>
    unfold beyond
    cases hh : listed n no <;> simp only [Bool.cond_true, Bool.cond_false]
    · exact h
    · have := hx n (listed_sound hh); exact ih (by omega)

theorem beyond_down {no : List Int} {x : Int} (hx : ∀ n ∈ no, x ≠ n) {count : List Int} {n : Int} (h : x ≤ n) : x ≤ beyond (-1) n no count := by
  induction count generalizing n with
  | nil => exact h
  | cons _ rest ih =>
    unfold beyond
    cases hh : listed n no <;> simp only [Bool.cond_true, Bool.cond_false]
    · exact h
    · have := hx n (listed_sound hh); exact ih (by omega)

theorem has_meet {r s : Range} {x : Int} (h : r.Has x) (h' : s.Has x) : (r.meet s).Has x := by
  obtain ⟨l, u, no⟩ := r; obtain ⟨l', u', no'⟩ := s
  obtain ⟨h1, h2, h3⟩ := h; obtain ⟨g1, g2, -⟩ := h'
  refine ⟨fun n hn => ?_, fun n hn => ?_, h3⟩
  · simp only [Range.meet] at hn
    split at hn
    · rename_i a b
      cases hx : leInt b a <;> simp only [hx, Bool.cond_true, Bool.cond_false] at hn <;> cases hn
      · exact beyond_up h3 (g1 _ rfl)
      · exact h1 _ rfl
    · cases hn; exact beyond_up h3 (g1 _ rfl)
    · exact h1 _ hn
  · simp only [Range.meet] at hn
    split at hn
    · rename_i a b
      cases hx : leInt a b <;> simp only [hx, Bool.cond_true, Bool.cond_false] at hn <;> cases hn
      · exact beyond_down h3 (g2 _ rfl)
      · exact h2 _ rfl
    · cases hn; exact beyond_down h3 (g2 _ rfl)
    · exact h2 _ hn

theorem atMost_sound {r : Range} {n x : Int} (h : r.Has x) {b : Bool} (hb : r.atMost n = some b) : b = true ↔ x ≤ n := by
  obtain ⟨h1, h2, -⟩ := h
  unfold Range.atMost at hb
  split at hb
  · rename_i lo u no
    have hu := h2 _ rfl
    cases hx : leInt u n <;> simp only [hx, Bool.cond_true, Bool.cond_false] at hb
    · split at hb
      · rename_i l
        have hl := h1 _ rfl
        cases hy : leInt l n <;> simp only [hy, Bool.cond_true, Bool.cond_false] at hb <;> cases hb
        rw [leInt_false] at hy; simp; omega
      · cases hb
    · cases hb; rw [leInt_iff] at hx; simp; omega
  · rename_i l no
    have hl := h1 _ rfl
    cases hy : leInt l n <;> simp only [hy, Bool.cond_true, Bool.cond_false] at hb <;> cases hb
    rw [leInt_false] at hy; simp; omega
  · cases hb

theorem is_sound {r : Range} {n x : Int} (h : r.Has x) {b : Bool} (hb : r.is n = some b) : b = true ↔ x = n := by
  obtain ⟨h1, h2, h3⟩ := h
  have hno {no : List Int} (h3 : ∀ m ∈ no, x ≠ m) (hb : (bif listed n no then some false else none) = some b) : b = true ↔ x = n := by
    cases hh : listed n no <;> simp only [hh, Bool.cond_true, Bool.cond_false] at hb <;> cases hb
    simpa using h3 n (listed_sound hh)
  unfold Range.is at hb
  split at hb
  · rename_i l u no
    have hl := h1 _ rfl; have hu := h2 _ rfl
    cases hx : (leInt l n && leInt n u) <;> simp only [hx, Bool.cond_true, Bool.cond_false] at hb
    · cases hb; rw [Bool.and_eq_false_iff, leInt_false, leInt_false] at hx; simp only [Bool.false_eq_true, false_iff]; omega
    · cases hy : eqInt l u <;> simp only [hy, Bool.cond_true, Bool.cond_false] at hb
      · exact hno h3 hb
      · cases hb; rw [Bool.and_eq_true, leInt_iff, leInt_iff] at hx; rw [eqInt_iff] at hy; simp only [true_iff]; omega
  · rename_i l no
    have hl := h1 _ rfl
    cases hx : leInt l n <;> simp only [hx, Bool.cond_true, Bool.cond_false] at hb
    · cases hb; rw [leInt_false] at hx; simp only [Bool.false_eq_true, false_iff]; omega
    · exact hno h3 hb
  · rename_i u no
    have hu := h2 _ rfl
    cases hx : leInt n u <;> simp only [hx, Bool.cond_true, Bool.cond_false] at hb
    · cases hb; rw [leInt_false] at hx; simp only [Bool.false_eq_true, false_iff]; omega
    · exact hno h3 hb
  · exact hno h3 hb

theorem has_sum {r s : Range} {x y : Int} (h : r.Has x) (h' : s.Has y) : (⟨both (· + ·) r.lo s.lo, both (· + ·) r.hi s.hi, []⟩ : Range).Has (x + y) := by
  refine ⟨fun n hn => ?_, fun n hn => ?_, by intro n hn; cases hn⟩
  · obtain ⟨a, b, ha, hb, rfl⟩ := both_some hn; have := h.1 a ha; have := h'.1 b hb; omega
  · obtain ⟨a, b, ha, hb, rfl⟩ := both_some hn; have := h.2.1 a ha; have := h'.2.1 b hb; omega
theorem has_difference {r s : Range} {x y : Int} (h : r.Has x) (h' : s.Has y) : (⟨both (· - ·) r.lo s.hi, both (· - ·) r.hi s.lo, []⟩ : Range).Has (x - y) := by
  refine ⟨fun n hn => ?_, fun n hn => ?_, by intro n hn; cases hn⟩
  · obtain ⟨a, b, ha, hb, rfl⟩ := both_some hn; have := h.1 a ha; have := h'.2.1 b hb; omega
  · obtain ⟨a, b, ha, hb, rfl⟩ := both_some hn; have := h.2.1 a ha; have := h'.1 b hb; omega
/-- What keeps the order takes bounds to bounds. -/
theorem has_map {r : Range} {x : Int} (h : r.Has x) {f : Int → Int} (hf : ∀ a b, a ≤ b → f a ≤ f b) : (⟨r.lo.map f, r.hi.map f, []⟩ : Range).Has (f x) := by
  refine ⟨fun n hn => ?_, fun n hn => ?_, by intro n hn; cases hn⟩
  · obtain ⟨a, ha, rfl⟩ := Option.map_eq_some_iff.mp hn; exact hf _ _ (h.1 a ha)
  · obtain ⟨a, ha, rfl⟩ := Option.map_eq_some_iff.mp hn; exact hf _ _ (h.2.1 a ha)

mutual
theorem range_sound {path : List (Term × Bool)} (hp : PathOk E path) (t : Term) : (t.range path).Has (E.int t) := by
  unfold Term.range
  split
  · simp only [Env.int]; exact has_one _
  · rename_i a b
    exact has_meet (has_along hp (has_any _)) (by rw [Env.int]; exact has_sum (range_sound hp a) (range_sound hp b))
  · rename_i a b
    exact has_meet (has_along hp (has_any _)) (by rw [Env.int]; exact has_difference (range_sound hp a) (range_sound hp b))
  · rename_i a k
    refine has_meet (has_along hp (has_any _)) ?_
    cases hk : leInt 0 k <;> simp only [Bool.cond_true, Bool.cond_false]
    · exact has_any _
    · rw [leInt_iff] at hk
      simp only [Env.int]
      exact has_map (range_sound hp a) (f := (· * k)) fun _ _ h => Int.mul_le_mul_of_nonneg_right h hk
  · rename_i a k
    refine has_meet (has_along hp (has_any _)) ?_
    cases hk : leInt 1 k <;> simp only [Bool.cond_true, Bool.cond_false]
    · exact has_any _
    · rw [leInt_iff] at hk
      simp only [Env.int]
      exact has_map (range_sound hp a) (f := (· / k)) fun _ _ h => Int.ediv_le_ediv (by omega) h
  · rename_i a k
    cases hk : leInt 1 k <;> simp only [Bool.cond_true, Bool.cond_false]
    · exact has_along hp (has_any _)
    · rw [leInt_iff] at hk
      have h0 : 0 ≤ E.int (.mod a k) := by rw [Env.int]; exact Int.emod_nonneg _ (by omega)
      have h1 : E.int (.mod a k) ≤ k - 1 := by rw [Env.int]; have := Int.emod_lt_of_pos (E.int a) (show 0 < k by omega); omega
      exact has_meet (has_along hp (has_two h0 h1)) (has_kept (range_sound hp a) h0 h1 fun h h' => by rw [Env.int]; exact Int.emod_eq_of_lt h (by omega))
  · rename_i a
    have h0 : 0 ≤ E.int (.uns32 a) ∧ E.int (.uns32 a) ≤ 4294967295 := by simp only [Env.int]; omega
    exact has_meet (has_along hp (has_two h0.1 h0.2)) (has_kept (range_sound hp a) h0.1 h0.2 fun h h' => by simp only [Env.int]; omega)
  · rename_i a
    have h0 : 0 ≤ E.int (.uns64 a) ∧ E.int (.uns64 a) ≤ 18446744073709551615 := by simp only [Env.int]; omega
    exact has_meet (has_along hp (has_two h0.1 h0.2)) (has_kept (range_sound hp a) h0.1 h0.2 fun h h' => by simp only [Env.int]; omega)
  · rename_i a
    have h0 : -2147483648 ≤ E.int (.wrap32 a) ∧ E.int (.wrap32 a) ≤ 2147483647 := by simp only [Env.int]; omega
    exact has_meet (has_along hp (has_two h0.1 h0.2)) (has_kept (range_sound hp a) h0.1 h0.2 fun h h' => by simp only [Env.int]; omega)
  · rename_i a
    have h0 : -9223372036854775808 ≤ E.int (.wrap64 a) ∧ E.int (.wrap64 a) ≤ 9223372036854775807 := by simp only [Env.int]; omega
    exact has_meet (has_along hp (has_two h0.1 h0.2)) (has_kept (range_sound hp a) h0.1 h0.2 fun h h' => by simp only [Env.int]; omega)
  · rename_i p a b
    split
    · rename_i hs
      have := (settled_sound hp p hs).mp rfl
      simp only [Env.int, this, ite_true]; exact range_sound hp a
    · rename_i hs
      have : ¬ E.prop p := fun h => Bool.false_ne_true ((settled_sound hp p hs).mpr h)
      simp only [Env.int, this, ite_false]; exact range_sound hp b
    · refine has_hull ?_
      simp only [Env.int]
      split
      · exact .inl (range_sound hp a)
      · exact .inr (range_sound hp b)
  · refine has_along hp ?_
    split
    · rename_i hb; have := bounds_sound E hb; exact has_two this.1 this.2
    · exact has_any _
termination_by sizeOf t

theorem settled_sound {path : List (Term × Bool)} (hp : PathOk E path) (q : Term) {b : Bool} (h : q.settled path = some b) : b = true ↔ E.prop q := by
  unfold Term.settled at h
  split at h
  · cases h; simp [Env.prop]
  · cases h; simp [Env.prop]
  · rename_i a n; rw [is_sound (range_sound hp a) h]; simp only [Env.prop, Env.int]
  · rename_i n a _; rw [is_sound (range_sound hp a) h]; simp only [Env.prop, Env.int]; exact eq_comm
  · rename_i a n; rw [atMost_sound (range_sound hp a) h]; simp only [Env.prop, Env.int]
  · rename_i n a _
    obtain ⟨c, hc, rfl⟩ := Option.map_eq_some_iff.mp h
    have := atMost_sound (range_sound hp a) hc
    simp only [Env.prop, Env.int]
    cases c <;> simp at this ⊢ <;> omega
  · rename_i a n; rw [atMost_sound (range_sound hp a) h]; simp only [Env.prop, Env.int]; omega
  · rename_i n a _
    obtain ⟨c, hc, rfl⟩ := Option.map_eq_some_iff.mp h
    have := atMost_sound (range_sound hp a) hc
    simp only [Env.prop, Env.int]
    cases c <;> simp at this ⊢ <;> omega
  · cases h
termination_by sizeOf q
end

theorem verdict_sound {path : List (Term × Bool)} (hp : PathOk E path) {q : Term} {b : Bool} (h : verdict path q = some b) : b = true ↔ E.prop q := by
  unfold verdict at h
  split at h
  case h_7 => exact lookup_sound hp h
  all_goals exact settled_sound hp _ h

theorem near_sound {r : Range} {n m x : Int} (h : r.Has x) (hn : r.near n m = true) : n - m < x ∧ x < n + m := by
  unfold Range.near at hn
  split at hn
  · rw [Bool.and_eq_true, leInt_iff, leInt_iff] at hn
    have := h.1 _ rfl; have := h.2.1 _ rfl
    omega
  · cases hn

theorem solve_sound {path : List (Term × Bool)} (hp : PathOk E path) (t : Term) {x : Term} {n m : Int} (h : t.solve path n = some (x, m)) :
    E.int t = n ↔ E.int x = m := by
  have cut {a : Term} {n k lo hi : Int} {o : Option (Term × Int)} (h : (bif leInt lo n && leInt n hi && (a.range path).near n k then o else none) = some (x, m)) :
      o = some (x, m) ∧ lo ≤ n ∧ n ≤ hi ∧ n - k < E.int a ∧ E.int a < n + k := by
    cases hc : (leInt lo n && leInt n hi && (a.range path).near n k) <;> simp only [hc, Bool.cond_true, Bool.cond_false] at h
    · cases h
    · rw [Bool.and_eq_true, Bool.and_eq_true, leInt_iff, leInt_iff] at hc
      have := near_sound (range_sound hp a) hc.2
      exact ⟨h, hc.1.1, hc.1.2, this.1, this.2⟩
  unfold Term.solve at h
  split at h
  · rename_i a k
    have : E.int a = n - k ↔ E.int x = m := by
      split at h
      · rename_i hr; exact solve_sound hp a (hr.trans h)
      · cases h; rfl
    rw [← this]; simp only [Env.int]; omega
  · rename_i a k
    have : E.int a = n + k ↔ E.int x = m := by
      split at h
      · rename_i hr; exact solve_sound hp a (hr.trans h)
      · cases h; rfl
    rw [← this]; simp only [Env.int]; omega
  case h_7 => cases h
  all_goals
    rename_i a
    obtain ⟨h, h1, h2, h3, h4⟩ := cut h
    have : E.int a = n ↔ E.int x = m := by
      split at h
      · rename_i hr; exact solve_sound hp a (hr.trans h)
      · cases h; rfl
    rw [← this]; simp only [Env.int]; omega
termination_by sizeOf t

theorem learn_sound {path : List (Term × Bool)} (hp : PathOk E path) {q : Term} {b : Bool} (h : b = true ↔ E.prop q) :
    PathOk E (learn path q b) := by
  induction q generalizing path b with
  | not p ih =>
    simp only [learn]; refine ih hp ?_
    simp only [Env.prop] at h
    cases b <;> simp_all
  | and p q ih1 ih2 =>
    cases b
    · exact hp.entry h
    · simp only [Env.prop, true_iff] at h
      exact ih2 (ih1 hp (by simp [h.1])) (by simp [h.2])
  | or p q ih1 ih2 =>
    cases b
    · simp only [Env.prop, Bool.false_eq_true, false_iff, not_or] at h
      exact ih2 (ih1 hp (by simp [h.1])) (by simp [h.2])
    · exact hp.entry h
  | eq a c =>
    unfold learn
    split
    case h_4 a n b hq =>
      cases hq
      split
      · rename_i x m hs
        refine (hp.entry h).entry (h.trans ?_)
        simp only [Env.prop, Env.int]; exact solve_sound hp _ hs
      · exact hp.entry h
    all_goals first | contradiction | exact hp.entry h
  | _ => exact hp.entry h

@[simp] theorem prop_mkIff (p q : Term) : E.prop (p.mkIff q) ↔ (E.prop p ↔ E.prop q) := by
  unfold Term.mkIff; split <;> simp [Env.prop]

theorem pathVC_sound {path : List (Term × Bool)} (hp : PathOk E path) {v : VC} (h : (pathVC path v).holds E) : v.holds E := by
  induction path with
  | nil => exact h
  | cons e rest ih =>
    obtain ⟨t, b⟩ := e
    refine ih (fun e he => hp e (List.mem_cons_of_mem _ he)) (h ?_)
    have := hp (t, b) (List.mem_cons_self ..)
    cases b with
    | true => exact this.mp rfl
    | false => exact fun ht => Bool.false_ne_true (this.mpr ht)

theorem under_sound {path : List (Term × Bool)} (hp : PathOk E path) (q : Term) : E.prop (q.under path) ↔ E.prop q := by
  induction q with
  | tt | ff => rfl
  | not p ih => simp only [Term.under, prop_mkNot, Env.prop, ih]
  | and p q ih1 ih2 | or p q ih1 ih2 | iff p q ih1 ih2 => simp only [Term.under, prop_mkAnd, prop_mkOr, prop_mkIff, Env.prop, ih1, ih2]
  | _ =>
    unfold Term.under
    split
    · rename_i h; exact ⟨fun _ => (verdict_sound hp h).mp rfl, fun _ => by simp only [Env.prop]⟩
    · rename_i h; exact ⟨fun hf => by simp only [Env.prop] at hf, fun hq => (Bool.false_ne_true ((verdict_sound hp h).mpr hq)).elim⟩
    · rfl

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
  | _ => exact verdict_sound hp h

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

theorem plain_sound {path : List (Term × Bool)} (hp : PathOk E path) (t : Term) : E.int (t.plain path) = E.int t := by
  induction t with
  | ite c a b _ ha hb =>
    simp only [Term.plain]
    split
    · rename_i h; have := (known_sound hp h).mp rfl; simp only [Env.int, ha, this, ite_true]
    · rename_i h; have : ¬ E.prop c := fun hc => Bool.false_ne_true ((known_sound hp h).mpr hc)
      simp only [Env.int, hb, this, ite_false]
    · rw [choose_sound]; simp only [Env.int, ha, hb]
  | flag p =>
    simp only [Term.plain]
    split
    · rename_i b h; have := known_sound hp h; cases b <;> simp_all [Env.int]
    · rw [choose_sound]; simp only [Env.int]
  | add a b ha hb => simp only [Term.plain, int_mkAdd, ha, hb, Env.int]
  | sub a b ha hb => simp only [Term.plain, ha, hb, Env.int]
  | mul a b ha hb => simp only [Term.plain, ha, hb, Env.int]
  | wrap32 a ha => simp only [Term.plain, int_mkWrap32, ha, Env.int]
  | wrap64 a ha => simp only [Term.plain, int_mkWrap64, ha, Env.int]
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

theorem extent_sound {path : List (Term × Bool)} (hp : PathOk E path) {t : Term} {lo hi : Int} (h : t.extent path = some (lo, hi)) : lo ≤ E.int t ∧ E.int t ≤ hi := by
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
    simp only [Term.extent] at h; split at h
    · rename_i ha; split at h <;> cases h
      have := ih ha
      simp only [Env.int]; exact ⟨Int.ediv_le_ediv (by omega) this.1, Int.ediv_le_ediv (by omega) this.2⟩
    · cases h
  | add a b iha ihb =>
    simp only [Term.extent] at h; split at h <;> cases h
    rename_i ha hb; have := iha ha; have := ihb hb; simp only [Env.int]; omega
  | sub a b iha ihb =>
    simp only [Term.extent] at h; split at h <;> cases h
    rename_i ha hb; have := iha ha; have := ihb hb; simp only [Env.int]; omega
  | mul a b iha ihb =>
    cases b
    case lit =>
      simp only [Term.extent] at h
      split at h
      · rename_i ha; split at h <;> cases h
        have := iha ha; simp only [Env.int]
        exact ⟨Int.mul_le_mul_of_nonneg_right this.1 (by omega), Int.mul_le_mul_of_nonneg_right this.2 (by omega)⟩
      · cases h
    all_goals exact other h
  | ite p a b _ iha ihb =>
    simp only [Term.extent] at h; split at h <;> cases h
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
    have ha' := plain_sound hk a; have hb' := plain_sound hk b
    simp only [Term.settle]
    split
    · split
      · rename_i ha hb h; intro _; have := extent_sound hk ha; have := extent_sound hk hb; simp only [Env.prop]; omega
      · simp only [Env.prop, ha', hb']; exact id
    · simp only [Env.prop, ha', hb']; exact id
  | lt a b =>
    intro path hk
    have ha' := plain_sound hk a; have hb' := plain_sound hk b
    simp only [Term.settle]
    split
    · split
      · rename_i ha hb h; intro _; have := extent_sound hk ha; have := extent_sound hk hb; simp only [Env.prop]; omega
      · simp only [Env.prop, ha', hb']; exact id
    · simp only [Env.prop, ha', hb']; exact id
  | eq a b =>
    intro path hk
    have ha' := plain_sound hk a; have hb' := plain_sound hk b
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
