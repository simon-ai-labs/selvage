import Selvage.Program.Values
import Selvage.Program.Common

/-!
# Soundness of the symbolic execution (ADR-05)

`conditions_sound`: if the conditions of a rule hold for every start, the program satisfies the rule. The relation
`Rep` says which heap a symbolic world stands for. Proven, not trusted.
-/

namespace Selvage.Program
open Selvage

variable {E : Env}

/-- What the stores made of the value `v` of this field. -/
noncomputable def applyWrites (E : Env) (a f : Nat) (v : Value) : List (Loc × Nat × SVal) → Value
  | [] => v
  | (l, f', u) :: rest => if f' = f ∧ E.loc l = some a then u.den E else applyWrites E a f v rest

def SObj.Rep (E : Env) (i : Image) : SObj → Obj → Prop
  | .inst c fields, o => ∃ values, o = .inst (some c.token) c.bases values ∧
      ∀ f fd, i.field f = some fd → values f = ((assoc fields f).getD (szero fd.kind)).den E
  | .delegate t m, o => o = .delegate (t.den E).address m
  | .comparer t m, o => o = .comparer (t.den E).address m
  | .items b elem vs, o => o = .items b elem (vs.map (SVal.den E))
  | .grown elem length front, o => ∃ vs, o = .items true elem vs ∧ (vs.length : Int) = E.int length ∧ vs.length ≤ 0x7FFFFFC7 ∧
      ∀ j v, front[j]? = some v → j < vs.length → vs[j]? = some (v.den E)

def SObj.Ok (E : Env) (n : Nat) : SObj → Prop
  | .inst _ fields => ∀ e ∈ fields, e.2.Ok E n
  | .delegate t _ | .comparer t _ => t.Ok E n ∧ ∀ l, t = .loc l → E.loc l ≠ none
  | .items _ _ vs => vs.length ≤ 0x7FFFFFC7 ∧ ∀ v ∈ vs, v.Ok E n
  | .grown _ _ front => ∀ v ∈ front, v.Ok E n

structure Rep (E : Env) (w : SWorld) (W : World) : Prop where
  size : W.heap.length = E.world.heap.length + w.news.length
  old : ∀ (a : Nat) (exact : Option Nat) (types : List Nat) (values : Nat → Value),
    E.world.heap[a]? = some (Obj.inst exact types values) →
    ∃ values', W.heap[a]? = some (Obj.inst exact types values') ∧ ∀ f, values' f = applyWrites E a f (values f) w.writes
  delegates : ∀ (a : Nat) (t : Option Nat) (m : Nat), E.world.heap[a]? = some (Obj.delegate t m) → W.heap[a]? = some (Obj.delegate t m)
  arrays : ∀ (a : Nat) (b : Bool) (k : Kind) (vs : List Value), E.world.heap[a]? = some (Obj.items b k vs) → W.heap[a]? = some (Obj.items b k vs)
  iterators : ∀ (a : Nat) (xs : Nat), E.world.heap[a]? = some (Obj.reverseIterator xs) → W.heap[a]? = some (Obj.reverseIterator xs)
  comparers : ∀ (a : Nat) (t : Option Nat) (m : Nat), E.world.heap[a]? = some (Obj.comparer t m) → W.heap[a]? = some (Obj.comparer t m)
  news : ∀ (n : Nat) (o : SObj), w.news[n]? = some o → ∃ O, W.heap[E.world.heap.length + n]? = some O ∧ o.Rep E E.image O
  statics : ∀ t, W.statics t = match assoc w.statics t with | some v => v.den E | none => E.world.statics t
  newsOk : ∀ o ∈ w.news, o.Ok E w.news.length
  writesOk : ∀ e ∈ w.writes, e.2.2.Ok E w.news.length
  staticsOk : ∀ e ∈ w.statics, e.2.Ok E w.news.length
  path : PathOk E w.path
  rule : ∀ r, w.rule = some r → E.rule = some r
  texts : W.texts = E.world.texts

/-- The world is the same up to what is known about the path. -/
structure SWorld.Same (w w' : SWorld) : Prop where
  news : w'.news = w.news
  writes : w'.writes = w.writes
  statics : w'.statics = w.statics
  rule : w'.rule = w.rule

theorem SWorld.Same.refl (w : SWorld) : w.Same w := ⟨rfl, rfl, rfl, rfl⟩
theorem SWorld.Same.trans {a b c : SWorld} (h : a.Same b) (h' : b.Same c) : a.Same c :=
  ⟨h'.news.trans h.news, h'.writes.trans h.writes, h'.statics.trans h.statics, h'.rule.trans h.rule⟩

theorem Rep.again {w w' : SWorld} {W : World} (h : Rep E w W) (hn : w'.news = w.news) (hw : w'.writes = w.writes) (ht : w'.statics = w.statics)
    (hp : PathOk E w'.path) (hu : ∀ r, w'.rule = some r → E.rule = some r) : Rep E w' W where
  size := by rw [hn]; exact h.size
  old := by rw [hw]; exact h.old
  delegates := h.delegates
  arrays := h.arrays
  iterators := h.iterators
  comparers := h.comparers
  news := by rw [hn]; exact h.news
  statics := by rw [ht]; exact h.statics
  newsOk := by rw [hn]; exact h.newsOk
  writesOk := by rw [hn, hw]; exact h.writesOk
  staticsOk := by rw [hn, ht]; exact h.staticsOk
  path := hp
  rule := hu
  texts := h.texts

theorem Rep.same {w w' : SWorld} {W : World} (h : Rep E w W) (hs : w.Same w') (hp : PathOk E w'.path) : Rep E w' W :=
  h.again hs.news hs.writes hs.statics hp (by rw [hs.rule]; exact h.rule)

theorem branch_sound {p : Term} {w : SWorld} {k : Bool → SWorld → VC} (hw : PathOk E w.path) (h : (branch p w k).holds E) :
    ∃ b w', w.Same w' ∧ PathOk E w'.path ∧ (b = true ↔ E.prop p) ∧ (k b w').holds E := by
  unfold branch at h
  split at h
  · exact ⟨true, w, .refl w, hw, by simp [Env.prop], h⟩
  · exact ⟨false, w, .refl w, hw, by simp [Env.prop], h⟩
  · rename_i q
    split at h
    · rename_i b hb
      have := verdict_sound hw hb
      exact ⟨!b, w, .refl w, hw, by simp only [Env.prop, ← this]; cases b <;> simp, h⟩
    · by_cases hq : E.prop q
      · exact ⟨false, { w with path := learn w.path q true }, ⟨rfl, rfl, rfl, rfl⟩, learn_sound hw (by simp [hq]), by simp [Env.prop, hq], h.1 hq⟩
      · exact ⟨true, { w with path := learn w.path q false }, ⟨rfl, rfl, rfl, rfl⟩, learn_sound hw (by simp [hq]), by simp [Env.prop, hq], h.2 hq⟩
  · split at h
    · rename_i b hb
      exact ⟨b, w, .refl w, hw, verdict_sound hw hb, h⟩
    · by_cases hq : E.prop p
      · exact ⟨true, { w with path := learn w.path p true }, ⟨rfl, rfl, rfl, rfl⟩, learn_sound hw (by simp [hq]), by simp [hq], h.1 hq⟩
      · exact ⟨false, { w with path := learn w.path p false }, ⟨rfl, rfl, rfl, rfl⟩, learn_sound hw (by simp [hq]), by simp [hq], h.2 hq⟩

/-! ## Reading -/

theorem field_mem {i : Image} {f : Nat} {fd : Field} (h : i.field f = some fd) : fd ∈ i.fields ∧ fd.token = f := by
  unfold Image.field at h
  exact ⟨List.mem_of_find?_eq_some h, by simpa using List.find?_some h⟩

theorem congruence_holds {reads : List (Loc × Nat)} {l : Loc} {f : Nat} {x : Loc → Term}
    (hx : ∀ l', E.loc l = E.loc l' → E.int (x l) = E.int (x l')) : E.prop (congruence reads l f x) := by
  induction reads with
  | nil => simp [congruence, Env.prop]
  | cons e rest ih =>
    obtain ⟨l', f'⟩ := e
    simp only [congruence]
    split
    · simp only [prop_mkAnd, prop_mkOr, prop_mkNot, Env.prop, Env.int, number_inj]
      refine ⟨?_, ih⟩
      by_cases h : E.loc l = E.loc l'
      · exact .inr (hx l' h)
      · exact .inl h
    · exact ih

theorem slot_eq {l : Loc} {a : Nat} {exact : Option Nat} {types : List Nat} {values : Nat → Value} (hl : E.loc l = some a)
    (ho : E.world.heap[a]? = some (.inst exact types values)) {f : Nat} {fd : Field} (hf : E.image.field f = some fd) :
    E.slot (E.loc l) f = values f := by
  simp [Env.slot, hl, ho, hf]

theorem ofClass_iff {l : Loc} {a cls : Nat} {exact : Option Nat} {types : List Nat} {values : Nat → Value} (hl : E.loc l = some a)
    (ho : E.world.heap[a]? = some (.inst exact types values)) (hf : (E.image.field cls).isNone = true) :
    E.prop (ofClass l cls) ↔ types.contains cls = true := by
  have hf' : (E.image.field cls).isSome = false := by cases h : E.image.field cls <;> simp_all
  simp only [ofClass, Env.prop, Env.int, Env.slot, hl, ho, hf', Bool.false_eq_true, ite_false]
  cases types.contains cls <;> simp [Value.int]

theorem VC.holds.first {w : SWorld} {l : Loc} {f : Nat} {p : Term} {rest : VC} (h : (firstRead w l f p rest).holds E) (hp : E.prop p) : rest.holds E := by
  unfold firstRead at h
  split at h
  · exact h
  · exact h hp

/-- Reads a value from before the call: a field, or an entry of an array. -/
theorem readBase_slot {l : Loc} {f : Nat} {fd : Field} {value : Value} {w : SWorld} {k : SVal → SWorld → VC} (ht : fd.token = f)
    (hs : E.slot (E.loc l) f = value) (hk : HasKind E.image E.world.heap fd.kind value)
    (hn : ∀ r, value = .ref r → E.loc (.field l f) = r → E.Knows (.field l f)) (h : (readBase l fd w k).holds E) :
    ∃ v w', w.Same w' ∧ (PathOk E w.path → PathOk E w'.path) ∧ v.den E = value ∧ (∀ n, v.Ok E n) ∧ (k v w').holds E := by
  unfold readBase at h
  simp only [ht] at h
  generalize hw' : (if w.reads.contains (l, f) = true then w else { w with reads := (l, f) :: w.reads }) = w' at h
  have same : w.Same w' ∧ (PathOk E w.path → PathOk E w'.path) := by
    subst hw'; split
    · exact ⟨.refl w, id⟩
    · exact ⟨⟨rfl, rfl, rfl, rfl⟩, id⟩
  have typed {p : Term} (ht : E.prop p) :
      let w' := if w.reads.contains (l, f) = true then w else { w with reads := (l, f) :: w.reads, path := learn w.path p true }
      w.Same w' ∧ (PathOk E w.path → PathOk E w'.path) := by
    dsimp only; split
    · exact ⟨.refl w, id⟩
    · exact ⟨⟨rfl, rfl, rfl, rfl⟩, fun hp => learn_sound hp (by simpa using ht)⟩
  have cong1 : E.prop (congruence w.reads l f (.field · f)) :=
    congruence_holds fun l' e => by simp only [Env.int, e]
  have cong2 : E.prop (congruence w.reads l f (fun l => .addr (.field l f))) :=
    congruence_holds fun l' e => by simp only [Env.int, Env.loc, e]
  split at h
  · rename_i hkind; rw [hkind] at hk; simp only [HasKind] at hk
    have hr : E.int (.field l f) = 0 ∨ E.int (.field l f) = 1 := by
      simp only [Env.int, hs]; rcases hk with hk | hk <;> simp [hk, Value.int]
    refine ⟨_, w', same.1, same.2, ?_, ?_, (h.first cong1).first ?_⟩
    · simp only [SVal.den, Env.int, Env.prop, hs]
      rcases hk with hk | hk <;> rw [hk] <;> simp [Value.int]
    · intro n; simp only [SVal.Ok, Env.int]; split <;> simp [In32]
    · have e0 : E.int (.lit 0) = 0 := by simp [Env.int]
      have e1 : E.int (.lit 1) = 1 := by simp [Env.int]
      simp only [Env.prop, e0, e1]; omega
  · rename_i hkind; rw [hkind] at hk; obtain ⟨b, hb⟩ := hk
    have hr : E.int (.field l f) = b.toInt := by simp only [Env.int, hs, hb, Value.int]
    have hr' : In32 (E.int (.field l f)) := by rw [hr]; exact in32_toInt b
    have ht := (prop_fits32 E _).mpr hr'
    exact ⟨.i32 (.field l f), _, (typed ht).1, (typed ht).2, by rw [den_i32 hr, hb], fun _ => hr', (h.first cong1).first ht⟩
  · rename_i hkind; rw [hkind] at hk; obtain ⟨b, hb⟩ := hk
    have hr : E.int (.field l f) = b.toInt := by simp only [Env.int, hs, hb, Value.int]
    have hr' : In64 (E.int (.field l f)) := by rw [hr]; exact in64_toInt b
    have ht := (prop_fits64 E _).mpr hr'
    exact ⟨.i64 (.field l f), _, (typed ht).1, (typed ht).2, by rw [den_i64 hr, hb], fun _ => hr', (h.first cong1).first ht⟩
  · rename_i t hkind; rw [hkind] at hk; obtain ⟨b, hb, hw, hlo, hhi⟩ := hk
    have hr : E.int (.field l f) = signed b := by simp only [Env.int, hs, hb]; cases b <;> rfl
    have ht : E.prop (Term.between (.field l f) t.slot) := by rw [prop_between, hr]; exact ⟨hlo, hhi⟩
    have h := (h.first cong1).first ht
    cases b with
    | i32 b =>
      have hw : t.wide = false := hw.symm
      simp only [hw, Bool.false_eq_true, ite_false] at h
      exact ⟨.i32 (.field l f), _, (typed ht).1, (typed ht).2, by rw [den_i32 hr, hb], fun _ => by simp only [SVal.Ok, hr]; exact in32_toInt b, h⟩
    | i64 b =>
      have hw : t.wide = true := hw.symm
      simp only [hw, ite_true] at h
      exact ⟨.i64 (.field l f), _, (typed ht).1, (typed ht).2, by rw [den_i64 hr, hb], fun _ => by simp only [SVal.Ok, hr]; exact in64_toInt b, h⟩
  · rename_i c hkind; rw [hkind] at hk; obtain ⟨r, hr, href⟩ := hk
    have hloc : E.loc (.field l f) = r := by simp only [Env.loc, hs, hr, Value.address]
    refine ⟨.loc (.field l f), w', same.1, same.2, by simp [SVal.den, hloc, hr], fun _ => hn r hr hloc, (h.first cong2).first ?_⟩
    · simp only [Env.prop, Env.int]; cases E.loc (.field l f) <;> simp [number] <;> omega
  · rename_i b e hkind; rw [hkind] at hk; obtain ⟨r, hr, harr⟩ := hk
    have hloc : E.loc (.field l f) = r := by simp only [Env.loc, hs, hr, Value.address]
    refine ⟨.loc (.field l f), w', same.1, same.2, by simp [SVal.den, hloc, hr], fun _ => hn r hr hloc, (h.first cong2).first ?_⟩
    · simp only [Env.prop, Env.int]; cases E.loc (.field l f) <;> simp [number] <;> omega
  · exact h.elim
  · exact h.elim
  · exact h.elim
  · exact h.elim
  · rename_i hkind; rw [hkind] at hk; obtain ⟨n, hn⟩ := hk
    exact ⟨.big (.field l f), w', same.1, same.2, by simp only [SVal.den, Env.int, hs, hn, Value.int], fun _ => trivial, h cong1⟩
  · rename_i hkind; rw [hkind] at hk; obtain ⟨n, hn⟩ := hk
    exact ⟨.big (.field l f), w', same.1, same.2, by simp only [SVal.den, Env.int, hs, hn, Value.int], fun _ => trivial, h cong1⟩

theorem readBase_sound (hE : E.world.Ok E.image) {l : Loc} {a f : Nat} {fd : Field} {exact : Option Nat} {types : List Nat}
    {values : Nat → Value} {w : SWorld} {k : SVal → SWorld → VC} (hf : E.image.field f = some fd) (hl : E.loc l = some a)
    (ho : E.world.heap[a]? = some (.inst exact types values)) (h : (readBase l fd w k).holds E) :
    ∃ v w', w.Same w' ∧ (PathOk E w.path → PathOk E w'.path) ∧ v.den E = values f ∧ (∀ n, v.Ok E n) ∧ (k v w').holds E := by
  obtain ⟨hm, ht⟩ := field_mem hf
  have hk := hE.fields a exact types values ho fd hm
  rw [ht] at hk
  refine readBase_slot ht (slot_eq hl ho hf) hk (fun r hr hloc => ?_) h
  rw [hr] at hk
  obtain ⟨t', o', k'⟩ := fd
  cases k' with
  | ref c =>
    obtain ⟨_, e, href⟩ := hk; cases e
    refine ⟨by simp only [locClass, hf, hloc]; exact href, ?_⟩
    simp only [locItems, hf]; intro b k h; cases h
  | items b e =>
    obtain ⟨_, e, harr⟩ := hk; cases e
    refine ⟨?_, ?_⟩
    · simp only [locClass, hf, hloc]; intro a ha; obtain ⟨items, hi⟩ := harr a ha; exact ⟨_, hi, trivial⟩
    · simp only [locItems, hf, hloc, Option.some.injEq, Prod.mk.injEq]; rintro b k ⟨rfl, rfl⟩; exact harr
  | bool => rcases hk with hk | hk <;> cases hk
  | int32 | int64 | single | double | big | dec | builder => obtain ⟨_, hk⟩ := hk; cases hk
  | num t => obtain ⟨_, hk, _⟩ := hk; cases hk
  | other => simp only [readBase] at h; exact h.elim

theorem items_eq {a : Nat} {k : Kind} {vs : List Value} {r : Option Nat} (hr : r = some a) {b : Bool} (h : E.world.heap[a]? = some (.items b k vs)) :
    E.items r = vs := by subst hr; simp only [Env.items, h]

theorem lengthTerm_holds (hE : E.world.Ok E.image) {l : Loc} : E.prop (lengthTerm l) := by
  have h0 : E.int (.lit 0) = 0 := by simp only [Env.int]
  have hbig : E.int (.lit 0x7FFFFFC7) = 0x7FFFFFC7 := by simp only [Env.int]
  have : (E.items (E.loc l)).length ≤ 0x7FFFFFC7 := by
    unfold Env.items
    split
    · split
      · rename_i h; exact (hE.arrays _ _ _ _ h).1
      · simp
    · simp
  have hlen : E.int (.len l) = (E.items (E.loc l)).length := by simp only [Env.int]
  simp only [lengthTerm, Env.prop, h0, hbig, hlen]; omega

theorem entryOf_entryStep {n : Nat} (h : n < 256) : entryOf (entryStep n) = some n := by
  unfold entryOf entryStep
  have h1 : 0x79010000 ≤ 0x79010000 + n ∧ 0x79010000 + n < 0x79010100 := ⟨Nat.le_add_right .., by omega⟩
  rw [ite_eq_left h1, Nat.add_sub_cancel_left]

/-- An entry of an array or a list from before the call. -/
theorem readEntry_sound (hE : E.world.Ok E.image) {b : Bool} {l : Loc} {a f n : Nat} {elem : Kind} {vs : List Value} {w : SWorld} {k : SVal → SWorld → VC}
    (hl : E.loc l = some a) (hk : locItems E.image E.params l = some (b, elem)) (ho : E.world.heap[a]? = some (.items b elem vs))
    (hfd : E.image.field f = none) (hf : entryOf f = some n) (hn : n < vs.length) (h : (readBase l ⟨f, 0, elem⟩ w k).holds E) :
    ∃ v w', w.Same w' ∧ (PathOk E w.path → PathOk E w'.path) ∧ vs[n]? = some (v.den E) ∧ (∀ n, v.Ok E n) ∧ (k v w').holds E := by
  have hget : vs[n]? = some vs[n] := List.getElem?_eq_getElem hn
  have hkind := (hE.arrays a b elem vs ho).2 _ (List.getElem_mem hn)
  have hs : E.slot (E.loc l) f = vs[n] := by simp only [Env.slot, hl, ho, hf, Option.bind_some, hget, Option.getD_some]
  suffices hn : ∀ r, vs[n] = .ref r → E.loc (.field l f) = r → E.Knows (.field l f) by
    obtain ⟨v, w', h1, h2, h3, h4, h5⟩ := readBase_slot (fd := ⟨f, 0, elem⟩) rfl hs hkind hn h
    exact ⟨v, w', h1, h2, by rw [hget, h3], h4, h5⟩
  intro r hr hloc
  rw [hr] at hkind
  unfold Env.Knows
  rw [hloc]
  have obj : ∀ a, r = some a → ∃ o, E.world.heap[a]? = some o := by
    cases elem with
    | ref c => obtain ⟨_, e, href⟩ := hkind; cases e; exact fun a ha => ⟨_, (href a ha).choose_spec.1⟩
    | items b e => obtain ⟨_, e, harr⟩ := hkind; cases e; exact fun a ha => ⟨_, (harr a ha).choose_spec⟩
    | bool => rcases hkind with hk | hk <;> cases hk
    | int32 | int64 | single | double | big | dec | builder => obtain ⟨_, hk⟩ := hkind; cases hk
    | num t => obtain ⟨_, hk, _⟩ := hkind; cases hk
    | other => simp only [readBase] at h; exact h.elim
  have plain : Refers E.image E.world.heap none r := fun a ha => (obj a ha).imp fun _ h => ⟨h, trivial⟩
  refine ⟨?_, by simp only [locItems, hfd]; intro b k h; cases h⟩
  simp only [locClass, hfd, hf, hk]
  cases elem with
  | ref c => obtain ⟨_, e, href⟩ := hkind; cases e; exact href
  | _ => exact plain

theorem readOld_sound (hE : E.world.Ok E.image) {l : Loc} {a f n : Nat} {fd : Field} {exact : Option Nat} {types : List Nat}
    {values : Nat → Value} (hf : E.image.field f = some fd) (hl : E.loc l = some a)
    (ho : E.world.heap[a]? = some (.inst exact types values)) {writes : List (Loc × Nat × SVal)} (hwr : ∀ e ∈ writes, e.2.2.Ok E n)
    {w : SWorld} {k : SVal → SWorld → VC} (hp : PathOk E w.path) (h : (readOld l fd writes w k).holds E) :
    ∃ v w', w.Same w' ∧ PathOk E w'.path ∧ v.den E = applyWrites E a f (values f) writes ∧ v.Ok E n ∧ (k v w').holds E := by
  have ht := (field_mem hf).2
  induction writes generalizing w with
  | nil =>
    obtain ⟨v, w', h1, h2, h3, h4, h5⟩ := readBase_sound hE hf hl ho h
    exact ⟨v, w', h1, h2 hp, h3, h4 n, h5⟩
  | cons e rest ih =>
    obtain ⟨l', f', v⟩ := e
    have hrest : ∀ e ∈ rest, e.2.2.Ok E n := fun e he => hwr e (List.mem_cons_of_mem _ he)
    have hv : v.Ok E n := hwr _ (List.mem_cons_self ..)
    simp only [readOld, ht] at h
    simp only [applyWrites]
    split at h
    · split at h
      · subst_vars; exact ⟨v, w, .refl w, hp, by simp [hl], hv, h⟩
      · obtain ⟨b, w1, hs, hp1, hb, h⟩ := branch_sound hp h
        simp only [Env.prop, Env.int, number_inj, hl] at hb
        cases b
        · obtain ⟨u, w2, h1, h2, h3, h4, h5⟩ := ih hrest hp1 h
          exact ⟨u, w2, hs.trans h1, h2, by rw [h3, ite_eq_right (by simp at hb; simp [hb])], h4, h5⟩
        · exact ⟨v, w1, hs, hp1, by rw [ite_eq_left ⟨by assumption, hb.mp rfl⟩], hv, h⟩
    · obtain ⟨u, w2, h1, h2, h3, h4, h5⟩ := ih hrest hp h
      exact ⟨u, w2, h1, h2, by rw [h3, ite_eq_right (by simp [*])], h4, h5⟩

/-- An object whose class the reference names has the fields of that class. -/
theorem known_inst {l : Loc} {a : Nat} {c : Class} (hk : E.Knows l) (hl : E.loc l = some a)
    (hc : (locClass E.image E.params l).bind E.image.cls = some c) :
    ∃ exact types values, E.world.heap[a]? = some (.inst exact types values) ∧ (∀ b ∈ c.bases, b ∈ types) ∧
      (c.isSealed = true → exact = some c.token) := by
  obtain ⟨o, ho, hco⟩ := hk.1 a hl
  simp only [Conforms, hc] at hco
  obtain ⟨exact, types, values, rfl, h1, h2⟩ := hco
  exact ⟨exact, types, values, ho, h1, h2⟩

theorem hasFieldsOf_sound {w : SWorld} {l : Loc} {a owner : Nat} {c : Class} {exact : Option Nat} {types : List Nat} {values : Nat → Value}
    (hp : PathOk E w.path) (hl : E.loc l = some a) (ho : E.world.heap[a]? = some (.inst exact types values))
    (hsub : ∀ b ∈ c.bases, b ∈ types) (h : hasFieldsOf E.image w l c owner = true) : types.contains owner = true := by
  simp only [hasFieldsOf, Bool.or_eq_true, Bool.and_eq_true, beq_iff_eq] at h
  rcases h with h | ⟨h1, h2⟩
  · simp only [List.contains_iff_mem] at h ⊢; exact hsub _ h
  · exact (ofClass_iff hl ho h1).mp ((lookup_sound hp h2).mp rfl)

/-- What `isinstVC` goes on with is what `isinst` leaves on the stack. -/
theorem isinstVC_sound {v : SVal} {cls : Nat} {w : SWorld} {W : World} {k : SVal → SWorld → VC} (hr : Rep E w W)
    (hv : v.Ok E w.news.length) (h : (isinstVC E.image E.params v cls w k).holds E) :
    ∃ u w', w.Same w' ∧ Rep E w' W ∧ u.Ok E w.news.length ∧ (u = .null ∨ u = v) ∧ (k u w').holds E ∧
      ((v.den E = .ref none ∧ u.den E = .ref none) ∨ ∃ a exact types values, v.den E = .ref (some a) ∧
        W.heap[a]? = some (.inst exact types values) ∧ u.den E = .ref (if types.contains cls then some a else none)) := by
  unfold isinstVC at h
  split at h
  · exact ⟨.null, w, .refl w, hr, trivial, .inl rfl, h, .inl ⟨rfl, rfl⟩⟩
  · rename_i n
    split at h
    · rename_i c fields hn
      obtain ⟨O, hO, values, rfl, _⟩ := hr.news n _ hn
      refine ⟨_, w, .refl w, hr, ?_, ?_, h, .inr ⟨_, _, _, _, rfl, hO, ?_⟩⟩
      · split
        · exact hv
        · trivial
      · split
        · exact .inr rfl
        · exact .inl rfl
      · split <;> simp [SVal.den, *]
    · exact h.elim
  · rename_i l
    split at h
    · rename_i c hcls
      split at h
      · rename_i hin
        refine ⟨_, w, .refl w, hr, hv, .inr rfl, h, ?_⟩
        cases hx : E.loc l with
        | none => exact .inl ⟨by simp [SVal.den, hx], by simp [SVal.den, hx]⟩
        | some a =>
          obtain ⟨exact, types, values, ho, hsub, _⟩ := known_inst hv hx hcls
          obtain ⟨values', ho', _⟩ := hr.old a _ _ _ ho
          have : types.contains cls = true := by simp only [List.contains_iff_mem] at hin ⊢; exact hsub _ hin
          exact .inr ⟨a, exact, types, values', by simp [SVal.den, hx], ho', by simp only [SVal.den, hx, this, ite_true]⟩
      · split at h
        · rename_i hf
          obtain ⟨b, w1, hs, hp1, hb, h⟩ := branch_sound hr.path h
          rw [isNull_iff] at hb
          cases b
          · obtain ⟨a, hx⟩ : ∃ a, E.loc l = some a := by
              cases hx : E.loc l with
              | none => simp [hx] at hb
              | some a => exact ⟨a, rfl⟩
            obtain ⟨exact, types, values, ho, _, _⟩ := known_inst hv hx hcls
            obtain ⟨values', ho', _⟩ := hr.old a _ _ _ ho
            simp only [Bool.false_eq_true, ite_false] at h
            obtain ⟨b, w2, hs2, hp2, hb2, h⟩ := branch_sound hp1 h
            rw [ofClass_iff hx ho hf] at hb2
            refine ⟨_, w2, hs.trans hs2, (hr.same hs hp1).same hs2 hp2, ?_, ?_, h, .inr ⟨a, exact, types, values', by simp [SVal.den, hx], ho', ?_⟩⟩
            · cases b
              · trivial
              · exact hv
            · cases b
              · exact .inl rfl
              · exact .inr rfl
            · cases b
              · have : types.contains cls = false := by cases ht : types.contains cls <;> simp_all
                simp only [Bool.false_eq_true, ite_false, SVal.den, this]
              · simp only [ite_true, SVal.den, hx, hb2.mp rfl]
          · exact ⟨.null, w1, hs, hr.same hs hp1, trivial, .inl rfl, h, .inl ⟨by simp [SVal.den, hb.mp rfl], rfl⟩⟩
        · exact h.elim
    · exact h.elim
  · exact h.elim

/-- What `castVC` goes on with is what `castclass` leaves on the stack, and the cast does not fail. -/
theorem castVC_sound {v : SVal} {cls : Nat} {w : SWorld} {W : World} {k : SVal → SWorld → VC} (hr : Rep E w W)
    (hv : v.Ok E w.news.length) (h : (castVC E.image E.params v cls w k).holds E) :
    ∃ u w', w.Same w' ∧ Rep E w' W ∧ u.Ok E w.news.length ∧ (k u w').holds E ∧
      ((v.den E = .ref none ∧ u.den E = .ref none) ∨ ∃ a exact types values, v.den E = .ref (some a) ∧
        W.heap[a]? = some (.inst exact types values) ∧ types.contains cls = true ∧ u.den E = .ref (some a)) := by
  obtain ⟨u, w', h1, h2, hu, hu', h, h3⟩ := isinstVC_sound hr hv h
  have found (hk : (k u w').holds E) (hn : u.den E = .ref none → v.den E = .ref none) :
      ∃ u w', w.Same w' ∧ Rep E w' W ∧ u.Ok E w.news.length ∧ (k u w').holds E ∧
        ((v.den E = .ref none ∧ u.den E = .ref none) ∨ ∃ a exact types values, v.den E = .ref (some a) ∧
          W.heap[a]? = some (.inst exact types values) ∧ types.contains cls = true ∧ u.den E = .ref (some a)) := by
    refine ⟨u, w', h1, h2, hu, hk, ?_⟩
    rcases h3 with h3 | ⟨a, exact, types, values, e1, e2, e3⟩
    · exact .inl h3
    · cases ht : types.contains cls with
      | true => exact .inr ⟨a, exact, types, values, e1, e2, ht, by rw [ht] at e3; simpa using e3⟩
      | false => rw [ht] at e3; rw [hn (by simpa using e3)] at e1; cases e1
  split at h
  · exact found h fun _ => rfl
  · obtain ⟨hl, h⟩ := need_sound h
    exact found h fun _ => by simp [SVal.den, (isNull_iff _).mp hl]
  · exact h.elim
  · have found := found h
    rcases hu' with rfl | rfl
    · cases v <;> simp_all
    · exact found id

/-- What `loadVC` finds is what a load from that heap finds. -/
theorem loadVC_sound (hE : E.world.Ok E.image) {v : SVal} {f : Nat} {old : Bool} {w : SWorld} {W : World}
    {k : Option SVal → SWorld → VC} (hr : Rep E w W) (hv : v.Ok E w.news.length)
    (h : (loadVC E.image E.params v f old w k).holds E) :
    ∃ r w', w.Same w' ∧ Rep E w' W ∧ (k r w').holds E ∧
      match r with
      | none => v.den E = .ref none
      | some u => u.Ok E w.news.length ∧ ∃ a, v.den E = .ref (some a) ∧
          E.image.load (if old then E.world.heap else W.heap) a f = some (u.den E) := by
  unfold loadVC at h
  split at h
  · exact h.elim
  rename_i fd hf
  split at h
  · exact ⟨none, w, .refl w, hr, h, rfl⟩
  · rename_i n
    split at h
    · exact h.elim
    rename_i hold
    split at h
    · rename_i c fields hn
      split at h
      · rename_i hc
        obtain ⟨O, hO, values, rfl, hval⟩ := hr.news n _ hn
        refine ⟨_, w, .refl w, hr, h, ?_, _, rfl, ?_⟩
        · cases ha : assoc fields f with
          | none => exact ok_szero _ _
          | some u => exact hr.newsOk _ (List.mem_of_getElem? hn) _ (assoc_mem ha)
        · simp only [Bool.not_eq_true] at hold
          simp only [Image.load, hf, hold, Bool.false_eq_true, ite_false, hO, ite_eq_left hc, hval f fd hf]
      · exact h.elim
    · exact h.elim
  · rename_i l
    split at h
    · rename_i c hcls
      split at h
      · rename_i hown
        obtain ⟨b, w1, hs, hp1, hb, h⟩ := branch_sound hr.path h
        rw [isNull_iff] at hb
        have hr1 := hr.same hs hp1
        cases b
        · obtain ⟨a, ha⟩ : ∃ a, E.loc l = some a := by
            cases hx : E.loc l with
            | none => simp [hx] at hb
            | some a => exact ⟨a, rfl⟩
          obtain ⟨exact, types, values, ho, hsub, _⟩ := known_inst hv ha hcls
          have hin : types.contains fd.owner = true := hasFieldsOf_sound hr.path ha ho hsub hown
          simp only [Bool.false_eq_true, ite_false] at h
          have hwr : ∀ e ∈ (if old = true then [] else w1.writes), e.2.2.Ok E w1.news.length := by
            split
            · simp
            · exact hr1.writesOk
          obtain ⟨u, w2, hs2, hp2, hden, hu, h⟩ := readOld_sound hE hf ha ho hwr hp1 h
          refine ⟨some u, w2, hs.trans hs2, hr1.same hs2 hp2, h, hs.news ▸ hu, a, by simp [SVal.den, ha], ?_⟩
          cases old
          · obtain ⟨values', ho', hv'⟩ := hr1.old a _ _ _ ho
            simp only [Image.load, hf, Bool.false_eq_true, ite_false, ho', ite_eq_left hin, hden, hv' f]
          · simp only [Image.load, hf, ite_true, ho, ite_eq_left hin, hden, applyWrites]
        · exact ⟨none, w1, hs, hr1, h, by simp [SVal.den, hb.mp rfl]⟩
      · exact h.elim
    · exact h.elim
  · exact h.elim

/-! ## Arrays (ADR-29) -/

theorem nonNull_loc {l : Loc} {w : SWorld} {k : SWorld → VC} (hw : PathOk E w.path) (h : (nonNull (.loc l) w k).holds E) :
    ∃ a w', E.loc l = some a ∧ w.Same w' ∧ PathOk E w'.path ∧ (k w').holds E := by
  simp only [nonNull] at h
  obtain ⟨b, w1, hs, hp, hb, h⟩ := branch_sound hw h
  rw [isNull_iff] at hb
  cases b
  · cases hx : E.loc l with
    | none => simp [hx] at hb
    | some a => exact ⟨a, w1, rfl, hs, hp, h⟩
  · exact h.elim

theorem step_of_load {i : Image} {heap : List Obj} {a f : Nat} {v : Value} (h : i.load heap a f = some v) : i.step heap a f = some v := by
  unfold Image.step
  split
  · rename_i ho; unfold Image.load at h; rw [ho] at h; simp at h
  · exact h

/-- What `stepVC` finds is what a step of a place finds in that heap. -/
theorem stepVC_sound (hE : E.world.Ok E.image) {v : SVal} {f : Nat} {old : Bool} {w : SWorld} {W : World}
    {k : Option SVal → SWorld → VC} (hr : Rep E w W) (hv : v.Ok E w.news.length)
    (h : (stepVC E.image E.params v f old w k).holds E) :
    ∃ r w', w.Same w' ∧ Rep E w' W ∧ (k r w').holds E ∧ (∀ u, r = some u → u.Ok E w.news.length) ∧
      (v.den E = .ref none ∧ r = none ∨ ∃ a, v.den E = .ref (some a) ∧
          E.image.step (if old then E.world.heap else W.heap) a f = r.map (SVal.den E)) := by
  have other (h : (loadVC E.image E.params v f old w k).holds E) :
      ∃ r w', w.Same w' ∧ Rep E w' W ∧ (k r w').holds E ∧ (∀ u, r = some u → u.Ok E w.news.length) ∧
        (v.den E = .ref none ∧ r = none ∨ ∃ a, v.den E = .ref (some a) ∧
            E.image.step (if old then E.world.heap else W.heap) a f = r.map (SVal.den E)) := by
    obtain ⟨r, w', h1, h2, h3, h4⟩ := loadVC_sound hE hr hv h
    cases r with
    | none => exact ⟨none, w', h1, h2, h3, (by intro u hu; cases hu), .inl ⟨h4, rfl⟩⟩
    | some u =>
      obtain ⟨hu, a, ha, hl⟩ := h4
      exact ⟨some u, w', h1, h2, h3, (by intro u hu'; cases hu'; exact hu), .inr ⟨a, ha, step_of_load hl⟩⟩
  unfold stepVC at h
  split at h
  · rename_i n
    split at h
    · rename_i elem vs hn
      have hO := hr.news n _ hn
      obtain ⟨O, hO, rfl⟩ := hO
      have hok := hr.newsOk _ (List.mem_of_getElem? hn)
      split at h
      · exact h.elim
      rename_i hold
      simp only [Bool.not_eq_true] at hold
      have hlen : E.int (.lit (vs.length : Int)) = vs.length := by simp only [Env.int]
      split at h
      · rename_i hf
        refine ⟨_, w, .refl w, hr, h, ?_, .inr ⟨_, rfl, ?_⟩⟩
        · intro u hu; cases hu; simp only [SVal.Ok, hlen]; have := hok.1; unfold In32; omega
        · simp only [hold, Bool.false_eq_true, ite_false, Image.step, hO, ite_eq_left hf, List.length_map, Option.map_some, SVal.den, hlen, BitVec.ofInt_natCast]
      · rename_i hf
        refine ⟨_, w, .refl w, hr, h, ?_, .inr ⟨_, rfl, ?_⟩⟩
        · intro u hu
          cases he : entryOf f with
          | none => rw [he] at hu; cases hu
          | some j => rw [he] at hu; exact hok.2 u (List.mem_of_getElem? hu)
        · simp only [hold, Bool.false_eq_true, ite_false, Image.step, hO, ite_eq_right hf]
          cases entryOf f <;> simp
    · rename_i elem length front hn
      obtain ⟨O, hO, vs, rfl, hlen, hmax, hfront⟩ := hr.news n _ hn
      split at h
      · exact h.elim
      rename_i hold
      simp only [Bool.not_eq_true] at hold
      have h := h (by simp only [sizeTerm, Env.prop, Env.int]; omega)
      split at h
      · rename_i hf
        refine ⟨_, w, .refl w, hr, h, ?_, .inr ⟨_, rfl, ?_⟩⟩
        · intro u hu; cases hu; simp only [SVal.Ok, ← hlen]; unfold In32; omega
        · simp only [hold, Bool.false_eq_true, ite_false, Image.step, hO, ite_eq_left hf, Option.map_some, SVal.den, ← hlen, BitVec.ofInt_natCast]
      · rename_i hf
        split at h
        · rename_i j hj
          split at h
          case h_2 => exact h.elim
          rename_i u hu
          obtain ⟨b, w1, hs, hp, hb, h⟩ := branch_sound hr.path h
          have hlit : E.int (.lit (j : Int)) = j := by simp only [Env.int]
          rw [prop_mkLt, hlit, ← hlen] at hb
          cases b
          · refine ⟨none, w1, hs, hr.same hs hp, h, (by intro u hu; cases hu), .inr ⟨_, rfl, ?_⟩⟩
            simp only [hold, Bool.false_eq_true, ite_false, Image.step, hO, ite_eq_right hf, hj, Option.bind_some, Option.map_none]
            exact List.getElem?_eq_none_iff.mpr (by simp at hb; omega)
          · refine ⟨some u, w1, hs, hr.same hs hp, h, (by intro u' hu'; cases hu'; exact hr.newsOk _ (List.mem_of_getElem? hn) u (List.mem_of_getElem? hu)), .inr ⟨_, rfl, ?_⟩⟩
            simp only [hold, Bool.false_eq_true, ite_false, Image.step, hO, ite_eq_right hf, hj, Option.bind_some, Option.map_some]
            exact hfront j u hu (by have := hb.mp rfl; omega)
        · rename_i hj
          refine ⟨none, w, .refl w, hr, h, (by intro u hu; cases hu), .inr ⟨_, rfl, ?_⟩⟩
          simp only [hold, Bool.false_eq_true, ite_false, Image.step, hO, ite_eq_right hf, hj, Option.bind_none, Option.map_none]
    · exact other h
  · rename_i l
    split at h
    · rename_i b elem hli
      obtain ⟨b, w1, hs, hp1, hb, h⟩ := branch_sound hr.path h
      rw [isNull_iff] at hb
      have hr1 := hr.same hs hp1
      cases b
      case true => exact ⟨none, w1, hs, hr1, h, (by intro u hu; cases hu), .inl ⟨by simp [SVal.den, hb.mp rfl], rfl⟩⟩
      obtain ⟨a, ha⟩ : ∃ a, E.loc l = some a := by
        cases hx : E.loc l with
        | none => simp [hx] at hb
        | some a => exact ⟨a, rfl⟩
      obtain ⟨vs, hvs⟩ := hv.2 _ _ hli a ha
      have h := h (lengthTerm_holds hE)
      have hheap : (if old = true then E.world.heap else W.heap)[a]? = some (.items b elem vs) := by
        split
        · exact hvs
        · exact hr1.arrays a _ _ _ hvs
      have hlen : E.int (.len l) = vs.length := by simp only [Env.int, items_eq ha hvs]
      have hmax := (hE.arrays a _ _ _ hvs).1
      split at h
      · rename_i hf
        refine ⟨_, w1, hs, hr1, h, ?_, .inr ⟨a, by simp [SVal.den, ha], ?_⟩⟩
        · intro u hu; cases hu; simp only [SVal.Ok, hlen]; unfold In32; omega
        · simp only [Image.step, hheap, ite_eq_left hf, Option.map_some, SVal.den, hlen, BitVec.ofInt_natCast]
      · rename_i hf
        split at h
        · rename_i n hn
          split at h
          · exact h.elim
          rename_i hfd
          have hfd : E.image.field f = none := by cases hx : E.image.field f <;> simp_all
          obtain ⟨b, w2, hs2, hp2, hb2, h⟩ := branch_sound hp1 h
          have hlit : E.int (.lit (n : Int)) = n := by simp only [Env.int]
          rw [prop_mkLt, hlit, hlen] at hb2
          have hr2 := hr1.same hs2 hp2
          cases b
          · refine ⟨none, w2, hs.trans hs2, hr2, h, (by intro u hu; cases hu), .inr ⟨a, by simp [SVal.den, ha], ?_⟩⟩
            have : vs.length ≤ n := by simp at hb2; omega
            simp only [Image.step, hheap, ite_eq_right hf, hn, Option.bind_some, Option.map_none]
            exact List.getElem?_eq_none_iff.mpr this
          · simp only [ite_true] at h
            obtain ⟨u, w3, h1, h2, h3, h4, h5⟩ := readEntry_sound hE ha hli hvs hfd hn (by have := hb2.mp rfl; omega) h
            refine ⟨some u, w3, (hs.trans hs2).trans h1, hr2.same h1 (h2 hp2), h5, (by intro u' hu'; cases hu'; exact h4 _), .inr ⟨a, by simp [SVal.den, ha], ?_⟩⟩
            simp only [Image.step, hheap, ite_eq_right hf, hn, Option.bind_some, h3, Option.map_some]
        · rename_i hn
          refine ⟨none, w1, hs, hr1, h, (by intro u hu; cases hu), .inr ⟨a, by simp [SVal.den, ha], ?_⟩⟩
          simp only [Image.step, hheap, ite_eq_right hf, hn, Option.bind_none, Option.map_none]
    · exact other h
  · exact other h

/-! ## Writing -/

theorem modify_get (heap : List Obj) (a b : Nat) (g : Obj → Obj) :
    (heap.modify a g)[b]? = if a = b then heap[b]?.map g else heap[b]? := by
  rw [List.getElem?_modify]; split <;> cases heap[b]? <;> simp [*]

theorem SObj.Ok.mono {n m : Nat} {o : SObj} (h : o.Ok E n) (hm : n ≤ m) : o.Ok E m := by
  cases o with
  | inst c fs => exact fun e he => (h e he).mono hm
  | delegate t m' | comparer t m' => exact ⟨SVal.Ok.mono h.1 hm, h.2⟩
  | items elem vs => exact ⟨h.1, fun v hv => (h.2 v hv).mono hm⟩
  | grown elem length front => exact fun v hv => (h v hv).mono hm

theorem storeVC_sound {o v : SVal} {f : Nat} {w : SWorld} {W : World} {k : SWorld → VC} (hr : Rep E w W)
    (ho : o.Ok E w.news.length) (hv : v.Ok E w.news.length) (h : (storeVC E.image E.params o f v w k).holds E) :
    ∃ a heap w', o.den E = .ref (some a) ∧ E.image.store W.heap a f (v.den E) = some heap ∧
      Rep E w' { W with heap := heap } ∧ w'.news.length = w.news.length ∧ (k w').holds E := by
  unfold storeVC at h
  split at h
  · exact h.elim
  rename_i fd hf
  split at h
  · exact h.elim
  rename_i ok hok
  replace h := need_sound h
  obtain ⟨hp, h⟩ := h
  have hacc := accept_sound hok hp
  split at h
  · rename_i n
    split at h
    · rename_i c fields hn
      split at h
      · rename_i hc
        obtain ⟨O, hO, values, rfl, hval⟩ := hr.news n _ hn
        have hlt : n < w.news.length := (List.getElem?_eq_some_iff.mp hn).1
        have hload : E.image.load W.heap (E.world.heap.length + n) f = some (values f) := by
          simp only [Image.load, hf, hO, ite_eq_left hc]
        refine ⟨_, _, _, rfl, by simp only [Image.store, hf, hload, ite_eq_left hacc]; rfl, ?_, by simp, h⟩
        exact {
          size := by simp [hr.size]
          old := fun a exact types vs ha => by
            have : a < E.world.heap.length := (List.getElem?_eq_some_iff.mp ha).1
            obtain ⟨vs', h1, h2⟩ := hr.old a _ _ _ ha
            exact ⟨vs', by rw [modify_get, ite_eq_right (by omega)]; exact h1, h2⟩
          delegates := fun a t m ha => by
            have : a < E.world.heap.length := (List.getElem?_eq_some_iff.mp ha).1
            rw [modify_get, ite_eq_right (by omega)]; exact hr.delegates a t m ha
          arrays := fun a b t m ha => by
            have : a < E.world.heap.length := (List.getElem?_eq_some_iff.mp ha).1
            rw [modify_get, ite_eq_right (by omega)]; exact hr.arrays a b t m ha
          iterators := fun a xs ha => by
            have : a < E.world.heap.length := (List.getElem?_eq_some_iff.mp ha).1
            rw [modify_get, ite_eq_right (by omega)]; exact hr.iterators a xs ha
          comparers := fun a t m ha => by
            have : a < E.world.heap.length := (List.getElem?_eq_some_iff.mp ha).1
            rw [modify_get, ite_eq_right (by omega)]; exact hr.comparers a t m ha
          news := fun n' o' hn' => by
            simp only [modify_get, Nat.add_left_cancel_iff]
            simp only [List.getElem?_set] at hn'
            by_cases e : n = n'
            · subst e
              simp only [ite_true, hlt, Option.some.injEq] at hn'; subst hn'
              refine ⟨_, by simp only [ite_true, hO, Option.map_some]; rfl, _, rfl, fun f' fd' hf' => ?_⟩
              simp only [assoc]
              by_cases e : f' = f
              · subst e; simp
              · have e' : ¬ f = f' := fun h => e h.symm
                simp only [e, e', ite_false]; exact hval f' fd' hf'
            · simp only [e, ite_false] at hn' ⊢
              exact hr.news n' o' hn'
          statics := hr.statics
          newsOk := fun o' ho' => by
            simp only [List.length_set]
            rcases List.mem_or_eq_of_mem_set ho' with ho' | rfl
            · exact hr.newsOk o' ho'
            · intro e he
              rcases List.mem_cons.mp he with rfl | he
              · exact hv
              · exact hr.newsOk _ (List.mem_of_getElem? hn) e he
          writesOk := by simp only [List.length_set]; exact hr.writesOk
          staticsOk := by simp only [List.length_set]; exact hr.staticsOk
          path := hr.path
          rule := hr.rule
          texts := hr.texts }
      · exact h.elim
    · exact h.elim
  · rename_i l
    split at h
    · rename_i c hcls
      split at h
      · rename_i hown
        obtain ⟨b, w1, hs, hp1, hb, h⟩ := branch_sound hr.path h
        rw [isNull_iff] at hb
        have hr1 := hr.same hs hp1
        cases b
        · obtain ⟨a, ha⟩ : ∃ a, E.loc l = some a := by
            cases hx : E.loc l with
            | none => simp [hx] at hb
            | some a => exact ⟨a, rfl⟩
          obtain ⟨exact, types, values, hO, hsub, _⟩ := known_inst ho ha hcls
          have hin : types.contains fd.owner = true := hasFieldsOf_sound hr.path ha hO hsub hown
          simp only [Bool.false_eq_true, ite_false] at h
          obtain ⟨values', ho', hv'⟩ := hr1.old a _ _ _ hO
          have hload : E.image.load W.heap a f = some (values' f) := by
            simp only [Image.load, hf, ho', ite_eq_left hin]
          have hlt : a < E.world.heap.length := (List.getElem?_eq_some_iff.mp hO).1
          refine ⟨a, _, _, by simp [SVal.den, ha], by simp only [Image.store, hf, hload, ite_eq_left hacc]; rfl, ?_,
            by simp [hs.news], h⟩
          exact {
            size := by simp [hr1.size]
            old := fun b exact types vs hb => by
              obtain ⟨vs', h1, h2⟩ := hr1.old b _ _ _ hb
              rw [modify_get]
              by_cases e : a = b
              · subst e
                refine ⟨_, by simp only [ite_true, h1, Option.map_some]; rfl, fun f' => ?_⟩
                simp only [applyWrites, ha, and_true]
                by_cases e : f' = f
                · subst e; simp
                · have e' : ¬ f = f' := fun h => e h.symm
                  simp only [e, e', ite_false]; exact h2 f'
              · refine ⟨vs', by simp only [e, ite_false]; exact h1, fun f' => ?_⟩
                simp only [applyWrites, ha, Option.some.injEq, e, and_false, ite_false]; exact h2 f'
            delegates := fun b t m hb => by
              rw [modify_get]
              by_cases e : a = b
              · subst e; rw [hO] at hb; cases hb
              · simp only [e, ite_false]; exact hr1.delegates b t m hb
            arrays := fun b l t m hb => by
              rw [modify_get]
              by_cases e : a = b
              · subst e; rw [hO] at hb; cases hb
              · simp only [e, ite_false]; exact hr1.arrays b l t m hb
            iterators := fun b xs hb => by
              rw [modify_get]
              by_cases e : a = b
              · subst e; rw [hO] at hb; cases hb
              · simp only [e, ite_false]; exact hr1.iterators b xs hb
            comparers := fun b t m hb => by
              rw [modify_get]
              by_cases e : a = b
              · subst e; rw [hO] at hb; cases hb
              · simp only [e, ite_false]; exact hr1.comparers b t m hb
            news := fun n o hn => by
              rw [modify_get, ite_eq_right (by omega)]; exact hr1.news n o hn
            statics := hr1.statics
            newsOk := hr1.newsOk
            writesOk := fun e he => by
              rcases List.mem_cons.mp he with rfl | he
              · exact hs.news ▸ hv
              · exact hr1.writesOk e he
            staticsOk := hr1.staticsOk
            path := hr1.path
            rule := hr1.rule
            texts := hr1.texts }
        · exact h.elim
      · exact h.elim
    · exact h.elim
  · exact h.elim

/-- An object made during the run is replaced by another one. -/
theorem Rep.replace {w : SWorld} {W : World} (hr : Rep E w W) {n : Nat} {o : SObj} {O : Obj} {g : Obj → Obj}
    (hn : n < w.news.length) (hO : W.heap[E.world.heap.length + n]? = some O) (ho : o.Rep E E.image (g O)) (hok : o.Ok E w.news.length) :
    Rep E { w with news := w.news.set n o } { W with heap := W.heap.modify (E.world.heap.length + n) g } where
  size := by simp [hr.size]
  texts := hr.texts
  old := fun a exact types vs ha => by
    have : a < E.world.heap.length := (List.getElem?_eq_some_iff.mp ha).1
    obtain ⟨vs', h1, h2⟩ := hr.old a _ _ _ ha
    exact ⟨vs', by rw [modify_get, ite_eq_right (by omega)]; exact h1, h2⟩
  delegates := fun a t m ha => by
    have : a < E.world.heap.length := (List.getElem?_eq_some_iff.mp ha).1
    rw [modify_get, ite_eq_right (by omega)]; exact hr.delegates a t m ha
  arrays := fun a b t m ha => by
    have : a < E.world.heap.length := (List.getElem?_eq_some_iff.mp ha).1
    rw [modify_get, ite_eq_right (by omega)]; exact hr.arrays a b t m ha
  iterators := fun a xs ha => by
    have : a < E.world.heap.length := (List.getElem?_eq_some_iff.mp ha).1
    rw [modify_get, ite_eq_right (by omega)]; exact hr.iterators a xs ha
  comparers := fun a t m ha => by
    have : a < E.world.heap.length := (List.getElem?_eq_some_iff.mp ha).1
    rw [modify_get, ite_eq_right (by omega)]; exact hr.comparers a t m ha
  news := fun n' o' hn' => by
    simp only [modify_get, Nat.add_left_cancel_iff]
    simp only [List.getElem?_set] at hn'
    by_cases e : n = n'
    · subst e
      simp only [ite_true, hn, Option.some.injEq] at hn'; subst hn'
      exact ⟨_, by simp only [ite_true, hO, Option.map_some], ho⟩
    · simp only [e, ite_false] at hn' ⊢
      exact hr.news n' o' hn'
  statics := hr.statics
  newsOk := fun o' ho' => by
    simp only [List.length_set]
    rcases List.mem_or_eq_of_mem_set ho' with ho' | rfl
    · exact hr.newsOk o' ho'
    · exact hok
  writesOk := by simp only [List.length_set]; exact hr.writesOk
  staticsOk := by simp only [List.length_set]; exact hr.staticsOk
  path := hr.path
  rule := hr.rule

/-- What `storeEntryVC` stores is what a store into the array leaves. -/
theorem storeEntryVC_sound {target v : SVal} {index : Int} {fits : Kind → Bool} {w : SWorld} {W : World} {k : SWorld → VC} (hr : Rep E w W)
    (hv : v.Ok E w.news.length) (hi : In32 index) (h : (storeEntryVC target index fits v w k).holds E) :
    ∃ a heap w', target.den E = .ref (some a) ∧
      (∀ fits' : Kind → Bool, (∀ e, fits e = true → e.accepts (v.den E) = true → fits' e = true) →
        storeEntry W.heap a (BitVec.ofInt 32 index) fits' (v.den E) = some (some heap)) ∧
      Rep E w' { W with heap := heap } ∧ w'.news.length = w.news.length ∧ (k w').holds E := by
  unfold storeEntryVC at h
  split at h
  case h_2 => exact h.elim
  rename_i n
  split at h
  case h_2 => exact h.elim
  rename_i elem vs hn
  split at h
  case isFalse => exact h.elim
  rename_i hc
  obtain ⟨h0, hlt, hfit⟩ := hc
  split at h
  case h_2 => exact h.elim
  rename_i ok hok
  obtain ⟨hp, h⟩ := need_sound h
  have hacc := accept_sound hok hp
  obtain ⟨O, hO, rfl⟩ := hr.news n _ hn
  have hnl : n < w.news.length := (List.getElem?_eq_some_iff.mp hn).1
  have hidx : (BitVec.ofInt 32 index).toNat = index.toNat := by
    have := toNat_ofInt32 index; unfold In32 at hi; omega
  have hoks := hr.newsOk _ (List.mem_of_getElem? hn)
  refine ⟨_, W.heap.modify (E.world.heap.length + n) (setEntry · index.toNat (v.den E)), _, rfl, fun fits' hf => ?_, ?_, by simp, h⟩
  · simp only [storeEntry, hO, hidx, List.length_map, hlt, ite_true, hf elem hfit hacc]
  · exact hr.replace (g := (setEntry · index.toNat (v.den E))) hnl hO (by simp only [SObj.Rep, setEntry, List.map_set])
      ⟨by simpa using hoks.1, fun u hu => (List.mem_or_eq_of_mem_set hu).elim (hoks.2 u) (fun e => e ▸ hv)⟩

theorem takesRef_sound {w : SWorld} {W : World} {v : SVal} {elem : Kind} {n : Nat} (hr : Rep E w W) (hv : v.Ok E n)
    (h : takesRef E.image E.params w v elem = true) : ∃ r, v.den E = .ref r ∧ takes W.heap r elem = true := by
  unfold takesRef at h
  split at h
  case h_2 => cases h
  split at h
  · exact ⟨none, rfl, rfl⟩
  · rename_i m c
    split at h
    · rename_i cls fields hn
      obtain ⟨O, hO, values, rfl, _⟩ := hr.news m _ hn
      exact ⟨_, rfl, by simp only [takes, hO]; exact h⟩
    · cases h
  · rename_i l c
    split at h
    · rename_i cls hcls
      refine ⟨_, rfl, ?_⟩
      cases hx : E.loc l with
      | none => rfl
      | some a =>
        obtain ⟨exact, types, values, ho, hsub, _⟩ := known_inst hv hx hcls
        obtain ⟨values', ho', _⟩ := hr.old a _ _ _ ho
        simp only [takes, ho']
        exact hasFieldsOf_sound hr.path hx ho hsub h
    · cases h
  · cases h

/-! ### Lists the run makes (ADR-81) -/

/-- What `listTakesVal` and `acceptTerm` say of a value together is what the list asks. -/
theorem listTakes_sound {w : SWorld} {W : World} {v : SVal} {elem : Kind} {n : Nat} (hr : Rep E w W) (hv : v.Ok E n)
    (h : listTakesVal E.image E.params w v elem = true) (ha : elem.accepts (v.den E) = true) : listTakes W.heap elem (v.den E) = true := by
  cases elem with
  | ref c =>
    obtain ⟨r, e1, e2⟩ := takesRef_sound (elem := .ref c) hr hv h
    rw [e1]; exact e2
  | items l k => cases h
  | _ => generalize v.den E = d at ha ⊢; cases d <;> first | exact ha | cases ha

/-- A list after a change of its entries is what the change of the object leaves. `change` may only leave entries that are known, and no more of them than a list can have. -/
theorem changeListVC_sound {target v : SVal} {elem : Kind} {change : List SVal → Option (List SVal)} {w : SWorld} {W : World} {k : SWorld → VC} (hr : Rep E w W)
    (hv : v.Ok E w.news.length) (hc : ∀ vs vs', change vs = some vs' → vs.length ≤ 0x7FFFFFC7 → vs'.length ≤ 0x7FFFFFC7 ∧ ∀ u ∈ vs', u ∈ vs ∨ u = v)
    (h : (changeListVC E.image E.params target elem v change w k).holds E) :
    ∃ a vs vs' w', target.den E = .ref (some a) ∧ listEntries W.heap a elem = some (vs.map (SVal.den E)) ∧ listTakes W.heap elem (v.den E) = true ∧ change vs = some vs' ∧
      (∀ g : Obj → Obj, g (.items true elem (vs.map (SVal.den E))) = .items true elem (vs'.map (SVal.den E)) → Rep E w' { W with heap := W.heap.modify a g }) ∧
      w'.news.length = w.news.length ∧ (k w').holds E := by
  unfold changeListVC at h
  split at h
  case h_2 => exact h.elim
  rename_i n
  split at h
  case h_2 => exact h.elim
  rename_i e vs hn
  split at h
  case isFalse => exact h.elim
  rename_i hcond
  obtain ⟨rfl, htakes⟩ := hcond
  split at h
  case h_2 => exact h.elim
  rename_i ok vs' hok hch
  obtain ⟨hp, h⟩ := need_sound h
  obtain ⟨O, hO, rfl⟩ := hr.news n _ hn
  have hnl : n < w.news.length := (List.getElem?_eq_some_iff.mp hn).1
  have hoks := hr.newsOk _ (List.mem_of_getElem? hn)
  obtain ⟨hlen, hmem⟩ := hc vs vs' hch hoks.1
  refine ⟨_, vs, vs', _, rfl, by simp only [listEntries, hO, ite_true], listTakes_sound hr hv htakes (accept_sound hok hp), hch, fun g hg => ?_, by simp, h⟩
  exact hr.replace (g := g) hnl hO hg ⟨hlen, fun u hu => (hmem u hu).elim (hoks.2 u) (fun e => e ▸ hv)⟩

theorem added_ok {v : SVal} (vs vs' : List SVal) (h : added v vs = some vs') (_ : vs.length ≤ 0x7FFFFFC7) : vs'.length ≤ 0x7FFFFFC7 ∧ ∀ u ∈ vs', u ∈ vs ∨ u = v := by
  unfold added at h
  split at h
  case isFalse => cases h
  rename_i hlt
  cases h
  exact ⟨by simp only [List.length_append, List.length_cons, List.length_nil]; omega, fun u hu => by simpa using hu⟩

theorem replaced_ok {i : Int} {v : SVal} (vs vs' : List SVal) (h : replaced i v vs = some vs') (hl : vs.length ≤ 0x7FFFFFC7) : vs'.length ≤ 0x7FFFFFC7 ∧ ∀ u ∈ vs', u ∈ vs ∨ u = v := by
  unfold replaced at h
  split at h
  case isFalse => cases h
  cases h
  exact ⟨by simpa using hl, fun u hu => List.mem_or_eq_of_mem_set hu⟩

theorem sizeTerm_holds {t : Term} {n : Nat} (h : (n : Int) = E.int t) (hn : n ≤ 0x7FFFFFC7) : E.prop (sizeTerm t) := by
  simp only [sizeTerm, Env.prop, Env.int]; omega

theorem placeAt_sound {t : Term} {v : SVal} {front : List SVal} {k : List SVal → SWorld → VC} (js : List Nat) {w : SWorld} (hp : PathOk E w.path)
    (hjs : ∀ j, j < front.length → j ∉ js → E.int t ≠ j) (h : (placeAt t v front js w k).holds E) :
    ∃ front' w', w.Same w' ∧ PathOk E w'.path ∧ (k front' w').holds E ∧ (∀ u ∈ front', u ∈ front ∨ u = v) ∧
      ∀ (j : Nat) u, front'[j]? = some u → (E.int t = j ∧ u = v) ∨ (E.int t ≠ j ∧ front[j]? = some u) := by
  induction js generalizing w with
  | nil => exact ⟨front, w, .refl w, hp, h, fun u hu => .inl hu, fun j u hu => .inr ⟨hjs j (List.getElem?_eq_some_iff.mp hu).1 (by simp), hu⟩⟩
  | cons i js ih =>
    obtain ⟨b, w1, hs, hp1, hb, h⟩ := branch_sound hp h
    rw [prop_mkEq] at hb
    have hlit : E.int (.lit (i : Int)) = i := by simp only [Env.int]
    rw [hlit] at hb
    cases b with
    | true =>
      have hi := hb.mp rfl
      refine ⟨_, w1, hs, hp1, h, fun u hu => List.mem_or_eq_of_mem_set hu, fun j u hu => ?_⟩
      rw [List.getElem?_set] at hu
      by_cases e : i = j
      · subst e
        simp only [ite_true] at hu
        split at hu <;> cases hu
        exact .inl ⟨hi, rfl⟩
      · rw [ite_eq_right e] at hu
        exact .inr ⟨by omega, hu⟩
    | false =>
      obtain ⟨front', w2, h1, h2, h3, h4, h5⟩ := ih hp1 (fun j hj hn => by
        by_cases e : j = i
        · subst e; simpa using hb
        · exact hjs j hj (by simp [e, hn])) h
      exact ⟨front', w2, hs.trans h1, h2, h3, h4, h5⟩

theorem grownOf_eq {w : SWorld} {v : SVal} {n : Nat} {e : Kind} {length : Term} {front : List SVal} (h : grownOf w v = some (n, e, length, front)) :
    v = .new n ∧ w.news[n]? = some (.grown e length front) := by
  unfold grownOf at h
  split at h
  · split at h <;> cases h
    rename_i hn; exact ⟨rfl, hn⟩
  · cases h

/-- A list that a loop changes, after one more change: what `g` makes of the entries differs only at the position, and there it is the value. -/
theorem changeGrownVC_sound {elem e : Kind} {v : SVal} {position allowed length length' : Term} {front : List SVal} {n : Nat} {w : SWorld} {W : World} {k : SWorld → VC}
    (hr : Rep E w W) (hv : v.Ok E w.news.length) (hn : w.news[n]? = some (.grown e length front))
    (h : (changeGrownVC E.image E.params elem v position allowed length' w k (n, e, length, front)).holds E) :
    ∃ vs w', listEntries W.heap (E.world.heap.length + n) elem = some vs ∧ listTakes W.heap elem (v.den E) = true ∧ (vs.length : Int) = E.int length ∧ E.prop allowed ∧
      (∀ (g : Obj → Obj) (vs' : List Value), g (.items true elem vs) = .items true elem vs' → (vs'.length : Int) = E.int length' → vs'.length ≤ 0x7FFFFFC7 →
        (∀ j : Nat, j < vs'.length → vs'[j]? = if E.int position = j then some (v.den E) else vs[j]?) → (∀ j : Nat, j < vs'.length → E.int position ≠ j → j < vs.length) →
        Rep E w' { W with heap := W.heap.modify (E.world.heap.length + n) g }) ∧
      w'.news.length = w.news.length ∧ (k w').holds E := by
  unfold changeGrownVC at h
  simp only at h
  split at h
  case isFalse => exact h.elim
  rename_i hcond
  obtain ⟨rfl, htakes⟩ := hcond
  split at h
  case h_2 => exact h.elim
  rename_i ok hok
  obtain ⟨O, hO, vs, rfl, hlen, hmax, hfront⟩ := hr.news n _ hn
  obtain ⟨hp, h⟩ := need_sound (h (sizeTerm_holds hlen hmax))
  obtain ⟨hallowed, h⟩ := need_sound h
  have hnl : n < w.news.length := (List.getElem?_eq_some_iff.mp hn).1
  have hoks : ∀ u ∈ front, u.Ok E w.news.length := hr.newsOk _ (List.mem_of_getElem? hn)
  obtain ⟨front', w1, hs, hp1, h, hmem, hat⟩ := placeAt_sound _ hr.path (fun j hj hn => absurd (List.mem_range.mpr hj) hn) h
  have hr1 := hr.same hs hp1
  refine ⟨vs, _, by simp only [listEntries, hO, ite_true], listTakes_sound hr hv htakes (accept_sound hok hp), hlen, hallowed, fun g vs' hg hl hm hsame hin => ?_, by simp [hs.news], h⟩
  have hrep : (SObj.grown e length' front').Rep E E.image (g (.items true e vs)) := ⟨vs', hg, hl, hm, fun j u hu hj => ?_⟩
  · exact hr1.replace (g := g) (by rw [hs.news]; exact hnl) hO hrep (by rw [hs.news]; exact fun u hu => (hmem u hu).elim (hoks u) (fun e => e ▸ hv))
  rw [hsame j hj]
  rcases hat j u hu with ⟨h1, rfl⟩ | ⟨h1, h2⟩
  · rw [ite_eq_left h1]
  · rw [ite_eq_right h1]; exact hfront j u h2 (hin j hj h1)

/-- `Add` to a list of the run. -/
theorem addVC_sound {elem : Kind} {v target : SVal} {w : SWorld} {W : World} {k : SWorld → VC} (hr : Rep E w W) (hv : v.Ok E w.news.length)
    (h : (addVC E.image E.params elem v target w k).holds E) :
    ∃ a vs w', target.den E = .ref (some a) ∧ listEntries W.heap a elem = some vs ∧ listTakes W.heap elem (v.den E) = true ∧ vs.length < 0x7FFFFFC7 ∧
      Rep E w' { W with heap := W.heap.modify a (addEntry · (v.den E)) } ∧ w'.news.length = w.news.length ∧ (k w').holds E := by
  unfold addVC at h
  split at h
  · rename_i n e length front hg
    obtain ⟨rfl, hn⟩ := grownOf_eq hg
    obtain ⟨vs, w', h1, h2, h3, h4, h5, h6, h7⟩ := changeGrownVC_sound hr hv hn h
    have hlit (z : Int) : E.int (.lit z) = z := by simp only [Env.int]
    rw [prop_mkLt, hlit] at h4
    refine ⟨_, vs, w', rfl, h1, h2, by omega, h5 _ (vs ++ [v.den E]) rfl ?_ ?_ (fun j hj => ?_) (fun j hj hp => ?_), h6, h7⟩
    · rw [int_mkAdd, hlit]; simp only [List.length_append, List.length_cons, List.length_nil]; omega
    · simp only [List.length_append, List.length_cons, List.length_nil]; omega
    · simp only [List.length_append, List.length_cons, List.length_nil] at hj
      split
      · rename_i hp; have : j = vs.length := by omega
        subst this; simp
      · rename_i hp; rw [List.getElem?_append_left (by omega)]
    · simp only [List.length_append, List.length_cons, List.length_nil] at hj; omega
  · obtain ⟨a, vs, vs', w', h1, h2, h3, h4, h5, h6, h7⟩ := changeListVC_sound hr hv added_ok h
    unfold added at h4
    split at h4
    case isFalse => cases h4
    rename_i hlt
    cases h4
    exact ⟨a, _, w', h1, h2, h3, by simpa using hlt, h5 _ (by simp only [addEntry, List.map_append, List.map_cons, List.map_nil]), h6, h7⟩

/-- The indexer, writing, for a list of the run. -/
theorem setVC_sound {elem : Kind} {v target : SVal} {t : Term} {w : SWorld} {W : World} {k : SWorld → VC} (hr : Rep E w W) (hv : v.Ok E w.news.length) (ht : In32 (E.int t))
    (h : (setVC E.image E.params elem v target t w k).holds E) :
    ∃ a vs w', target.den E = .ref (some a) ∧ listEntries W.heap a elem = some vs ∧ listTakes W.heap elem (v.den E) = true ∧ (BitVec.ofInt 32 (E.int t)).toNat < vs.length ∧
      Rep E w' { W with heap := W.heap.modify a (setEntry · (BitVec.ofInt 32 (E.int t)).toNat (v.den E)) } ∧ w'.news.length = w.news.length ∧ (k w').holds E := by
  have hidx := toNat_ofInt32 (E.int t)
  unfold In32 at ht
  have hlit (z : Int) : E.int (.lit z) = z := by simp only [Env.int]
  unfold setVC at h
  split at h
  · rename_i n e length front hg
    obtain ⟨rfl, hn⟩ := grownOf_eq hg
    obtain ⟨vs, w', h1, h2, h3, h4, h5, h6, h7⟩ := changeGrownVC_sound hr hv hn h
    rw [prop_mkAnd, prop_mkLe, prop_mkLt, hlit] at h4
    have hat : ((BitVec.ofInt 32 (E.int t)).toNat : Int) = E.int t := by omega
    generalize (BitVec.ofInt 32 (E.int t)).toNat = m at hat ⊢
    refine ⟨_, vs, w', rfl, h1, h2, by omega, h5 _ (vs.set m (v.den E)) rfl (by simpa using h3) ?_ (fun j hj => ?_) (fun j hj _ => by simpa using hj), h6, h7⟩
    · obtain ⟨O, hO, us, rfl, _, hmax, _⟩ := hr.news n _ hn
      simp only [listEntries, hO] at h1
      split at h1 <;> cases h1
      simpa using hmax
    · simp only [List.length_set] at hj
      rw [List.getElem?_set]
      by_cases e : m = j
      · subst e; rw [ite_eq_left rfl, ite_eq_left hj, ite_eq_left (by omega)]
      · rw [ite_eq_right e, ite_eq_right (by omega)]
  · split at h
    case h_2 => exact h.elim
    rename_i z
    rw [hlit] at hidx ht ⊢
    obtain ⟨a, vs, vs', w', h1, h2, h3, h4, h5, h6, h7⟩ := changeListVC_sound hr hv replaced_ok h
    unfold replaced at h4
    split at h4
    case isFalse => cases h4
    rename_i hlt
    cases h4
    have e : (BitVec.ofInt 32 z).toNat = z.toNat := by omega
    rw [e]
    exact ⟨a, _, w', h1, h2, h3, by simpa using hlt.2, h5 _ (by simp only [setEntry, List.map_set]), h6, h7⟩

/-- One more object. -/
theorem Rep.new {w : SWorld} {W : World} (hr : Rep E w W) {o : SObj} {O : Obj} (ho : o.Rep E E.image O)
    (hok : o.Ok E w.news.length) : Rep E { w with news := w.news ++ [o] } { W with heap := W.heap ++ [O] } where
  size := by simp [hr.size, Nat.add_assoc]
  old := fun a exact types vs ha => by
    have hlt : a < E.world.heap.length := (List.getElem?_eq_some_iff.mp ha).1
    obtain ⟨vs', h1, h2⟩ := hr.old a _ _ _ ha
    exact ⟨vs', by rw [List.getElem?_append_left (by rw [hr.size]; omega)]; exact h1, h2⟩
  delegates := fun a t m ha => by
    have hlt : a < E.world.heap.length := (List.getElem?_eq_some_iff.mp ha).1
    rw [List.getElem?_append_left (by rw [hr.size]; omega)]; exact hr.delegates a t m ha
  arrays := fun a b t m ha => by
    have hlt : a < E.world.heap.length := (List.getElem?_eq_some_iff.mp ha).1
    rw [List.getElem?_append_left (by rw [hr.size]; omega)]; exact hr.arrays a b t m ha
  iterators := fun a xs ha => by
    have hlt : a < E.world.heap.length := (List.getElem?_eq_some_iff.mp ha).1
    rw [List.getElem?_append_left (by rw [hr.size]; omega)]; exact hr.iterators a xs ha
  comparers := fun a t m ha => by
    have hlt : a < E.world.heap.length := (List.getElem?_eq_some_iff.mp ha).1
    rw [List.getElem?_append_left (by rw [hr.size]; omega)]; exact hr.comparers a t m ha
  news := fun n o' hn => by
    by_cases e : n < w.news.length
    · rw [List.getElem?_append_left e] at hn
      rw [List.getElem?_append_left (by rw [hr.size]; omega)]; exact hr.news n o' hn
    · have hn' := (List.getElem?_eq_some_iff.mp hn).1
      simp only [List.length_append, List.length_cons, List.length_nil] at hn'
      have : n = w.news.length := by omega
      subst this
      simp only [List.getElem?_concat_length, Option.some.injEq] at hn; subst hn
      exact ⟨O, by rw [← hr.size]; simp, ho⟩
  statics := hr.statics
  newsOk := fun o' ho' => by
    simp only [List.length_append, List.length_cons, List.length_nil]
    rcases List.mem_append.mp ho' with h | h
    · exact (hr.newsOk o' h).mono (by omega)
    · rw [List.mem_singleton.mp h]; exact hok.mono (by omega)
  writesOk := fun e he => (hr.writesOk e he).mono (by simp)
  staticsOk := fun e he => (hr.staticsOk e he).mono (by simp)
  path := hr.path
  rule := hr.rule
  texts := hr.texts

end Selvage.Program
