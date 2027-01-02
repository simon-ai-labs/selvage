import Selvage.Program.Sound

/-!
# Soundness: joined texts (ADR-31)

What `textVC`, `joinTerm` and `textsVC` compute is what the model reads and joins. Proven, not trusted.
-/

namespace Selvage.Program
open Selvage

variable {E : Env}

theorem signExtend_ofInt {n : Int} (h : In32 n) : (BitVec.ofInt 32 n).signExtend 64 = BitVec.ofInt 64 n := by
  rw [BitVec.signExtend, toInt_ofInt32 h]

/-- The terms for the number and the length of a text. -/
def TextRep (E : Env) (t : Term × Term) (x : Int × BitVec 32) : Prop :=
  E.int t.1 = x.1 ∧ E.int t.2 = x.2.toInt ∧ 0 ≤ x.2.toInt

theorem mask_toInt (l : BitVec 32) : (l &&& 0x7FFFFFFF).toInt = bitAnd l.toInt 2147483647 ∧ 0 ≤ (l &&& 0x7FFFFFFF).toInt := by
  refine ⟨by rw [bitAnd_toInt (by omega)]; rfl, ?_⟩
  have h : (l &&& 0x7FFFFFFF).toNat ≤ 0x7FFFFFFF := by rw [BitVec.toNat_and]; exact Nat.and_le_right
  rw [BitVec.toInt_eq_toNat_cond]; split <;> omega

theorem int_masked {t : Term} {l : BitVec 32} (h : E.int t = l.toInt) : E.int (t.mkBand (.lit 2147483647)) = (l &&& 0x7FFFFFFF).toInt := by
  have e : E.int (.lit 2147483647) = 2147483647 := by simp only [Env.int]
  rw [int_mkBand E (by rw [h]; exact in65_of32 (in32_toInt l)) (by rw [e]; unfold In65; omega), h, e, (mask_toInt l).1]

theorem zero_text : TextRep E (.lit 0, .lit 0) (0, 0) := by simp [TextRep, Env.int]

theorem literal_text (n : Int) (l : BitVec 32) : TextRep E (.lit n, .lit (l &&& 0x7FFFFFFF).toInt) (n, l &&& 0x7FFFFFFF) :=
  ⟨by simp only [Env.int], by simp only [Env.int], (mask_toInt l).2⟩

theorem joined_length {a b : BitVec 32} (ha : 0 ≤ a.toInt) (hb : 0 ≤ b.toInt) : (joinedLength a b).toInt = min (a.toInt + b.toInt) 2147483647 := by
  have e (x : BitVec 32) (hx : 0 ≤ x.toInt) : x.toInt = x.toNat := by have := x.isLt; rw [BitVec.toInt_eq_toNat_cond] at hx ⊢; split at hx <;> omega
  rw [e a ha, e b hb, joinedLength, BitVec.toInt_eq_toNat_cond, BitVec.toNat_ofNat]
  split <;> omega

theorem joinTerm_sound {a b : Term × Term} {x y : Int × BitVec 32} (ha : TextRep E a x) (hb : TextRep E b y) :
    TextRep E (joinTerm a b) (E.world.texts.joined x y) := by
  obtain ⟨a1, a2, a3⟩ := ha
  obtain ⟨b1, b2, b3⟩ := hb
  have zero {t : Term} {l : BitVec 32} (h : E.int t = l.toInt) (ht : t = .lit 0) : l = 0 := by
    subst ht; simp only [Env.int] at h; exact BitVec.eq_of_toInt_eq h.symm
  unfold joinTerm
  split
  · rename_i h; rw [Texts.joined, ite_eq_left (zero a2 h)]; exact ⟨b1, b2, b3⟩
  · have hx : (E.int a.1, BitVec.ofInt 32 (E.int a.2)) = x := by rw [a1, a2, BitVec.ofInt_toInt]
    have hy : (E.int b.1, BitVec.ofInt 32 (E.int b.2)) = y := by rw [b1, b2, BitVec.ofInt_toInt]
    have hl : (E.world.texts.joined x y).2.toInt = min (x.2.toInt + y.2.toInt) 2147483647 := by
      have h1 := BitVec.toInt_lt (x := x.2); have h2 := BitVec.toInt_lt (x := y.2)
      unfold Texts.joined
      split
      · rename_i h; rw [h, show (0 : BitVec 32).toInt = 0 from rfl]; omega
      · split
        · rename_i h; rw [h, show (0 : BitVec 32).toInt = 0 from rfl]; omega
        · exact joined_length a3 b3
    refine ⟨?_, ?_, by rw [hl]; omega⟩
    · simp only [Env.int, hx, hy]
    · rw [hl, int_mkCap, int_mkAdd, a2, b2]

/-- The number of two joined texts as a function of integers. What it is follows below; `sel_joins` adds that. -/
def joinInt (E : Env) (a la b lb : Int) : Int := (E.world.texts.joined (a, .ofInt 32 la) (b, .ofInt 32 lb)).1

theorem ofInt_zero {l : Int} (h : 1 ≤ l) (h' : l ≤ 2147483647) : ¬ BitVec.ofInt 32 l = 0 := by
  intro e
  have := toInt_ofInt32 (n := l) (by unfold In32; omega)
  rw [e, show (0 : BitVec 32).toInt = 0 from rfl] at this; omega

theorem join_left (E : Env) (a b lb : Int) {la : Int} (h : la = 0) : joinInt E a la b lb = b := by
  subst h; unfold joinInt Texts.joined
  rw [ite_eq_left (show BitVec.ofInt 32 0 = 0 from rfl)]
theorem join_right (E : Env) (a b : Int) {la lb : Int} (h : 1 ≤ la) (hm : la ≤ 2147483647) (h' : lb = 0) :
    joinInt E a la b lb = a := by
  subst h'; unfold joinInt Texts.joined
  rw [ite_eq_right (ofInt_zero h hm), ite_eq_left (show BitVec.ofInt 32 0 = 0 from rfl)]
/-- The first character is that of the first text. -/
theorem join_first (E : Env) (a b : Int) {la lb : Int} (h : 1 ≤ la) (hm : la ≤ 2147483647) (h' : 1 ≤ lb) (hm' : lb ≤ 2147483647) :
    joinInt E a la b lb / 1208925819614629174706176 = a / 1208925819614629174706176 := by
  unfold joinInt Texts.joined
  rw [ite_eq_right (ofInt_zero h hm), ite_eq_right (ofInt_zero h' hm')]
  simp only [firstPlace]
  have := (E.world.texts.join a b).isLt
  omega
/-- The same texts joined give the same text. -/
theorem join_same (E : Env) {a la b lb a' la' b' lb' : Int} (h1 : a = a') (h2 : la = la') (h3 : b = b') (h4 : lb = lb') :
    joinInt E a la b lb = joinInt E a' la' b' lb' := by subst h1; subst h2; subst h3; subst h4; rfl

def charInt (E : Env) (a : Int) (index : Nat) : Int := (E.world.texts.char a index).toNat
theorem char_range (E : Env) (a : Int) (index : Nat) : 0 ≤ charInt E a index ∧ charInt E a index ≤ 65535 := by
  unfold charInt; have := (E.world.texts.char a index).isLt; omega
theorem char_same (E : Env) {a a' : Int} (h : a = a') (index : Nat) : charInt E a index = charInt E a' index := by subst h; rfl
/-- What an object answers, as a function of integers. -/
def askInt (E : Env) (question : Nat) (a k : Int) : Int := (E.world.texts.ask question a.toNat k).toInt
theorem ask_range (E : Env) (question : Nat) (a k : Int) : -9223372036854775808 ≤ askInt E question a k ∧ askInt E question a k ≤ 9223372036854775807 := by
  unfold askInt; have := in64_toInt (E.world.texts.ask question a.toNat k); unfold In64 at this; omega
/-- The same question to the same object about the same key has the same answer. -/
theorem ask_same (E : Env) (question : Nat) {a k a' k' : Int} (h1 : a = a') (h2 : k = k') : askInt E question a k = askInt E question a' k' := by subst h1; subst h2; rfl
theorem int_ask (E : Env) (question : Nat) (a k : Term) : E.int (.ask question a k) = askInt E question (E.int a) (E.int k) := by simp only [Env.int, askInt]
theorem int_cap (E : Env) (a : Term) : E.int (.cap a) = min (E.int a) 2147483647 := by simp only [Env.int]
theorem int_written (E : Env) (length : Bool) (a : Term) : E.int (.written length a) = if length then digitsInt (E.int a) else leadInt (E.int a) := by simp only [Env.int]
theorem int_join (E : Env) (a la b lb : Term) : E.int (.join a la b lb) = joinInt E (E.int a) (E.int la) (E.int b) (E.int lb) := by simp only [Env.int, joinInt]
theorem int_char (E : Env) (a : Term) (index : Nat) : E.int (.char a index) = charInt E (E.int a) index := by simp only [Env.int, charInt]

theorem slot_number (hE : E.world.Ok E.image) {l : Loc} {a f : Nat} {fd : Field} {exact : Option Nat} {types : List Nat} {values : Nat → Value}
    (hf : E.image.field f = some fd) (hl : E.loc l = some a) (ho : E.world.heap[a]? = some (.inst exact types values)) :
    E.int (.field l f) = (values f).int ∧ HasKind E.image E.world.heap fd.kind (values f) := by
  obtain ⟨hm, ht⟩ := field_mem hf
  have hk := hE.fields a exact types values ho fd hm
  rw [ht] at hk
  exact ⟨by simp only [Env.int, slot_eq hl ho hf], hk⟩

section
variable (hE : E.world.Ok E.image)

include hE in
/-- Reading the two fields of a string that no store has touched: what `textKnown` puts in holds, also for null, and for an object both heaps have these two numbers. -/
theorem textFields_sound {l : Loc} {number length : Nat} {nf lf : Field} {c : Class} {w : SWorld} {W : World} {rest : SWorld → VC} (hr : Rep E w W) (hv : (SVal.loc l).Ok E w.news.length)
    (hcls : (locClass E.image E.params l).bind E.image.cls = some c) (hnf : E.image.field number = some nf) (hlf : E.image.field length = some lf)
    (hc1 : c.bases.contains nf.owner = true) (hc2 : c.bases.contains lf.owner = true) (hk1 : nf.kind = .big) (hk2 : lf.kind = .int32)
    (hwr : w.writes.all (fun e => e.2.1 != number && e.2.1 != length) = true)
    (h : (textKnown w l number length (rest (w.withText l number length))).holds E) :
    ∃ w', w.Same w' ∧ Rep E w' W ∧ (rest w').holds E ∧ ∀ (old : Bool) a, E.loc l = some a → ∃ (n : Int) (m : BitVec 32),
      E.image.load (if old then E.world.heap else W.heap) a number = some (.big n) ∧ E.image.load (if old then E.world.heap else W.heap) a length = some (.num (.i32 m)) ∧
      E.int (.field l number) = n ∧ E.int (.field l length) = m.toInt := by
  have cong (f : Nat) : E.prop (congruence w.reads l f (.field · f)) := congruence_holds fun l' e => by simp only [Env.int, e]
  have known {rest : VC} (h : (textKnown w l number length rest).holds E) (h2 : In32 (E.int (.field l length)))
      (h3 : E.loc l = none → E.int (.field l length) = 0) : rest.holds E := by
    unfold textKnown at h
    split at h
    · exact h
    · refine h (cong number) (cong length) ((prop_fits32 E _).mpr h2) ?_
      have e0 : E.int (.lit 0) = 0 := by simp only [Env.int]
      simp only [Env.prop, isNull_iff, e0]
      by_cases hl : E.loc l = none
      · exact .inr (h3 hl)
      · exact .inl hl
  generalize hread : (w.withText l number length) = w' at h
  have hw' : w.Same w' ∧ Rep E w' W := by
    subst hread; unfold SWorld.withText; split
    · exact ⟨.refl w, hr⟩
    · exact ⟨⟨rfl, rfl, rfl, rfl⟩, hr.same ⟨rfl, rfl, rfl, rfl⟩ hr.path⟩
  cases hl : E.loc l with
  | none =>
    have e (f : Nat) : E.int (.field l f) = 0 := by simp only [Env.int, hl, Env.slot, Value.int]
    exact ⟨w', hw'.1, hw'.2, known h (by rw [e]; unfold In32; omega) fun _ => e length, fun _ _ h => by cases h⟩
  | some a =>
    obtain ⟨exact, types, values, ho, hsub, _⟩ := known_inst hv hl hcls
    obtain ⟨en, kn⟩ := slot_number hE hnf hl ho
    obtain ⟨el, kl⟩ := slot_number hE hlf hl ho
    rw [hk1] at kn; rw [hk2] at kl
    obtain ⟨n, hn⟩ := kn
    obtain ⟨m, hm⟩ := kl
    rw [hn] at en; rw [hm] at el
    simp only [Value.int] at en el
    refine ⟨w', hw'.1, hw'.2, known h (by rw [el]; exact in32_toInt m) (by simp [hl]), ?_⟩
    intro old b hb; cases hb
    have t1 : types.contains nf.owner = true := by simp only [List.contains_iff_mem] at hc1 ⊢; exact hsub _ hc1
    have t2 : types.contains lf.owner = true := by simp only [List.contains_iff_mem] at hc2 ⊢; exact hsub _ hc2
    refine ⟨n, m, ?_, ?_, en, el⟩ <;> cases old
    all_goals first
      | (obtain ⟨values', ho', hv'⟩ := hr.old a _ _ _ ho
         have keep : ∀ (ws : List (Loc × Nat × SVal)) (f : Nat) (v : Value), ws.all (fun e => e.2.1 != f) = true → applyWrites E a f v ws = v := by
           intro ws f v
           induction ws with
           | nil => intro _; rfl
           | cons e ws ih =>
             intro h
             simp only [List.all_cons, Bool.and_eq_true, bne_iff_ne] at h
             obtain ⟨l', f', u⟩ := e
             simp only [applyWrites, h.1, false_and, ite_false]; exact ih h.2
         simp only [List.all_eq_true, Bool.and_eq_true] at hwr
         have v1 := hv' number; rw [keep _ _ _ (List.all_eq_true.mpr fun e he => (hwr e he).1), hn] at v1
         have v2 := hv' length; rw [keep _ _ _ (List.all_eq_true.mpr fun e he => (hwr e he).2), hm] at v2
         simp only [Image.load, hnf, hlf, Bool.false_eq_true, ite_false, ite_true, ho', t1, t2, v1, v2]; done)
      | simp only [Image.load, hnf, hlf, ite_true, ho, t1, t2, hn, hm]

include hE in
/-- What `textVC` finds is what the model reads from that heap. -/
theorem textVC_sound {v : SVal} {old : Bool} {w : SWorld} {W : World} {k : Term × Term → SWorld → VC} (hr : Rep E w W)
    (hv : v.Ok E w.news.length) (h : (textVC E.image E.params v old w k).holds E) :
    ∃ t w' x, w.Same w' ∧ Rep E w' W ∧ (k t w').holds E ∧ E.image.textOf (if old then E.world.heap else W.heap) (v.den E) = some x ∧ TextRep E t x := by
  unfold textVC at h
  split at h
  · exact ⟨_, w, _, .refl w, hr, h, rfl, zero_text⟩
  · rename_i n number length htf
    split at h
    · rename_i nf lf c fields hnf hlf hn
      split at h
      · rename_i hc
        obtain ⟨rfl, hc1, hc2⟩ := hc
        obtain ⟨O, hO, values, rfl, hval⟩ := hr.news n _ hn
        split at h
        · rename_i tn tl hn' hl'
          have ok (f : Nat) (k : Kind) : ((assoc fields f).getD (szero k)).Ok E w.news.length := by
            cases ha : assoc fields f with
            | none => exact ok_szero _ _
            | some u => exact hr.newsOk _ (List.mem_of_getElem? hn) _ (assoc_mem ha)
          have ol := ok length lf.kind; rw [hl'] at ol
          have el : E.int tl = (BitVec.ofInt 32 (E.int tl)).toInt := (toInt_ofInt32 ol).symm
          refine ⟨_, w, (E.int tn, BitVec.ofInt 32 (E.int tl) &&& 0x7FFFFFFF), .refl w, hr, h, ?_, rfl, int_masked el, (mask_toInt _).2⟩
          simp only [Image.textOf, SVal.den, htf, Image.load, hnf, hlf, Bool.false_eq_true, ite_false, hO, hc1, hc2, ite_true, hval number nf hnf (by rw [hn']; rfl), hval length lf hlf (by rw [hl']; rfl), hn', hl']
        · exact h.elim
      · exact h.elim
    · exact h.elim
  · rename_i l number length htf
    split at h
    · rename_i nf lf c hnf hlf hcls
      split at h
      · rename_i hc
        obtain ⟨hc1, hc2, hk1, hk2, hwr⟩ := hc
        obtain ⟨w', h1, h2, h, h3⟩ := textFields_sound (rest := k (.field l number, Term.mkBand (.field l length) (.lit 2147483647))) hE hr hv hcls hnf hlf hc1 hc2 hk1 hk2 hwr h
        cases hl : E.loc l with
        | none =>
          have e (f : Nat) : E.int (.field l f) = 0 := by simp only [Env.int, hl, Env.slot, Value.int]
          refine ⟨_, _, (0, 0), h1, h2, h, by simp only [SVal.den, hl, Image.textOf], ?_⟩
          exact ⟨e number, int_masked (l := 0) (e length), by decide⟩
        | some a =>
          obtain ⟨n, m, hn, hm, en, el⟩ := h3 old a hl
          exact ⟨_, _, (n, m &&& 0x7FFFFFFF), h1, h2, h, by simp only [SVal.den, hl, Image.textOf, htf, hn, hm], en, int_masked el, (mask_toInt m).2⟩
      · exact h.elim
    · exact h.elim
  · exact h.elim

include hE in
theorem textsVC_sound {vs : List SVal} : ∀ {sofar : Term × Term} {x : Int × BitVec 32} {w : SWorld} {W : World} {k : Term × Term → SWorld → VC}, Rep E w W →
    (∀ v ∈ vs, v.Ok E w.news.length) → TextRep E sofar x → (textsVC E.image E.params sofar vs w k).holds E →
    ∃ t w' xs, w.Same w' ∧ Rep E w' W ∧ (k t w').holds E ∧ E.image.textsOf W.heap (vs.map (SVal.den E)) = some xs ∧ TextRep E t (xs.foldl E.world.texts.joined x) := by
  induction vs with
  | nil => intro sofar x w W k hr _ hx h; exact ⟨sofar, w, [], .refl w, hr, h, rfl, hx⟩
  | cons v vs ih =>
    intro sofar x w W k hr hv hx h
    simp only [textsVC] at h
    obtain ⟨t, w1, y, h1, h2, h, h3, h4⟩ := textVC_sound hE hr (hv v (List.mem_cons_self ..)) h
    obtain ⟨t', w2, ys, h1', h2', h, h3', h4'⟩ := ih h2 (fun u hu => by rw [h1.news]; exact hv u (List.mem_cons_of_mem _ hu)) (joinTerm_sound hx h4) h
    simp only [Bool.false_eq_true, ite_false] at h3
    exact ⟨t', w2, y :: ys, h1.trans h1', h2', h, by simp only [List.map_cons, Image.textsOf, h3, h3'], h4'⟩
end

/-- The object the model makes of a joined text is the one the run goes on with. -/
theorem textObj_sound {i : Image} (hi : i = E.image) {c : Class} {number length : Nat} (hf : i.textFields = some (number, length)) {t : Term × Term} {x : Int × BitVec 32}
    (h : TextRep E t x) : ∃ o, i.textObj c x = some o ∧ SObj.Rep E E.image (.inst c [(length, .i32 t.2), (number, .big t.1)]) o := by
  subst hi
  refine ⟨_, by simp only [Image.textObj, hf]; rfl, _, by simp only [Image.blank, setField]; rfl, fun f fd hfd _ => ?_⟩
  simp only [assoc]
  by_cases e : f = length
  · subst e; simp only [ite_true, Option.getD_some, den_i32 h.2.1]
  · have e' : ¬ length = f := fun h => e h.symm
    by_cases e2 : f = number
    · subst e2; simp only [e, e', ite_true, ite_false, Option.getD_some, SVal.den, h.1]
    · have e2' : ¬ number = f := fun h => e2 h.symm
      simp only [e, e', e2, e2', ite_false, hfd, Option.getD_none, den_szero]

theorem TextRep.ok {t : Term × Term} {x : Int × BitVec 32} (h : TextRep E t x) : In32 (E.int t.2) := by rw [h.2.1]; exact in32_toInt _

theorem decimal_length (n : BitVec 64) : (decimal n).2.toInt = (decimalUnits n.toInt).length ∧ 0 ≤ (decimal n).2.toInt := by
  have h := decimalUnits_range n
  simp only [decimal]
  generalize (decimalUnits n.toInt).length = l at h ⊢
  rw [BitVec.toInt_eq_toNat_cond, BitVec.toNat_ofNat]; split <;> omega

theorem writtenTerm_sound (a : Term) : TextRep E (writtenTerm a) (decimal (BitVec.ofInt 64 (E.int a))) := by
  have h := decimal_length (BitVec.ofInt 64 (E.int a))
  unfold writtenTerm
  split
  · rename_i n; exact ⟨by simp only [Env.int], by simp only [Env.int], h.2⟩
  refine ⟨?_, ?_, h.2⟩
  · have hv : ((BitVec.ofInt 64 (E.int a)).toNat : Int) = E.int a % 18446744073709551616 := by rw [BitVec.toNat_ofInt]; omega
    simp only [Env.int, int_mkUns64, Bool.false_eq_true, ite_false, leadInt, decimal, firstPlace, hv]
  · rw [h.1]; simp only [Env.int, ite_true, digitsInt]

theorem writtenOf_sound {wide : Bool} {v : SVal} {a : Term} {n : Nat} (hv : v.Ok E n) (h : writtenOf wide v = some a) :
    ∃ b, v.den E = .num b ∧ written wide b = some (BitVec.ofInt 64 (E.int a)) := by
  cases v <;> simp only [writtenOf, reduceCtorEq] at h <;> split at h <;> cases h <;> rename_i hw
  · exact ⟨_, rfl, by simp only [written, hw, signExtend_ofInt hv]; rfl⟩
  · exact ⟨_, rfl, by simp only [written, hw]; rfl⟩

/-- What `textVC` finds, as the value of a variable that builds a text. -/
theorem built_den {t : Term × Term} {x : Int × BitVec 32} (h : TextRep E t x) : (SVal.built t.1 t.2).den E = .built x := by
  simp only [SVal.den, h.1, h.2.1, BitVec.ofInt_toInt]
theorem built_ok {t : Term × Term} {x : Int × BitVec 32} (h : TextRep E t x) (n : Nat) : (SVal.built t.1 t.2).Ok E n := by
  have := BitVec.toInt_lt (x := x.2)
  exact ⟨by rw [h.2.1]; exact h.2.2, by rw [h.2.1]; omega⟩
theorem built_rep {number length : Term} {n : Nat} (h : (SVal.built number length).Ok E n) :
    TextRep E (number, length) (E.int number, .ofInt 32 (E.int length)) := by
  obtain ⟨h2, h3⟩ := h
  have := toInt_ofInt32 (n := E.int length) (by unfold In32; omega)
  exact ⟨rfl, this.symm, by simp only [this]; exact h2⟩

theorem char_sound (a : Term) (index : Nat) : (SVal.i32 (characterTerm a index)).den E = .num (.i32 ((E.world.texts.at (E.int a) index).setWidth 32)) ∧
    In32 (E.int (characterTerm a index)) := by
  have h := (E.world.texts.at (E.int a) index).isLt
  have e : E.int (characterTerm a index) = ((E.world.texts.at (E.int a) index).setWidth 32).toInt := by
    rw [BitVec.toInt_eq_toNat_cond, BitVec.toNat_setWidth]
    have e' : E.int (characterTerm a index) = (E.world.texts.at (E.int a) index).toNat := by
      unfold characterTerm Texts.at
      split
      · rw [int_mkMod E, int_mkDiv E, BitVec.toNat_ofInt, firstPlace]; omega
      · simp only [Env.int]
    rw [e']; split <;> omega
  exact ⟨den_i32 e, by rw [e]; exact in32_toInt _⟩

end Selvage.Program
