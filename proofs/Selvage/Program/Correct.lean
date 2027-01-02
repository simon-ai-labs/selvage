import Selvage.Program.Observe

/-!
# Soundness: instructions, runs and the rule (ADR-05)

`conditions_sound` is the theorem every generated proof about objects uses. Proven, not trusted.
-/

namespace Selvage.Program
open Selvage

variable {E : Env}

noncomputable def SFrame.den (E : Env) (f : SFrame) : Frame :=
  ⟨f.method, f.code, f.args.map (SVal.den E), f.locals.map (SVal.den E), f.stack.map (SVal.den E), f.pc⟩

structure SFrame.Ok (E : Env) (n : Nat) (f : SFrame) : Prop where
  args : AllOk E n f.args
  locals : AllOk E n f.locals
  stack : AllOk E n f.stack

theorem SFrame.Ok.mono {n m : Nat} {f : SFrame} (h : f.Ok E n) (hm : n ≤ m) : f.Ok E m :=
  ⟨h.args.mono hm, h.locals.mono hm, h.stack.mono hm⟩

/-! ## Texts that are built piece by piece (ADR-40) -/

theorem asks_sound {length holes : Term} (h : asksFor length holes = true) : BuilderOp.asks (.ofInt 32 (E.int length)) (.ofInt 32 (E.int holes)) = true := by
  unfold asksFor at h
  split at h
  · rename_i l n
    have h := of_decide_eq_true h
    have h1 := toNat_ofInt32 l; have h2 := toNat_ofInt32 n
    unfold BuilderOp.asks; apply decide_eq_true; simp only [Env.int]; omega
  · cases h

/-- `builderVC` goes on with what `BuilderOp.run` leaves; a finished text is still to be put on the heap. -/
theorem builderVC_sound (hE : E.world.Ok E.image) {op : BuilderOp} {locals stack : List SVal} {w : SWorld} {W : World}
    {k : List SVal → List SVal → Option (Term × Term) → SWorld → VC} (hr : Rep E w W) (hl : AllOk E w.news.length locals) (hs : AllOk E w.news.length stack)
    (h : (builderVC E.image E.params op locals stack w k).holds E) :
    ∃ locals' s text w', w.Same w' ∧ Rep E w' W ∧ AllOk E w.news.length locals' ∧ AllOk E w.news.length s ∧ (k locals' s text w').holds E ∧
      match text with
      | none => op.run E.image W.heap W.texts (locals.map (SVal.den E)) (stack.map (SVal.den E)) = some (some (locals'.map (SVal.den E), s.map (SVal.den E), none))
      | some t => ∃ x, TextRep E t x ∧ ∀ c o, E.image.textClass = some c → E.image.textObj c x = some o →
          op.run E.image W.heap W.texts (locals.map (SVal.den E)) (stack.map (SVal.den E)) = some (some (locals'.map (SVal.den E), .ref (some W.heap.length) :: s.map (SVal.den E), some o)) := by
  -- Both kinds of parts are appended in the same way.
  have append {v : SVal} {n : Nat} {s : List SVal} (hv : v.Ok E w.news.length) (hs : AllOk E w.news.length s)
      (h : (match locals[n]? with
        | some (.built number length) => textVC E.image E.params v false w fun t w => k (locals.set n (.built (joinTerm (number, length) t).1 (joinTerm (number, length) t).2)) s none w
        | _ => .fail).holds E) :
      ∃ locals' w' x y, w.Same w' ∧ Rep E w' W ∧ AllOk E w.news.length locals' ∧ (k locals' s none w').holds E ∧ (locals.map (SVal.den E))[n]? = some (.built x) ∧
        E.image.textOf W.heap (v.den E) = some y ∧ locals'.map (SVal.den E) = (locals.map (SVal.den E)).set n (.built (W.texts.joined x y)) := by
    split at h
    · rename_i number length hn
      have hb := built_rep (hl _ (List.mem_of_getElem? hn))
      obtain ⟨t, w', y, h1, h2, h, h3, h4⟩ := textVC_sound hE hr hv h
      have hj := joinTerm_sound hb h4
      simp only [Bool.false_eq_true, ite_false] at h3
      refine ⟨_, w', (E.int number, .ofInt 32 (E.int length)), y, h1, h2, hl.set (built_ok hj _), h, ?_, h3, ?_⟩
      · rw [List.getElem?_map, hn]; rfl
      · rw [List.map_set, built_den hj, hr.texts]
    · exact h.elim
  unfold builderVC at h
  split at h
  · rename_i a b n s
    split at h
    case isFalse => exact h.elim
    rename_i hasks
    refine ⟨_, s, none, w, .refl w, hr, hl.set (built_ok zero_text _), hs.tail.tail.tail, h, ?_⟩
    simp only [List.map_cons, SVal.den, BuilderOp.run, asks_sound hasks, ite_true, List.map_set, Env.int]; rfl
  · rename_i m n s
    obtain ⟨locals', w', x, y, h1, h2, h3, h, h4, h5, h6⟩ := append hs.head hs.tail.tail h
    refine ⟨locals', s, none, w', h1, h2, h3, hs.tail.tail, h, ?_⟩
    simp only [SVal.den] at h5
    simp only [List.map_cons, SVal.den, BuilderOp.run, h4, h5, h6]
  · rename_i v n s
    obtain ⟨locals', w', x, y, h1, h2, h3, h, h4, h5, h6⟩ := append hs.head hs.tail.tail h
    refine ⟨locals', s, none, w', h1, h2, h3, hs.tail.tail, h, ?_⟩
    simp only [List.map_cons, show (SVal.place n).den E = .place n from rfl, BuilderOp.run, h4, h5, h6]
  · rename_i n s
    split at h
    · rename_i number length hn
      refine ⟨_, s, some (number, length), w, .refl w, hr, hl.set (v := .code 0) trivial, hs.tail, h, _, built_rep (hl _ (List.mem_of_getElem? hn)), fun c o hc ho => ?_⟩
      simp only [List.map_cons, SVal.den, BuilderOp.run, List.getElem?_map, hn, Option.map_some, hc, ho, List.map_set]
    · exact h.elim
  · exact h.elim

/-- What `keptTerm` puts into the variable is what the dictionary has, or 0. -/
theorem keptTerm_sound {l : Loc} {t : Term} {kind : Kind} {v : SVal} {T : Texts} {a : Nat} {b : Int} {n : Nat}
    (hint : ∀ x, E.int (.ask x (.addr l) t) = (T.ask x a b).toInt) (hzero : E.prop (.eq (.ask 0 (.addr l) t) (.lit 0)) ↔ T.ask 0 a b = 0)
    (h : keptTerm l t kind = some v) : v.Ok E n ∧ kind.kept (if T.ask 0 a b = 0 then 0 else T.ask 1 a b) = some (v.den E) := by
  unfold keptTerm at h
  split at h
  · cases h
    by_cases hz : T.ask 0 a b = 0
    · have e : E.int (.ite (.eq (.ask 0 (.addr l) t) (.lit 0)) (.lit 0) (.wrap32 (.ask 1 (.addr l) t))) = 0 := by rw [Env.int, ite_eq_left (hzero.mpr hz), Env.int]
      exact ⟨by rw [SVal.Ok, e]; unfold In32; omega, by simp only [hz, ite_true, Kind.kept, SVal.den, e]; rfl⟩
    · have e : E.int (.ite (.eq (.ask 0 (.addr l) t) (.lit 0)) (.lit 0) (.wrap32 (.ask 1 (.addr l) t))) = ((T.ask 1 a b).toInt + 2147483648) % 4294967296 - 2147483648 := by
        rw [Env.int, ite_eq_right (mt hzero.mp hz), Env.int, hint]
      have e' : (T.ask 1 a b).setWidth 32 = BitVec.ofInt 32 (T.ask 1 a b).toInt := by
        apply BitVec.eq_of_toNat_eq
        rw [BitVec.toNat_setWidth, BitVec.toNat_ofInt, BitVec.toInt_eq_toNat_cond]; split <;> omega
      exact ⟨by rw [SVal.Ok, e]; unfold In32; omega, by simp only [hz, ite_false, Kind.kept, SVal.den, e, ofInt32_wrap, e']⟩
  · cases h
    by_cases hz : T.ask 0 a b = 0
    · have e : E.int (.ite (.eq (.ask 0 (.addr l) t) (.lit 0)) (.lit 0) (.ask 1 (.addr l) t)) = 0 := by rw [Env.int, ite_eq_left (hzero.mpr hz), Env.int]
      exact ⟨by rw [SVal.Ok, e]; unfold In64; omega, by simp only [hz, ite_true, Kind.kept, SVal.den, e]; rfl⟩
    · have e : E.int (.ite (.eq (.ask 0 (.addr l) t) (.lit 0)) (.lit 0) (.ask 1 (.addr l) t)) = (T.ask 1 a b).toInt := by
        rw [Env.int, ite_eq_right (mt hzero.mp hz), hint]
      exact ⟨by rw [SVal.Ok, e]; exact in64_toInt _, by simp only [hz, ite_false, Kind.kept, SVal.den, e, BitVec.ofInt_toInt]⟩
  · cases h

/-! ## Calls -/

theorem enterVC_sound {p : Program} {t n : Nat} {args : List SVal} {k : SFrame → VC} (ha : AllOk E n args)
    (h : (enterVC p t args k).holds E) :
    ∃ f, enter p t (args.map (SVal.den E)) = some (f.den E) ∧ f.Ok E n ∧ (k f).holds E := by
  unfold enterVC at h
  split at h
  · rename_i m c hm hc
    split at h
    · rename_i ok hok
      have h' := need_sound h
      refine ⟨_, ?_, ?_, h'.2⟩
      · simp only [enter, hm, hc, acceptAll_sound hok h'.1, ite_true, SFrame.den, List.map_map, List.map_nil]
        congr 2
        apply List.map_congr_left; intro k _; exact (den_sunset _ k).symm
      · exact ⟨ha, by intro v hv; obtain ⟨k, _, rfl⟩ := List.mem_map.mp hv; exact ok_sunset _ k n, by intro v hv; cases hv⟩
    · exact h.elim
  · exact h.elim

theorem spop_sound {n m : Nat} {stack args rest : List SVal} (hs : AllOk E m stack) (h : spop n stack = some (args, rest)) :
    popArgs n (stack.map (SVal.den E)) = some (args.map (SVal.den E), rest.map (SVal.den E)) ∧ AllOk E m args ∧ AllOk E m rest := by
  unfold spop at h
  split at h
  · cases h
    refine ⟨by simp [popArgs, *, List.map_take, List.map_drop, List.map_reverse], ?_, ?_⟩
    · intro v hv; exact hs v (List.mem_of_mem_take (List.mem_reverse.mp hv))
    · intro v hv; exact hs v (List.mem_of_mem_drop hv)
  · cases h

theorem nonNull_sound {v : SVal} {w : SWorld} {W : World} {k : SWorld → VC} (hr : Rep E w W)
    (h : (nonNull v w k).holds E) : ∃ a w', v.den E = .ref (some a) ∧ w.Same w' ∧ Rep E w' W ∧ (k w').holds E := by
  unfold nonNull at h
  split at h
  · exact ⟨_, w, rfl, .refl w, hr, h⟩
  · rename_i l
    have h' := branch_sound hr.path h
    obtain ⟨b, w1, hs, hp, hb, h⟩ := h'
    rw [isNull_iff] at hb
    cases b
    · cases hx : E.loc l with
      | none => simp [hx] at hb
      | some a => exact ⟨a, w1, by simp [SVal.den, hx], hs, hr.same hs hp, h⟩
    · exact h.elim
  · exact h.elim

theorem dispatch_sound {p : Program} (hi : p.image = E.image) {m : Method} {w : SWorld} {W : World} {v : SVal} {a t : Nat}
    (hr : Rep E w W) (hv : v.Ok E w.news.length) (ha : v.den E = .ref (some a)) (h : dispatchTo E.params p m w v = some t) :
    p.image.dispatch W.heap m a = some t := by
  unfold dispatchTo at h
  unfold Image.dispatch
  split at h
  · rename_i hm
    rw [ite_eq_left hm]
    split at h
    · rename_i n
      split at h
      · rename_i c fields hn
        obtain ⟨O, hO, values, rfl, _⟩ := hr.news n _ hn
        simp only [SVal.den, Value.ref.injEq, Option.some.injEq] at ha; subst ha
        simp only [hO, h]
      · cases h
    · rename_i l
      split at h
      · rename_i c hc
        split at h
        · rename_i hs
          simp only [SVal.den, Value.ref.injEq] at ha
          rw [hi] at hc
          obtain ⟨exact, types, values, ho, _, hx⟩ := known_inst hv ha hc
          obtain ⟨values', ho', _⟩ := hr.old a _ _ _ ho
          simp only [ho', hx hs, h]
        · cases h
      · cases h
    · cases h
  · rename_i hm
    rw [ite_eq_right hm]; exact h

theorem comparer_sound {w : SWorld} {W : World} {v : SVal} {m : Nat} {t : Option SVal} (hr : Rep E w W) (h : comparerOf w v = some (m, t)) :
    ∃ a r, v.den E = .ref (some a) ∧ W.heap[a]? = some (.comparer r m) ∧ OptOk E w.news.length t ∧
      t.map (SVal.den E) = r.map (fun o => Value.ref (some o)) := by
  unfold comparerOf at h
  split at h
  · rename_i n
    split at h
    · rename_i hn; cases h
      obtain ⟨O, hO, rfl⟩ := hr.news n _ hn
      exact ⟨_, none, rfl, hO, (by intro u hu; cases hu), rfl⟩
    · rename_i o m' hn; cases h
      obtain ⟨O, hO, rfl⟩ := hr.news n _ hn
      refine ⟨_, _, rfl, hO, ?_, rfl⟩
      intro u hu; cases hu; exact (hr.newsOk _ (List.mem_of_getElem? hn)).1
    · rename_i l m' hn; cases h
      obtain ⟨O, hO, rfl⟩ := hr.news n _ hn
      have hok := hr.newsOk _ (List.mem_of_getElem? hn)
      refine ⟨_, _, rfl, hO, ?_, ?_⟩
      · intro u hu; cases hu; exact hok.1
      · cases hl : E.loc l with
        | none => exact absurd hl (hok.2 l rfl)
        | some b => simp [SVal.den, Value.address, hl]
    · cases h
  · cases h

theorem delegate_sound (hE : E.world.Ok E.image) {p : Program} (hi : p.image = E.image) {w : SWorld} {W : World} {v : SVal}
    {a m : Nat} {t : Option SVal} (hr : Rep E w W) (ha : v.den E = .ref (some a)) (h : delegateOf p w v = some (m, t)) :
    ∃ r, W.heap[a]? = some (.delegate r m) ∧ OptOk E w.news.length t ∧
      t.map (SVal.den E) = r.map (fun o => Value.ref (some o)) := by
  unfold delegateOf at h
  split at h
  · rename_i n
    simp only [SVal.den, Value.ref.injEq, Option.some.injEq] at ha; subst ha
    split at h
    · rename_i hn; cases h
      obtain ⟨O, hO, rfl⟩ := hr.news n _ hn
      exact ⟨none, hO, (by intro u hu; cases hu), rfl⟩
    · rename_i o m' hn; cases h
      obtain ⟨O, hO, rfl⟩ := hr.news n _ hn
      refine ⟨_, hO, ?_, rfl⟩
      intro u hu; cases hu; exact (hr.newsOk _ (List.mem_of_getElem? hn)).1
    · rename_i l m' hn; cases h
      obtain ⟨O, hO, rfl⟩ := hr.news n _ hn
      have hok := hr.newsOk _ (List.mem_of_getElem? hn)
      refine ⟨_, hO, ?_, ?_⟩
      · intro u hu; cases hu; exact hok.1
      · cases hl : E.loc l with
        | none => exact absurd hl (hok.2 l rfl)
        | some b => simp [SVal.den, Value.address, hl]
    · cases h
  · rename_i s
    split at h
    · rename_i m' bound hs; cases h
      rw [hi] at hs
      obtain ⟨r, h1, h2⟩ := hE.statics s _ hs
      simp only [SVal.den, Env.loc, h1, Value.address, Value.ref.injEq] at ha; subst ha
      obtain ⟨t, ht, hb, href⟩ := h2 a rfl
      have hl : E.loc (.target s) = t := by simp [Env.loc, h1, Value.address, ht]
      refine ⟨t, hr.delegates a t m ht, ?_, ?_⟩
      · intro u hu; split at hu <;> cases hu
        simp only [SVal.Ok, Env.Knows, locClass, hl]; exact ⟨href, by intro b k h; cases h⟩
      · cases t with
        | none => simp at hb; simp [← hb]
        | some o => simp at hb; simp [← hb, SVal.den, hl]
    · cases h
  · cases h

/-! ## Arrays -/

theorem entryVC_sound {p : Program} (hi : p.image = E.image) (hE : E.world.Ok E.image) {b : Bool} {k : Kind} {n : Int} {v : SVal} {w : SWorld}
    {W : World} {goOn : SVal → SWorld → VC} (hr : Rep E w W) (hv : v.Ok E w.news.length)
    (h : (entryVC E.params p b k n v w goOn).holds E) :
    ∃ a u w', v.den E = .ref (some a) ∧ element W.heap b k a (BitVec.ofInt 32 n) = some (some (u.den E)) ∧
      w.Same w' ∧ Rep E w' W ∧ u.Ok E w.news.length ∧ (goOn u w').holds E := by
  unfold entryVC at h
  simp only at h
  split at h
  case isFalse => exact h.elim
  rename_i hn
  have hidx : (BitVec.ofInt 32 n).toNat = n.toNat := by have := toNat_ofInt32 n; omega
  -- What is left once the entry is found.
  have found {a : Nat} {elem : Kind} {vs : List Value} {u : SVal} {w' : SWorld} (ha : v.den E = .ref (some a))
      (hO : W.heap[a]? = some (.items b elem vs)) (hget : vs[n.toNat]? = some (u.den E)) (hs : w.Same w') (hr' : Rep E w' W)
      (hu : u.Ok E w.news.length) (h : (match acceptTerm k u with
        | some ok => if k.size = elem.size then need ok (goOn u w') else .fail
        | none => .fail : VC).holds E) :
      ∃ a u w', v.den E = .ref (some a) ∧ element W.heap b k a (BitVec.ofInt 32 n) = some (some (u.den E)) ∧
        w.Same w' ∧ Rep E w' W ∧ u.Ok E w.news.length ∧ (goOn u w').holds E := by
    split at h
    case h_2 => exact h.elim
    rename_i ok hok
    split at h
    case isFalse => exact h.elim
    rename_i hsize
    obtain ⟨hp, h⟩ := need_sound h
    exact ⟨a, u, w', ha, by simp only [element, hO, hsize, and_self, ite_true, hidx, hget, accept_sound hok hp], hs, hr', hu, h⟩
  split at h
  · rename_i m
    split at h
    case h_2 => exact h.elim
    rename_i elem vs hm
    split at h
    case h_2 => exact h.elim
    rename_i u hu
    split at hu
    case isTrue => cases hu
    rename_i hb; simp only [Bool.not_eq_true] at hb; subst hb
    obtain ⟨O, hO, rfl⟩ := hr.news m _ hm
    exact found rfl hO (by rw [List.getElem?_map, hu]; rfl) (.refl w) hr ((hr.newsOk _ (List.mem_of_getElem? hm)).2 u (List.mem_of_getElem? hu)) h
  · rename_i l
    split at h
    case h_2 => exact h.elim
    rename_i l' elem hl
    split at h
    case isTrue => exact h.elim
    rename_i hfd
    rw [not_or, Decidable.not_not] at hfd
    obtain ⟨rfl, hfd⟩ := hfd
    rw [hi] at hl hfd
    obtain ⟨a, w1, ha, hs, hp, h⟩ := nonNull_loc hr.path h
    obtain ⟨hlt, h⟩ := h (lengthTerm_holds hE)
    obtain ⟨vs, hvs⟩ := hv.2 _ _ hl a ha
    have hlt' : n.toNat < vs.length := by
      have h1 : E.int (.lit n) = n := by simp only [Env.int]
      have h2 : E.int (.len l) = vs.length := by simp only [Env.int, items_eq ha hvs]
      simp only [Env.prop, h1, h2] at hlt; omega
    obtain ⟨u, w2, h1, h2, h3, h4, h5⟩ := readEntry_sound hE ha hl hvs (by cases hx : E.image.field (entryStep n.toNat) <;> simp_all)
      (entryOf_entryStep (by omega)) hlt' (h hlt)
    exact found (by simp [SVal.den, ha]) (hr.arrays a _ _ _ hvs) h3 (hs.trans h1) ((hr.same hs hp).same h1 (h2 hp)) (h4 _) h5
  · exact h.elim

/-- An entry of an array or a list from before the call, at a position that is no constant. -/
theorem atVC_sound {p : Program} (hi : p.image = E.image) (hE : E.world.Ok E.image) {b : Bool} {k : Kind} {t : Term} {l : Loc} {w : SWorld}
    {W : World} {goOn : SVal → SWorld → VC} (hr : Rep E w W) (ht : In32 (E.int t)) (hv : E.Knows l)
    (h : (atVC E.params p b k t l w goOn).holds E) :
    ∃ a u w', E.loc l = some a ∧ element W.heap b k a (BitVec.ofInt 32 (E.int t)) = some (some (u.den E)) ∧
      w.Same w' ∧ Rep E w' W ∧ (∀ n, u.Ok E n) ∧ (goOn u w').holds E := by
  unfold atVC at h
  split at h
  case h_2 => exact h.elim
  rename_i l' elem at_ hl hpos
  split at h
  case h_2 => exact h.elim
  rename_i u known hu
  split at h
  case h_2 => exact h.elim
  rename_i ok hok
  split at hok
  case isFalse => cases hok
  rename_i hsame; obtain ⟨rfl, hsize⟩ := hsame
  rw [hi] at hl
  obtain ⟨a, w1, ha, hs, hp, h⟩ := nonNull_loc hr.path h
  obtain ⟨hlt, h⟩ := need_sound (h (lengthTerm_holds hE))
  obtain ⟨vs, hvs⟩ := hv.2 _ _ hl a ha
  have hlen : E.int (.len l) = vs.length := by simp only [Env.int, items_eq ha hvs]
  have h0 : E.int (.lit 0) = 0 := by simp only [Env.int]
  rw [prop_mkAnd, prop_mkLe, prop_mkLt, h0, hlen] at hlt
  have hat := position_sound (E := E) hpos
  have hidx : (BitVec.ofInt 32 (E.int t)).toNat = (E.position at_).toNat := by
    have := toNat_ofInt32 (E.int t); unfold In32 at ht; omega
  obtain ⟨hget, hok', hknown⟩ := entryValue_sound (p := at_) hE ha hl hvs (by omega) hu
  obtain ⟨hp', h⟩ := need_sound (h hknown)
  refine ⟨a, u, { w1 with path := learn w1.path known true }, ha, ?_, hs.trans ⟨rfl, rfl, rfl, rfl⟩, (hr.same hs hp).same ⟨rfl, rfl, rfl, rfl⟩ (learn_sound hp (by simpa using hknown)), hok', h⟩
  simp only [element, hr.arrays a _ _ _ hvs, hsize, and_self, ite_true, hidx, hget, accept_sound hok hp']

theorem elementVC_sound {p : Program} (hi : p.image = E.image) (hE : E.world.Ok E.image) {b' : Bool} {k : Kind} {stack : List SVal} {w : SWorld}
    {W : World} {goOn : SVal → List SVal → SWorld → VC} (hr : Rep E w W) (hs : AllOk E w.news.length stack)
    (h : (elementVC E.params p b' k stack w goOn).holds E) :
    ∃ b a v s w', stack.map (SVal.den E) = .num (.i32 b) :: .ref (some a) :: s.map (SVal.den E) ∧
      element W.heap b' k a b = some (some (v.den E)) ∧ w.Same w' ∧ Rep E w' W ∧ AllOk E w.news.length (v :: s) ∧ (goOn v s w').holds E := by
  unfold elementVC at h
  split at h
  · rename_i l s
    split at h
    · rename_i l' e he
      split at h
      · rename_i v known hv
        split at h
        · rename_i hacc
          split at hacc
          case isFalse => cases hacc
          rename_i hlist; obtain ⟨rfl, hsize⟩ := hlist
          obtain ⟨a, w', ha, hsame, hr', h⟩ := nonNull_sound hr h
          have hl : E.loc l = some a := by simpa [SVal.den] using ha
          obtain ⟨hlt, h⟩ := h
          rw [hi] at he
          obtain ⟨vs, hvs⟩ := hs.tail.head.2 l' e he a hl
          have hlt' : E.index < vs.length := by
            simp only [Env.prop, Env.int, items_eq hl hvs] at hlt; omega
          obtain ⟨hget, hok, hknown⟩ := itemValue_sound (q := none) hE hl he hvs hlt' hv
          replace hget : vs[E.index]? = some (v.den E) := hget
          have hmax := (hE.arrays a l' e vs hvs).1
          have hb : (BitVec.ofInt 32 (E.int .index)).toNat = E.index := by
            simp only [Env.int]; rw [BitVec.toNat_ofInt]; omega
          refine ⟨BitVec.ofInt 32 (E.int .index), a, v, s, w', by simp only [List.map_cons, SVal.den, hl], ?_, hsame, hr', AllOk.cons (hok _) hs.tail.tail, h hlt hknown⟩
          simp only [element, hr'.arrays a l' e vs hvs, hb, hget, hsize, and_self, accept_sound hacc (by simp [Env.prop] : E.prop .tt), ite_true]
        · exact h.elim
      · exact h.elim
    · exact h.elim
  · rename_i n v s
    split at h
    case isTrue => exact h.elim
    obtain ⟨a, u, w', ha, hget, hsame, hr', hu, h⟩ := entryVC_sound hi hE hr hs.tail.head h
    exact ⟨BitVec.ofInt 32 n, a, u, s, w', by simp only [List.map_cons, ha]; simp only [SVal.den, Env.int], hget, hsame, hr', AllOk.cons hu hs.tail.tail, h⟩
  · rename_i t l s _ _
    split at h
    · exact h.elim
    obtain ⟨a, u, w', ha, hget, hsame, hr', hu, h⟩ := atVC_sound hi hE hr hs.head hs.tail.head h
    exact ⟨_, a, u, s, w', by simp only [List.map_cons, SVal.den, ha], hget, hsame, hr', AllOk.cons (hu _) hs.tail.tail, h⟩
  · exact h.elim

theorem switchVC_sound {t : Term} {v : Nat} (ht : E.int t = v) {n next : Nat} {ts : List Nat} {w : SWorld} {W : World}
    {k : Nat → SWorld → VC} (hr : Rep E w W) (hn : n ≤ v) (h : (switchVC t n ts next w k).holds E) :
    ∃ w', w.Same w' ∧ Rep E w' W ∧ (k (ts[v - n]?.getD next) w').holds E := by
  induction ts generalizing n w with
  | nil => exact ⟨w, .refl w, hr, by simpa [switchVC] using h⟩
  | cons target rest ih =>
    simp only [switchVC] at h
    obtain ⟨b, w1, hs, hp, hb, h⟩ := branch_sound hr.path h
    rw [prop_mkEq, ht] at hb
    have e : E.int (.lit n) = n := by simp [Env.int]
    rw [e] at hb
    cases b
    · have hne : v ≠ n := by intro h; simp [h] at hb
      obtain ⟨w2, hs2, hr2, h⟩ := ih (hr.same hs hp) (by omega) h
      refine ⟨w2, hs.trans hs2, hr2, ?_⟩
      have : v - n = (v - (n + 1)) + 1 := by omega
      rw [this, List.getElem?_cons_succ]; exact h
    · have he : v = n := by have := hb.mp rfl; omega
      subst he
      exact ⟨w1, hs, hr.same hs hp, by simpa using h⟩

theorem amountVC_sound {t : Term} {n left : Nat} {w : SWorld} {W : World} {k : Nat → SWorld → VC} (hr : Rep E w W)
    (h : (amountVC t n left w k).holds E) : ∃ (c : Nat) (w' : SWorld), E.int t = (c : Int) ∧ c < n + left ∧ w.Same w' ∧ Rep E w' W ∧ (k c w').holds E := by
  induction left generalizing n w with
  | zero => exact h.elim
  | succ left ih =>
    simp only [amountVC] at h
    obtain ⟨b, w1, hs, hp, hb, h⟩ := branch_sound hr.path h
    cases b
    · obtain ⟨c, w2, h1, h2, h3, h4, h5⟩ := ih (hr.same hs hp) h
      exact ⟨c, w2, h1, by omega, hs.trans h3, h4, h5⟩
    · have := hb.mp rfl
      rw [prop_mkEq] at this
      exact ⟨n, w1, by simpa [Env.int] using this, by omega, hs, hr.same hs hp, h⟩

/-! ### One value for all paths of a call -/

theorem prop_pick (c p q : Term) : E.prop (Term.mkPick.pick c p q) ↔ (E.prop c ∧ E.prop p) ∨ (¬ E.prop c ∧ E.prop q) := by
  unfold Term.mkPick.pick
  by_cases hc : E.prop c <;> split <;> simp_all [Env.prop]

theorem prop_mkPick (c p q : Term) : E.prop (Term.mkPick c p q) ↔ (E.prop c ∧ E.prop p) ∨ (¬ E.prop c ∧ E.prop q) := by
  unfold Term.mkPick
  by_cases hc : E.prop c <;> (repeat' split) <;> simp_all [Env.prop, prop_pick]

/-- If the call returns and the paths know what is true here, one of the two conditions holds, by the answer. If they know something else, both do. -/
theorem answer_sound : ∀ {a b : VC} {returns known t : Term}, answer a b = some (returns, known, t) → E.prop returns →
    (E.prop known → (E.prop t → a.holds E) ∧ (¬ E.prop t → b.holds E)) ∧ (¬ E.prop known → a.holds E ∧ b.holds E) := by
  intro a
  induction a with
  | done p =>
    intro b returns known t h _
    unfold answer at h
    split at h <;> simp_all
    obtain ⟨rfl, rfl, rfl, rfl⟩ := h
    simp [VC.holds, Env.prop]
  | fail =>
    intro b returns known t h hr
    cases b <;> simp only [answer, reduceCtorEq] at h
    cases h
    exact hr.elim
  | need p a ih =>
    intro b returns known t h hr
    cases b <;> simp only [answer, reduceCtorEq] at h
    rename_i p' b
    split at h
    · rename_i hp; subst hp
      split at h
      · rename_i hab
        cases h
        rw [prop_mkAnd] at hr
        have := ih hab hr.2
        simp only [VC.holds]
        by_cases hk : E.prop known <;> simp_all
      · cases h
    · cases h
  | assume p a ih =>
    intro b returns known t h hr
    cases b <;> simp only [answer, reduceCtorEq] at h
    rename_i p' b
    split at h
    · rename_i hp; subst hp
      split at h
      · rename_i returns' known' t' hab
        cases h
        have hr : E.prop p → E.prop returns' := by
          split at hr
          · simp_all
          · simp only [prop_mkOr, prop_mkNot] at hr; exact fun h => hr.resolve_left (fun h' => h' h)
        simp only [VC.holds, prop_mkAnd]
        by_cases hp : E.prop p
        · have := ih hab (hr hp)
          by_cases hk : E.prop known' <;> simp_all
        · simp [hp]
      · cases h
    · cases h
  | fork c a a' iha iha' =>
    intro b returns known t h hr
    cases b <;> simp only [answer, reduceCtorEq] at h
    rename_i c' b b'
    split at h
    · rename_i hc; subst hc
      split at h
      · rename_i r1 k1 t1 r2 k2 t2 h1 h2
        have h1 := iha h1
        have h2 := iha' h2
        split at h
        · cases h
          simp only [prop_mkAnd, prop_mkNot] at hr
          simpa [VC.holds, hr.1] using h2 hr.2
        · split at h
          · cases h
            rw [prop_mkAnd] at hr
            simpa [VC.holds, hr.1] using h1 hr.2
          · cases h
            simp only [prop_mkPick] at hr
            simp only [VC.holds, prop_mkPick]
            by_cases hc : E.prop c <;> simp_all
      · cases h
    · cases h
  | _ => intro b returns known t h; cases b <;> simp [answer] at h

theorem answerVC_sound {w w' : SWorld} {W : World} {yes : Bool} {r : Option SVal} (hr : Rep E w W) {W' : World} (hr' : Rep E w' W')
    (h : (answerVC w yes r w').holds E) :
    Rep E w W' ∧ ∃ b : Bool, r.map (SVal.den E) = some (.num (Cil.flag b)) ∧ b = yes := by
  unfold answerVC at h
  split at h
  case isFalse => exact h.elim
  rename_i hs
  refine ⟨hr'.again hs.1.symm hs.2.1.symm hs.2.2.symm hr.path hr.rule, ?_⟩
  split at h
  · rename_i u
    split at h
    · rename_i q hq
      have hv : (SVal.i32 u).den E = .num (Cil.flag yes) := by
        rcases asFlag_int (E := E) hq with ⟨h1, h2⟩ | ⟨h1, h2⟩ <;> cases yes <;>
          simp_all [VC.holds, SVal.den, Cil.flag]
      exact ⟨yes, by simp [hv], rfl⟩
    · have hv : (SVal.i32 u).den E = .num (Cil.flag yes) := by
        obtain ⟨h1, h2⟩ := h
        have h2 := h2 h1
        simp only [Env.prop, Env.int] at h1
        rcases h1 with h1 | h1 <;> cases yes <;> simp_all [VC.holds, SVal.den, Cil.flag, Env.prop, Env.int]
      exact ⟨yes, by simp [hv], rfl⟩
  · exact h.elim

/-- The paths stay apart, or the call does not return, or it returns the one value with which the run goes on. -/
theorem joinVC_sound {p : Program} {c : SFrame} {w : SWorld} {W : World} {run : (Option SVal → SWorld → VC) → VC} {never : SWorld → VC} {split : Unit → VC}
    {k : Option SVal → SWorld → VC} (hr : Rep E w W)
    (sound : ∀ k, (run k).holds E → ∃ n v w' W', Program.run p n (c.den E) W = .returned (v.map (SVal.den E)) W' ∧ Rep E w' W' ∧
      OptOk E w'.news.length v ∧ w.news.length ≤ w'.news.length ∧ (k v w').holds E)
    (h : (joinVC p c w run never split k).holds E) :
    (split ()).holds E ∨ (∃ w', w.Same w' ∧ Rep E w' W ∧ (never w').holds E) ∨
      ∃ n v w' W', Program.run p n (c.den E) W = .returned (v.map (SVal.den E)) W' ∧ Rep E w' W' ∧ OptOk E w'.news.length v ∧
        w.news.length ≤ w'.news.length ∧ (k v w').holds E := by
  unfold joinVC at h
  split at h
  case isFalse => exact .inl h
  split at h
  case h_2 => exact .inl h
  rename_i returns known t ha
  obtain ⟨b, w1, hs, hp, hb, h⟩ := branch_sound hr.path h
  split at h
  case isFalse => exact .inr (.inl ⟨w1, hs, hr.same hs hp, h⟩)
  rename_i hb'
  obtain ⟨h1, h2⟩ := answer_sound (E := E) ha (hb.mp hb')
  have value : ∀ yes, (run (answerVC w yes)).holds E → ∃ n W', Program.run p n (c.den E) W = .returned (some (.num (Cil.flag yes))) W' ∧ Rep E w1 W' := by
    intro yes h
    obtain ⟨n, v, w', W', h3, h4, _, _, h5⟩ := sound _ h
    obtain ⟨h6, b, h7, rfl⟩ := answerVC_sound hr h4 h5
    exact ⟨n, W', by rw [h3, h7], h6.same hs hp⟩
  -- If a path knew something false, the call would return both truth values.
  have hk : E.prop known := Classical.byContradiction fun hk => by
    obtain ⟨n, W1, h3, _⟩ := value true (h2 hk).1
    obtain ⟨m, W2, h4, _⟩ := value false (h2 hk).2
    have h3 := run_more h3 m
    have h4 := run_more h4 n
    rw [Nat.add_comm, h3] at h4
    simp [Cil.flag] at h4
  obtain ⟨h1, h2⟩ := h1 hk
  have ok : OptOk E w1.news.length (some (.i32 t.mkFlag)) := by intro u hu; cases hu; exact in32_flag t
  have hn : w.news.length ≤ w1.news.length := by rw [hs.news]; exact Nat.le_refl _
  by_cases ht : E.prop t
  · obtain ⟨n, W', h3, h4⟩ := value true (h1 ht)
    exact .inr (.inr ⟨n, _, w1, W', by rw [h3, Option.map_some, den_flag t true (by simp [ht])], h4, ok, hn, h hk⟩)
  · obtain ⟨n, W', h3, h4⟩ := value false (h2 ht)
    exact .inr (.inr ⟨n, _, w1, W', by rw [h3, Option.map_some, den_flag t false (by simp [ht])], h4, ok, hn, h hk⟩)

/-! ## Methods that count, and `SequenceEqual` -/

section
variable {p : Program} (hi : p.image = E.image) (hE : E.world.Ok E.image) (hR : E.RuleOk p) {w : SWorld} {W : World}

include hi hE hR in
theorem countVC_sound {t : Nat} {m : Method} {stack : List SVal} {goOn : List SVal → SWorld → VC} (hr : Rep E w W)
    (hs : AllOk E w.news.length stack) (hm : p.image.method t = some m) (hc : isCounter w t = true)
    (h : (countVC E.params p m stack w goOn).holds E) :
    ∃ args rest v callee w', popArgs m.params.length (stack.map (SVal.den E)) = some (args, rest.map (SVal.den E)) ∧
      enter p t args = some callee ∧ (∃ n, run p n callee W = .returned (some (v.den E)) W) ∧ w.Same w' ∧ Rep E w' W ∧
      AllOk E w.news.length (v :: rest) ∧ (goOn (v :: rest) w').holds E := by
  unfold countVC at h
  split at h
  case h_2 => exact h.elim
  rename_i x l s r b k kx hfound hparams
  obtain ⟨c, hrule, hcounted⟩ := Option.bind_eq_some_iff.mp hfound
  split at h
  case h_2 => exact h.elim
  rename_i bl kl hleft
  split at h
  case isFalse => exact h.elim
  rename_i hcond
  obtain ⟨hl, rfl, hpure, hx⟩ := hcond
  obtain ⟨a, w', ha, hsame, hr', h⟩ := nonNull_sound hr h
  obtain ⟨hlt, h⟩ := h
  replace h := h hlt
  have hloc : E.loc l = some a := by simpa [SVal.den] using ha
  obtain ⟨_, hpairs, hcounts⟩ := hR c (hr.rule c hrule)
  obtain ⟨i, hi'⟩ := List.mem_iff_getElem?.mp (List.mem_of_find?_eq_some hcounted)
  obtain ⟨_, hleftOk, _⟩ := hpairs i r hi'
  obtain ⟨_, hcount⟩ := hcounts.1 r hcounted
  have hW := pure_world hr hpure
  rw [hi] at hl hleft
  obtain ⟨ys, hys⟩ := hs.tail.head.2 b k hl a hloc
  -- The entry of the left parameter.
  have hlt' : E.index < (E.items (E.loc (.arg r.left))).length := by
    simp only [Env.prop] at hlt; simp only [Env.int] at hlt; omega
  obtain ⟨n, hin⟩ : ∃ n, E.loc (.arg r.left) = some n := by
    cases hq : E.loc (.arg r.left) with
    | none => rw [hq] at hlt'; simp [Env.items] at hlt'
    | some n => exact ⟨n, rfl⟩
  have hitem : (E.items (E.loc (.arg r.left)))[E.index]? = some (x.den E) ∧ HasKind E.image E.world.heap kx (x.den E) := by
    obtain ⟨xs, hxs⟩ : ∃ xs, E.world.heap[n]? = some (.items bl kx xs) := by
      have : ∃ v, E.args[r.left]? = some v ∧ v.address = some n := by
        simp only [Env.loc] at hin
        cases hv : E.args[r.left]? with
        | none => simp [hv] at hin
        | some v => exact ⟨v, rfl, by simpa [hv] using hin⟩
      exact hleftOk.2 bl kx hleft n hin
    rw [items_eq hin hxs] at hlt' ⊢
    simp only [Option.map_eq_some_iff] at hx
    obtain ⟨⟨v, known⟩, hv, rfl⟩ := hx
    obtain ⟨h1, _, _⟩ := itemValue_sound (q := none) hE hin hleft hxs hlt' hv
    exact ⟨h1, (hE.arrays n bl kx xs hxs).2 _ (List.mem_of_getElem? h1)⟩
  have hmem : t ∈ c.counters := by
    simp only [isCounter, hrule, Option.any_some, List.contains_iff_mem] at hc; exact hc
  obtain ⟨callee, n, henter, hrun⟩ := hcount t hmem m b k kx hm hparams a ys (x.den E) hys (hi ▸ hitem.2)
  have hmax := (hE.arrays a b k ys hys).1
  have hint : E.int (.count l (.arg r.left)) = (ys.countP (E.equal · (x.den E)) : Nat) := by
    simp only [Env.int, items_eq hloc hys, hitem.1, Option.getD_some]
  have hle : ys.countP (E.equal · (x.den E)) ≤ ys.length := List.countP_le_length
  have hzero : E.int (.lit 0) = 0 := by simp only [Env.int]
  have hbig : E.int (.lit 0x7FFFFFC7) = 0x7FFFFFC7 := by simp only [Env.int]
  refine ⟨[.ref (some a), x.den E], s, .i32 (.count l (.arg r.left)), callee, w', ?_, henter, ⟨n, ?_⟩, hsame, hr', ?_, h ?_⟩
  · simp [hparams, popArgs, SVal.den, hloc]
  · rw [hW, hrun]; simp only [SVal.den, hint, BitVec.ofInt_natCast]
  · exact AllOk.cons (by simp only [SVal.Ok, hint, In32]; omega) hs.tail.tail
  · simp only [countTerm, Env.prop, hint, hzero, hbig]; omega

/-- Two worlds that one symbolic world stands for have the same arrays. -/
theorem keepsArrays_rep {w : SWorld} {W W' : World} (hr : Rep E w W) (hr' : Rep E w W') : keepsArrays W.heap W'.heap = true := by
  simp only [keepsArrays, List.all_eq_true, List.mem_range]
  intro a ha
  by_cases hold : a < E.world.heap.length
  · have hget : E.world.heap[a]? = some E.world.heap[a] := List.getElem?_eq_getElem hold
    generalize E.world.heap[a] = o at hget
    cases o with
    | inst exact types values =>
      obtain ⟨_, h1, _⟩ := hr.old a _ _ _ hget
      simp only [h1]
    | delegate t m => simp only [hr.delegates a t m hget]
    | items l k vs => simp only [hr.arrays a l k vs hget, hr'.arrays a l k vs hget, beq_self_eq_true]
    | reverseIterator x => simp only [hr.iterators a x hget]
    | comparer t m => simp only [hr.comparers a t m hget]
  · have hn : a - E.world.heap.length < w.news.length := by have := hr.size; omega
    have hget : w.news[a - E.world.heap.length]? = some w.news[a - E.world.heap.length] := List.getElem?_eq_getElem hn
    obtain ⟨O, h1, h2⟩ := hr.news _ _ hget
    obtain ⟨O', h1', h2'⟩ := hr'.news _ _ hget
    have e : E.world.heap.length + (a - E.world.heap.length) = a := by omega
    rw [e] at h1 h1'
    generalize w.news[a - E.world.heap.length] = o at h2 h2'
    rw [h1, h1']
    cases o with
    | inst c fields => obtain ⟨_, rfl, _⟩ := h2; rfl
    | delegate t m | comparer t m => cases h2; rfl
    | items elem vs => cases h2; cases h2'; simp only [beq_self_eq_true]
    | growing | gathered => cases h2; cases h2'; simp only [beq_self_eq_true]

/-- The calls of a comparer, one pair after the other, if each of them returns what `equal` says and leaves the world as `w` describes it. -/
theorem pairs_run {equal : Value → Value → Bool} {m : Nat} {target : Option Nat} : ∀ (es : List (Value × Value)) (W : World), Rep E w W →
    (∀ e ∈ es, ∀ W, Rep E w W → ∃ c n W', enter p m (bound target ++ [e.1, e.2]) = some c ∧
      run p n c W = .returned (some (.num (Cil.flag (equal e.1 e.2)))) W' ∧ Rep E w W') →
    ∃ calls n W', enterAll p m target es = some calls ∧
      runAll (run p n) calls W = .returned (some (.num (Cil.flag (es.all fun e => equal e.1 e.2)))) W' ∧ Rep E w W'
  | [], W, hr, _ => ⟨[], 0, W, rfl, rfl, hr⟩
  | (x, y) :: es, W, hr, h => by
    obtain ⟨c, n, W1, h1, h2, h3⟩ := h _ (List.mem_cons_self ..) W hr
    obtain ⟨cs, n', W2, h4, h5, h6⟩ := pairs_run es W1 h3 fun e he => h e (List.mem_cons_of_mem _ he)
    simp only at h1 h2
    have hkeep := keepsArrays_rep hr h3
    refine ⟨c :: cs, ?_⟩
    cases hq : equal x y with
    | false =>
      refine ⟨n, W1, by simp only [enterAll, h1, h4], ?_, h3⟩
      simp only [runAll, h2, hkeep, hq, Cil.flag, List.all_cons, Bool.false_and]; simp
    | true =>
      refine ⟨n + n', W2, by simp only [enterAll, h1, h4], ?_, h6⟩
      simp only [runAll, run_more h2 n', hkeep, hq, Cil.flag, List.all_cons, Bool.true_and]
      rw [runAll_more (go := run p n') (fun f w v w' h => by rw [Nat.add_comm]; exact run_more h n) cs W1 _ _ h5]; simp [Cil.flag]

include hi hE in
/-- The facts about the entry at the current position are true. -/
theorem givenVC_sound {args : List SVal} (hargs : ∀ n, AllOk E n args) (hargs' : args.map (SVal.den E) = E.args) (hA : ArgsOk E.image E.world.heap E.params E.args)
    {a b : Nat} {at_ : Option Nat} {la lb : Bool} {ka kb : Kind} (hta : locItems E.image E.params (.arg a) = some (la, ka)) (htb : locItems E.image E.params (.arg b) = some (lb, kb))
    (hko : ka ≠ .other ∧ kb ≠ .other) (ha : E.spot at_ < (E.items (E.loc (.arg a))).length) (hb : E.spot at_ < (E.items (E.loc (.arg b))).length) :
    ∀ (qs : List Pair) (n : Nat) {w : SWorld} {k : SWorld → VC}, (∀ (m : Nat) (q : Pair), qs[m]? = some q → E.same (n + m) = E.compares q.items q.left q.right ∧ E.Knows (.arg q.left) ∧ E.Knows (.arg q.right)) →
      Rep E w W → w.writes = [] → (givenVC E.params p args a b at_ n qs w k).holds E → ∃ w', w.Same w' ∧ Rep E w' W ∧ (k w').holds E
  | [], _, w, _, _, hr, _, h => ⟨w, .refl w, hr, h⟩
  | q :: qs, n, w, k, hq, hr, hw, h => by
    have rest (m : Nat) (q' : Pair) (h' : qs[m]? = some q') := by
      have := hq (m + 1) q' (by simpa using h'); rwa [show n + (m + 1) = n + 1 + m by omega] at this
    simp only [givenVC] at h
    split at h
    · rename_i hc
      obtain ⟨rfl, rfl, horder, hlate, hplain, hknown⟩ := hc
      obtain ⟨hsame, hka, hkb⟩ := hq 0 q rfl
      have htrue : E.same n = true := by
        have := (verdict_sound hr.path hknown).mp rfl
        simp only [sameTrue, Env.prop] at this; simp only [Env.int] at this
        cases hv : E.same n with
        | true => rfl
        | false => rw [hv] at this; simp at this
      obtain ⟨x, y, t, w1, gx, gy, _, _, ht, hs1, hr1, h⟩ := entriesVC_sound hi hE hargs hr (by intro u hu; cases hu) hka hkb ha hb h
      have hkx := entry_known hE hka hta hko.1 (List.mem_of_getElem? gx)
      have hky := entry_known hE hkb htb hko.2 (List.mem_of_getElem? gy)
      have hprop : E.prop t := by
        rw [ht, hargs', entries_later hE hr hw hA (hi ▸ hplain) hkx hky (by rw [hlate]; intro h; cases h)]
        rw [Nat.add_zero] at hsame
        rw [hsame] at htrue
        unfold Env.compares at htrue
        cases hla : E.loc (.arg q.left) with
        | none => rw [hla] at ha; simp [Env.items] at ha
        | some r => cases hlb : E.loc (.arg q.right) with
          | none => rw [hlb] at hb; simp [Env.items] at hb
          | some r' =>
            simp only [hla, hlb, Bool.and_eq_true, List.all_eq_true] at htrue gx gy
            have := htrue.2 (x.den E, y.den E) (List.mem_iff_getElem?.mpr ⟨E.spot at_, List.getElem?_zip_eq_some.mpr ⟨gx, gy⟩⟩)
            simpa only [Env.matched, horder, Bool.false_eq_true, ite_false] using this
      have hs2 : w1.Same { w1 with path := learn w1.path t true } := ⟨rfl, rfl, rfl, rfl⟩
      obtain ⟨w', h1, h2, h3⟩ := givenVC_sound hargs hargs' hA hta htb hko ha hb qs (n + 1) rest (hr1.same hs2 (learn_sound hr1.path (by simpa using hprop)))
        (by rw [show ({ w1 with path := learn w1.path t true } : SWorld).writes = w1.writes from rfl, hs1.writes]; exact hw) (h hprop)
      exact ⟨w', (hs1.trans hs2).trans h1, h2, h3⟩
    · exact givenVC_sound hargs hargs' hA hta htb hko ha hb qs (n + 1) rest hr hw h

/-- What `candidates` finds stands at its position. -/
theorem candidates_mem {a b : Nat} : ∀ (qs : List Pair) (n m : Nat) (it : Items), (m, it) ∈ Compared.candidates a b n qs →
    it.anyOrder = false ∧ it.late = false ∧ ∃ i q, m = n + i ∧ qs[i]? = some q ∧ q.items = it
  | [], _, _, _, h => by cases h
  | q :: qs, n, m, it, h => by
    have rest (h : (m, it) ∈ Compared.candidates a b (n + 1) qs) : it.anyOrder = false ∧ it.late = false ∧ ∃ i q', m = n + i ∧ (q :: qs)[i]? = some q' ∧ q'.items = it := by
      obtain ⟨h1, h2, i, q', h3, h4, h5⟩ := candidates_mem qs (n + 1) m it h
      exact ⟨h1, h2, i + 1, q', by omega, by simpa using h4, h5⟩
    simp only [Compared.candidates] at h
    split at h
    · rename_i hc
      rcases List.mem_cons.mp h with h | h
      · cases h; exact ⟨hc.2.2.1, hc.2.2.2, 0, q, rfl, rfl, rfl⟩
      · exact rest h
    · exact rest h

private theorem any_some {α : Type} {f : α → Bool} {o : Option α} (h : o.any f = true) : ∃ a, o = some a ∧ f a = true := by
  cases o with
  | none => cases h
  | some a => exact ⟨a, rfl, h⟩

include hi hE hR in
theorem sequenceVC_sound {stack : List SVal} {each : SFrame → SWorld → (Option SVal → SWorld → VC) → VC} {goOn : List SVal → SWorld → VC}
    (heach : ∀ i junk {f : SFrame} {w : SWorld} {W : World} {k : Option SVal → SWorld → VC}, Rep (E.at i junk) w W →
      f.Ok (E.at i junk) w.news.length → (each f w k).holds (E.at i junk) → ∃ n v w' W', run p n (f.den (E.at i junk)) W =
        .returned (v.map (SVal.den (E.at i junk))) W' ∧ Rep (E.at i junk) w' W' ∧ OptOk (E.at i junk) w'.news.length v ∧
        (k v w').holds (E.at i junk))
    (hr : Rep E w W) (hs : AllOk E w.news.length stack) (h : (sequenceVC E.params p stack w each goOn).holds E) :
    ∃ n c a b rest w', stack.map (SVal.den E) = .ref (some c) :: .ref (some b) :: .ref (some a) :: rest.map (SVal.den E) ∧
      ∃ la ka xs lb kb ys target m, W.heap[a]? = some (.items la ka xs) ∧ W.heap[b]? = some (.items lb kb ys) ∧
        W.heap[c]? = some (.comparer target m) ∧ (p.image.method m).any (·.returns == some .bool) = true ∧
        p.image.areTexts ka = false ∧ p.image.areTexts kb = false ∧ w.Same w' ∧ Rep E w' W ∧ AllOk E w.news.length rest ∧ (goOn (.i32 (.flag (sameTrue n)) :: rest) w').holds E ∧
        (xs.length ≠ ys.length → (SVal.i32 (.flag (sameTrue n))).den E = .num (.i32 0)) ∧
        (xs.length = ys.length → ∃ calls f W', enterAll p m target (xs.zip ys) = some calls ∧
          runAll (run p f) calls W = .returned (some ((SVal.i32 (.flag (sameTrue n))).den E)) W' ∧ Rep E w' W') := by
  unfold sequenceVC at h
  split at h
  case h_2 => exact h.elim
  rename_i c lb la s r args known hrule hstart
  split at h
  case h_2 => exact h.elim
  rename_i m target hcmp
  simp only at h
  split at h
  case h_2 =>
    split at h
    · exact h.elim
    · simp only [undecided, VC.holds, Env.prop, false_and] at h
  rename_i n it hfound
  split at h
  case isFalse => exact h.elim
  rename_i hcond
  obtain ⟨hat, hplain, hsteady, htsteady, hxa, hxb, hret⟩ := hcond
  have hmem : (n, it) ∈ Compared.candidates la lb 0 r.pairs := by
    split at hfound
    · rename_i q hq; cases hfound; rw [hq]; exact List.mem_cons_self ..
    · obtain ⟨_, _, h⟩ := Option.bind_eq_some_iff.mp hfound
      exact List.mem_of_find?_eq_some h
  obtain ⟨horder, hlate, i, pr, hni, hpair, rfl⟩ := candidates_mem _ _ _ _ hmem
  obtain rfl : n = i := by omega
  rw [hpair] at hat
  simp only [Option.any_some, Bool.and_eq_true, beq_iff_eq] at hat
  obtain ⟨rfl, rfl⟩ := hat
  obtain ⟨hA, hpairs, _⟩ := hR r (hr.rule r hrule)
  obtain ⟨_, hden0, hargsOk⟩ := start_sound hA hstart
  obtain ⟨hval, _, _⟩ := hpairs n pr hpair
  obtain ⟨a, w1, ha, hs1, hr1, h⟩ := nonNull_sound hr h
  obtain ⟨b, w2, hb, hs2, hr2, h⟩ := nonNull_sound hr1 h
  have hsame := hs1.trans hs2
  have hla : E.loc (.arg pr.left) = some a := by simpa [SVal.den] using ha
  have hlb : E.loc (.arg pr.right) = some b := by simpa [SVal.den] using hb
  obtain ⟨hall, h⟩ := h
  obtain ⟨ac, tr, hc, hgetc, htok, hteq⟩ := comparer_sound hr hcmp
  have hka : E.Knows (.arg pr.left) := hs.tail.tail.head
  have hkb : E.Knows (.arg pr.right) := hs.tail.head
  -- Both are what their types say.
  obtain ⟨⟨la', ka⟩, hta, hxa⟩ := any_some hxa
  obtain ⟨⟨lb', kb⟩, htb, hxb⟩ := any_some hxb
  rw [hi] at hta htb
  simp only [Bool.and_eq_true, Bool.not_eq_true', bne_iff_ne] at hxa hxb
  obtain ⟨⟨hxa, hkoa⟩, ⟨hxb, hkob⟩⟩ := And.intro hxa hxb
  have hko : ka ≠ .other ∧ kb ≠ .other := ⟨hkoa, hkob⟩
  obtain ⟨xs, hxs⟩ := hka.2 la' ka hta a hla
  obtain ⟨ys, hys⟩ := hkb.2 lb' kb htb b hlb
  have hcompares : E.same n = (xs.length == ys.length && (xs.zip ys).all fun e => E.entries pr.items e.1 e.2) := by
    rw [hval]; unfold Env.compares
    simp only [hla, hlb, Env.items, hxs, hys, Env.matched, horder, Bool.false_eq_true, ite_false]
  have hden : (SVal.i32 (.flag (sameTrue n))).den E = .num (Cil.flag (E.same n)) :=
    den_flag (sameTrue n) (E.same n) (by simp only [sameTrue, Env.prop]; simp only [Env.int]; cases E.same n <;> simp)
  have hw0 : w2.writes = [] := by
    rw [hsame.writes]; simp only [SWorld.steady, Bool.and_eq_true, List.isEmpty_iff] at hsteady; exact hsteady.1.1
  have hst2 : w2.steady = true := by
    simp only [SWorld.steady, hsame.writes, hsame.news, hsame.statics] at hsteady ⊢; exact hsteady
  refine ⟨n, ac, a, b, s, w2, by simp only [List.map_cons, hc]; simp only [SVal.den, hla, hlb], la', ka, xs, lb', kb, ys, tr, m, hr.arrays a _ _ _ hxs, hr.arrays b _ _ _ hys, hgetc, hret, hi ▸ hxa, hi ▸ hxb,
    hsame, hr2, hs.tail.tail.tail, h, fun hne => ?_, fun hlen => ?_⟩
  · rw [hden, hcompares]; simp [hne, Cil.flag]
  · rw [hden, hcompares]
    simp only [hlen, beq_self_eq_true, Bool.true_and]
    refine pairs_run (equal := E.entries pr.items) _ W hr2 fun e he W1 hrep => ?_
    obtain ⟨j, hn⟩ := List.mem_iff_getElem?.mp he
    obtain ⟨hx, hy⟩ := List.getElem?_zip_eq_some.mp hn
    let E' := E.at j fun _ => .code 0
    have hrep' : Rep E' w2.anywhere W1 := rep_at hst2 hrep j _
    have hall := hall j fun _ => .code 0
    have hja : j < (E.items (E.loc (.arg pr.left))).length := by rw [items_eq hla hxs]; exact (List.getElem?_eq_some_iff.mp hx).1
    have hjb : j < (E.items (E.loc (.arg pr.right))).length := by rw [items_eq hlb hys]; exact (List.getElem?_eq_some_iff.mp hy).1
    obtain ⟨_, hden0, hargsOk⟩ := start_sound (E := E') hA hstart
    obtain ⟨wg, hsameg, hrg, hall⟩ := givenVC_sound (E := E') (at_ := none) hi hE hargsOk hden0 hA hta htb hko hja hjb r.pairs 0
      (fun m q hq => by rw [Nat.zero_add]; exact hpairs m q hq) hrep' hw0 hall
    obtain ⟨x, y, t, w3, gx, gy, okx, oky, ht, hsame3', hr3, hbody⟩ := entriesVC_sound (E := E') (q := none) hi hE hargsOk hrg (by intro u hu; cases hu) hka hkb hja hjb hall
    have hsame3 := hsameg.trans hsame3'
    replace gx : some e.1 = some (x.den E') := by rw [← hx, ← items_eq hla hxs]; exact gx
    replace gy : some e.2 = some (y.den E') := by rw [← hy, ← items_eq hlb hys]; exact gy
    simp only [Option.some.injEq] at gx gy
    have hentries : (E'.prop t ↔ E.entries pr.items e.1 e.2 = true) := by
      have hkx : E.Known e.1 := known_of_kind ((hE.arrays a _ _ xs hxs).2 _ (List.mem_of_getElem? hx)) hko.1
      have hky : E.Known e.2 := known_of_kind ((hE.arrays b _ _ ys hys).2 _ (List.mem_of_getElem? hy)) hko.2
      rw [ht, hden0, ← gx, ← gy, ← entries_later hE hrep hw0 hA (hi ▸ hplain) hkx hky (r := none) (by rw [hlate]; intro h; cases h)]; exact Iff.rfl
    have hsn : w3.news = w2.news := hsame3.news
    have htargs : (target.toList.map (SVal.den E')) = bound tr := by
      cases target with
      | none => cases tr with
        | none => rfl
        | some o => cases hteq
      | some u => cases tr with
        | none => cases hteq
        | some o =>
          simp only [Option.map_some, Option.some.injEq] at hteq
          simp only [Option.toList, List.map_cons, List.map_nil]
          rw [(sval_steady (by simpa using htsteady) j _ 0).1, hteq]; rfl
    have hargs : AllOk E' w3.news.length (target.toList ++ [x, y]) := by
      intro v hv
      rcases List.mem_append.mp hv with hv | hv
      · cases target with
        | none => cases hv
        | some u =>
          simp only [Option.toList, List.mem_singleton] at hv; subst hv
          rw [hsn, hsame.news]
          exact (sval_steady (by simpa using htsteady) j _ _).2 (htok _ rfl)
      · rcases List.mem_cons.mp hv with rfl | hv
        · exact okx _
        · rw [List.mem_singleton.mp hv]; exact oky _
    obtain ⟨f, hf, hfok, hbody⟩ := enterVC_sound hargs hbody
    obtain ⟨n', v, w4, W2, hrun, hr4, hvok, hbody⟩ := heach j _ hr3 hfok hbody
    split at hbody
    case isFalse => exact hbody.elim
    rename_i hsameWorld
    split at hbody
    case h_2 => exact hbody.elim
    rename_i u
    split at hbody
    case h_2 => exact hbody.elim
    rename_i q hq
    refine ⟨f.den E', n', W2, ?_, ?_, ?_⟩
    · rw [← hf, List.map_append, htargs]; simp only [List.map_cons, List.map_nil, gx, gy]
    · rw [hrun]
      have : (SVal.i32 u).den E' = .num (Cil.flag (E.entries pr.items e.1 e.2)) := by
        have hb : (E'.prop q ↔ E'.prop t) := hbody
        rw [hentries] at hb
        rcases asFlag_int E' hq with ⟨h1, h2⟩ | ⟨h1, h2⟩
        · rw [hb.mp h1]; simp only [SVal.den, h2]; rfl
        · have : E.entries pr.items e.1 e.2 = false := by
            cases hv : E.entries pr.items e.1 e.2 with
            | false => rfl
            | true => exact (h1 (hb.mpr hv)).elim
          rw [this]; simp only [SVal.den, h2]; rfl
      rw [Option.map_some]; exact congrArg (fun v => Res.returned (some v) W2) this
    · obtain ⟨e1, e2, e3⟩ := hsameWorld
      have back : Rep E' w2.anywhere W2 := hr4.again (by exact e1.symm) (by exact e2.symm) (by exact e3.symm)
        hrep'.path hr2.rule
      have := rep_at (E := E') (w := w2.anywhere) hst2 back E.index E.junk
      exact this.again rfl rfl rfl hr2.path hr2.rule
include hi hE in
/-- What the rule says about all entries is true of this one. -/
theorem knownVC_sound {args : List SVal} (hargs : ∀ n, AllOk E n args) (hargs' : args.map (SVal.den E) = E.args) (hA : ArgsOk E.image E.world.heap E.params E.args) {r : Compared}
    (hpairs : ∀ (m : Nat) (q : Pair), r.pairs[m]? = some q → E.same m = E.compares q.items q.left q.right ∧ E.Knows (.arg q.left) ∧ E.Knows (.arg q.right)) {l : Loc} {at_ : Option Nat}
    (hin : E.spot at_ < (E.items (E.loc l)).length) {k : SWorld → VC} (hr : Rep E w W) (hw : w.writes = []) (h : (knownVC E.params p args r l at_ w k).holds E) :
    ∃ w', w.Same w' ∧ Rep E w' W ∧ (k w').holds E := by
  unfold knownVC at h
  split at h
  case h_2 => exact ⟨w, .refl w, hr, h⟩
  split at h
  case isFalse => exact ⟨w, .refl w, hr, h⟩
  rename_i hk
  obtain ⟨⟨la, ka⟩, hta, hko⟩ := any_some hk
  rw [hi] at hta
  have hko : ka ≠ .other := by simpa using hko
  exact givenVC_sound hi hE hargs hargs' hA hta hta ⟨hko, hko⟩ hin hin r.pairs 0 (fun m q hq => by rw [Nat.zero_add]; exact hpairs m q hq) hr hw h

/-- The condition of a scan returns what is asked, and leaves the world as `w` describes it. -/
theorem askVC_sound {m : Nat} {target : Option SVal} {tr : Option Nat} {x : SVal} {each : SFrame → SWorld → (Option SVal → SWorld → VC) → VC} {yes : Bool}
    (heach : ∀ {f : SFrame} {w : SWorld} {W : World} {k : Option SVal → SWorld → VC}, Rep E w W → f.Ok E w.news.length → (each f w k).holds E →
      ∃ n v w' W', run p n (f.den E) W = .returned (v.map (SVal.den E)) W' ∧ Rep E w' W' ∧ OptOk E w'.news.length v ∧ (k v w').holds E)
    (hr : Rep E w W) (htok : OptOk E w.news.length target) (hteq : target.map (SVal.den E) = tr.map fun o => .ref (some o)) (hx : x.Ok E w.news.length)
    (h : (askVC p m target x w each yes).holds E) :
    ∃ c n W', enter p m (bound tr ++ [x.den E]) = some c ∧ run p n c W = .returned (some (.num (Cil.flag yes))) W' ∧ Rep E w W' := by
  have go {as : List SVal} (hok : AllOk E w.news.length as) (h : (enterVC p m as fun f => each f w (answerVC w yes)).holds E) :
      ∃ c n W', enter p m (as.map (SVal.den E)) = some c ∧ run p n c W = .returned (some (.num (Cil.flag yes))) W' ∧ Rep E w W' := by
    obtain ⟨f, hf, hfok, h⟩ := enterVC_sound hok h
    obtain ⟨n, v, w', W', h1, h2, _, h3⟩ := heach hr hfok h
    obtain ⟨h4, b, h5, rfl⟩ := answerVC_sound hr h2 h3
    exact ⟨_, n, W', hf, by rw [h1, h5], h4⟩
  unfold askVC at h
  simp only at h
  split at h
  · cases tr with
    | none => exact go (AllOk.cons hx (by intro v hv; cases hv)) h
    | some o => cases hteq
  · rename_i l
    cases tr with
    | none => cases hteq
    | some o =>
      simp only [Option.map_some, Option.some.injEq] at hteq
      have hl : E.loc l = some o := by simpa [SVal.den] using hteq
      have := go (AllOk.cons (htok _ rfl) (AllOk.cons hx (by intro v hv; cases hv))) (h (by simp only [Env.prop, isNull_iff, hl]; simp))
      simpa only [List.map_cons, hteq, bound, List.map_nil, List.cons_append, List.nil_append] using this
  · rename_i u _
    cases tr with
    | none => cases hteq
    | some o =>
      simp only [Option.map_some, Option.some.injEq] at hteq
      have := go (AllOk.cons (htok _ rfl) (AllOk.cons hx (by intro v hv; cases hv))) h
      simpa only [List.map_cons, hteq, bound, List.map_nil, List.cons_append, List.nil_append] using this

theorem scan_number {s : Scan} : ∀ (ss : List Scan) (n m : Nat), s.number n ss = some m → ∃ i, m = n + i ∧ ss[i]? = some s
  | [], _, _, h => by cases h
  | s' :: ss, n, m, h => by
    simp only [Scan.number] at h
    split at h
    · rename_i hs
      simp only [Bool.and_eq_true, beq_iff_eq] at hs
      cases h; obtain ⟨_, _⟩ := s; obtain ⟨_, _⟩ := s'
      obtain ⟨rfl, rfl⟩ := hs; exact ⟨0, rfl, rfl⟩
    · obtain ⟨i, h1, h2⟩ := scan_number ss (n + 1) m h
      exact ⟨i + 1, by omega, by simpa using h2⟩

private theorem accepts_item {l : Loc} {k : Kind} {q : Option Nat} {v : SVal × Term} (h : itemValue l k q = some v) {i : Image} {heap : List Obj} {x : Value} (hx : HasKind i heap k x) :
    k.accepts x = true := by
  cases k <;> simp only [itemValue, reduceCtorEq] at h
  · obtain ⟨n, rfl⟩ := hx; rfl
  · obtain ⟨n, rfl⟩ := hx; rfl
  · obtain ⟨n, rfl, _⟩ := hx; rfl

include hi hE hR in
theorem scanVC_sound {t : Nat} {m : Method} {stack : List SVal} {each : SFrame → SWorld → (Option SVal → SWorld → VC) → VC} {goOn : List SVal → SWorld → VC} {split : Unit → VC}
    (heach : ∀ i junk {f : SFrame} {w : SWorld} {W : World} {k : Option SVal → SWorld → VC}, Rep (E.at i junk) w W →
      f.Ok (E.at i junk) w.news.length → (each f w k).holds (E.at i junk) → ∃ n v w' W', run p n (f.den (E.at i junk)) W =
        .returned (v.map (SVal.den (E.at i junk))) W' ∧ Rep (E.at i junk) w' W' ∧ OptOk (E.at i junk) w'.news.length v ∧
        (k v w').holds (E.at i junk))
    (hr : Rep E w W) (hs : AllOk E w.news.length stack) (hm : p.image.method t = some m) (h : (scanVC E.params p t stack w each goOn split).holds E) :
    (split ()).holds E ∨ ∃ args rest v callee w' W', popArgs m.params.length (stack.map (SVal.den E)) = some (args, rest.map (SVal.den E)) ∧
      enter p t args = some callee ∧ (∃ n, run p n callee W = .returned (some (v.den E)) W') ∧ w.Same w' ∧ Rep E w' W' ∧
      AllOk E w.news.length (v :: rest) ∧ (goOn (v :: rest) w').holds E := by
  unfold scanVC at h
  split at h
  case h_2 => exact .inl h
  rename_i kind elem c l s hscan
  refine .inr ?_
  split at h
  case h_2 => exact h.elim
  rename_i r args known0 md target x known hrule hstart hdel hitem
  split at h
  case isFalse => exact h.elim
  rename_i hcond
  obtain ⟨helem, hsteady, htsteady, hbool⟩ := hcond
  obtain ⟨a, w1, ha, hs1, hr1, h⟩ := nonNull_sound hr h
  obtain ⟨d, w2, hd, hs2, hr2, h⟩ := nonNull_sound hr1 h
  have hsame := hs1.trans hs2
  simp only at h
  split at h
  case h_1 => exact h.elim
  rename_i returns known' holds hanswer
  split at h
  case h_1 => simp only [unlisted, VC.holds, Env.prop, false_and] at h
  rename_i n hnumber
  split at h
  case isFalse => exact h.elim
  rename_i hsimple
  obtain ⟨hsimple, hfixed⟩ := hsimple
  obtain ⟨hall, h⟩ := h
  have hla : E.loc l = some a := by simpa [SVal.den] using ha
  have hkl : E.Knows l := hs.tail.head
  obtain ⟨hA, hpairs, _, hscans⟩ := hR r (hr.rule r hrule)
  obtain ⟨i, hni, hget⟩ := scan_number _ _ _ hnumber
  obtain rfl : n = i := by omega
  obtain ⟨hhits, hplace⟩ := hscans n _ hget hsimple hfixed
  obtain ⟨_, hden0, hargsOk⟩ := start_sound hA hstart
  obtain ⟨⟨b, elem'⟩, hlk, rfl⟩ := Option.map_eq_some_iff.mp helem
  simp only at hitem hscan h
  rw [hi] at hlk
  obtain ⟨ys, hys⟩ := hkl.2 b elem' hlk a hla
  have hitems : E.items (E.loc l) = ys := items_eq hla hys
  simp only at hhits hplace
  rw [hitems] at hhits hplace
  have harr := hE.arrays a b elem' ys hys
  obtain ⟨tr, hgetd, htok, hteq⟩ := delegate_sound hE hi hr hd hdel
  have hw0 : w2.writes = [] := by
    rw [hsame.writes]; simp only [SWorld.steady, Bool.and_eq_true, List.isEmpty_iff] at hsteady; exact hsteady.1.1
  have hst2 : w2.steady = true := by
    simp only [SWorld.steady, hsame.writes, hsame.news, hsame.statics] at hsteady ⊢; exact hsteady
  -- At every position the condition answers.
  have hask : ∀ i y, ys[i]? = some y → ∀ W1, Rep E w2 W1 → ∃ g n W', enter p md (bound tr ++ [y]) = some g ∧
      run p n g W1 = .returned (some (.num (Cil.flag (E.meets ⟨l, holds⟩ i)))) W' ∧ Rep E w2 W' := by
    intro i y hy W1 hrep
    let E' := E.at i fun _ => .code 0
    have hrep' : Rep E' w2.anywhere W1 := rep_at hst2 hrep i _
    have hli : E'.loc l = some a := by rw [loc_fixed E i _ hfixed]; exact hla
    have hib : i < ys.length := (List.getElem?_eq_some_iff.mp hy).1
    obtain ⟨gx, okx, knx⟩ := itemValue_sound (E := E') (q := none) hE hli hlk hys hib hitem
    have hin : E'.spot none < (E'.items (E'.loc l)).length := by rw [items_eq (E := E') hli hys]; exact hib
    have hbody := hall i (fun _ => .code 0) (by
      have h1 : E'.int .index = i := by simp only [Env.int]; rfl
      have h2 : E'.int (.len l) = ys.length := by simp only [Env.int, items_eq (E := E') hli hys]
      show E'.int .index < E'.int (.len l)
      rw [h1, h2]; omega) knx
    obtain ⟨_, hden0', hargsOk'⟩ := start_sound (E := E') hA hstart
    obtain ⟨_, _, _, hreturns⟩ := knownVC_sound (E := E') hi hE hargsOk' hden0' hA hpairs hin hrep' hw0 hbody
    replace hreturns : E'.prop returns := hreturns
    obtain ⟨h1, h2⟩ := answer_sound (E := E') hanswer hreturns
    have hyx : y = x.den E' := Option.some.inj (hy.symm.trans gx)
    have hn2 : w2.anywhere.news = w.news := hsame.news
    have htok' : OptOk E' w2.anywhere.news.length target := by
      intro u hu; rw [hn2]
      exact (sval_steady (by subst hu; simpa using htsteady) i _ _).2 (htok u hu)
    have hteq' : target.map (SVal.den E') = tr.map fun o => .ref (some o) := by
      rw [← hteq]; cases target with
      | none => rfl
      | some u => simp only [Option.map_some]; rw [(sval_steady (by simpa using htsteady) i _ 0).1]
    have value : ∀ yes, (askVC p md target x w2.anywhere each yes).holds E' → ∃ g n W', enter p md (bound tr ++ [y]) = some g ∧
        run p n g W1 = .returned (some (.num (Cil.flag yes))) W' ∧ Rep E w2 W' := by
      intro yes h
      obtain ⟨g, n, W', h3, h4, h5⟩ := askVC_sound (E := E') (heach i _) hrep' htok' hteq' (okx _) h
      have back := rep_at (E := E') (w := w2.anywhere) hst2 h5 E.index E.junk
      exact ⟨g, n, W', by rw [hyx]; exact h3, h4, back.again rfl rfl rfl hr2.path hr2.rule⟩
    have hk : E'.prop known' := Classical.byContradiction fun hk => by
      obtain ⟨g1, n1, W1', e1, h3, _⟩ := value true (h2 hk).1
      obtain ⟨g2, n2, W2', e2, h4, _⟩ := value false (h2 hk).2
      cases e1.symm.trans e2
      have h3 := run_more h3 n2
      have h4 := run_more h4 n1
      rw [Nat.add_comm, h3] at h4
      simp [Cil.flag] at h4
    obtain ⟨h1, h2⟩ := h1 hk
    by_cases ht : E'.prop holds
    · have : E.meets ⟨l, holds⟩ i = true := by simp only [Env.meets]; exact @decide_eq_true _ (Classical.propDecidable _) ht
      rw [this]; exact value true (h1 ht)
    · have : E.meets ⟨l, holds⟩ i = false := by simp only [Env.meets]; exact @decide_eq_false _ (Classical.propDecidable _) ht
      rw [this]; exact value false (h2 ht)
  have hdelegate : ∀ W1, Rep E w2 W1 → W1.heap[d]? = some (.delegate tr md) := by
    intro W1 hrep
    obtain ⟨tr', h1, _, h2⟩ := delegate_sound hE hi (hrep.again (w' := w) hsame.news.symm hsame.writes.symm hsame.statics.symm hr.path hr.rule) hd hdel
    rw [hteq] at h2
    have : tr' = tr := by
      cases tr <;> cases tr' <;> simp only [Option.map_some, Option.map_none, Option.some.injEq, Value.ref.injEq, reduceCtorEq] at h2
      · rfl
      · rw [h2]
    rw [h1, this]
  have run (hfound : kind = .first → ∃ i < ys.length, E.meets ⟨l, holds⟩ i = true) := scan_sound (I := Rep E w2) (a := a) (d := d) hscan (fun W hW => hW.arrays a _ _ _ hys)
    (target := tr) (k := md) hdelegate harr.1 (fun y hy => accepts_item hitem (harr.2 y hy)) hbool hask hfound hr2
  have hle : E.hits n ≤ ys.length := by
    rw [hhits]; exact Nat.le_trans List.countP_le_length (Nat.le_of_eq List.length_range)
  have hzero : E.int (.lit 0) = 0 := by simp only [Env.int]
  have hnum : E.int (.number n) = E.hits n := by simp only [Env.int]
  have hlen : E.int (.len l) = ys.length := by simp only [Env.int, hitems]
  replace h := h (lengthTerm_holds hE) (by simp only [numberTerm, Env.prop, hzero, hnum, hlen]; omega)
  have hfoundTerm : E.prop (foundTerm n) ↔ 0 < E.hits n := by simp only [foundTerm, Env.prop, hzero, hnum]; omega
  have hsome : 0 < E.hits n → ∃ i < ys.length, E.meets ⟨l, holds⟩ i = true := fun h0 => ⟨_, (hplace h0).1, (hplace h0).2.1⟩
  have hn2 := hsame.news
  have hmp : m.params = [.ref none, .ref none] := by
    obtain ⟨m', _, _, _, _, _, hsc⟩ := scanOf_sound hscan
    have := hm.symm.trans hsc.method; cases this; exact hsc.params
  have hpop : popArgs m.params.length ((c :: .loc l :: s).map (SVal.den E)) = some ([.ref (some a), .ref (some d)], s.map (SVal.den E)) := by
    simp only [List.map_cons, hd, ha, hmp]; simp [popArgs]
  -- Where a scan returns an entry, it is the first one that meets the condition.
  have entry {w3 : SWorld} (hs3 : w2.Same w3) (hr3 : Rep E w3 W) (h0 : 0 < E.hits n) (hkind : kind ≠ .count)
      (h : (match itemValue l elem' (some n) with
        | some (v, known) => .assume known (knownVC E.params p args r l (some n) w3 fun w =>
            .assume (holds.placed (some n)) (goOn (v :: s) { w with path := learn w.path (holds.placed (some n)) true }))
        | none => .fail : VC).holds E) :
      ∃ args rest v callee w' W', popArgs m.params.length ((c :: .loc l :: s).map (SVal.den E)) = some (args, rest.map (SVal.den E)) ∧
        enter p t args = some callee ∧ (∃ n, Program.run p n callee W = .returned (some (v.den E)) W') ∧ w.Same w' ∧ Rep E w' W' ∧
        AllOk E w.news.length (v :: rest) ∧ (goOn (v :: rest) w').holds E := by
    obtain ⟨hpl, hmeets, hfirst⟩ := hplace h0
    obtain ⟨g, nr, v, W', henter, hrun, hrep, hv⟩ := run (fun _ => hsome h0)
    have hv : ys[E.place n]? = some v := by
      cases kind with
      | count => exact (hkind rfl).elim
      | _ =>
        rcases hv with ⟨j, hj, hf, hb⟩ | ⟨_, _, hnone⟩
        · have : j = E.place n := by
            rcases Nat.lt_trichotomy j (E.place n) with h | h | h
            · rw [hfirst j h] at hf; cases hf
            · exact h
            · rw [hb _ h] at hmeets; cases hmeets
          rw [← this]; exact hj
        · rw [hnone _ hpl] at hmeets; cases hmeets
    split at h
    case h_2 => exact h.elim
    rename_i u known3 hu
    obtain ⟨gu, oku, knu⟩ := itemValue_sound (q := some n) hE hla hlk hys hpl hu
    have huv : v = u.den E := Option.some.inj (hv.symm.trans gu)
    have hsame3 := hsame.trans hs3
    obtain ⟨w4, hs4, hr4, h⟩ := knownVC_sound (at_ := some n) hi hE hargsOk hden0 hA hpairs (by rw [hitems]; exact hpl) hr3 (hs3.writes.trans hw0) (h knu)
    have hholds : E.prop (holds.placed (some n)) :=
      (term_placed (E := E) (E' := E.at (E.place n) fun _ => .code 0) (q := some n) rfl rfl rfl rfl (by simp only [Scan.simple, Bool.and_eq_true] at hsimple; exact hsimple.2)).2.mpr
        (by simpa only [Env.meets, decide_eq_true_eq] using hmeets)
    have hsame4 := hsame3.trans hs4
    refine ⟨_, s, u, g, { w4 with path := learn w4.path (holds.placed (some n)) true }, W', hpop, henter, ⟨nr, by rw [hrun, huv]⟩, hsame4.trans ⟨rfl, rfl, rfl, rfl⟩, ?_, AllOk.cons (oku _) hs.tail.tail, h hholds⟩
    exact hrep.again (by exact (hs3.trans hs4).news) (by exact (hs3.trans hs4).writes) (by exact (hs3.trans hs4).statics) (learn_sound hr4.path (by simpa using hholds)) hr4.rule
  cases kind with
  | count =>
    obtain ⟨g, nr, v, W', henter, hrun, hrep, hv⟩ := run (fun h => by cases h)
    refine ⟨_, s, .i32 (.number n), g, w2, W', hpop, henter, ⟨nr, ?_⟩, hsame, hrep, AllOk.cons ?_ hs.tail.tail, h⟩
    · rw [hrun]; simp only [Scanned] at hv
      rw [hv, ← hhits]; simp only [SVal.den, hnum, BitVec.ofInt_natCast]
    · have := harr.1
      simp only [SVal.Ok, hnum, In32]; omega
  | first =>
    obtain ⟨h0, h⟩ := h
    have hs3 : w2.Same { w2 with path := learn w2.path (foundTerm n) true } := ⟨rfl, rfl, rfl, rfl⟩
    exact entry hs3 (hr2.same hs3 (learn_sound hr2.path (by simpa using h0))) (hfoundTerm.mp h0) (by simp) (h h0)
  | orDefault =>
    obtain ⟨b, w3, hs3, hp3, hb, h⟩ := branch_sound hr2.path h
    split at h
    · rename_i hb'
      exact entry hs3 (hr2.same hs3 hp3) (hfoundTerm.mp (hb.mp hb')) (by simp) h
    · rename_i hb'
      have h0 : ¬ 0 < E.hits n := fun h => hb' (hb.mpr (hfoundTerm.mpr h))
      obtain ⟨g, nr, v, W', henter, hrun, hrep, hv⟩ := run (fun h => by cases h)
      have hv : v = elem'.zero := by
        rcases hv with ⟨j, hj, hf, _⟩ | ⟨_, hv, _⟩
        · have hjl : j < ys.length := (List.getElem?_eq_some_iff.mp hj).1
          have : 0 < (List.range ys.length).countP (E.meets ⟨l, holds⟩) := List.countP_pos_iff.mpr ⟨j, List.mem_range.mpr hjl, hf⟩
          exact absurd (by rw [hhits]; exact this) h0
        · exact hv
      refine ⟨_, s, szero elem', g, w3, W', hpop, henter, ⟨nr, by rw [hrun, den_szero, hv]⟩, hsame.trans hs3, ?_, AllOk.cons (ok_szero _ _) hs.tail.tail, h⟩
      exact (hrep.same hs3 hp3)

/-! ## Queries (ADR-75) -/

theorem assoc_forget (cells : List Nat) (fields : List (Nat × SVal)) (f : Nat) :
    assoc (cells.map (·, .junk 0) ++ fields.filter fun e => !cells.contains e.1) f = if cells.contains f then some (.junk 0) else assoc fields f := by
  have rest : ∀ fields : List (Nat × SVal), cells.contains f = false → assoc (fields.filter fun e => !cells.contains e.1) f = assoc fields f := by
    intro fields hf
    induction fields with
    | nil => rfl
    | cons e fields ih =>
      obtain ⟨g, v⟩ := e
      rw [List.filter_cons]
      by_cases hg : cells.contains g = true
      · have : ¬ g = f := fun h => by rw [h, hf] at hg; cases hg
        simp only [hg, Bool.not_true, Bool.false_eq_true, ite_false, ih, assoc, this]
      · simp only [Bool.not_eq_true] at hg
        simp only [hg, Bool.not_false, ite_true, assoc, ih]
  generalize hr : fields.filter (fun e => !cells.contains e.1) = after
  have hall : ∀ cs : List Nat, assoc (cs.map (·, SVal.junk 0) ++ after) f = if cs.contains f then some (.junk 0) else assoc after f := by
    intro cs
    induction cs with
    | nil => rfl
    | cons c cs ih =>
      simp only [List.map_cons, List.cons_append, assoc, ih, List.contains_cons]
      by_cases h : c = f
      · subst h; simp
      · have h' : ¬ f = c := fun e => h e.symm
        simp [h, h']
  rw [hall]
  split
  · rfl
  · rename_i hf; rw [← hr]; exact rest fields (by simpa using hf)

/-- To forget what the cells hold says less about the same heap. -/
theorem Rep.forget {w : SWorld} {W : World} (hr : Rep E w W) (cells : List Nat) : Rep E { w with news := w.news.map (·.forget cells) } W where
  size := by simp only [List.length_map]; exact hr.size
  old := hr.old
  delegates := hr.delegates
  arrays := hr.arrays
  iterators := hr.iterators
  comparers := hr.comparers
  news := fun n o hn => by
    simp only [List.getElem?_map, Option.map_eq_some_iff] at hn
    obtain ⟨o, hn, rfl⟩ := hn
    obtain ⟨O, hO, ho⟩ := hr.news n o hn
    refine ⟨O, hO, ?_⟩
    cases o with
    | inst c fields =>
      obtain ⟨values, rfl, hv⟩ := ho
      refine ⟨values, rfl, fun f fd hf hj => ?_⟩
      rw [assoc_forget] at hj ⊢
      split at hj
      · cases hj
      · rename_i hc; rw [ite_eq_right hc]; exact hv f fd hf hj
    | _ => exact ho
  statics := hr.statics
  newsOk := fun o ho => by
    simp only [List.length_map]
    obtain ⟨o, ho', rfl⟩ := List.mem_map.mp ho
    have hok := hr.newsOk o ho'
    cases o with
    | inst c fields =>
      intro e he
      rcases List.mem_append.mp he with he | he
      · obtain ⟨_, _, rfl⟩ := List.mem_map.mp he; trivial
      · exact hok e (List.mem_filter.mp he).1
    | _ => exact hok
  writesOk := by simp only [List.length_map]; exact hr.writesOk
  staticsOk := by simp only [List.length_map]; exact hr.staticsOk
  path := hr.path
  rule := hr.rule
  texts := hr.texts

/-- A heap with one more object is one without it, and that object behind it. -/
theorem Rep.parts {w : SWorld} {W0 W : World} {o : SObj} (h0 : Rep E w W0) (h : Rep E { w with news := w.news ++ [o] } W) :
    ∃ W' O, Rep E w W' ∧ o.Rep E E.image O ∧ W = { W' with heap := W'.heap ++ [O] } := by
  obtain ⟨O, hO, ho⟩ := h.news w.news.length o (by simp)
  have hsize : W.heap.length = E.world.heap.length + w.news.length + 1 := by have := h.size; simp only [List.length_append, List.length_singleton] at this; omega
  have hne : W.heap ≠ [] := fun e => by rw [e] at hsize; simp at hsize
  have hlast : W.heap = W.heap.dropLast ++ [O] := by
    have : W.heap.getLast hne = O := by
      rw [List.getLast_eq_getElem]
      have := List.getElem?_eq_some_iff.mp hO
      obtain ⟨_, h⟩ := this
      rw [← h]; congr 1; omega
    rw [← this]; exact (List.dropLast_concat_getLast hne).symm
  have before {a : Nat} (ha : a < E.world.heap.length + w.news.length) : W.heap.dropLast[a]? = W.heap[a]? := by
    rw [List.getElem?_dropLast, ite_eq_left (by omega)]
  have old {a : Nat} {o : Obj} (ha : E.world.heap[a]? = some o) : a < E.world.heap.length + w.news.length := by
    have := (List.getElem?_eq_some_iff.mp ha).1; omega
  refine ⟨{ W with heap := W.heap.dropLast }, O, ?_, ho, by simp only [← hlast]⟩
  exact {
    size := by simp only [List.length_dropLast]; omega
    old := fun a exact types vs ha => by simp only [before (old ha)]; exact h.old a exact types vs ha
    delegates := fun a t m ha => by simp only [before (old ha)]; exact h.delegates a t m ha
    arrays := fun a b t m ha => by simp only [before (old ha)]; exact h.arrays a b t m ha
    iterators := fun a xs ha => by simp only [before (old ha)]; exact h.iterators a xs ha
    comparers := fun a t m ha => by simp only [before (old ha)]; exact h.comparers a t m ha
    news := fun n o' hn => by
      have hlt : n < w.news.length := (List.getElem?_eq_some_iff.mp hn).1
      simp only [before (show E.world.heap.length + n < _ by omega)]
      exact h.news n o' (by simp only [List.getElem?_append_left hlt]; exact hn)
    statics := h.statics
    newsOk := h0.newsOk
    writesOk := h0.writesOk
    staticsOk := h0.staticsOk
    path := h0.path
    rule := h0.rule
    texts := h.texts }

theorem simple_junk {t : Term} (h : t.simple = true) (i : Nat) (j j' : Nat → Value) : (E.at i j).int t = (E.at i j').int t ∧ ((E.at i j).prop t ↔ (E.at i j').prop t) := by
  have := term_placed (E := E.at i j) (E' := E.at i j') (q := none) rfl rfl rfl rfl h
  rwa [term_placed_none h] at this

theorem sval_simple_junk {v : SVal} (h : v.simple = true) (i : Nat) (j j' : Nat → Value) (n m : Nat) : v.den (E.at i j) = v.den (E.at i j') ∧ (v.Ok (E.at i j) n → v.Ok (E.at i j') m) := by
  cases v <;> simp only [SVal.simple, reduceCtorEq] at h
  · have := (simple_junk (E := E) h i j j').1; exact ⟨by simp only [SVal.den, this], by simp only [SVal.Ok, this]; exact id⟩
  · have := (simple_junk (E := E) h i j j').1; exact ⟨by simp only [SVal.den, this], by simp only [SVal.Ok, this]; exact id⟩
  · exact ⟨rfl, fun _ => trivial⟩
  · rename_i l
    have := loc_placed (E := E.at i j) (E' := E.at i j') (q := none) rfl rfl rfl rfl h
    rw [loc_placed_none h] at this
    exact ⟨by simp only [SVal.den, this], by simp only [SVal.Ok, Env.Knows, this]; exact id⟩

theorem sameValue_sound {u v : SVal} {t : Term} (h : sameValue u v = some t) (ht : E.prop t) : u.den E = v.den E ∧ ∀ n, u.Ok E n → v.Ok E n := by
  unfold sameValue at h
  split at h <;> try (cases h)
  · split at ht
    · subst_vars; exact ⟨rfl, fun _ => id⟩
    · simp only [Env.prop] at ht; exact ⟨by simp only [SVal.den, ht], fun _ => by simp only [SVal.Ok, ht]; exact id⟩
  · split at ht
    · subst_vars; exact ⟨rfl, fun _ => id⟩
    · simp only [Env.prop] at ht; exact ⟨by simp only [SVal.den, ht], fun _ => by simp only [SVal.Ok, ht]; exact id⟩
  · split at h
    · subst_vars; exact ⟨rfl, fun _ => id⟩
    · cases h
  · exact ⟨rfl, fun _ => id⟩

/-- A way out of the query leaves the objects as they were but for the cells, says whether the position has an entry, and has left that entry in its cell. -/
theorem takenVC_sound {p : Program} (hi : p.image = E.image) (hE : E.world.Ok E.image) {cs : List Nat} {m current : Nat} {elem : Kind} {w w' : SWorld} {W W' : World} {holds : Term} {gives : SVal}
    {v : Option SVal} (hr : Rep E w W) (hr' : Rep E w' W') (hm : m < w.news.length) (h : (takenVC E.params p cs m current elem w holds gives v w').holds E) :
    Rep E w W' ∧ ∃ b : Bool, v.map (SVal.den E) = some (.num (Cil.flag b)) ∧ (b = true ↔ E.prop holds) ∧
      (b = true → E.image.load W'.heap (E.world.heap.length + m) current = some (gives.den E) ∧ elem.accepts (gives.den E) = true ∧ ∃ n, gives.Ok E n) := by
  unfold takenVC at h
  split at h
  case isFalse => exact h.elim
  rename_i hs
  refine ⟨(hr'.forget cs).again hs.1.symm hs.2.1.symm hs.2.2.symm hr.path hr.rule, ?_⟩
  have hlen : w'.news.length = w.news.length := by rw [← hs.1, List.length_map]
  split at h
  · replace h := (under_sound hr'.path _).mp h
    rw [prop_mkNot] at h
    exact ⟨false, by simp [SVal.den, Env.int, Cil.flag], by simpa using h, by simp⟩
  · obtain ⟨hp, h⟩ := h
    have hp := (under_sound hr'.path _).mp hp
    refine ⟨true, by simp [SVal.den, Env.int, Cil.flag], by simpa using hp, fun _ => ?_⟩
    rw [hi] at h
    obtain ⟨u, w2, h1, h2, h, h3⟩ := loadVC_sound hE hr' (v := .new m) (by simp only [SVal.Ok]; omega) (h ‹_›)
    split at h
    case h_2 => exact h.elim
    split at h
    case h_2 => exact h.elim
    rename_i ok same hok hsame
    obtain ⟨hok', h⟩ := need_sound h
    replace h := (under_sound h2.path _).mp h
    obtain ⟨hu, a, ha, hload⟩ := h3
    simp only [SVal.den, Value.ref.injEq, Option.some.injEq] at ha; subst ha
    obtain ⟨e, hg⟩ := sameValue_sound hsame h
    have hacc := accept_sound hok hok'
    rw [e] at hacc hload
    exact ⟨by simpa using hload, hacc, _, hg _ hu⟩
  · exact h.elim

/-- Slots whose values are these entries. -/
def junkOf (vs : List Value) : Nat → Value
  | 0 => .code vs.length
  | i + 1 => vs.getD i (.code 0)

theorem grown_junkOf (i : Nat) (vs : List Value) : (E.at i (junkOf vs)).grown = vs := by
  show (List.range vs.length).map (fun i => vs.getD i (.code 0)) = vs
  apply List.ext_getElem?
  intro n
  by_cases h : n < vs.length
  · simp [h]
  · simp [Nat.le_of_not_lt h]

include hi hE hR in
theorem gatherVC_sound {t : Nat} {m : Method} {stack : List SVal} {each : SFrame → SWorld → (Option SVal → SWorld → VC) → VC} {goOn : List SVal → SWorld → VC} {split : Unit → VC}
    (heach : ∀ i junk {f : SFrame} {w : SWorld} {W : World} {k : Option SVal → SWorld → VC}, Rep (E.at i junk) w W →
      f.Ok (E.at i junk) w.news.length → (each f w k).holds (E.at i junk) → ∃ n v w' W', run p n (f.den (E.at i junk)) W =
        .returned (v.map (SVal.den (E.at i junk))) W' ∧ Rep (E.at i junk) w' W' ∧ OptOk (E.at i junk) w'.news.length v ∧
        (k v w').holds (E.at i junk))
    (hr : Rep E w W) (hs : AllOk E w.news.length stack) (hm : p.image.method t = some m) (h : (gatherVC E.params p t stack w each goOn split).holds E) :
    (split ()).holds E ∨ ∃ args rest v callee w' W', popArgs m.params.length (stack.map (SVal.den E)) = some (args, rest.map (SVal.den E)) ∧
      enter p t args = some callee ∧ (∃ n, run p n callee W = .returned (some (v.den E)) W') ∧ w.news.length ≤ w'.news.length ∧ Rep E w' W' ∧
      AllOk E w'.news.length (v :: rest) ∧ (goOn (v :: rest) w').holds E := by
  unfold gatherVC at h
  split at h
  case h_2 => exact .inl h
  rename_i g ml mt q s hgather
  refine .inr ?_
  obtain ⟨m', c, hg⟩ := gatherOf_sound hgather
  obtain rfl : m = m' := Option.some.inj (hm.symm.trans hg.method)
  split at h
  case h_2 => exact h.elim
  rename_i tl hdl
  have hq : q < w.news.length := hs.head
  obtain ⟨f, hf, hfok, h⟩ := enterVC_sound (AllOk.cons hs.head (by intro v hv; cases hv)) h
  obtain ⟨nl, v, w1, W1, hrunl, hr1, _, h⟩ := heach E.index E.junk (f := f) hr hfok h
  replace hr1 : Rep E w1 W1 := hr1
  split at h
  case isFalse => exact h.elim
  rename_i hsame
  split at h
  case h_2 => exact h.elim
  rename_i l _
  replace h : (fillVC E.params p g mt q l s w1 each goOn).holds E := h
  unfold fillVC at h
  simp only at h
  split at h
  case h_1 => exact h.elim
  rename_i take htake
  split at h
  case h_2 => exact h.elim
  rename_i r args known0 holds gives hrule hstart hleft
  clear hleft
  split at h
  case isFalse => exact h.elim
  rename_i hcond
  obtain ⟨hitems, hsteady, hsimple, hfixed, hgives⟩ := hcond
  let cs := cells p
  let w0 : SWorld := { w1 with news := w1.news.map (·.forget cs) }
  have hr0 : Rep E w0 W1 := hr1.forget cs
  have hn0 : w0.news.length = w.news.length := by show (w1.news.map _).length = _; rw [List.length_map, hsame.1]
  let N := (E.items (E.loc l)).length
  let A := E.world.heap.length + w0.news.length
  let I : World → List Value → Prop := fun W vs => ∃ W0, Rep E w0 W0 ∧ W = { W0 with heap := W0.heap ++ [.items g.list g.elem vs] }
  let P : Nat → Prop := fun i => ∀ junk, gives.Ok (E.at i junk) 0
  obtain ⟨hA, hpairs, _, hscans⟩ := hR r (hr1.rule r hrule)
  have hlenTerm := lengthTerm_holds hE (l := l)
  have hint : E.int (.len l) = N := by simp only [Env.int]; rfl
  have hN : N ≤ 0x7FFFFFC7 := by
    have := hlenTerm
    simp only [lengthTerm, Env.prop, hint] at this; simp only [Env.int] at this; omega
  have hw0 : w0.writes = [] := by simp only [SWorld.steady, Bool.and_eq_true, List.isEmpty_iff] at hsteady; exact hsteady.1.1
  have hsimple' : holds.simple = true := by simp only [Scan.simple, Bool.and_eq_true] at hsimple; exact hsimple.2
  -- At every position the query answers, and leaves the objects as they were but for the cells.
  let Answers : Prop := ∀ i junk, (VC.assume (insideTerm l) (pathVC (SWorld.anywhere { w0 with news := w0.news ++ [.growing g.list g.elem] }).path (knownVC E.params p args r l none
        (SWorld.anywhere { w0 with news := w0.news ++ [.growing g.list g.elem] }) fun w' => enterVC p take [.new q, .i32 .index] fun f => each f w'
          (takenVC E.params p cs q g.current g.elem (SWorld.anywhere { w0 with news := w0.news ++ [.growing g.list g.elem] }) holds gives)))).holds (E.at i junk)
  have hbody (hall : Answers) :
      ∀ i < N, ∀ W vs, I W vs → ∃ tk d n W', p.image.dispatch W.heap mt (E.world.heap.length + q) = some tk ∧ enter p tk [.ref (some (E.world.heap.length + q)), int i] = some d ∧
        run p n d W = .returned (some (.num (Cil.flag (E.meets ⟨l, holds⟩ i)))) W' ∧ I W' vs ∧ (E.meets ⟨l, holds⟩ i = true →
          p.image.load W'.heap (E.world.heap.length + q) g.current = some (gives.den (E.at i fun _ => .code 0)) ∧ g.elem.accepts (gives.den (E.at i fun _ => .code 0)) = true ∧ P i) := by
    rintro i hib _ vs ⟨W0, hrep, rfl⟩
    let E' := E.at i (junkOf vs)
    have hrep0 : Rep E' w0.anywhere W0 := rep_at hsteady hrep i _
    have hrep' : Rep E' (SWorld.anywhere { w0 with news := w0.news ++ [.growing g.list g.elem] }) { W0 with heap := W0.heap ++ [.items g.list g.elem vs] } :=
      (hrep0.new (o := .growing g.list g.elem) (O := .items g.list g.elem vs) (by simp only [SObj.Rep]; rw [show E'.grown = vs from grown_junkOf i vs]) trivial).again rfl rfl rfl hrep0.path hrep0.rule
    have hl' : E'.loc l = E.loc l := loc_fixed E i _ hfixed
    have hin : E'.position none < (E'.items (E'.loc l)).length := by rw [hl']; exact hib
    have hbody := hall i (junkOf vs) (by
      show E'.int .index < E'.int (.len l)
      have h1 : E'.int .index = i := by simp only [Env.int]; rfl
      have h2 : E'.int (.len l) = N := by simp only [Env.int, hl']; rfl
      rw [h1, h2]; omega)
    replace hbody := pathVC_sound hrep'.path hbody
    obtain ⟨_, hden0', hargsOk'⟩ := start_sound (E := E') hA hstart
    obtain ⟨w2, hs2, hr2, hbody⟩ := knownVC_sound (E := E') hi hE hargsOk' hden0' hA hpairs hin hrep' hw0 hbody
    have hq2 : q < w2.news.length := by rw [hs2.news]; show q < (w0.news ++ _).length; rw [List.length_append]; omega
    obtain ⟨f2, hf2, hfok2, hbody⟩ := enterVC_sound (E := E') (n := w2.news.length)
      (AllOk.cons (v := .new q) hq2 (AllOk.cons (v := .i32 .index) (by simp only [SVal.Ok, Env.int, In32]; show _ ≤ (i : Int) ∧ (i : Int) < _; omega) (by intro v hv; cases hv))) hbody
    obtain ⟨n2, v2, w3, W3, hrun2, hr3, _, hbody⟩ := heach i (junkOf vs) hr2 hfok2 hbody
    obtain ⟨hback, b, hb1, hb2, hb3⟩ := takenVC_sound (E := E') hi hE hrep' hr3 (by show q < (w0.news ++ _).length; rw [List.length_append]; omega) hbody
    have hmeets : E.meets ⟨l, holds⟩ i = b := by
      have := (simple_junk (E := E) hsimple' i (junkOf vs) fun _ => .code 0).2
      cases hb : b with
      | true => simp only [Env.meets]; exact @decide_eq_true _ (Classical.propDecidable _) (this.mp (hb2.mp hb))
      | false => simp only [Env.meets]; exact @decide_eq_false _ (Classical.propDecidable _) fun h => by rw [hb2.mpr (this.mpr h)] at hb; cases hb
    have hback : Rep E' { w0.anywhere with news := w0.anywhere.news ++ [.growing g.list g.elem] } W3 := hback.again rfl rfl rfl hrep0.path hrep0.rule
    obtain ⟨W4, O, hr4, hO, rfl⟩ := Rep.parts (E := E') hrep0 hback
    simp only [SObj.Rep] at hO
    rw [show E'.grown = vs from grown_junkOf i vs] at hO; subst hO
    have hr4 : Rep E w0 W4 := (rep_at (E := E') (w := w0.anywhere) (by simp only [SWorld.steady, SWorld.anywhere] at hsteady ⊢; exact hsteady) hr4 E.index E.junk).again rfl rfl rfl hr0.path hr0.rule
    refine ⟨take, f2.den E', n2, _, ?_, ?_, by rw [hrun2, hb1, hmeets], ⟨W4, hr4, rfl⟩, fun hb => ?_⟩
    · exact dispatch_sound (E := E') hi (v := .new q) hrep' (by show q < (w0.news ++ _).length; rw [List.length_append]; omega) rfl htake
    · rw [← hf2]; simp only [List.map_cons, List.map_nil, SVal.den, Env.int]
      have : BitVec.ofInt 32 (E'.index : Int) = BitVec.ofNat 32 i := BitVec.ofInt_natCast ..
      rw [this]; rfl
    · obtain ⟨h1, h2, n, h3⟩ := hb3 (hmeets ▸ hb)
      have e := fun j => sval_simple_junk (E := E) hgives i (junkOf vs) j n 0
      rw [(e _).1] at h1 h2
      exact ⟨by rw [hi]; exact h1, h2, fun j => (e j).2 h3⟩
  have hrest : AllOk E w.news.length s := hs.tail
  -- The loop, and what it leaves.
  have result (size : Term) (hall : Answers) (hsize : E.int size = (List.range N).countP (E.meets ⟨l, holds⟩))
      (h : (goOn (.new w0.news.length :: s) { w0 with news := w0.news ++ [.gathered g.list g.elem ⟨l, holds⟩ gives size] }).holds E) :
      ∃ args rest v callee w' W', popArgs m.params.length ((.new q :: s).map (SVal.den E)) = some (args, rest.map (SVal.den E)) ∧
        enter p t args = some callee ∧ (∃ n, run p n callee W = .returned (some (v.den E)) W') ∧ w.news.length ≤ w'.news.length ∧ Rep E w' W' ∧
        AllOk E w'.news.length (v :: rest) ∧ (goOn (v :: rest) w').holds E := by
    obtain ⟨d, n, W', henter, hrun, ⟨W0, hrep, rfl⟩, hP⟩ := gather_sound (I := I) (A := A) (q := E.world.heap.length + q) (P := P) (W := W) hg hN
      ⟨tl, f.den E, nl, W1, dispatch_sound hi hr hs.head rfl hdl, hf, by rw [show run p nl (f.den E) W = _ from hrunl]; simp only [Option.map_some, SVal.den]; rw [show (E.at E.index E.junk).int (.len l) = N from hint, BitVec.ofInt_natCast],
        hr0.size, W1, hr0, rfl⟩ (hbody hall)
      (fun W vs u ⟨W0, hrep, e⟩ => by
        subst e
        have hA : W0.heap.length = A := hrep.size
        refine ⟨by rw [← hA]; simp, W0, hrep, ?_⟩
        rw [← hA]; simp)
    have hlen := gathered_length (E.meets ⟨l, holds⟩) (fun i => gives.den (E.at i fun _ => .code 0)) N
    have hle : (List.range N).countP (E.meets ⟨l, holds⟩) ≤ N := Nat.le_trans List.countP_le_length (Nat.le_of_eq List.length_range)
    refine ⟨_, s, .new w0.news.length, d, _, _, by simp only [hg.params, List.map_cons]; simp [popArgs]; rfl, henter, ⟨n, hrun⟩, by simp only [List.length_append]; omega,
      hrep.new (o := .gathered g.list g.elem ⟨l, holds⟩ gives size) (O := .items g.list g.elem (gathered (E.meets ⟨l, holds⟩) (fun i => gives.den (E.at i fun _ => .code 0)) N)) rfl
        ⟨by rw [hsize, ← hlen]; rfl, by rw [hsize]; omega, hsimple, hfixed, hgives, hi ▸ hitems, hP⟩,
      AllOk.cons (by simp only [SVal.Ok, List.length_append, List.length_singleton]; omega) (hrest.mono (by simp only [List.length_append]; omega)), h⟩
  split at h
  · rename_i htt
    obtain ⟨hall, h⟩ := h
    refine result (.len l) hall ?_ (h hlenTerm)
    rw [hint]
    have : ∀ i ∈ List.range N, E.meets ⟨l, holds⟩ i = true := fun i _ => by
      subst htt; simp only [Env.meets]; exact @decide_eq_true _ (Classical.propDecidable _) (by simp only [Env.prop])
    rw [List.countP_eq_length.mpr this, List.length_range]
  · split at h
    case h_1 => simp only [unlisted, VC.holds, Env.prop, false_and] at h
    rename_i n hnumber
    obtain ⟨hall, h⟩ := h
    obtain ⟨i, hni, hget⟩ := scan_number _ _ _ hnumber
    obtain rfl : n = i := by omega
    obtain ⟨hhits, _⟩ := hscans n _ hget hsimple hfixed
    have hle : E.hits n ≤ N := by rw [hhits]; exact Nat.le_trans List.countP_le_length (Nat.le_of_eq List.length_range)
    have hnum : E.int (.number n) = E.hits n := by simp only [Env.int]
    refine result (.number n) hall (by rw [hnum, hhits]) (h hlenTerm (by simp only [numberTerm, Env.prop, hnum, hint]; simp only [Env.int]; omega))

end

/-! ## Instructions -/

/-- Whether a call of this token can be answered without following what it enters: by counting, or entry by entry of two arrays. Then its paths say nothing about
    a precondition there (ADR-46). -/
def Program.shortcut (p : Program) (t : Nat) : Bool := (p.image.method t).isSome || match assoc p.image.externals t with
  | some .sequenceEqual => true
  | _ => false

/-- What one instruction does, and what is then left to show. -/
inductive Outcome (p : Program) (E : Env) (n : Nat) (goOn : SFrame → SWorld → VC) (call : SFrame → SWorld → SFrame → Option SVal → VC)
    (ret : Option SVal → SWorld → VC) (instr : Instr) : Step → Prop where
  | next (f : SFrame) (w : SWorld) (W : World) : Rep E w W → f.Ok E w.news.length → n ≤ w.news.length → (goOn f w).holds E →
      Outcome p E n goOn call ret instr (.next (f.den E) W)
  | call (c : SFrame) (w : SWorld) (r : SFrame) (made : Option SVal) (W : World) : Rep E w W → c.Ok E w.news.length →
      r.Ok E w.news.length → OptOk E w.news.length made → n ≤ w.news.length → (call c w r made).holds E →
      Outcome p E n goOn call ret instr (.call (c.den E) W (r.den E) (made.map (SVal.den E)))
  | counted (c : Frame) (r : SFrame) (v : SVal) (w : SWorld) (W W' : World) : Rep E w W' → (r.push (some v)).Ok E w.news.length →
      n ≤ w.news.length → (∃ m, run p m c W = .returned (some (v.den E)) W') → (goOn (r.push (some v)) w).holds E →
      (∃ t, instr = .call t ∧ p.shortcut t = true) → Outcome p E n goOn call ret instr (.call c W (r.den E) none)
  | all (calls : List Frame) (r : SFrame) (v : SVal) (w : SWorld) (W W' : World) : Rep E w W' → (r.push (some v)).Ok E w.news.length →
      n ≤ w.news.length → (∃ m, runAll (run p m) calls W = .returned (some (v.den E)) W') → (goOn (r.push (some v)) w).holds E →
      (∃ t, instr = .call t ∧ p.shortcut t = true) → Outcome p E n goOn call ret instr (.all calls W (r.den E))
  | done (v : Option SVal) (w : SWorld) (W : World) : Rep E w W → OptOk E w.news.length v → n ≤ w.news.length →
      (ret v w).holds E → Outcome p E n goOn call ret instr (.done (.returned (v.map (SVal.den E)) W))

theorem truncate_ofInt (n : Int) : (BitVec.ofInt 64 n).truncate 32 = BitVec.ofInt 32 n := by
  apply BitVec.eq_of_toNat_eq
  have h1 := toNat_ofInt64 n
  have h2 := toNat_ofInt32 n
  rw [BitVec.toNat_setWidth]; omega

section
variable {p : Program} (hi : p.image = E.image) (hE : E.world.Ok E.image) (hR : E.RuleOk p) {w : SWorld} {W : World} {next : Nat}
  {goOn : SFrame → SWorld → VC} {call : SFrame → SWorld → SFrame → Option SVal → VC} {ret : Option SVal → SWorld → VC}
  {each : SFrame → SWorld → (Option SVal → SWorld → VC) → VC}
  {m : Method} {code : Code} {args locals stack : List SVal} {pc : Nat}

include hi hE in
theorem core_sound (i : Cil.Instr) (hr : Rep E w W) (ha : AllOk E w.news.length args) (hl : AllOk E w.news.length locals)
    (hs : AllOk E w.news.length stack)
    (h : (execVC E.params p ⟨m, code, args, locals, stack, pc⟩ w next (.core i) goOn call ret each).holds E) :
    Outcome p E w.news.length goOn call ret (.core i) (exec p (SFrame.den E ⟨m, code, args, locals, stack, pc⟩) W next (.core i)) := by
  have _ := hi; have _ := hE
  have same {w' : SWorld} {s : List SVal} {q : Nat} (hsame : w.Same w') (hr' : Rep E w' W) (hs' : AllOk E w.news.length s)
      (hk : (goOn ⟨m, code, args, locals, s, q⟩ w').holds E) :
      Outcome p E w.news.length goOn call ret (.core i) (.next (SFrame.den E ⟨m, code, args, locals, s, q⟩) W) :=
    .next _ w' W hr' (by rw [hsame.news]; exact ⟨ha, hl, hs'⟩) (by rw [hsame.news]; exact Nat.le_refl _) hk
  have go {s : List SVal} {q : Nat} (hs' : AllOk E w.news.length s) (hk : (goOn ⟨m, code, args, locals, s, q⟩ w).holds E) :=
    same (.refl w) hr hs' hk
  simp only [execVC] at h
  split at h
  · exact go hs h
  · split at h
    · rename_i v hv
      simp only [exec, SFrame.den, List.getElem?_map, hv, Option.map_some]
      exact go (AllOk.cons (ha.get hv) hs) h
    · exact h.elim
  · rename_i v
    have := go (AllOk.cons (v := .i32 (.lit v.toInt)) (by simp only [SVal.Ok, Env.int]; exact in32_toInt v) hs) h
    simpa [exec, SFrame.den, SVal.den, Env.int] using this
  · rename_i v
    have := go (AllOk.cons (v := .i64 (.lit v.toInt)) (by simp only [SVal.Ok, Env.int]; exact in64_toInt v) hs) h
    simpa [exec, SFrame.den, SVal.den, Env.int] using this
  · exact go (AllOk.cons hs.head hs) h
  · exact go hs.tail h
  · rename_i a s
    have := go (AllOk.cons (v := .i64 a) (In32.wide hs.head) hs.tail) h
    simpa [exec, SFrame.den, SVal.den, signExtend_ofInt hs.head] using this
  · exact go hs h
  · rename_i op b a s
    obtain ⟨v, hv, hok, h⟩ := binop_sound hs.tail.head hs.head h
    simp only [exec, SFrame.den, List.map_cons, hv]
    exact go (AllOk.cons hok hs.tail.tail) h
  · exact go hs h
  · rename_i t v s
    split at h
    · rename_i z hz
      obtain ⟨b, hb, hbz⟩ := zero_sound hs.head hz
      obtain ⟨b', w', h1, h2, h3, h⟩ := branch_sound hr.path h
      have : b' = b := by rw [Bool.eq_iff_iff, h3, hbz]
      subst this
      simp only [exec, SFrame.den, List.map_cons, hb]
      exact same h1 (hr.same h1 h2) hs.tail h
    · exact h.elim
  · rename_i t v s
    split at h
    · rename_i z hz
      obtain ⟨b, hb, hbz⟩ := zero_sound hs.head hz
      obtain ⟨b', w', h1, h2, h3, h⟩ := branch_sound hr.path h
      have : b' = b := by rw [Bool.eq_iff_iff, h3, hbz]
      subst this
      simp only [exec, SFrame.den, List.map_cons, hb]
      exact same h1 (hr.same h1 h2) hs.tail h
    · exact h.elim
  · rename_i c t b a s
    split at h
    · rename_i z hz
      obtain ⟨r, hb, hbz⟩ := compare_sound hs.tail.head hs.head hz
      obtain ⟨b', w', h1, h2, h3, h⟩ := branch_sound hr.path h
      have : b' = r := by rw [Bool.eq_iff_iff, h3, hbz]
      subst this
      simp only [exec, SFrame.den, List.map_cons, hb]
      exact same h1 (hr.same h1 h2) hs.tail.tail h
    · exact h.elim
  · split at h
    · rename_i hret
      simp only [exec, SFrame.den, hret, List.map_nil]
      exact .done none w W hr (by intro u hu; cases hu) (Nat.le_refl _) h
    · rename_i k v hret
      split at h
      · rename_i ok hok
        have h' := need_sound h
        simp only [exec, SFrame.den, hret, List.map_cons, List.map_nil, accept_sound hok h'.1, ite_true]
        exact .done (some v) w W hr (by intro u hu; cases hu; exact hs.head) (Nat.le_refl _) h'.2
      · exact h.elim
    · exact h.elim
  · exact h.elim

include hi hE hR in
theorem exec_sound (instr : Instr)
    (heach : ∀ i junk {f : SFrame} {w : SWorld} {W : World} {k : Option SVal → SWorld → VC}, Rep (E.at i junk) w W →
      f.Ok (E.at i junk) w.news.length → (each f w k).holds (E.at i junk) → ∃ n v w' W', run p n (f.den (E.at i junk)) W =
        .returned (v.map (SVal.den (E.at i junk))) W' ∧ Rep (E.at i junk) w' W' ∧ OptOk (E.at i junk) w'.news.length v ∧
        (k v w').holds (E.at i junk))
    (hr : Rep E w W) (ha : AllOk E w.news.length args) (hl : AllOk E w.news.length locals)
    (hs : AllOk E w.news.length stack)
    (h : (execVC E.params p ⟨m, code, args, locals, stack, pc⟩ w next instr goOn call ret each).holds E) :
    Outcome p E w.news.length goOn call ret instr (exec p (SFrame.den E ⟨m, code, args, locals, stack, pc⟩) W next instr) := by
  have same {w' : SWorld} {s : List SVal} {q : Nat} (hsame : w.Same w') (hr' : Rep E w' W) (hs' : AllOk E w.news.length s)
      (hk : (goOn ⟨m, code, args, locals, s, q⟩ w').holds E) :
      Outcome p E w.news.length goOn call ret instr (.next (SFrame.den E ⟨m, code, args, locals, s, q⟩) W) :=
    .next _ w' W hr' (by rw [hsame.news]; exact ⟨ha, hl, hs'⟩) (by rw [hsame.news]; exact Nat.le_refl _) hk
  have go {s : List SVal} {q : Nat} (hs' : AllOk E w.news.length s) (hk : (goOn ⟨m, code, args, locals, s, q⟩ w).holds E) :=
    same (.refl w) hr hs' hk
  have enters {w' : SWorld} {W' : World} {t : Nat} {as rest : List SVal} {made : Option SVal} (hr' : Rep E w' W')
      (hn : w.news.length ≤ w'.news.length) (has : AllOk E w'.news.length as) (hrest : AllOk E w.news.length rest)
      (hmade : OptOk E w'.news.length made)
      (hk : (enterVC p t as fun callee => call callee w' ⟨m, code, args, locals, rest, next⟩ made).holds E) :
      Outcome p E w.news.length goOn call ret instr (match enter p t (as.map (SVal.den E)) with
        | some callee => .call callee W' (SFrame.den E ⟨m, code, args, locals, rest, next⟩) (made.map (SVal.den E))
        | none => .done .stuck) := by
    obtain ⟨f, hf, hok, hk⟩ := enterVC_sound has hk
    rw [hf]
    exact .call f w' _ made W' hr' hok ⟨ha.mono hn, hl.mono hn, hrest.mono hn⟩ hmade hn hk
  cases instr with
  | core i => exact core_sound hi hE i hr ha hl hs h
  | starg n =>
    simp only [execVC] at h
    split at h
    · rename_i k v s hk
      split at h
      · rename_i ok hok
        have h' := need_sound h
        simp only [exec, SFrame.den, hk, List.map_cons, accept_sound hok h'.1, ite_true, ← List.map_set]
        exact .next ⟨m, code, args.set n v, locals, s, next⟩ w W hr ⟨ha.set hs.head, hl, hs.tail⟩ (Nat.le_refl _) h'.2
      · exact h.elim
    · exact h.elim
  | ldloc n =>
    simp only [execVC] at h
    split at h
    · rename_i v hv
      simp only [exec, SFrame.den, List.getElem?_map, hv, Option.map_some]
      exact go (AllOk.cons (hl.get hv) hs) h
    · exact h.elim
  | stloc n =>
    simp only [execVC] at h
    split at h
    · rename_i k v s hk
      split at h
      · rename_i ok hok
        have h' := need_sound h
        simp only [exec, SFrame.den, hk, List.map_cons, accept_sound hok h'.1, ite_true, ← List.map_set]
        exact .next ⟨m, code, args, locals.set n v, s, next⟩ w W hr ⟨ha, hl.set hs.head, hs.tail⟩ (Nat.le_refl _) h'.2
      · exact h.elim
    · exact h.elim
  | ldnull => exact go (AllOk.cons (v := .null) trivial hs) h
  | ldcR4 _ | ldcR8 _ | ldstr _ => exact h.elim
  | throw => exact h.elim
  | throwNew e => exact h.elim
  | ldlen =>
    simp only [execVC] at h
    split at h
    · rename_i l s
      split at h
      · rename_i k hk
        obtain ⟨a, w', ha, hsame, hr', h⟩ := nonNull_sound hr h
        have hl : E.loc l = some a := by simpa [SVal.den] using ha
        rw [hi] at hk
        obtain ⟨vs, hvs⟩ := hs.head.2 false k hk a hl
        have hmax := (hE.arrays a false k vs hvs).1
        have hlen : E.int (.len l) = vs.length := by simp only [Env.int, items_eq hl hvs]
        have hok : (SVal.size (.len l)).Ok E w.news.length := by simp only [SVal.Ok, hlen]; omega
        simp only [exec, SFrame.den, List.map_cons, ha, hr'.arrays a false k vs hvs]
        have := same (s := .size (.len l) :: s) (q := next) hsame hr' (AllOk.cons hok hs.tail)
          (h (by simp only [lengthTerm, Env.prop, hlen]; simp only [Env.int]; omega))
        simp only [SFrame.den, List.map_cons, SVal.den, hlen, Int.toNat_natCast] at this; exact this
      · exact h.elim
    · rename_i n s
      split at h
      · rename_i elem vs hn
        obtain ⟨O, hO, rfl⟩ := hr.news n _ hn
        have hlen : E.int (.lit (vs.length : Int)) = vs.length := by simp only [Env.int]
        have hmax := (hr.newsOk _ (List.mem_of_getElem? hn)).1
        have := go (s := .size (.lit (vs.length : Int)) :: s) (q := next) (AllOk.cons (by simp only [SVal.Ok, hlen]; omega) hs.tail) h
        simp only [exec, SFrame.den, List.map_cons, SVal.den, hO, List.length_map]
        simp only [SFrame.den, List.map_cons, SVal.den, hlen, Int.toNat_natCast] at this; exact this
      · rename_i elem o gives size hn
        obtain ⟨O, hO, rfl⟩ := hr.news n _ hn
        obtain ⟨hsize, hmax, _⟩ := hr.newsOk _ (List.mem_of_getElem? hn)
        have := go (s := .size size :: s) (q := next) (AllOk.cons (by simp only [SVal.Ok]; omega) hs.tail) h
        simp only [exec, SFrame.den, List.map_cons, SVal.den, hO]
        simp only [SFrame.den, List.map_cons, SVal.den, hsize, Int.toNat_natCast] at this; exact this
      · exact h.elim
    · exact h.elim
  | ldelemI4 | ldelemI8 | ldelemRef =>
    simp only [execVC] at h
    obtain ⟨b, a, v, s, w', hst, hel, hsame, hr', hok, h⟩ := elementVC_sound hi hE hr hs h
    simp only [exec, SFrame.den, hst, hel]
    exact same (s := v :: s) hsame hr' hok h
  | neg =>
    simp only [execVC] at h
    split at h
    · rename_i a s
      have := go (AllOk.cons (v := .i32 (Term.mkSub (.lit 0) a).mkWrap32) (in32_wrap E _) hs.tail) h
      simpa only [exec, SFrame.den, SVal.den, List.map_cons, int_mkWrap32, int_mkSub, ofInt32_wrap, Env.int, Int.zero_sub,
        BitVec.ofInt_neg] using this
    · rename_i a s
      have := go (AllOk.cons (v := .i64 (Term.mkSub (.lit 0) a).mkWrap64) (in64_wrap E _) hs.tail) h
      simpa only [exec, SFrame.den, SVal.den, List.map_cons, int_mkWrap64, int_mkSub, ofInt64_wrap, Env.int, Int.zero_sub,
        BitVec.ofInt_neg] using this
    · exact h.elim
  | convI4 =>
    simp only [execVC] at h
    split at h
    · exact go hs h
    · rename_i a s
      have := go (AllOk.cons (v := .i32 a.mkWrap32) (in32_wrap E _) hs.tail) h
      simpa only [exec, SFrame.den, SVal.den, List.map_cons, int_mkWrap32, ofInt32_wrap, truncate_ofInt] using this
    · rename_i t s
      have ht : 0 ≤ E.int t ∧ E.int t ≤ 0x7FFFFFC7 := hs.head
      have := go (AllOk.cons (v := .i32 t) (by simp only [SVal.Ok, In32]; omega) hs.tail) h
      have e : BitVec.ofNat 32 (E.int t).toNat = BitVec.ofInt 32 (E.int t) := by
        apply BitVec.eq_of_toNat_eq; rw [BitVec.toNat_ofNat, BitVec.toNat_ofInt]; omega
      simpa only [exec, SFrame.den, SVal.den, List.map_cons, e] using this
    · exact h.elim
  | convOvfI4 =>
    simp only [execVC] at h
    split at h
    · exact go hs h
    · rename_i a s
      have h' := need_sound h
      have hf := (prop_fits32 E a).mp h'.1
      have hf' : Cil.Fits32 (BitVec.ofInt 64 (E.int a)).toInt := by
        rw [toInt_ofInt64 hs.head]; unfold In32 at hf; unfold Cil.Fits32; omega
      have := go (AllOk.cons (v := .i32 a) hf hs.tail) h'.2
      simpa only [exec, SFrame.den, SVal.den, List.map_cons, hf', ite_true, truncate_ofInt] using this
    · exact h.elim
  | not =>
    simp only [execVC] at h
    split at h
    · rename_i a s
      have hok : In32 (E.int a) := hs.head
      have he : ~~~BitVec.ofInt 32 (E.int a) = BitVec.ofInt 32 (E.int (Term.mkSub (.lit (-1)) a)) := by
        apply BitVec.eq_of_toInt_eq
        have := toInt_ofInt32 hok
        rw [BitVec.toInt_not, toInt_ofInt32 (n := E.int (Term.mkSub (.lit (-1)) a)) (by unfold In32 at *; simp only [int_mkSub, Env.int]; omega)]
        have h2 := toNat_ofInt32 (E.int a)
        unfold In32 at hok
        simp only [int_mkSub, Env.int, Int.bmod_def]; omega
      have := go (AllOk.cons (v := .i32 (Term.mkSub (.lit (-1)) a)) (by unfold In32 at hok; simp only [SVal.Ok, In32, int_mkSub, Env.int]; omega) hs.tail) h
      simpa [exec, SFrame.den, SVal.den, complement, he] using this
    · rename_i a s
      have hok : In64 (E.int a) := hs.head
      have he : ~~~BitVec.ofInt 64 (E.int a) = BitVec.ofInt 64 (E.int (Term.mkSub (.lit (-1)) a)) := by
        apply BitVec.eq_of_toInt_eq
        have := toInt_ofInt64 hok
        rw [BitVec.toInt_not, toInt_ofInt64 (n := E.int (Term.mkSub (.lit (-1)) a)) (by unfold In64 at *; simp only [int_mkSub, Env.int]; omega)]
        have h2 := toNat_ofInt64 (E.int a)
        unfold In64 at hok
        simp only [int_mkSub, Env.int, Int.bmod_def]; omega
      have := go (AllOk.cons (v := .i64 (Term.mkSub (.lit (-1)) a)) (by unfold In64 at hok; simp only [SVal.Ok, In64, int_mkSub, Env.int]; omega) hs.tail) h
      simpa [exec, SFrame.den, SVal.den, complement, he] using this
    · exact h.elim
  | num op =>
    simp only [execVC] at h
    split at h
    · rename_i b a s
      split at h
      · rename_i wa ta wb tb ha' hb'
        split at h
        · rename_i hww; subst hww
          obtain ⟨x, hx, hxw, hxs, hxu⟩ := num_sound hs.tail.head ha'
          obtain ⟨y, hy, hyw, hys, hyu⟩ := num_sound hs.head hb'
          obtain ⟨hp, h⟩ := need_sound h
          have hden := (low_sound (E := E) w.news.length wa (numTerm op wa ta tb).2)
          have := go (AllOk.cons hden.2 hs.tail.tail) h
          simp only [exec, SFrame.den, List.map_cons, hx, hy, numTerm_sound hxw hyw hxs hys hxu hyu hp]
          simpa only [SFrame.den, List.map_cons, hden.1] using this
        · exact h.elim
      · exact h.elim
    · exact h.elim
  | shift op =>
    simp only [execVC] at h
    split at h
    · rename_i n a s
      split at h
      · rename_i wd ta ha'
        obtain ⟨x, hx, hxw, hxs, hxu⟩ := num_sound hs.tail.head ha'
        have hn : In32 (E.int n) := hs.head
        obtain ⟨c, w', hc, hlt, hsame, hr', h⟩ := amountVC_sound hr h
        have hden := (low_sound (E := E) w.news.length wd (shiftTerm op wd ta c))
        have := same hsame hr' (AllOk.cons hden.2 hs.tail.tail) h
        have hcn : (BitVec.ofInt 32 (E.int n)).toNat = c := by
          have := toNat_ofInt32 (E.int n); rw [hc] at this ⊢; have : c < 64 := by split at hlt <;> omega
          omega
        have hsem : SVal.den E (.i32 n) = .num (.i32 (BitVec.ofInt 32 (E.int n))) := rfl
        simp only [exec, SFrame.den, List.map_cons, hx, hsem, hcn, shiftTerm_sound (op := op) hxw hxs hxu (by simpa using hlt)]
        simpa only [SFrame.den, List.map_cons, hden.1] using this
      · exact h.elim
    · exact h.elim
  | conv t =>
    simp only [execVC] at h
    split at h
    · rename_i a s
      split at h
      · rename_i wd ta ha'
        obtain ⟨x, hx, hxw, hxs, hxu⟩ := num_sound hs.head ha'
        have hden := (low_sound (E := E) w.news.length t.wide (convertTerm t wd ta))
        have := go (AllOk.cons hden.2 hs.tail) h
        simp only [exec, SFrame.den, List.map_cons, hx, convertTerm_sound t hxs hxu]
        simpa only [SFrame.den, List.map_cons, hden.1] using this
      · exact h.elim
    · exact h.elim
  | convOvf t un =>
    simp only [execVC] at h
    split at h
    · rename_i a s
      split at h
      · rename_i wd ta ha'
        obtain ⟨x, hx, hxw, hxs, hxu⟩ := num_sound hs.head ha'
        obtain ⟨hp, h⟩ := need_sound h
        rw [prop_between] at hp
        have he : (if un = true then unsigned x else signed x) = E.int (if un then ta.unsigned wd else ta) := by cases un <;> simp [hxs, hxu]
        have hden := (low_sound (E := E) w.news.length t.wide (if un then ta.unsigned wd else ta))
        have := go (AllOk.cons hden.2 hs.tail) h
        simp only [exec, SFrame.den, List.map_cons, hx, convertChecked, he, hp, and_self, ite_true]
        simpa only [SFrame.den, List.map_cons, hden.1] using this
      · exact h.elim
    · exact h.elim
  | flagUn c =>
    simp only [execVC] at h
    split at h
    · rename_i b a s
      split at h
      · rename_i z hz
        obtain ⟨r, hb, hbz⟩ := compareUn_sound hs.tail.head hz
        have := go (AllOk.cons (v := .i32 z.mkFlag) (in32_flag z) hs.tail.tail) h
        simp only [exec, SFrame.den, List.map_cons, hb]
        simpa only [SFrame.den, List.map_cons, den_flag z r hbz] using this
      · exact h.elim
    · exact h.elim
  | bcmpUn c t =>
    simp only [execVC] at h
    split at h
    · rename_i b a s
      split at h
      · rename_i z hz
        obtain ⟨r, hb, hbz⟩ := compareUn_sound hs.tail.head hz
        obtain ⟨b', w', h1, h2, h3, h⟩ := branch_sound hr.path h
        have : b' = r := by rw [Bool.eq_iff_iff, h3, hbz]
        subst this
        simp only [exec, SFrame.den, List.map_cons, hb]
        exact same h1 (hr.same h1 h2) hs.tail.tail h
      · exact h.elim
    · exact h.elim
  | switch ts =>
    simp only [execVC] at h
    split at h
    · rename_i v s
      have hv : E.int v.mkUns32 = ((BitVec.ofInt 32 (E.int v)).toNat : Int) := by rw [int_mkUns32, toNat_ofInt32]
      obtain ⟨w', h1, h2, h⟩ := switchVC_sound hv hr (Nat.zero_le _) h
      rw [Nat.sub_zero] at h
      exact same h1 h2 hs.tail h
    · exact h.elim
  | ldfld t =>
    simp only [execVC] at h
    split at h
    · rename_i v s
      rw [hi] at h
      obtain ⟨r, w', h1, h2, h, h3⟩ := loadVC_sound hE hr hs.head h
      cases r with
      | none => exact h.elim
      | some u =>
        obtain ⟨hu, a, hv, hload⟩ := h3
        simp only [Bool.false_eq_true, ite_false] at hload
        simp only [exec, SFrame.den, List.map_cons, hv, hi, hload]
        exact same h1 h2 (AllOk.cons hu hs.tail) h
    · exact h.elim
  | ldelem t =>
    obtain ⟨b, a, v, s, w', hst, hel, hsame, hr', hok, h⟩ := elementVC_sound hi hE hr hs h
    simp only [exec, SFrame.den, hst, hel]
    exact same (s := v :: s) hsame hr' hok h
  | newarr t =>
    simp only [execVC] at h
    split at h
    case h_2 => exact h.elim
    rename_i elem n s hx
    split at h
    case isFalse => exact h.elim
    rename_i hn
    have hd : (SVal.new w.news.length).den E = .ref (some W.heap.length) := by simp [SVal.den, hr.size]
    have h1 : (BitVec.ofInt 32 n).toNat = n.toNat := by have := toNat_ofInt32 n; omega
    have h2 : ¬ (BitVec.ofInt 32 n).toInt < 0 := by rw [toInt_ofInt32 (by unfold In32; omega)]; omega
    have h3 : n.toNat ≤ 0x7FFFFFC7 := by omega
    have hsem : SVal.den E (.i32 (.lit n)) = .num (.i32 (BitVec.ofInt 32 n)) := by simp only [SVal.den, Env.int]
    simp only [exec, SFrame.den, hx, List.map_cons, hsem, h1, h2, h3, ite_false, ite_true]
    have := Outcome.next (instr := .newarr t) (p := p) (n := w.news.length) (call := call) (ret := ret) ⟨m, code, args, locals, .new w.news.length :: s, next⟩ _ _
      (hr.new (o := .items elem (List.replicate n.toNat (szero elem))) (O := .array elem (List.replicate n.toNat elem.zero))
        (by simp only [SObj.Rep, List.map_replicate, den_szero])
        ⟨by simp only [List.length_replicate]; exact h3, fun v hv => by rw [(List.mem_replicate.mp hv).2]; exact ok_szero _ _⟩)
      ⟨ha.mono (by simp), hl.mono (by simp), AllOk.cons (v := .new w.news.length) (by simp [SVal.Ok]) (hs.tail.mono (by simp))⟩ (by simp) h
    simpa only [SFrame.den, List.map_cons, hd] using this
  | stelem t =>
    simp only [execVC] at h
    split at h
    case h_2 => exact h.elim
    rename_i v n target s
    have hn : In32 n := by have : In32 (E.int (.lit n)) := hs.tail.head; simpa only [Env.int] using this
    obtain ⟨a, heap, w', ht, hst, hr', hlen, h⟩ := storeEntryVC_sound hr hs.head hn h
    have hsem : SVal.den E (.i32 (.lit n)) = .num (.i32 (BitVec.ofInt 32 n)) := by simp only [SVal.den, Env.int]
    -- A store of this instruction is one of a number.
    obtain ⟨x, hx⟩ : ∃ x, v.den E = .num x := by
      cases hv : v.den E with
      | num x => exact ⟨x, rfl⟩
      | _ =>
        have := hst (fun e => (Kind.num t).size == e.size && e.accepts (v.den E)) (fun e h1 h2 => by simp only [h1, h2, Bool.and_self])
        have hstuck : ∀ e : Kind, ((Kind.num t).size == e.size && e.accepts (v.den E)) = false := by
          intro e; rw [hv]; cases e <;> cases t <;> simp [Kind.size, Kind.accepts, NumTy.bytes]
        unfold storeEntry at this
        split at this
        · split at this
          · simp only [hstuck, Bool.false_eq_true, ite_false, reduceCtorEq] at this
          · cases this
        · cases this
    have := hst (fun e => (Kind.num t).size == e.size && e.accepts (v.den E)) (fun e h1 h2 => by simp only [h1, h2, Bool.and_self])
    rw [hx] at this
    simp only [exec, SFrame.den, List.map_cons, hx, hsem, ht, this]
    exact .next ⟨m, code, args, locals, s, next⟩ w' _ hr' (by rw [hlen]; exact ⟨ha, hl, hs.tail.tail.tail⟩) (by omega) h
  | stelemRef =>
    simp only [execVC] at h
    split at h
    case h_2 => exact h.elim
    rename_i v n target s
    rw [hi] at h
    have hn : In32 n := by have : In32 (E.int (.lit n)) := hs.tail.head; simpa only [Env.int] using this
    obtain ⟨a, heap, w', ht, hst, hr', hlen, h⟩ := storeEntryVC_sound hr hs.head hn h
    have hsem : SVal.den E (.i32 (.lit n)) = .num (.i32 (BitVec.ofInt 32 n)) := by simp only [SVal.den, Env.int]
    have hst' := hst (fun e => takes W.heap (v.den E).address e) (fun e h1 _ => by
      obtain ⟨r, e1, e2⟩ := takesRef_sound hr hs.head h1; rw [e1]; exact e2)
    obtain ⟨r, hx⟩ : ∃ r, v.den E = .ref r := by
      have := hst (fun e => takesRef E.image E.params w v e) (fun _ h1 _ => h1)
      unfold storeEntry at this
      split at this
      · split at this
        · split at this
          · rename_i h1; obtain ⟨r, e1, _⟩ := takesRef_sound hr hs.head h1; exact ⟨r, e1⟩
          · cases this
        · cases this
      · cases this
    rw [hx] at hst'
    simp only [exec, SFrame.den, List.map_cons, hx, hsem, ht]
    have : storeEntry W.heap a (BitVec.ofInt 32 n) (takes W.heap r) (.ref r) = some (some heap) := hst'
    rw [this]
    exact .next ⟨m, code, args, locals, s, next⟩ w' _ hr' (by rw [hlen]; exact ⟨ha, hl, hs.tail.tail.tail⟩) (by omega) h
  | isinst t =>
    simp only [execVC] at h
    split at h
    · rename_i c v s hc
      have hc' := hi ▸ hc
      rw [hi] at h
      obtain ⟨u, w', h1, h2, hu, _, h, h3⟩ := isinstVC_sound hr hs.head h
      simp only [exec, SFrame.den, List.map_cons, hc]
      rcases h3 with ⟨e1, e2⟩ | ⟨a, exact, types, values, e1, ⟨e2, e3⟩ | ⟨_, _, _, e2, rfl⟩⟩
      · simp only [e1]
        have := same h1 h2 (AllOk.cons hu hs.tail) h
        simpa only [SFrame.den, List.map_cons, e2] using this
      · simp only [e1, e2]
        have := same h1 h2 (AllOk.cons hu hs.tail) h
        simpa only [SFrame.den, List.map_cons, e3] using this
      · simp only [e1, e2]
        have := same h1 h2 (AllOk.cons hu hs.tail) h
        simpa only [SFrame.den, List.map_cons, SVal.den] using this
    · exact h.elim
  | rethrow => exact h.elim
  | caughtIs t =>
    simp only [execVC] at h
    split at h
    · rename_i e _ s hp
      split at h
      · rename_i b hb
        simp only [exec, SFrame.den, List.map_cons, hp, hb]
        cases b <;> exact go (AllOk.cons (v := .i32 (.lit _)) (by simp [SVal.Ok, Env.int, In32]) hs.tail) h
      · exact h.elim
    · exact h.elim
  | endfilter =>
    simp only [execVC] at h
    split at h
    · rename_i e a r hp hf
      obtain ⟨b, w', h1, h2, hb, h⟩ := branch_sound hr.path h
      split at h
      · rename_i ht
        have ha1 : E.int a = 1 := by have := hb.mp ht; rw [prop_mkEq] at this; simpa [Env.int] using this
        simp only [exec, SFrame.den, List.map_cons, List.map_nil, SVal.den, hp, hf, ha1]
        exact .next ⟨m, _, args, locals, [.code 0], _⟩ w' W (hr.same h1 h2) (by rw [h1.news]; exact ⟨ha, hl, AllOk.cons (v := .code 0) trivial (by intro v hv; cases hv)⟩)
          (by rw [h1.news]; exact Nat.le_refl _) h
      · exact h.elim
    · exact h.elim
  | leave t => exact .next ⟨m, _, args, locals, [], _⟩ w W hr ⟨ha, hl, by intro v hv; cases hv⟩ (Nat.le_refl _) h
  | endfinally =>
    simp only [execVC] at h
    split at h
    · rename_i t ht
      simp only [exec, SFrame.den, ht]
      exact .next ⟨m, _, args, locals, [], _⟩ w W hr ⟨ha, hl, by intro v hv; cases hv⟩ (Nat.le_refl _) h
    · exact h.elim
  | address _ => exact h.elim
  | noValue | target | nothing => exact go (AllOk.cons (v := .null) trivial hs) h
  | asThis _ => exact go hs h
  | dropTarget =>
    simp only [execVC] at h
    split at h
    · exact go hs.tail h
    · exact h.elim
  | tryGet n kind =>
    simp only [execVC] at h
    split at h
    case h_2 => exact h.elim
    rename_i key l s
    obtain ⟨a, w1, ha', h1, hr1, h⟩ := nonNull_sound hr h
    simp only [SVal.den, Value.ref.injEq] at ha'
    obtain ⟨t, w2, h2, hr2, h, hkey⟩ := keyValue_sound hE hr1 (by rw [h1.news]; exact hs.head) (hi ▸ h)
    cases t with
    | none => exact h.elim
    | some t =>
      obtain ⟨b, hb, ht⟩ := hkey
      simp only at h
      split at h
      case h_2 => exact h.elim
      rename_i v hv
      have hsame := h1.trans h2
      have hn := hsame.news
      simp only [Bool.false_eq_true, ite_false] at hb
      have hint (x : Nat) : E.int (.ask x (.addr l) t) = (E.world.texts.ask x a b).toInt := by simp only [Env.int, ha', number, Int.toNat_natCast, ht]
      have hzero : E.prop (.eq (.ask 0 (.addr l) t) (.lit 0)) ↔ E.world.texts.ask 0 a b = 0 := by
        simp only [Env.prop, hint]
        show _ = E.int (.lit 0) ↔ _
        simp only [Env.int]
        exact ⟨fun h => BitVec.eq_of_toInt_eq (by simpa using h), fun h => by rw [h]; rfl⟩
      obtain ⟨hvok, hvden⟩ := keptTerm_sound hint hzero hv
      have hhas : SVal.den E (.i32 (.ite (.eq (.ask 0 (.addr l) t) (.lit 0)) (.lit 0) (.lit 1))) = .num (.i32 (if E.world.texts.ask 0 a b = 0 then 0 else 1)) := by
        by_cases hz : E.world.texts.ask 0 a b = 0
        · simp only [SVal.den, Env.int, hzero.mpr hz, hz, ite_true]; rfl
        · simp only [SVal.den, Env.int, mt hzero.mp hz, hz, ite_false]; rfl
      have hok : (SVal.i32 (.ite (.eq (.ask 0 (.addr l) t) (.lit 0)) (.lit 0) (.lit 1))).Ok E w.news.length := by
        simp only [SVal.Ok, Env.int]; split <;> (unfold In32; omega)
      have hstep : exec p (SFrame.den E ⟨m, code, args, locals, key :: .loc l :: s, pc⟩) W next (.tryGet n kind) =
          .next (SFrame.den E ⟨m, code, args, locals.set n v, .i32 (.ite (.eq (.ask 0 (.addr l) t) (.lit 0)) (.lit 0) (.lit 1)) :: s, next⟩) W := by
        have hb' : p.image.keyOf W.heap (key.den E) = some b := by rw [hi]; exact hb
        have hnn : key.den E ≠ .ref none := fun e => by rw [e] at hb'; simp [Image.keyOf] at hb'
        have hl' : (SVal.loc l).den E = .ref (some a) := by simp only [SVal.den, ha']
        simp only [SFrame.den, List.map_cons, hhas, List.map_set, hl']
        generalize key.den E = kv at hb' hnn ⊢
        cases kv with
        | ref r =>
          cases r with
          | none => exact (hnn rfl).elim
          | some r => simp only [exec, hb', hr.texts, hvden]
        | _ => simp only [exec, hb', hr.texts, hvden]
      rw [hstep]
      exact .next ⟨m, code, args, locals.set n v, _, next⟩ w2 W hr2 (by rw [hn]; exact ⟨ha, hl.set hvok, AllOk.cons hok hs.tail.tail⟩) (by rw [hn]; exact Nat.le_refl _) h
  | place n => exact go (s := .place n :: stack) (AllOk.cons (v := .place n) trivial hs) h
  | unset place =>
    have e : Value.code 0 = SVal.den E (.code 0) := rfl
    cases place with
    | arg n =>
      simp only [exec, SFrame.den, e, ← List.map_set]
      exact .next ⟨m, code, args.set n (.code 0), locals, stack, next⟩ w W hr ⟨ha.set (v := .code 0) trivial, hl, hs⟩ (Nat.le_refl _) h
    | loc n =>
      simp only [exec, SFrame.den, e, ← List.map_set]
      exact .next ⟨m, code, args, locals.set n (.code 0), stack, next⟩ w W hr ⟨ha, hl.set (v := .code 0) trivial, hs⟩ (Nat.le_refl _) h
    | field _ | init _ | typed _ => exact h.elim
  | castclass t =>
    simp only [execVC] at h
    split at h
    · rename_i c v s hc
      have hc' := hi ▸ hc
      rw [hi] at h
      obtain ⟨u, w', h1, h2, hu, h, h3⟩ := castVC_sound hr hs.head h
      simp only [exec, SFrame.den, List.map_cons, hc]
      rcases h3 with ⟨e1, e2⟩ | ⟨a, exact, types, values, e1, e2, e3, e4⟩
      · simp only [e1]
        have := same h1 h2 (AllOk.cons hu hs.tail) h
        simpa only [SFrame.den, List.map_cons, e2] using this
      · simp only [e1, e2, e3, ite_true]
        have := same h1 h2 (AllOk.cons hu hs.tail) h
        simpa only [SFrame.den, List.map_cons, e4] using this
    · exact h.elim
  | stfld t =>
    simp only [execVC] at h
    split at h
    · rename_i v o s
      rw [hi] at h
      obtain ⟨a, heap, w', ho, hst, hr', hn, h⟩ := storeVC_sound hr hs.tail.head hs.head h
      simp only [exec, SFrame.den, List.map_cons, ho, hi, hst]
      exact .next ⟨m, code, args, locals, s, next⟩ w' _ hr' (by rw [hn]; exact ⟨ha, hl, hs.tail.tail⟩) (by omega) h
    · exact h.elim
  | ldsfld t =>
    simp only [execVC] at h
    split at h
    · rename_i s hst
      have hst' := hi ▸ hst
      simp only [exec, SFrame.den, hst]
      rw [hr.statics t]
      split at h
      · rename_i v hv
        rw [hv]
        exact go (AllOk.cons (hr.staticsOk _ (assoc_mem hv)) hs) h
      · rename_i m' bound hv
        rw [hv]
        obtain ⟨r, h1, h2⟩ := hE.statics t _ hst'
        have hloc : E.loc (.static t) = r := by simp [Env.loc, h1, Value.address]
        have := go (AllOk.cons (v := .loc (.static t)) (by
          simp only [SVal.Ok, Env.Knows, locClass, locItems, hst', hloc]
          refine ⟨?_, by intro b k h; cases h⟩
          intro a har; obtain ⟨t, ht, _⟩ := h2 a har; exact ⟨_, ht, trivial⟩) hs) h
        simpa only [SFrame.den, List.map_cons, SVal.den, hloc, h1] using this
      · rename_i c hv
        rw [hv]
        obtain ⟨a, h1, h2⟩ := hE.statics t _ hst'
        have hloc : E.loc (.static t) = some a := by simp [Env.loc, h1, Value.address]
        have hnn : ¬ E.prop (isNull (.static t)) := by rw [isNull_iff, hloc]; simp
        have hw' : w.Same { w with path := (isNull (.static t), false) :: w.path } := ⟨rfl, rfl, rfl, rfl⟩
        have := same hw' (hr.same hw' (PathOk.entry hr.path (by simp [hnn])))
          (AllOk.cons (v := .loc (.static t)) (by simp only [SVal.Ok, Env.Knows, locClass, locItems, hst', hloc]; exact ⟨h2, by intro b k h; cases h⟩) hs) (h hnn)
        simpa only [SFrame.den, List.map_cons, SVal.den, hloc, h1] using this
      · rename_i elem hv
        rw [hv]
        obtain ⟨a, h1, h2⟩ := hE.statics t _ hst'
        have hloc : E.loc (.static t) = some a := by simp [Env.loc, h1, Value.address]
        have hnn : ¬ E.prop (isNull (.static t)) := by rw [isNull_iff, hloc]; simp
        have hlen : E.prop (.eq (.len (.static t)) (.lit 0)) := by simp only [Env.prop, Env.int, items_eq hloc h2]; rfl
        have hw' : w.Same { w with path := (isNull (.static t), false) :: w.path } := ⟨rfl, rfl, rfl, rfl⟩
        have := same hw' (hr.same hw' (PathOk.entry hr.path (by simp [hnn])))
          (AllOk.cons (v := .loc (.static t)) (by
            simp only [SVal.Ok, Env.Knows, locClass, locItems, hst', hloc]
            refine ⟨fun b hb => by cases hb; exact ⟨_, h2, trivial⟩, ?_⟩
            intro b k hk b' hb'; cases hk; cases hb'; exact ⟨_, h2⟩) hs) (h hnn hlen)
        simpa only [SFrame.den, List.map_cons, SVal.den, hloc, h1] using this
    · exact h.elim
  | stsfld t =>
    simp only [execVC] at h
    split at h
    · rename_i s v rest hst
      simp only [exec, SFrame.den, hst, List.map_cons]
      refine .next ⟨m, code, args, locals, rest, next⟩ { w with statics := (t, v) :: w.statics } _ ?_ ⟨ha, hl, hs.tail⟩ (Nat.le_refl _) h
      exact { hr with
        statics := fun u => by
          simp only [assoc]
          by_cases e : u = t
          · subst e; simp
          · have e' : ¬ t = u := fun h => e h.symm
            simp only [e, e', ite_false]; exact hr.statics u
        staticsOk := fun e he => by
          rcases List.mem_cons.mp he with rfl | he
          · exact hs.head
          · exact hr.staticsOk e he }
    · exact h.elim
  | ldftn t =>
    simp only [execVC] at h
    split at h
    · rename_i m' hm
      simp only [exec, SFrame.den, hm]
      exact go (AllOk.cons (v := .code t) trivial hs) h
    · exact h.elim
  | newobj t =>
    simp only [execVC] at h
    split at h
    · rename_i m' hm
      split at h
      · rename_i c as rest hc hpop
        obtain ⟨h1, h2, h3⟩ := spop_sound hs hpop
        simp only [exec, SFrame.den, hm, hc, h1]
        have hr' : Rep E { w with news := w.news ++ [.inst c []] } { W with heap := W.heap ++ [p.image.blank c] } := by
          refine hr.new ⟨_, rfl, fun f fd hf => ?_⟩ (by intro e he; cases he)
          simp [assoc, den_szero, hi, hf]
        have hd : (SVal.new w.news.length).den E = .ref (some W.heap.length) := by simp [SVal.den, hr.size]
        have := enters (made := some (.new w.news.length)) hr' (by simp)
          (AllOk.cons (v := .new w.news.length) (by simp [SVal.Ok]) (h2.mono (by simp))) h3
          (by intro u hu; cases hu; simp [SVal.Ok]) h
        simp only [SFrame.den, List.map_cons, hd, Option.map_some] at this; exact this
      · exact h.elim
    · rename_i hm
      split at h
      · rename_i m' target s hx
        have hd : (SVal.new w.news.length).den E = .ref (some W.heap.length) := by simp [SVal.den, hr.size]
        split at h
        · split at h
          · rename_i hb
            simp only [exec, SFrame.den, hm, hx, List.map_cons, SVal.den, hb, ite_true]
            have := Outcome.next (instr := .newobj t) (p := p) (n := w.news.length) (call := call) (ret := ret) ⟨m, code, args, locals, .new w.news.length :: s, next⟩ _ _
              (hr.new (o := .delegate .null m') (O := .delegate none m') rfl ⟨trivial, fun l hl => by cases hl⟩)
              ⟨ha.mono (by simp), hl.mono (by simp), AllOk.cons (v := .new w.news.length) (by simp [SVal.Ok]) (hs.tail.tail.mono (by simp))⟩ (by simp) h
            simpa only [SFrame.den, List.map_cons, hd] using this
          · exact h.elim
        · obtain ⟨b, w', hb, hsame, hr', h⟩ := nonNull_sound hr h
          have hn := hsame.news
          split at h
          · rename_i hc
            have hc' : p.image.canBind (some b) m' = true := hc
            have hd : (SVal.new w'.news.length).den E = .ref (some W.heap.length) := by simp [SVal.den, hr'.size]
            have hcode : (SVal.code m').den E = .code m' := rfl
            simp only [exec, SFrame.den, hm, hx, List.map_cons, hcode, hb, hc', ite_true]
            have := Outcome.next (instr := .newobj t) (p := p) (n := w.news.length) (call := call) (ret := ret) ⟨m, code, args, locals, .new w'.news.length :: s, next⟩ _ _
              (hr'.new (o := .delegate target m') (O := .delegate (some b) m') (by simp [SObj.Rep, hb, Value.address])
                ⟨by rw [hn]; exact hs.tail.head, fun l hl => by subst hl; simp only [SVal.den, Value.ref.injEq] at hb; simp [hb]⟩)
              ⟨ha.mono (by simp [hn]), hl.mono (by simp [hn]), AllOk.cons (v := .new w'.news.length) (by simp [SVal.Ok]) (hs.tail.tail.mono (by simp [hn]))⟩ (by simp [hn]) h
            simpa only [SFrame.den, List.map_cons, hd] using this
          · exact h.elim
      · rename_i a b s hx
        split at h
        case isFalse => exact h.elim
        rename_i hasks
        simp only [exec, SFrame.den, hm, hx, List.map_cons, SVal.den, asks_sound hasks, ite_true]
        have := go (AllOk.cons (built_ok zero_text _) hs.tail.tail) h
        simp only [SFrame.den, List.map_cons, built_den zero_text] at this; exact this
      · rename_i op hx
        split at h
        case isFalse => exact h.elim
        obtain ⟨v, s, h1, h2, h3, h4⟩ := bigVC_sound hs h
        rename_i hmakes
        simp only [exec, SFrame.den, hm, hx, hmakes, ite_true, h1]
        exact go (AllOk.cons h2 h3) h4
      · exact h.elim
  | call t =>
    let target := t
    simp only [execVC] at h
    split at h
    · rename_i m' hm
      split at h
      · rename_i hc
        obtain ⟨as, rest, v, callee, w', h1, h2, h3, hsame, hr', hok, h⟩ := countVC_sound hi hE hR hr hs hm hc h
        have hn := hsame.news
        simp only [exec, SFrame.den, hm, h1, h2]
        exact .counted callee ⟨m, code, args, locals, rest, next⟩ v w' W W hr' (by rw [hn]; exact ⟨ha, hl, hok⟩) (by rw [hn]; exact Nat.le_refl _) h3 h ⟨t, rfl, by simp [Program.shortcut, hm]⟩
      rcases scanVC_sound hi hE hR heach hr hs hm h with h | ⟨as, rest, v, callee, w', W', h1, h2, h3, hsame, hr', hok, h⟩
      case inr =>
        have hn := hsame.news
        simp only [exec, SFrame.den, hm, h1, h2]
        exact .counted callee ⟨m, code, args, locals, rest, next⟩ v w' W W' hr' (by rw [hn]; exact ⟨ha, hl, hok⟩) (by rw [hn]; exact Nat.le_refl _) h3 h ⟨t, rfl, by simp [Program.shortcut, hm]⟩
      rcases gatherVC_sound hi hE hR heach hr hs hm h with h | ⟨as, rest, v, callee, w', W', h1, h2, h3, hn, hr', hok, h⟩
      case inr =>
        simp only [exec, SFrame.den, hm, h1, h2]
        exact .counted callee ⟨m, code, args, locals, rest, next⟩ v w' W W' hr' ⟨ha.mono hn, hl.mono hn, hok⟩ hn h3 h ⟨t, rfl, by simp [Program.shortcut, hm]⟩
      split at h
      · rename_i as rest hpop
        obtain ⟨h1, h2, h3⟩ := spop_sound hs hpop
        simp only [exec, SFrame.den, hm, h1]
        exact enters (made := none) hr (Nat.le_refl _) h2 h3 (by intro u hu; cases hu) h
      · exact h.elim
    · rename_i hm
      split at h
      · rename_i hx; simp only [exec, SFrame.den, hm, hx, List.map_cons, SVal.den]; exact go hs.tail h
      · rename_i hx; simp only [exec, SFrame.den, hm, hx, List.map_cons, SVal.den]; exact go hs.tail h
      · rename_i hx; simp only [exec, SFrame.den, hm, hx, List.map_cons, SVal.den]; exact go hs.tail h
      · rename_i hash d s hx
        split at h
        case isFalse => exact h.elim
        rename_i hhash
        obtain ⟨z, hz⟩ := Option.isSome_iff_exists.mp hhash
        obtain ⟨q, _, hq, _, _⟩ := same_sound hs.head hs.head hz
        obtain ⟨a, w', hd, hsame, hr', h⟩ := nonNull_sound hr h
        have hn := hsame.news
        split at h
        case h_2 => exact h.elim
        rename_i m'' target ht
        obtain ⟨r, hget, htok, hteq⟩ := delegate_sound hE hi hr' hd ht
        have hnew : (SVal.new w'.news.length).den E = .ref (some W.heap.length) := by simp [SVal.den, hr'.size]
        simp only [exec, SFrame.den, hm, hx, List.map_cons, hq, hd, hget]
        have := Outcome.next (instr := .call t) (p := p) (n := w.news.length) (call := call) (ret := ret) ⟨m, code, args, locals, .new w'.news.length :: s, next⟩ _ _
          (hr'.new (o := .comparer (target.getD .null) m'') (O := .comparer r m'')
            (by
              simp only [SObj.Rep]
              cases target with
              | none => cases r with
                | none => rfl
                | some o => cases hteq
              | some u => cases r with
                | none => cases hteq
                | some o => simp only [Option.map_some, Option.some.injEq] at hteq; simp only [Option.getD_some, hteq, Value.address])
            (by
              cases target with
              | none => exact ⟨trivial, fun l hl => by cases hl⟩
              | some u =>
                refine ⟨htok _ rfl, fun l hl => ?_⟩
                simp only [Option.getD_some] at hl; subst hl
                cases r with
                | none => cases hteq
                | some o => simp only [Option.map_some, Option.some.injEq, SVal.den, Value.ref.injEq] at hteq; simp [hteq]))
          ⟨ha.mono (by simp [hn]), hl.mono (by simp [hn]), AllOk.cons (v := .new w'.news.length) (by simp [SVal.Ok]) (hs.tail.tail.mono (by simp [hn]))⟩ (by simp [hn]) h
        simpa only [SFrame.den, List.map_cons, hnew] using this
      · rename_i hx
        obtain ⟨cmp, c, a, b, rest, w', hst, la, ka, xs, lb, kb, ys, target, m'', hga, hgb, hgc, hret, hxa, hxb, hsame, hr', hrest, h, hne, heq⟩ :=
          sequenceVC_sound hi hE hR heach hr hs h
        have hn := hsame.news
        have hok : AllOk E w.news.length (.i32 (.flag (sameTrue cmp)) :: rest) := AllOk.cons (in32_flag (sameTrue cmp)) hrest
        simp only [exec, SFrame.den, hm, hx, hst, hga, hgb, hgc, hret, hxa, hxb, and_self, ite_true]
        by_cases hlen : xs.length = ys.length
        · obtain ⟨calls, n, W', h1, h2, h3⟩ := heq hlen
          simp only [hlen, h1, ite_true]
          exact .all calls ⟨m, code, args, locals, rest, next⟩ (.i32 (.flag (sameTrue cmp))) w' W W' h3 (by rw [hn]; exact ⟨ha, hl, hok⟩)
            (by rw [hn]; exact Nat.le_refl _) ⟨n, h2⟩ h ⟨t, rfl, by simp [Program.shortcut, hm, hx]⟩
        · simp only [hlen, ite_false]
          have := same (s := .i32 (.flag (sameTrue cmp)) :: rest) hsame hr' hok h
          simp only [SFrame.den, List.map_cons, hne hlen] at this; exact this
      · rename_i parts hx
        split at h
        case h_2 => exact h.elim
        rename_i as rest c number length hpop hc hf
        obtain ⟨h1, h2, h3⟩ := spop_sound hs hpop
        rw [hi] at h
        obtain ⟨t, w', xs, hsame, hr', h, hts, hrep⟩ := textsVC_sound hE hr h2 zero_text h
        have hn := hsame.news
        obtain ⟨o, ho, hor⟩ := textObj_sound hi hf (c := c) hrep
        have hnew : (SVal.new w'.news.length).den E = .ref (some W.heap.length) := by simp [SVal.den, hr'.size]
        rw [← hi] at hts
        have hall : W.texts.all xs = xs.foldl E.world.texts.joined (0, 0) := by rw [Texts.all, hr'.texts]
        simp only [exec, SFrame.den, hm, hx, h1, hc, hts, hall, ho]
        have := Outcome.next (instr := .call target) (p := p) (n := w.news.length) (call := call) (ret := ret) ⟨m, code, args, locals, .new w'.news.length :: rest, next⟩ _ _
          (hr'.new hor (by
            intro e he
            simp only [List.mem_cons, List.not_mem_nil, or_false] at he
            rcases he with rfl | rfl
            · exact hrep.ok
            · trivial))
          ⟨ha.mono (by simp [hn]), hl.mono (by simp [hn]), AllOk.cons (v := .new w'.news.length) (by simp [SVal.Ok]) (h3.mono (by simp [hn]))⟩ (by simp [hn]) h
        simpa only [SFrame.den, List.map_cons, hnew] using this
      · rename_i n s hx
        split at h
        case h_2 => exact h.elim
        rename_i elem entries c number length hnews hc hf
        split at h
        case isFalse => exact h.elim
        rename_i helem
        obtain ⟨_, hO, rfl⟩ := hr.news n _ hnews
        have hes := (hr.newsOk _ (List.mem_of_getElem? hnews)).2
        rw [hi] at h
        obtain ⟨t, w', xs, hsame, hr', h, hts, hrep⟩ := textsVC_sound hE hr hes zero_text h
        have hn := hsame.news
        obtain ⟨o, ho, hor⟩ := textObj_sound hi hf (c := c) hrep
        have hnew : (SVal.new w'.news.length).den E = .ref (some W.heap.length) := by simp [SVal.den, hr'.size]
        rw [← hi] at hts
        have hall : W.texts.all xs = xs.foldl E.world.texts.joined (0, 0) := by rw [Texts.all, hr'.texts]
        simp only [exec, SFrame.den, hm, hx, List.map_cons, SVal.den, hO, hc, helem, ite_true, hts, hall, ho]
        have := Outcome.next (instr := .call target) (p := p) (n := w.news.length) (call := call) (ret := ret) ⟨m, code, args, locals, .new w'.news.length :: s, next⟩ _ _
          (hr'.new hor (by
            intro e he
            simp only [List.mem_cons, List.not_mem_nil, or_false] at he
            rcases he with rfl | rfl
            · exact hrep.ok
            · trivial))
          ⟨ha.mono (by simp [hn]), hl.mono (by simp [hn]), AllOk.cons (v := .new w'.news.length) (by simp [SVal.Ok]) (hs.tail.mono (by simp [hn]))⟩ (by simp [hn]) h
        simpa only [SFrame.den, List.map_cons, hnew] using this
      · rename_i index n s hx
        obtain ⟨hc, hc'⟩ := char_sound (E := E) n index
        simp only [exec, SFrame.den, hm, hx, List.map_cons, SVal.den, hr.texts]
        have := go (s := .i32 (characterTerm n index) :: s) (AllOk.cons (v := .i32 (characterTerm n index)) hc' hs.tail) h
        simp only [SFrame.den, List.map_cons, hc] at this; exact this
      · rename_i wide v s hx
        split at h
        case h_2 => exact h.elim
        rename_i a c number length hw hc hf
        obtain ⟨b, hb⟩ := writtenOf_sound hs.head hw
        have hrep := writtenTerm_sound (E := E) a
        obtain ⟨o, ho, hor⟩ := textObj_sound hi hf (c := c) hrep
        have hnew : (SVal.new w.news.length).den E = .ref (some W.heap.length) := by simp [SVal.den, hr.size]
        simp only [exec, SFrame.den, hm, hx, List.map_cons, hb.1, hb.2, hc, ho]
        have := Outcome.next (instr := .call target) (p := p) (n := w.news.length) (call := call) (ret := ret) ⟨m, code, args, locals, .new w.news.length :: s, next⟩ _ _
          (hr.new hor (by
            intro e he
            simp only [List.mem_cons, List.not_mem_nil, or_false] at he
            rcases he with rfl | rfl
            · exact hrep.ok
            · trivial))
          ⟨ha.mono (by simp), hl.mono (by simp), AllOk.cons (v := .new w.news.length) (by simp [SVal.Ok]) (hs.tail.mono (by simp))⟩ (by simp) h
        simpa only [SFrame.den, List.map_cons, hnew] using this
      · rename_i q k l s hx
        obtain ⟨a, w', ha', hsame, hr', h⟩ := nonNull_sound hr h
        have hn := hsame.news
        simp only [SVal.den, Value.ref.injEq] at ha'
        have hx64 := in64_toInt (E.world.texts.ask q a (E.int k))
        have hint : E.int (.ask q (.addr l) k) = (E.world.texts.ask q a (E.int k)).toInt := by simp only [Env.int, ha', number, Int.toNat_natCast]
        have hden : (SVal.i64 (.ask q (.addr l) k)).den E = .num (.i64 (E.world.texts.ask q a (E.int k))) := by simp only [SVal.den, hint, BitVec.ofInt_toInt]
        simp only [exec, SFrame.den, hm, hx, List.map_cons, SVal.den, ha', hr.texts, toInt_ofInt64 hs.head]
        have := same (s := .i64 (.ask q (.addr l) k) :: s) (q := next) hsame hr' (AllOk.cons (v := .i64 (.ask q (.addr l) k)) (by simp only [SVal.Ok, hint]; exact hx64) hs.tail.tail) h
        simp only [SFrame.den, List.map_cons, hden] at this; exact this
      · rename_i q k l s hx
        obtain ⟨a, w', ha', hsame, hr', h⟩ := nonNull_sound hr h
        have hn := hsame.news
        simp only [SVal.den, Value.ref.injEq] at ha'
        have hx64 := in64_toInt (E.world.texts.ask q a (E.int k))
        have hint : E.int (.ask q (.addr l) k) = (E.world.texts.ask q a (E.int k)).toInt := by simp only [Env.int, ha', number, Int.toNat_natCast]
        have hden : (SVal.i64 (.ask q (.addr l) k)).den E = .num (.i64 (E.world.texts.ask q a (E.int k))) := by simp only [SVal.den, hint, BitVec.ofInt_toInt]
        simp only [exec, SFrame.den, hm, hx, List.map_cons, SVal.den, ha', hr.texts]
        have := same (s := .i64 (.ask q (.addr l) k) :: s) (q := next) hsame hr' (AllOk.cons (v := .i64 (.ask q (.addr l) k)) (by simp only [SVal.Ok, hint]; exact hx64) hs.tail.tail) h
        simp only [SFrame.den, List.map_cons, hden] at this; exact this
      · rename_i op hx
        obtain ⟨v, rest, hrun, hv, hrest, h⟩ := bigVC_sound hs h
        simp only [exec, SFrame.den, hm, hx, hrun]
        exact go (AllOk.cons hv hrest) h
      · rename_i op hx
        rw [hi] at h
        obtain ⟨locals', s, text, w', hsame, hr', hl', hs', h, hrun⟩ := builderVC_sound hE hr hl hs h
        have hn := hsame.news
        cases text with
        | none =>
          simp only [← hi] at hrun
          simp only [exec, SFrame.den, hm, hx, hrun, Option.toList, List.append_nil]
          exact .next ⟨m, code, args, locals', s, next⟩ w' W hr' (by rw [hn]; exact ⟨ha, hl', hs'⟩) (by rw [hn]; exact Nat.le_refl _) h
        | some t =>
          obtain ⟨x, hrep, hrun⟩ := hrun
          simp only at h
          split at h
          case h_2 => exact h.elim
          rename_i c number length hc hf
          obtain ⟨o, ho, hor⟩ := textObj_sound rfl hf (c := c) hrep
          have hnew : (SVal.new w'.news.length).den E = .ref (some W.heap.length) := by simp [SVal.den, hr'.size]
          have hrun := hrun c o hc ho
          simp only [← hi] at hrun
          simp only [exec, SFrame.den, hm, hx, hrun, Option.toList]
          have := Outcome.next (instr := .call target) (p := p) (n := w.news.length) (call := call) (ret := ret) ⟨m, code, args, locals', .new w'.news.length :: s, next⟩ _ _
            (hr'.new hor (by
              intro e he
              simp only [List.mem_cons, List.not_mem_nil, or_false] at he
              rcases he with rfl | rfl
              · exact hrep.ok
              · trivial))
            ⟨ha.mono (by simp [hn]), hl'.mono (by simp [hn]), AllOk.cons (v := .new w'.news.length) (by simp [SVal.Ok]) (hs'.mono (by simp [hn]))⟩ (by simp [hn]) h
          simpa only [SFrame.den, List.map_cons, hnew] using this
      · exact h.elim
  | callvirt t =>
    simp only [execVC] at h
    split at h
    · rename_i m' hm
      split at h
      · rename_i this as rest hpop
        obtain ⟨h1, h2, h3⟩ := spop_sound hs hpop
        obtain ⟨a, w', hthis, hsame, hr', h⟩ := nonNull_sound hr h
        have hn := hsame.news
        split at h
        · rename_i target ht
          have hd := dispatch_sound hi hr' (by rw [hn]; exact h2.head) hthis ht
          simp only [exec, SFrame.den, hm, h1, List.map_cons, hthis, hd]
          have := enters (made := none) hr' (by rw [hn]; exact Nat.le_refl _) (by rw [hn]; exact h2) h3 (by intro u hu; cases hu) h
          simp only [SFrame.den, List.map_cons, hthis, Option.map_none] at this; exact this
        · exact h.elim
      · exact h.elim
    · rename_i hm
      split at h
      · rename_i ps returns hx
        split at h
        · rename_i this as rest hpop
          obtain ⟨h1, h2, h3⟩ := spop_sound hs hpop
          obtain ⟨a, w', hthis, hsame, hr', h⟩ := nonNull_sound hr h
          have hn := hsame.news
          split at h
          · rename_i m'' target ht
            obtain ⟨r, hget, htok, hteq⟩ := delegate_sound hE hi hr' hthis ht
            have h2' : AllOk E w'.news.length as := by rw [hn]; exact h2.tail
            split at h
            · rename_i hret
              simp only [exec, SFrame.den, hm, hx, h1, List.map_cons, hthis, hget, hret, ite_true]
              split at h
              · rename_i l
                cases r with
                | none => cases hteq
                | some o =>
                  simp only [Option.map_some, Option.some.injEq] at hteq
                  have hnn : ¬ E.prop (isNull l) := by
                    rw [isNull_iff]; simp only [SVal.den, Value.ref.injEq] at hteq; simp [hteq]
                  have := enters (made := none) hr' (by rw [hn]; exact Nat.le_refl _) (AllOk.cons (htok _ rfl) h2') h3
                    (by intro u hu; cases hu) (h hnn)
                  simp only [SFrame.den, List.map_cons, hteq, Option.map_none] at this; exact this
              · rename_i o _
                cases r with
                | none => cases hteq
                | some o' =>
                  simp only [Option.map_some, Option.some.injEq] at hteq
                  have := enters (made := none) hr' (by rw [hn]; exact Nat.le_refl _) (AllOk.cons (htok _ rfl) h2') h3
                    (by intro u hu; cases hu) h
                  simp only [SFrame.den, List.map_cons, hteq, Option.map_none] at this; exact this
              · cases r with
                | some o => cases hteq
                | none =>
                  exact enters (made := none) hr' (by rw [hn]; exact Nat.le_refl _) h2' h3 (by intro u hu; cases hu) h
            · exact h.elim
          · exact h.elim
        · exact h.elim
      · rename_i hx
        split at h
        · rename_i l s
          split at h
          · rename_i k hk
            obtain ⟨a, w', ha', hsame, hr', h⟩ := nonNull_sound hr h
            have hloc : E.loc l = some a := by simpa [SVal.den] using ha'
            rw [hi] at hk
            obtain ⟨vs, hvs⟩ := hs.head.2 true k hk a hloc
            have hmax := (hE.arrays a true k vs hvs).1
            have hlen : E.int (.len l) = vs.length := by simp only [Env.int, items_eq hloc hvs]
            have hok : (SVal.i32 (.len l)).Ok E w.news.length := by simp only [SVal.Ok, hlen, In32]; omega
            simp only [exec, SFrame.den, List.map_cons, hm, hx, ha', hr'.arrays a true k vs hvs]
            have := same (s := .i32 (.len l) :: s) (q := next) hsame hr' (AllOk.cons hok hs.tail)
              (h (by simp only [lengthTerm, Env.prop, hlen]; simp only [Env.int]; omega))
            simp only [SFrame.den, List.map_cons, SVal.den, hlen, BitVec.ofInt_natCast] at this; exact this
          · exact h.elim
        · rename_i n s
          split at h
          · rename_i elem o gives size hn
            obtain ⟨O, hO, rfl⟩ := hr.news n _ hn
            obtain ⟨hsize, hmax, _⟩ := hr.newsOk _ (List.mem_of_getElem? hn)
            have := go (s := .i32 size :: s) (q := next) (AllOk.cons (by simp only [SVal.Ok, In32]; omega) hs.tail) h
            simp only [exec, SFrame.den, List.map_cons, hm, hx, SVal.den, hO]
            simp only [SFrame.den, List.map_cons, SVal.den, hsize, BitVec.ofInt_natCast] at this; exact this
          · exact h.elim
        · exact h.elim
      · rename_i k hx
        obtain ⟨b, a, v, s, w', hst, hel, hsame, hr', hok, h⟩ := elementVC_sound hi hE hr hs h
        simp only [exec, SFrame.den, hm, hx, hst, hel]
        exact same (s := v :: s) hsame hr' hok h
      · rename_i hx
        split at h
        · rename_i l s
          split at h
          · rename_i k hk
            obtain ⟨list, k⟩ := k
            obtain ⟨a, w', ha', hsame, hr', h⟩ := nonNull_sound hr h
            have hloc : E.loc l = some a := by simpa [SVal.den] using ha'
            rw [hi] at hk
            obtain ⟨vs, hvs⟩ := hs.head.2 list k hk a hloc
            have hmax := (hE.arrays a list k vs hvs).1
            have hlen : E.int (.len l) = vs.length := by simp only [Env.int, items_eq hloc hvs]
            have hok : (SVal.i32 (.len l)).Ok E w.news.length := by simp only [SVal.Ok, hlen, In32]; omega
            simp only [exec, SFrame.den, List.map_cons, hm, hx, ha', hr'.arrays a list k vs hvs]
            have := same (s := .i32 (.len l) :: s) (q := next) hsame hr' (AllOk.cons hok hs.tail)
              (h (by simp only [lengthTerm, Env.prop, hlen]; simp only [Env.int]; omega))
            simp only [SFrame.den, List.map_cons, SVal.den, hlen, BitVec.ofInt_natCast] at this; exact this
          · exact h.elim
        · rename_i n s
          split at h
          · rename_i elem vs hn
            obtain ⟨O, hO, rfl⟩ := hr.news n _ hn
            have hmax := (hr.newsOk _ (List.mem_of_getElem? hn)).1
            have hint : E.int (.lit vs.length) = vs.length := by simp only [Env.int]
            simp only [exec, SFrame.den, List.map_cons, hm, hx, SVal.den, hO]
            have := go (s := .i32 (.lit vs.length) :: s) (q := next) (AllOk.cons (by simp only [SVal.Ok, hint, In32]; omega) hs.tail) h
            simp only [SFrame.den, List.map_cons, SVal.den, hint, BitVec.ofInt_natCast] at this; simpa using this
          · rename_i l elem o gives size hn
            obtain ⟨O, hO, rfl⟩ := hr.news n _ hn
            obtain ⟨hsize, hmax, _⟩ := hr.newsOk _ (List.mem_of_getElem? hn)
            have := go (s := .i32 size :: s) (q := next) (AllOk.cons (by simp only [SVal.Ok, In32]; omega) hs.tail) h
            simp only [exec, SFrame.den, List.map_cons, hm, hx, SVal.den, hO]
            simp only [SFrame.den, List.map_cons, SVal.den, hsize, BitVec.ofInt_natCast] at this; exact this
          · exact h.elim
        · exact h.elim
      · rename_i k hx
        obtain ⟨b, a, v, s, w', hst, hel, hsame, hr', hok, h⟩ := elementVC_sound hi hE hr hs h
        have hel' := hel
        simp only [element] at hel'
        split at hel'
        case h_2 => cases hel'
        rename_i l' elem vs hget
        split at hel'
        case isFalse => cases hel'
        rename_i hl
        rw [← hl.1] at hel
        simp only [exec, SFrame.den, hm, hx, hst, hget, hel]
        exact same (s := v :: s) hsame hr' hok h
      · exact h.elim

/-! ## Runs -/

theorem push_den (f : SFrame) (v : Option SVal) : (f.push v).den E = (f.den E).push (v.map (SVal.den E)) := by
  cases v <;> rfl
end

/-! ## Both sides of a branch at once (ADR-59) -/

theorem beyond_sound {x t y : Term} (h : x.beyond t = some y) : E.int t = E.int x + E.int y := by
  induction t generalizing y with
  | add u v ih =>
    simp only [Term.beyond] at h
    split at h
    · rename_i hx; cases h; subst hx; simp [Env.int]
    · simp only [Option.map_eq_some_iff] at h
      obtain ⟨z, hz, rfl⟩ := h
      rw [int_mkAdd, Env.int, ih hz]; omega
  | _ =>
    simp only [Term.beyond] at h
    split at h <;> cases h
    rename_i hx; subst hx; simp [Env.int]

open Classical in
theorem truthValue_sound {t p : Term} (h : t.truthValue = some p) : E.int t = if E.prop p then 1 else 0 := by
  unfold Term.truthValue at h
  split at h
  · split at h
    · rename_i hn; cases h; simp [Env.int, Env.prop, hn]
    · split at h
      · rename_i hn; cases h; simp [Env.int, Env.prop, hn]
      · cases h
  · cases h; simp only [Env.int]
  · cases h

open Classical in
@[simp] theorem int_mkIte (c a b : Term) : E.int (Term.mkIte c a b) = if E.prop c then E.int a else E.int b := by
  unfold Term.mkIte
  split
  · rename_i h; subst h; split <;> rfl
  split
  · rename_i p q hp hq
    rw [truthValue_sound hp, truthValue_sound hq]
    simp only [Env.int, prop_mkOr, prop_mkAnd, prop_mkNot]
    by_cases hc : E.prop c <;> simp [hc]
  split
  · rename_i h; have := beyond_sound (E := E) h; simp only [Env.int]; split <;> omega
  · rename_i h; have := beyond_sound (E := E) h; simp only [Env.int]; split <;> omega
  · split
    · split
      · rename_i h; subst h; simp only [Env.int]; split <;> rfl
      · simp only [Env.int]
    · simp only [Env.int]

theorem pick_sound {n : Nat} {c : Term} {a b v : SVal} (ha : E.prop c → a.Ok E n) (hb : ¬ E.prop c → b.Ok E n) (h : a.pick c b = some v) :
    (E.prop c → v.den E = a.den E) ∧ (¬ E.prop c → v.den E = b.den E) ∧ v.Ok E n := by
  unfold SVal.pick at h
  split at h
  · rename_i hab; subst hab; cases h
    exact ⟨fun _ => rfl, fun _ => rfl, Classical.byCases ha hb⟩
  split at h
  · cases h
    refine ⟨fun hc => by simp [SVal.den, hc], fun hc => by simp [SVal.den, hc], ?_⟩
    by_cases hc : E.prop c
    · simpa [SVal.Ok, hc] using ha hc
    · simpa [SVal.Ok, hc] using hb hc
  · cases h
    refine ⟨fun hc => by simp [SVal.den, hc], fun hc => by simp [SVal.den, hc], ?_⟩
    by_cases hc : E.prop c
    · simpa [SVal.Ok, hc] using ha hc
    · simpa [SVal.Ok, hc] using hb hc
  · cases h

theorem pickAll_sound {n : Nat} {c : Term} {as bs vs : List SVal} (ha : E.prop c → AllOk E n as) (hb : ¬ E.prop c → AllOk E n bs) (h : pickAll c as bs = some vs) :
    (E.prop c → vs.map (SVal.den E) = as.map (SVal.den E)) ∧ (¬ E.prop c → vs.map (SVal.den E) = bs.map (SVal.den E)) ∧ AllOk E n vs := by
  induction as generalizing bs vs with
  | nil => cases bs with
    | nil => cases h; exact ⟨fun _ => rfl, fun _ => rfl, fun _ h => by cases h⟩
    | cons => cases h
  | cons a as ih => cases bs with
    | nil => cases h
    | cons b bs =>
      simp only [pickAll] at h
      split at h
      · rename_i v us hv hus
        cases h
        obtain ⟨h1, h2, h3⟩ := pick_sound (fun hc => (ha hc).head) (fun hc => (hb hc).head) hv
        obtain ⟨h4, h5, h6⟩ := ih (fun hc => (ha hc).tail) (fun hc => (hb hc).tail) hus
        exact ⟨fun hc => by simp [h1 hc, h4 hc], fun hc => by simp [h2 hc, h5 hc], .cons h3 h6⟩
      · cases h

theorem easyBinop_eq {op : Cil.BinOp} {a b v : SVal} (h : easyBinop op a b = some v) (k : SVal → VC) : binopVC op a b k = k v := by
  unfold easyBinop at h
  split at h <;> first | (cases h; rfl) | cases h

/-- What `easy` says is what the model does. -/
theorem easy_sound {p : Program} {n : Nat} {f g : SFrame} (hf : f.Ok E n) (h : easy f = some g) (W : World) :
    step p (f.den E) W = .next (g.den E) W ∧ g.Ok E n ∧ g.method = f.method ∧ g.code = f.code := by
  obtain ⟨m, code, args, locals, stack, pc⟩ := f
  unfold easy at h
  split at h
  · cases h
  rename_i instr next hfetch
  have hstep : step p (SFrame.den E ⟨m, code, args, locals, stack, pc⟩) W = exec p (SFrame.den E ⟨m, code, args, locals, stack, pc⟩) W next instr := by
    simp only [step, SFrame.den]; simp only at hfetch; rw [hfetch]
  rw [hstep]
  obtain ⟨ha, hl, hs⟩ := hf
  simp only at h ha hl hs
  split at h
  · cases h; exact ⟨rfl, ⟨ha, hl, hs⟩, rfl, rfl⟩
  · rename_i i
    cases hv : args[i]? with
    | none => rw [hv] at h; cases h
    | some v =>
      rw [hv] at h; cases h
      exact ⟨by simp only [exec, SFrame.den, List.getElem?_map, hv, Option.map_some, List.map_cons], ⟨ha, hl, .cons (ha.get hv) hs⟩, rfl, rfl⟩
  · rename_i v; cases h
    exact ⟨by simp [exec, SFrame.den, SVal.den, Env.int], ⟨ha, hl, .cons (by simp only [SVal.Ok, Env.int]; exact in32_toInt v) hs⟩, rfl, rfl⟩
  · rename_i v; cases h
    exact ⟨by simp [exec, SFrame.den, SVal.den, Env.int], ⟨ha, hl, .cons (by simp only [SVal.Ok, Env.int]; exact in64_toInt v) hs⟩, rfl, rfl⟩
  · cases h; exact ⟨rfl, ⟨ha, hl, .cons hs.head hs⟩, rfl, rfl⟩
  · cases h; exact ⟨rfl, ⟨ha, hl, hs.tail⟩, rfl, rfl⟩
  · cases h; exact ⟨by simp [exec, SFrame.den, SVal.den, signExtend_ofInt hs.head], ⟨ha, hl, .cons (v := .i64 _) (In32.wide hs.head) hs.tail⟩, rfl, rfl⟩
  · cases h; exact ⟨rfl, ⟨ha, hl, hs⟩, rfl, rfl⟩
  · rename_i op b a s
    cases hv : easyBinop op a b with
    | none => rw [hv] at h; cases h
    | some v =>
      rw [hv] at h; cases h
      obtain ⟨u, h1, h2, h3⟩ := binop_sound (E := E) (k := fun u => if u = v then .done .tt else .fail) hs.tail.head hs.head (by rw [easyBinop_eq hv, ite_eq_left rfl]; trivial)
      split at h3
      · rename_i huv; subst huv
        exact ⟨by simp only [exec, SFrame.den, List.map_cons, h1], ⟨ha, hl, .cons h2 hs.tail.tail⟩, rfl, rfl⟩
      · exact h3.elim
  · cases h; exact ⟨rfl, ⟨ha, hl, hs⟩, rfl, rfl⟩
  · rename_i i
    cases hv : locals[i]? with
    | none => rw [hv] at h; cases h
    | some v =>
      rw [hv] at h; cases h
      exact ⟨by simp only [exec, SFrame.den, List.getElem?_map, hv, Option.map_some, List.map_cons], ⟨ha, hl, .cons (hl.get hv) hs⟩, rfl, rfl⟩
  · rename_i i v s
    split at h
    · rename_i k hk
      split at h
      · rename_i hok; cases h
        exact ⟨by simp only [exec, SFrame.den, hk, List.map_cons, accept_sound (E := E) hok trivial, ite_true, ← List.map_set], ⟨ha, hl.set hs.head, hs.tail⟩, rfl, rfl⟩
      · cases h
    · cases h
  · rename_i i v s
    split at h
    · rename_i k hk
      split at h
      · rename_i hok; cases h
        exact ⟨by simp only [exec, SFrame.den, hk, List.map_cons, accept_sound (E := E) hok trivial, ite_true, ← List.map_set], ⟨ha.set hs.head, hl, hs.tail⟩, rfl, rfl⟩
      · cases h
    · cases h
  · cases h

/-- The model comes from one frame to the other without a call. -/
inductive Steps (p : Program) : Frame → World → Frame → World → Prop where
  | refl {f W} : Steps p f W f W
  | next {f W f' W' g U} : step p f W = .next f' W' → Steps p f' W' g U → Steps p f W g U

theorem Steps.run {p : Program} {f g : Frame} {W U : World} (h : Steps p f W g U) : ∃ m, ∀ n, Program.run p (n + m) f W = Program.run p n g U := by
  induction h with
  | refl => exact ⟨0, fun _ => rfl⟩
  | next hs _ ih => obtain ⟨m, hm⟩ := ih; exact ⟨m + 1, fun n => by rw [← Nat.add_assoc]; simp only [Program.run, hs]; exact hm n⟩

theorem trail_sound {p : Program} {head : Nat → Bool} {n : Nat} (W : World) : ∀ (m : Nat) {f g : SFrame}, f.Ok E n → g ∈ trail head m f →
    Steps p (f.den E) W (g.den E) W ∧ g.Ok E n ∧ g.method = f.method ∧ g.code = f.code
  | 0, f, g, hf, hg => by
    simp only [trail, List.mem_singleton] at hg; subst hg
    exact ⟨.refl, hf, rfl, rfl⟩
  | m + 1, f, g, hf, hg => by
    simp only [trail, List.mem_cons] at hg
    rcases hg with rfl | hg
    · exact ⟨.refl, hf, rfl, rfl⟩
    split at hg
    · cases hg
    split at hg
    · rename_i f' he
      obtain ⟨h1, h2, h3, h4⟩ := easy_sound (p := p) hf he W
      obtain ⟨h5, h6, h7, h8⟩ := trail_sound W m h2 hg
      exact ⟨.next h1 h5, h6, h7.trans h3, h8.trans h4⟩
    · cases hg

theorem meet_sound {n : Nat} {c : Term} {as bs : List SFrame} {g : SFrame} (h : meet c as bs = some g)
    (hs : ∀ a ∈ as, ∀ b ∈ bs, a.method = b.method ∧ a.code = b.code) (ha : E.prop c → ∀ a ∈ as, a.Ok E n) (hb : ¬ E.prop c → ∀ b ∈ bs, b.Ok E n) :
    g.Ok E n ∧ (E.prop c → ∃ a ∈ as, g.den E = a.den E) ∧ (¬ E.prop c → ∃ b ∈ bs, g.den E = b.den E) := by
  unfold meet at h
  obtain ⟨a, haa, h⟩ := List.exists_of_findSome?_eq_some h
  cases hfind : bs.find? (·.pc == a.pc) with
  | none => rw [hfind] at h; cases h
  | some b =>
    rw [hfind] at h
    have hbb := List.mem_of_find?_eq_some hfind
    have hpc : b.pc = a.pc := by simpa using List.find?_some hfind
    simp only [Option.bind_some] at h
    split at h
    · rename_i args locals stack h1 h2 h3
      cases h
      obtain ⟨h1, h1', h1''⟩ := pickAll_sound (fun hc => (ha hc a haa).args) (fun hc => (hb hc b hbb).args) h1
      obtain ⟨h2, h2', h2''⟩ := pickAll_sound (fun hc => (ha hc a haa).locals) (fun hc => (hb hc b hbb).locals) h2
      obtain ⟨h3, h3', h3''⟩ := pickAll_sound (fun hc => (ha hc a haa).stack) (fun hc => (hb hc b hbb).stack) h3
      obtain ⟨hm, hc⟩ := hs a haa b hbb
      exact ⟨⟨h1'', h2'', h3''⟩, fun hc' => ⟨a, haa, by simp only [SFrame.den, h1 hc', h2 hc', h3 hc']⟩,
        fun hc' => ⟨b, hbb, by simp only [SFrame.den, h1' hc', h2' hc', h3' hc', hm, hc, hpc]⟩⟩
    · cases h

theorem fork_sound {p : Program} {n : Nat} {f : SFrame} {next : Nat} {instr : Instr} {c : Term} {yes no : Nat} {s : List SVal} (hf : f.Ok E n)
    (h : forkOf f next instr = some (c, yes, no, s)) (W : World) : AllOk E n s ∧
      (E.prop c → exec p (f.den E) W next instr = .next (SFrame.den E { f with pc := yes, stack := s }) W) ∧
      (¬ E.prop c → exec p (f.den E) W next instr = .next (SFrame.den E { f with pc := no, stack := s }) W) := by
  obtain ⟨m, code, args, locals, stack, pc⟩ := f
  have hs := hf.stack
  unfold forkOf at h
  split at h
  all_goals simp only at h hs
  · split at h
    · rename_i v s
      simp only [Option.map_eq_some_iff] at h
      obtain ⟨z, hz, h⟩ := h
      cases h
      obtain ⟨b, hb, hbz⟩ := zero_sound hs.head hz
      refine ⟨hs.tail, fun hc => ?_, fun hc => ?_⟩
      · obtain rfl : b = true := hbz.mpr hc
        simp only [exec, SFrame.den, List.map_cons, hb, ite_true]
      · obtain rfl : b = false := by cases b <;> simp_all
        simp [exec, SFrame.den, hb]
    · cases h
  · split at h
    · rename_i v s
      simp only [Option.map_eq_some_iff] at h
      obtain ⟨z, hz, h⟩ := h
      cases h
      obtain ⟨b, hb, hbz⟩ := zero_sound hs.head hz
      refine ⟨hs.tail, fun hc => ?_, fun hc => ?_⟩
      · obtain rfl : b = true := hbz.mpr hc
        simp only [exec, SFrame.den, List.map_cons, hb, ite_true]
      · obtain rfl : b = false := by cases b <;> simp_all
        simp [exec, SFrame.den, hb]
    · cases h
  · split at h
    · rename_i b a s
      simp only [Option.map_eq_some_iff] at h
      obtain ⟨z, hz, h⟩ := h
      cases h
      obtain ⟨b, hb, hbz⟩ := compare_sound hs.tail.head hs.head hz
      refine ⟨hs.tail.tail, fun hc => ?_, fun hc => ?_⟩
      · obtain rfl : b = true := hbz.mpr hc
        simp only [exec, SFrame.den, List.map_cons, hb, ite_true]
      · obtain rfl : b = false := by cases b <;> simp_all
        simp [exec, SFrame.den, hb]
    · cases h
  · split at h
    · rename_i b a s
      simp only [Option.map_eq_some_iff] at h
      obtain ⟨z, hz, h⟩ := h
      cases h
      obtain ⟨b, hb, hbz⟩ := compareUn_sound hs.tail.head hz
      refine ⟨hs.tail.tail, fun hc => ?_, fun hc => ?_⟩
      · obtain rfl : b = true := hbz.mpr hc
        simp only [exec, SFrame.den, List.map_cons, hb, ite_true]
      · obtain rfl : b = false := by cases b <;> simp_all
        simp [exec, SFrame.den, hb]
    · cases h
  · cases h

/-- The model takes one of the two sides, and either one leads to the frame in which they meet. -/
theorem fuse_sound {p : Program} {n : Nat} {head : Nat → Bool} {f g : SFrame} {w : SWorld} {next : Nat} {instr : Instr} (hf : f.Ok E n)
    (hfetch : fetch f.code.instrs f.pc = some (instr, next)) (h : fuse head f w next instr = some g) (W : World) :
    g.Ok E n ∧ Steps p (f.den E) W (g.den E) W := by
  have hstep : step p (f.den E) W = exec p (f.den E) W next instr := by simp only [step, SFrame.den, hfetch]
  unfold fuse at h
  split at h
  · cases h
  split at h
  case h_2 => cases h
  rename_i c yes no s hfork
  split at h
  · cases h
  obtain ⟨hs, h1, h2⟩ := fork_sound (p := p) hf hfork W
  have hy : SFrame.Ok E n { f with pc := yes, stack := s } := ⟨hf.args, hf.locals, hs⟩
  have hn : SFrame.Ok E n { f with pc := no, stack := s } := ⟨hf.args, hf.locals, hs⟩
  obtain ⟨h3, h4, h5⟩ := meet_sound (E := E) (n := n) h
    (fun a ha b hb => ⟨(trail_sound (p := p) W _ hy ha).2.2.1.trans (trail_sound (p := p) W _ hn hb).2.2.1.symm, (trail_sound (p := p) W _ hy ha).2.2.2.trans (trail_sound (p := p) W _ hn hb).2.2.2.symm⟩)
    (fun _ a ha => (trail_sound (p := p) W _ hy ha).2.1) (fun _ b hb => (trail_sound (p := p) W _ hn hb).2.1)
  refine ⟨h3, ?_⟩
  by_cases hc : E.prop c
  · obtain ⟨a, ha, h⟩ := h4 hc
    rw [h]; exact .next (hstep.trans (h1 hc)) (trail_sound W _ hy ha).1
  · obtain ⟨b, hb, h⟩ := h5 hc
    rw [h]; exact .next (hstep.trans (h2 hc)) (trail_sound W _ hn hb).1

open Classical in
theorem choice_sound {t c a b : Term} (h : t.choice = some (c, a, b)) : E.int t = if E.prop c then E.int a else E.int b := by
  induction t generalizing c a b with
  | ite c a b => cases h; simp only [Env.int]
  | flag p => cases h; simp only [Env.int]
  | add x y hx hy =>
    simp only [Term.choice] at h
    split at h
    · rename_i hc; cases h
      simp only [Env.int, hy hc, int_mkAdd]; split <;> rfl
    · rename_i hc; cases h
      simp only [Env.int, hx hc, int_mkAdd]; split <;> rfl
    · cases h
  | _ => cases h

theorem SVal.choice_sound {n : Nat} {v a b : SVal} {c : Term} (hv : v.Ok E n) (h : v.choice = some (c, a, b)) (yes : Bool) (hc : yes = true ↔ E.prop c) :
    (if yes then a else b).den E = v.den E ∧ (if yes then a else b).Ok E n := by
  unfold SVal.choice at h
  split at h
  · simp only [Option.map_eq_some_iff] at h
    obtain ⟨⟨c, a, b⟩, h, h'⟩ := h
    cases h'
    have := Program.choice_sound (E := E) h
    cases yes
    · have hc : ¬ E.prop c := fun h => by simp [h] at hc
      simp only [hc, ite_false] at this
      simp only [SVal.Ok, SVal.den, this, Bool.false_eq_true, ite_false] at hv ⊢; exact ⟨trivial, hv⟩
    · have hc : E.prop c := hc.mp rfl
      simp only [hc, ite_true] at this
      simp only [SVal.Ok, SVal.den, this, ite_true] at hv ⊢; exact ⟨trivial, hv⟩
  · simp only [Option.map_eq_some_iff] at h
    obtain ⟨⟨c, a, b⟩, h, h'⟩ := h
    cases h'
    have := Program.choice_sound (E := E) h
    cases yes
    · have hc : ¬ E.prop c := fun h => by simp [h] at hc
      simp only [hc, ite_false] at this
      simp only [SVal.Ok, SVal.den, this, Bool.false_eq_true, ite_false] at hv ⊢; exact ⟨trivial, hv⟩
    · have hc : E.prop c := hc.mp rfl
      simp only [hc, ite_true] at this
      simp only [SVal.Ok, SVal.den, this, ite_true] at hv ⊢; exact ⟨trivial, hv⟩
  · cases h

theorem apartVC_sound {at_ : Nat} : ∀ (n : Nat) {f : SFrame} {w : SWorld} {W : World} {k : SFrame → SWorld → VC}, Rep E w W → f.Ok E w.news.length →
    (apartVC at_ n f w k).holds E → ∃ f' w', w.Same w' ∧ Rep E w' W ∧ f'.Ok E w.news.length ∧ f'.den E = f.den E ∧ f'.pc = f.pc ∧ f'.code = f.code ∧ (k f' w').holds E
  | 0, f, w, W, k, hr, hf, h => ⟨f, w, .refl w, hr, hf, rfl, rfl, rfl, h⟩
  | n + 1, f, w, W, k, hr, hf, h => by
    have same (h : (k f w).holds E) : ∃ f' w', w.Same w' ∧ Rep E w' W ∧ f'.Ok E w.news.length ∧ f'.den E = f.den E ∧ f'.pc = f.pc ∧ f'.code = f.code ∧ (k f' w').holds E :=
      ⟨f, w, .refl w, hr, hf, rfl, rfl, rfl, h⟩
    simp only [apartVC] at h
    split at h
    case h_2 => exact same h
    rename_i v ht
    split at h
    case h_2 => exact same h
    rename_i c a b hc
    obtain ⟨yes, w', h1, h2, h3, h⟩ := branch_sound hr.path h
    obtain ⟨hv, hok⟩ := SVal.choice_sound (hf.stack.get ht) hc yes h3
    obtain ⟨f', w'', g1, g2, g3, g4, g5, g6, g7⟩ := apartVC_sound n (hr.same h1 h2) (f := { f with stack := f.stack.set at_ (if yes = true then a else b) })
      ⟨by rw [h1.news]; exact hf.args, by rw [h1.news]; exact hf.locals, by rw [h1.news]; exact hf.stack.set hok⟩ h
    refine ⟨f', w'', h1.trans g1, g2, by rw [← h1.news]; exact g3, g4.trans ?_, g5, g6, g7⟩
    have : (f.stack.set at_ (if yes = true then a else b)).map (SVal.den E) = f.stack.map (SVal.den E) := by
      rw [List.map_set, hv]
      apply List.ext_getElem?; intro i
      rw [List.getElem?_set]
      split
      · rename_i hi; subst hi
        obtain ⟨hlt, he⟩ := List.getElem?_eq_some_iff.mp ht
        simp [hlt, he]
      · rfl
    simp only [SFrame.den, this]

theorem constantVC_sound {instr : Instr} {f : SFrame} {w : SWorld} {W : World} {k : SFrame → SWorld → VC} (hr : Rep E w W) (hf : f.Ok E w.news.length)
    (h : (constantVC instr f w k).holds E) : ∃ f' w', w.Same w' ∧ Rep E w' W ∧ f'.Ok E w.news.length ∧ f'.den E = f.den E ∧ f'.pc = f.pc ∧ f'.code = f.code ∧ (k f' w').holds E := by
  unfold constantVC at h
  split at h
  · exact apartVC_sound _ hr hf h
  · exact ⟨f, w, .refl w, hr, hf, rfl, rfl, rfl, h⟩

theorem run_sound {p : Program} (fuel : Nat) : ∀ {E : Env}, p.image = E.image → E.world.Ok E.image → E.RuleOk p →
    ∀ {f : SFrame} {w : SWorld} {W : World} {k : Option SVal → SWorld → VC}, Rep E w W → f.Ok E w.news.length →
    (runVC E.params p fuel f w k).holds E →
    ∃ n v w' W', run p n (f.den E) W = .returned (v.map (SVal.den E)) W' ∧ Rep E w' W' ∧ OptOk E w'.news.length v ∧
      w.news.length ≤ w'.news.length ∧ (k v w').holds E := by
  induction fuel with
  | zero => intro E _ _ _ f w W k _ _ h; exact h.elim
  | succ fuel ih =>
    intro E hi hE hR f w W k hr hf h
    simp only [runVC, seek_eq] at h
    split at h
    · exact h.elim
    rename_i instr next hfetch
    split at h
    · rename_i g hg
      obtain ⟨hok, hreach⟩ := fuse_sound (p := p) hf hfetch hg W
      obtain ⟨n, v, w', W', h1, h2⟩ := ih hi hE hR hr hok h
      obtain ⟨m, hm⟩ := hreach.run
      exact ⟨n + m, v, w', W', by rw [hm]; exact h1, h2⟩
    obtain ⟨g, w1, hs1, hr1, hf1, hden, hpc, hcode, h⟩ := constantVC_sound hr hf h
    rw [← hpc, ← hcode] at hfetch
    rw [← hs1.news] at hf1 ⊢
    rw [← hden]
    clear hs1 hr hf hpc hcode hden
    revert g w1
    intro f hfetch w hr hf h
    have hstep : step p (f.den E) W = exec p (f.den E) W next instr := by simp only [step, SFrame.den, hfetch]
    have := exec_sound (m := f.method) (code := f.code) (pc := f.pc) hi hE hR instr
      (fun i junk _ _ _ _ hr hf h => by
        obtain ⟨n, v, w', W', h1, h2, h3, _, h5⟩ := ih (E := E.at i junk) hi hE (hR.at i junk) hr hf h
        exact ⟨n, v, w', W', h1, h2, h3, h5⟩) hr hf.args hf.locals hf.stack h
    generalize hs : exec p (f.den E) W next instr = s at this
    rw [hs] at hstep
    cases this with
    | next f' w' W' hr' hf' hn hk =>
      obtain ⟨n, v, w2, W2, h1, h2, h3, h4, h5⟩ := ih hi hE hR hr' hf' hk
      exact ⟨n + 1, v, w2, W2, by simp only [run, hstep]; exact h1, h2, h3, by omega, h5⟩
    | call c w' r made W' hr' hc hres hmade hn hk =>
      obtain ⟨n, v, w2, W2, h1, h2, h3, h4, h5⟩ : ∃ n v w2 W2, run p n (c.den E) W' = .returned (v.map (SVal.den E)) W2 ∧ Rep E w2 W2 ∧
          OptOk E w2.news.length v ∧ w'.news.length ≤ w2.news.length ∧ (runVC E.params p fuel (r.push (made.or v)) w2 k).holds E := by
        rcases joinVC_sound hr' (fun k h => ih hi hE hR hr' hc h) hk with hk | ⟨_, _, _, hk⟩ | h
        · exact ih hi hE hR hr' hc hk
        · exact hk.elim
        · exact h
      have hok : (r.push (made.or v)).Ok E w2.news.length := by
        have hr2 := hres.mono h4
        cases made with
        | some o => exact ⟨hr2.args, hr2.locals, AllOk.cons ((hmade o rfl).mono h4) hr2.stack⟩
        | none => cases v with
          | some o => exact ⟨hr2.args, hr2.locals, AllOk.cons (h3 o rfl) hr2.stack⟩
          | none => exact hr2
      obtain ⟨n', v', w3, W3, h1', h2', h3', h4', h5'⟩ := ih hi hE hR h2 hok h5
      refine ⟨n + n' + 1, v', w3, W3, ?_, h2', h3', by omega, h5'⟩
      simp only [run, hstep, run_more h1 n']
      rw [push_den] at h1'
      rw [Nat.add_comm]
      cases made <;> cases v <;> exact run_more h1' n
    | counted c r v w' _ W' hr' hok hn hc hk _ =>
      obtain ⟨n, hc⟩ := hc
      obtain ⟨n', v', w3, W3, h1', h2', h3', h4', h5'⟩ := ih hi hE hR hr' hok hk
      refine ⟨n + n' + 1, v', w3, W3, ?_, h2', h3', by omega, h5'⟩
      simp only [run, hstep, run_more hc n']
      rw [push_den] at h1'
      rw [Nat.add_comm]; exact run_more h1' n
    | all cs r v w' _ W' hr' hok hn hc hk _ =>
      obtain ⟨n, hc⟩ := hc
      obtain ⟨n', v', w3, W3, h1', h2', h3', h4', h5'⟩ := ih hi hE hR hr' hok hk
      refine ⟨n + n' + 1, v', w3, W3, ?_, h2', h3', by omega, h5'⟩
      simp only [run, hstep, runAll_more (fun _ _ _ _ h => run_more h n') _ _ _ _ hc]
      rw [push_den] at h1'
      rw [Nat.add_comm]; exact run_more h1' n
    | done v w' W' hr' hv hn hk => exact ⟨1, v, w', W', by simp only [run, hstep, Frame.handle], hr', hv, hn, hk⟩

end Selvage.Program
