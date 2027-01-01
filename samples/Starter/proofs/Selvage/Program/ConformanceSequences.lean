import Selvage.Program.Loop

/-!
# Trial: a sequence as an object of the heap, and the calls that go through it as IL (ADR-70)

No rule of a user rests on this file, and nothing in the extractor writes these images yet. It shows what ADR-70 decides with: that the model of programs **as it
is** carries proofs about `Count` and `Where` for a list and an array of any length. Nothing in `Model.lean`, `Decode.lean`, `Paths.lean` or `Rule.lean` was changed for it.

- `Enumerable.Count(xs, p)` is a method of the image with an ordinary loop.
- `Enumerable.Where(xs, p)` makes an object that holds the sequence and the condition and calls nothing. `ToArray` of it goes through the sequence and calls the condition.
- `counts` and `filters` prove once, for every length and every condition that answers and changes nothing, what these two methods return. `positives` and `onlyPositives` are two
  rules with their whole obligation, and `tooFew` is a wrong one that no proof can have.

The unit test `SequenceTrialTests` runs the bytes of `countBody`, `whereBody`, `queryBody` and `toArrayBody` on the .NET runtime beside `System.Linq`.
Not part of the library a project builds: `lake build Selvage.Program.Conformance`.
-/

namespace Selvage.Program.Sequences
open Selvage Selvage.Program

/-! ## The image -/

/-- `if (xs is null) throw …; if (p is null) throw …; n = xs.Count; for (i = 0; i < n; i++) if (p(xs[i])) c++; return c;` -/
def countBody : List Nat := [
  0x13, 0x30, 0x08, 0x00, 0x3C, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x11, 0x02, 0x2D, 0x06, 0x73, 0x20, 0x00, 0x00, 0x00, 0x7A, 0x03, 0x2D, 0x06, 0x73, 0x20,
  0x00, 0x00, 0x00, 0x7A, 0x02, 0x6F, 0x21, 0x00, 0x00, 0x00, 0x0A, 0x16, 0x0B, 0x16, 0x0C, 0x07, 0x06, 0x2F, 0x19, 0x03, 0x02, 0x07, 0x6F, 0x22, 0x00, 0x00,
  0x00, 0x6F, 0x1F, 0x00, 0x00, 0x00, 0x2C, 0x04, 0x08, 0x17, 0x58, 0x0C, 0x07, 0x17, 0x58, 0x0B, 0x2B, 0xE3, 0x08, 0x2A]

/-- `if (xs is null) throw …; if (p is null) throw …; return new Query(xs, p);` -/
def whereBody : List Nat := [
  0x6A, 0x02, 0x2D, 0x06, 0x73, 0x20, 0x00, 0x00, 0x00, 0x7A, 0x03, 0x2D, 0x06, 0x73, 0x20, 0x00, 0x00, 0x00, 0x7A, 0x02, 0x03, 0x73, 0x05, 0x00, 0x00, 0x00,
  0x2A]

/-- The constructor of the query: it stores the sequence and the condition. -/
def queryBody : List Nat := [
  0x3E, 0x02, 0x03, 0x7D, 0x33, 0x00, 0x00, 0x00, 0x02, 0x04, 0x7D, 0x34, 0x00, 0x00, 0x00, 0x2A]

/-- `t = new int[xs.Length]; for (i = 0; i < n; i++) { x = xs[i]; if (p(x)) t[c++] = x; } if (c == 0) return Array.Empty<int>(); r = new int[c]; for (i = 0; i < c; i++) r[i] = t[i]; return r;` -/
def toArrayBody : List Nat := [
  0x13, 0x30, 0x08, 0x00, 0x70, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x11, 0x02, 0x7B, 0x33, 0x00, 0x00, 0x00, 0x0A, 0x02, 0x7B, 0x34, 0x00, 0x00, 0x00, 0x0B,
  0x06, 0x8E, 0x69, 0x0C, 0x08, 0x8D, 0x28, 0x00, 0x00, 0x00, 0x13, 0x05, 0x16, 0x0D, 0x16, 0x13, 0x04, 0x09, 0x08, 0x2F, 0x22, 0x06, 0x09, 0x94, 0x13, 0x07,
  0x07, 0x11, 0x07, 0x6F, 0x1F, 0x00, 0x00, 0x00, 0x2C, 0x0D, 0x11, 0x05, 0x11, 0x04, 0x11, 0x07, 0x9E, 0x11, 0x04, 0x17, 0x58, 0x13, 0x04, 0x09, 0x17, 0x58,
  0x0D, 0x2B, 0xDA, 0x11, 0x04, 0x2D, 0x06, 0x28, 0x29, 0x00, 0x00, 0x00, 0x2A, 0x11, 0x04, 0x8D, 0x28, 0x00, 0x00, 0x00, 0x13, 0x06, 0x16, 0x0D, 0x09, 0x11,
  0x04, 0x2F, 0x0E, 0x11, 0x06, 0x09, 0x11, 0x05, 0x09, 0x94, 0x9E, 0x09, 0x17, 0x58, 0x0D, 0x2B, 0xED, 0x11, 0x06, 0x2A]

/-- The query is listed like a `Nullable`: what is not one of its own methods can hand it on, and is no valid code if it compares, tests, casts or stores it as an object. -/
def query : Nat := 50

def count : Method := ⟨2, 0, true, false, [.list .int32, .ref none], some .int32, 0x11000001, [.int32, .int32, .int32], countBody⟩
def condition : Method := ⟨3, 0, true, false, [.int32], some .bool, 0, [], [0x16, 0x02, 0x16, 0xFE, 0x02, 0x2A]⟩
def toArray : Method :=
  ⟨6, query, true, false, [.ref (some query)], some (.array .int32), 0x11000002, [.array .int32, .ref none, .int32, .int32, .int32, .array .int32, .array .int32, .int32], toArrayBody⟩

def methods : List Method := [
  -- `static int Positives(List<int> xs) => xs.Count(x => x > 0);`
  ⟨1, 0, true, false, [.list .int32], some .int32, 0, [], [0x4E, 0x02, 0x14, 0xFE, 0x06, 0x03, 0x00, 0x00, 0x00, 0x73, 0x1E, 0x00, 0x00, 0x00, 0x28, 0x02, 0x00, 0x00, 0x00, 0x2A]⟩,
  count, condition,
  ⟨4, query, true, false, [.array .int32, .ref none], some (.ref (some query)), 0, [], whereBody⟩,
  ⟨5, query, false, false, [.ref (some query), .array .int32, .ref none], none, 0, [], queryBody⟩,
  toArray,
  -- `static int[] OnlyPositive(int[] xs) => xs.Where(x => x > 0).ToArray();`
  ⟨7, 0, true, false, [.array .int32], some (.array .int32), 0, [],
    [0x62, 0x02, 0x14, 0xFE, 0x06, 0x03, 0x00, 0x00, 0x00, 0x73, 0x1E, 0x00, 0x00, 0x00, 0x28, 0x04, 0x00, 0x00, 0x00, 0x28, 0x06, 0x00, 0x00, 0x00, 0x2A]⟩]

def image (entry : Nat) (more : List Method := []) : Image where
  entry := entry
  methods := methods ++ more
  externals := [(30, .delegateNew), (31, .delegateInvoke [.int32] (some .bool)), (32, .exception .argumentNull 0), (33, .listCount), (34, .listItem .int32 .argumentOutOfRange)]
  fields := [⟨51, query, .array .int32⟩, ⟨52, query, .ref none⟩]
  classes := [⟨query, [query], true⟩]
  overrides := []
  statics := [(41, .emptyArray .int32)]
  optionals := [query]
  entries := [(40, .int32)]

/-! What the bytes say; `loaded` checks it against `load`. -/

def positivesCode : Code := ⟨8, [
    (0, .core (.ldarg 0), 1), (1, .ldnull, 2), (2, .ldftn 3, 8), (8, .newobj 30, 13), (13, .call 2, 18), (18, .core .ret, 19)], [], none⟩
def countCode : Code := ⟨8, [
    (0, .core (.ldarg 0), 1), (1, .core (.brtrue 9), 3), (3, .throwNew .argumentNull, 8), (8, .throw, 9), (9, .core (.ldarg 1), 10), (10, .core (.brtrue 18), 12),
    (12, .throwNew .argumentNull, 17), (17, .throw, 18), (18, .core (.ldarg 0), 19), (19, .callvirt 33, 24), (24, .stloc 0, 25), (25, .core (.ldcI4 0), 26),
    (26, .stloc 1, 27), (27, .core (.ldcI4 0), 28), (28, .stloc 2, 29), (29, .ldloc 1, 30), (30, .ldloc 0, 31), (31, .core (.bcmp .ge 58), 33),
    (33, .core (.ldarg 1), 34), (34, .core (.ldarg 0), 35), (35, .ldloc 1, 36), (36, .callvirt 34, 41), (41, .callvirt 31, 46), (46, .core (.brfalse 52), 48),
    (48, .ldloc 2, 49), (49, .core (.ldcI4 1), 50), (50, .core (.binop .add), 51), (51, .stloc 2, 52), (52, .ldloc 1, 53), (53, .core (.ldcI4 1), 54),
    (54, .core (.binop .add), 55), (55, .stloc 1, 56), (56, .core (.br 29), 58), (58, .ldloc 2, 59), (59, .core .ret, 60)], [], none⟩
def conditionCode : Code := ⟨8, [
    (0, .core (.ldarg 0), 1), (1, .core (.ldcI4 0), 2), (2, .core (.binop .cgt), 4), (4, .core .ret, 5)], [], none⟩
def whereCode : Code := ⟨8, [
    (0, .core (.ldarg 0), 1), (1, .core (.brtrue 9), 3), (3, .throwNew .argumentNull, 8), (8, .throw, 9), (9, .core (.ldarg 1), 10), (10, .core (.brtrue 18), 12),
    (12, .throwNew .argumentNull, 17), (17, .throw, 18), (18, .core (.ldarg 0), 19), (19, .core (.ldarg 1), 20), (20, .newobj 5, 25), (25, .core .ret, 26)], [], none⟩
def queryCode : Code := ⟨8, [
    (0, .core (.ldarg 0), 1), (1, .core (.ldarg 1), 2), (2, .stfld 51, 7), (7, .core (.ldarg 0), 8), (8, .core (.ldarg 2), 9), (9, .stfld 52, 14),
    (14, .core .ret, 15)], [], none⟩
def toArrayCode : Code := ⟨8, [
    (0, .core (.ldarg 0), 1), (1, .ldfld 51, 6), (6, .stloc 0, 7), (7, .core (.ldarg 0), 8), (8, .ldfld 52, 13), (13, .stloc 1, 14), (14, .ldloc 0, 15),
    (15, .ldlen, 16), (16, .convI4, 17), (17, .stloc 2, 18), (18, .ldloc 2, 19), (19, .newarr 40, 24), (24, .stloc 5, 26), (26, .core (.ldcI4 0), 27),
    (27, .stloc 3, 28), (28, .core (.ldcI4 0), 29), (29, .stloc 4, 31), (31, .ldloc 3, 32), (32, .ldloc 2, 33), (33, .core (.bcmp .ge 69), 35), (35, .ldloc 0, 36),
    (36, .ldloc 3, 37), (37, .ldelemI4, 38), (38, .stloc 7, 40), (40, .ldloc 1, 41), (41, .ldloc 7, 43), (43, .callvirt 31, 48), (48, .core (.brfalse 63), 50),
    (50, .ldloc 5, 52), (52, .ldloc 4, 54), (54, .ldloc 7, 56), (56, .stelem .i32, 57), (57, .ldloc 4, 59), (59, .core (.ldcI4 1), 60),
    (60, .core (.binop .add), 61), (61, .stloc 4, 63), (63, .ldloc 3, 64), (64, .core (.ldcI4 1), 65), (65, .core (.binop .add), 66), (66, .stloc 3, 67),
    (67, .core (.br 31), 69), (69, .ldloc 4, 71), (71, .core (.brtrue 79), 73), (73, .ldsfld 41, 78), (78, .core .ret, 79), (79, .ldloc 4, 81), (81, .newarr 40, 86),
    (86, .stloc 6, 88), (88, .core (.ldcI4 0), 89), (89, .stloc 3, 90), (90, .ldloc 3, 91), (91, .ldloc 4, 93), (93, .core (.bcmp .ge 109), 95), (95, .ldloc 6, 97),
    (97, .ldloc 3, 98), (98, .ldloc 5, 100), (100, .ldloc 3, 101), (101, .ldelemI4, 102), (102, .stelem .i32, 103), (103, .ldloc 3, 104),
    (104, .core (.ldcI4 1), 105), (105, .core (.binop .add), 106), (106, .stloc 3, 107), (107, .core (.br 90), 109), (109, .ldloc 6, 111), (111, .core .ret, 112)], [], none⟩
def onlyPositiveCode : Code := ⟨8, [
    (0, .core (.ldarg 0), 1), (1, .ldnull, 2), (2, .ldftn 3, 8), (8, .newobj 30, 13), (13, .call 4, 18), (18, .call 6, 23), (23, .core .ret, 24)], [], none⟩

def program (entry : Nat) : Program :=
  ⟨image entry, [(1, positivesCode), (2, countCode), (3, conditionCode), (4, whereCode), (5, queryCode), (6, toArrayCode), (7, onlyPositiveCode)]⟩

theorem loaded : load (image 1) = some (program 1) ∧ load (image 7) = some (program 7) := by decide +kernel
theorem isValid : (program 1).valid = true ∧ (program 7).valid = true := by decide +kernel

/-! ## Running these methods -/

abbrev num (b : BitVec 32) : Value := .num (.i32 b)
abbrev at_ (n : Nat) : BitVec 32 := .ofNat 32 n

theorem at_int {n : Nat} (h : n ≤ 0x7FFFFFC7) : (at_ n).toInt = n := by
  rw [BitVec.toInt_eq_toNat_of_lt] <;> simp only [BitVec.toNat_ofNat] <;> omega

/-- `if (i >= n)` for two numbers that fit. -/
theorem compare_ge {i n : Nat} (hi : i ≤ 0x7FFFFFC7) (hn : n ≤ 0x7FFFFFC7) : compare .ge (num (at_ i)) (num (at_ n)) = some (decide (n ≤ i)) := by
  simp only [compare, Cil.compare, Cil.test, at_int hi, at_int hn, Int.ofNat_le]

/-- What a delegate at `d` has to do so that going through a sequence says `q` about its entries: it answers, and it changes nothing. The user's condition is proven to do so, with
    an arbitrary entry; nothing here knows its code. -/
def Asks (p : Program) (heap : List Obj) (d : Nat) (q : BitVec 32 → Bool) : Prop :=
  ∃ target m, heap[d]? = some (.delegate target m) ∧ (p.image.method m).any (·.returns == some .bool) = true ∧
    ∀ b w, ∃ c n, enter p m (bound target ++ [num b]) = some c ∧ run p n c w = .returned (some (.num (Cil.flag (q b)))) w

/-- The call of the condition, as one step of the loop. -/
theorem ask {e : Nat} {d : Nat} {q : BitVec 32 → Bool} {b : BitVec 32} {w : World} {m : Method} {c : Code} {args locals rest : List Value} {pc next : Nat} {g : Frame} {u : World}
    (h : Asks (program e) w.heap d q) (hf : fetch c.instrs pc = some (.callvirt 31, next))
    (go : Reaches (program e) ⟨m, c, args, locals, .num (Cil.flag (q b)) :: rest, next⟩ w g u) :
    Reaches (program e) ⟨m, c, args, locals, num b :: .ref (some d) :: rest, pc⟩ w g u := by
  obtain ⟨t, k, hd, hk, h⟩ := h
  obtain ⟨f, n, hf', hr⟩ := h b w
  refine .call (c := f) (w1 := w) (r := ⟨m, c, args, locals, rest, next⟩) (made := none) (n := n) ?_ hr go
  simp only [step, hf]
  have e1 : (program e).image.method 31 = none := rfl
  have e2 : assoc (program e).image.externals 31 = some (.delegateInvoke [.int32] (some .bool)) := rfl
  have e3 : popArgs 2 (num b :: .ref (some d) :: rest) = some ([.ref (some d), num b], rest) := by simp [popArgs]
  simp only [exec, e1, e2, List.length_cons, List.length_nil, Nat.zero_add, e3, hd, hk, ite_true]
  cases t <;> simp only [bound, List.cons_append, List.nil_append] at hf' <;> simp only [hf']

theorem flag_zero (b : Bool) : isZero (.num (Cil.flag b)) = some (!b) := by cases b <;> rfl

/-- The step at an instruction that needs more than computing. -/
theorem step_at {p : Program} {f : Frame} {w : World} {i : Instr} {next : Nat} (h : fetch f.code.instrs f.pc = some (i, next)) : step p f w = exec p f w next i := by
  simp only [step, h]

/-! ## `Count` -/

/-- `Count` of a list with any number of entries is the number of those that meet the condition, for every condition that answers and changes nothing. -/
theorem counts {e : Nat} {w : World} {a d : Nat} {bs : List (BitVec 32)} {q : BitVec 32 → Bool} (ha : w.heap[a]? = some (.list .int32 (bs.map num)))
    (hl : bs.length ≤ 0x7FFFFFC7) (hq : Asks (program e) w.heap d q) :
    Returns (program e) (fun v u => v = some (num (at_ (bs.countP q))) ∧ u = w) ⟨count, countCode, [.ref (some a), .ref (some d)], [num 0, num 0, num 0], [], 0⟩ w := by
  let at29 (i : Nat) : Frame := ⟨count, countCode, [.ref (some a), .ref (some d)], [num (at_ bs.length), num (at_ i), num (at_ ((bs.take i).countP q))], [], 29⟩
  have loop : ∀ n f u, (∃ i, i ≤ bs.length ∧ n = bs.length - i ∧ f = at29 i ∧ w = u) →
      Returns (program e) (fun v u => v = some (num (at_ (bs.countP q))) ∧ u = w) f u := by
    refine loop_rule _ ?_
    rintro _ _ _ ⟨i, hi, rfl, rfl, rfl⟩
    have head : ∀ {g u}, Reaches (program e) ⟨count, countCode, [.ref (some a), .ref (some d)], (at29 i).locals, [], if decide (bs.length ≤ i) then 58 else 33⟩ w g u →
        Reaches (program e) (at29 i) w g u := fun h => .next rfl (.next rfl (.next (by
      simp only [at29, step, show fetch countCode.instrs 31 = some (.core (.bcmp .ge 58), 33) from rfl, exec, compare_ge (Nat.le_trans hi hl) hl]) h))
    by_cases hlt : i < bs.length
    · right
      have hn : decide (bs.length ≤ i) = false := by simp; omega
      have item : element w.heap true .int32 a (at_ i) = some (some (num bs[i])) := by
        simp only [element, ha, true_and, ite_true, BitVec.toNat_ofNat, Nat.mod_eq_of_lt (show i < 2 ^ 32 by omega), List.getElem?_map, List.getElem?_eq_getElem hlt, Option.map_some]
        rfl
      refine ⟨_, at29 (i + 1), w, ?_, ⟨i + 1, hlt, rfl, rfl, rfl⟩, head ?_⟩
      · omega
      rw [hn]
      refine .next rfl (.next rfl (.next rfl (.next (by
        rw [step_at (i := (.callvirt 34)) (next := 41) rfl]
        simp only [exec, show (program e).image.method 34 = none from rfl, show assoc (program e).image.externals 34 = some (.listItem .int32 .argumentOutOfRange) from rfl, item]
        rfl) (ask hq rfl ?_))))
      have bump (k : Nat) : at_ k + 1 = at_ (k + 1) := by simp [at_, BitVec.ofNat_add]
      have next : (bs.take (i + 1)).countP q = (bs.take i).countP q + if q bs[i] then 1 else 0 := by
        rw [List.take_add_one, List.getElem?_eq_getElem hlt, List.countP_append]; simp [List.countP_cons]
      refine .next (by
        rw [step_at (i := (.core (.brfalse 52))) (next := 48) rfl]
        simp only [exec, flag_zero]; rfl) ?_
      cases hb : q bs[i]
      · simp only [hb, Bool.false_eq_true, ite_false, Nat.add_zero] at next
        refine .next rfl (.next rfl (.next rfl (.next rfl (.next rfl ?_))))
        simp only [at29, next]
        rw [← bump i]; exact .refl
      · simp only [hb, ite_true] at next
        refine .next rfl (.next rfl (.next rfl (.next rfl (.next rfl (.next rfl (.next rfl (.next rfl (.next rfl ?_))))))))
        simp only [at29, next]
        rw [← bump i, ← bump (List.countP q (List.take i bs))]; exact .refl
    · left
      have : i = bs.length := by omega
      subst this
      refine .of_reaches (head (by rw [show decide (bs.length ≤ bs.length) = true by simp]; exact .next rfl .refl)) ⟨1, _, w, rfl, ?_, rfl⟩
      simp [List.take_length]
  refine .of_reaches ?_ (loop _ _ _ ⟨0, Nat.zero_le _, rfl, rfl, rfl⟩)
  refine .next rfl (.next rfl (.next rfl (.next rfl (.next rfl (.next (by
    rw [step_at (i := (.callvirt 33)) (next := 24) rfl]
    simp only [exec, show (program e).image.method 33 = none from rfl, show assoc (program e).image.externals 33 = some .listCount from rfl, ha, List.length_map]
    rfl) (.next rfl (.next rfl (.next rfl (.next rfl (.next rfl .refl))))))))))


/-! ## `Where` and `ToArray` -/

theorem Asks.more {p : Program} {heap : List Obj} {d : Nat} {q : BitVec 32 → Bool} (h : Asks p heap d q) (extra : List Obj) : Asks p (heap ++ extra) d q := by
  obtain ⟨t, m, hd, h⟩ := h
  exact ⟨t, m, by rw [List.getElem?_append_left (List.getElem?_eq_some_iff.mp hd).1]; exact hd, h⟩

theorem set_next {α : Type} (ys : List α) (m : Nat) (z v : α) : (ys ++ List.replicate (m + 1) z).set ys.length v = (ys ++ [v]) ++ List.replicate m z := by
  simp [List.replicate_succ]

theorem modify_last {α : Type} (h : List α) (x : α) (f : α → α) : (h ++ [x]).modify h.length f = h ++ [f x] := by
  induction h with
  | nil => rfl
  | cons y h ih => simpa using ih

theorem getElem?_last {α : Type} (h : List α) (x : α) : (h ++ [x])[h.length]? = some x := by simp

/-- One step at an instruction that needs more than computing. -/
theorem go_on {p : Program} {f f' g : Frame} {w w' u : World} (i : Instr) (next : Nat) (hf : fetch f.code.instrs f.pc = some (i, next)) (h : exec p f w next i = .next f' w')
    (hr : Reaches p f' w' g u) : Reaches p f w g u := .next ((step_at hf).trans h) hr

/-- A new array of `n` zeros, as one step. -/
theorem new_array {e n : Nat} {f : Frame} {w : World} {s : List Value} {next : Nat} (hs : f.stack = num (at_ n) :: s) (hn : n ≤ 0x7FFFFFC7) :
    exec (program e) f w next (.newarr 40) =
      .next { f with pc := next, stack := .ref (some w.heap.length) :: s } { w with heap := w.heap ++ [.array .int32 (List.replicate n (num 0))] } := by
  have h1 : ¬ ((n : Int) < 0) := by omega
  have h2 : (at_ n).toNat = n := by rw [BitVec.toNat_ofNat]; omega
  simp only [exec, show assoc (program e).image.entries 40 = some .int32 from rfl, hs, at_int hn, h1, h2, hn, ite_true, ite_false]
  rfl

/-- A store at the end of what is filled so far, into the array that was made last. -/
theorem store_next {e : Nat} {f : Frame} {w : World} {s : List Value} {next : Nat} {h : List Obj} {ys : List Value} {m k : Nat} {b : BitVec 32}
    (hk : k = ys.length) (hs : f.stack = num b :: num (at_ k) :: .ref (some h.length) :: s) (hw : w.heap = h ++ [.array .int32 (ys ++ List.replicate (m + 1) (num 0))]) (hl : ys.length ≤ 0x7FFFFFC7) :
    exec (program e) f w next (.stelem .i32) =
      .next { f with pc := next, stack := s } { w with heap := h ++ [.array .int32 ((ys ++ [num b]) ++ List.replicate m (num 0))] } := by
  subst hk
  have h2 : (at_ ys.length).toNat = ys.length := by rw [BitVec.toNat_ofNat]; omega
  have h3 : ys.length < (ys ++ List.replicate (m + 1) (num 0)).length := by simp
  simp only [exec, hs, storeEntry, hw, getElem?_last, h2, h3, ite_true, modify_last, setEntry, set_next]
  rfl

theorem load_entry {heap : List Obj} {a i : Nat} {xs : List Value} {b : BitVec 32} (ha : heap[a]? = some (.array .int32 xs)) (hx : xs[i]? = some (num b)) (hi : i ≤ 0x7FFFFFC7) :
    element heap false .int32 a (at_ i) = some (some (num b)) := by
  have h2 : (at_ i).toNat = i := by rw [BitVec.toNat_ofNat]; omega
  simp only [element, ha, true_and, ite_true, h2, hx]; rfl

theorem exec_ldelem {p : Program} {f : Frame} {w : World} {next a : Nat} {i b : BitVec 32} {s : List Value} (hs : f.stack = num i :: .ref (some a) :: s)
    (h : element w.heap false .int32 a i = some (some (num b))) : exec p f w next .ldelemI4 = .next { f with pc := next, stack := num b :: s } w := by
  simp only [exec, hs, h]

theorem exec_bge {p : Program} {f : Frame} {w : World} {next t i n : Nat} {s : List Value} (hs : f.stack = num (at_ n) :: num (at_ i) :: s) (hi : i ≤ 0x7FFFFFC7) (hn : n ≤ 0x7FFFFFC7) :
    exec p f w next (.core (.bcmp .ge t)) = .next { f with pc := if n ≤ i then t else next, stack := s } w := by
  simp only [exec, hs, compare_ge hi hn]
  by_cases h : n ≤ i <;> simp [h]

theorem bump (k : Nat) : at_ k + 1 = at_ (k + 1) := by simp [at_, BitVec.ofNat_add]

/-- What `ToArray` of a query leaves: an array with the entries that meet the condition, in their order, and every object from before as it was. -/
def Filtered (w : World) (bs : List (BitVec 32)) (q : BitVec 32 → Bool) (v : Option Value) (u : World) : Prop :=
  ∃ r extra, v = some (.ref (some r)) ∧ u = { w with heap := w.heap ++ extra } ∧ u.heap[r]? = some (.array .int32 ((bs.filter q).map num))

/-- The second loop copies the entries that were kept into an array of their number. -/
theorem copies {e : Nat} {w : World} {args : List Value} {l0 l1 l2 l3 l6 l7 : Value} {h : List Obj} {ks : List (BitVec 32)} {m : Nat}
    (hw : w.heap = h ++ [.array .int32 (ks.map num ++ List.replicate m (num 0))]) (hl : ks.length ≤ 0x7FFFFFC7) (h0 : ks ≠ []) :
    Returns (program e) (fun v u => ∃ r extra, v = some (.ref (some r)) ∧ u = { w with heap := h ++ extra } ∧ u.heap[r]? = some (.array .int32 (ks.map num)))
      ⟨toArray, toArrayCode, args, [l0, l1, l2, l3, num (at_ ks.length), .ref (some h.length), l6, l7], [], 69⟩ w := by
  let out (i : Nat) : World := { w with heap := w.heap ++ [.array .int32 ((ks.take i).map num ++ List.replicate (ks.length - i) (num 0))] }
  let at90 (i : Nat) : Frame := ⟨toArray, toArrayCode, args, [l0, l1, l2, num (at_ i), num (at_ ks.length), .ref (some h.length), .ref (some w.heap.length), l7], [], 90⟩
  have loop : ∀ n f u, (∃ i, i ≤ ks.length ∧ n = ks.length - i ∧ f = at90 i ∧ out i = u) →
      Returns (program e) (fun v u => ∃ r extra, v = some (.ref (some r)) ∧ u = { w with heap := h ++ extra } ∧ u.heap[r]? = some (.array .int32 (ks.map num))) f u := by
    refine loop_rule _ ?_
    rintro _ _ _ ⟨i, hi, rfl, rfl, rfl⟩
    have head : ∀ {g u}, Reaches (program e) { at90 i with pc := if ks.length ≤ i then 109 else 95 } (out i) g u → Reaches (program e) (at90 i) (out i) g u := fun h =>
      .next rfl (.next rfl (go_on (.core (.bcmp .ge 109)) 95 rfl (exec_bge rfl (Nat.le_trans hi hl) hl) h))
    by_cases hlt : i < ks.length
    · right
      have hlen : ((ks.take i).map num).length = i := by simp; omega
      refine ⟨_, at90 (i + 1), out (i + 1), ?_, ⟨i + 1, hlt, rfl, rfl, rfl⟩, head ?_⟩
      · omega
      rw [ite_eq_right (by omega)]
      have read : element (out i).heap false .int32 h.length (at_ i) = some (some (num ks[i])) := by
        refine load_entry (xs := ks.map num ++ List.replicate m (num 0)) ?_ ?_ (by omega)
        · show (w.heap ++ _)[h.length]? = _
          rw [hw, List.getElem?_append_left (by simp), getElem?_last]
        · rw [List.getElem?_append_left (by simpa using hlt)]; simp [hlt]
      have full : (out i).heap = w.heap ++ [.array .int32 ((ks.take i).map num ++ List.replicate (ks.length - (i + 1) + 1) (num 0))] := by
        simp only [out]; rw [show ks.length - i = ks.length - (i + 1) + 1 by omega]
      refine .next rfl (.next rfl (.next rfl (.next rfl ?_)))
      refine go_on .ldelemI4 102 rfl (exec_ldelem rfl read) ?_
      refine go_on (.stelem .i32) 103 rfl (store_next hlen.symm rfl full (by omega)) ?_
      refine .next rfl (.next rfl (.next rfl (.next rfl (.next rfl ?_))))
      have : (ks.take i).map num ++ [num ks[i]] = (ks.take (i + 1)).map num := by
        rw [List.take_add_one, List.getElem?_eq_getElem hlt, List.map_append]; rfl
      rw [this]
      simp only [at90, out]
      rw [← bump i]; exact .refl
    · left
      have : i = ks.length := by omega
      subst this
      refine .of_reaches (head (by rw [ite_eq_left (Nat.le_refl _)]; exact .next rfl .refl)) ⟨1, _, _, rfl, w.heap.length,
        [.array .int32 (ks.map num ++ List.replicate m (num 0)), .array .int32 ((ks.take ks.length).map num ++ List.replicate (ks.length - ks.length) (num 0))], rfl, ?_, ?_⟩
      · simp only [out, hw, List.append_assoc]; rfl
      · simp [out]
  have pos : (at_ ks.length).toInt ≠ 0 := by
    rw [at_int hl]; have := List.length_pos_iff.mpr h0; omega
  refine .of_reaches ?_ (loop _ _ _ ⟨0, Nat.zero_le _, rfl, rfl, rfl⟩)
  refine .next rfl ?_
  refine go_on (f' := ⟨toArray, toArrayCode, args, [l0, l1, l2, l3, num (at_ ks.length), .ref (some h.length), l6, l7], [], 79⟩) (w' := w) (.core (.brtrue 79)) 73 rfl
    (by simp only [exec, isZero, Cil.isZero, Cil.test, pos, decide_false, Bool.false_eq_true, ite_false]) ?_
  refine .next rfl ?_
  refine go_on (.newarr 40) 86 rfl (new_array rfl hl) ?_
  refine .next rfl (.next rfl (.next rfl ?_))
  simp only [at90, out, List.take_zero, List.map_nil, List.nil_append, Nat.sub_zero]
  exact .refl

/-- `ToArray` of a query over an array with any number of entries. -/
theorem filters {e : Nat} {w : World} {o a d z : Nat} {exact : Option Nat} {types : List Nat} {fields : Nat → Value} {bs : List (BitVec 32)} {q : BitVec 32 → Bool}
    (ho : w.heap[o]? = some (.inst exact types fields)) (ht : types.contains query = true) (h1 : fields 51 = .ref (some a)) (h2 : fields 52 = .ref (some d))
    (ha : w.heap[a]? = some (.array .int32 (bs.map num))) (hl : bs.length ≤ 0x7FFFFFC7) (hq : Asks (program e) w.heap d q)
    (hz : w.statics 41 = .ref (some z)) (hempty : w.heap[z]? = some (.array .int32 [])) :
    Returns (program e) (Filtered w bs q) ⟨toArray, toArrayCode, [.ref (some o)], [.ref none, .ref none, num 0, num 0, num 0, .ref none, .ref none, num 0], [], 0⟩ w := by
  let kept (i : Nat) := (bs.take i).filter q
  have short (i : Nat) : (kept i).length ≤ i := Nat.le_trans (List.length_filter_le ..) (by rw [List.length_take]; omega)
  have small (i : Nat) : (kept i).length ≤ bs.length := Nat.le_trans (List.length_filter_le ..) (by rw [List.length_take]; omega)
  let out (i : Nat) : World := { w with heap := w.heap ++ [.array .int32 ((kept i).map num ++ List.replicate (bs.length - (kept i).length) (num 0))] }
  let at31 (i : Nat) (x : Value) : Frame :=
    ⟨toArray, toArrayCode, [.ref (some o)], [.ref (some a), .ref (some d), num (at_ bs.length), num (at_ i), num (at_ (kept i).length), .ref (some w.heap.length), .ref none, x], [], 31⟩
  have loop : ∀ n f u, (∃ i x, i ≤ bs.length ∧ n = bs.length - i ∧ f = at31 i x ∧ out i = u) → Returns (program e) (Filtered w bs q) f u := by
    refine loop_rule _ ?_
    rintro _ _ _ ⟨i, x, hi, rfl, rfl, rfl⟩
    have head : ∀ {g u}, Reaches (program e) { at31 i x with pc := if bs.length ≤ i then 69 else 35 } (out i) g u → Reaches (program e) (at31 i x) (out i) g u := fun h =>
      .next rfl (.next rfl (go_on (.core (.bcmp .ge 69)) 35 rfl (exec_bge rfl (Nat.le_trans hi hl) hl) h))
    by_cases hlt : i < bs.length
    · right
      refine ⟨_, at31 (i + 1) (num bs[i]), out (i + 1), ?_, ⟨i + 1, _, hlt, rfl, rfl, rfl⟩, head ?_⟩
      · omega
      rw [ite_eq_right (by omega)]
      have read : element (out i).heap false .int32 a (at_ i) = some (some (num bs[i])) := by
        refine load_entry (xs := bs.map num) ?_ (by simp [hlt]) (by omega)
        show (w.heap ++ _)[a]? = _
        rw [List.getElem?_append_left (List.getElem?_eq_some_iff.mp ha).1]; exact ha
      refine .next rfl (.next rfl ?_)
      refine go_on .ldelemI4 38 rfl (exec_ldelem rfl read) ?_
      refine .next rfl (.next rfl (.next rfl (ask (hq.more _) rfl ?_)))
      refine go_on (.core (.brfalse 63)) 50 rfl (by simp only [exec, flag_zero]; rfl) ?_
      have next : kept (i + 1) = kept i ++ if q bs[i] then [bs[i]] else [] := by
        simp only [kept]
        rw [List.take_add_one, List.getElem?_eq_getElem hlt, List.filter_append]; simp [List.filter_cons]
      cases hb : q bs[i]
      · simp only [hb, Bool.false_eq_true, ite_false, List.append_nil] at next
        refine .next rfl (.next rfl (.next rfl (.next rfl (.next rfl ?_))))
        simp only [at31, out, next]
        rw [← bump i]; exact .refl
      · simp only [hb, ite_true] at next
        have more : (kept (i + 1)).length = (kept i).length + 1 := by rw [next]; simp
        have room : bs.length - (kept i).length = bs.length - (kept (i + 1)).length + 1 := by have := short i; omega
        have full : (out i).heap = w.heap ++ [.array .int32 ((kept i).map num ++ List.replicate (bs.length - (kept (i + 1)).length + 1) (num 0))] := by simp only [out]; rw [room]
        refine .next rfl (.next rfl (.next rfl ?_))
        refine go_on (.stelem .i32) 57 rfl (store_next (List.length_map _).symm rfl full (by rw [List.length_map]; have := small i; omega)) ?_
        refine .next rfl (.next rfl (.next rfl (.next rfl (.next rfl (.next rfl (.next rfl (.next rfl (.next rfl ?_))))))))
        have : (kept i).map num ++ [num bs[i]] = (kept (i + 1)).map num := by rw [next]; simp
        rw [this]
        simp only [at31, out, more]
        rw [← bump i, ← bump (kept i).length]; exact .refl
    · left
      have : i = bs.length := by omega
      subst this
      have all : kept bs.length = bs.filter q := by simp only [kept, List.take_length]
      refine .of_reaches (head (by rw [ite_eq_left (Nat.le_refl _)]; exact .refl)) ?_
      by_cases h0 : bs.filter q = []
      · have load : exec (program e) { at31 bs.length x with pc := 73 } (out bs.length) 78 (.ldsfld 41) = .next { at31 bs.length x with pc := 78, stack := [.ref (some z)] } (out bs.length) := by
          simp only [exec, show assoc (program e).image.statics 41 = some (.emptyArray .int32) from rfl, out, hz]; rfl
        have jump : exec (program e) { at31 bs.length x with pc := 71, stack := [num (at_ (kept bs.length).length)] } (out bs.length) 73 (.core (.brtrue 79)) =
            .next { at31 bs.length x with pc := 73 } (out bs.length) := by
          simp only [exec, all, h0]; rfl
        refine .of_reaches (.next rfl (go_on _ 73 rfl jump (go_on _ 78 rfl load .refl))) ⟨1, _, _, rfl, z, _, rfl, rfl, ?_⟩
        show (w.heap ++ _)[z]? = _
        rw [List.getElem?_append_left (List.getElem?_eq_some_iff.mp hempty).1, hempty, h0]; rfl
      · have hw : (out bs.length).heap = w.heap ++ [.array .int32 ((bs.filter q).map num ++ List.replicate (bs.length - (kept bs.length).length) (num 0))] := by simp only [out, all]
        obtain ⟨n, v, u, hr, r, extra, rfl, rfl, hget⟩ := copies (e := e) (args := [.ref (some o)]) (l0 := .ref (some a)) (l1 := .ref (some d)) (l2 := num (at_ bs.length))
          (l3 := num (at_ bs.length)) (l6 := .ref none) (l7 := x) hw (by rw [← all]; have := small bs.length; omega) h0
        refine ⟨n, _, _, ?_, r, extra, rfl, rfl, hget⟩
        simp only [at31, all]; exact hr
  refine .of_reaches ?_ (loop _ _ _ ⟨0, num 0, Nat.zero_le _, rfl, rfl, rfl⟩)
  have field (f : Nat) (k : Kind) (hf : (program e).image.field f = some ⟨f, query, k⟩) : (program e).image.load w.heap o f = some (fields f) := by
    simp only [Image.load, hf, ho, ht, ite_true]
  refine .next rfl ?_
  refine go_on (.ldfld 51) 6 rfl (by simp only [exec, field 51 _ rfl, h1]; rfl) ?_
  refine .next rfl (.next rfl ?_)
  refine go_on (.ldfld 52) 13 rfl (by simp only [exec, field 52 _ rfl, h2]; rfl) ?_
  refine .next rfl (.next rfl ?_)
  refine go_on .ldlen 16 rfl (by simp only [exec, ha, List.length_map]; rfl) ?_
  refine .next rfl (.next rfl (.next rfl ?_))
  refine go_on (.newarr 40) 24 rfl (new_array rfl hl) ?_
  refine .next rfl (.next rfl (.next rfl (.next rfl (.next rfl ?_))))
  exact .refl


/-! ## The entries below a position

What a clause about the entries passed so far has to give the proof of a loop (ADR-70, for issues 567 and 580). Without an entry at `i`, and for a bound beyond the end, `take` is all. -/

theorem below_next {α : Type} {xs : List α} {p : α → Bool} {i : Nat} (h : i < xs.length) : (xs.take (i + 1)).all p = ((xs.take i).all p && p xs[i]) := by
  rw [List.take_add_one, List.getElem?_eq_getElem h, List.all_append]
  simp only [Option.toList_some, List.all_cons, List.all_nil, Bool.and_true]

theorem below_entry {α : Type} {xs : List α} {p : α → Bool} {i n : Nat} {x : α} (h : (xs.take n).all p = true) (hi : i < n) (hx : xs[i]? = some x) : p x = true :=
  List.all_eq_true.mp h x (List.mem_iff_getElem?.mpr ⟨i, by rw [List.getElem?_take_of_lt hi]; exact hx⟩)

/-! ## Two rules, for every length -/

def positive (b : BitVec 32) : Bool := decide ((0 : BitVec 32).toInt < b.toInt)

/-- The user's condition answers, and changes nothing. In the product the symbolic executor shows that for the code of each condition, with an arbitrary entry. -/
theorem condition_answers {e : Nat} (w : World) (extra : List Obj) :
    Asks (program e) (w.heap ++ [.delegate none 3] ++ extra) w.heap.length positive := by
  refine ⟨none, 3, by rw [List.append_assoc, List.getElem?_append_right (Nat.le_refl _)]; simp, rfl, fun b u => ?_⟩
  have whole : Returns (program e) (fun v u' => v = some (.num (Cil.flag (positive b))) ∧ u' = u) ⟨condition, conditionCode, [num b], [], [], 0⟩ u := by
    refine .of_reaches (.next rfl (.next rfl (go_on (.core (.binop .cgt)) 4 rfl (f' := ⟨condition, conditionCode, [num b], [], [.num (Cil.flag (positive b))], 4⟩) (w' := u) ?_ .refl))) ⟨1, _, _, by cases positive b <;> rfl, rfl, rfl⟩
    rfl
  obtain ⟨n, _, _, hr, rfl, rfl⟩ := whole
  exact ⟨_, n, rfl, hr⟩

/-- `place.All(x => x > 0)`, as ADR-63 says it: the sequence compared with itself. -/
def allPositive (place : Place) : Items :=
  ⟨place, place, [.value ⟨.arg 0, [], false⟩ .int32], .binary .gt false (.param 0 .int32) (.const (.int32 0)), false, none, false⟩

theorem all_read {i : Image} {v : View} {place : Place} {a : Nat} {l : Bool} {bs : List (BitVec 32)} (hp : place.at i v = some (.ref (some a))) (ho : place.old = false)
    (ha : v.after[a]? = some (.items l .int32 (bs.map num))) : (allPositive place).read i v = .bool (bs.all positive) := by
  have entries (b : BitVec 32) : (allPositive place).entries i v (num b) (num b) = positive b := rfl
  have pairs : ∀ bs : List (BitVec 32), (((bs.map num).zip (bs.map num)).all fun e => (allPositive place).entries i v e.1 e.2) = bs.all positive := by
    intro bs
    induction bs with
    | nil => rfl
    | cons b bs ih => simp only [List.map_cons, List.zip_cons_cons, List.all_cons, entries, ih]
  have h1 : (allPositive place).left = place := rfl
  have h2 : (allPositive place).right = place := rfl
  have h3 : (allPositive place).anyOrder = false := rfl
  have h4 : (allPositive place).upTo = none := rfl
  have h5 : (allPositive place).count = false := rfl
  simp only [Items.read, Items.cut, h1, h2, h3, h4, h5, hp, ho, ha, Bool.false_eq_true, ite_false, pairs, beq_self_eq_true, Bool.true_and]

/-- `Requires(xs != null); Ensures(r => r >= 0 && r <= xs.Count && (r == xs.Count) == xs.All(x => x > 0))` -/
def positives : Contract where
  params := [.list .int32]
  returns := some .int32
  observe := [.isNull ⟨.arg 0, [], true⟩, .value ⟨.arg 0, [lengthStep], false⟩ .int32]
  items := [allPositive ⟨.arg 0, [], false⟩]
  requires := .unary .not false (.param 0 .bool)
  ensures := .binary .and false (.binary .and false (.binary .le false (.const (.int32 0)) (.result .int32)) (.binary .le false (.result .int32) (.param 1 .int32)))
    (.binary .eq false (.binary .eq false (.result .int32) (.param 1 .int32)) (.param 2 .bool))

/-- `Requires(xs != null); Ensures(r => r != null && r.All(x => x > 0) && r.Length <= xs.Length && (r.Length == xs.Length) == xs.All(x => x > 0))` -/
def onlyPositives : Contract where
  params := [.array .int32]
  returns := some (.array .int32)
  observe := [.isNull ⟨.arg 0, [], true⟩, .isNull ⟨.result, [], false⟩, .value ⟨.result, [lengthStep], false⟩ .int32, .value ⟨.arg 0, [lengthStep], false⟩ .int32]
  items := [allPositive ⟨.result, [], false⟩, allPositive ⟨.arg 0, [], false⟩]
  requires := .unary .not false (.param 0 .bool)
  ensures := .binary .and false (.binary .and false (.unary .not false (.param 1 .bool)) (.param 4 .bool))
    (.binary .and false (.binary .le false (.param 2 .int32) (.param 3 .int32)) (.binary .eq false (.binary .eq false (.param 2 .int32) (.param 3 .int32)) (.param 5 .bool)))

/-- The numbers in an array or a list of `int`. -/
theorem numbers {i : Image} {w : World} {a : Nat} {l : Bool} {items : List Value} (hw : w.Ok i) (ha : w.heap[a]? = some (.items l .int32 items)) :
    ∃ bs : List (BitVec 32), items = bs.map num ∧ bs.length ≤ 0x7FFFFFC7 := by
  obtain ⟨hl, hk⟩ := hw.arrays _ _ _ _ ha
  have : ∀ vs : List Value, (∀ v ∈ vs, HasKind i w.heap .int32 v) → ∃ bs : List (BitVec 32), vs = bs.map num := by
    intro vs
    induction vs with
    | nil => exact fun _ => ⟨[], rfl⟩
    | cons v vs ih =>
      intro h
      obtain ⟨b, rfl⟩ := h v (by simp)
      obtain ⟨bs, rfl⟩ := ih fun v hv => h v (List.mem_cons_of_mem _ hv)
      exact ⟨b :: bs, rfl⟩
  obtain ⟨bs, rfl⟩ := this items hk
  exact ⟨bs, rfl, by simpa using hl⟩

theorem later {h : List Obj} {a : Nat} {o : Obj} (ha : h[a]? = some o) (extra : List Obj) : (h ++ extra)[a]? = some o := by
  rw [List.getElem?_append_left (List.getElem?_eq_some_iff.mp ha).1]; exact ha

/-- The number of entries that meet the condition is the length exactly if all of them do. -/
theorem countP_all (bs : List (BitVec 32)) : decide (bs.countP positive = bs.length) = bs.all positive := by
  rw [Bool.eq_iff_iff, decide_eq_true_iff, List.countP_eq_length, List.all_eq_true]

theorem positives_proven : positives.Obligation (image 1) := by
  refine ⟨program 1, loaded.1, isValid.1, rfl, ?_⟩
  intro args w hw hargs _ pre
  cases hargs with
  | cons h1 rest =>
    cases rest
    obtain ⟨r, rfl, hr⟩ := h1
    cases r with
    | none => exact absurd pre (by intro h; cases h)
    | some a =>
      obtain ⟨items, ha⟩ := hr a rfl
      obtain ⟨bs, rfl, hl⟩ := numbers hw ha
      let w1 : World := { w with heap := w.heap ++ [.delegate none 3] }
      have ha1 : w1.heap[a]? = some (.list .int32 (bs.map num)) := later ha _
      obtain ⟨n, v, u, hrun, rfl, rfl⟩ := counts (e := 1) ha1 hl (by have := condition_answers (e := 1) w []; rwa [List.append_nil] at this)
      have whole : Returns (program 1) (fun v u => v = some (num (at_ (bs.countP positive))) ∧ u = w1) ⟨methods[0], positivesCode, [.ref (some a)], [], [], 0⟩ w := by
        refine .of_reaches (.next rfl (.next rfl (.next rfl (.next (w' := w1) rfl (.call (c := ⟨count, countCode, [.ref (some a), .ref (some w.heap.length)], [num 0, num 0, num 0], [], 0⟩)
          (r := ⟨methods[0], positivesCode, [.ref (some a)], [], [], 18⟩) (made := none) rfl hrun .refl))))) ⟨1, _, _, rfl, rfl, rfl⟩
      obtain ⟨n', _, _, hrun', rfl, rfl⟩ := whole
      refine ⟨_, n', _, _, rfl, hrun', ?_⟩
      have hc : bs.countP positive ≤ bs.length := List.countP_le_length
      have all := all_read (i := image 1) (v := ⟨[.ref (some a)], w.heap, w1.heap, some (num (at_ (bs.countP positive))), w.texts⟩) (place := ⟨.arg 0, [], false⟩) rfl rfl ha1
      have len : Observation.read (image 1) ⟨[.ref (some a)], w.heap, w1.heap, some (num (at_ (bs.countP positive))), w.texts⟩ (.value ⟨.arg 0, [lengthStep], false⟩ .int32) = .int32 (at_ bs.length) := by
        simp only [Observation.read, Place.at, List.getElem?_cons_zero, deref, Image.step, Bool.false_eq_true, ite_false, ha1, ite_true, List.length_map]; rfl
      change Selvage.Holds [.bool false, Observation.read _ _ _, Items.read _ _ _] (some (.int32 (at_ (bs.countP positive)))) positives.ensures
      rw [show (program 1).image = image 1 from rfl, all, len]
      have e1 := at_int (Nat.le_trans hc hl)
      have e2 := at_int hl
      rw [← countP_all]
      simp only [Selvage.Holds, positives, eval, List.getElem?_cons_zero, List.getElem?_cons_succ, Val.ty, ite_true]
      have f1 : Selvage.binop .le false (.int32 0) (.int32 (at_ (bs.countP positive))) = .ok (.bool (decide ((0 : BitVec 32).toInt ≤ (at_ (bs.countP positive)).toInt))) := rfl
      have f2 : Selvage.binop .le false (.int32 (at_ (bs.countP positive))) (.int32 (at_ bs.length)) = .ok (.bool (decide ((at_ (bs.countP positive)).toInt ≤ (at_ bs.length).toInt))) := rfl
      have f3 : Selvage.binop .eq false (.int32 (at_ (bs.countP positive))) (.int32 (at_ bs.length)) = .ok (.bool (decide ((at_ (bs.countP positive)).toInt = (at_ bs.length).toInt))) := rfl
      have f4 (a b : Bool) : Selvage.binop .eq false (.bool a) (.bool b) = .ok (.bool (a == b)) := rfl
      rw [e1] at f1
      rw [e1, e2] at f2 f3
      have g1 : decide ((0 : BitVec 32).toInt ≤ (bs.countP positive : Int)) = true := by simp
      have g2 : decide ((bs.countP positive : Int) ≤ bs.length) = true := by simpa using hc
      simp only [f1, f2, f3, f4, g1, g2, Int.ofNat_inj, beq_self_eq_true]

/-- `Where` makes the query and calls nothing: the only change is the new object. -/
theorem queries {e a d : Nat} (w : World) :
    Returns (program e) (fun v u => ∃ types fields, v = some (.ref (some w.heap.length)) ∧ u = { w with heap := w.heap ++ [.inst (some query) types fields] } ∧
      types.contains query = true ∧ fields 51 = .ref (some a) ∧ fields 52 = .ref (some d)) ⟨methods[3], whereCode, [.ref (some a), .ref (some d)], [], [], 0⟩ w := by
  let self : Value := .ref (some w.heap.length)
  let blank : Obj := (image e).blank ⟨query, [query], true⟩
  let made (o : Obj) : World := { w with heap := w.heap ++ [o] }
  have put (o : Obj) (f : Nat) (k : Kind) (r : Nat) (hf : (image e).field f = some ⟨f, query, k⟩) (ho : ∃ fields, o = .inst (some query) [query] fields) (hk : k.accepts (.ref (some r)) = true) :
      (image e).store (made o).heap w.heap.length f (.ref (some r)) = some (made (setField o f (.ref (some r)))).heap := by
    obtain ⟨fields, rfl⟩ := ho
    have : (image e).load (made (.inst (some query) [query] fields)).heap w.heap.length f = some (fields f) := by
      simp only [Image.load, hf, made, getElem?_last]; rfl
    simp only [Image.store, hf, this, hk, ite_true, made, modify_last]
  have s1 := put blank 51 (.array .int32) a rfl ⟨_, rfl⟩ rfl
  have s2 := put (setField blank 51 (.ref (some a))) 52 (.ref none) d rfl ⟨_, rfl⟩ rfl
  obtain ⟨n, _, _, hr, rfl, rfl⟩ : Returns (program e) (fun v u => v = none ∧ u = made (setField (setField blank 51 (.ref (some a))) 52 (.ref (some d))))
      ⟨methods[4], queryCode, [self, .ref (some a), .ref (some d)], [], [], 0⟩ (made blank) := by
    refine .of_reaches (g := ⟨methods[4], queryCode, [self, .ref (some a), .ref (some d)], [], [], 14⟩)
      (u := made (setField (setField blank 51 (.ref (some a))) 52 (.ref (some d)))) (.next rfl (.next rfl ?_)) ⟨1, _, _, rfl, rfl, rfl⟩
    refine go_on (.stfld 51) 7 rfl (by simp only [exec, self]; rw [show (program e).image = image e from rfl, s1]) ?_
    refine .next rfl (.next rfl ?_)
    refine go_on (.stfld 52) 14 rfl (by simp only [exec]; rw [show (program e).image = image e from rfl]; erw [s2]) ?_
    exact .refl
  refine .of_reaches (.next rfl (.next rfl (.next rfl (.next rfl (.next rfl (.next rfl
    (.call (c := ⟨methods[4], queryCode, [self, .ref (some a), .ref (some d)], [], [], 0⟩) (r := ⟨methods[3], whereCode, [.ref (some a), .ref (some d)], [], [], 25⟩)
      (made := some self) rfl hr .refl))))))) ⟨1, _, _, rfl, _, _, rfl, rfl, rfl, rfl, rfl⟩

theorem onlyPositives_proven : onlyPositives.Obligation (image 7) := by
  refine ⟨program 7, loaded.2, isValid.2, rfl, ?_⟩
  intro args w hw hargs _ pre
  cases hargs with
  | cons h1 rest =>
    cases rest
    obtain ⟨r, rfl, hr⟩ := h1
    cases r with
    | none => exact absurd pre (by intro h; cases h)
    | some a =>
      obtain ⟨items, ha⟩ := hr a rfl
      obtain ⟨bs, rfl, hl⟩ := numbers hw ha
      obtain ⟨z, hz, hempty⟩ := hw.statics 41 (.emptyArray .int32) rfl
      let w1 : World := { w with heap := w.heap ++ [.delegate none 3] }
      obtain ⟨n1, _, _, hr1, types, fields, rfl, rfl, ht, h1, h2⟩ := queries (e := 7) (a := a) (d := w.heap.length) w1
      let w2 : World := { w1 with heap := w1.heap ++ [.inst (some query) types fields] }
      obtain ⟨n2, _, _, hr2, r, extra, rfl, rfl, hget⟩ := filters (e := 7) (w := w2) (bs := bs) (q := positive) (getElem?_last _ _) ht h1 h2 (later (later ha _) _) hl
        (condition_answers w _) hz (later (later hempty _) _)
      obtain ⟨n, _, _, hrun, rfl, rfl⟩ : Returns (program 7) (fun v u => v = some (.ref (some r)) ∧ u = { w2 with heap := w2.heap ++ extra })
          ⟨methods[6], onlyPositiveCode, [.ref (some a)], [], [], 0⟩ w :=
        .of_reaches (.next rfl (.next rfl (.next rfl (.next (w' := w1) rfl
          (.call (c := ⟨methods[3], whereCode, [.ref (some a), .ref (some w.heap.length)], [], [], 0⟩) (r := ⟨methods[6], onlyPositiveCode, [.ref (some a)], [], [], 18⟩) (made := none) rfl hr1
            (.call (c := ⟨toArray, toArrayCode, [.ref (some w1.heap.length)], [.ref none, .ref none, num 0, num 0, num 0, .ref none, .ref none, num 0], [], 0⟩)
              (r := ⟨methods[6], onlyPositiveCode, [.ref (some a)], [], [], 23⟩) (made := none) rfl hr2 .refl)))))) ⟨1, _, _, rfl, rfl, rfl⟩
      refine ⟨_, n, _, _, rfl, hrun, ?_⟩
      have ha2 : (w2.heap ++ extra)[a]? = some (.array .int32 (bs.map num)) := later (later (later ha _) _) _
      let v : View := ⟨[.ref (some a)], w.heap, w2.heap ++ extra, some (.ref (some r)), w.texts⟩
      have all1 := all_read (i := image 7) (v := v) (place := ⟨.result, [], false⟩) rfl rfl hget
      have all2 := all_read (i := image 7) (v := v) (place := ⟨.arg 0, [], false⟩) rfl rfl ha2
      have len1 : Observation.read (image 7) v (.value ⟨.result, [lengthStep], false⟩ .int32) = .int32 (at_ (bs.filter positive).length) := by
        simp only [v, Observation.read, Place.at, deref, Image.step, Bool.false_eq_true, ite_false, hget, ite_true, List.length_map]; rfl
      have len2 : Observation.read (image 7) v (.value ⟨.arg 0, [lengthStep], false⟩ .int32) = .int32 (at_ bs.length) := by
        simp only [v, Observation.read, Place.at, List.getElem?_cons_zero, deref, Image.step, Bool.false_eq_true, ite_false, ha2, ite_true, List.length_map]; rfl
      change Selvage.Holds [.bool false, .bool false, Observation.read (image 7) v _, Observation.read (image 7) v _, Items.read (image 7) v _, Items.read (image 7) v _] none onlyPositives.ensures
      have kept : (bs.filter positive).all positive = true := List.all_filter.trans (by simp)
      rw [all1, all2, len1, len2, kept, ← countP_all, ← List.countP_eq_length_filter]
      have hc : bs.countP positive ≤ bs.length := List.countP_le_length
      have e1 := at_int (Nat.le_trans hc hl)
      have e2 := at_int hl
      have f2 : Selvage.binop .le false (.int32 (at_ (bs.countP positive))) (.int32 (at_ bs.length)) = .ok (.bool (decide ((at_ (bs.countP positive)).toInt ≤ (at_ bs.length).toInt))) := rfl
      have f3 : Selvage.binop .eq false (.int32 (at_ (bs.countP positive))) (.int32 (at_ bs.length)) = .ok (.bool (decide ((at_ (bs.countP positive)).toInt = (at_ bs.length).toInt))) := rfl
      have f4 (a b : Bool) : Selvage.binop .eq false (.bool a) (.bool b) = .ok (.bool (a == b)) := rfl
      have f5 : Selvage.unop .not false (.bool false) = .ok (.bool true) := rfl
      rw [e1, e2] at f2 f3
      have g2 : decide ((bs.countP positive : Int) ≤ bs.length) = true := by simpa using hc
      simp only [Selvage.Holds, onlyPositives, eval, List.getElem?_cons_zero, List.getElem?_cons_succ, Val.ty, ite_true, f2, f3, f4, f5, g2, Int.ofNat_inj, beq_self_eq_true]

/-! ## A wrong rule has no proof -/

/-- `Requires(xs != null); Ensures(r => r < xs.Count)` -/
def tooFew : Contract := { positives with items := [], ensures := .binary .lt false (.result .int32) (.param 1 .int32) }

/-- One positive entry refutes it. The obligation asks for one run that returns, and there is only one. -/
theorem tooFew_refuted : ¬ tooFew.Obligation (image 1) := by
  rintro ⟨p, hp, _, _, h⟩
  obtain rfl : program 1 = p := Option.some.inj (loaded.1.symm.trans hp)
  let w : World := ⟨[.list .int32 [num 1], .array .int32 []], fun _ => .ref (some 1), .base⟩
  have ok : w.Ok (program 1).image := by
    refine ⟨?_, ?_, ?_⟩
    · intro a exact types values ha
      match a with
      | 0 => cases ha
      | 1 => cases ha
      | a + 2 => cases ha
    · intro a list elem items ha
      match a with
      | 0 => cases ha; exact ⟨by decide, fun v hv => ⟨1, List.mem_singleton.mp hv⟩⟩
      | 1 => cases ha; exact ⟨by decide, fun v hv => by cases hv⟩
      | a + 2 => cases ha
    · intro t s hs
      have : (program 1).image.statics = [(41, .emptyArray .int32)] := rfl
      rw [this] at hs
      simp only [assoc] at hs
      split at hs
      · cases hs; exact ⟨1, rfl, rfl⟩
      · cases hs
  obtain ⟨f, n, v, w', hf, hrun, post⟩ := h [.ref (some 0)] w ok (.cons ⟨some 0, rfl, fun a ha => by cases ha; exact ⟨_, rfl⟩⟩ .nil) (fun h => by cases h) rfl
  cases hf
  obtain ⟨u, hu⟩ : ∃ u, run (program 1) 60 ⟨methods[0], positivesCode, [.ref (some 0)], [], [], 0⟩ w = .returned (some (num 1)) u := ⟨_, rfl⟩
  have same := (run_more hrun 60).symm.trans ((congrArg (run _ · _ _) (Nat.add_comm n 60)).trans (run_more hu n))
  cases same
  have : w'.heap[0]? = some (.list .int32 [num 1]) := by
    have := congrArg (fun r => match r with | .returned _ u => u.heap[0]? | _ => none) hu
    exact this.symm
  obtain ⟨heap, _, _⟩ := w'
  cases heap with
  | nil => cases this
  | cons o rest => cases this; cases post

-- No axiom beyond the three that a proof of Selvage may use: no `sorry`, no `native_decide`.
/-- info: 'Selvage.Program.Sequences.positives_proven' depends on axioms: [propext, Classical.choice, Quot.sound] -/
#guard_msgs in #print axioms positives_proven
/-- info: 'Selvage.Program.Sequences.onlyPositives_proven' depends on axioms: [propext, Classical.choice, Quot.sound] -/
#guard_msgs in #print axioms onlyPositives_proven
/-- info: 'Selvage.Program.Sequences.tooFew_refuted' depends on axioms: [propext, Classical.choice, Quot.sound] -/
#guard_msgs in #print axioms tooFew_refuted



/-! ## What is no valid code -/

/-- A method of the user, `object M(int[] xs)`, with this body. -/
def user (returns : Kind) (locals : List Kind) (body : List Nat) : Image := image 9 [⟨9, 0, true, false, [.array .int32], some returns, if locals.isEmpty then 0 else 0x11000009, locals, body⟩]
def accepted (i : Image) : Bool := (load i).any (·.valid)

-- q is null
example : accepted (user .bool []
  [0x5A, 0x02, 0x14, 0xFE, 0x06, 0x03, 0x00, 0x00, 0x00, 0x73, 0x1E, 0x00, 0x00, 0x00, 0x28, 0x04, 0x00, 0x00, 0x00, 0x14, 0xFE, 0x01, 0x2A]) = false := by decide +kernel
-- (object)q, returned
example : accepted (user (.ref none) []
  [0x4E, 0x02, 0x14, 0xFE, 0x06, 0x03, 0x00, 0x00, 0x00, 0x73, 0x1E, 0x00, 0x00, 0x00, 0x28, 0x04, 0x00, 0x00, 0x00, 0x2A]) = false := by decide +kernel
-- q is Query
example : accepted (user .bool []
  [0x6E, 0x02, 0x14, 0xFE, 0x06, 0x03, 0x00, 0x00, 0x00, 0x73, 0x1E, 0x00, 0x00, 0x00, 0x28, 0x04, 0x00, 0x00, 0x00, 0x75, 0x32, 0x00, 0x00, 0x00, 0x14, 0xFE, 0x01, 0x2A]) = false := by decide +kernel
-- object o = q;
example : accepted (user .int32 [.ref none]
  [0x13, 0x30, 0x08, 0x00, 0x15, 0x00, 0x00, 0x00, 0x09, 0x00, 0x00, 0x11, 0x02, 0x14, 0xFE, 0x06, 0x03, 0x00, 0x00, 0x00, 0x73, 0x1E, 0x00, 0x00, 0x00, 0x28, 0x04, 0x00, 0x00, 0x00, 0x0A, 0x16, 0x2A]) = false := by decide +kernel
-- the query on one way and the array on the other
example : accepted (user .int32 []
  [0x6E, 0x02, 0x2D, 0x14, 0x02, 0x14, 0xFE, 0x06, 0x03, 0x00, 0x00, 0x00, 0x73, 0x1E, 0x00, 0x00, 0x00, 0x28, 0x04, 0x00, 0x00, 0x00, 0x2B, 0x01, 0x02, 0x26, 0x16, 0x2A]) = false := by decide +kernel
-- the query on both ways
example : accepted (user .int32 []
  [0xB2, 0x02, 0x2D, 0x14, 0x02, 0x14, 0xFE, 0x06, 0x03, 0x00, 0x00, 0x00, 0x73, 0x1E, 0x00, 0x00, 0x00, 0x28, 0x04, 0x00, 0x00, 0x00, 0x2B, 0x12, 0x02, 0x14, 0xFE, 0x06, 0x03, 0x00, 0x00, 0x00, 0x73, 0x1E, 0x00, 0x00, 0x00, 0x28, 0x04, 0x00, 0x00, 0x00, 0x26, 0x16, 0x2A]) = true := by decide +kernel
-- q.ToArray().Length
example : accepted (user .int32 []
  [0x6A, 0x02, 0x14, 0xFE, 0x06, 0x03, 0x00, 0x00, 0x00, 0x73, 0x1E, 0x00, 0x00, 0x00, 0x28, 0x04, 0x00, 0x00, 0x00, 0x28, 0x06, 0x00, 0x00, 0x00, 0x8E, 0x69, 0x2A]) = true := by decide +kernel
-- the query returned as what it is: Lean allows it, so the extractor has to refuse it
example : accepted (user (.ref (some query)) []
  [0x4E, 0x02, 0x14, 0xFE, 0x06, 0x03, 0x00, 0x00, 0x00, 0x73, 0x1E, 0x00, 0x00, 0x00, 0x28, 0x04, 0x00, 0x00, 0x00, 0x2A]) = true := by decide +kernel

/-! ## Runs: null, exceptions, effects and order

The unit test says the same about these bytes and about `System.Linq` on the .NET runtime. -/

/-- 10 `x => x > 0 ? true : throw new ArgumentNullException()`, 11 `x => { xs[2] = -1; return x > 0; }` bound to the array. -/
def conditions : List Method := [
  ⟨10, 0, true, false, [.int32], some .bool, 0, [], [0x3A, 0x02, 0x16, 0xFE, 0x02, 0x2D, 0x06, 0x73, 0x20, 0x00, 0x00, 0x00, 0x7A, 0x17, 0x2A]⟩,
  ⟨11, 0, true, false, [.array .int32, .int32], some .bool, 0, [], [0x26, 0x02, 0x18, 0x15, 0x9E, 0x03, 0x16, 0xFE, 0x02, 0x2A]⟩]

/-- The sequence is object 0, `Array.Empty<int>()` object 1, and the three conditions are 2, 3 and 4. -/
def worldOf (list : Bool) (xs : List Int) : World :=
  ⟨[.items list .int32 (xs.map fun v => num (.ofInt 32 v)), .array .int32 [], .delegate none 3, .delegate none 10, .delegate (some 0) 11], fun _ => .ref (some 1), .base⟩

inductive End where
  | number (n : Int)
  | entries (address : Nat) (vs : List Int)
  | threw (e : Exn)
  | other
  deriving DecidableEq

def number : Value → Int
  | .num (.i32 b) => b.toInt
  | _ => 0

def outcome : Res → End
  | .returned (some (.num (.i32 b))) _ => .number b.toInt
  | .returned (some (.ref (some a))) w => match w.heap[a]? with
    | some (.array _ vs) => .entries a (vs.map number)
    | _ => .other
  | .threw e _ => .threw e
  | _ => .other

def call (i : Image) (method : Nat) (args : List Value) (w : World) : End :=
  match (load i).bind fun p => (enter p method args).map fun f => run p 400 f w with
  | some r => outcome r
  | none => .other

def obj (a : Nat) : Value := .ref (some a)
def null : Value := .ref none

example : call (image 1) 1 [obj 0] (worldOf true [3, -1, 4]) = .number 2 := by decide +kernel
-- The source is asked for null before the condition, and nothing is called.
example : [[null, obj 2], [null, null], [obj 0, null]].map (call (image 1) 2 · (worldOf true [1])) = [.threw .argumentNull, .threw .argumentNull, .threw .argumentNull] := by decide +kernel
-- An exception of the condition ends the method; without an entry that causes it there is none.
example : [[1, -1, 2], [1, 2]].map (fun xs => call (image 1 conditions) 2 [obj 0, obj 3] (worldOf true xs)) = [.threw .argumentNull, .number 2] := by decide +kernel

/-- `Where(xs, p)`, and `ToArray` of the query it made. -/
def filter (condition : Nat) (xs : List Int) : End :=
  match (load (image 7 conditions)).bind fun p => (enter p 4 [obj 0, obj condition]).map fun f => (p, run p 400 f (worldOf false xs)) with
  | some (p, .returned (some q) w) => match enter p 6 [q] with
    | some f => outcome (run p 400 f w)
    | none => .other
  | _ => .other

example : filter 2 [3, -1, 4] = .entries 7 [3, 4] := by decide +kernel
-- No entry is left: the array is the one of `Array.Empty`, as in .NET.
example : [filter 2 [-3], filter 2 []] = [.entries 1 [], .entries 1 []] := by decide +kernel
-- `Where` calls nothing, and the condition throws when the query is read.
example : call (image 7 conditions) 4 [obj 0, obj 3] (worldOf false [-1]) = .other ∧ filter 3 [-1] = .threw .argumentNull := by decide +kernel
-- An entry is read when its turn comes: the condition writes -1 into the third before that is asked. A model that reads all entries first says `[1, 2, 3]`.
example : filter 4 [1, 2, 3] = .entries 7 [1, 2] := by decide +kernel

/-! ## More than one call in a chain: run, not proven

`xs.Where(x => x > 0).Select(x => x + x).ToArray()`. Every call makes an object of a class of its own (64 an array, 65 `Where`, 66 `Select`) below one class (60) with two virtual
methods: 61, how many positions there are at most, and 62, whether there is an entry at a position; it is then in the field 63. So the functions are called for each entry in
the order of the chain, as in .NET, and `ToArray` is one method for every chain. -/

def chainMethods : List Method := [
  ⟨61, 60, false, true, [.ref (some 60)], some .int32, 0, [], [0x0A, 0x16, 0x2A]⟩,
  ⟨62, 60, false, true, [.ref (some 60), .int32], some .bool, 0, [], [0x0A, 0x16, 0x2A]⟩,
  ⟨70, 64, false, false, [.ref (some 64), .array .int32], none, 0, [], [
    0x22, 0x02, 0x03, 0x7D, 0x33, 0x00, 0x00, 0x00, 0x2A]⟩,
  ⟨71, 64, false, false, [.ref (some 64)], some .int32, 0, [], [
    0x26, 0x02, 0x7B, 0x33, 0x00, 0x00, 0x00, 0x8E, 0x69, 0x2A]⟩,
  ⟨72, 64, false, false, [.ref (some 64), .int32], some .bool, 0, [], [
    0x42, 0x02, 0x02, 0x7B, 0x33, 0x00, 0x00, 0x00, 0x03, 0x94, 0x7D, 0x3F, 0x00, 0x00, 0x00, 0x17, 0x2A]⟩,
  ⟨73, 65, false, false, [.ref (some 65), .ref (some 60), .ref none], none, 0, [], [
    0x3E, 0x02, 0x03, 0x7D, 0x35, 0x00, 0x00, 0x00, 0x02, 0x04, 0x7D, 0x34, 0x00, 0x00, 0x00, 0x2A]⟩,
  ⟨74, 65, false, false, [.ref (some 65)], some .int32, 0, [], [
    0x32, 0x02, 0x7B, 0x35, 0x00, 0x00, 0x00, 0x6F, 0x3D, 0x00, 0x00, 0x00, 0x2A]⟩,
  ⟨75, 65, false, false, [.ref (some 65), .int32], some .bool, 0x11000003, [.int32], [
    0x13, 0x30, 0x08, 0x00, 0x35, 0x00, 0x00, 0x00, 0x03, 0x00, 0x00, 0x11, 0x02, 0x7B, 0x35, 0x00, 0x00, 0x00, 0x03, 0x6F, 0x3E, 0x00, 0x00, 0x00, 0x2D, 0x02,
    0x16, 0x2A, 0x02, 0x7B, 0x35, 0x00, 0x00, 0x00, 0x7B, 0x3F, 0x00, 0x00, 0x00, 0x0A, 0x02, 0x7B, 0x34, 0x00, 0x00, 0x00, 0x06, 0x6F, 0x1F, 0x00, 0x00, 0x00,
    0x2D, 0x02, 0x16, 0x2A, 0x02, 0x06, 0x7D, 0x3F, 0x00, 0x00, 0x00, 0x17, 0x2A]⟩,
  ⟨76, 66, false, false, [.ref (some 66), .ref (some 60), .ref none], none, 0, [], [
    0x3E, 0x02, 0x03, 0x7D, 0x36, 0x00, 0x00, 0x00, 0x02, 0x04, 0x7D, 0x37, 0x00, 0x00, 0x00, 0x2A]⟩,
  ⟨77, 66, false, false, [.ref (some 66)], some .int32, 0, [], [
    0x32, 0x02, 0x7B, 0x36, 0x00, 0x00, 0x00, 0x6F, 0x3D, 0x00, 0x00, 0x00, 0x2A]⟩,
  ⟨78, 66, false, false, [.ref (some 66), .int32], some .bool, 0, [], [
    0xBA, 0x02, 0x7B, 0x36, 0x00, 0x00, 0x00, 0x03, 0x6F, 0x3E, 0x00, 0x00, 0x00, 0x2D, 0x02, 0x16, 0x2A, 0x02, 0x02, 0x7B, 0x37, 0x00, 0x00, 0x00, 0x02, 0x7B,
    0x36, 0x00, 0x00, 0x00, 0x7B, 0x3F, 0x00, 0x00, 0x00, 0x6F, 0x23, 0x00, 0x00, 0x00, 0x7D, 0x3F, 0x00, 0x00, 0x00, 0x17, 0x2A]⟩,
  ⟨79, 60, true, false, [.ref (some 60)], some (.array .int32), 0x11000004, [.int32, .array .int32, .int32, .int32, .array .int32], [
    0x13, 0x30, 0x08, 0x00, 0x59, 0x00, 0x00, 0x00, 0x04, 0x00, 0x00, 0x11, 0x02, 0x6F, 0x3D, 0x00, 0x00, 0x00, 0x0A, 0x06, 0x8D, 0x28, 0x00, 0x00, 0x00, 0x0B,
    0x16, 0x0C, 0x16, 0x0D, 0x08, 0x06, 0x2F, 0x1C, 0x02, 0x08, 0x6F, 0x3E, 0x00, 0x00, 0x00, 0x2C, 0x0D, 0x07, 0x09, 0x02, 0x7B, 0x3F, 0x00, 0x00, 0x00, 0x9E,
    0x09, 0x17, 0x58, 0x0D, 0x08, 0x17, 0x58, 0x0C, 0x2B, 0xE0, 0x09, 0x2D, 0x06, 0x28, 0x29, 0x00, 0x00, 0x00, 0x2A, 0x09, 0x8D, 0x28, 0x00, 0x00, 0x00, 0x13,
    0x04, 0x16, 0x0C, 0x08, 0x09, 0x2F, 0x0D, 0x11, 0x04, 0x08, 0x07, 0x08, 0x94, 0x9E, 0x08, 0x17, 0x58, 0x0C, 0x2B, 0xEF, 0x11, 0x04, 0x2A]⟩,
  ⟨80, 0, true, false, [.int32], some .int32, 0, [], [
    0x12, 0x02, 0x02, 0x58, 0x2A]⟩,
  ⟨8, 0, true, false, [.array .int32], some (.array .int32), 0, [], [
    0xBA, 0x02, 0x73, 0x46, 0x00, 0x00, 0x00, 0x14, 0xFE, 0x06, 0x03, 0x00, 0x00, 0x00, 0x73, 0x1E, 0x00, 0x00, 0x00, 0x73, 0x49, 0x00, 0x00, 0x00, 0x14, 0xFE,
    0x06, 0x50, 0x00, 0x00, 0x00, 0x73, 0x1E, 0x00, 0x00, 0x00, 0x73, 0x4C, 0x00, 0x00, 0x00, 0x28, 0x4F, 0x00, 0x00, 0x00, 0x2A]⟩]

def chained : Image :=
  let base := image 8 chainMethods
  { base with
    externals := base.externals ++ [(35, .delegateInvoke [.int32] (some .int32))]
    fields := [⟨51, 64, .array .int32⟩, ⟨52, 65, .ref none⟩, ⟨53, 65, .ref (some 60)⟩, ⟨54, 66, .ref (some 60)⟩, ⟨55, 66, .ref none⟩, ⟨63, 60, .int32⟩]
    methods := [condition] ++ chainMethods
    classes := [⟨60, [60], false⟩, ⟨64, [64, 60], true⟩, ⟨65, [65, 60], true⟩, ⟨66, [66, 60], true⟩]
    overrides := [(64, 61, 71), (64, 62, 72), (65, 61, 74), (65, 62, 75), (66, 61, 77), (66, 62, 78)]
    optionals := [60, 64, 65, 66] }

example : accepted chained = true := by decide +kernel
example : call chained 8 [obj 0] (worldOf false [3, -1, 4]) = .entries 11 [6, 8] := by decide +kernel
example : call chained 8 [obj 0] (worldOf false [-1]) = .entries 1 [] := by decide +kernel

end Selvage.Program.Sequences
