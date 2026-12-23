import Selvage.Program.Sound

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

def OptOk (E : Env) (n : Nat) (v : Option SVal) : Prop := ∀ u, v = some u → u.Ok E n

theorem AllOk.cons {n : Nat} {v : SVal} {vs : List SVal} (h : v.Ok E n) (hs : AllOk E n vs) : AllOk E n (v :: vs) := by
  intro u hu; rcases List.mem_cons.mp hu with rfl | hu
  · exact h
  · exact hs u hu
theorem AllOk.head {n : Nat} {v : SVal} {vs : List SVal} (h : AllOk E n (v :: vs)) : v.Ok E n := h v (List.mem_cons_self ..)
theorem AllOk.tail {n : Nat} {v : SVal} {vs : List SVal} (h : AllOk E n (v :: vs)) : AllOk E n vs :=
  fun u hu => h u (List.mem_cons_of_mem _ hu)
theorem AllOk.get {n i : Nat} {v : SVal} {vs : List SVal} (h : AllOk E n vs) (hi : vs[i]? = some v) : v.Ok E n :=
  h v (List.mem_of_getElem? hi)
theorem AllOk.set {n i : Nat} {v : SVal} {vs : List SVal} (h : AllOk E n vs) (hv : v.Ok E n) : AllOk E n (vs.set i v) := by
  intro u hu; rcases List.mem_or_eq_of_mem_set hu with hu | rfl
  · exact h u hu
  · exact hv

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
        apply List.map_congr_left; intro k _; exact (den_szero k).symm
      · exact ⟨ha, by intro v hv; obtain ⟨k, _, rfl⟩ := List.mem_map.mp hv; exact ok_szero k n, by intro v hv; cases hv⟩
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
        simp only [SVal.Ok, Env.Knows, locClass, hl]; exact ⟨href, by intro k h; cases h⟩
      · cases t with
        | none => simp at hb; simp [← hb]
        | some o => simp at hb; simp [← hb, SVal.den, hl]
    · cases h
  · cases h

/-! ## Arrays -/

theorem items_eq {a : Nat} {k : Kind} {vs : List Value} {r : Option Nat} (hr : r = some a) (h : E.world.heap[a]? = some (.array k vs)) :
    E.items r = vs := by subst hr; simp only [Env.items, h]

/-- An entry is what its type says. -/
theorem itemValue_sound (hE : E.world.Ok E.image) {l : Loc} {a : Nat} {k : Kind} {vs : List Value} {v : SVal} {known : Term}
    (hl : E.loc l = some a) (hk : locElem E.image E.params l = some k) (ha : E.world.heap[a]? = some (.array k vs))
    (hi : E.index < vs.length) (h : itemValue l k = some (v, known)) :
    vs[E.index]? = some (v.den E) ∧ (∀ n, v.Ok E n) ∧ E.prop known := by
  have hget : vs[E.index]? = some vs[E.index] := List.getElem?_eq_getElem hi
  have hkind := (hE.arrays a k vs ha).2 _ (List.getElem_mem hi)
  have hit : (E.items (E.loc l))[E.index]? = some vs[E.index] := by rw [items_eq hl ha, hget]
  generalize vs[E.index] = x at hget hkind hit
  cases k <;> simp only [itemValue, Option.some.injEq, Prod.mk.injEq, reduceCtorEq] at h <;> obtain ⟨rfl, rfl⟩ := h
  · obtain ⟨b, rfl⟩ := hkind
    have hr : E.int (.item l) = b.toInt := by simp only [Env.int, hit, Option.map_some, Option.getD_some, Value.int]
    have hr' : In32 (E.int (.item l)) := by rw [hr]; exact in32_toInt b
    exact ⟨by rw [hget, den_i32 hr], fun _ => hr', by simpa using hr'⟩
  · obtain ⟨b, rfl⟩ := hkind
    have hr : E.int (.item l) = b.toInt := by simp only [Env.int, hit, Option.map_some, Option.getD_some, Value.int]
    have hr' : In64 (E.int (.item l)) := by rw [hr]; exact in64_toInt b
    exact ⟨by rw [hget, den_i64 hr], fun _ => hr', by simpa using hr'⟩
  · obtain ⟨r, rfl, href⟩ := hkind
    have hloc : E.loc (.item l) = r := by simp only [Env.loc, hit, Option.map_some, Value.address, Option.join_some]
    refine ⟨by rw [hget]; simp only [SVal.den, hloc], fun _ => ⟨?_, ?_⟩, ?_⟩
    · simp only [locClass, hk, hloc]; exact href
    · intro k h; cases h
    · simp only [Env.prop, Env.int, hloc]; cases r <;> simp [number] <;> omega

theorem elementVC_sound {p : Program} (hi : p.image = E.image) (hE : E.world.Ok E.image) {k : Kind} {stack : List SVal} {w : SWorld}
    {W : World} {goOn : SVal → List SVal → SWorld → VC} (hr : Rep E w W) (hs : AllOk E w.news.length stack)
    (h : (elementVC E.params p k stack w goOn).holds E) :
    ∃ b a v s w', stack.map (SVal.den E) = .num (.i32 b) :: .ref (some a) :: s.map (SVal.den E) ∧
      element W.heap k a b = some (some (v.den E)) ∧ w.Same w' ∧ Rep E w' W ∧ AllOk E w.news.length (v :: s) ∧ (goOn v s w').holds E := by
  unfold elementVC at h
  split at h
  · rename_i l s
    split at h
    · rename_i e he
      split at h
      · rename_i v known hv
        split at h
        · rename_i hacc
          obtain ⟨a, w', ha, hsame, hr', h⟩ := nonNull_sound hr h
          have hl : E.loc l = some a := by simpa [SVal.den] using ha
          obtain ⟨hlt, h⟩ := h
          rw [hi] at he
          obtain ⟨vs, hvs⟩ := hs.tail.head.2 e he a hl
          have hlt' : E.index < vs.length := by
            simp only [Env.prop, Env.int, items_eq hl hvs] at hlt; omega
          obtain ⟨hget, hok, hknown⟩ := itemValue_sound hE hl he hvs hlt' hv
          have hmax := (hE.arrays a e vs hvs).1
          have hb : (BitVec.ofInt 32 (E.int .index)).toNat = E.index := by
            simp only [Env.int]; rw [BitVec.toNat_ofInt]; omega
          refine ⟨BitVec.ofInt 32 (E.int .index), a, v, s, w', by simp only [List.map_cons, SVal.den, hl], ?_, hsame, hr', AllOk.cons (hok _) hs.tail.tail, h hlt hknown⟩
          simp only [element, hr'.arrays a e vs hvs, hb, hget, accept_sound hacc (by simp [Env.prop] : E.prop .tt), ite_true]
        · exact h.elim
      · exact h.elim
    · exact h.elim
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

/-! ## Instructions -/

/-- What one instruction does, and what is then left to show. -/
inductive Outcome (E : Env) (n : Nat) (goOn : SFrame → SWorld → VC) (call : SFrame → SWorld → SFrame → Option SVal → VC)
    (ret : Option SVal → SWorld → VC) : Step → Prop where
  | next (f : SFrame) (w : SWorld) (W : World) : Rep E w W → f.Ok E w.news.length → n ≤ w.news.length → (goOn f w).holds E →
      Outcome E n goOn call ret (.next (f.den E) W)
  | call (c : SFrame) (w : SWorld) (r : SFrame) (made : Option SVal) (W : World) : Rep E w W → c.Ok E w.news.length →
      r.Ok E w.news.length → OptOk E w.news.length made → n ≤ w.news.length → (call c w r made).holds E →
      Outcome E n goOn call ret (.call (c.den E) W (r.den E) (made.map (SVal.den E)))
  | done (v : Option SVal) (w : SWorld) (W : World) : Rep E w W → OptOk E w.news.length v → n ≤ w.news.length →
      (ret v w).holds E → Outcome E n goOn call ret (.done (.returned (v.map (SVal.den E)) W))

theorem signExtend_ofInt {n : Int} (h : In32 n) : (BitVec.ofInt 32 n).signExtend 64 = BitVec.ofInt 64 n := by
  rw [BitVec.signExtend, toInt_ofInt32 h]
theorem truncate_ofInt (n : Int) : (BitVec.ofInt 64 n).truncate 32 = BitVec.ofInt 32 n := by
  apply BitVec.eq_of_toNat_eq
  have h1 := toNat_ofInt64 n
  have h2 := toNat_ofInt32 n
  rw [BitVec.toNat_setWidth]; omega
theorem In32.wide {n : Int} (h : In32 n) : In64 n := by unfold In32 at h; unfold In64; omega

section
variable {p : Program} (hi : p.image = E.image) (hE : E.world.Ok E.image) {w : SWorld} {W : World} {next : Nat}
  {goOn : SFrame → SWorld → VC} {call : SFrame → SWorld → SFrame → Option SVal → VC} {ret : Option SVal → SWorld → VC}
  {m : Method} {code : Code} {args locals stack : List SVal} {pc : Nat}

include hi hE in
theorem core_sound (i : Cil.Instr) (hr : Rep E w W) (ha : AllOk E w.news.length args) (hl : AllOk E w.news.length locals)
    (hs : AllOk E w.news.length stack)
    (h : (execVC E.params p ⟨m, code, args, locals, stack, pc⟩ w next (.core i) goOn call ret).holds E) :
    Outcome E w.news.length goOn call ret (exec p (SFrame.den E ⟨m, code, args, locals, stack, pc⟩) W next (.core i)) := by
  have _ := hi; have _ := hE
  have same {w' : SWorld} {s : List SVal} {q : Nat} (hsame : w.Same w') (hr' : Rep E w' W) (hs' : AllOk E w.news.length s)
      (hk : (goOn ⟨m, code, args, locals, s, q⟩ w').holds E) :
      Outcome E w.news.length goOn call ret (.next (SFrame.den E ⟨m, code, args, locals, s, q⟩) W) :=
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

include hi hE in
theorem exec_sound (instr : Instr) (hr : Rep E w W) (ha : AllOk E w.news.length args) (hl : AllOk E w.news.length locals)
    (hs : AllOk E w.news.length stack)
    (h : (execVC E.params p ⟨m, code, args, locals, stack, pc⟩ w next instr goOn call ret).holds E) :
    Outcome E w.news.length goOn call ret (exec p (SFrame.den E ⟨m, code, args, locals, stack, pc⟩) W next instr) := by
  have same {w' : SWorld} {s : List SVal} {q : Nat} (hsame : w.Same w') (hr' : Rep E w' W) (hs' : AllOk E w.news.length s)
      (hk : (goOn ⟨m, code, args, locals, s, q⟩ w').holds E) :
      Outcome E w.news.length goOn call ret (.next (SFrame.den E ⟨m, code, args, locals, s, q⟩) W) :=
    .next _ w' W hr' (by rw [hsame.news]; exact ⟨ha, hl, hs'⟩) (by rw [hsame.news]; exact Nat.le_refl _) hk
  have go {s : List SVal} {q : Nat} (hs' : AllOk E w.news.length s) (hk : (goOn ⟨m, code, args, locals, s, q⟩ w).holds E) :=
    same (.refl w) hr hs' hk
  have enters {w' : SWorld} {W' : World} {t : Nat} {as rest : List SVal} {made : Option SVal} (hr' : Rep E w' W')
      (hn : w.news.length ≤ w'.news.length) (has : AllOk E w'.news.length as) (hrest : AllOk E w.news.length rest)
      (hmade : OptOk E w'.news.length made)
      (hk : (enterVC p t as fun callee => call callee w' ⟨m, code, args, locals, rest, next⟩ made).holds E) :
      Outcome E w.news.length goOn call ret (match enter p t (as.map (SVal.den E)) with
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
  | ldstr => exact h.elim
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
        obtain ⟨vs, hvs⟩ := hs.head.2 k hk a hl
        have hmax := (hE.arrays a k vs hvs).1
        have hlen : E.int (.len l) = vs.length := by simp only [Env.int, items_eq hl hvs]
        have hok : (SVal.size (.len l)).Ok E w.news.length := by simp only [SVal.Ok, hlen]; omega
        simp only [exec, SFrame.den, List.map_cons, ha, hr'.arrays a k vs hvs]
        have := same (s := .size (.len l) :: s) (q := next) hsame hr' (AllOk.cons hok hs.tail)
          (h (by simp only [lengthTerm, Env.prop, hlen]; simp only [Env.int]; omega))
        simp only [SFrame.den, List.map_cons, SVal.den, hlen, Int.toNat_natCast] at this; exact this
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
          simp only [SVal.Ok, Env.Knows, locClass, hst', hloc]
          refine ⟨?_, by intro k h; cases h⟩
          intro a har; obtain ⟨t, ht, _⟩ := h2 a har; exact ⟨_, ht, trivial⟩) hs) h
        simpa only [SFrame.den, List.map_cons, SVal.den, hloc, h1] using this
      · rename_i c hv
        rw [hv]
        obtain ⟨a, h1, h2⟩ := hE.statics t _ hst'
        have hloc : E.loc (.static t) = some a := by simp [Env.loc, h1, Value.address]
        have hnn : ¬ E.prop (isNull (.static t)) := by rw [isNull_iff, hloc]; simp
        have hw' : w.Same { w with path := (isNull (.static t), false) :: w.path } := ⟨rfl, rfl, rfl⟩
        have := same hw' (hr.same hw' (learn_sound.entry hr.path (by simp [hnn])))
          (AllOk.cons (v := .loc (.static t)) (by simp only [SVal.Ok, Env.Knows, locClass, hst', hloc]; exact ⟨h2, by intro k h; cases h⟩) hs) (h hnn)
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
            have := Outcome.next (n := w.news.length) (call := call) (ret := ret) ⟨m, code, args, locals, .new w.news.length :: s, next⟩ _ _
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
            have := Outcome.next (n := w.news.length) (call := call) (ret := ret) ⟨m, code, args, locals, .new w'.news.length :: s, next⟩ _ _
              (hr'.new (o := .delegate target m') (O := .delegate (some b) m') (by simp [SObj.Rep, hb, Value.address])
                ⟨by rw [hn]; exact hs.tail.head, fun l hl => by subst hl; simp only [SVal.den, Value.ref.injEq] at hb; simp [hb]⟩)
              ⟨ha.mono (by simp [hn]), hl.mono (by simp [hn]), AllOk.cons (v := .new w'.news.length) (by simp [SVal.Ok]) (hs.tail.tail.mono (by simp [hn]))⟩ (by simp [hn]) h
            simpa only [SFrame.den, List.map_cons, hd] using this
          · exact h.elim
      · exact h.elim
  | call t =>
    simp only [execVC] at h
    split at h
    · rename_i m' hm
      split at h
      · rename_i as rest hpop
        obtain ⟨h1, h2, h3⟩ := spop_sound hs hpop
        simp only [exec, SFrame.den, hm, h1]
        exact enters (made := none) hr (Nat.le_refl _) h2 h3 (by intro u hu; cases hu) h
      · exact h.elim
    · rename_i hm
      split at h
      all_goals first
        | exact h.elim
        | (rename_i hx; simp only [exec, SFrame.den, hm, hx, List.map_cons, SVal.den]; exact go hs.tail h)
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
      · exact h.elim

/-! ## Runs -/

theorem push_den (f : SFrame) (v : Option SVal) : (f.push v).den E = (f.den E).push (v.map (SVal.den E)) := by
  cases v <;> rfl

include hi hE in
theorem run_sound (fuel : Nat) {f : SFrame} {w : SWorld} {W : World} {k : Option SVal → SWorld → VC} (hr : Rep E w W)
    (hf : f.Ok E w.news.length) (h : (runVC E.params p fuel f w k).holds E) :
    ∃ v w' W', run p fuel (f.den E) W = .returned (v.map (SVal.den E)) W' ∧ Rep E w' W' ∧ OptOk E w'.news.length v ∧
      w.news.length ≤ w'.news.length ∧ (k v w').holds E := by
  induction fuel generalizing f w W k with
  | zero => exact h.elim
  | succ fuel ih =>
    simp only [runVC] at h
    split at h
    · exact h.elim
    rename_i instr next hfetch
    have hstep : step p (f.den E) W = exec p (f.den E) W next instr := by simp only [step, SFrame.den, hfetch]
    have := exec_sound (m := f.method) (code := f.code) (pc := f.pc) hi hE instr hr hf.args hf.locals hf.stack h
    simp only [run, hstep]
    generalize exec p (f.den E) W next instr = s at this
    cases this with
    | next f' w' W' hr' hf' hn hk =>
      obtain ⟨v, w2, W2, h1, h2, h3, h4, h5⟩ := ih hr' hf' hk
      exact ⟨v, w2, W2, h1, h2, h3, by omega, h5⟩
    | call c w' r made W' hr' hc hres hmade hn hk =>
      obtain ⟨v, w2, W2, h1, h2, h3, h4, h5⟩ := ih hr' hc hk
      have hok : (r.push (made.or v)).Ok E w2.news.length := by
        have hr2 := hres.mono h4
        cases made with
        | some o => exact ⟨hr2.args, hr2.locals, AllOk.cons ((hmade o rfl).mono h4) hr2.stack⟩
        | none => cases v with
          | some o => exact ⟨hr2.args, hr2.locals, AllOk.cons (h3 o rfl) hr2.stack⟩
          | none => exact hr2
      obtain ⟨v', w3, W3, h1', h2', h3', h4', h5'⟩ := ih h2 hok h5
      refine ⟨v', w3, W3, ?_, h2', h3', by omega, h5'⟩
      simp only [h1]
      rw [push_den] at h1'
      cases made <;> cases v <;> exact h1'
    | done v w' W' hr' hv hn hk => exact ⟨v, w', W', rfl, hr', hv, hn, hk⟩
end

end Selvage.Program
