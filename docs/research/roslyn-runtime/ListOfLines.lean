import Selvage.Program.Rule
/-!
The bodies below are read from a DLL that Roslyn 11.0.100 built (Release) from

  sealed record Line(int Sku, int Units, long UnitCents);

  static bool SameLine(Line? a, Line? b) {
    if (a is null) return b is null;
    return b is not null && a.Sku == b.Sku && a.Units == b.Units && a.UnitCents == b.UnitCents; }

  static bool SameLines(Line?[]? a, Line?[]? b) {
    if (a is null) return b is null;
    if (b is null || a.Length != b.Length) return false;
    for (int i = 0; i < a.Length; i++)
      if (!SameLine(a[i], b[i])) return false;
    return true; }

`SameLine` is proven once. The loop uses that theorem for the call and does not look into the method again.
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



/-! ## The program -/

def line : Kind := .ref (some 0x02000002)
def getter (token : Nat) (k : Kind) (field : Nat) : Method :=
  ⟨token, 0x02000002, false, false, [line], some k, 0, [], [0x1E, 0x02, 0x7B, field, 0x00, 0x00, 0x04, 0x2A]⟩
def lineBody : List Nat := [0xE2, 0x02, 0x2D, 0x05, 0x03, 0x14, 0xFE, 0x01, 0x2A, 0x03, 0x2C, 0x2B, 0x02, 0x6F, 0x03, 0x00, 0x00, 0x06, 0x03, 0x6F,
  0x03, 0x00, 0x00, 0x06, 0x33, 0x1D, 0x02, 0x6F, 0x05, 0x00, 0x00, 0x06, 0x03, 0x6F, 0x05, 0x00, 0x00, 0x06, 0x33, 0x0F,
  0x02, 0x6F, 0x07, 0x00, 0x00, 0x06, 0x03, 0x6F, 0x07, 0x00, 0x00, 0x06, 0xFE, 0x01, 0x2A, 0x16, 0x2A]
def listBody : List Nat := [0x13, 0x30, 0x03, 0x00, 0x34, 0x00, 0x00, 0x00, 0x03, 0x00, 0x00, 0x11, 0x02, 0x2D, 0x05, 0x03, 0x14, 0xFE, 0x01, 0x2A,
  0x03, 0x2C, 0x08, 0x02, 0x8E, 0x69, 0x03, 0x8E, 0x69, 0x2E, 0x02, 0x16, 0x2A, 0x16, 0x0A, 0x2B, 0x13, 0x02, 0x06, 0x9A,
  0x03, 0x06, 0x9A, 0x28, 0x13, 0x00, 0x00, 0x06, 0x2D, 0x02, 0x16, 0x2A, 0x06, 0x17, 0x58, 0x0A, 0x06, 0x02, 0x8E, 0x69,
  0x32, 0xE7, 0x17, 0x2A]
def lineMethod : Method := ⟨0x06000013, 0x02000003, true, false, [line, line], some .bool, 0, [], lineBody⟩
def listMethod : Method := ⟨0x06000014, 0x02000003, true, false, [.array line, .array line], some .bool, 0x11000003, [.int32], listBody⟩
def image : Image where
  entry := 0x06000014
  methods := [getter 0x06000003 .int32 1, getter 0x06000005 .int32 2, getter 0x06000007 .int64 3, lineMethod, listMethod]
  externals := []
  fields := [⟨0x04000001, 0x02000002, .int32⟩, ⟨0x04000002, 0x02000002, .int32⟩, ⟨0x04000003, 0x02000002, .int64⟩]
  classes := [⟨0x02000002, [0x02000002], true⟩]
  overrides := []
  statics := []

def getCode (field : Nat) : Code := ⟨8, [(0, .core (.ldarg 0), 1), (1, .ldfld field, 6), (6, .core .ret, 7)]⟩
def lineCode : Code := (decode 0 [] lineBody).getD ⟨0, []⟩
def listCode : Code := (decode 0x11000003 [.int32] listBody).getD ⟨0, []⟩
def prog : Program := ⟨image, [(0x06000003, getCode 0x04000001), (0x06000005, getCode 0x04000002), (0x06000007, getCode 0x04000003),
  (0x06000013, lineCode), (0x06000014, listCode)]⟩

theorem loaded : load image = some prog := by decide +kernel
theorem valid : prog.valid = true := by decide +kernel

theorem l0 : fetch lineCode.instrs 0 = some (.core (.ldarg 0), 1) := by decide +kernel
theorem l1 : fetch lineCode.instrs 1 = some (.core (.brtrue 8), 3) := by decide +kernel
theorem l3 : fetch lineCode.instrs 3 = some (.core (.ldarg 1), 4) := by decide +kernel
theorem l4 : fetch lineCode.instrs 4 = some (.ldnull, 5) := by decide +kernel
theorem l5 : fetch lineCode.instrs 5 = some (.core (.binop .ceq), 7) := by decide +kernel
theorem l7 : fetch lineCode.instrs 7 = some (.core .ret, 8) := by decide +kernel
theorem l8 : fetch lineCode.instrs 8 = some (.core (.ldarg 1), 9) := by decide +kernel
theorem l9 : fetch lineCode.instrs 9 = some (.core (.brfalse 54), 11) := by decide +kernel
theorem l11 : fetch lineCode.instrs 11 = some (.core (.ldarg 0), 12) := by decide +kernel
theorem l12 : fetch lineCode.instrs 12 = some (.callvirt 0x06000003, 17) := by decide +kernel
theorem l17 : fetch lineCode.instrs 17 = some (.core (.ldarg 1), 18) := by decide +kernel
theorem l18 : fetch lineCode.instrs 18 = some (.callvirt 0x06000003, 23) := by decide +kernel
theorem l23 : fetch lineCode.instrs 23 = some (.core (.bcmp .ne 54), 25) := by decide +kernel
theorem l25 : fetch lineCode.instrs 25 = some (.core (.ldarg 0), 26) := by decide +kernel
theorem l26 : fetch lineCode.instrs 26 = some (.callvirt 0x06000005, 31) := by decide +kernel
theorem l31 : fetch lineCode.instrs 31 = some (.core (.ldarg 1), 32) := by decide +kernel
theorem l32 : fetch lineCode.instrs 32 = some (.callvirt 0x06000005, 37) := by decide +kernel
theorem l37 : fetch lineCode.instrs 37 = some (.core (.bcmp .ne 54), 39) := by decide +kernel
theorem l39 : fetch lineCode.instrs 39 = some (.core (.ldarg 0), 40) := by decide +kernel
theorem l40 : fetch lineCode.instrs 40 = some (.callvirt 0x06000007, 45) := by decide +kernel
theorem l45 : fetch lineCode.instrs 45 = some (.core (.ldarg 1), 46) := by decide +kernel
theorem l46 : fetch lineCode.instrs 46 = some (.callvirt 0x06000007, 51) := by decide +kernel
theorem l51 : fetch lineCode.instrs 51 = some (.core (.binop .ceq), 53) := by decide +kernel
theorem l53 : fetch lineCode.instrs 53 = some (.core .ret, 54) := by decide +kernel
theorem l54 : fetch lineCode.instrs 54 = some (.core (.ldcI4 0), 55) := by decide +kernel
theorem l55 : fetch lineCode.instrs 55 = some (.core .ret, 56) := by decide +kernel

theorem s0 : fetch listCode.instrs 0 = some (.core (.ldarg 0), 1) := by decide +kernel
theorem s1 : fetch listCode.instrs 1 = some (.core (.brtrue 8), 3) := by decide +kernel
theorem s3 : fetch listCode.instrs 3 = some (.core (.ldarg 1), 4) := by decide +kernel
theorem s4 : fetch listCode.instrs 4 = some (.ldnull, 5) := by decide +kernel
theorem s5 : fetch listCode.instrs 5 = some (.core (.binop .ceq), 7) := by decide +kernel
theorem s7 : fetch listCode.instrs 7 = some (.core .ret, 8) := by decide +kernel
theorem s8 : fetch listCode.instrs 8 = some (.core (.ldarg 1), 9) := by decide +kernel
theorem s9 : fetch listCode.instrs 9 = some (.core (.brfalse 19), 11) := by decide +kernel
theorem s11 : fetch listCode.instrs 11 = some (.core (.ldarg 0), 12) := by decide +kernel
theorem s12 : fetch listCode.instrs 12 = some (.ldlen, 13) := by decide +kernel
theorem s13 : fetch listCode.instrs 13 = some (.convI4, 14) := by decide +kernel
theorem s14 : fetch listCode.instrs 14 = some (.core (.ldarg 1), 15) := by decide +kernel
theorem s15 : fetch listCode.instrs 15 = some (.ldlen, 16) := by decide +kernel
theorem s16 : fetch listCode.instrs 16 = some (.convI4, 17) := by decide +kernel
theorem s17 : fetch listCode.instrs 17 = some (.core (.bcmp .eq 21), 19) := by decide +kernel
theorem s19 : fetch listCode.instrs 19 = some (.core (.ldcI4 0), 20) := by decide +kernel
theorem s20 : fetch listCode.instrs 20 = some (.core .ret, 21) := by decide +kernel
theorem s21 : fetch listCode.instrs 21 = some (.core (.ldcI4 0), 22) := by decide +kernel
theorem s22 : fetch listCode.instrs 22 = some (.stloc 0, 23) := by decide +kernel
theorem s23 : fetch listCode.instrs 23 = some (.core (.br 44), 25) := by decide +kernel
theorem s25 : fetch listCode.instrs 25 = some (.core (.ldarg 0), 26) := by decide +kernel
theorem s26 : fetch listCode.instrs 26 = some (.ldloc 0, 27) := by decide +kernel
theorem s27 : fetch listCode.instrs 27 = some (.ldelemRef, 28) := by decide +kernel
theorem s28 : fetch listCode.instrs 28 = some (.core (.ldarg 1), 29) := by decide +kernel
theorem s29 : fetch listCode.instrs 29 = some (.ldloc 0, 30) := by decide +kernel
theorem s30 : fetch listCode.instrs 30 = some (.ldelemRef, 31) := by decide +kernel
theorem s31 : fetch listCode.instrs 31 = some (.call 0x06000013, 36) := by decide +kernel
theorem s36 : fetch listCode.instrs 36 = some (.core (.brtrue 40), 38) := by decide +kernel
theorem s38 : fetch listCode.instrs 38 = some (.core (.ldcI4 0), 39) := by decide +kernel
theorem s39 : fetch listCode.instrs 39 = some (.core .ret, 40) := by decide +kernel
theorem s40 : fetch listCode.instrs 40 = some (.ldloc 0, 41) := by decide +kernel
theorem s41 : fetch listCode.instrs 41 = some (.core (.ldcI4 1), 42) := by decide +kernel
theorem s42 : fetch listCode.instrs 42 = some (.core (.binop .add), 43) := by decide +kernel
theorem s43 : fetch listCode.instrs 43 = some (.stloc 0, 44) := by decide +kernel
theorem s44 : fetch listCode.instrs 44 = some (.ldloc 0, 45) := by decide +kernel
theorem s45 : fetch listCode.instrs 45 = some (.core (.ldarg 0), 46) := by decide +kernel
theorem s46 : fetch listCode.instrs 46 = some (.ldlen, 47) := by decide +kernel
theorem s47 : fetch listCode.instrs 47 = some (.convI4, 48) := by decide +kernel
theorem s48 : fetch listCode.instrs 48 = some (.core (.bcmp .lt 25), 50) := by decide +kernel
theorem s50 : fetch listCode.instrs 50 = some (.core (.ldcI4 1), 51) := by decide +kernel
theorem s51 : fetch listCode.instrs 51 = some (.core .ret, 52) := by decide +kernel

/-! ## Meaning -/

/-- Both are null, or both are objects and all stored fields agree. -/
def SameLine (heap : List Obj) (x y : Value) : Prop :=
  (x = .ref none ∧ y = .ref none) ∨ ∃ r q, x = .ref (some r) ∧ y = .ref (some q) ∧
    ∀ f ∈ [0x04000001, 0x04000002, 0x04000003], image.load heap r f = image.load heap q f

/-- Both are null, or both are arrays of the same length whose entries agree at every position. -/
def SameLines (heap : List Obj) (x y : Value) : Prop :=
  (x = .ref none ∧ y = .ref none) ∨ ∃ a b xs ys, x = .ref (some a) ∧ y = .ref (some b) ∧ heap[a]? = some (.array line xs) ∧
    heap[b]? = some (.array line ys) ∧ xs.length = ys.length ∧
    ∀ (k : Nat) v u, xs[k]? = some v → ys[k]? = some u → SameLine heap v u

/-- The method answers 1 exactly if `P` holds, and changes nothing. -/
def Answers (W : World) (P : Prop) (v : Option Value) (w : World) : Prop :=
  w = W ∧ ((v = some (.num (.i32 1)) ∧ P) ∨ (v = some (.num (.i32 0)) ∧ ¬ P))

/-- What the type `Line?` says about a value. -/
def IsLine (W : World) (v : Value) : Prop :=
  v = .ref none ∨ ∃ r sku units cents, v = .ref (some r) ∧ image.load W.heap r 0x04000001 = some (.num (.i32 sku)) ∧
    image.load W.heap r 0x04000002 = some (.num (.i32 units)) ∧ image.load W.heap r 0x04000003 = some (.num (.i64 cents))

theorem isLine {W : World} (hW : W.Ok image) {v : Value} (h : HasKind image W.heap line v) : IsLine W v := by
  obtain ⟨r, rfl, hr⟩ := h
  cases r with
  | none => exact .inl rfl
  | some r =>
    obtain ⟨o, ho, hc⟩ := hr r rfl
    obtain ⟨exact', types, fields, rfl, hb, _⟩ := hc
    have ht : types.contains 0x02000002 = true := by simpa using hb 0x02000002 (by simp)
    have hf := hW.fields r exact' types fields ho
    obtain ⟨s, hs⟩ := hf ⟨0x04000001, 0x02000002, .int32⟩ (by simp [image])
    obtain ⟨u, hu⟩ := hf ⟨0x04000002, 0x02000002, .int32⟩ (by simp [image])
    obtain ⟨c, hc⟩ := hf ⟨0x04000003, 0x02000002, .int64⟩ (by simp [image])
    have ld (f : Field) (h : image.field f.token = some f) (ho' : f.owner = 0x02000002) :
        image.load W.heap r f.token = some (fields f.token) := by simp only [Image.load, h, ho, ho', ht, ite_true]
    exact .inr ⟨r, s, u, c, rfl, (ld _ rfl rfl).trans (congrArg some hs), (ld _ rfl rfl).trans (congrArg some hu), (ld _ rfl rfl).trans (congrArg some hc)⟩

section
variable {W : World}

theorem step_at {c : Code} {pc n : Nat} {i : Instr} (h : fetch c.instrs pc = some (i, n)) (m : Method) (as ls st : List Value) (w : World) :
    step prog ⟨m, c, as, ls, st, pc⟩ w = exec prog ⟨m, c, as, ls, st, pc⟩ w n i := by simp only [step, h]

local macro "go" f:ident "[" ls:Lean.Parser.Tactic.simpLemma,* "]" : tactic => `(tactic|
  (refine Reaches.next (by
    refine (step_at $f:ident _ _ _ _ _).trans ?_
    simp only [exec, List.getElem?_cons_zero, List.getElem?_cons_succ, Kind.accepts, ite_true, isZero, Option.isNone_none, Option.isNone_some,
      Bool.false_eq_true, ite_false, listMethod, List.set_cons_zero, $ls,*]
    rfl) ?_))

/-! ## `SameLine`, once -/

abbrev inLine (x y : Value) (pc : Nat) (stack : List Value) : Frame := ⟨lineMethod, lineCode, [x, y], [], stack, pc⟩

/-- A getter puts the field on the stack of the caller. -/
theorem get {t f k : Nat} {kind : Kind} {next : Nat} {x y : Value} {pc r : Nat} {s : List Value} {v : Value} {g : Frame}
    (hf : fetch lineCode.instrs pc = some (.callvirt t, next))
    (ht : exec prog (inLine x y pc (.ref (some r) :: s)) W next (.callvirt t) =
      .call ⟨getter t kind k, getCode f, [.ref (some r)], [], [], 0⟩ W (inLine x y next s) none)
    (hl : image.load W.heap r f = some v) (hv : kind.accepts v = true) (h : Reaches prog (inLine x y next (v :: s)) W g W) :
    Reaches prog (inLine x y pc (.ref (some r) :: s)) W g W := by
  refine .call (n := 3) (v := some v) ((step_at hf _ _ _ _ _).trans ht) ?_ h
  have pi : prog.image = image := rfl
  simp [run, step, fetch, getCode, exec, pi, hl, getter, hv]

theorem line_no {x y : Value} {P : Prop} (h : ¬ P) : Returns prog (Answers W P) (inLine x y 54 []) W :=
  ⟨2, some (.num (.i32 0)), W, by simp only [run, step, l54, l55, exec, lineMethod, Kind.accepts]; rfl, rfl, .inr ⟨rfl, h⟩⟩

theorem ret_flag {m : Method} {c : Code} {pc n : Nat} {as ls : List Value} {P Q : Prop} [Decidable P] (hf : fetch c.instrs pc = some (.core .ret, n))
    (hm : m.returns = some .bool) (h : P ↔ Q) : Returns prog (Answers W Q) ⟨m, c, as, ls, [.num (Cil.flag (decide P))], pc⟩ W := by
  by_cases hp : P
  · exact ⟨1, some (.num (.i32 1)), W, by simp [run, step, hf, exec, hm, hp, Cil.flag, Kind.accepts], rfl, .inl ⟨rfl, h.1 hp⟩⟩
  · exact ⟨1, some (.num (.i32 0)), W, by simp [run, step, hf, exec, hm, hp, Cil.flag, Kind.accepts], rfl, .inr ⟨rfl, fun q => hp (h.2 q)⟩⟩

theorem same_line {x y : Value} (hx : IsLine W x) (hy : IsLine W y) :
    Returns prog (Answers W (SameLine W.heap x y)) (inLine x y 0 []) W := by
  rcases hx with rfl | ⟨r, s, u, c, rfl, h1, h2, h3⟩
  · obtain ⟨q, rfl⟩ : ∃ q, y = .ref q := by rcases hy with rfl | ⟨q, _, _, _, rfl, _⟩ <;> exact ⟨_, rfl⟩
    refine .of_reaches ?_ (ret_flag (m := lineMethod) (as := [.ref none, .ref q]) (ls := []) (P := q = none) l7 rfl (by simp [SameLine]))
    go l0 []; go l1 []; go l3 []; go l4 []; go l5 [binop]
    exact .refl
  · rcases hy with rfl | ⟨q, s', u', c', rfl, h1', h2', h3'⟩
    · refine .of_reaches ?_ (line_no (x := .ref (some r)) (y := .ref none) (by simp [SameLine]))
      go l0 []; go l1 []; go l8 []; go l9 []
      exact .refl
    · have key : SameLine W.heap (.ref (some r)) (.ref (some q)) ↔ s = s' ∧ u = u' ∧ c = c' := by
        simp [SameLine, h1, h2, h3, h1', h2', h3']
      by_cases e1 : s = s'
      · by_cases e2 : u = u'
        · refine .of_reaches ?_ (ret_flag (m := lineMethod) (as := [.ref (some r), .ref (some q)]) (ls := []) (P := c = c') l53 rfl (by simp [key, e1, e2]))
          go l0 []; go l1 []; go l8 []; go l9 []; go l11 []
          refine get l12 rfl h1 rfl ?_; go l17 []; refine get l18 rfl h1' rfl ?_
          go l23 [compare, Cil.compare, Cil.test, e1, ne_eq, not_true_eq_false, decide_false]; go l25 []
          refine get l26 rfl h2 rfl ?_; go l31 []; refine get l32 rfl h2' rfl ?_
          go l37 [compare, Cil.compare, Cil.test, e2, ne_eq, not_true_eq_false, decide_false]; go l39 []
          refine get l40 rfl h3 rfl ?_; go l45 []; refine get l46 rfl h3' rfl ?_
          go l51 [binop, Cil.binop, Except.map, Cil.test, BitVec.toInt_inj]
          exact .refl
        · refine .of_reaches ?_ (line_no (x := .ref (some r)) (y := .ref (some q)) (by simp [key, e2]))
          go l0 []; go l1 []; go l8 []; go l9 []; go l11 []
          refine get l12 rfl h1 rfl ?_; go l17 []; refine get l18 rfl h1' rfl ?_
          go l23 [compare, Cil.compare, Cil.test, e1, ne_eq, not_true_eq_false, decide_false]; go l25 []
          refine get l26 rfl h2 rfl ?_; go l31 []; refine get l32 rfl h2' rfl ?_
          go l37 [compare, Cil.compare, Cil.test, ne_eq, BitVec.toInt_inj, e2, not_false_eq_true, decide_true]
          exact .refl
      · refine .of_reaches ?_ (line_no (x := .ref (some r)) (y := .ref (some q)) (by simp [key, e1]))
        go l0 []; go l1 []; go l8 []; go l9 []; go l11 []
        refine get l12 rfl h1 rfl ?_; go l17 []; refine get l18 rfl h1' rfl ?_
        go l23 [compare, Cil.compare, Cil.test, ne_eq, BitVec.toInt_inj, e1, not_false_eq_true, decide_true]
        exact .refl

/-! ## The loop -/

abbrev inList (x y : Value) (pc i : Nat) (stack : List Value) : Frame :=
  ⟨listMethod, listCode, [x, y], [.num (.i32 (.ofNat 32 i))], stack, pc⟩

theorem i32_len {n : Nat} (h : n ≤ 0x7FFFFFC7) : (BitVec.ofNat 32 n).toInt = n := by
  simp only [BitVec.toInt_ofNat', Int.bmod_def]; omega

theorem element_ref {arr : Nat} {vs : List Value} {i : Nat} {r : Option Nat} (h : W.heap[arr]? = some (.array line vs))
    (hl : vs.length ≤ 0x7FFFFFC7) (hv : vs[i]? = some (.ref r)) : element W.heap (.ref none) arr (.ofNat 32 i) = some (some (.ref r)) := by
  have : i < vs.length := (List.getElem?_eq_some_iff.mp hv).1
  have e : (BitVec.ofNat 32 i).toNat = i := by rw [BitVec.toNat_ofNat]; omega
  simp only [element, h, e, hv, Kind.accepts, ite_true]

theorem list_answer {x y : Value} {P : Prop} {pc n n' k : Nat} {b : BitVec 32} (h1 : fetch listCode.instrs pc = some (.core (.ldcI4 b), n))
    (h2 : fetch listCode.instrs n = some (.core .ret, n')) (h : (b = 1 ∧ P) ∨ (b = 0 ∧ ¬ P)) :
    Returns prog (Answers W P) (inList x y pc k []) W := by
  refine ⟨2, some (.num (.i32 b)), W, ?_, rfl, ?_⟩
  · rcases h with ⟨rfl, _⟩ | ⟨rfl, _⟩ <;> simp [run, step, h1, h2, exec, listMethod, Kind.accepts]
  · rcases h with ⟨rfl, hp⟩ | ⟨rfl, hp⟩
    · exact .inl ⟨rfl, hp⟩
    · exact .inr ⟨rfl, hp⟩

/-- For arrays of every length, with null entries, the same array twice and shared entries. -/
theorem same_arrays {a b : Nat} {xs ys : List Value} (hx : W.heap[a]? = some (.array line xs)) (hy : W.heap[b]? = some (.array line ys))
    (lx : xs.length ≤ 0x7FFFFFC7) (ly : ys.length ≤ 0x7FFFFFC7) (ex : ∀ v ∈ xs, IsLine W v) (ey : ∀ v ∈ ys, IsLine W v) :
    Returns prog (Answers W (SameLines W.heap (.ref (some a)) (.ref (some b)))) (inList (.ref (some a)) (.ref (some b)) 0 0 []) W := by
  have key : SameLines W.heap (.ref (some a)) (.ref (some b)) ↔
      xs.length = ys.length ∧ ∀ (k : Nat) v u, xs[k]? = some v → ys[k]? = some u → SameLine W.heap v u := by
    constructor
    · rintro (⟨h, _⟩ | ⟨a', b', xs', ys', e1, e2, h1, h2, h⟩)
      · cases h
      · cases e1; cases e2; rw [hx] at h1; rw [hy] at h2; cases h1; cases h2; exact h
    · exact fun h => .inr ⟨a, b, xs, ys, rfl, rfl, hx, hy, h⟩
  have loop := loop_rule (p := prog) (Q := Answers W (SameLines W.heap (.ref (some a)) (.ref (some b))))
    (fun n f w => ∃ i, w = W ∧ f = inList (.ref (some a)) (.ref (some b)) 44 i [] ∧ i ≤ xs.length ∧ n = xs.length - i ∧ xs.length = ys.length ∧
      ∀ (k : Nat) v u, k < i → xs[k]? = some v → ys[k]? = some u → SameLine W.heap v u) (by
    rintro n f w ⟨i, rfl, rfl, hi, rfl, hlen, hpre⟩
    have test (h : Prop) [Decidable h] (e : h ↔ i < xs.length) :
        compare .lt (.num (.i32 (.ofNat 32 i))) (.num (.i32 (.ofNat 32 xs.length))) = some (decide h) := by
      simp only [compare, Cil.compare, Cil.test, i32_len (Nat.le_trans hi lx), i32_len lx, Option.some.injEq, decide_eq_decide, e]; omega
    by_cases hlt : i < xs.length
    · have hxi : xs[i]? = some xs[i] := List.getElem?_eq_getElem hlt
      have hyi : ys[i]? = some (ys[i]'(hlen ▸ hlt)) := List.getElem?_eq_getElem (hlen ▸ hlt)
      have ix := ex _ (List.mem_of_getElem? hxi)
      have iy := ey _ (List.mem_of_getElem? hyi)
      obtain ⟨r, hr⟩ : ∃ r, xs[i] = .ref r := by rcases ix with h | ⟨_, _, _, _, h, _⟩ <;> exact ⟨_, h⟩
      obtain ⟨q, hq⟩ : ∃ q, ys[i]'(hlen ▸ hlt) = .ref q := by rcases iy with h | ⟨_, _, _, _, h, _⟩ <;> exact ⟨_, h⟩
      rw [hr] at hxi ix; rw [hq] at hyi iy
      have rx := element_ref hx lx hxi
      have ry := element_ref hy ly hyi
      obtain ⟨m, v, w', hrun, rfl, hv⟩ := same_line ix iy
      rcases hv with ⟨rfl, hs⟩ | ⟨rfl, hs⟩
      · right
        refine ⟨xs.length - (i + 1), inList (.ref (some a)) (.ref (some b)) 44 (i + 1) [], w', by omega, ⟨i + 1, rfl, rfl, hlt, rfl, hlen, ?_⟩, ?_⟩
        · intro k v u hk hv hu
          by_cases hki : k < i
          · exact hpre k v u hki hv hu
          · obtain rfl : k = i := by omega
            rw [hxi] at hv; rw [hyi] at hu; cases hv; cases hu; exact hs
        · go s44 []; go s45 []; go s46 [hx]; go s47 []; go s48 [test True (by simp [hlt]), decide_true]
          go s25 []; go s26 []; go s27 [rx]; go s28 []; go s29 []; go s30 [ry]
          refine .call (n := m) ((step_at s31 _ _ _ _ _).trans rfl) hrun ?_
          refine .next ((step_at s36 _ _ _ _ _).trans rfl) ?_
          go s40 []; go s41 []; go s42 [binop, Cil.binop, Except.map]; go s43 []
          rw [show (BitVec.ofNat 32 i + 1 : BitVec 32) = .ofNat 32 (i + 1) from (BitVec.ofNat_add i 1).symm]
          exact .refl
      · left
        refine .of_reaches ?_ (list_answer (x := .ref (some a)) (y := .ref (some b)) (k := i) s38 s39 (.inr ⟨rfl, fun h => hs ((key.1 h).2 i _ _ hxi hyi)⟩))
        go s44 []; go s45 []; go s46 [hx]; go s47 []; go s48 [test True (by simp [hlt]), decide_true]
        go s25 []; go s26 []; go s27 [rx]; go s28 []; go s29 []; go s30 [ry]
        refine .call (n := m) ((step_at s31 _ _ _ _ _).trans rfl) hrun ?_
        refine .next ((step_at s36 _ _ _ _ _).trans rfl) ?_
        exact .refl
    · left
      obtain rfl : i = xs.length := by omega
      refine .of_reaches ?_ (list_answer (x := .ref (some a)) (y := .ref (some b)) (k := xs.length) s50 s51 (.inl ⟨rfl, key.2 ⟨hlen, fun k v u hv hu =>
        hpre k v u (List.getElem?_eq_some_iff.mp hv).1 hv hu⟩⟩))
      go s44 []; go s45 []; go s46 [hx]; go s47 []; go s48 [test False (by simp), decide_false]
      exact .refl)
  have eq : compare .eq (.num (.i32 (.ofNat 32 xs.length))) (.num (.i32 (.ofNat 32 ys.length))) = some (decide (xs.length = ys.length)) := by
    simp only [compare, Cil.compare, Cil.test, i32_len lx, i32_len ly, Int.ofNat_inj]
  by_cases hlen : xs.length = ys.length
  · refine .of_reaches ?_ (loop _ _ _ ⟨0, rfl, rfl, by omega, rfl, hlen, fun _ _ _ h => absurd h (by omega)⟩)
    go s0 []; go s1 []; go s8 []; go s9 []; go s11 []; go s12 [hx]; go s13 []; go s14 []; go s15 [hy]; go s16 []
    go s17 [eq.trans (congrArg some (decide_eq_true hlen))]; go s21 []; go s22 []; go s23 []
    exact .refl
  · refine .of_reaches ?_ (list_answer (x := .ref (some a)) (y := .ref (some b)) (k := 0) s19 s20 (.inr ⟨rfl, fun h => hlen (key.1 h).1⟩))
    go s0 []; go s1 []; go s8 []; go s9 []; go s11 []; go s12 [hx]; go s13 []; go s14 []; go s15 [hy]; go s16 []
    go s17 [eq.trans (congrArg some (decide_eq_false hlen))]
    exact .refl

/-- The whole method: from every heap that fits the types, and for all arguments, null included. There is no precondition. -/
theorem same_lines (args : List Value) (hW : W.Ok image) (ha : ArgsOk image W.heap [.array line, .array line] args) :
    ∃ x y frame, args = [x, y] ∧ enter prog 0x06000014 args = some frame ∧ Returns prog (Answers W (SameLines W.heap x y)) frame W := by
  obtain _ | ⟨hx, _ | ⟨hy, _ | _⟩⟩ := ha
  obtain ⟨a, rfl, hx⟩ := hx; obtain ⟨b, rfl, hy⟩ := hy
  refine ⟨_, _, inList (.ref a) (.ref b) 0 0 [], rfl, rfl, ?_⟩
  cases a with
  | none =>
    refine .of_reaches ?_ (ret_flag (m := listMethod) (as := [.ref none, .ref b]) (ls := [.num (.i32 (.ofNat 32 0))]) (P := b = none) s7 rfl (by simp [SameLines]))
    go s0 []; go s1 []; go s3 []; go s4 []; go s5 [binop]
    exact .refl
  | some a => cases b with
    | none =>
      refine .of_reaches ?_ (list_answer (x := .ref (some a)) (y := .ref none) (k := 0) s19 s20 (.inr ⟨rfl, by simp [SameLines]⟩))
      go s0 []; go s1 []; go s8 []; go s9 []
      exact .refl
    | some b =>
      obtain ⟨xs, hx⟩ := hx a rfl; obtain ⟨ys, hy⟩ := hy b rfl
      obtain ⟨lx, ex⟩ := hW.arrays _ _ _ hx; obtain ⟨ly, ey⟩ := hW.arrays _ _ _ hy
      exact same_arrays hx hy lx ly (fun v h => isLine hW (ex v h)) (fun v h => isLine hW (ey v h))

end

/-! ## Concrete runs of the same bytes: the theorem does not speak about nothing -/

def price (cents : BitVec 64) : Obj := .inst (some 0x02000002) [0x02000002] fun f =>
  if f = 0x04000003 then .num (.i64 cents) else .num (.i32 7)
def answer (heap : List Obj) (x y : Value) : Option (BitVec 32) :=
  match enter prog 0x06000014 [x, y] with
  | some f => match run prog 200 f ⟨heap, fun _ => .code 0⟩ with
    | .returned (some (.num (.i32 b))) _ => some b
    | _ => none
  | none => none
def two (c : BitVec 64) : List Obj :=
  [price 5, price c, .array line [.ref (some 0), .ref none], .array line [.ref (some 1), .ref none], .array line [.ref none, .ref (some 1)]]

example : answer (two 5) (.ref (some 2)) (.ref (some 3)) = some 1 := by decide +kernel
example : answer (two 6) (.ref (some 2)) (.ref (some 3)) = some 0 := by decide +kernel
example : answer (two 5) (.ref (some 2)) (.ref (some 4)) = some 0 := by decide +kernel
example : answer (two 5) (.ref (some 2)) (.ref (some 2)) = some 1 := by decide +kernel
example : answer (two 5) (.ref none) (.ref (some 2)) = some 0 := by decide +kernel
example : answer (two 5) (.ref none) (.ref none) = some 1 := by decide +kernel

#print axioms same_lines
end Selvage.Program
