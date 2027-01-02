import Selvage.Program.Statements
import Selvage.Program.Common

/-!
# A proof about a program does not depend on its tokens (ADR-68)

A metadata token is the number of a row and moves when a member in front is added. The model only looks tokens up and compares them, so a run does the same
under any other numbers, as long as different tokens stay different. `Renaming` is a permutation of the tokens that leaves alone the numbers the model computes with.
`binds` ties a rule to the same rule under other numbers; the kernel computes it from the bytes of both.
-/
namespace Selvage.Program
open Selvage

structure Renaming where
  to : Nat → Nat
  back : Nat → Nat
  back_to : ∀ t, back (to t) = t
  to_back : ∀ t, to (back t) = t
  /-- `.code 0` is the value that no instruction uses. -/
  zero : to 0 = 0
  length : to lengthStep = lengthStep
  entry : ∀ t, entryOf (to t) = entryOf t
  /-- The token of the types of its variables and the bytes, which a method has under the new token. No run reads them: the program is decoded. -/
  raw : Nat → Nat × List Nat := fun _ => (0, [])

namespace Renaming
variable (r : Renaming)

theorem inj {a b : Nat} : r.to a = r.to b ↔ a = b :=
  ⟨fun h => by have := congrArg r.back h; rwa [r.back_to, r.back_to] at this, fun h => h ▸ rfl⟩

theorem back_eq {a b : Nat} : r.back a = b ↔ a = r.to b :=
  ⟨fun h => by rw [← h, r.to_back], fun h => by rw [h, r.back_to]⟩

theorem to_zero {a : Nat} : r.to a = 0 ↔ a = 0 := by rw [← r.zero, r.inj]; simp [r.zero]

theorem to_length {a : Nat} : r.to a = lengthStep ↔ a = lengthStep := by
  conv => lhs; rw [← r.length]
  exact r.inj

def kind : Kind → Kind
  | .ref c => .ref (c.map r.to)
  | .items l k => .items l (kind k)
  | k => k

def value : Value → Value
  | .code m => .code (r.to m)
  | v => v

def address : Address → Address
  | .field t => .field (r.to t)
  | .init t => .init (r.to t)
  | .typed t => .typed (r.to t)
  | a => a

def instr : Instr → Instr
  | .ldstr t => .ldstr (r.to t)
  | .ldfld t => .ldfld (r.to t)
  | .stfld t => .stfld (r.to t)
  | .ldsfld t => .ldsfld (r.to t)
  | .stsfld t => .stsfld (r.to t)
  | .newobj t => .newobj (r.to t)
  | .call t => .call (r.to t)
  | .callvirt t => .callvirt (r.to t)
  | .ldftn t => .ldftn (r.to t)
  | .caughtIs t => .caughtIs (r.to t)
  | .isinst t => .isinst (r.to t)
  | .castclass t => .castclass (r.to t)
  | .address a => .address (r.address a)
  | .unset a => .unset (r.address a)
  | .tryGet n k => .tryGet n (r.kind k)
  | .newarr t => .newarr (r.to t)
  | i => i

def field (f : Field) : Field := ⟨r.to f.token, r.to f.owner, r.kind f.kind⟩
def cls (c : Class) : Class := ⟨r.to c.token, c.bases.map r.to, c.isSealed⟩

def method (m : Method) : Method :=
  ⟨r.to m.token, r.to m.owner, m.isStatic, m.isVirtual, m.params.map r.kind, m.returns.map r.kind, (r.raw (r.to m.token)).1, m.locals.map r.kind, (r.raw (r.to m.token)).2⟩

def external : External → External
  | .delegateInvoke ps k => .delegateInvoke (ps.map r.kind) (k.map r.kind)
  | .listItem k e => .listItem (r.kind k) e
  | .sequenceItem k => .sequenceItem (r.kind k)
  | .sequenceNew l k => .sequenceNew l (r.kind k)
  | .sequenceAdd k => .sequenceAdd (r.kind k)
  | .tryGet k => .tryGet (r.kind k)
  | .opaque ps k => .opaque (ps.map r.kind) (k.map r.kind)
  | e => e

def static : Static → Static
  | .cache m b => .cache (r.to m) b
  | .instance c => .instance (r.to c)
  | .emptyArray k => .emptyArray (r.kind k)

def table {α β : Type} (g : α → β) (l : List (Nat × α)) : List (Nat × β) := l.map fun e => (r.to e.1, g e.2)

def image (i : Image) : Image where
  entry := r.to i.entry
  methods := i.methods.map r.method
  externals := r.table r.external i.externals
  fields := i.fields.map r.field
  classes := i.classes.map r.cls
  overrides := i.overrides.map fun o => (r.to o.1, r.to o.2.1, r.to o.2.2)
  statics := r.table r.static i.statics
  optionals := i.optionals.map r.to
  text := i.text.map r.to
  structs := i.structs.map r.to
  caught := r.table id i.caught
  literals := i.literals
  entries := r.table r.kind i.entries

def region (g : Region) : Region := { g with catches := g.catches.map r.to }
def code (c : Code) : Code := { c with instrs := c.instrs.map fun e => (e.1, r.instr e.2.1, e.2.2), regions := c.regions.map r.region }
def program (p : Program) : Program := ⟨r.image p.image, r.table r.code p.codes⟩

def obj : Obj → Obj
  | .inst e ts fs => .inst (e.map r.to) (ts.map r.to) fun t => r.value (fs (r.back t))
  | .delegate t m => .delegate t (r.to m)
  | .items l k vs => .items l (r.kind k) (vs.map r.value)
  | .reverseIterator s => .reverseIterator s
  | .comparer t m => .comparer t (r.to m)

def world (w : World) : World := ⟨w.heap.map r.obj, fun t => r.value (w.statics (r.back t)), w.texts⟩
def frame (f : Frame) : Frame := ⟨r.method f.method, r.code f.code, f.args.map r.value, f.locals.map r.value, f.stack.map r.value, f.pc⟩

def res : Res → Res
  | .returned v w => .returned (v.map r.value) (r.world w)
  | .threw e w => .threw e (r.world w)
  | .stuck => .stuck
  | .outOfFuel => .outOfFuel

def step : Step → Step
  | .next f w => .next (r.frame f) (r.world w)
  | .call c w f m => .call (r.frame c) (r.world w) (r.frame f) (m.map r.value)
  | .all cs w f => .all (cs.map r.frame) (r.world w) (r.frame f)
  | .done x => .done (r.res x)

/-! ## Looking up and comparing -/

theorem assoc_table {α β : Type} (g : α → β) (l : List (Nat × α)) (t : Nat) : assoc (r.table g l) (r.to t) = (assoc l t).map g := by
  induction l with
  | nil => rfl
  | cons e l ih => simp only [table, List.map_cons, assoc, r.inj]; split; · rfl
                   · exact ih

theorem find_table {α β : Type} (g : α → β) (n : α → Nat) (n' : β → Nat) (hn : ∀ a, n' (g a) = r.to (n a)) (l : List α) (t : Nat) :
    (l.map g).find? (fun b => n' b == r.to t) = (l.find? (fun a => n a == t)).map g := by
  induction l with
  | nil => rfl
  | cons e l ih =>
    simp only [List.map_cons, List.find?_cons, hn]
    have : (r.to (n e) == r.to t) = (n e == t) := by rw [Bool.eq_iff_iff]; simp [r.inj]
    rw [this]; split; · rfl
    · exact ih

@[simp] theorem image_method (i : Image) (t : Nat) : (r.image i).method (r.to t) = (i.method t).map r.method := r.find_table r.method (·.token) (·.token) (fun _ => rfl) _ _
@[simp] theorem image_field (i : Image) (t : Nat) : (r.image i).field (r.to t) = (i.field t).map r.field := r.find_table r.field (·.token) (·.token) (fun _ => rfl) _ _
@[simp] theorem image_cls (i : Image) (t : Nat) : (r.image i).cls (r.to t) = (i.cls t).map r.cls := r.find_table r.cls (·.token) (·.token) (fun _ => rfl) _ _
@[simp] theorem image_externals (i : Image) (t : Nat) : assoc (r.image i).externals (r.to t) = (assoc i.externals t).map r.external := r.assoc_table _ _ _
@[simp] theorem image_statics (i : Image) (t : Nat) : assoc (r.image i).statics (r.to t) = (assoc i.statics t).map r.static := r.assoc_table _ _ _
@[simp] theorem image_caught (i : Image) (t : Nat) : assoc (r.image i).caught (r.to t) = assoc i.caught t := by
  have := r.assoc_table id i.caught t; simpa [image] using this
@[simp] theorem image_entries (i : Image) (t : Nat) : assoc (r.image i).entries (r.to t) = (assoc i.entries t).map r.kind := r.assoc_table _ _ _
@[simp] theorem program_codes (p : Program) (t : Nat) : assoc (r.program p).codes (r.to t) = (assoc p.codes t).map r.code := r.assoc_table _ _ _
@[simp] theorem program_image (p : Program) : (r.program p).image = r.image p.image := rfl

@[simp] theorem contains (l : List Nat) (t : Nat) : (l.map r.to).contains (r.to t) = l.contains t := by
  rw [Bool.eq_iff_iff]; simp [r.inj]

theorem kind_inj {a b : Kind} : r.kind a = r.kind b ↔ a = b := by
  induction a generalizing b with
  | ref c =>
    cases b <;> simp only [kind, reduceCtorEq, Kind.ref.injEq]
    rename_i d; cases c <;> cases d <;> simp [r.inj]
  | items l k ih => cases b <;> simp [kind, ih]
  | _ => cases b <;> simp [kind]

@[simp] theorem kind_beq (a b : Kind) : (r.kind a == r.kind b) = (a == b) := by rw [Bool.eq_iff_iff]; simp [r.kind_inj]

theorem value_inj {a b : Value} : r.value a = r.value b ↔ a = b := by
  cases a <;> cases b <;> simp [value, r.inj]

theorem values_inj {a b : List Value} : a.map r.value = b.map r.value ↔ a = b := by
  induction a generalizing b with
  | nil => cases b <;> simp
  | cons v a ih => cases b <;> simp [r.value_inj, ih]

@[simp] theorem target (i : Image) (c m : Nat) : (r.image i).target (r.to c) (r.to m) = (i.target c m).map r.to := by
  unfold Image.target image
  simp only [List.find?_map, Option.map_map]
  congr 1
  congr 1
  funext o
  rw [Bool.eq_iff_iff]; simp [r.inj]

@[simp] theorem accepts (k : Kind) (v : Value) : (r.kind k).accepts (r.value v) = k.accepts v := by
  cases k <;> cases v <;> simp [kind, value, Kind.accepts] <;> rename_i a <;> cases a <;> rfl

@[simp] theorem acceptAll (ks : List Kind) (vs : List Value) : acceptAll (ks.map r.kind) (vs.map r.value) = Program.acceptAll ks vs := by
  induction ks generalizing vs with
  | nil => cases vs <;> rfl
  | cons k ks ih => cases vs <;> simp [Program.acceptAll, ih]

@[simp] theorem zero_kind (k : Kind) : (r.kind k).zero = r.value k.zero := by
  cases k <;> simp [kind, Kind.zero, value, r.zero]
  rename_i t; split <;> rfl

@[simp] theorem size (k : Kind) : (r.kind k).size = k.size := by cases k <;> rfl

@[simp] theorem unset (i : Image) (k : Kind) : (r.image i).unset (r.kind k) = r.value (i.unset k) := by
  unfold Image.unset
  have : (r.kind k).isStruct (r.image i).structs = k.isStruct i.structs := by
    cases k <;> simp only [kind, Kind.isStruct]
    rename_i c; cases c
    · rfl
    · exact r.contains _ _
  have h : (r.kind k == .builder) = (k == .builder) := by cases k <;> rfl
  rw [this, h]; split
  · simp [value, r.zero]
  · simp

@[simp] theorem popArgs (n : Nat) (s : List Value) : popArgs n (s.map r.value) = (Program.popArgs n s).map fun e => (e.1.map r.value, e.2.map r.value) := by
  unfold Program.popArgs; simp only [List.length_map]; split <;> simp [List.map_take, List.map_drop]

@[simp] theorem enter (p : Program) (t : Nat) (args : List Value) : enter (r.program p) (r.to t) (args.map r.value) = (Program.enter p t args).map r.frame := by
  unfold Program.enter
  simp only [program_image, image_method, program_codes]
  cases p.image.method t <;> cases assoc p.codes t <;> simp only [Option.map_some, Option.map_none]
  rename_i m c
  simp only [method, acceptAll]
  split <;> simp [frame, method, List.map_map, Function.comp_def]

@[simp] theorem heap_get (h : List Obj) (a : Nat) : (h.map r.obj)[a]? = (h[a]?).map r.obj := List.getElem?_map

@[simp] theorem load (i : Image) (h : List Obj) (a t : Nat) : (r.image i).load (h.map r.obj) a (r.to t) = (i.load h a t).map r.value := by
  unfold Image.load
  simp only [image_field, heap_get]
  cases i.field t <;> cases h[a]? <;> try rfl
  rename_i f o
  cases o <;> simp only [Option.map_some, obj, field, contains, r.back_to] <;> try rfl
  split <;> rfl

@[simp] theorem setField (o : Obj) (t : Nat) (v : Value) : setField (r.obj o) (r.to t) (r.value v) = r.obj (Program.setField o t v) := by
  cases o <;> simp only [obj, Program.setField, Obj.inst.injEq, true_and]
  funext u
  simp only [r.back_eq]; split <;> rfl

theorem heap_modify (h : List Obj) (a : Nat) (g g' : Obj → Obj) (hg : ∀ o, g' (r.obj o) = r.obj (g o)) : (h.map r.obj).modify a g' = (h.modify a g).map r.obj := by
  apply List.ext_getElem?
  intro n
  simp only [List.getElem?_modify, List.getElem?_map]
  cases h[n]? <;> simp only [Option.map_eq_map, Option.map_some, Option.map_none]
  split <;> simp [hg]

@[simp] theorem store (i : Image) (h : List Obj) (a t : Nat) (v : Value) :
    (r.image i).store (h.map r.obj) a (r.to t) (r.value v) = (i.store h a t v).map (·.map r.obj) := by
  unfold Image.store
  simp only [image_field, load]
  cases i.field t <;> cases i.load h a t <;> try rfl
  simp only [Option.map_some, field, accepts]
  split
  · rw [r.heap_modify h a (Program.setField · t v) (Program.setField · (r.to t) (r.value v)) fun o => r.setField o t v]; rfl
  · rfl

@[simp] theorem setEntry (o : Obj) (n : Nat) (v : Value) : setEntry (r.obj o) n (r.value v) = r.obj (Program.setEntry o n v) := by
  cases o <;> simp [obj, Program.setEntry, List.map_set]

theorem storeEntry (h : List Obj) (a : Nat) (n : BitVec 32) (fits fits' : Kind → Bool) (hf : ∀ k, fits' (r.kind k) = fits k) (v : Value) :
    storeEntry (h.map r.obj) a n fits' (r.value v) = (Program.storeEntry h a n fits v).map (·.map (·.map r.obj)) := by
  unfold Program.storeEntry
  simp only [heap_get]
  cases h[a]? <;> try rfl
  rename_i o; cases o <;> try rfl
  rename_i l k vs; cases l <;> try rfl
  simp only [Option.map_some, obj, List.length_map, hf]
  split <;> try rfl
  split <;> try rfl
  rw [r.heap_modify h a (Program.setEntry · n.toNat v) (Program.setEntry · n.toNat (r.value v)) fun o => r.setEntry o n.toNat v]; rfl

@[simp] theorem takes (h : List Obj) (a : Option Nat) (k : Kind) : takes (h.map r.obj) a (r.kind k) = Program.takes h a k := by
  cases k <;> try rfl
  rename_i c
  cases a <;> cases c <;> try rfl
  simp only [Program.takes, kind, Option.map_some, heap_get]
  rename_i a c
  cases h[a]? <;> try rfl
  rename_i o; cases o <;> try rfl
  exact r.contains _ _

@[simp] theorem element (h : List Obj) (l : Bool) (k : Kind) (a : Nat) (n : BitVec 32) :
    element (h.map r.obj) l (r.kind k) a n = (Program.element h l k a n).map (·.map r.value) := by
  unfold Program.element
  simp only [heap_get]
  cases h[a]? <;> try rfl
  rename_i o; cases o <;> try rfl
  simp only [Option.map_some, obj, size, List.getElem?_map]
  split <;> try rfl
  rename_i vs _
  cases vs[n.toNat]? <;> try rfl
  simp only [Option.map_some, accepts]; split <;> rfl

theorem elementAt {k : Kind} (hk : r.kind k = k) (h : List Obj) (l : Bool) (a : Nat) (n : BitVec 32) :
    Program.element (h.map r.obj) l k a n = (Program.element h l k a n).map (·.map r.value) := by
  have := r.element h l k a n
  rwa [hk] at this

@[simp] theorem textFields (i : Image) : (r.image i).textFields = i.textFields.map fun e => (r.to e.1, r.to e.2) := by
  unfold Image.textFields
  cases h : i.text <;> simp only [image, h, Option.map_some, Option.map_none]
  rename_i c
  have (k : Kind) (hk : ∀ q, (r.kind q == k) = (q == k)) : (i.fields.map r.field).find? (fun f => f.owner == r.to c && f.kind == k) = (i.fields.find? fun f => f.owner == c && f.kind == k).map r.field := by
    rw [List.find?_map]; congr 2; funext f
    simp only [Function.comp, field, hk]
    congr 1; rw [Bool.eq_iff_iff]; simp [r.inj]
  rw [this .big (by intro q; cases q <;> rfl), this .int32 (by intro q; cases q <;> rfl)]
  generalize i.fields.find? (fun f => f.owner == c && f.kind == .big) = x, i.fields.find? (fun f => f.owner == c && f.kind == .int32) = y
  cases x <;> cases y <;> rfl

@[simp] theorem textClass (i : Image) : (r.image i).textClass = i.textClass.map r.cls := by
  unfold Image.textClass
  show (i.text.map r.to).bind _ = _
  cases i.text <;> simp

@[simp] theorem textOf (i : Image) (h : List Obj) (v : Value) : (r.image i).textOf (h.map r.obj) (r.value v) = i.textOf h v := by
  cases v <;> try rfl
  rename_i a; cases a <;> try rfl
  rename_i a
  simp only [value, Image.textOf, textFields]
  cases i.textFields <;> try rfl
  rename_i f
  simp only [Option.map_some, load]
  cases i.load h a f.1 with
  | none => rfl
  | some x => cases i.load h a f.2 with
    | none => cases x <;> (try rename_i x; cases x) <;> rfl
    | some y =>
      cases x <;> cases y <;> try rfl
      all_goals (rename_i x y; cases x <;> cases y <;> rfl)

@[simp] theorem textsOf (i : Image) (h : List Obj) (vs : List Value) : (r.image i).textsOf (h.map r.obj) (vs.map r.value) = i.textsOf h vs := by
  induction vs with
  | nil => rfl
  | cons v vs ih => simp only [List.map_cons, Image.textsOf, textOf, ih]

@[simp] theorem blank (i : Image) (c : Class) : (r.image i).blank (r.cls c) = r.obj (i.blank c) := by
  simp only [Image.blank, obj, cls, Option.map_some, Obj.inst.injEq, true_and]
  funext t
  have := r.image_field i (r.back t)
  rw [r.to_back] at this
  rw [this]
  cases i.field (r.back t) <;> simp [field, value, r.zero]

@[simp] theorem textObj (i : Image) (c : Class) (t : Int × BitVec 32) : (r.image i).textObj (r.cls c) t = (i.textObj c t).map r.obj := by
  unfold Image.textObj
  simp only [textFields, blank]
  cases i.textFields <;> try rfl
  rename_i f
  simp only [Option.map_some, Option.some.injEq]
  rw [← r.setField, ← r.setField]; rfl

@[simp] theorem dispatch (i : Image) (h : List Obj) (m : Method) (a : Nat) : (r.image i).dispatch (h.map r.obj) (r.method m) a = (i.dispatch h m a).map r.to := by
  unfold Image.dispatch
  simp only [method, heap_get]
  split <;> try rfl
  cases h[a]? <;> try rfl
  rename_i o; cases o <;> try rfl
  rename_i e _ _; cases e <;> simp [obj]

@[simp] theorem canBind (i : Image) (t : Option Nat) (m : Nat) : (r.image i).canBind t (r.to m) = i.canBind t m := by
  unfold Image.canBind; rw [image_method]; cases i.method m <;> rfl

theorem bound (t : Option Nat) : (Program.bound t).map r.value = Program.bound t := by cases t <;> rfl

@[simp] theorem enterAll (p : Program) (m : Nat) (t : Option Nat) (l : List (Value × Value)) :
    enterAll (r.program p) (r.to m) t (l.map fun e => (r.value e.1, r.value e.2)) = (Program.enterAll p m t l).map (·.map r.frame) := by
  induction l with
  | nil => rfl
  | cons e l ih =>
    simp only [List.map_cons, Program.enterAll, ih]
    have : Program.bound t ++ [r.value e.1, r.value e.2] = (Program.bound t ++ [e.1, e.2]).map r.value := by simp [r.bound]
    rw [this, enter]
    cases Program.enter p m (Program.bound t ++ [e.1, e.2]) <;> cases Program.enterAll p m t l <;> rfl

@[simp] theorem keyOf (i : Image) (h : List Obj) (v : Value) : (r.image i).keyOf (h.map r.obj) (r.value v) = i.keyOf h v := by
  cases v <;> try rfl
  rename_i a; cases a <;> try rfl
  rename_i a
  cases a <;> first | rfl | exact congrArg (Option.map (·.1)) (r.textOf i h (.ref (some _)))

@[simp] theorem kept (k : Kind) (b : BitVec 64) : (r.kind k).kept b = (k.kept b).map r.value := by cases k <;> rfl

@[simp] theorem areTexts (i : Image) (k : Kind) : (r.image i).areTexts (r.kind k) = i.areTexts k := by
  cases k <;> try rfl
  rename_i c; cases c <;> try rfl
  simp only [Image.areTexts, kind, image, Option.map_some]
  cases i.text <;> simp only [Option.map_none, Option.map_some]
  · rfl
  · rw [Bool.eq_iff_iff]; simp [r.inj]

@[simp] theorem isOf (i : Image) (t : Nat) (e : Exn) : (r.image i).isOf (r.to t) e = i.isOf t e := by unfold Image.isOf; rw [image_caught]

/-! ## Values the operations read -/

@[simp] theorem isZero (v : Value) : Program.isZero (r.value v) = Program.isZero v := by cases v <;> rfl
@[simp] theorem number (v : Value) : (r.value v).number = v.number := by cases v <;> rfl
@[simp] theorem compareUn (c : UCond) (a b : Value) : Program.compareUn c (r.value a) (r.value b) = Program.compareUn c a b := by
  cases a <;> cases b <;> cases c <;> first | rfl | (rename_i v _; cases v <;> rfl)
@[simp] theorem compare (c : Cil.Cond) (a b : Value) : Program.compare c (r.value a) (r.value b) = Program.compare c a b := by
  cases a <;> cases b <;> cases c <;> first | rfl | (rename_i v _; cases v <;> rfl)
@[simp] theorem binop (o : Cil.BinOp) (a b : Value) : Program.binop o (r.value a) (r.value b) = (Program.binop o a b).map r.value := by
  cases a <;> cases b
  case num.num a b =>
    simp only [value, Program.binop]
    cases Cil.binop o a b <;> rfl
  all_goals cases o <;> try rfl
  all_goals
    simp only [value, Program.binop]
    split <;> rfl

@[simp] theorem acceptBig (ks : List Kind) (hk : ks.map r.kind = ks) (vs : List Value) : Program.acceptAll ks (vs.map r.value) = Program.acceptAll ks vs := by
  conv => lhs; rw [← hk]
  exact r.acceptAll ks vs

theorem bigParams (op : BigOp) : op.params.map r.kind = op.params := by
  cases op <;> simp only [BigOp.params] <;> first | rfl | (rename_i w; cases w <;> rfl) | (rename_i w _; cases w <;> rfl) | (rename_i _ a b; cases a <;> cases b <;> rfl)

theorem bigApply (op : BigOp) (ns : List Int) : (op.apply ns).map r.value = op.apply ns := by
  unfold BigOp.apply
  split <;> first | rfl | (split <;> rfl) | (simp only [Option.map_map]; rfl)

@[simp] theorem bigRun (op : BigOp) (s : List Value) : op.run (s.map r.value) = (op.run s).map fun e => (e.1.map r.value, e.2.map r.value) := by
  unfold BigOp.run
  rw [popArgs]
  cases Program.popArgs op.params.length s <;> try rfl
  rename_i e
  simp only [Option.map_some, r.acceptBig _ (r.bigParams op)]
  have : (e.1.map r.value).map Value.number = e.1.map Value.number := by simp [Function.comp_def]
  rw [this]
  split <;> simp only [Option.map_some, Option.map_none, r.bigApply]

def built (e : List Value × List Value × Option Obj) : List Value × List Value × Option Obj := (e.1.map r.value, e.2.1.map r.value, e.2.2.map r.obj)

theorem builderRun (i : Image) (h : List Obj) (t : Texts) (ls : List Value) (op : BuilderOp) (s : List Value) :
    op.run (r.image i) (h.map r.obj) t (ls.map r.value) (s.map r.value) =
      (op.run i h t ls s).map (Option.map r.built) := by
  have part (v : Value) (n : Nat) (s : List Value) : (match (ls.map r.value)[n]?, (r.image i).textOf (h.map r.obj) (r.value v) with
      | some (.built a), some u => some (some ((ls.map r.value).set n (.built (t.joined a u)), s.map r.value, none))
      | _, _ => none) = (match ls[n]?, i.textOf h v with
      | some (.built a), some u => some (some (ls.set n (.built (t.joined a u)), s, none))
      | _, _ => none).map (Option.map r.built) := by
    rw [textOf, List.getElem?_map]
    generalize i.textOf h v = u, ls[n]? = x
    cases x <;> try rfl
    rename_i x
    cases x <;> cases u <;> try rfl
    simp only [Option.map_some, value, List.map_set, built]; rfl
  cases op
  case start =>
    rcases s with _ | ⟨v, _ | ⟨u, _ | ⟨x, s⟩⟩⟩ <;> try rfl
    · cases v <;> try rfl
      rename_i v; cases v <;> rfl
    · cases v <;> try rfl
      rename_i v; cases v <;> try rfl
      cases u <;> try rfl
      rename_i v; cases v <;> rfl
    · cases v <;> try rfl
      rename_i v; cases v <;> try rfl
      cases u <;> try rfl
      rename_i v; cases v <;> try rfl
      cases x <;> try rfl
      simp only [List.map_cons, value, BuilderOp.run]
      split
      · simp only [Option.map_some, List.map_set, built]; rfl
      · rfl
  case literal =>
    rcases s with _ | ⟨v, _ | ⟨u, s⟩⟩
    · rfl
    · cases v <;> try rfl
      rename_i a; cases a <;> rfl
    · cases u <;> try (cases v <;> first | rfl | (rename_i a; cases a <;> rfl))
      rename_i n
      by_cases hv : v = .ref none
      · subst hv; rfl
      · have := part v n s
        cases v <;> first | exact this | (rename_i a; cases a <;> first | exact this | exact absurd rfl hv)
  case part =>
    rcases s with _ | ⟨v, _ | ⟨u, s⟩⟩
    · rfl
    · rfl
    · cases u <;> try rfl
      exact part v _ s
  case finish =>
    rcases s with _ | ⟨v, s⟩
    · rfl
    · cases v <;> try rfl
      simp only [List.map_cons, value, BuilderOp.run, List.getElem?_map, textClass]
      rename_i n
      generalize ls[n]? = x, i.textClass = c
      cases x <;> try rfl
      rename_i x
      cases x <;> cases c <;> try rfl
      simp only [Option.map_some, value, textObj, List.length_map]
      rename_i t c
      cases i.textObj c t <;> try rfl
      simp only [Option.map_some, built, List.map_set, value, r.zero, List.map_cons]

theorem find_regions (l : List Region) (g : Region → Bool) (hg : ∀ x, g (r.region x) = g x) : (l.map r.region).find? g = (l.find? g).map r.region := by
  rw [List.find?_map]; congr 2; funext x; exact hg x

@[simp] theorem code_leave (c : Code) (pc t : Nat) : (r.code c).leave pc t = (r.code (c.leave pc t).1, (c.leave pc t).2) := by
  unfold Code.leave
  have := r.find_regions c.regions (fun g => g.catches.isNone && g.guards pc && !g.guards t) (fun x => by obtain ⟨_, _, _, _, k, _⟩ := x; cases k <;> rfl)
  simp only [code] at this ⊢
  rw [this]
  cases c.regions.find? (fun g => g.catches.isNone && g.guards pc && !g.guards t) <;> rfl

def landing : Landing → Landing
  | .handler c pc x => .handler (r.code c) pc x
  | l => l

@[simp] theorem land (i : Image) (c : Code) (pc : Nat) (e : Exn) : (r.code c).land (r.image i) pc e = r.landing (c.land i pc e) := by
  have go (l : List Region) : ∀ pc e, Code.land.go (r.image i) (r.code c) pc e (l.map r.region) = r.landing (Code.land.go i c pc e l) := by
    induction l with
    | nil => intro _ _; rfl
    | cons g l ih =>
      intro pc e
      obtain ⟨s, t, h, z, k, f⟩ := g
      simp only [List.map_cons, Code.land.go]
      show (if Region.guards ⟨s, t, h, z, k, f⟩ pc then _ else _) = _
      split
      · cases k with
        | none => rfl
        | some k =>
          simp only [region, Option.map_some, image_caught]
          cases assoc i.caught k <;> try rfl
          simp only []
          split
          · cases f <;> rfl
          · split
            · rfl
            · exact ih _ _
      · exact ih _ _
  have at' (l : List Region) : filterAt pc (l.map r.region) = (filterAt pc l).map fun x => (x.1, x.2.map r.region) := by
    induction l with
    | nil => rfl
    | cons g l ih =>
      simp only [List.map_cons, filterAt]
      show (if Region.filters g pc then _ else _) = _
      split
      · rfl
      · exact ih
  unfold Code.land
  have : (r.code c).regions = c.regions.map r.region := rfl
  rw [this, at', go]
  cases filterAt pc c.regions with
  | none => rfl
  | some x =>
    have hp : (r.code c).pending = c.pending := rfl
    simp only [Option.map_some, hp]
    generalize c.pending = q
    rcases q with _ | q <;> try rfl
    cases q <;> first | rfl | (rename_i e; exact go x.2 x.1 e)

theorem fetch (l : List (Nat × Instr × Nat)) (pc : Nat) : fetch (l.map fun e => (e.1, r.instr e.2.1, e.2.2)) pc = (Program.fetch l pc).map fun e => (r.instr e.1, e.2) := by
  induction l with
  | nil => rfl
  | cons e l ih => obtain ⟨o, i, n⟩ := e; simp only [List.map_cons, Program.fetch]; split; · rfl
                   · exact ih

/-! ## A step and a run -/

theorem core (p : Program) (f : Frame) (w : World) (n : Nat) (i : Cil.Instr) : exec (r.program p) (r.frame f) (r.world w) n (.core i) = r.step (Program.exec p f w n (.core i)) := by
  obtain ⟨m, c, as, ls, st, pc⟩ := f
  cases i <;> simp only [Program.exec, frame]
  case ldarg k => simp only [List.getElem?_map]; cases as[k]? <;> rfl
  case ret =>
    simp only [method]
    cases m.returns <;> rcases st with _ | ⟨v, _ | ⟨u, s⟩⟩ <;> try rfl
    simp only [Option.map_some, List.map_cons, List.map_nil, accepts]
    split <;> rfl
  all_goals rcases st with _ | ⟨v, s⟩ <;> try rfl
  case convI8 => cases v <;> try rfl
                 rename_i v; cases v <;> rfl
  case brfalse => simp only [List.map_cons, isZero]; cases Program.isZero v <;> rfl
  case brtrue => simp only [List.map_cons, isZero]; cases Program.isZero v <;> rfl
  all_goals rcases s with _ | ⟨u, s⟩ <;> try rfl
  case binop o =>
    simp only [List.map_cons, binop]
    cases Program.binop o u v with
    | ok v => rfl
    | error e => cases e <;> rfl
  case bcmp => simp only [List.map_cons, compare]; split <;> rfl

theorem returns_beq (i : Image) (t : Nat) (k : Option Kind) :
    ((r.image i).method (r.to t)).any (·.returns == k.map r.kind) = (i.method t).any (·.returns == k) := by
  rw [image_method]
  cases i.method t <;> try rfl
  simp only [Option.map_some, Option.any_some, method]
  rename_i m
  cases m.returns <;> cases k <;> try rfl
  exact r.kind_beq _ _

theorem exec (p : Program) (f : Frame) (w : World) (n : Nat) (i : Instr) : exec (r.program p) (r.frame f) (r.world w) n (r.instr i) = r.step (Program.exec p f w n i) := by
  obtain ⟨m, c, as, ls, st, pc⟩ := f
  cases i <;> simp only [instr, Program.exec, frame]
  case core i => exact r.core p ⟨m, c, as, ls, st, pc⟩ w n i
  case starg k =>
    simp only [method, List.getElem?_map]
    cases m.params[k]? <;> rcases st with _ | ⟨v, s⟩ <;> try rfl
    simp only [Option.map_some, List.map_cons, accepts]
    split
    · simp only [step, frame, List.map_set]; rfl
    · rfl
  case ldloc k => simp only [List.getElem?_map]; cases ls[k]? <;> rfl
  case stloc k =>
    simp only [method, List.getElem?_map]
    cases m.locals[k]? <;> rcases st with _ | ⟨v, s⟩ <;> try rfl
    simp only [Option.map_some, List.map_cons, accepts]
    split
    · simp only [step, frame, List.map_set]; rfl
    · rfl
  case ldnull => rfl
  case ldcR4 => rfl
  case ldcR8 => rfl
  case ldstr => rfl
  case throw => rfl
  case throwNew => rfl
  case address => rfl
  case noValue => rfl
  case target => rfl
  case nothing => rfl
  case asThis => rfl
  case place => rfl
  case leave => simp only [code_leave]; rfl
  case endfinally =>
    have hp : (r.code c).pending = c.pending := rfl
    rw [hp]
    rcases c.pending with _ | q <;> try rfl
    cases q <;> first | rfl | (simp only [code_leave]; rfl)
  case rethrow =>
    have hp : (r.code c).pending = c.pending := rfl
    rw [hp]
    rcases c.pending with _ | q <;> try rfl
    cases q <;> rfl
  case unset a =>
    cases a <;> try rfl
    all_goals simp only [address, step, frame, List.map_set, value, r.zero]
  case caughtIs t =>
    have hp : (r.code c).pending = c.pending := rfl
    rw [hp]
    rcases c.pending with _ | q <;> try rfl
    cases q <;> try rfl
    rcases st with _ | ⟨v, s⟩ <;> try rfl
    simp only [List.map_cons, program_image, isOf]
    split <;> rfl
  case endfilter =>
    have hp : (r.code c).pending = c.pending := rfl
    rw [hp]
    rcases c.pending with _ | q <;> try rfl
    cases q <;> try rfl
    rcases st with _ | ⟨v, _ | ⟨u, s⟩⟩ <;> try rfl
    all_goals cases v <;> try rfl
    all_goals rename_i v; cases v <;> try rfl
    simp only [List.map_cons, List.map_nil, value]
    split
    · rfl
    · have := r.find_regions c.regions (·.filters pc) (fun _ => rfl)
      simp only [code] at this ⊢
      rw [this]
      cases c.regions.find? (·.filters pc) <;> try rfl
      simp only [Option.map_some]
      split <;> first | rfl | (simp only [step, frame, List.map_cons, List.map_nil, value, r.zero]; rfl)
  case dropTarget => cases st <;> rfl
  case neg =>
    rcases st with _ | ⟨v, s⟩ <;> try rfl
    cases v <;> try rfl
    rename_i v; cases v <;> rfl
  case not =>
    rcases st with _ | ⟨v, s⟩ <;> try rfl
    cases v <;> rfl
  case conv =>
    rcases st with _ | ⟨v, s⟩ <;> try rfl
    cases v <;> rfl
  case convI4 =>
    rcases st with _ | ⟨v, s⟩ <;> try rfl
    cases v <;> try rfl
    rename_i v; cases v <;> rfl
  case convOvfI4 =>
    rcases st with _ | ⟨v, s⟩ <;> try rfl
    cases v <;> try rfl
    rename_i v; cases v <;> try rfl
    simp only [List.map_cons, value]
    split <;> rfl
  case convOvf t un =>
    rcases st with _ | ⟨v, s⟩ <;> try rfl
    cases v <;> try rfl
    simp only [List.map_cons, value]
    split <;> rfl
  case num o =>
    rcases st with _ | ⟨v, _ | ⟨u, s⟩⟩ <;> try rfl
    · cases v <;> rfl
    · cases v <;> try rfl
      cases u <;> try rfl
      simp only [List.map_cons, value]
      split <;> rfl
  case shift o =>
    rcases st with _ | ⟨v, _ | ⟨u, s⟩⟩ <;> try rfl
    · cases v <;> try rfl
      rename_i v; cases v <;> rfl
    · cases v <;> try rfl
      rename_i v; cases v <;> try rfl
      cases u <;> try rfl
      simp only [List.map_cons, value]
      split <;> rfl
  case flagUn =>
    rcases st with _ | ⟨v, _ | ⟨u, s⟩⟩ <;> try rfl
    simp only [List.map_cons, compareUn]
    split <;> rfl
  case bcmpUn =>
    rcases st with _ | ⟨v, _ | ⟨u, s⟩⟩ <;> try rfl
    simp only [List.map_cons, compareUn]
    split <;> rfl
  case switch =>
    rcases st with _ | ⟨v, s⟩ <;> try rfl
    cases v <;> try rfl
    rename_i v; cases v <;> rfl
  case ldfld t =>
    rcases st with _ | ⟨v, s⟩ <;> try rfl
    cases v <;> try rfl
    rename_i a; cases a <;> try rfl
    simp only [List.map_cons, value, program_image, world, load]
    cases p.image.load w.heap _ t <;> rfl
  case stfld t =>
    rcases st with _ | ⟨v, _ | ⟨u, s⟩⟩ <;> try rfl
    cases u <;> try rfl
    rename_i a; cases a <;> try rfl
    rename_i a
    have h := r.store p.image w.heap a t v
    have hr : r.value (.ref (some a)) = .ref (some a) := rfl
    simp only [List.map_cons, hr, program_image, world, h]
    cases p.image.store w.heap a t v <;> rfl
  case ldsfld t =>
    simp only [program_image, image_statics, world, r.back_to]
    cases assoc p.image.statics t <;> rfl
  case stsfld t =>
    simp only [program_image, image_statics]
    cases assoc p.image.statics t <;> rcases st with _ | ⟨v, s⟩ <;> try rfl
    simp only [Option.map_some, List.map_cons, world, step, r.back_eq]
    congr 2
    funext u
    split <;> rfl
  case ldftn t =>
    simp only [program_image, image_method]
    cases p.image.method t <;> rfl
  case isinst t =>
    simp only [program_image, image_cls]
    cases p.image.cls t <;> rcases st with _ | ⟨v, s⟩ <;> try rfl
    cases v <;> try rfl
    rename_i a; cases a <;> try rfl
    rename_i a
    simp only [Option.map_some, List.map_cons, value, world, heap_get]
    cases w.heap[a]? <;> try rfl
    rename_i o; cases o <;> try rfl
    simp only [Option.map_some, obj, contains]
    split <;> rfl
  case castclass t =>
    simp only [program_image, image_cls]
    cases p.image.cls t <;> rcases st with _ | ⟨v, s⟩ <;> try rfl
    cases v <;> try rfl
    rename_i a; cases a <;> try rfl
    rename_i a
    simp only [Option.map_some, List.map_cons, value, world, heap_get]
    cases w.heap[a]? <;> try rfl
    rename_i o; cases o <;> try rfl
    simp only [Option.map_some, obj, contains]
    split <;> rfl
  case ldlen =>
    rcases st with _ | ⟨v, s⟩ <;> try rfl
    cases v <;> try rfl
    rename_i a; cases a <;> try rfl
    rename_i a
    simp only [List.map_cons, value, world, heap_get]
    cases w.heap[a]? <;> try rfl
    rename_i o; cases o <;> try rfl
    rename_i l _ _; cases l <;> try rfl
    simp only [Option.map_some, obj, List.length_map]; rfl
  case ldelemI4 | ldelemI8 | ldelemRef | ldelem =>
    all_goals
      rcases st with _ | ⟨v, _ | ⟨u, s⟩⟩ <;> try rfl
      · cases v <;> try rfl
        rename_i v; cases v <;> rfl
      · cases v <;> try rfl
        rename_i v; cases v <;> try rfl
        cases u <;> try rfl
        rename_i x u; cases u <;> try rfl
        rename_i a
        simp only [List.map_cons, value, world]
        rw [r.elementAt rfl]
        generalize Program.element _ _ _ _ _ = e
        rcases e with _ | _ | v <;> rfl
  case newarr t =>
    simp only [program_image, image_entries]
    cases assoc p.image.entries t <;> rcases st with _ | ⟨v, s⟩ <;> try rfl
    cases v <;> try rfl
    rename_i v; cases v <;> try rfl
    simp only [Option.map_some, List.map_cons, value]
    split
    · rfl
    · split
      · simp only [step, frame, world, List.length_map, List.map_append, List.map_cons, List.map_nil, obj, List.map_replicate, zero_kind]; rfl
      · rfl
  case stelem t =>
    rcases st with _ | ⟨v, _ | ⟨u, _ | ⟨x, s⟩⟩⟩ <;> try rfl
    · cases v <;> rfl
    · cases v <;> cases u <;> try rfl
      rename_i u; cases u <;> rfl
    · cases v <;> cases u <;> try rfl
      rename_i v u; cases u <;> cases x <;> try rfl
      rename_i n a; cases a <;> try rfl
      rename_i a
      have h := r.storeEntry w.heap a n (fun elem => (Kind.num t).size == elem.size && elem.accepts (.num v)) (fun elem => (Kind.num t).size == elem.size && elem.accepts (.num v))
        (fun k => by simp only [size]; congr 1; exact r.accepts k (.num v)) (.num v)
      simp only [value] at h
      simp only [List.map_cons, value, world, h]
      generalize Program.storeEntry _ _ _ _ _ = e
      rcases e with _ | _ | v <;> rfl
  case stelemRef =>
    rcases st with _ | ⟨v, _ | ⟨u, _ | ⟨x, s⟩⟩⟩ <;> try rfl
    · cases v <;> rfl
    · cases v <;> cases u <;> try rfl
      rename_i u; cases u <;> rfl
    · cases v <;> cases u <;> try rfl
      rename_i v u; cases u <;> cases x <;> try rfl
      rename_i n a; cases a <;> try rfl
      rename_i a
      have h := r.storeEntry w.heap a n (Program.takes w.heap v) (Program.takes (w.heap.map r.obj) v) (fun k => r.takes _ _ _) (.ref v)
      simp only [value] at h
      simp only [List.map_cons, value, world, h]
      generalize Program.storeEntry _ _ _ _ _ = e
      rcases e with _ | _ | v <;> rfl
  case tryGet k q =>
    rcases st with _ | ⟨v, _ | ⟨u, s⟩⟩ <;> try rfl
    · cases u <;> try (cases v <;> first | rfl | (rename_i v; cases v <;> rfl))
      rename_i a; cases a <;> try (cases v <;> first | rfl | (rename_i v; cases v <;> rfl))
      rename_i a
      have h := r.keyOf p.image w.heap v
      by_cases hv : v = .ref none
      · subst hv; rfl
      · generalize hk : p.image.keyOf w.heap v = b at h
        have hr : r.value (.ref (some a)) = .ref (some a) := rfl
        have hn : r.value v ≠ .ref none := by intro e; exact hv (r.value_inj.mp e)
        simp only [List.map_cons, hr, program_image, world, h, hk, kept]
        cases b <;> try rfl
        rename_i b
        show (match (Kind.kept q (if w.texts.ask 0 a b = 0 then 0 else w.texts.ask 1 a b)).map r.value with | some _ => _ | none => _) = _
        cases hz : Kind.kept q (if w.texts.ask 0 a b = 0 then 0 else w.texts.ask 1 a b) with
        | none =>
          simp only [hz]; rfl
        | some z =>
          simp only [hz, step, frame, List.map_set]; rfl
  case newobj t =>
    simp only [program_image, image_method, image_externals]
    cases p.image.method t with
    | some q =>
      simp only [Option.map_some, method, image_cls, List.length_map, popArgs]
      cases p.image.cls q.owner <;> cases Program.popArgs (q.params.length - 1) st <;> try rfl
      rename_i k e
      have h := r.enter p t (.ref (some w.heap.length) :: e.1)
      simp only [List.map_cons, value] at h
      simp only [Option.map_some, world, List.length_map, h]
      cases Program.enter p t (.ref (some w.heap.length) :: e.1) <;> try rfl
      simp only [Option.map_some, step, world, frame, List.map_append, List.map_cons, List.map_nil, blank]; rfl
    | none =>
      simp only [Option.map_none]
      cases assoc p.image.externals t <;> try rfl
      rename_i e
      simp only [Option.map_some]
      cases e <;> try rfl
      case delegateNew =>
        rcases st with _ | ⟨v, _ | ⟨u, s⟩⟩ <;> try rfl
        · cases v <;> rfl
        · cases v <;> try rfl
          cases u <;> try rfl
          simp only [external, List.map_cons, value, canBind]
          split
          · simp only [step, frame, world, List.length_map, List.map_append, List.map_cons, List.map_nil, obj]; rfl
          · rfl
      case builder o =>
        cases o <;> try rfl
        rcases st with _ | ⟨v, _ | ⟨u, s⟩⟩ <;> try rfl
        · cases v <;> try rfl
          rename_i v; cases v <;> rfl
        · cases v <;> try rfl
          rename_i v; cases v <;> try rfl
          cases u <;> try rfl
          rename_i u; cases u <;> try rfl
          simp only [external, List.map_cons, value]
          split <;> rfl
      case big o =>
        simp only [external, bigRun]
        split
        · cases o.run st <;> try rfl
          rename_i e; obtain ⟨v, s⟩ := e
          cases v <;> rfl
        · rfl
  case call t =>
    simp only [program_image, image_method, image_externals]
    cases p.image.method t with
    | some q =>
      simp only [Option.map_some]
      rw [show (r.method q).params.length = q.params.length from List.length_map _, popArgs]
      cases Program.popArgs q.params.length st <;> try rfl
      rename_i e
      simp only [Option.map_some, enter]
      cases Program.enter p t e.1 <;> rfl
    | none =>
      simp only [Option.map_none]
      cases assoc p.image.externals t <;> try rfl
      rename_i e
      simp only [Option.map_some]
      cases e <;> try rfl
      case objectInit =>
        rcases st with _ | ⟨v, s⟩ <;> try rfl
        cases v <;> rfl
      case join k =>
        simp only [external, popArgs, textClass]
        cases Program.popArgs k st <;> cases p.image.textClass <;> try rfl
        rename_i e k
        simp only [Option.map_some, world, textsOf]
        cases p.image.textsOf w.heap e.1 <;> try rfl
        rename_i ts
        simp only [textObj]
        cases p.image.textObj k (w.texts.all ts) <;> try rfl
        simp only [Option.map_some, step, frame, world, List.length_map, List.map_append, List.map_cons, List.map_nil]; rfl
      case joinAll =>
        rcases st with _ | ⟨v, s⟩ <;> try rfl
        cases v <;> try rfl
        rename_i a; cases a <;> try rfl
        rename_i a
        simp only [external, List.map_cons, value, world, heap_get, textClass]
        cases w.heap[a]? <;> try rfl
        rename_i o; cases o <;> try rfl
        rename_i l q vs; cases l <;> try rfl
        cases p.image.textClass <;> try rfl
        rename_i k
        have hq : (r.kind q = .ref (some (r.cls k).token)) = (q = .ref (some k.token)) := by
          have := r.kind_inj (a := q) (b := .ref (some k.token))
          exact propext this
        simp only [Option.map_some, obj, hq, textsOf]
        split <;> try rfl
        cases p.image.textsOf w.heap vs <;> try rfl
        rename_i ts
        simp only [textObj]
        cases p.image.textObj k (w.texts.all ts) <;> try rfl
        simp only [Option.map_some, step, frame, world, List.length_map, List.map_append, List.map_cons, List.map_nil]; rfl
      case character k =>
        rcases st with _ | ⟨v, s⟩ <;> try rfl
        cases v <;> try rfl
      case sequenceNew l q =>
        simp only [external, step, frame, world, List.length_map, List.map_append, List.map_cons, List.map_nil]; rfl
      case sequenceAdd q =>
        rcases st with _ | ⟨v, _ | ⟨u, s⟩⟩ <;> try rfl
        cases u <;> try rfl
        rename_i a; cases a <;> try rfl
        rename_i a
        simp only [external, List.map_cons, show r.value (.ref (some a)) = .ref (some a) from rfl, world, heap_get]
        cases w.heap[a]? <;> try rfl
        rename_i o; cases o <;> try rfl
        rename_i l q vs
        simp only [Option.map_some, obj, accepts, List.length_map]
        split
        · simp only [step, frame, world, List.map_set, obj, List.map_append, List.map_cons, List.map_nil]
        · rfl
      case decimal wide =>
        rcases st with _ | ⟨v, s⟩ <;> try rfl
        cases v <;> try rfl
        rename_i v
        simp only [external, List.map_cons, value, textClass]
        cases Program.written wide v <;> cases p.image.textClass <;> try rfl
        rename_i x _
        rename_i k
        simp only [Option.map_some, textObj]
        cases p.image.textObj k (Program.decimal x) <;> try rfl
        simp only [Option.map_some, step, frame, world, List.length_map, List.map_append, List.map_cons, List.map_nil]; rfl
      case ask =>
        rcases st with _ | ⟨v, _ | ⟨u, s⟩⟩ <;> try rfl
        · cases v <;> try rfl
          rename_i v; cases v <;> rfl
        · cases v <;> try rfl
          · rename_i v; cases v <;> try rfl
            cases u <;> try rfl
            rename_i u; cases u <;> rfl
          · cases u <;> try rfl
            rename_i u; cases u <;> rfl
      case comparerNew =>
        rcases st with _ | ⟨v, _ | ⟨u, s⟩⟩ <;> try rfl
        · cases v <;> rfl
        · cases v <;> try rfl
          cases u <;> try rfl
          rename_i u; cases u <;> try rfl
          rename_i a
          simp only [external, List.map_cons, value, world, heap_get]
          cases w.heap[a]? <;> try rfl
          rename_i o; cases o <;> try rfl
          simp only [Option.map_some, obj, step, frame, world, List.length_map, List.map_append, List.map_cons, List.map_nil]; rfl
      case reverseInts =>
        rcases st with _ | ⟨v, s⟩ <;> try rfl
        cases v <;> try rfl
        rename_i a; cases a <;> try rfl
        rename_i a
        simp only [external, List.map_cons, value, world, heap_get]
        cases w.heap[a]? <;> try rfl
        rename_i o; cases o <;> try rfl
        rename_i l q vs; cases l <;> cases q <;> try rfl
        simp only [Option.map_some, obj, step, frame, world, List.length_map, List.map_append, List.map_cons, List.map_nil]; rfl
      case big o =>
        simp only [external, bigRun]
        cases o.run st <;> try rfl
        rename_i e; obtain ⟨v, s⟩ := e
        cases v <;> rfl
      case builder o =>
        simp only [external, world, r.builderRun]
        rcases o.run p.image w.heap w.texts ls st with _ | _ | e <;> try rfl
        obtain ⟨a, b, z⟩ := e
        cases z
        · simp only [Option.map_some, built, step, frame, world, Option.map_none, Option.toList, List.append_nil]
        · simp only [Option.map_some, built, step, frame, world, Option.toList, List.map_append, List.map_cons, List.map_nil]
      case iteratorEqual =>
        rcases st with _ | ⟨v, _ | ⟨u, s⟩⟩ <;> try rfl
        · cases v <;> try rfl
          rename_i a; cases a <;> rfl
        · cases v <;> try rfl
          rename_i a; cases a <;> try rfl
          cases u <;> try rfl
          rename_i a u; cases u <;> try rfl
          rename_i b
          simp only [external, List.map_cons, value, world, heap_get]
          cases w.heap[a]? <;> cases w.heap[b]? <;> try rfl
          · rename_i o; cases o <;> rfl
          · rename_i o o'; cases o <;> cases o' <;> try rfl
            rename_i x y
            simp only [Option.map_some, obj]
            cases w.heap[x]? <;> cases w.heap[y]? <;> try rfl
            · rename_i o; cases o <;> try rfl
              rename_i l q xs; cases l <;> cases q <;> rfl
            · rename_i o' o
              cases o with
              | items l q xs =>
                cases l <;> cases q <;> try (cases o' <;> rfl)
                cases o' with
                | items l q ys =>
                  cases l <;> cases q <;> try rfl
                  have : (Finite.recent (xs.map r.value) (ys.map r.value)).1 = (Finite.recent xs ys).1 := by
                    rw [Finite.recent_eq, Finite.recent_eq]; congr 1; rw [Bool.eq_iff_iff]; simp [r.values_inj]
                  simp only [Option.map_some, obj, kind, this]
                  split <;> rfl
                | _ => rfl
              | _ => cases o' <;> rfl
      case sequenceEqual =>
        rcases st with _ | ⟨v, _ | ⟨u, _ | ⟨x, s⟩⟩⟩ <;> try rfl
        · cases v <;> rfl
        · cases v <;> cases u <;> rfl
        · cases v <;> cases u <;> cases x <;> try rfl
          rename_i c' b' a'
          rcases a' with _ | a <;> try rfl
          rcases b' with _ | b <;> try rfl
          rcases c' with _ | c' <;> try rfl
          simp only [external, List.map_cons, value, world, heap_get]
          rcases w.heap[a]? with _ | o
          · rfl
          cases o <;> try rfl
          rename_i l₁ q₁ xs
          rcases w.heap[b]? with _ | o
          · rfl
          cases o <;> try rfl
          rename_i l₂ q₂ ys
          rcases w.heap[c']? with _ | o
          · rfl
          cases o <;> try rfl
          rename_i d q
          have hb := r.returns_beq p.image q (some .bool)
          simp only [Option.map_some, kind] at hb
          simp only [Option.map_some, obj, hb, areTexts, List.length_map]
          split <;> try rfl
          split <;> try rfl
          have h : Program.enterAll (r.program p) (r.to q) d ((xs.map r.value).zip (ys.map r.value)) = (Program.enterAll p q d (xs.zip ys)).map (·.map r.frame) := by rw [List.zip_map]; exact r.enterAll p q d (xs.zip ys)
          rw [h]
          cases Program.enterAll p q d (xs.zip ys) <;> rfl
  case callvirt t =>
    simp only [program_image, image_method, image_externals]
    cases p.image.method t with
    | some q =>
      simp only [Option.map_some]
      rw [show (r.method q).params.length = q.params.length from List.length_map _, popArgs]
      cases Program.popArgs q.params.length st <;> try rfl
      rename_i e; obtain ⟨as', rest⟩ := e
      rcases as' with _ | ⟨v, as'⟩ <;> try rfl
      cases v <;> try rfl
      rename_i a; cases a <;> try rfl
      rename_i a
      simp only [Option.map_some, List.map_cons, value, world, dispatch]
      cases p.image.dispatch w.heap q a <;> try rfl
      rename_i t'
      have h := r.enter p t' (.ref (some a) :: as')
      simp only [List.map_cons, value] at h
      simp only [Option.map_some, h]
      cases Program.enter p t' (.ref (some a) :: as') <;> rfl
    | none =>
      simp only [Option.map_none]
      cases assoc p.image.externals t <;> try rfl
      rename_i e
      simp only [Option.map_some]
      cases e <;> try rfl
      case delegateInvoke ps k =>
        simp only [external, List.length_map, popArgs]
        cases Program.popArgs (ps.length + 1) st <;> try rfl
        rename_i e; obtain ⟨as', rest⟩ := e
        rcases as' with _ | ⟨v, as'⟩ <;> try rfl
        cases v <;> try rfl
        rename_i a; cases a <;> try rfl
        rename_i a
        simp only [Option.map_some, List.map_cons, value, world, heap_get]
        cases w.heap[a]? <;> try rfl
        rename_i o; cases o <;> try rfl
        rename_i d q
        simp only [Option.map_some, obj, returns_beq]
        split <;> try rfl
        cases d with
        | none =>
          have h := r.enter p q as'
          simp only [h]
          cases Program.enter p q as' <;> rfl
        | some d =>
          have h := r.enter p q (.ref (some d) :: as')
          simp only [List.map_cons, value] at h
          simp only [h]
          cases Program.enter p q (.ref (some d) :: as') <;> rfl
      case listCount =>
        rcases st with _ | ⟨v, s⟩ <;> try rfl
        cases v <;> try rfl
        rename_i a; cases a <;> try rfl
        rename_i a
        simp only [external, List.map_cons, value, world, heap_get]
        cases w.heap[a]? <;> try rfl
        rename_i o; cases o <;> try rfl
        rename_i l _ _; cases l <;> try rfl
        simp only [Option.map_some, obj, List.length_map]; rfl
      case listItem q x =>
        rcases st with _ | ⟨v, _ | ⟨u, s⟩⟩ <;> try rfl
        · cases v <;> try rfl
          rename_i v; cases v <;> rfl
        · cases v <;> try rfl
          rename_i v; cases v <;> try rfl
          cases u <;> try rfl
          rename_i x u; cases u <;> try rfl
          rename_i a
          simp only [external, List.map_cons, value, world, element]
          generalize Program.element _ _ _ _ _ = e
          rcases e with _ | _ | v <;> rfl
      case sequenceLength =>
        rcases st with _ | ⟨v, s⟩ <;> try rfl
        cases v <;> try rfl
        rename_i a; cases a <;> try rfl
        rename_i a
        simp only [external, List.map_cons, value, world, heap_get]
        cases w.heap[a]? <;> try rfl
        rename_i o; cases o <;> try rfl
        simp only [Option.map_some, obj, List.length_map]; rfl
      case sequenceItem q =>
        rcases st with _ | ⟨v, _ | ⟨u, s⟩⟩ <;> try rfl
        · cases v <;> try rfl
          rename_i v; cases v <;> rfl
        · cases v <;> try rfl
          rename_i v; cases v <;> try rfl
          cases u <;> try rfl
          rename_i x u; cases u <;> try rfl
          rename_i a
          simp only [external, List.map_cons, value, world, heap_get, element]
          cases w.heap[a]? <;> try rfl
          rename_i o; cases o <;> try rfl
          simp only [Option.map_some, obj]
          generalize Program.element _ _ _ _ _ = e
          rcases e with _ | _ | v <;> rfl

theorem step_eq (p : Program) (f : Frame) (w : World) : Program.step (r.program p) (r.frame f) (r.world w) = r.step (Program.step p f w) := by
  unfold Program.step
  show (match Program.fetch (f.code.instrs.map _) f.pc with | none => _ | some (i, next) => _) = _
  rw [r.fetch]
  cases Program.fetch f.code.instrs f.pc <;> try rfl
  exact r.exec _ _ _ _ _

theorem push (f : Frame) (v : Option Value) : (r.frame f).push (v.map r.value) = r.frame (f.push v) := by cases v <;> rfl

theorem keeps (h h' : List Obj) : keepsArrays (h.map r.obj) (h'.map r.obj) = keepsArrays h h' := by
  unfold keepsArrays
  rw [List.length_map]
  congr 1
  funext a
  simp only [heap_get]
  cases h[a]? <;> cases h'[a]? <;> try rfl
  · rename_i o; cases o <;> rfl
  · rename_i o o'
    cases o <;> cases o' <;> try rfl
    show (List.map _ _ == List.map _ _) = _
    rw [Bool.eq_iff_iff]; simp [r.values_inj]

theorem runAll (go go' : Frame → World → Res) (hg : ∀ f w, go' (r.frame f) (r.world w) = r.res (go f w)) (cs : List Frame) :
    ∀ w, Program.runAll go' (cs.map r.frame) (r.world w) = r.res (Program.runAll go cs w) := by
  induction cs with
  | nil => intro w; rfl
  | cons c cs ih =>
    intro w
    simp only [List.map_cons, Program.runAll, hg]
    rcases go c w with ⟨v, w'⟩ | _ | _ | _ <;> try rfl
    rcases v with _ | v <;> try rfl
    cases v <;> try rfl
    rename_i v; cases v <;> try rfl
    simp only [res, Option.map_some, value, ih]
    rw [show keepsArrays (r.world w).heap (r.world w').heap = _ from r.keeps w.heap w'.heap]
    split
    · rfl
    · split <;> rfl

theorem handle (p : Program) (go go' : Frame → World → Res) (hg : ∀ f w, go' (r.frame f) (r.world w) = r.res (go f w)) (f : Frame) (x : Res) :
    (r.frame f).handle (r.program p) go' (r.res x) = r.res (f.handle p go x) := by
  cases x <;> try rfl
  rename_i e w
  simp only [res, Frame.handle, frame, program_image, land]
  cases f.code.land p.image f.pc e <;> try rfl
  rename_i c pc x
  show go' _ _ = r.res (go _ _)
  rw [← hg]
  congr 2
  cases x
  · rfl
  · show [Value.code 0] = [Value.code (r.to 0)]; rw [r.zero]

/-- Under other tokens a run does the same. -/
theorem run (p : Program) : ∀ fuel f w, Program.run (r.program p) fuel (r.frame f) (r.world w) = r.res (Program.run p fuel f w)
  | 0, _, _ => rfl
  | fuel + 1, f, w => by
    simp only [Program.run, r.step_eq]
    cases Program.step p f w with
    | next f' w' => exact run p fuel f' w'
    | done x => exact r.handle p _ _ (run p fuel) f x
    | call c w' f' made =>
      simp only [step, run p fuel c w']
      cases hx : Program.run p fuel c w' <;> try exact r.handle p _ _ (run p fuel) f _
      rename_i v w''
      simp only [res]
      rw [show (made.map r.value).or (v.map r.value) = (made.or v).map r.value by cases made <;> rfl, r.push, run p fuel]; rfl
    | all cs w' f' =>
      simp only [step, r.runAll _ _ (run p fuel)]
      cases hx : Program.runAll (Program.run p fuel) cs w' <;> try exact r.handle p _ _ (run p fuel) f _
      simp only [res]
      rw [r.push, run p fuel]; rfl

/-! ## What a rule says -/

def place (p : Place) : Place := { p with fields := p.fields.map r.to }

def joined : Joined → Joined
  | .place p => .place (r.place p)
  | .literal n l => .literal n l
  | .join a b => .join (joined a) (joined b)
  | .decimal p => .decimal (r.place p)

def key : Key → Key
  | .place p => .place (r.place p)
  | .literal n => .literal n

def observation : Observation → Observation
  | .value p t => .value (r.place p) t
  | .isNull p => .isNull (r.place p)
  | .same p q => .same (r.place p) (r.place q)
  | .joined t l => .joined (r.joined t) l
  | .asked p k t => .asked (r.place p) (r.key k) t
  | .entry p q fs t => .entry (r.place p) (r.place q) (fs.map r.to) t

def items (c : Items) : Items := { c with left := r.place c.left, right := r.place c.right, observe := c.observe.map r.observation, upTo := c.upTo.map r.observation }

def contract (c : Contract) : Contract :=
  { c with params := c.params.map r.kind, returns := c.returns.map r.kind, observe := c.observe.map r.observation, items := c.items.map r.items }

def view (v : View) : View := ⟨v.args.map r.value, v.before.map r.obj, v.after.map r.obj, v.result.map r.value, v.texts⟩

theorem image_step (i : Image) (h : List Obj) (a t : Nat) : (r.image i).step (h.map r.obj) a (r.to t) = (i.step h a t).map r.value := by
  unfold Image.step
  simp only [heap_get, load]
  cases h[a]? <;> try rfl
  rename_i o; cases o <;> try rfl
  rename_i vs
  simp only [Option.map_some, obj, to_length, r.entry, List.length_map]
  split
  · rfl
  · cases entryOf t <;> simp

theorem deref (i : Image) (h : List Obj) (ts : List Nat) : ∀ v, Program.deref (r.image i) (h.map r.obj) (r.value v) (ts.map r.to) = (Program.deref i h v ts).map r.value := by
  induction ts with
  | nil => intro v; rfl
  | cons t ts ih =>
    intro v
    cases v <;> try rfl
    rename_i a; cases a <;> try rfl
    simp only [value, List.map_cons, Program.deref, image_step]
    cases i.step h _ t <;> try rfl
    exact ih _

theorem place_at (i : Image) (v : View) (p : Place) : (r.place p).at (r.image i) (r.view v) = (p.at i v).map r.value := by
  obtain ⟨o, fs, old⟩ := p
  have go (x : Option Value) : (match x.map r.value with
      | some start => Program.deref (r.image i) (if old then (r.view v).before else (r.view v).after) start (fs.map r.to)
      | none => none) = (match x with | some start => Program.deref i (if old then v.before else v.after) start fs | none => none).map r.value := by
    cases x <;> try rfl
    cases old <;> exact r.deref _ _ _ _
  cases o with
  | arg n =>
    have := go v.args[n]?
    rw [← List.getElem?_map] at this
    exact this
  | result => exact go v.result

theorem toVal (t : Ty) (v : Value) : Program.toVal t (r.value v) = Program.toVal t v := by
  cases v <;> try rfl
  cases t <;> rfl

theorem joined_read (i : Image) (v : View) (t : Joined) : (r.joined t).read (r.image i) (r.view v) = t.read i v := by
  induction t with
  | place p =>
    simp only [joined, Joined.read, place_at]
    have heap : (if (r.place p).old then (r.view v).before else (r.view v).after) = (if p.old then v.before else v.after).map r.obj := by
      show (if p.old then _ else _) = _; split <;> rfl
    rw [heap]
    cases p.at i v <;> try rfl
    exact r.textOf _ _ _
  | literal => rfl
  | join a b ha hb => simp only [joined, Joined.read, ha, hb]; rfl
  | decimal p =>
    simp only [joined, Joined.read, place_at]
    cases p.at i v <;> try rfl
    rename_i x; cases x <;> rfl

theorem key_read (i : Image) (v : View) (k : Key) : (r.key k).read (r.image i) (r.view v) = k.read i v := by
  cases k <;> try rfl
  rename_i p
  simp only [key, Key.read, place_at]
  have heap : (if (r.place p).old then (r.view v).before else (r.view v).after) = (if p.old then v.before else v.after).map r.obj := by
    show (if p.old then _ else _) = _; split <;> rfl
  rw [heap]
  cases p.at i v <;> try rfl
  exact r.keyOf _ _ _

theorem entryAt (i : Image) (v : View) (p q : Place) (fs : List Nat) :
    (r.place p).entryAt (r.image i) (r.view v) (r.place q) (fs.map r.to) = (p.entryAt i v q fs).map r.value := by
  simp only [Place.entryAt, place_at]
  have heap : (if (r.place p).old then (r.view v).before else (r.view v).after) = (if p.old then v.before else v.after).map r.obj := by
    show (if p.old then _ else _) = _; split <;> rfl
  rw [heap]
  cases p.at i v <;> try rfl
  rename_i x; cases x <;> try rfl
  rename_i a; cases a <;> try rfl
  rename_i a
  cases q.at i v <;> try rfl
  rename_i y; cases y <;> try rfl
  rename_i n; cases n <;> try rfl
  rename_i n
  simp only [Option.map_some, value, List.getElem?_map]
  cases (if p.old then v.before else v.after)[a]? <;> try rfl
  rename_i o; cases o <;> try rfl
  rename_i xs
  simp only [Option.map_some, obj, List.getElem?_map]
  split
  · rfl
  · cases xs[n.toInt.toNat]? <;> try rfl
    exact r.deref _ _ _ _

theorem observation_read (i : Image) (v : View) (o : Observation) : (r.observation o).read (r.image i) (r.view v) = o.read i v := by
  cases o with
  | value p t =>
    simp only [observation, Observation.read, place_at]
    cases p.at i v <;> try rfl
    simp only [Option.map_some, Option.bind_some, toVal]
  | isNull p =>
    simp only [observation, Observation.read, place_at]
    cases p.at i v <;> try rfl
    rename_i x; cases x <;> rfl
  | same p q =>
    simp only [observation, Observation.read, place_at]
    cases p.at i v <;> cases q.at i v <;> try rfl
    · rename_i x; cases x <;> rfl
    · rename_i x y; cases x <;> cases y <;> rfl
  | joined t l => simp only [observation, Observation.read, joined_read]
  | entry p q fs t =>
    cases t with
    | some t =>
      simp only [observation, Observation.read, entryAt]
      cases p.entryAt i v q fs <;> try rfl
      simp only [Option.map_some, Option.bind_some, toVal]
    | none =>
      simp only [observation, Observation.read, entryAt]
      cases p.entryAt i v q fs <;> try rfl
      rename_i x; cases x <;> rfl
  | asked p k t =>
    simp only [observation, Observation.read, place_at, key_read]
    generalize k.read i v = b
    rcases p.at i v with _ | x <;> try rfl
    cases x <;> first | rfl | (rename_i a; cases a <;> rfl)

theorem items_entries (i : Image) (v : View) (c : Items) (x y : Value) : (r.items c).entries (r.image i) (r.view v) (r.value x) (r.value y) = c.entries i v x y := by
  unfold Items.entries
  have : (r.items c).observe.map (·.read (r.image i) { r.view v with args := r.value x :: r.value y :: (r.view v).args }) = c.observe.map (·.read i { v with args := x :: y :: v.args }) := by
    simp only [items, List.map_map]
    congr 1; funext o
    exact r.observation_read i { v with args := x :: y :: v.args } o
  rw [this]; rfl

theorem items_cut (i : Image) (v : View) (c : Items) (xs : List Value) : (r.items c).cut (r.image i) (r.view v) (xs.map r.value) = (c.cut i v xs).map (·.map r.value) := by
  unfold Items.cut
  show (match c.upTo.map r.observation with | none => _ | some n => _) = _
  cases c.upTo with
  | none => rfl
  | some n =>
    simp only [Option.map_some, r.observation_read]
    split <;> simp [List.map_take]

theorem items_read (i : Image) (v : View) (c : Items) : (r.items c).read (r.image i) (r.view v) = c.read i v := by
  have entries (x y : Value) : (r.items c).entries (r.image i) (r.view v) (r.value x) (r.value y) = c.entries i v x y := r.items_entries i v c x y
  have pairs (xs ys : List Value) : ((xs.map r.value).zip (ys.map r.value)).all (fun e => (r.items c).entries (r.image i) (r.view v) e.1 e.2)
      = (xs.zip ys).all fun e => c.entries i v e.1 e.2 := by
    rw [List.zip_map, List.all_map]; congr 1; funext e; exact entries _ _
  have count (xs : List Value) (x : Value) : (xs.map r.value).countP ((r.items c).entries (r.image i) (r.view v) · (r.value x)) = xs.countP (c.entries i v · x) := by
    rw [List.countP_map]; congr 1; funext y; exact entries _ _
  have any (xs ys : List Value) : ((xs.map r.value).all fun x => (xs.map r.value).countP ((r.items c).entries (r.image i) (r.view v) · x) == (ys.map r.value).countP ((r.items c).entries (r.image i) (r.view v) · x))
      = xs.all fun x => xs.countP (c.entries i v · x) == ys.countP (c.entries i v · x) := by
    rw [List.all_map]; congr 1; funext x; simp only [Function.comp, count]
  have number (xs ys : List Value) : ((xs.map r.value).zip (ys.map r.value)).countP (fun e => (r.items c).entries (r.image i) (r.view v) e.1 e.2)
      = (xs.zip ys).countP fun e => c.entries i v e.1 e.2 := by
    rw [List.zip_map, List.countP_map]; congr 1; funext e; exact entries _ _
  have left : (if (r.items c).left.old then (r.view v).before else (r.view v).after) = (if c.left.old then v.before else v.after).map r.obj := by
    show (if c.left.old then _ else _) = _; split <;> rfl
  have right : (if (r.items c).right.old then (r.view v).before else (r.view v).after) = (if c.right.old then v.before else v.after).map r.obj := by
    show (if c.right.old then _ else _) = _; split <;> rfl
  unfold Items.read
  rw [left, right]
  simp only [show (r.items c).left = r.place c.left from rfl, show (r.items c).right = r.place c.right from rfl, place_at, heap_get]
  rcases c.left.at i v with _ | x
  · rfl
  rcases c.right.at i v with _ | y
  · cases x <;> first | rfl | (rename_i a; cases a <;> rfl)
  cases x <;> cases y <;> first | rfl | (rename_i a _; cases a <;> rfl) | skip
  rename_i a b
  rcases a with _ | a <;> rcases b with _ | b <;> try rfl
  simp only [Option.map_some, value]
  generalize (if c.left.old then v.before else v.after)[a]? = o, (if c.right.old then v.before else v.after)[b]? = o'
  rcases o with _ | o
  · rfl
  rcases o' with _ | o'
  · cases o <;> rfl
  cases o <;> cases o' <;> try rfl
  rename_i xs _ _ ys
  simp only [Option.map_some, obj, items_cut]
  rcases c.cut i v xs with _ | xs
  · rfl
  rcases c.cut i v ys with _ | ys
  · rfl
  simp only [Option.map_some, List.length_map, any, pairs, number]; rfl

theorem contract_read (c : Contract) (i : Image) (v : View) : (r.contract c).read (r.image i) (r.view v) = c.read i v := by
  simp only [Contract.read, contract, List.map_map]
  congr 1
  · congr 1; funext o; exact r.observation_read i v o
  · congr 1; funext o; exact r.items_read i v o

theorem resultVal (k : Option Kind) (v : Option Value) : Program.resultVal (k.map r.kind) (v.map r.value) = Program.resultVal k v := by
  cases k <;> cases v <;> try rfl
  · rename_i k; cases k <;> rfl
  · rename_i k v; cases k <;> first | rfl | exact r.toVal _ _

/-! ## What a start may be -/

theorem conforms {i : Image} {c : Option Nat} {o : Obj} (h : Conforms i c o) : Conforms (r.image i) (c.map r.to) (r.obj o) := by
  unfold Conforms at *
  cases c <;> simp only [Option.map_none, Option.map_some, Option.bind_none, Option.bind_some, image_cls] at *
  rename_i c
  cases hc : i.cls c with
  | none => trivial
  | some k =>
    rw [hc] at h
    obtain ⟨e, ts, fs, rfl, hb, hs⟩ := h
    refine ⟨_, _, _, rfl, ?_, fun h => ?_⟩
    · intro b hm
      obtain ⟨b, hn, rfl⟩ := List.mem_map.mp (show b ∈ k.bases.map r.to from hm)
      exact List.mem_map_of_mem (hb b hn)
    · rw [hs h]; rfl

theorem refers {i : Image} {h : List Obj} {c a : Option Nat} (hr : Refers i h c a) : Refers (r.image i) (h.map r.obj) (c.map r.to) a := by
  intro x hx
  obtain ⟨o, ho, hc⟩ := hr x hx
  exact ⟨r.obj o, by rw [heap_get, ho]; rfl, r.conforms hc⟩

theorem hasKind {i : Image} {h : List Obj} {k : Kind} {v : Value} (hk : HasKind i h k v) : HasKind (r.image i) (h.map r.obj) (r.kind k) (r.value v) := by
  cases k
  case ref c => obtain ⟨a, rfl, ha⟩ := hk; exact ⟨a, rfl, r.refers ha⟩
  case items l e =>
    obtain ⟨a, rfl, ha⟩ := hk
    refine ⟨a, rfl, fun x hx => ?_⟩
    obtain ⟨vs, hv⟩ := ha x hx
    exact ⟨vs.map r.value, by rw [heap_get, hv]; rfl⟩
  case bool => rcases hk with rfl | rfl <;> first | exact .inl rfl | exact .inr rfl
  case num => obtain ⟨b, rfl, hb⟩ := hk; exact ⟨b, rfl, hb⟩
  case other => trivial
  all_goals obtain ⟨b, rfl⟩ := hk; exact ⟨b, rfl⟩

theorem static_ok {i : Image} {h : List Obj} {s : Static} {v : Value} (hs : s.Ok i h v) : (r.static s).Ok (r.image i) (h.map r.obj) (r.value v) := by
  cases s with
  | cache m b =>
    obtain ⟨a, rfl, ha⟩ := hs
    refine ⟨a, rfl, fun x hx => ?_⟩
    obtain ⟨t, ht, hb, hr⟩ := ha x hx
    exact ⟨t, by rw [heap_get, ht]; rfl, hb, r.refers hr⟩
  | «instance» c => obtain ⟨a, rfl, ha⟩ := hs; exact ⟨a, rfl, r.refers ha⟩
  | emptyArray e => obtain ⟨a, rfl, ha⟩ := hs; exact ⟨a, rfl, by rw [heap_get, ha]; rfl⟩

theorem world_ok {i : Image} {w : World} (h : w.Ok i) : (r.world w).Ok (r.image i) where
  fields := by
    intro a e ts vs ho f hf
    simp only [world, heap_get] at ho
    obtain ⟨o, hq, he⟩ := Option.map_eq_some_iff.mp ho
    obtain ⟨g, hg, rfl⟩ := List.mem_map.mp hf
    cases o <;> simp only [obj, reduceCtorEq, Obj.inst.injEq] at he
    obtain ⟨_, _, rfl⟩ := he
    simp only [field, r.back_to]
    exact r.hasKind (h.fields a _ _ _ hq g hg)
  arrays := by
    intro a l e vs ho
    simp only [world, heap_get] at ho
    obtain ⟨o, hq, he⟩ := Option.map_eq_some_iff.mp ho
    cases o <;> simp only [obj, reduceCtorEq, Obj.items.injEq] at he
    obtain ⟨rfl, rfl, rfl⟩ := he
    obtain ⟨hl, hv⟩ := h.arrays a _ _ _ hq
    refine ⟨by simpa using hl, fun v hm => ?_⟩
    obtain ⟨v, hn, rfl⟩ := List.mem_map.mp hm
    exact r.hasKind (hv v hn)
  statics := by
    intro t s hs
    have := r.image_statics i (r.back t)
    rw [r.to_back, hs] at this
    obtain ⟨s, hq, rfl⟩ := Option.map_eq_some_iff.mp this.symm
    exact r.static_ok (h.statics _ s hq)

theorem args_ok {i : Image} {h : List Obj} {ks : List Kind} {vs : List Value} (ha : ArgsOk i h ks vs) : ArgsOk (r.image i) (h.map r.obj) (ks.map r.kind) (vs.map r.value) := by
  induction ha with
  | nil => exact .nil
  | cons hk _ ih => exact .cons (r.hasKind hk) ih

theorem entry_static (i : Image) : ((r.image i).method (r.image i).entry).any (!·.isStatic) = (i.method i.entry).any (!·.isStatic) := by
  show ((r.image i).method (r.to i.entry)).any _ = _
  rw [image_method]; cases i.method i.entry <;> rfl

theorem head {vs : List Value} (h : vs.head? ≠ some (.ref none)) : (vs.map r.value).head? ≠ some (.ref none) := by
  cases vs with
  | nil => simp
  | cons v _ => simp only [List.map_cons, List.head?_cons, ne_eq, Option.some.injEq] at *; exact fun e => h (r.value_inj.mp e)

/-! ## The rule under other tokens -/

theorem ends {p : Program} {f : Frame} {w : World} {x : Res} (h : Ends (r.program p) (r.frame f) (r.world w) x) : ∃ y, x = r.res y ∧ Ends p f w y := by
  obtain ⟨hne, fuel, he⟩ := h
  rw [r.run] at he
  refine ⟨_, he.symm, fun e => hne ?_, fuel, rfl⟩
  rw [← he, e]; rfl

/-- The rule with `Spec.Throws` holds if it holds under other tokens. -/
theorem holdsT {c : Contract} {asked : Asked} {p : Program} (h : HoldsT (r.contract c) asked (r.program p)) : HoldsT c asked p := by
  intro args w hw ha ht hr
  have read := r.contract_read c p.image ⟨args, w.heap, w.heap, none, w.texts⟩
  obtain ⟨g, hg, he⟩ := h (args.map r.value) (r.world w) (r.world_ok hw) (r.args_ok ha) (fun hs => r.head (ht (by rwa [← r.entry_static]))) (by
    show Selvage.Holds ((r.contract c).read (r.image p.image) (r.view ⟨args, w.heap, w.heap, none, w.texts⟩)) none c.requires
    rw [read]; exact hr)
  have hg : Program.enter (r.program p) (r.to p.image.entry) (args.map r.value) = some g := hg
  rw [r.enter] at hg
  obtain ⟨f, hf, rfl⟩ := Option.map_eq_some_iff.mp hg
  refine ⟨f, hf, ?_⟩
  have he : EndsAs (r.contract c) (r.program p) (args.map r.value) (r.world w) (r.frame f)
      (outcome ((r.contract c).read (r.image p.image) (r.view ⟨args, w.heap, w.heap, none, w.texts⟩)) asked none) := he
  rw [read] at he
  cases ho : outcome (c.read p.image ⟨args, w.heap, w.heap, none, w.texts⟩) asked none with
  | none => rw [ho] at he; exact he
  | some e =>
    rw [ho] at he
    cases e with
    | some e =>
      obtain ⟨w', he⟩ := he
      obtain ⟨y, hy, he⟩ := r.ends he
      cases y <;> simp only [res, reduceCtorEq, Res.threw.injEq] at hy
      obtain ⟨rfl, _⟩ := hy
      exact ⟨_, he⟩
    | none =>
      obtain ⟨v, w', he, hp⟩ := he
      obtain ⟨y, hy, hf'⟩ := r.ends he
      cases y <;> simp only [res, reduceCtorEq, Res.returned.injEq] at hy
      obtain ⟨rfl, rfl⟩ := hy
      rename_i v w'
      refine ⟨v, w', hf', ?_⟩
      have read' := r.contract_read c p.image ⟨args, w.heap, w'.heap, v, w.texts⟩
      have hp : Selvage.Holds ((r.contract c).read (r.image p.image) (r.view ⟨args, w.heap, w'.heap, v, w.texts⟩)) (Program.resultVal (c.returns.map r.kind) (v.map r.value)) c.ensures := hp
      rwa [read', r.resultVal] at hp

theorem holds {c : Contract} {p : Program} (h : Holds (r.contract c) (r.program p)) : Holds c p := by
  refine HoldsT.plain (r.holdsT ?_)
  intro args w hw ha ht hr
  obtain ⟨f, fuel, v, w', hf, he, hp⟩ := h args w hw ha ht hr
  exact ⟨f, hf, v, w', ⟨by simp, fuel, he⟩, hp⟩

/-! ## The preconditions of the calls -/

def failed (f : FailedCall) : FailedCall := ⟨r.to f.caller, f.offset, r.to f.target⟩
def calls (cs : Calls) : Calls := r.table r.contract cs

theorem checkEntry (i : Image) (cs : Calls) (f g : Frame) (w : World) :
    checkEntry (r.image i) (r.calls cs) (r.frame f) (r.frame g) (r.world w) = (Program.checkEntry i cs f g w).map r.failed := by
  unfold Program.checkEntry
  have : ((r.calls cs).all fun (t, c) => t != (r.frame g).method.token ||
      decide (Selvage.eval (c.read (r.image i) ⟨(r.frame g).args, (r.world w).heap, (r.world w).heap, none, (r.world w).texts⟩) none c.requires = .ok (.bool true)))
      = cs.all fun (t, c) => t != g.method.token || decide (Selvage.eval (c.read i ⟨g.args, w.heap, w.heap, none, w.texts⟩) none c.requires = .ok (.bool true)) := by
    simp only [calls, table, List.all_map]
    congr 1; funext e
    have hr := r.contract_read e.2 i ⟨g.args, w.heap, w.heap, none, w.texts⟩
    have ht : (r.to e.1 != (r.frame g).method.token) = (e.1 != g.method.token) := by
      show (r.to e.1 != r.to g.method.token) = _
      rw [Bool.eq_iff_iff]; simp [r.inj]
    show (r.to e.1 != _ || decide (Selvage.eval ((r.contract e.2).read (r.image i) (r.view ⟨g.args, w.heap, w.heap, none, w.texts⟩)) none e.2.requires = _)) = _
    rw [hr, ht]
  rw [this]
  split <;> rfl

theorem orElse (a b : Option FailedCall) : (a.map r.failed <|> b.map r.failed) = (a <|> b).map r.failed := by cases a <;> rfl

theorem auditAll (p : Program) (cs : Calls) (f : Frame) (fuel : Nat) (go go' : Frame → World → Option FailedCall)
    (hg : ∀ f w, go' (r.frame f) (r.world w) = (go f w).map r.failed) (fs : List Frame) :
    ∀ w, Program.auditAll (r.program p) (r.calls cs) (r.frame f) fuel go' (fs.map r.frame) (r.world w) = (Program.auditAll p cs f fuel go fs w).map r.failed := by
  induction fs with
  | nil => intro w; rfl
  | cons c fs ih =>
    intro w
    simp only [List.map_cons, Program.auditAll, program_image, r.checkEntry, hg, r.run]
    rw [← r.orElse, ← r.orElse]
    congr 2; funext _; congr 1; funext _
    rcases Program.run p fuel c w with ⟨v, w'⟩ | _ | _ | _ <;> try rfl
    rcases v with _ | v <;> try rfl
    cases v <;> try rfl
    rename_i v; cases v <;> try rfl
    simp only [res, Option.map_some, value, ih]
    rw [show keepsArrays (r.world w).heap (r.world w').heap = _ from r.keeps w.heap w'.heap]
    split <;> rfl

theorem auditHandler (p : Program) (f : Frame) (go go' : Frame → World → Option FailedCall)
    (hg : ∀ f w, go' (r.frame f) (r.world w) = (go f w).map r.failed) (x : Res) :
    Program.auditHandler (r.program p) (r.frame f) go' (r.res x) = (Program.auditHandler p f go x).map r.failed := by
  cases x <;> try rfl
  rename_i e w
  simp only [res, Program.auditHandler, frame, program_image, land]
  cases f.code.land p.image f.pc e <;> try rfl
  rename_i c pc x
  show go' _ _ = (go _ _).map _
  rw [← hg]
  congr 2
  cases x
  · rfl
  · show [Value.code 0] = [Value.code (r.to 0)]; rw [r.zero]

theorem audit (p : Program) (cs : Calls) : ∀ fuel f w, Program.audit (r.program p) (r.calls cs) fuel (r.frame f) (r.world w) = (Program.audit p cs fuel f w).map r.failed
  | 0, _, _ => rfl
  | fuel + 1, f, w => by
    have handled := r.auditHandler p f _ _ (audit p cs fuel)
    simp only [Program.audit, r.step_eq]
    cases Program.step p f w with
    | next f' w' => exact audit p cs fuel f' w'
    | done x => exact handled x
    | call c w' f' made =>
      simp only [step, program_image, r.checkEntry, audit p cs fuel c w', r.run]
      rw [← r.orElse, ← r.orElse]
      congr 2; funext _; congr 1; funext _
      cases hx : Program.run p fuel c w' <;> try exact handled _
      rename_i v w''
      simp only [res]
      rw [show (made.map r.value).or (v.map r.value) = (made.or v).map r.value by cases made <;> rfl, r.push, audit p cs fuel]
    | all fs w' f' =>
      simp only [step, r.auditAll p cs f fuel _ _ (audit p cs fuel), r.runAll _ _ (r.run p fuel)]
      rw [← r.orElse]
      congr 1; funext _
      cases hx : Program.runAll (Program.run p fuel) fs w' <;> try exact handled _
      simp only [res]
      rw [r.push, audit p cs fuel]

end Renaming

/-- `CallsHold` about a program that is decoded already. -/
def Contract.CallsKept (c : Contract) (checks : Calls) (p : Program) : Prop :=
  ∀ args w, Admits c p.image args w → ∃ f fuel, enter p p.image.entry args = some f ∧
    run p fuel f w ≠ .outOfFuel ∧ run p fuel f w ≠ .stuck ∧ audit p checks fuel f w = none

namespace Renaming
variable (r : Renaming)

theorem callsKept {c : Contract} {cs : Calls} {p : Program} (h : (r.contract c).CallsKept (r.calls cs) (r.program p)) : c.CallsKept cs p := by
  intro args w ⟨hw, ha, ht, hr⟩
  have read := r.contract_read c p.image ⟨args, w.heap, w.heap, none, w.texts⟩
  obtain ⟨g, fuel, hg, h1, h2, h3⟩ := h (args.map r.value) (r.world w) ⟨r.world_ok hw, r.args_ok ha, fun hs => r.head (ht (by rwa [← r.entry_static])), by
    show Selvage.Holds ((r.contract c).read (r.image p.image) (r.view ⟨args, w.heap, w.heap, none, w.texts⟩)) none c.requires
    rw [read]; exact hr⟩
  have hg : Program.enter (r.program p) (r.to p.image.entry) (args.map r.value) = some g := hg
  rw [r.enter] at hg
  obtain ⟨f, hf, rfl⟩ := Option.map_eq_some_iff.mp hg
  rw [r.run] at h1 h2
  rw [r.audit] at h3
  exact ⟨f, fuel, hf, fun e => h1 (by rw [e]; rfl), fun e => h2 (by rw [e]; rfl), Option.map_eq_none_iff.mp h3⟩

end Renaming
/-! ## A renaming from a table -/

/-- What the model computes with: no renaming touches it. -/
def fixed (t : Nat) : Bool := t == 0 || t / 0x1000000 == 0x79

def swap (a b t : Nat) : Nat := bif Nat.beq t a then b else bif Nat.beq t b then a else t

theorem swap_eq (a b t : Nat) : swap a b t = if t = a then b else if t = b then a else t := by
  unfold swap
  by_cases h : t = a
  · subst h; simp
  · by_cases h' : t = b
    · subst h'; simp [h]
    · have e : Nat.beq t a = false := Bool.eq_false_iff.mpr fun x => h (Nat.eq_of_beq_eq_true x)
      have e' : Nat.beq t b = false := Bool.eq_false_iff.mpr fun x => h' (Nat.eq_of_beq_eq_true x)
      simp [e, e', h, h']

theorem swap_swap (a b t : Nat) : swap a b (swap a b t) = t := by simp only [swap_eq]; repeat' split <;> simp_all

theorem swap_fixed {a b t : Nat} (ha : fixed a = false) (hb : fixed b = false) (h : fixed t = true) : swap a b t = t := by
  rw [swap_eq]; repeat' split
  · subst_vars; simp_all
  · subst_vars; simp_all
  · rfl

theorem swap_free {a b t : Nat} (ha : fixed a = false) (hb : fixed b = false) (h : fixed t = false) : fixed (swap a b t) = false := by
  rw [swap_eq]; repeat' split
  · exact hb
  · exact ha
  · exact h

theorem entryOf_free {t : Nat} (h : fixed t = false) : entryOf t = none := by
  unfold entryOf fixed at *
  simp at h
  split
  · omega
  · rfl

/-- One exchange after the other. -/
def swaps : List (Nat × Nat) → Nat → Nat
  | [], t => t
  | (a, b) :: l, t => swaps l (swap a b t)

def unswaps : List (Nat × Nat) → Nat → Nat
  | [], t => t
  | (a, b) :: l, t => swap a b (unswaps l t)

theorem unswaps_swaps (l : List (Nat × Nat)) : ∀ t, unswaps l (swaps l t) = t := by
  induction l with
  | nil => intro _; rfl
  | cons e l ih => intro t; simp only [swaps, unswaps, ih, swap_swap]

theorem swaps_unswaps (l : List (Nat × Nat)) : ∀ t, swaps l (unswaps l t) = t := by
  induction l with
  | nil => intro _; rfl
  | cons e l ih => intro t; simp only [swaps, unswaps, swap_swap, ih]

def free (l : List (Nat × Nat)) : Bool := l.all fun e => !fixed e.1 && !fixed e.2

theorem swaps_keep {l : List (Nat × Nat)} (h : free l = true) : ∀ t, (fixed t = true → swaps l t = t) ∧ (fixed t = false → fixed (swaps l t) = false) := by
  induction l with
  | nil => intro t; exact ⟨fun _ => rfl, id⟩
  | cons e l ih =>
    intro t
    simp only [free, List.all_cons, Bool.and_eq_true, Bool.not_eq_true'] at h
    refine ⟨fun ht => ?_, fun ht => ?_⟩
    · simp only [swaps, swap_fixed h.1.1 h.1.2 ht]; exact (ih h.2 t).1 ht
    · exact (ih h.2 _).2 (swap_free h.1.1 h.1.2 ht)

/-- The tokens after these exchanges, for a program whose methods have the bytes of `other`. It is a permutation whatever the list says: a list that does not take the one program
    to the other fails in `binds`. -/
def Renaming.of (l : List (Nat × Nat)) (other : Image) (h : free l = true) : Renaming where
  to := swaps l
  back := unswaps l
  back_to := unswaps_swaps l
  to_back := swaps_unswaps l
  zero := (swaps_keep h 0).1 rfl
  length := (swaps_keep h _).1 rfl
  entry t := by
    cases ht : fixed t with
    | true => rw [(swaps_keep h t).1 ht]
    | false => rw [entryOf_free ht, entryOf_free ((swaps_keep h t).2 ht)]
  raw t := match other.method t with
    | some m => (m.localsToken, m.body)
    | none => (0, [])

/-! ## From the program with other tokens to the bytes of the DLL -/

/-- Whether the bytes decode within the profile to valid code of the types of the contract, and to the other program under the renaming. -/
def binds (r : Renaming) (c : Contract) (body other : Image) : Bool :=
  match load body, load other with
  | some p, some q => p.valid && (body.method body.entry).any (fun m => m.params == c.params && m.returns == c.returns) && decide (r.program p = q)
  | _, _ => false

theorem binds_load {r : Renaming} {c : Contract} {body other : Image} (h : binds r c body other = true) :
    ∃ p, load body = some p ∧ p.valid = true ∧ (body.method body.entry).any (fun m => m.params == c.params && m.returns == c.returns) = true ∧ load other = some (r.program p) := by
  unfold binds at h
  split at h
  · rename_i p q hp hq
    simp only [Bool.and_eq_true, decide_eq_true_eq] at h
    exact ⟨p, hp, h.1.1, h.1.2, by rw [hq, h.2]⟩
  · cases h

theorem Contract.Throwing.bind {r : Renaming} {c c' : Contract} {asked : Asked} {body other : Image} (hc : r.contract c = c') (h : binds r c body other = true)
    (ho : c'.Throwing asked other) : c.Throwing asked body := by
  subst hc
  obtain ⟨p, hp, hv, hs, hq⟩ := binds_load h
  obtain ⟨q, hl, _, _, hh⟩ := ho
  rw [hq] at hl; cases hl
  exact ⟨p, hp, hv, hs, r.holdsT hh⟩

theorem Contract.Obligation.bind {r : Renaming} {c c' : Contract} {body other : Image} (hc : r.contract c = c') (h : binds r c body other = true)
    (ho : c'.Obligation other) : c.Obligation body := by
  subst hc
  obtain ⟨p, hp, hv, hs, hq⟩ := binds_load h
  obtain ⟨q, hl, _, _, hh⟩ := ho
  rw [hq] at hl; cases hl
  exact ⟨p, hp, hv, hs, r.holds hh⟩

theorem Contract.CallsHold.bind {r : Renaming} {c c' : Contract} {cs cs' : Calls} {body other : Image} (hc : r.contract c = c') (hs : r.calls cs = cs') (h : binds r c body other = true)
    (ho : c'.CallsHold cs' other) : c.CallsHold cs body := by
  subst hc hs
  obtain ⟨p, hp, _, _, hq⟩ := binds_load h
  obtain ⟨q, hl, hh⟩ := ho
  rw [hq] at hl; cases hl
  have hb := load_image hp
  have hi : (r.program p).image = other := load_image hq
  refine ⟨p, hp, ?_⟩
  rw [← hb]
  refine r.callsKept (p := p) ?_
  intro args w ha
  rw [hi] at ha ⊢
  exact hh args w ha

theorem Contract.ObligationWithCalls.bind {r : Renaming} {c c' : Contract} {cs cs' : Calls} {body other : Image} (hc : r.contract c = c') (hs : r.calls cs = cs')
    (h : binds r c body other = true) (ho : c'.ObligationWithCalls cs' other) : c.ObligationWithCalls cs body := ⟨ho.1.bind hc h, ho.2.bind hc hs h⟩

theorem Contract.ThrowingWithCalls.bind {r : Renaming} {c c' : Contract} {asked : Asked} {cs cs' : Calls} {body other : Image} (hc : r.contract c = c') (hs : r.calls cs = cs')
    (h : binds r c body other = true) (ho : c'.ThrowingWithCalls asked cs' other) : c.ThrowingWithCalls asked cs body := ⟨ho.1.bind hc h, ho.2.bind hc hs h⟩

end Selvage.Program
