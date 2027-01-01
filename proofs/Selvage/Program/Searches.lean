import Selvage.Program.Common

/-!
# Calls that go through an array or a list (ADR-74)

`Count(p)`, `First(p)` and `FirstOrDefault(p)` of `Enumerable` are methods of the image with an ordinary loop, written by the extractor. `searchOf` recognises them by
their code. `search_sound` says once, for every length and for every condition that answers, what such a method returns: so nobody has to write the invariant of its loop, and the proof
search puts the result in the place of the call. Nothing here is trusted: a method that is not recognised is followed like any other.
-/

namespace Selvage.Program
open Selvage

/-! ## More fuel -/

theorem runAll_more {go go' : Frame → World → Res} (h : ∀ f w v w', go f w = .returned v w' → go' f w = .returned v w') :
    ∀ (cs : List Frame) (w : World) (v : Option Value) (w' : World), runAll go cs w = .returned v w' → runAll go' cs w = .returned v w'
  | [], _, _, _, hr => hr
  | c :: cs, w, v, w', hr => by
    simp only [runAll] at hr ⊢
    cases hc : go c w with
    | returned a b =>
      rw [hc] at hr; rw [h _ _ _ _ hc]
      revert hr
      split
      · rename_i e; cases e
        split
        · exact id
        split
        · exact id
        · exact runAll_more h cs _ v w'
      · intro hr; cases hr
      · rename_i e; exact id
    | threw => rw [hc] at hr; cases hr
    | stuck => rw [hc] at hr; cases hr
    | outOfFuel => rw [hc] at hr; cases hr

/-! ## Runs in parts -/

def Returns (p : Program) (Q : Option Value → World → Prop) (f : Frame) (w : World) : Prop :=
  ∃ fuel v w', run p fuel f w = .returned v w' ∧ Q v w'

/-- Whole steps of one frame; a call counts as one step once it has returned. -/
inductive Reaches (p : Program) : Frame → World → Frame → World → Prop where
  | refl {f w} : Reaches p f w f w
  | next {f w f' w' g u} : step p f w = .next f' w' → Reaches p f' w' g u → Reaches p f w g u
  | call {f w c w1 r made n v w2 g u} : step p f w = .call c w1 r made → run p n c w1 = .returned v w2 →
      Reaches p (r.push (made.or v)) w2 g u → Reaches p f w g u
  | all {f w cs w1 r n v w2 g u} : step p f w = .all cs w1 r → runAll (run p n) cs w1 = .returned v w2 →
      Reaches p (r.push v) w2 g u → Reaches p f w g u

theorem Reaches.trans {p : Program} {f w g u h v} (a : Reaches p f w g u) (b : Reaches p g u h v) : Reaches p f w h v := by
  induction a with
  | refl => exact b
  | next hs _ ih => exact .next hs (ih b)
  | call hs hc _ ih => exact .call hs hc (ih b)
  | all hs hc _ ih => exact .all hs hc (ih b)

theorem Returns.of_reaches {p : Program} {Q f w g u} (h : Reaches p f w g u) (hg : Returns p Q g u) : Returns p Q f w := by
  induction h with
  | refl => exact hg
  | next hs _ ih =>
    obtain ⟨n, v, w', hr, hq⟩ := ih hg
    exact ⟨n + 1, v, w', by simp only [run, hs]; exact hr, hq⟩
  | call hs hc _ ih =>
    rename_i n _ _ _ _ _
    obtain ⟨m, v, w', hr, hq⟩ := ih hg
    refine ⟨(n + m) + 1, v, w', ?_, hq⟩
    simp only [run, hs]
    rw [run_more hc m]
    simp only
    rw [Nat.add_comm]; exact run_more hr n
  | all hs hc _ ih =>
    rename_i n _ _ _ _ _
    obtain ⟨m, v, w', hr, hq⟩ := ih hg
    refine ⟨(n + m) + 1, v, w', ?_, hq⟩
    simp only [run, hs]
    rw [runAll_more (fun _ _ _ _ h => run_more h m) _ _ _ _ hc]
    simp only
    rw [Nat.add_comm]; exact run_more hr n

/-- From every state of the invariant the frame returns with `Q`, or it reaches the invariant again with a smaller measure. -/
theorem loop_rule {p : Program} {Q : Option Value → World → Prop} (I : Nat → Frame → World → Prop)
    (body : ∀ n f w, I n f w → Returns p Q f w ∨ ∃ m g u, m < n ∧ I m g u ∧ Reaches p f w g u) :
    ∀ n f w, I n f w → Returns p Q f w := by
  intro n; induction n using Nat.strongRecOn with
  | _ n ih =>
    intro f w h
    rcases body n f w h with hr | ⟨m, g, u, hm, hi, hreach⟩
    · exact hr
    · exact .of_reaches hreach (ih m hm g u hi)

/-! ## The code -/

inductive SearchKind where
  | count | first | orDefault
  deriving DecidableEq, Repr

/-- The code of the method: `length`, `entry` and `invoke` are the tokens it calls. Both arguments are asked for null, the source first. The length is read once, and each entry when its turn
    comes. -/
def searchCode (kind : SearchKind) (length entry invoke : Nat) : List (Nat × Instr × Nat) := [
    (0, .core (.ldarg 0), 1), (1, .core (.brtrue 9), 3), (3, .throwNew .argumentNull, 8), (8, .throw, 9), (9, .core (.ldarg 1), 10), (10, .core (.brtrue 18), 12),
    (12, .throwNew .argumentNull, 17), (17, .throw, 18), (18, .core (.ldarg 0), 19), (19, .callvirt length, 24), (24, .stloc 0, 25), (25, .core (.ldcI4 0), 26), (26, .stloc 1, 27)] ++
  match kind with
  | .count => [
    (27, .core (.ldcI4 0), 28), (28, .stloc 2, 29), (29, .ldloc 1, 30), (30, .ldloc 0, 31), (31, .core (.bcmp .ge 58), 33),
    (33, .core (.ldarg 1), 34), (34, .core (.ldarg 0), 35), (35, .ldloc 1, 36), (36, .callvirt entry, 41), (41, .callvirt invoke, 46), (46, .core (.brfalse 52), 48),
    (48, .ldloc 2, 49), (49, .core (.ldcI4 1), 50), (50, .core (.binop .add), 51), (51, .stloc 2, 52), (52, .ldloc 1, 53), (53, .core (.ldcI4 1), 54),
    (54, .core (.binop .add), 55), (55, .stloc 1, 56), (56, .core (.br 29), 58), (58, .ldloc 2, 59), (59, .core .ret, 60)]
  | _ => [
    (27, .ldloc 1, 28), (28, .ldloc 0, 29), (29, .core (.bcmp .ge 56), 31), (31, .core (.ldarg 0), 32), (32, .ldloc 1, 33), (33, .callvirt entry, 38), (38, .stloc 2, 39),
    (39, .core (.ldarg 1), 40), (40, .ldloc 2, 41), (41, .callvirt invoke, 46), (46, .core (.brfalse 50), 48), (48, .ldloc 2, 49), (49, .core .ret, 50),
    (50, .ldloc 1, 51), (51, .core (.ldcI4 1), 52), (52, .core (.binop .add), 53), (53, .stloc 1, 54), (54, .core (.br 27), 56)] ++
    match kind with
    | .first => [(56, .throwNew .invalidOperation, 61), (61, .throw, 62)]
    | _ => [(56, .ldloc 3, 57), (57, .core .ret, 58)]

def searchLocals (kind : SearchKind) (elem : Kind) : List Kind := match kind with
  | .count => [.int32, .int32, .int32]
  | .first => [.int32, .int32, elem]
  | .orDefault => [.int32, .int32, elem, elem]

def searchReturns (kind : SearchKind) (elem : Kind) : Kind := if kind = .count then .int32 else elem

/-- What the calls of the code name, if it is the code of this method. -/
structure IsSearch (p : Program) (t : Nat) (kind : SearchKind) (elem : Kind) (m : Method) (c : Code) (length entry invoke : Nat) (arg : Kind) : Prop where
  method : p.image.method t = some m
  code : assoc p.codes t = some c
  params : m.params = [.ref none, .ref none]
  locals : m.locals = searchLocals kind elem
  returns : m.returns = some (searchReturns kind elem)
  blank : (searchLocals kind elem).all (fun k => !k.isStruct p.image.structs && k != .builder && k.accepts k.zero) = true
  instrs : c.instrs = searchCode kind length entry invoke
  noLength : p.image.method length = none
  isLength : assoc p.image.externals length = some .sequenceLength
  noEntry : p.image.method entry = none
  isEntry : assoc p.image.externals entry = some (.sequenceItem elem)
  noInvoke : p.image.method invoke = none
  isInvoke : assoc p.image.externals invoke = some (.delegateInvoke [arg] (some .bool))

def isSearch (p : Program) (t : Nat) (kind : SearchKind) (elem : Kind) (m : Method) (c : Code) (length entry invoke : Nat) (arg : Kind) : Bool :=
  p.image.method t == some m && assoc p.codes t == some c && m.params == [.ref none, .ref none] && m.locals == searchLocals kind elem && m.returns == some (searchReturns kind elem) &&
  (searchLocals kind elem).all (fun k => !k.isStruct p.image.structs && k != .builder && k.accepts k.zero) && c.instrs == searchCode kind length entry invoke &&
  p.image.method length == none && assoc p.image.externals length == some .sequenceLength && p.image.method entry == none && assoc p.image.externals entry == some (.sequenceItem elem) &&
  p.image.method invoke == none && assoc p.image.externals invoke == some (.delegateInvoke [arg] (some .bool))

theorem isSearch_sound {p : Program} {t : Nat} {kind : SearchKind} {elem : Kind} {m : Method} {c : Code} {length entry invoke : Nat} {arg : Kind}
    (h : isSearch p t kind elem m c length entry invoke arg = true) : IsSearch p t kind elem m c length entry invoke arg := by
  simp only [isSearch, Bool.and_eq_true, beq_iff_eq] at h
  obtain ⟨⟨⟨⟨⟨⟨⟨⟨⟨⟨⟨⟨h1, h2⟩, h3⟩, h4⟩, h5⟩, h6⟩, h7⟩, h8⟩, h9⟩, h10⟩, h11⟩, h12⟩, h13⟩ := h
  exact ⟨h1, h2, h3, h4, h5, h6, h7, h8, h9, h10, h11, h12, h13⟩

/-- The search the method is, and the type of the entries. -/
def searchOf (p : Program) (t : Nat) : Option (SearchKind × Kind) :=
  match p.image.method t, assoc p.codes t with
  | some m, some c => if m.params != [.ref none, .ref none] then none else
    match c.instrs.filterMap fun (_, i, _) => match i with | .callvirt u => some u | _ => none with
    | [length, entry, invoke] => match assoc p.image.externals entry, assoc p.image.externals invoke with
      | some (.sequenceItem elem), some (.delegateInvoke [arg] _) => ([.count, .first, .orDefault].find? fun kind => isSearch p t kind elem m c length entry invoke arg).map (·, elem)
      | _, _ => none
    | _ => none
  | _, _ => none

theorem searchOf_sound {p : Program} {t : Nat} {kind : SearchKind} {elem : Kind} (h : searchOf p t = some (kind, elem)) :
    ∃ m c length entry invoke arg, IsSearch p t kind elem m c length entry invoke arg := by
  unfold searchOf at h
  split at h
  case h_2 => cases h
  rename_i m c _ _
  split at h
  · cases h
  split at h
  case h_2 => cases h
  rename_i length entry invoke _
  split at h
  case h_2 => cases h
  rename_i elem' arg _ _ _
  simp only [Option.map_eq_some_iff, Prod.mk.injEq] at h
  obtain ⟨kind', hf, rfl, rfl⟩ := h
  exact ⟨m, c, length, entry, invoke, arg, isSearch_sound (by simpa using List.find?_some hf)⟩

/-! ## What it returns -/

/-- The value of a search whose condition answers `f` at each position. -/
def Searched (kind : SearchKind) (elem : Kind) (ys : List Value) (f : Nat → Bool) (v : Value) : Prop :=
  match kind with
  | .count => v = .num (.i32 (.ofNat 32 ((List.range ys.length).countP f)))
  | _ => (∃ j, ys[j]? = some v ∧ f j = true ∧ ∀ i < j, f i = false) ∨ kind = .orDefault ∧ v = elem.zero ∧ ∀ i < ys.length, f i = false

private abbrev int (n : Nat) : Value := .num (.i32 (.ofNat 32 n))

private theorem int_ge {i n : Nat} (hi : i ≤ 0x7FFFFFC7) (hn : n ≤ 0x7FFFFFC7) : compare .ge (int i) (int n) = some (decide (n ≤ i)) := by
  have e {n : Nat} (h : n ≤ 0x7FFFFFC7) : (BitVec.ofNat 32 n).toInt = n := by
    rw [BitVec.toInt_eq_toNat_of_lt] <;> simp only [BitVec.toNat_ofNat] <;> omega
  simp only [compare, Cil.compare, Cil.test, e hi, e hn, Int.ofNat_le]

private theorem int_next (k : Nat) : BitVec.ofNat 32 k + (1 : BitVec 32) = BitVec.ofNat 32 (k + 1) := by rw [BitVec.ofNat_add]; rfl

private theorem countP_next (f : Nat → Bool) (i : Nat) : (List.range (i + 1)).countP f = (List.range i).countP f + if f i then 1 else 0 := by
  rw [List.range_succ, List.countP_append]; simp [List.countP_cons]

private theorem step_at {p : Program} {f : Frame} {w : World} {i : Instr} {next : Nat} (h : fetch f.code.instrs f.pc = some (i, next)) : step p f w = exec p f w next i := by
  simp only [step, h]

/-- One step at an instruction that is not only computed. -/
private theorem go_on {p : Program} {f f' g : Frame} {w w' u : World} (i : Instr) (next : Nat) (hf : fetch f.code.instrs f.pc = some (i, next)) (h : exec p f w next i = .next f' w')
    (hr : Reaches p f' w' g u) : Reaches p f w g u := .next ((step_at hf).trans h) hr

section
variable {p : Program} {t : Nat} {kind : SearchKind} {elem : Kind} {m : Method} {c : Code} {length entry invoke : Nat} {arg : Kind}
  {I : World → Prop} {a d : Nat} {l : Bool} {ys : List Value} {target : Option Nat} {k : Nat} {f : Nat → Bool}

/-- The condition is asked about the entry at position `i`, as one step. -/
private theorem asks (hs : IsSearch p t kind elem m c length entry invoke arg) (hd : ∀ W, I W → W.heap[d]? = some (.delegate target k))
    (hbool : (p.image.method k).any (·.returns == some .bool) = true)
    (hask : ∀ i y, ys[i]? = some y → ∀ W, I W → ∃ g n W', enter p k (bound target ++ [y]) = some g ∧ run p n g W = .returned (some (.num (Cil.flag (f i)))) W' ∧ I W')
    {i : Nat} {y : Value} (hy : ys[i]? = some y) {W : World} (hW : I W) {args locals rest : List Value} {pc next : Nat} (hf : fetch c.instrs pc = some (.callvirt invoke, next)) :
    ∃ W', I W' ∧ Reaches p ⟨m, c, args, locals, y :: .ref (some d) :: rest, pc⟩ W ⟨m, c, args, locals, .num (Cil.flag (f i)) :: rest, next⟩ W' := by
  obtain ⟨g, n, W', hg, hr, hI⟩ := hask i y hy W hW
  refine ⟨W', hI, .call (c := g) (w1 := W) (r := ⟨m, c, args, locals, rest, next⟩) (made := none) (n := n) ?_ hr .refl⟩
  simp only [step, hf]
  have e : popArgs 2 (y :: .ref (some d) :: rest) = some ([.ref (some d), y], rest) := by simp [popArgs]
  simp only [exec, hs.noInvoke, hs.isInvoke, List.length_cons, List.length_nil, Nat.zero_add, e, hd W hW, hbool, ite_true]
  cases target <;> simp only [bound, List.cons_append, List.nil_append] at hg <;> simp only [hg]

private theorem gives {fr : Frame} {W : World} {v : Value} {next : Nat} (hf : fetch fr.code.instrs fr.pc = some (.core .ret, next)) (hr : fr.method.returns = some elem) (hv : elem.accepts v = true)
    (hst : fr.stack = [v]) : run p 1 fr W = .returned (some v) W := by
  simp only [run, step, hf, exec, hr, hst, hv, ite_true]; cases h : fr.code.pending <;> simp only [Frame.handle]

private theorem flag_zero (b : Bool) : isZero (.num (Cil.flag b)) = some (!b) := by cases b <;> rfl

theorem search_sound (h : searchOf p t = some (kind, elem)) (ha : ∀ W, I W → W.heap[a]? = some (.items l elem ys)) (hd : ∀ W, I W → W.heap[d]? = some (.delegate target k))
    (hl : ys.length ≤ 0x7FFFFFC7) (hacc : ∀ y ∈ ys, elem.accepts y = true) (hbool : (p.image.method k).any (·.returns == some .bool) = true)
    (hask : ∀ i y, ys[i]? = some y → ∀ W, I W → ∃ g n W', enter p k (bound target ++ [y]) = some g ∧ run p n g W = .returned (some (.num (Cil.flag (f i)))) W' ∧ I W')
    (hfound : kind = .first → ∃ i < ys.length, f i = true) {W : World} (hW : I W) :
    ∃ g n v W', enter p t [.ref (some a), .ref (some d)] = some g ∧ run p n g W = .returned (some v) W' ∧ I W' ∧ Searched kind elem ys f v := by
  obtain ⟨m, c, length, entry, invoke, arg, hs⟩ := searchOf_sound h
  let args : List Value := [.ref (some a), .ref (some d)]
  have hunset : m.locals.map p.image.unset = (searchLocals kind elem).map Kind.zero := by
    rw [hs.locals]
    refine List.map_congr_left fun k hk => ?_
    have := List.all_eq_true.mp hs.blank k hk
    simp only [Bool.and_eq_true, Bool.not_eq_true', bne_iff_ne] at this
    simp [Image.unset, this.1.1, this.1.2]
  have henter : enter p t args = some ⟨m, c, args, (searchLocals kind elem).map Kind.zero, [], 0⟩ := by
    simp only [enter, hs.method, hs.code, hs.params, hunset, args, acceptAll, Kind.accepts, Bool.and_self, ite_true]
  let Q : Option Value → World → Prop := fun v W' => ∃ v', v = some v' ∧ I W' ∧ Searched kind elem ys f v'
  suffices hret : Returns p Q ⟨m, c, args, (searchLocals kind elem).map Kind.zero, [], 0⟩ W by
    obtain ⟨n, v, W', hrun, v', rfl, h1, h2⟩ := hret
    exact ⟨_, n, v', W', henter, hrun, h1, h2⟩
  -- The entry at a position.
  have item {i : Nat} (hi : i < ys.length) {W : World} (hW : I W) {args locals rest : List Value} {pc next : Nat} (hf : fetch c.instrs pc = some (.callvirt entry, next)) {g : Frame} {U : World}
      (h : Reaches p ⟨m, c, args, locals, ys[i] :: rest, next⟩ W g U) : Reaches p ⟨m, c, args, locals, int i :: .ref (some a) :: rest, pc⟩ W g U := by
    refine go_on _ _ hf ?_ h
    have e : element W.heap l elem a (.ofNat 32 i) = some (some ys[i]) := by
      simp only [element, ha W hW, and_self, ite_true, BitVec.toNat_ofNat, Nat.mod_eq_of_lt (show i < 2 ^ 32 by omega), List.getElem?_eq_getElem hi, hacc _ (List.getElem_mem hi)]
    simp only [exec, hs.noEntry, hs.isEntry, ha W hW, e]
  have hc := hs.instrs
  have size {W : World} (hW : I W) {args locals rest : List Value} {pc next : Nat} (hf : fetch c.instrs pc = some (.callvirt length, next)) {g : Frame} {U : World}
      (h : Reaches p ⟨m, c, args, locals, int ys.length :: rest, next⟩ W g U) : Reaches p ⟨m, c, args, locals, .ref (some a) :: rest, pc⟩ W g U := by
    refine go_on _ _ hf ?_ h
    simp only [exec, hs.noLength, hs.isLength, ha W hW]
  obtain ⟨n0, instrs, regions, pending⟩ := c
  simp only at hc; subst hc
  obtain ⟨tk, ow, st, vi, ps, rs, lt, ls, bd⟩ := m
  have h1 := hs.params; have h2 := hs.locals; have h3 := hs.returns
  simp only at h1 h2 h3; subst h1 h2 h3
  cases kind with
  | count =>
    let M : Method := ⟨tk, ow, st, vi, [.ref none, .ref none], some (searchReturns .count elem), lt, searchLocals .count elem, bd⟩
    let C : Code := ⟨n0, searchCode .count length entry invoke, regions, pending⟩
    let at_ (i : Nat) : Frame := ⟨M, C, args, [int ys.length, int i, int ((List.range i).countP f)], [], 29⟩
    have loop : ∀ n g U, (∃ i, i ≤ ys.length ∧ n = ys.length - i ∧ g = at_ i ∧ I U) → Returns p Q g U := by
      refine loop_rule _ ?_
      rintro _ _ U ⟨i, hi, rfl, rfl, hU⟩
      have test {g V} (h : Reaches p { at_ i with pc := if decide (ys.length ≤ i) then 58 else 33 } U g V) : Reaches p (at_ i) U g V :=
        .next rfl (.next rfl (go_on (.core (.bcmp .ge 58)) 33 rfl (by simp only [exec, int_ge (Nat.le_trans hi hl) hl]) h))
      by_cases hlt : i < ys.length
      · right
        rw [show decide (ys.length ≤ i) = false by simp [hlt]] at test
        obtain ⟨U', hU', hr⟩ := asks (args := args) (locals := (at_ i).locals) (rest := []) hs hd hbool hask (List.getElem?_eq_getElem hlt) hU (pc := 41) (next := 46) rfl
        refine ⟨_, at_ (i + 1), U', ?_, ⟨i + 1, hlt, rfl, rfl, hU'⟩, test (.next rfl (.next rfl (.next rfl (item hlt hU rfl (hr.trans ?_)))))⟩
        · omega
        refine go_on (.core (.brfalse 52)) 48 rfl (by simp only [exec, flag_zero]; rfl) ?_
        have hnext := countP_next f i
        cases hb : f i
        · simp only [hb, Bool.false_eq_true, ite_false, Nat.add_zero] at hnext
          refine .next rfl (.next rfl (.next rfl (.next rfl (.next rfl ?_))))
          simp only [at_, hnext]
          rw [int_next]; exact .refl
        · simp only [hb, ite_true] at hnext
          refine .next rfl (.next rfl (.next rfl (.next rfl (.next rfl (.next rfl (.next rfl (.next rfl (.next rfl ?_))))))))
          simp only [at_, hnext]
          rw [int_next, int_next]; exact .refl
      · left
        obtain rfl : i = ys.length := by omega
        refine .of_reaches (test (by rw [show decide (ys.length ≤ ys.length) = true by simp]; exact .next rfl .refl)) ⟨1, _, U, rfl, _, rfl, hU, rfl⟩
    refine .of_reaches ?_ (loop _ _ _ ⟨0, Nat.zero_le _, rfl, rfl, hW⟩)
    exact .next rfl (.next rfl (.next rfl (.next rfl (.next rfl (size hW rfl (.next rfl (.next rfl (.next rfl (.next rfl (.next rfl .refl))))))))))
  | first =>
    let M : Method := ⟨tk, ow, st, vi, [.ref none, .ref none], some (searchReturns .first elem), lt, searchLocals .first elem, bd⟩
    let C : Code := ⟨n0, searchCode .first length entry invoke, regions, pending⟩
    let at_ (i : Nat) (x : Value) : Frame := ⟨M, C, args, [int ys.length, int i, x], [], 27⟩
    have loop : ∀ n g U, (∃ i x, i ≤ ys.length ∧ n = ys.length - i ∧ g = at_ i x ∧ I U ∧ ∀ j < i, f j = false) → Returns p Q g U := by
      refine loop_rule _ ?_
      rintro _ _ U ⟨i, x, hi, rfl, rfl, hU, hbefore⟩
      have test {g V} (h : Reaches p { at_ i x with pc := if decide (ys.length ≤ i) then 56 else 31 } U g V) : Reaches p (at_ i x) U g V :=
        .next rfl (.next rfl (go_on (.core (.bcmp .ge 56)) 31 rfl (by simp only [exec, int_ge (Nat.le_trans hi hl) hl]) h))
      by_cases hlt : i < ys.length
      · rw [show decide (ys.length ≤ i) = false by simp [hlt]] at test
        have hy := hacc _ (List.getElem_mem hlt)
        obtain ⟨U', hU', hr⟩ := asks (args := args) (locals := (at_ i ys[i]).locals) (rest := []) hs hd hbool hask (List.getElem?_eq_getElem hlt) hU (pc := 41) (next := 46) rfl
        have asked {g V} (h : Reaches p { at_ i ys[i] with pc := if f i then 48 else 50 } U' g V) : Reaches p (at_ i x) U g V := by
          refine test (.next rfl (.next rfl (item hlt hU rfl (go_on (.stloc 2) 39 rfl (f' := { at_ i ys[i] with pc := 39 }) (w' := U) ?_ (.next rfl (.next rfl (hr.trans ?_)))))))
          · show (if elem.accepts ys[i] = true then _ else _) = _
            rw [ite_eq_left hy]; rfl
          · refine go_on (.core (.brfalse 50)) 48 rfl ?_ h
            simp only [exec, flag_zero]; cases f i <;> rfl
        cases hb : f i
        · right
          rw [hb] at asked
          refine ⟨_, at_ (i + 1) ys[i], U', ?_, ⟨i + 1, _, hlt, rfl, rfl, hU', fun j hj => ?_⟩, asked (.next rfl (.next rfl (.next rfl (.next rfl (.next rfl ?_)))))⟩
          · omega
          · rcases Nat.lt_succ_iff_lt_or_eq.mp hj with h | rfl
            · exact hbefore j h
            · exact hb
          rw [int_next]; exact .refl
        · left
          rw [hb] at asked
          refine .of_reaches (asked (.next rfl .refl)) ⟨1, _, U', gives (next := 50) rfl rfl hy rfl, _, rfl, hU', .inl ⟨i, List.getElem?_eq_getElem hlt, hb, hbefore⟩⟩
      · obtain ⟨j, hj, hb⟩ := hfound rfl
        rw [hbefore j (by omega)] at hb; cases hb
    refine .of_reaches ?_ (loop _ _ _ ⟨0, elem.zero, Nat.zero_le _, rfl, rfl, hW, fun j hj => absurd hj (Nat.not_lt_zero j)⟩)
    exact .next rfl (.next rfl (.next rfl (.next rfl (.next rfl (size hW rfl (.next rfl (.next rfl (.next rfl .refl))))))))
  | orDefault =>
    let M : Method := ⟨tk, ow, st, vi, [.ref none, .ref none], some (searchReturns .orDefault elem), lt, searchLocals .orDefault elem, bd⟩
    let C : Code := ⟨n0, searchCode .orDefault length entry invoke, regions, pending⟩
    let at_ (i : Nat) (x : Value) : Frame := ⟨M, C, args, [int ys.length, int i, x, elem.zero], [], 27⟩
    have loop : ∀ n g U, (∃ i x, i ≤ ys.length ∧ n = ys.length - i ∧ g = at_ i x ∧ I U ∧ ∀ j < i, f j = false) → Returns p Q g U := by
      refine loop_rule _ ?_
      rintro _ _ U ⟨i, x, hi, rfl, rfl, hU, hbefore⟩
      have test {g V} (h : Reaches p { at_ i x with pc := if decide (ys.length ≤ i) then 56 else 31 } U g V) : Reaches p (at_ i x) U g V :=
        .next rfl (.next rfl (go_on (.core (.bcmp .ge 56)) 31 rfl (by simp only [exec, int_ge (Nat.le_trans hi hl) hl]) h))
      by_cases hlt : i < ys.length
      · rw [show decide (ys.length ≤ i) = false by simp [hlt]] at test
        have hy := hacc _ (List.getElem_mem hlt)
        obtain ⟨U', hU', hr⟩ := asks (args := args) (locals := (at_ i ys[i]).locals) (rest := []) hs hd hbool hask (List.getElem?_eq_getElem hlt) hU (pc := 41) (next := 46) rfl
        have asked {g V} (h : Reaches p { at_ i ys[i] with pc := if f i then 48 else 50 } U' g V) : Reaches p (at_ i x) U g V := by
          refine test (.next rfl (.next rfl (item hlt hU rfl (go_on (.stloc 2) 39 rfl (f' := { at_ i ys[i] with pc := 39 }) (w' := U) ?_ (.next rfl (.next rfl (hr.trans ?_)))))))
          · show (if elem.accepts ys[i] = true then _ else _) = _
            rw [ite_eq_left hy]; rfl
          · refine go_on (.core (.brfalse 50)) 48 rfl ?_ h
            simp only [exec, flag_zero]; cases f i <;> rfl
        cases hb : f i
        · right
          rw [hb] at asked
          refine ⟨_, at_ (i + 1) ys[i], U', ?_, ⟨i + 1, _, hlt, rfl, rfl, hU', fun j hj => ?_⟩, asked (.next rfl (.next rfl (.next rfl (.next rfl (.next rfl ?_)))))⟩
          · omega
          · rcases Nat.lt_succ_iff_lt_or_eq.mp hj with h | rfl
            · exact hbefore j h
            · exact hb
          rw [int_next]; exact .refl
        · left
          rw [hb] at asked
          refine .of_reaches (asked (.next rfl .refl)) ⟨1, _, U', gives (next := 50) rfl rfl hy rfl, _, rfl, hU', .inl ⟨i, List.getElem?_eq_getElem hlt, hb, hbefore⟩⟩
      · left
        obtain rfl : i = ys.length := by omega
        refine .of_reaches (test (by rw [show decide (ys.length ≤ ys.length) = true by simp]; exact .next rfl .refl)) ⟨1, _, U, gives (next := 58) rfl rfl (by have := hs.blank; simp only [searchLocals, List.all_cons, Bool.and_eq_true] at this; exact this.2.2.1.2) rfl, _, rfl, hU, .inr ⟨rfl, rfl, hbefore⟩⟩
    refine .of_reaches ?_ (loop _ _ _ ⟨0, elem.zero, Nat.zero_le _, rfl, rfl, hW, fun j hj => absurd hj (Nat.not_lt_zero j)⟩)
    exact .next rfl (.next rfl (.next rfl (.next rfl (.next rfl (size hW rfl (.next rfl (.next rfl (.next rfl .refl))))))))
end

end Selvage.Program
