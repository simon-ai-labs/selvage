import Selvage.Program.Rule
import Selvage.Program.Decode

/-!
# The precondition of a rule about a program can be met

`Holds` speaks about every start the precondition admits. If there were none, it would be true about any method. `Satisfiable`
says that there is one; its conditions are those of `Holds`, see `holds_iff`. The generated file names a start as data and
`Start.check` recomputes that it is one.
-/

namespace Selvage.Program
open Selvage

/-- What `Holds` assumes about a start. -/
def Admits (c : Contract) (i : Image) (args : List Value) (w : World) : Prop :=
  w.Ok i ∧ ArgsOk i w.heap c.params args ∧
    ((i.method i.entry).any (!·.isStatic) = true → args.head? ≠ some (.ref none)) ∧
    Selvage.Holds (c.read i ⟨args, w.heap, w.heap, none, w.texts⟩) none c.requires

theorem holds_iff (c : Contract) (p : Program) : Holds c p ↔ ∀ args w, Admits c p.image args w →
    ∃ frame fuel v w', enter p p.image.entry args = some frame ∧ run p fuel frame w = .returned v w' ∧
      Selvage.Holds (c.read p.image ⟨args, w.heap, w'.heap, v, w.texts⟩) (resultVal c.returns v) c.ensures :=
  ⟨fun h args w a => h args w a.1 a.2.1 a.2.2.1 a.2.2.2, fun h args w a b d e => h args w ⟨a, b, d, e⟩⟩

/-- The precondition is satisfiable: arguments of the declared types, on a heap as a running program can have it, lie within the contract. -/
def Contract.Satisfiable (c : Contract) (body : Image) : Prop := ∃ args w, Admits c body args w

/-- A start as data. An object is its class and the values of its fields; every other field holds zero. The arrays and lists
    (`true`), each with the type of its entries, lie on the heap after the objects. -/
structure Start where
  args : List Value
  objects : List (Nat × List (Nat × Value))
  /-- The static fields that are not null. -/
  statics : List (Nat × Value)
  arrays : List (Bool × Kind × List Value)
  /-- The texts that occur, each with its number and its UTF-16 code units: those of the objects, those the program and the rule name, and those the rule joins (ADR-31). -/
  texts : List (Nat × List Nat) := []
  /-- What sets, lists and dictionaries answer: the question, the address, the key and the answer (ADR-59). -/
  asks : List (Nat × Nat × Int × Int) := []

def Start.object (i : Image) (o : Nat × List (Nat × Value)) : Obj :=
  let values := fun t => match assoc o.2 t with
    | some v => v
    | none => match i.field t with | some f => f.kind.zero | none => .ref none
  match i.cls o.1 with
  | some c => .inst (some c.token) c.bases values
  | none => .inst none [] values

/-! ### Texts (ADR-31)

A start names the texts that occur. Its functions of texts join and read exactly these, and are `Texts.base` elsewhere. That it is what .NET does with the same texts is
`Joined.real_read`; so no precondition can be met only because the functions are arbitrary. -/

/-- The code units of the text with this number. -/
def unitsOf (known : List (Nat × List Nat)) (n : Nat) : Option (List Nat) := (known.find? (·.1 == n)).map (·.2)

def Texts.of (known : List (Nat × List Nat)) (asks : List (Nat × Nat × Int × Int) := []) : Texts where
  join a b := match unitsOf known a.toNat, unitsOf known b.toNat with
    | some u, some v => match known.find? (·.2 == u ++ v) with
      | some (n, _) => .ofNat 48 n
      | none => Texts.base.join a b
    | _, _ => Texts.base.join a b
  char a index := match unitsOf known a.toNat with
    | some u => .ofNat 16 ((if index < 0x1000 then u[index]? else u.reverse[index - 0x1000]?).getD 0)
    | none => Texts.base.char a index
  ask q a k := match asks.find? fun e => e.1 == q && e.2.1 == a && e.2.2.1 == k.toInt with
    | some e => .ofInt 64 e.2.2.2
    | none => 0

/-- The code units of a text with this number and this length, if the start names it. The number of an empty text says nothing. -/
def named (known : List (Nat × List Nat)) (x : BitVec 64 × BitVec 32) : Option (List Nat) :=
  if x.2 = 0 then some [] else match unitsOf known x.1.toNat with
    | some u => if u.length = x.2.toNat then some u else none
    | none => none

/-- The code units of a text in a rule, if the start names it and every text on the way to it. -/
def Joined.real (known : List (Nat × List Nat)) (i : Image) (v : View) : Joined → Option (List Nat)
  | .place p => match (Joined.place p).read i v with
    | some x => named known x
    | none => none
  | .literal n l => named known (n, l &&& 0x7FFFFFFF)
  | .join a b => match a.real known i v, b.real known i v with
    | some u, some w => if u = [] ∨ w = [] ∨ known.any (·.2 == u ++ w) = true then some (u ++ w) else none
    | _, _ => none
  | .decimal p => match (Joined.decimal p).read i v with
    | some x => named known x
    | none => none

/-- No text stands there twice. -/
def distinctTexts : List (Nat × List Nat) → Bool
  | [] => true
  | (_, u) :: rest => rest.all (·.2 != u) && distinctTexts rest

/-- The texts of a start are texts: each has one number, the objects and the image have them right, and the rule joins no other ones. -/
def namesReal (known : List (Nat × List Nat)) (i : Image) (heap : List Obj) (v : View) (observe : List Observation) : Bool :=
  ordered known && (distinctTexts known && known.all marksDecimal) && i.literals.all known.contains &&
  (List.range heap.length).all (fun a => match i.text, heap[a]? with
    | some c, some (.inst (some exact) _ _) => exact != c || match i.textOf heap (.ref (some a)) with
      | some x => (named known x).isSome
      | none => false
    | _, _ => true) &&
  observe.all fun
    | .joined t _ => (t.read i v).isNone || (t.real known i v).isSome
    | _ => true

/-- A list answers whether it has a key by its entries. What a set or a dictionary has nothing else in the start says; every answer is that of some one. A list the rule asks has to have an entry here, so
    that the answer of a list the start does not mention is not taken for a no. -/
def asksReal (asks : List (Nat × Nat × Int × Int)) (i : Image) (heap : List Obj) (v : View) (observe : List Observation) : Bool :=
  asks.all (fun e => match heap[e.2.1]? with
    | some (.items _ _ items) => e.1 != 0 || (e.2.2.2 != 0) == items.any fun x => i.keyOf heap x == some (.ofInt 64 e.2.2.1)
    | _ => true) &&
  observe.all fun
    | .asked p key _ => match p.at i v, key.read i v with
      | some (.ref (some a)), some k => match heap[a]? with
        | some (.items _ _ _) => asks.any fun e => e.1 == 0 && e.2.1 == a && e.2.2.1 == k.toInt
        | _ => true
      | _, _ => true
    | _ => true

def Start.world (i : Image) (s : Start) : World :=
  ⟨s.objects.map (Start.object i) ++ s.arrays.map (fun a => .items a.1 a.2.1 a.2.2), fun t => (assoc s.statics t).getD (.ref none), .of s.texts s.asks⟩

def conforms (i : Image) (cls : Option Nat) (o : Obj) : Bool :=
  match cls.bind i.cls with
  | none => true
  | some c => match o with
    | .inst exact types _ => c.bases.all types.contains && (!c.isSealed || exact == some c.token)
    | _ => false

def refers (i : Image) (heap : List Obj) (cls : Option Nat) : Option Nat → Bool
  | none => true
  | some a => match heap[a]? with
    | some o => conforms i cls o
    | none => false

def hasKind (i : Image) (heap : List Obj) : Kind → Value → Bool
  | .bool, .num (.i32 b) => b == 0 || b == 1
  | .int32, .num (.i32 _) => true
  | .int64, .num (.i64 _) => true
  | .num t, .num b => wide b == t.wide && decide (t.slot.1 ≤ signed b ∧ signed b ≤ t.slot.2)
  | .ref cls, .ref r => refers i heap cls r
  | .items _ _, .ref none => true
  | .items list elem, .ref (some a) => match heap[a]? with
    | some (.items l k _) => l == list && k == elem
    | _ => false
  | .other, _ => true
  | .single, .single _ | .double, .double _ => true
  | .big, .big _ | .dec, .big _ => true
  | .builder, .built _ => true
  | _, _ => false

def argsOk (i : Image) (heap : List Obj) : List Kind → List Value → Bool
  | [], [] => true
  | k :: ks, v :: vs => hasKind i heap k v && argsOk i heap ks vs
  | _, _ => false

def staticOk (i : Image) (heap : List Obj) : Static → Value → Bool
  | .cache _ _, .ref none => true
  | .instance cls, .ref (some a) => refers i heap (some cls) (some a)
  | .emptyArray elem, .ref (some a) => match heap[a]? with
    | some (.items false k []) => k == elem
    | _ => false
  | _, _ => false

def Start.check (s : Start) (c : Contract) (i : Image) : Bool :=
  let w := s.world i
  w.heap.all (fun
    | .inst _ _ values => i.fields.all fun f => hasKind i w.heap f.kind (values f.token)
    | .items _ elem items => decide (items.length ≤ 0x7FFFFFC7) && items.all (hasKind i w.heap elem)
    | _ => false) &&
  i.statics.all (fun e => staticOk i w.heap e.2 (w.statics e.1)) &&
  argsOk i w.heap c.params s.args &&
  (!(i.method i.entry).any (!·.isStatic) || s.args.head? != some (.ref none)) &&
  namesReal s.texts i w.heap ⟨s.args, w.heap, w.heap, none, w.texts⟩ c.observe &&
  asksReal s.asks i w.heap ⟨s.args, w.heap, w.heap, none, w.texts⟩ c.observe &&
  decide (Selvage.Holds (c.read i ⟨s.args, w.heap, w.heap, none, w.texts⟩) none c.requires)

theorem conforms_sound {i cls o} (h : conforms i cls o = true) : Conforms i cls o := by
  unfold conforms at h; unfold Conforms
  split at h
  · split <;> simp_all
  · rename_i c hc
    split at h
    · rename_i exact types values
      rw [hc]
      simp only [Bool.and_eq_true, List.all_eq_true, List.contains_iff_mem, Bool.or_eq_true, Bool.not_eq_true', beq_iff_eq] at h
      exact ⟨exact, types, values, rfl, h.1, fun s => h.2.resolve_left (by simp [s])⟩
    · cases h

theorem refers_sound {i heap cls r} (h : refers i heap cls r = true) : Refers i heap cls r := by
  intro a ha; subst ha
  simp only [refers] at h
  split at h
  · rename_i o ho; exact ⟨o, ho, conforms_sound h⟩
  · cases h

theorem hasKind_sound {i heap k v} (h : hasKind i heap k v = true) : HasKind i heap k v := by
  unfold hasKind at h
  split at h
  · rename_i b
    simp only [Bool.or_eq_true, beq_iff_eq] at h
    exact h.imp (congrArg _ <| congrArg _ ·) (congrArg _ <| congrArg _ ·)
  · exact ⟨_, rfl⟩
  · exact ⟨_, rfl⟩
  · simp only [Bool.and_eq_true, beq_iff_eq, decide_eq_true_eq] at h
    exact ⟨_, rfl, h⟩
  · exact ⟨_, rfl, refers_sound h⟩
  · exact ⟨_, rfl, fun _ h => by cases h⟩
  · refine ⟨_, rfl, fun a ha => ?_⟩
    cases ha
    split at h
    · rename_i l k items at'
      simp only [Bool.and_eq_true, beq_iff_eq] at h; obtain ⟨rfl, rfl⟩ := h
      exact ⟨items, at'⟩
    · cases h
  · trivial
  · exact ⟨_, rfl⟩
  · exact ⟨_, rfl⟩
  · exact ⟨_, rfl⟩
  · exact ⟨_, rfl⟩
  · exact ⟨_, rfl⟩
  · cases h

theorem argsOk_sound {i heap ks vs} (h : argsOk i heap ks vs = true) : ArgsOk i heap ks vs := by
  induction ks generalizing vs with
  | nil => cases vs with | nil => exact .nil | cons => cases h
  | cons k ks ih => cases vs with
    | nil => cases h
    | cons v vs =>
      simp only [argsOk, Bool.and_eq_true] at h
      exact .cons (hasKind_sound h.1) (ih h.2)

theorem staticOk_sound {i heap s v} (h : staticOk i heap s v = true) : s.Ok i heap v := by
  unfold staticOk at h
  split at h
  · exact ⟨none, rfl, fun _ h => by cases h⟩
  · exact ⟨_, rfl, refers_sound h⟩
  · refine ⟨_, rfl, ?_⟩
    split at h
    · rename_i k at'; rw [beq_iff_eq] at h; exact h ▸ at'
    · cases h
  · cases h

theorem assoc_mem {α : Type} : ∀ {l : List (Nat × α)} {k v}, assoc l k = some v → (k, v) ∈ l
  | (k', v') :: rest, k, v, h => by
    simp only [assoc] at h
    split at h
    · rename_i e; cases h; subst e; exact .head _
    · exact .tail _ (assoc_mem h)

/-! ### The texts of a start are joined as .NET joins them -/

theorem ordered_first : ∀ {known : List (Nat × List Nat)}, ordered known = true → ∀ e ∈ known, e.1 < 2 ^ 64 ∧ e.1 / 2 ^ 48 = e.2.headD 0 ∧ e.2.length < 2 ^ 31
  | [], _, _, h => by cases h
  | (n, u) :: rest, h, e, he => by
    simp only [ordered, Bool.and_eq_true, decide_eq_true_eq, beq_iff_eq] at h
    rcases List.mem_cons.mp he with rfl | he
    · exact ⟨h.1.1.1.1.1, h.1.1.1.1.2, h.1.1.1.2⟩
    · exact ordered_first h.2 e he

theorem unitsOf_mem {known : List (Nat × List Nat)} {n : Nat} {u : List Nat} (h : unitsOf known n = some u) : (n, u) ∈ known := by
  unfold unitsOf at h
  obtain ⟨e, he, rfl⟩ := Option.map_eq_some_iff.mp h
  have := List.find?_some he
  simp only [beq_iff_eq] at this
  subst this; exact List.mem_of_find?_eq_some he

theorem ordered_above : ∀ {known : List (Nat × List Nat)} {m : Nat} {u : List Nat}, ordered ((m, u) :: known) = true → ∀ e ∈ known, m < e.1
  | [], _, _, _, _, h => by cases h
  | (n, v) :: rest, m, u, h, e, he => by
    simp only [ordered, Bool.and_eq_true, decide_eq_true_eq] at h
    rcases List.mem_cons.mp he with rfl | he
    · exact h.1.2
    · have := ordered_above (known := rest) (m := n) (u := v) (by simp only [ordered, Bool.and_eq_true, decide_eq_true_eq]; exact h.2) e he
      have := h.1.2; omega

/-- The number names its text. -/
theorem unitsOf_of_mem : ∀ {known : List (Nat × List Nat)}, ordered known = true → ∀ {n : Nat} {u : List Nat}, (n, u) ∈ known → unitsOf known n = some u
  | [], _, _, _, h => by cases h
  | (m, v) :: rest, ho, n, u, h => by
    rcases List.mem_cons.mp h with e | h'
    · cases e; simp [unitsOf]
    · have := ordered_above ho _ h'
      have hn : (m == n) = false := by simp only [beq_eq_false_iff_ne]; simp only at this; omega
      have hr : ordered rest = true := by simp only [ordered, Bool.and_eq_true] at ho; exact ho.2
      have := unitsOf_of_mem hr h'
      simpa only [unitsOf, List.find?_cons, hn] using this

theorem named_sound {known : List (Nat × List Nat)} {x : BitVec 64 × BitVec 32} {u : List Nat} (h : named known x = some u) :
    x.2.toNat = u.length ∧ (u ≠ [] → unitsOf known x.1.toNat = some u) := by
  unfold named at h
  split at h
  · rename_i h0; cases h; exact ⟨by rw [h0]; rfl, fun h => (h rfl).elim⟩
  · split at h
    · split at h
      · cases h; rename_i h1 h2; exact ⟨h2.symm, fun _ => h1⟩
      · cases h
    · cases h

/-- What a rule reads of a text it joins is the length of the real text, and unless that is empty its number. -/
theorem Joined.real_read {known : List (Nat × List Nat)} (ho : ordered known = true) {i : Image} {v : View} {asks : List (Nat × Nat × Int × Int)} (ht : v.texts = .of known asks) : ∀ {t : Joined} {u : List Nat},
    t.real known i v = some u → ∃ x, t.read i v = some x ∧ x.2.toNat = u.length ∧ (u ≠ [] → unitsOf known x.1.toNat = some u) := by
  intro t
  induction t with
  | place p =>
    intro u h
    simp only [real] at h
    split at h
    · rename_i x hx; exact ⟨x, hx, named_sound h⟩
    · cases h
  | literal n l => intro u h; exact ⟨_, rfl, named_sound h⟩
  | decimal p =>
    intro u h
    simp only [real] at h
    split at h
    · rename_i x hx; exact ⟨x, hx, named_sound h⟩
    · cases h
  | join a b iha ihb =>
    intro u h
    simp only [real] at h
    split at h
    case h_2 => cases h
    rename_i u1 u2 h1 h2
    obtain ⟨x, hx, hxl, hxu⟩ := iha h1
    obtain ⟨y, hy, hyl, hyu⟩ := ihb h2
    split at h
    case isFalse => cases h
    rename_i hin
    cases h
    refine ⟨_, by simp only [read, hx, hy]; rfl, ?_⟩
    have empty {z : BitVec 32} {w : List Nat} (hz : z.toNat = w.length) : z = 0 ↔ w = [] := by
      rw [← List.length_eq_zero_iff, ← hz]; exact ⟨fun h => by rw [h]; rfl, fun h => BitVec.eq_of_toNat_eq h⟩
    unfold Texts.joined
    by_cases e1 : u1 = []
    · subst e1; simp only [(empty hxl).mpr rfl, ite_true, List.nil_append]; exact ⟨hyl, hyu⟩
    by_cases e2 : u2 = []
    · subst e2; simp only [mt (empty hxl).mp e1, (empty hyl).mpr rfl, ite_true, ite_false, List.append_nil]; exact ⟨hxl, hxu⟩
    simp only [mt (empty hxl).mp e1, mt (empty hyl).mp e2, ite_false]
    simp only [e1, e2, false_or, List.any_eq_true, beq_iff_eq] at hin
    obtain ⟨e, he, heq⟩ := hin
    obtain ⟨f, hf⟩ : ∃ f, known.find? (·.2 == u1 ++ u2) = some f := by
      cases hf : known.find? (·.2 == u1 ++ u2) with
      | some f => exact ⟨f, rfl⟩
      | none => have := List.find?_eq_none.mp hf e he; simp [heq] at this
    obtain ⟨n, w⟩ := f
    have hw : w = u1 ++ u2 := by have := List.find?_some hf; simpa using this
    subst hw
    have hm := List.mem_of_find?_eq_some hf
    obtain ⟨b1, b2, b3⟩ := ordered_first ho _ hm
    obtain ⟨c1, c2, c3⟩ := ordered_first ho _ (unitsOf_mem (hxu e1))
    simp only [List.length_append] at b1 b2 b3 c1 c2 c3
    refine ⟨?_, fun _ => ?_⟩
    · simp only [joinedLength, BitVec.toNat_ofNat, hxl, hyl, List.length_append]; omega
    · have hj : v.texts.join x.1 y.1 = .ofNat 48 n := by rw [ht]; simp only [Texts.of, hxu e1, hyu e2, hf]
      have : (x.1.extractLsb' 48 16 ++ v.texts.join x.1 y.1).toNat = n := by
        have h2 := (v.texts.join x.1 y.1).isLt
        have hh : (u1 ++ u2).headD 0 = u1.headD 0 := by cases u1 <;> simp_all
        rw [BitVec.toNat_append, ← Nat.shiftLeft_add_eq_or_of_lt h2, BitVec.extractLsb'_toNat, Nat.shiftLeft_eq, Nat.shiftRight_eq_div_pow, hj, BitVec.toNat_ofNat]
        rw [hh] at b2
        omega
      rw [this]; exact unitsOf_of_mem ho hm

/-- So a start that `check` accepts gives every joined text its rule reads the length and the number of the real one. -/
theorem Start.real {c : Contract} {body : Image} (s : Start) (h : s.check c body = true) {t : Joined} {length : Bool} (hm : .joined t length ∈ c.observe) :
    let v : View := ⟨s.args, (s.world body).heap, (s.world body).heap, none, (s.world body).texts⟩
    t.read body v = none ∨ ∃ u x, t.real s.texts body v = some u ∧ t.read body v = some x ∧ x.2.toNat = u.length ∧ (u ≠ [] → unitsOf s.texts x.1.toNat = some u) := by
  simp only [check, Bool.and_eq_true] at h
  have hr := h.1.1.2
  simp only [namesReal, Bool.and_eq_true] at hr
  have := List.all_eq_true.mp hr.2 _ hm
  simp only [Bool.or_eq_true, Option.isNone_iff_eq_none] at this
  rcases this with h1 | h1
  · exact .inl h1
  · obtain ⟨u, hu⟩ := Option.isSome_iff_exists.mp h1
    obtain ⟨x, h2, h3⟩ := Joined.real_read hr.1.1.1.1 rfl hu
    exact .inr ⟨u, x, hu, h2, h3⟩

theorem Start.admits {c : Contract} {body : Image} (s : Start) (h : s.check c body = true) : Admits c body s.args (s.world body) := by
  simp only [check, Bool.and_eq_true, List.all_eq_true, decide_eq_true_eq] at h
  obtain ⟨⟨⟨⟨⟨⟨heap, statics⟩, args⟩, this⟩, _⟩, _⟩, requires⟩ := h
  refine ⟨⟨?_, ?_, ?_⟩, argsOk_sound args, ?_, requires⟩
  · intro a exact types values at' f hf
    have := heap _ (List.mem_of_getElem? at')
    simp only [List.all_eq_true] at this
    exact hasKind_sound (this f hf)
  · intro a list elem items at'
    have := heap _ (List.mem_of_getElem? at')
    simp only [Bool.and_eq_true, decide_eq_true_eq, List.all_eq_true] at this
    exact ⟨this.1, fun v hv => hasKind_sound (this.2 v hv)⟩
  · intro t st found
    exact staticOk_sound (statics _ (assoc_mem found))
  · intro isInst
    simpa [isInst] using this

theorem Start.satisfies {c : Contract} {body : Image} (s : Start) (h : s.check c body = true) : c.Satisfiable body :=
  ⟨s.args, s.world body, s.admits h⟩

end Selvage.Program
