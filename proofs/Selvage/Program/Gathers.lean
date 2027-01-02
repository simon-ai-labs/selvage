import Selvage.Program.Scans

/-!
# What an end of a query puts into its result (ADR-75)

`ToArray` and `ToList` of `Enumerable` are methods of the image that hand the query to one loop, which the extractor writes: it asks the query how many positions there are, and then at each
position, from the first one on, whether there is an entry and which one. `gatherOf` recognises that loop by its code. `gather_sound` says once, for every length and for every query that answers,
what the new array or list holds. Nothing here is trusted: a method that is not recognised is followed like any other.
-/

namespace Selvage.Program
open Selvage

/-- What the loop calls: the two virtual methods of the query, the field with the entry it has found, and the two members that make the result. -/
structure Gather where
  list : Bool
  elem : Kind
  length : Nat
  take : Nat
  current : Nat
  make : Nat
  add : Nat
  deriving DecidableEq, Repr

def gatherCode (g : Gather) : List (Nat × Instr × Nat) := [
    (0, .core (.ldarg 0), 1), (1, .callvirt g.length, 6), (6, .stloc 0, 7), (7, .call g.make, 12), (12, .stloc 2, 13), (13, .core (.ldcI4 0), 14), (14, .stloc 1, 15),
    (15, .ldloc 1, 16), (16, .ldloc 0, 17), (17, .core (.bcmp .ge 46), 19), (19, .core (.ldarg 0), 20), (20, .ldloc 1, 21), (21, .callvirt g.take, 26), (26, .core (.brfalse 40), 28),
    (28, .ldloc 2, 29), (29, .core (.ldarg 0), 30), (30, .ldfld g.current, 35), (35, .call g.add, 40),
    (40, .ldloc 1, 41), (41, .core (.ldcI4 1), 42), (42, .core (.binop .add), 43), (43, .stloc 1, 44), (44, .core (.br 15), 46), (46, .ldloc 2, 47), (47, .core .ret, 48)]

def gatherLocals (g : Gather) : List Kind := [.int32, .int32, .items g.list g.elem]

structure IsGather (p : Program) (t : Nat) (g : Gather) (m : Method) (c : Code) (ml mt : Method) : Prop where
  method : p.image.method t = some m
  code : assoc p.codes t = some c
  params : m.params = [.ref none]
  locals : m.locals = gatherLocals g
  returns : m.returns = some (.items g.list g.elem)
  instrs : c.instrs = gatherCode g
  isLength : p.image.method g.length = some ml
  lengthParams : ml.params.length = 1
  isTake : p.image.method g.take = some mt
  takeParams : mt.params.length = 2
  noMake : p.image.method g.make = none
  isMake : assoc p.image.externals g.make = some (.sequenceNew g.list g.elem)
  noAdd : p.image.method g.add = none
  isAdd : assoc p.image.externals g.add = some (.sequenceAdd g.elem)

def isGather (p : Program) (t : Nat) (g : Gather) (m : Method) (c : Code) (ml mt : Method) : Bool :=
  p.image.method t == some m && assoc p.codes t == some c && m.params == [.ref none] && m.locals == gatherLocals g && m.returns == some (.items g.list g.elem) && c.instrs == gatherCode g &&
  p.image.method g.length == some ml && ml.params.length == 1 && p.image.method g.take == some mt && mt.params.length == 2 &&
  p.image.method g.make == none && assoc p.image.externals g.make == some (.sequenceNew g.list g.elem) && p.image.method g.add == none && assoc p.image.externals g.add == some (.sequenceAdd g.elem)

theorem isGather_sound {p : Program} {t : Nat} {g : Gather} {m : Method} {c : Code} {ml mt : Method} (h : isGather p t g m c ml mt = true) : IsGather p t g m c ml mt := by
  simp only [isGather, Bool.and_eq_true, beq_iff_eq] at h
  obtain ⟨⟨⟨⟨⟨⟨⟨⟨⟨⟨⟨⟨⟨h1, h2⟩, h3⟩, h4⟩, h5⟩, h6⟩, h7⟩, h8⟩, h9⟩, h10⟩, h11⟩, h12⟩, h13⟩, h14⟩ := h
  exact ⟨h1, h2, h3, h4, h5, h6, h7, h8, h9, h10, h11, h12, h13, h14⟩

/-- The loop the method is, with the two methods of the query it calls. -/
def gatherOf (p : Program) (t : Nat) : Option (Gather × Method × Method) :=
  match p.image.method t, assoc p.codes t with
  | some m, some c => match m.returns, c.instrs with
    | some (.items list elem), [_, (_, .callvirt length, _), _, (_, .call make, _), _, _, _, _, _, _, _, _, (_, .callvirt take, _), _, _, _, (_, .ldfld current, _), (_, .call add, _), _, _, _, _, _, _, _] =>
      match p.image.method length, p.image.method take with
      | some ml, some mt => if isGather p t ⟨list, elem, length, take, current, make, add⟩ m c ml mt then some (⟨list, elem, length, take, current, make, add⟩, ml, mt) else none
      | _, _ => none
    | _, _ => none
  | _, _ => none

theorem gatherOf_sound {p : Program} {t : Nat} {g : Gather} {ml mt : Method} (h : gatherOf p t = some (g, ml, mt)) : ∃ m c, IsGather p t g m c ml mt := by
  unfold gatherOf at h
  split at h
  case h_2 => cases h
  rename_i m c _ _
  split at h
  case h_2 => cases h
  split at h
  case h_2 => cases h
  split at h
  case isFalse => cases h
  rename_i hg
  cases h
  exact ⟨m, c, isGather_sound hg⟩

/-- What the result holds after the positions before `n`: in their order the values of those where there is an entry. -/
def gathered (f : Nat → Bool) (v : Nat → Value) (n : Nat) : List Value := ((List.range n).filter f).map v

theorem gathered_next (f : Nat → Bool) (v : Nat → Value) (n : Nat) : gathered f v (n + 1) = gathered f v n ++ if f n then [v n] else [] := by
  unfold gathered
  rw [List.range_succ, List.filter_append, List.map_append]
  cases h : f n <;> simp [h]

theorem gathered_length (f : Nat → Bool) (v : Nat → Value) (n : Nat) : (gathered f v n).length = (List.range n).countP f := by
  unfold gathered; rw [List.length_map, List.countP_eq_length_filter]

theorem gather_sound {p : Program} {t : Nat} {g : Gather} {m : Method} {c : Code} {ml mt : Method} (hs : IsGather p t g m c ml mt) {I : World → List Value → Prop} {A q N : Nat}
    {f : Nat → Bool} {v : Nat → Value} {P : Nat → Prop} {W : World} (hN : N ≤ 0x7FFFFFC7)
    (hlen : ∃ tl d n W1, p.image.dispatch W.heap ml q = some tl ∧ enter p tl [.ref (some q)] = some d ∧ run p n d W = .returned (some (int N)) W1 ∧ W1.heap.length = A ∧
      I { W1 with heap := W1.heap ++ [.items g.list g.elem []] } [])
    (htake : ∀ i < N, ∀ W vs, I W vs → ∃ tk d n W', p.image.dispatch W.heap mt q = some tk ∧ enter p tk [.ref (some q), int i] = some d ∧
      run p n d W = .returned (some (.num (Cil.flag (f i)))) W' ∧ I W' vs ∧ (f i = true → p.image.load W'.heap q g.current = some (v i) ∧ g.elem.accepts (v i) = true ∧ P i))
    (hadd : ∀ W vs u, I W vs → W.heap[A]? = some (.items g.list g.elem vs) ∧ I { W with heap := W.heap.set A (.items g.list g.elem (vs ++ [u])) } (vs ++ [u])) :
    ∃ d n W', enter p t [.ref (some q)] = some d ∧ run p n d W = .returned (some (.ref (some A))) W' ∧ I W' (gathered f v N) ∧ ∀ i < N, f i = true → P i := by
  let args : List Value := [.ref (some q)]
  have henter : enter p t args = some ⟨m, c, args, [.num (.i32 0), .num (.i32 0), .ref none], [], 0⟩ := by
    simp only [enter, hs.method, hs.code, hs.params, hs.locals, gatherLocals, args, acceptAll, Kind.accepts, Bool.and_self, ite_true]; rfl
  let Q : Option Value → World → Prop := fun u W' => u = some (.ref (some A)) ∧ I W' (gathered f v N) ∧ ∀ i < N, f i = true → P i
  suffices hret : Returns p Q ⟨m, c, args, [.num (.i32 0), .num (.i32 0), .ref none], [], 0⟩ W by
    obtain ⟨n, u, W', hrun, rfl, h1⟩ := hret
    exact ⟨_, n, W', henter, hrun, h1⟩
  have hc := hs.instrs
  have h1 := hs.params; have h2 := hs.locals; have h3 := hs.returns
  have hmake := hs.noMake; have hmake' := hs.isMake; have hadd1 := hs.noAdd; have hadd2 := hs.isAdd
  have hl1 := hs.isLength; have hl2 := hs.lengthParams; have ht1 := hs.isTake; have ht2 := hs.takeParams
  clear hs henter
  obtain ⟨n0, instrs, regions, pending⟩ := c
  simp only at hc; subst hc
  obtain ⟨tk, ow, st, vi, ps, rs, lt, ls, bd⟩ := m
  simp only at h1 h2 h3; subst h1 h2 h3
  let M : Method := ⟨tk, ow, st, vi, [.ref none], some (.items g.list g.elem), lt, gatherLocals g, bd⟩
  let C : Code := ⟨n0, gatherCode g, regions, pending⟩
  let at_ (i : Nat) : Frame := ⟨M, C, args, [int N, int i, .ref (some A)], [], 15⟩
  have loop : ∀ n fr U, (∃ i, i ≤ N ∧ n = N - i ∧ fr = at_ i ∧ I U (gathered f v i) ∧ ∀ j < i, f j = true → P j) → Returns p Q fr U := by
    refine loop_rule _ ?_
    rintro _ _ U ⟨i, hi, rfl, rfl, hU, hP⟩
    have test {fr V} (h : Reaches p { at_ i with pc := if decide (N ≤ i) then 46 else 19 } U fr V) : Reaches p (at_ i) U fr V :=
      .next rfl (.next rfl (go_on (.core (.bcmp .ge 46)) 19 rfl (by simp only [exec, int_ge (Nat.le_trans hi hN) hN]) h))
    by_cases hlt : i < N
    · right
      rw [show decide (N ≤ i) = false by simp [hlt]] at test
      obtain ⟨tk', d, n, U', hd, he, hr, hU', hv⟩ := htake i hlt U _ hU
      have hnext := gathered_next f v i
      have later (h : f i = true → P i) : ∀ j < i + 1, f j = true → P j := fun j hj => by
        rcases Nat.lt_succ_iff_lt_or_eq.mp hj with hj | rfl
        · exact hP j hj
        · exact h
      have taken {fr V} (h : Reaches p { at_ i with stack := [.num (Cil.flag (f i))], pc := 26 } U' fr V) : Reaches p (at_ i) U fr V := by
        refine test (.next rfl (.next rfl (.call (c := d) (w1 := U) (r := { at_ i with pc := 26 }) (made := none) (n := n) ?_ hr h)))
        simp only [step, at_, C, show fetch (gatherCode g) 21 = some (.callvirt g.take, 26) from rfl, exec, ht1, ht2]
        rw [show popArgs 2 [int i, .ref (some q)] = some ([.ref (some q), int i], []) from rfl]
        simp only [hd, he]
      cases hb : f i
      · rw [hb] at taken
        simp only [hb, Bool.false_eq_true, ite_false, List.append_nil] at hnext
        refine ⟨_, at_ (i + 1), U', ?_, ⟨i + 1, hlt, rfl, rfl, by rw [hnext]; exact hU', later (by simp [hb])⟩, taken (go_on (.core (.brfalse 40)) 28 rfl (by simp only [exec, flag_zero]; rfl) ?_)⟩
        · omega
        refine .next rfl (.next rfl (.next rfl (.next rfl (.next rfl ?_))))
        simp only [at_]; rw [int_next]; exact .refl
      · rw [hb] at taken
        simp only [hb, ite_true] at hnext
        obtain ⟨hload, hacc, hPi⟩ := hv hb
        obtain ⟨hheap, hI⟩ := hadd U' _ (v i) hU'
        refine ⟨_, at_ (i + 1), _, ?_, ⟨i + 1, hlt, rfl, rfl, by rw [hnext]; exact hI, later fun _ => hPi⟩, taken (go_on (.core (.brfalse 40)) 28 rfl (by simp only [exec, flag_zero]; rfl) ?_)⟩
        · omega
        refine .next rfl (.next rfl (go_on (.ldfld g.current) 35 rfl (by simp only [exec]; rw [show p.image.load U'.heap q g.current = _ from hload]) (go_on (f' := { at_ i with pc := 40 }) (w' := { U' with heap := U'.heap.set A (.items g.list g.elem (gathered f v i ++ [v i])) }) (.call g.add) 40 rfl ?_ ?_)))
        · have hlen : (gathered f v i).length < 0x7FFFFFC7 := by
            rw [gathered_length]
            have := List.countP_le_length (p := f) (l := List.range i); rw [List.length_range] at this; omega
          simp only [exec, hadd1, hadd2, hheap, hacc, hlen, and_self, ite_true]; rfl
        refine .next rfl (.next rfl (.next rfl (.next rfl (.next rfl ?_))))
        simp only [at_]; rw [int_next]; exact .refl
    · left
      obtain rfl : i = N := by omega
      refine .of_reaches (test (by rw [show decide (i ≤ i) = true by simp]; exact .next rfl .refl)) ⟨1, _, U, rfl, rfl, hU, hP⟩
  obtain ⟨tl, d, n, W1, hd, he, hr, hA, hI⟩ := hlen
  refine .of_reaches ?_ (loop _ _ _ ⟨0, Nat.zero_le _, rfl, rfl, hI, fun _ h => absurd h (Nat.not_lt_zero _)⟩)
  refine .next rfl (.call (c := d) (w1 := W) (r := ⟨M, C, args, [.num (.i32 0), .num (.i32 0), .ref none], [], 6⟩) (made := none) (n := n) ?_ hr (.next rfl ?_))
  · simp only [step, show fetch (gatherCode g) 1 = some (.callvirt g.length, 6) from rfl, exec, hl1, hl2]
    rw [show popArgs 1 [Value.ref (some q)] = some ([.ref (some q)], []) from rfl]
    simp only [hd, he]; rfl
  refine go_on (f' := ⟨M, C, args, [int N, .num (.i32 0), .ref none], [.ref (some A)], 12⟩) (w' := { W1 with heap := W1.heap ++ [.items g.list g.elem []] }) (.call g.make) 12 rfl ?_ ?_
  · simp only [exec, hmake, hmake', hA]; rfl
  refine .next (f' := ⟨M, C, args, [int N, .num (.i32 0), .ref (some A)], [], 13⟩) rfl ?_
  refine .next rfl ?_
  refine .next rfl ?_
  exact .refl

end Selvage.Program
