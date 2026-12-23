import Selvage.Program.Rule
/-!
The body below is read from a DLL that Roslyn 11.0.100 built (Release) from

  static bool Same(Item[] a, Item[] b) {
    if (a.Length != b.Length) return false;
    for (int i = 0; i < a.Length; i++)
      if (a[i].Id != b[i].Id || a[i].Amount != b[i].Amount) return false;
    return true; }
-/
namespace Selvage.Program
open Selvage.Cil (SVal)


def Returns (p : Program) (Q : Option Value → World → Prop) (f : Frame) (w : World) : Prop :=
  ∃ fuel v w', run p fuel f w = .returned v w' ∧ Q v w'

theorem run_more {p : Program} : ∀ {n : Nat} {f : Frame} {w : World} {v w'}, run p n f w = .returned v w' →
    ∀ k, run p (n + k) f w = .returned v w' := by
  intro n; induction n with
  | zero => intro f w v w' h; simp [run] at h
  | succ n ih =>
    intro f w v w' h k
    rw [show n + 1 + k = (n + k) + 1 by omega]
    simp only [run] at h ⊢
    cases hs : step p f w with
    | next f' w1 => rw [hs] at h; exact ih h k
    | done r => rw [hs] at h; exact h
    | call c w1 res made =>
      rw [hs] at h; simp only at h ⊢
      cases hc : run p n c w1 with
      | returned a b => rw [hc] at h; rw [ih hc k]; exact ih h k
      | threw => rw [hc] at h; cases h
      | stuck => rw [hc] at h; cases h
      | outOfFuel => rw [hc] at h; cases h

/-- Whole steps of one frame; a call counts as one step once it has returned. -/
inductive Reaches (p : Program) : Frame → World → Frame → World → Prop where
  | refl {f w} : Reaches p f w f w
  | next {f w f' w' g u} : step p f w = .next f' w' → Reaches p f' w' g u → Reaches p f w g u
  | call {f w c w1 r made n v w2 g u} : step p f w = .call c w1 r made → run p n c w1 = .returned v w2 →
      Reaches p (r.push (made.or v)) w2 g u → Reaches p f w g u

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

/-- The loop rule: from every state of the invariant the method returns with `Q`, or it reaches the invariant again with a smaller measure. -/
theorem loop_rule {p : Program} {Q : Option Value → World → Prop} (I : Nat → Frame → World → Prop)
    (body : ∀ n f w, I n f w → Returns p Q f w ∨ ∃ m g u, m < n ∧ I m g u ∧ Reaches p f w g u) :
    ∀ n f w, I n f w → Returns p Q f w := by
  intro n; induction n using Nat.strongRecOn with
  | _ n ih =>
    intro f w h
    rcases body n f w h with hr | ⟨m, g, u, hm, hi, hreach⟩
    · exact hr
    · exact .of_reaches hreach (ih m hm g u hi)


/-! ## The method -/

def sameBody : List Nat := [0x13, 0x30, 0x03, 0x00, 0x40, 0x00, 0x00, 0x00, 0x03, 0x00, 0x00, 0x11, 0x02, 0x8E, 0x69, 0x03, 0x8E, 0x69, 0x2E, 0x02, 0x16, 0x2A, 0x16, 0x0A, 0x2B, 0x2A, 0x02, 0x06, 0x9A, 0x7B, 0x01, 0x00, 0x00, 0x04, 0x03, 0x06, 0x9A, 0x7B, 0x01, 0x00, 0x00, 0x04, 0x33, 0x12, 0x02, 0x06, 0x9A, 0x7B, 0x02, 0x00, 0x00, 0x04, 0x03, 0x06, 0x9A, 0x7B, 0x02, 0x00, 0x00, 0x04, 0x2E, 0x02, 0x16, 0x2A, 0x06, 0x17, 0x58, 0x0A, 0x06, 0x02, 0x8E, 0x69, 0x32, 0xD0, 0x17, 0x2A]

def item : Kind := .ref (some 0x02000002)
def image : Image where
  entry := 0x06000001
  methods := [⟨0x06000001, 0x02000009, true, false, [.array item, .array item], some .bool, 0x11000003, [.int32], sameBody⟩]
  externals := []
  fields := [⟨0x04000001, 0x02000002, .int32⟩, ⟨0x04000002, 0x02000002, .int64⟩]
  classes := [⟨0x02000002, [0x02000002], true⟩]
  overrides := []
  statics := []


def code : Code := (decode 0x11000003 [.int32] sameBody).getD ⟨0, []⟩
def method : Method := ⟨0x06000001, 0x02000009, true, false, [.array item, .array item], some .bool, 0x11000003, [.int32], sameBody⟩
def prog : Program := ⟨image, [(0x06000001, code)]⟩

theorem loaded : load image = some prog := by decide +kernel
theorem valid : prog.valid = true := by decide +kernel

theorem f0 : fetch code.instrs 0 = some (.core (.ldarg 0), 1) := by decide +kernel
theorem f1 : fetch code.instrs 1 = some (.ldlen, 2) := by decide +kernel
theorem f2 : fetch code.instrs 2 = some (.convI4, 3) := by decide +kernel
theorem f3 : fetch code.instrs 3 = some (.core (.ldarg 1), 4) := by decide +kernel
theorem f4 : fetch code.instrs 4 = some (.ldlen, 5) := by decide +kernel
theorem f5 : fetch code.instrs 5 = some (.convI4, 6) := by decide +kernel
theorem f6 : fetch code.instrs 6 = some (.core (.bcmp .eq 10), 8) := by decide +kernel
theorem f8 : fetch code.instrs 8 = some (.core (.ldcI4 0), 9) := by decide +kernel
theorem f9 : fetch code.instrs 9 = some (.core .ret, 10) := by decide +kernel
theorem f10 : fetch code.instrs 10 = some (.core (.ldcI4 0), 11) := by decide +kernel
theorem f11 : fetch code.instrs 11 = some (.stloc 0, 12) := by decide +kernel
theorem f12 : fetch code.instrs 12 = some (.core (.br 56), 14) := by decide +kernel
theorem f14 : fetch code.instrs 14 = some (.core (.ldarg 0), 15) := by decide +kernel
theorem f15 : fetch code.instrs 15 = some (.ldloc 0, 16) := by decide +kernel
theorem f16 : fetch code.instrs 16 = some (.ldelemRef, 17) := by decide +kernel
theorem f17 : fetch code.instrs 17 = some (.ldfld 0x04000001, 22) := by decide +kernel
theorem f22 : fetch code.instrs 22 = some (.core (.ldarg 1), 23) := by decide +kernel
theorem f23 : fetch code.instrs 23 = some (.ldloc 0, 24) := by decide +kernel
theorem f24 : fetch code.instrs 24 = some (.ldelemRef, 25) := by decide +kernel
theorem f25 : fetch code.instrs 25 = some (.ldfld 0x04000001, 30) := by decide +kernel
theorem f30 : fetch code.instrs 30 = some (.core (.bcmp .ne 50), 32) := by decide +kernel
theorem f32 : fetch code.instrs 32 = some (.core (.ldarg 0), 33) := by decide +kernel
theorem f33 : fetch code.instrs 33 = some (.ldloc 0, 34) := by decide +kernel
theorem f34 : fetch code.instrs 34 = some (.ldelemRef, 35) := by decide +kernel
theorem f35 : fetch code.instrs 35 = some (.ldfld 0x04000002, 40) := by decide +kernel
theorem f40 : fetch code.instrs 40 = some (.core (.ldarg 1), 41) := by decide +kernel
theorem f41 : fetch code.instrs 41 = some (.ldloc 0, 42) := by decide +kernel
theorem f42 : fetch code.instrs 42 = some (.ldelemRef, 43) := by decide +kernel
theorem f43 : fetch code.instrs 43 = some (.ldfld 0x04000002, 48) := by decide +kernel
theorem f48 : fetch code.instrs 48 = some (.core (.bcmp .eq 52), 50) := by decide +kernel
theorem f50 : fetch code.instrs 50 = some (.core (.ldcI4 0), 51) := by decide +kernel
theorem f51 : fetch code.instrs 51 = some (.core .ret, 52) := by decide +kernel
theorem f52 : fetch code.instrs 52 = some (.ldloc 0, 53) := by decide +kernel
theorem f53 : fetch code.instrs 53 = some (.core (.ldcI4 1), 54) := by decide +kernel
theorem f54 : fetch code.instrs 54 = some (.core (.binop .add), 55) := by decide +kernel
theorem f55 : fetch code.instrs 55 = some (.stloc 0, 56) := by decide +kernel
theorem f56 : fetch code.instrs 56 = some (.ldloc 0, 57) := by decide +kernel
theorem f57 : fetch code.instrs 57 = some (.core (.ldarg 0), 58) := by decide +kernel
theorem f58 : fetch code.instrs 58 = some (.ldlen, 59) := by decide +kernel
theorem f59 : fetch code.instrs 59 = some (.convI4, 60) := by decide +kernel
theorem f60 : fetch code.instrs 60 = some (.core (.bcmp .lt 14), 62) := by decide +kernel
theorem f62 : fetch code.instrs 62 = some (.core (.ldcI4 1), 63) := by decide +kernel
theorem f63 : fetch code.instrs 63 = some (.core .ret, 64) := by decide +kernel

/-- Both entries are objects, and all stored fields agree. -/
def SameItem (heap : List Obj) (x y : Value) : Prop :=
  ∃ r q, x = .ref (some r) ∧ y = .ref (some q) ∧ image.load heap r 0x04000001 = image.load heap q 0x04000001 ∧
    image.load heap r 0x04000002 = image.load heap q 0x04000002

section
variable (W : World) (a b : Nat) (xs ys : List Value)

abbrev at_ (pc i : Nat) (stack : List Value) : Frame :=
  ⟨method, code, [.ref (some a), .ref (some b)], [.num (.i32 (.ofNat 32 i))], stack, pc⟩

/-- What the types and the precondition say about one entry. -/
def Entry (v : Value) (r : Nat) (id : BitVec 32) (amount : BitVec 64) : Prop :=
  v = .ref (some r) ∧ image.load W.heap r 0x04000001 = some (.num (.i32 id)) ∧ image.load W.heap r 0x04000002 = some (.num (.i64 amount))

/-- All entries before `n` agree. -/
def Prefix (n : Nat) : Prop := ∀ k x y, k < n → xs[k]? = some x → ys[k]? = some y → SameItem W.heap x y

variable {W a b xs ys}

theorem i32_len {n : Nat} (h : n ≤ 0x7FFFFFC7) : (BitVec.ofNat 32 n).toInt = n := by
  simp only [BitVec.toInt_ofNat', Int.bmod_def]; omega

theorem step_of {pc n : Nat} {i : Instr} (h : fetch code.instrs pc = some (i, n)) (m : Method) (as ls st : List Value) (w : World) :
    step prog ⟨m, code, as, ls, st, pc⟩ w = exec prog ⟨m, code, as, ls, st, pc⟩ w n i := by simp only [step, h]

local macro "go" f:ident "[" ls:Lean.Parser.Tactic.simpLemma,* "]" : tactic => `(tactic|
  (refine Reaches.next (by
    refine (step_of $f:ident _ _ _ _ _).trans ?_
    simp only [exec, List.getElem?_cons_zero, List.getElem?_cons_succ, Kind.accepts, ite_true, method, List.set_cons_zero, $ls,*]
    rfl) ?_))

theorem element_ref {arr : Nat} {vs : List Value} {i : Nat} {v : Value} {r : Nat} (h : W.heap[arr]? = some (.array item vs))
    (hl : vs.length ≤ 0x7FFFFFC7) (hv : vs[i]? = some v) (hr : v = .ref (some r)) :
    element W.heap (.ref none) arr (.ofNat 32 i) = some (some (.ref (some r))) := by
  have : i < vs.length := (List.getElem?_eq_some_iff.mp hv).1
  have e : (BitVec.ofNat 32 i).toNat = i := by rw [BitVec.toNat_ofNat]; omega
  simp only [element, h, e, hv, hr, Kind.accepts, ite_true]

theorem Returns.imp {p : Program} {Q R : Option Value → World → Prop} {f w} (h : Returns p Q f w) (hi : ∀ v w, Q v w → R v w) : Returns p R f w := by
  obtain ⟨n, v, w', hr, hq⟩ := h; exact ⟨n, v, w', hr, hi _ _ hq⟩

/-- What the method promises: it answers 1 exactly if the arrays have the same length and agree at every position. -/
def Post (W : World) (xs ys : List Value) (v : Option Value) (w : World) : Prop :=
  w = W ∧ ((v = some (.num (.i32 1)) ∧ xs.length = ys.length ∧ Prefix W xs ys xs.length) ∨
           (v = some (.num (.i32 0)) ∧ ¬ (xs.length = ys.length ∧ Prefix W xs ys xs.length)))

theorem no8 (k) (hn : ¬ (xs.length = ys.length ∧ Prefix W xs ys xs.length)) : Returns prog (Post W xs ys) (at_ a b 8 k []) W :=
  ⟨2, some (.num (.i32 0)), W, by simp only [run, step, f8, f9, exec, method, Kind.accepts]; rfl, rfl, .inr ⟨rfl, hn⟩⟩
theorem no50 (k) (hn : ¬ (xs.length = ys.length ∧ Prefix W xs ys xs.length)) : Returns prog (Post W xs ys) (at_ a b 50 k []) W :=
  ⟨2, some (.num (.i32 0)), W, by simp only [run, step, f50, f51, exec, method, Kind.accepts]; rfl, rfl, .inr ⟨rfl, hn⟩⟩
theorem yes62 (k) (hn : xs.length = ys.length ∧ Prefix W xs ys xs.length) : Returns prog (Post W xs ys) (at_ a b 62 k []) W :=
  ⟨2, some (.num (.i32 1)), W, by simp only [run, step, f62, f63, exec, method, Kind.accepts]; rfl, rfl, .inl ⟨rfl, hn⟩⟩

/-- For arrays of every length: the loop runs to its end, throws nothing and answers what `Post` says. -/
theorem same_items (hx : W.heap[a]? = some (.array item xs)) (hy : W.heap[b]? = some (.array item ys))
    (lx : xs.length ≤ 0x7FFFFFC7) (ly : ys.length ≤ 0x7FFFFFC7)
    (ex : ∀ (k : Nat) v, xs[k]? = some v → ∃ r id am, Entry W v r id am)
    (ey : ∀ (k : Nat) v, ys[k]? = some v → ∃ r id am, Entry W v r id am) :
    Returns prog (Post W xs ys) (at_ a b 0 0 []) W := by
  have loop := loop_rule (p := prog) (Q := Post W xs ys)
    (fun n f w => ∃ i, w = W ∧ f = at_ a b 56 i [] ∧ i ≤ xs.length ∧ n = xs.length - i ∧ xs.length = ys.length ∧ Prefix W xs ys i) (by
    rintro n f w ⟨i, rfl, rfl, hi, rfl, hlen, hpre⟩
    have test (h : Prop) [Decidable h] (e : h ↔ i < xs.length) :
        compare .lt (.num (.i32 (.ofNat 32 i))) (.num (.i32 (.ofNat 32 xs.length))) = some (decide h) := by
      simp only [compare, Cil.compare, Cil.test, i32_len (Nat.le_trans hi lx), i32_len lx, Option.some.injEq, decide_eq_decide, e]; omega
    by_cases hlt : i < xs.length
    · obtain ⟨x, hxi⟩ : ∃ x, xs[i]? = some x := ⟨xs[i], List.getElem?_eq_getElem hlt⟩
      obtain ⟨y, hyi⟩ : ∃ y, ys[i]? = some y := ⟨ys[i], List.getElem?_eq_getElem (hlen ▸ hlt)⟩
      obtain ⟨r, id, am, hxr, hid, ham⟩ := ex _ _ hxi
      obtain ⟨q, id', am', hyq, hid', ham'⟩ := ey _ _ hyi
      have rx := element_ref hx lx hxi hxr
      have ry := element_ref hy ly hyi hyq
      have pi : prog.image = image := rfl
      have ne : ¬ SameItem w.heap x y → ¬ (xs.length = ys.length ∧ Prefix w xs ys xs.length) := fun h ⟨_, hp⟩ => h (hp i x y hlt hxi hyi)
      have keep (h : Reaches prog (at_ a b 56 i []) w (at_ a b 50 i []) w) (hd : ¬ SameItem w.heap x y) :
          Returns prog (Post w xs ys) (at_ a b 56 i []) w := .of_reaches h (no50 i (ne hd))
      by_cases h1 : id = id'
      · by_cases h2 : am = am'
        · right
          refine ⟨xs.length - (i + 1), at_ a b 56 (i + 1) [], w, by omega, ⟨i + 1, rfl, rfl, hlt, rfl, hlen, ?_⟩, ?_⟩
          · intro k x' y' hk hx' hy'
            by_cases hki : k < i
            · exact hpre k x' y' hki hx' hy'
            · obtain rfl : k = i := by omega
              rw [hxi] at hx'; rw [hyi] at hy'; cases hx'; cases hy'
              exact ⟨r, q, hxr, hyq, by rw [hid, hid', h1], by rw [ham, ham', h2]⟩
          · go f56 []; go f57 []; go f58 [hx]; go f59 []; go f60 [test True (by simp [hlt]), decide_true]
            go f14 []; go f15 []; go f16 [rx]; go f17 [pi, hid]; go f22 []; go f23 []; go f24 [ry]; go f25 [pi, hid']
            go f30 [compare, Cil.compare, Cil.test, h1, ne_eq, not_true_eq_false, decide_false]
            go f32 []; go f33 []; go f34 [rx]; go f35 [pi, ham]; go f40 []; go f41 []; go f42 [ry]; go f43 [pi, ham']
            go f48 [compare, Cil.compare, Cil.test, h2, decide_true]
            go f52 []; go f53 []; go f54 [binop, Cil.binop, Except.map]; go f55 []
            rw [show (BitVec.ofNat 32 i + 1 : BitVec 32) = .ofNat 32 (i + 1) from (BitVec.ofNat_add i 1).symm]
            exact .refl
        · left; refine keep ?_ ?_
          · go f56 []; go f57 []; go f58 [hx]; go f59 []; go f60 [test True (by simp [hlt]), decide_true]
            go f14 []; go f15 []; go f16 [rx]; go f17 [pi, hid]; go f22 []; go f23 []; go f24 [ry]; go f25 [pi, hid']
            go f30 [compare, Cil.compare, Cil.test, h1, ne_eq, not_true_eq_false, decide_false]
            go f32 []; go f33 []; go f34 [rx]; go f35 [pi, ham]; go f40 []; go f41 []; go f42 [ry]; go f43 [pi, ham']
            go f48 [compare, Cil.compare, Cil.test, BitVec.toInt_inj, h2, decide_false]
            exact .refl
          · rintro ⟨r', q', e1, e2, _, e4⟩
            rw [hxr] at e1; rw [hyq] at e2; cases e1; cases e2
            rw [ham, ham'] at e4; cases e4; exact h2 rfl
      · left; refine keep ?_ ?_
        · go f56 []; go f57 []; go f58 [hx]; go f59 []; go f60 [test True (by simp [hlt]), decide_true]
          go f14 []; go f15 []; go f16 [rx]; go f17 [pi, hid]; go f22 []; go f23 []; go f24 [ry]; go f25 [pi, hid']
          go f30 [compare, Cil.compare, Cil.test, ne_eq, BitVec.toInt_inj, h1, not_false_eq_true, decide_true]
          exact .refl
        · rintro ⟨r', q', e1, e2, e3, _⟩
          rw [hxr] at e1; rw [hyq] at e2; cases e1; cases e2
          rw [hid, hid'] at e3; cases e3; exact h1 rfl
    · left
      obtain rfl : i = xs.length := by omega
      refine .of_reaches ?_ (yes62 (a := a) (b := b) xs.length ⟨hlen, hpre⟩)
      go f56 []; go f57 []; go f58 [hx]; go f59 []; go f60 [test False (by simp), decide_false]
      exact .refl)
  have eq : compare .eq (.num (.i32 (.ofNat 32 xs.length))) (.num (.i32 (.ofNat 32 ys.length))) = some (decide (xs.length = ys.length)) := by
    simp only [compare, Cil.compare, Cil.test, i32_len lx, i32_len ly, Int.ofNat_inj]
  by_cases hlen : xs.length = ys.length
  · refine .of_reaches ?_ (loop _ _ _ ⟨0, rfl, rfl, by omega, rfl, hlen, fun _ _ _ h => absurd h (by omega)⟩)
    go f0 []; go f1 [hx]; go f2 []; go f3 []; go f4 [hy]; go f5 []; go f6 [eq.trans (congrArg some (decide_eq_true hlen))]; go f10 []; go f11 []; go f12 []
    exact .refl
  · refine .of_reaches ?_ (no8 (a := a) (b := b) 0 fun h => hlen h.1)
    go f0 []; go f1 [hx]; go f2 []; go f3 []; go f4 [hy]; go f5 []; go f6 [eq.trans (congrArg some (decide_eq_false hlen))]
    exact .refl

#print axioms same_items
end
end Selvage.Program
