import Selvage.Program.Free

/-! Methods that read while other threads write (ADR-47). -/
namespace Selvage.Program

/-! ## A run in which the memory changes between the instructions -/

/-- One world for every instruction of a run, by its place in the run: `false` for every instruction the frame went on after, `true` for a call it lies in.
    No two instructions of a run have the same place, so this can say any sequence of worlds. -/
abbrev Moments := List Bool → World

def Moments.on (ws : Moments) : Moments := fun q => ws (false :: q)
def Moments.within (ws : Moments) : Moments := fun q => ws (true :: q)

/-- Runs a frame like `run`, but each instruction finds the world of its own moment. What the program itself writes is not carried on, so this says something only
    about programs that write nothing. -/
def runShared (p : Program) : Nat → Moments → Frame → Res
  | 0, _, _ => .outOfFuel
  | fuel + 1, ws, f => match step p f (ws []) with
    | .next f' _ => runShared p fuel ws.on f'
    | .call callee _ resume made => match runShared p fuel ws.within callee with
      | .returned v _ => runShared p fuel ws.on (resume.push (made.or v))
      | r => f.handle p (fun g _ => runShared p fuel ws.on g) r
    | .all _ _ _ => .stuck
    | .done r => f.handle p (fun g _ => runShared p fuel ws.on g) r

/-- What no thread changes about an object: its class, and the length of an array. The number of entries of a list can change. -/
def Obj.sameShape : Obj → Obj → Prop
  | .inst exact types _, .inst exact' types' _ => exact = exact' ∧ types = types'
  | .items l elem xs, .items l' elem' ys => l = l' ∧ elem = elem' ∧ (l = false → xs.length = ys.length)
  | o, o' => o = o'

/-- The two worlds have the same value in the field, for every object and for the class. -/
def SameField (t : Nat) (u w : World) : Prop :=
  u.statics t = w.statics t ∧ ∀ (a : Nat) (e : Option Nat) (ts : List Nat) (g : Nat → Value) (e' : Option Nat) (ts' : List Nat) (g' : Nat → Value), u.heap[a]? = some (.inst e ts g) → w.heap[a]? = some (.inst e' ts' g') → g t = g' t

/-- Whether `this` of the rule is the address of a value of this struct. It can lie in an object, where other threads reach it. -/
def Image.byAddress (i : Image) (cls : Nat) : Bool := (i.method i.entry).any fun m => !m.isStatic && m.owner == cls

/-- The fields that no thread changes: those of a value of which every variable has its own copy (a struct or a `Nullable`), those of a string, and a static field that
    always holds the same object. -/
def Image.steady (i : Image) (t : Nat) : Bool :=
  (i.field t).any (fun f => (i.structs.contains f.owner && !i.byAddress f.owner) || i.optionals.contains f.owner || i.text == some f.owner) ||
    match assoc i.statics t with
    | some (.instance _) | some (.emptyArray _) => true
    | _ => false

/-- Two moments of one memory. An object that another thread makes later is there from the start, with any values in its fields. -/
structure World.SameShape (i : Image) (u w : World) : Prop where
  size : u.heap.length = w.heap.length
  objects : ∀ (a : Nat) (o o' : Obj), u.heap[a]? = some o → w.heap[a]? = some o' → o.sameShape o'
  texts : u.texts = w.texts
  steady : ∀ t, i.steady t = true → SameField t u w

/-- One state of the memory in which every field has the value of the moment `pick` names for it, or else that of the first instruction. -/
def mix (ws : Moments) (pick : Nat → Option (List Bool)) : World where
  heap := (ws []).heap.mapIdx fun a o => match o with
    | .inst exact types values => .inst exact types fun t => match pick t with
      | some q => match (ws q).heap[a]? with
        | some (.inst _ _ values') => values' t
        | _ => values t
      | none => values t
    | o => o
  statics := fun t => match pick t with
    | some q => (ws q).statics t
    | none => (ws []).statics t
  texts := (ws []).texts

/-- Whatever other threads write while the method runs, it does exactly what it does alone in one state of the memory: a state in which each field has a value
    that it had while the method ran. The method itself writes nothing. So a rule that holds for every state needs no assumption about other threads (A14). -/
def Independent (body : Image) : Prop :=
  ∃ p, load body = some p ∧ ∀ args f, enter p p.image.entry args = some f → ∀ ws : Moments, (∀ q, (ws []).SameShape p.image (ws q)) → (∀ q, (ws q).Ok p.image) →
    ∃ pick, (mix ws pick).Ok p.image ∧ (ws []).SameShape p.image (mix ws pick) ∧
      ∀ fuel, run p fuel f (mix ws pick) = (runShared p fuel ws f).within (mix ws pick)

/-! ## The mixture is a state of the memory -/

theorem Obj.sameShape.refl (o : Obj) : o.sameShape o := by cases o <;> simp [Obj.sameShape]

theorem mix_at (ws : Moments) (pick : Nat → Option (List Bool)) (a : Nat) : (mix ws pick).heap[a]? = ((ws []).heap[a]?).map fun o => match o with
    | .inst exact types values => .inst exact types fun t => match pick t with
      | some q => match (ws q).heap[a]? with
        | some (.inst _ _ values') => values' t
        | _ => values t
      | none => values t
    | o => o := by simp [mix, List.getElem?_mapIdx]

theorem mix_shape {i : Image} {ws : Moments} (hs : ∀ q, (ws []).SameShape i (ws q)) (pick : Nat → Option (List Bool)) : (ws []).SameShape i (mix ws pick) where
  size := by simp [mix]
  objects := by
    intro a o o' h h'
    rw [mix_at, h] at h'
    cases h'
    cases o <;> simp [Obj.sameShape]
  texts := rfl
  steady := by
    intro t ht
    constructor
    · simp only [mix]
      split
      · rename_i q _; exact ((hs q).steady t ht).1
      · rfl
    · intro a e ts g e' ts' g' h h'
      rw [mix_at, h] at h'
      cases h'
      dsimp only
      split
      · rename_i q _
        split
        · rename_i h'; exact ((hs q).steady t ht).2 a _ _ _ _ _ _ h h'
        · rfl
      · rfl

theorem Conforms.shape {i : Image} {cls : Option Nat} {o o' : Obj} (h : o.sameShape o') (hc : Conforms i cls o) : Conforms i cls o' := by
  unfold Conforms at *
  split
  · trivial
  · rename_i c hcls
    rw [hcls] at hc
    obtain ⟨exact, types, fields, rfl, h1, h2⟩ := hc
    cases o' <;> simp only [Obj.sameShape, reduceCtorEq] at h
    obtain ⟨rfl, rfl⟩ := h
    exact ⟨_, _, _, rfl, h1, h2⟩

theorem World.SameShape.at {i : Image} {u w : World} (h : u.SameShape i w) {a : Nat} {o : Obj} (ho : u.heap[a]? = some o) : ∃ o', w.heap[a]? = some o' ∧ o.sameShape o' := by
  have hl : a < w.heap.length := by rw [← h.size]; exact (List.getElem?_eq_some_iff.mp ho).1
  exact ⟨_, List.getElem?_eq_getElem hl, h.objects a _ _ ho (List.getElem?_eq_getElem hl)⟩

theorem Refers.shape {i : Image} {u w : World} (h : u.SameShape i w) {cls r : Option Nat} (hr : Refers i u.heap cls r) : Refers i w.heap cls r := by
  intro a ha
  obtain ⟨o, ho, hc⟩ := hr a ha
  obtain ⟨o', ho', hs⟩ := h.at ho
  exact ⟨o', ho', hc.shape hs⟩

theorem HasKind.shape {i : Image} {u w : World} (h : u.SameShape i w) {k : Kind} {v : Value} (hk : HasKind i u.heap k v) : HasKind i w.heap k v := by
  cases k <;> try exact hk
  case ref cls => obtain ⟨r, rfl, hr⟩ := hk; exact ⟨r, rfl, hr.shape h⟩
  case items list elem =>
    obtain ⟨r, rfl, hr⟩ := hk
    refine ⟨r, rfl, fun a ha => ?_⟩
    obtain ⟨items, hi⟩ := hr a ha
    obtain ⟨o', ho', hs⟩ := h.at hi
    cases o' <;> simp only [Obj.sameShape, reduceCtorEq] at hs
    obtain ⟨rfl, rfl, _⟩ := hs
    exact ⟨_, ho'⟩

theorem ArgsOk.shape {i : Image} {u w : World} (h : u.SameShape i w) {ks : List Kind} {vs : List Value} (ha : ArgsOk i u.heap ks vs) : ArgsOk i w.heap ks vs := by
  induction ha with
  | nil => exact .nil
  | cons hk _ ih => exact .cons (hk.shape h) ih

theorem Static.Ok.shape {i : Image} {u w : World} (h : u.SameShape i w) {s : Static} {v : Value} (hs : s.Ok i u.heap v) : s.Ok i w.heap v := by
  cases s with
  | cache m bound =>
    obtain ⟨r, rfl, hr⟩ := hs
    refine ⟨r, rfl, fun a ha => ?_⟩
    obtain ⟨t, ht, hb, hf⟩ := hr a ha
    obtain ⟨o', ho', hs'⟩ := h.at ht
    simp only [Obj.sameShape] at hs'
    subst hs'
    exact ⟨t, ho', hb, hf.shape h⟩
  | «instance» cls => obtain ⟨a, rfl, hr⟩ := hs; exact ⟨a, rfl, hr.shape h⟩
  | emptyArray elem =>
    obtain ⟨a, rfl, ha⟩ := hs
    obtain ⟨o', ho', hs'⟩ := h.at ha
    cases o' <;> simp only [Obj.sameShape, reduceCtorEq] at hs'
    obtain ⟨rfl, rfl, hl⟩ := hs'
    rename_i ys
    have : ys = [] := List.eq_nil_of_length_eq_zero (by simpa using (hl trivial).symm)
    subst this
    exact ⟨a, rfl, ho'⟩

theorem World.SameShape.symm {i : Image} {u w : World} (h : u.SameShape i w) : w.SameShape i u where
  size := h.size.symm
  texts := h.texts.symm
  steady := fun t ht => ⟨(h.steady t ht).1.symm, fun a _ _ _ _ _ _ h1 h2 => ((h.steady t ht).2 a _ _ _ _ _ _ h2 h1).symm⟩
  objects := by
    intro a o o' ho ho'
    have := h.objects a _ _ ho' ho
    cases o <;> cases o' <;> simp_all [Obj.sameShape]

theorem World.SameShape.trans {i : Image} {u v w : World} (h : u.SameShape i v) (h' : v.SameShape i w) : u.SameShape i w where
  size := h.size.trans h'.size
  texts := h.texts.trans h'.texts
  steady := by
    intro t ht
    refine ⟨(h.steady t ht).1.trans (h'.steady t ht).1, fun a e ts g e' ts' g' h1 h2 => ?_⟩
    obtain ⟨o, ho, hs⟩ := h.at h1
    cases o <;> simp only [Obj.sameShape, reduceCtorEq] at hs
    exact ((h.steady t ht).2 a _ _ _ _ _ _ h1 ho).trans ((h'.steady t ht).2 a _ _ _ _ _ _ ho h2)
  objects := by
    intro a o o'' ho ho''
    obtain ⟨o', ho', h1⟩ := h.at ho
    have h2 := h'.objects a _ _ ho' ho''
    cases o <;> cases o' <;> cases o'' <;> simp_all [Obj.sameShape]

theorem mix_ok {i : Image} {ws : Moments} (pick : Nat → Option (List Bool)) (hs : ∀ q, (ws []).SameShape i (ws q)) (hok : ∀ q, (ws q).Ok i) : (mix ws pick).Ok i where
  fields := by
    intro a exact types values h f hf
    rw [mix_at] at h
    cases ho : (ws []).heap[a]? with
    | none => rw [ho] at h; cases h
    | some o =>
      rw [ho] at h
      cases o <;> simp only [Option.map_some, Option.some.injEq, reduceCtorEq, Obj.inst.injEq] at h
      obtain ⟨rfl, rfl, rfl⟩ := h
      have base := ((hok []).fields a _ _ _ ho f hf).shape (mix_shape hs pick)
      dsimp only
      split
      · rename_i q _
        split
        · rename_i ho'
          exact ((hok q).fields a _ _ _ ho' f hf).shape ((hs q).symm.trans (mix_shape hs pick))
        · exact base
      · exact base
  arrays := by
    intro a list elem items h
    rw [mix_at] at h
    cases ho : (ws []).heap[a]? with
    | none => rw [ho] at h; cases h
    | some o =>
      rw [ho] at h
      cases o <;> simp only [Option.map_some, Option.some.injEq, reduceCtorEq, Obj.items.injEq] at h
      obtain ⟨rfl, rfl, rfl⟩ := h
      have := (hok []).arrays a _ _ _ ho
      exact ⟨this.1, fun v hv => (this.2 v hv).shape (mix_shape hs pick)⟩
  statics := by
    intro t s hst
    simp only [mix]
    split
    · rename_i q _
      exact ((hok q).statics t s hst).shape ((hs q).symm.trans (mix_shape hs pick))
    · exact ((hok []).statics t s hst).shape (mix_shape hs pick)

/-! ## Programs that name no field twice -/

/-- Whether the value of the field is read in one step (A40): it fits into a register. A struct, a `Nullable` and a `BigInteger` can be half of one value and half of another. -/
def Image.inOneStep (i : Image) (t : Nat) : Bool :=
  (i.field t).any (fun f => match f.kind with
    | .bool | .int32 | .int64 | .num _ | .single | .double | .items _ _ | .ref none => true
    | .ref (some c) => !(i.structs.contains c || i.optionals.contains c)
    | _ => false) || (assoc i.statics t).isSome

/-- The fields an instruction reads, with those of the method it calls. `none` for an instruction the criterion does not know: one that writes, makes an object,
    or reads an entry of an array or a list, and one of an exception handler. -/
def Instr.reads (p : Program) (callees : List (Nat × List Nat)) : Instr → Option (List Nat)
  | .ldfld t | .ldsfld t => if p.image.steady t then some [] else if p.image.inOneStep t then some [t] else none
  | .call t => match p.image.method t with
    | some _ => assoc callees t
    | none => match assoc p.image.externals t with
      | some e => if e.isFree then some [] else none
      | none => none
  | .callvirt t => match p.image.method t with
    | some m => if m.isVirtual then none else assoc callees m.token
    | none => none
  | .isinst _ | .castclass _ | .ldlen | .noValue | .target | .nothing | .dropTarget => some []
  | .leave _ | .endfinally | .rethrow | .endfilter | .caughtIs _ => none
  | i => if i.isFree then some [] else none

/-- Where the frame can go on after the instruction. -/
def Instr.nexts (next : Nat) : Instr → List Nat
  | .core .ret | .throw | .throwNew _ => []
  | .core (.br t) => [t]
  | i => next :: i.targets

/-- Whether the instruction reads its fields itself, and not the method it calls. -/
def Instr.isRead : Instr → Bool
  | .ldfld _ | .ldsfld _ => true
  | _ => false

theorem read_same {p : Program} {t : Nat} {own : List Nat} {u w : World} (hs : u.SameShape p.image w)
    (hi : (if p.image.steady t then some [] else if p.image.inOneStep t then some [t] else none) = some own) (ha : ∀ t ∈ own, SameField t u w) : SameField t u w := by
  split at hi
  · rename_i h; exact hs.steady t h
  · split at hi
    · cases hi; exact ha t (.head _)
    · cases hi

def Step.goes (p : Program) (callees : List (Nat × List Nat)) (f : Frame) (i : Instr) (n : Nat) (own : List Nat) : Step → Prop
  | .next f' _ => f'.code = f.code ∧ f'.pc ∈ i.nexts n
  | .call c _ r made => i.isRead = false ∧ made = none ∧ r.code = f.code ∧ r.pc ∈ i.nexts n ∧ ∃ t args, enter p t args = some c ∧ assoc callees t = some own
  | .all _ _ _ => False
  | .done _ => True

theorem exec_reads {p : Program} {callees : List (Nat × List Nat)} {f : Frame} {i : Instr} {n : Nat} {own : List Nat} (hi : i.reads p callees = some own)
    {u w : World} (hs : u.SameShape p.image w) (ha : i.isRead = true → ∀ t ∈ own, SameField t u w) :
    exec p f w n i = (exec p f u n i).within w ∧ (exec p f u n i).goes p callees f i n own := by
  cases i
  case ldfld t =>
    have same := read_same hs hi (ha rfl)
    simp only [exec]
    split
    · exact ⟨rfl, trivial⟩
    · rename_i a s hst
      have : p.image.load w.heap a t = p.image.load u.heap a t := by
        unfold Image.load
        cases ho : u.heap[a]? with
        | none =>
          have : w.heap[a]? = none := by rw [List.getElem?_eq_none_iff] at ho ⊢; rw [← hs.size]; exact ho
          rw [this]
        | some o =>
          obtain ⟨o', ho', hsh⟩ := hs.at ho
          rw [ho']
          cases o <;> cases o' <;> simp only [Obj.sameShape, reduceCtorEq] at hsh <;> try (cases p.image.field t <;> rfl)
          obtain ⟨rfl, rfl⟩ := hsh
          have same := same.2 a _ _ _ _ _ _ ho ho'
          cases p.image.field t <;> simp [same]
      rw [this]
      split
      · exact ⟨rfl, rfl, by simp [Instr.nexts]⟩
      · exact ⟨rfl, trivial⟩
    · exact ⟨rfl, trivial⟩
  case ldsfld t =>
    have same := read_same hs hi (ha rfl)
    simp only [exec]
    split
    · rw [same.1]; exact ⟨rfl, rfl, by simp [Instr.nexts]⟩
    · exact ⟨rfl, trivial⟩
  case call t =>
    simp only [Instr.reads] at hi
    simp only [exec]
    split
    · rename_i m hm
      rw [hm] at hi
      split
      · split
        · rename_i he; exact ⟨rfl, rfl, rfl, rfl, by simp [Instr.nexts], _, _, he, hi⟩
        · exact ⟨rfl, trivial⟩
      · exact ⟨rfl, trivial⟩
    · rename_i hm
      rw [hm] at hi
      cases he : assoc p.image.externals t with
      | none => exact ⟨rfl, trivial⟩
      | some e =>
        rw [he] at hi
        cases e
        case character index =>
          cases index with
          | zero => simp only [Texts.at]; (repeat' split) <;> first | exact ⟨rfl, rfl, by simp [Instr.nexts]⟩ | exact ⟨rfl, trivial⟩ | simp_all
          | succ => cases hi
        all_goals
          simp only [External.isFree, Bool.false_eq_true, ite_false, reduceCtorEq] at hi <;>
            (repeat' split) <;> first | exact ⟨rfl, rfl, by simp [Instr.nexts]⟩ | exact ⟨rfl, trivial⟩ | simp_all
  case callvirt t =>
    simp only [Instr.reads] at hi
    simp only [exec]
    split
    · rename_i m hm
      rw [hm] at hi
      dsimp only at hi
      split at hi
      · cases hi
      rename_i hv
      split
      · exact ⟨rfl, trivial⟩
      · simp only [Image.dispatch, hv, Bool.false_eq_true, ite_false]
        split
        · rename_i he; exact ⟨rfl, rfl, rfl, rfl, by simp [Instr.nexts], _, _, he, hi⟩
        · exact ⟨rfl, trivial⟩
      · exact ⟨rfl, trivial⟩
    · rename_i hm; rw [hm] at hi; cases hi
  case isinst t =>
    simp only [exec]
    split
    · exact ⟨rfl, rfl, by simp [Instr.nexts]⟩
    · rename_i a s _ _
      cases ho : u.heap[a]? with
      | none =>
        have : w.heap[a]? = none := by rw [List.getElem?_eq_none_iff] at ho ⊢; rw [← hs.size]; exact ho
        rw [this]; exact ⟨rfl, trivial⟩
      | some o =>
        obtain ⟨o', ho', hsh⟩ := hs.at ho
        rw [ho']
        cases o <;> cases o' <;> simp only [Obj.sameShape, reduceCtorEq] at hsh <;> try exact ⟨rfl, trivial⟩
        · obtain ⟨rfl, rfl⟩ := hsh
          exact ⟨rfl, rfl, by simp [Instr.nexts]⟩
        · exact ⟨rfl, rfl, by simp [Instr.nexts]⟩
    · exact ⟨rfl, trivial⟩
  case castclass t =>
    simp only [exec]
    split
    · exact ⟨rfl, rfl, by simp [Instr.nexts]⟩
    · rename_i a s _ _
      cases ho : u.heap[a]? with
      | none =>
        have : w.heap[a]? = none := by rw [List.getElem?_eq_none_iff] at ho ⊢; rw [← hs.size]; exact ho
        rw [this]; exact ⟨rfl, trivial⟩
      | some o =>
        obtain ⟨o', ho', hsh⟩ := hs.at ho
        rw [ho']
        cases o <;> cases o' <;> simp only [Obj.sameShape, reduceCtorEq] at hsh <;> try exact ⟨rfl, trivial⟩
        obtain ⟨rfl, rfl⟩ := hsh
        dsimp only
        split
        · exact ⟨rfl, rfl, by simp [Instr.nexts]⟩
        · exact ⟨rfl, trivial⟩
    · exact ⟨rfl, trivial⟩
  case ldlen =>
    simp only [exec]
    split
    · exact ⟨rfl, trivial⟩
    · rename_i a s _
      cases ho : u.heap[a]? with
      | none =>
        have : w.heap[a]? = none := by rw [List.getElem?_eq_none_iff] at ho ⊢; rw [← hs.size]; exact ho
        rw [this]; exact ⟨rfl, trivial⟩
      | some o =>
        obtain ⟨o', ho', hsh⟩ := hs.at ho
        rw [ho']
        cases o <;> cases o' <;> simp only [Obj.sameShape, reduceCtorEq] at hsh <;> try exact ⟨rfl, trivial⟩
        obtain ⟨rfl, rfl, hl⟩ := hsh
        rename_i l _ _ _
        cases l
        · dsimp only; rw [hl rfl]; exact ⟨rfl, rfl, by simp [Instr.nexts]⟩
        · exact ⟨rfl, trivial⟩
    · exact ⟨rfl, trivial⟩
  all_goals try cases hi
  case switch ts =>
    simp only [exec]
    split
    · refine ⟨rfl, rfl, ?_⟩
      rename_i v _ _
      simp only [Instr.nexts, Instr.targets]
      cases h : ts[v.toNat]? with
      | none => exact .head _
      | some t => exact .tail _ (List.mem_of_getElem? h)
    · exact ⟨rfl, trivial⟩
  all_goals
    simp only [exec]
    repeat' split
    all_goals first | exact ⟨rfl, rfl, by simp_all [Instr.nexts, Instr.targets]⟩ | exact ⟨rfl, trivial⟩ | skip

/-- For the instructions of a code, the fields that are read from there to the end. An instruction is missing if a path from it reads one of them twice, jumps back, or comes to
    an instruction the criterion does not know. -/
def readsFrom (p : Program) (callees : List (Nat × List Nat)) : List (Nat × Instr × Nat) → List (Nat × List Nat)
  | [] => []
  | (o, i, n) :: rest =>
    let later := readsFrom p callees rest
    if later.any (·.1 == o) then [] else match i.reads p callees with
      | some own => if (i.nexts n).all fun t => (assoc later t).any fun after => own.all (!after.contains ·) then
          (o, own ++ (i.nexts n).flatMap fun t => (assoc later t).getD []) :: later
        else later
      | none => later

/-- What is claimed of a frame: there is one choice of moments for the fields of `reads`, and in every world with the values of these moments the frame does what it does
    while the memory changes. -/
def Seen (p : Program) (reads : List Nat) (f : Frame) : Prop :=
  ∀ (ws : Moments) (base : World), (∀ q, base.SameShape p.image (ws q)) →
    ∃ pick : Nat → Option (List Bool), (∀ t q, pick t = some q → t ∈ reads) ∧
      ∀ w, base.SameShape p.image w → (∀ t q, pick t = some q → SameField t (ws q) w) →
        ∀ fuel, run p fuel f w = (runShared p fuel ws f).within w

theorem Res.within_within (u w : World) (r : Res) : (r.within u).within w = r.within w := by cases r <;> rfl

theorem handle_plain {p : Program} {f : Frame} {go : Frame → World → Res} (h : f.code.regions = []) (r : Res) : f.handle p go r = r := by
  cases r <;> simp [Frame.handle, Code.land, Code.land.go, h, filterAt]

theorem Seen.next {p : Program} {f : Frame} {i : Instr} {n : Nat} {callees : List (Nat × List Nat)} {own after : List Nat}
    (hstep : ∀ w, step p f w = exec p f w n i) (hi : i.reads p callees = some own) (hregions : f.code.regions = [])
    (hcallee : ∀ t R, assoc callees t = some R → ∀ args c, enter p t args = some c → Seen p R c)
    (hnext : ∀ g : Frame, g.code = f.code → g.pc ∈ i.nexts n → ∃ R, (∀ t ∈ R, t ∈ after ∧ t ∉ own) ∧ Seen p R g) : Seen p (own ++ after) f := by
  intro ws base hbase
  have hx := fun (w : World) (hw : base.SameShape p.image w) => exec_reads (f := f) (n := n) hi ((hbase []).symm.trans hw)
  have hgoes := (exec_reads (f := f) (n := n) hi (World.SameShape.trans (hbase []).symm (hbase [])) (fun _ t _ => ⟨rfl, by
    intro a e ts g e' ts' g' h h'; rw [h] at h'; cases h'; rfl⟩)).2
  cases hs : exec p f (ws []) n i with
  | all cs w' r => rw [hs] at hgoes; exact hgoes.elim
  | done r =>
    refine ⟨fun t => if t ∈ own then some [] else none, ?_, ?_⟩
    · intro t q h; dsimp only at h; split at h
      · rename_i ht; exact List.mem_append_left _ ht
      · cases h
    · intro w hw ha fuel
      cases fuel with
      | zero => rfl
      | succ fuel =>
        have := (hx w hw (fun _ t ht => ha t [] (by simp [ht]))).1
        simp only [run, runShared, hstep, this, hs, Step.within, handle_plain hregions]
  | next f' w' =>
    rw [hs] at hgoes
    obtain ⟨R, hR, seen⟩ := hnext f' hgoes.1 hgoes.2
    obtain ⟨pick, h1, h2⟩ := seen ws.on base (fun q => hbase _)
    refine ⟨fun t => if t ∈ own then some [] else (pick t).map (false :: ·), ?_, ?_⟩
    · intro t q h; dsimp only at h; split at h
      · rename_i ht; exact List.mem_append_left _ ht
      · cases hp : pick t with
        | none => rw [hp] at h; cases h
        | some q' => exact List.mem_append_right _ (hR t (h1 t q' hp)).1
    · intro w hw ha fuel
      cases fuel with
      | zero => rfl
      | succ fuel =>
        have := (hx w hw (fun _ t ht => ha t [] (by simp [ht]))).1
        simp only [run, runShared, hstep, this, hs, Step.within]
        exact h2 w hw (fun t q hp => ha t (false :: q) (by simp [(hR t (h1 t q hp)).2, hp])) fuel
  | call c w' r made =>
    rw [hs] at hgoes
    obtain ⟨hread, rfl, hcode, hpc, t0, args, henter, hassoc⟩ := hgoes
    obtain ⟨pick, h1, h2⟩ := hcallee t0 own hassoc args c henter ws.within base (fun q => hbase _)
    -- The value the callee returns, if it does. Another number of steps gives no other one.
    have value : ∃ v : Option Value, ∀ w, base.SameShape p.image w → (∀ t q, pick t = some q → SameField t (ws.within q) w) →
        ∀ fuel v' u, runShared p fuel ws.within c = .returned v' u → v' = v := by
      by_cases h : ∃ fuel v u, runShared p fuel ws.within c = .returned v u
      · obtain ⟨m, v, u, hm⟩ := h
        refine ⟨v, fun w hw ha fuel v' u' h' => ?_⟩
        have e1 := h2 w hw ha m
        have e2 := h2 w hw ha fuel
        rw [hm] at e1; rw [h'] at e2
        have e3 := run_more e1 fuel
        have e4 := run_more e2 m
        rw [Nat.add_comm, e3] at e4
        cases e4; rfl
      · exact ⟨none, fun w hw ha fuel v' u' h' => absurd ⟨fuel, v', u', h'⟩ h⟩
    obtain ⟨v, value⟩ := value
    obtain ⟨R, hR, seen⟩ := hnext (r.push (none.or v)) (by cases v <;> exact hcode) (by cases v <;> exact hpc)
    obtain ⟨pick', h1', h2'⟩ := seen ws.on base (fun q => hbase _)
    refine ⟨fun t => if t ∈ own then (pick t).map (true :: ·) else (pick' t).map (false :: ·), ?_, ?_⟩
    · intro t q h; dsimp only at h; split at h
      · rename_i ht; exact List.mem_append_left _ ht
      · cases hp : pick' t with
        | none => rw [hp] at h; cases h
        | some q' => exact List.mem_append_right _ (hR t (h1' t q' hp)).1
    · intro w hw ha fuel
      cases fuel with
      | zero => rfl
      | succ fuel =>
        have hc : ∀ t q, pick t = some q → SameField t (ws.within q) w := fun t q hp => ha t (true :: q) (by simp [h1 t q hp, hp])
        have hr : ∀ t q, pick' t = some q → SameField t (ws.on q) w := fun t q hp => ha t (false :: q) (by simp [(hR t (h1' t q hp)).2, hp])
        have := (hx w hw (fun h => by rw [hread] at h; cases h)).1
        simp only [run, runShared, hstep, this, hs, Step.within, h2 w hw hc fuel]
        cases hres : runShared p fuel ws.within c with
        | returned v' u' =>
          have := value w hw hc fuel v' u' hres
          subst this
          exact h2' w hw hr fuel
        | _ => simp only [Res.within, handle_plain hregions]

theorem readsFrom_sound {p : Program} {callees : List (Nat × List Nat)} {code : Code} (hregions : code.regions = [])
    (hcallee : ∀ t R, assoc callees t = some R → ∀ args c, enter p t args = some c → Seen p R c) :
    ∀ {l : List (Nat × Instr × Nat)},
    (∀ pc R, assoc (readsFrom p callees l) pc = some R → fetch code.instrs pc = fetch l pc) →
    ∀ pc R, assoc (readsFrom p callees l) pc = some R → ∀ f : Frame, f.code = code → f.pc = pc → Seen p R f
  | [], _, pc, R, ht, _, _, _ => by cases ht
  | (o, i, n) :: rest, hfetch, pc, R, ht, f, hc, hpc => by
    simp only [readsFrom] at ht hfetch
    split at ht
    · cases ht
    rename_i hnew
    simp only [hnew, Bool.false_eq_true, ite_false] at hfetch
    have fresh : ∀ q R, assoc (readsFrom p callees rest) q = some R → o ≠ q := by
      intro q R hq he
      subst he
      exact hnew (List.any_eq_true.mpr ⟨_, assoc_mem hq, by simp⟩)
    have ih := readsFrom_sound hregions hcallee (l := rest) (fun q R hq => by
      have : fetch code.instrs q = fetch ((o, i, n) :: rest) q := by
        refine hfetch q R ?_
        split
        · split
          · simp only [assoc, fresh q R hq, ite_false]; exact hq
          · exact hq
        · exact hq
      rw [this]; simp only [fetch, fresh q R hq, ite_false])
    split at ht
    case h_2 => exact ih pc R ht f hc hpc
    rename_i own hi
    simp only [hi] at hfetch
    split at ht
    case isFalse => exact ih pc R ht f hc hpc
    rename_i hall
    simp only [hall, ite_true] at hfetch
    generalize readsFrom p callees rest = later at *
    simp only [assoc] at ht
    split at ht
    case isFalse => exact ih pc R ht f hc hpc
    rename_i he
    subst he
    cases ht
    have hf := hfetch o _ (by simp only [assoc, ite_true]; rfl)
    simp only [fetch, ite_true] at hf
    refine Seen.next (i := i) (n := n) (fun w => by simp only [step, hc, hpc, hf]) hi (by rw [hc]; exact hregions) hcallee ?_
    intro g hg hgpc
    rw [hc] at hg
    have := List.all_eq_true.mp hall _ hgpc
    cases hR' : assoc later g.pc with
    | none => rw [hR'] at this; cases this
    | some R' =>
    rw [hR'] at this
    have hd : (own.all fun t => !R'.contains t) = true := this
    refine ⟨R', fun t ht => ⟨List.mem_flatMap.mpr ⟨_, hgpc, by rw [hR']; exact ht⟩, fun hown => ?_⟩, ih _ R' hR' g hg rfl⟩
    have := List.all_eq_true.mp hd t hown
    simp [ht] at this

/-- The fields each of these methods reads, with those of the methods it calls. The order names every method behind the ones it calls. -/
def readsOf (p : Program) : List Nat → List (Nat × List Nat)
  | [] => []
  | t :: rest =>
    let callees := readsOf p rest
    match assoc p.codes t with
    | some code => match if code.regions.isEmpty then assoc (readsFrom p callees code.instrs) 0 else none with
      | some reads => (t, reads) :: callees
      | none => callees
    | none => callees

theorem enter_frame {p : Program} {t : Nat} {args : List Value} {f : Frame} (h : enter p t args = some f) : assoc p.codes t = some f.code ∧ f.pc = 0 := by
  unfold enter at h
  split at h
  · rename_i hc
    split at h
    · cases h; exact ⟨hc, rfl⟩
    · cases h
  · cases h

theorem readsOf_sound {p : Program} : ∀ {order : List Nat},
    ∀ t R, assoc (readsOf p order) t = some R → ∀ args f, enter p t args = some f → Seen p R f
  | [], t, R, ht, _, _, _ => by cases ht
  | u :: rest, t, R, ht, args, f, hf => by
    simp only [readsOf] at ht
    split at ht
    case h_2 => exact readsOf_sound t R ht args f hf
    rename_i code hcode
    split at ht
    case h_2 => exact readsOf_sound t R ht args f hf
    rename_i reads hreads
    split at hreads
    case isFalse => cases hreads
    rename_i hregions
    simp only [assoc] at ht
    split at ht
    case isFalse => exact readsOf_sound t R ht args f hf
    rename_i he
    subst he; cases ht
    obtain ⟨h1, h2⟩ := enter_frame hf
    rw [hcode] at h1; cases h1
    exact readsFrom_sound (List.isEmpty_iff.mp hregions) readsOf_sound (fun _ _ _ => rfl) 0 _ hreads f rfl h2

/-! ## Programs that read nothing -/

theorem runShared_free {p : Program} (hp : p.codes.all (·.2.isFree) = true) (hx : p.image.externals.all (·.2.isFree) = true) (u : World) : ∀ (fuel : Nat) {f : Frame} (ws : Moments),
    f.code.isFree = true → run p fuel f u = (runShared p fuel ws f).within u
  | 0, _, _, _ => rfl
  | fuel + 1, f, ws, hf => by
    have hstep : step p f u = (step p f (ws [])).within u ∧ (step p f (ws [])).isFree := by
      unfold step
      split
      · exact ⟨rfl, trivial⟩
      · rename_i i n h; exact exec_free hp hx hf (fetch_free hf h) n _ u
    have handled : ∀ r : Res, f.handle p (run p fuel) (r.within u) = (f.handle p (fun g _ => runShared p fuel ws.on g) r).within u := by
      intro r
      cases r with
      | threw e w' =>
        simp only [Res.within, Frame.handle]
        split
        · rename_i hl; exact runShared_free hp hx u fuel ws.on (land_free hf hl)
        · rfl
        · rfl
      | _ => rfl
    simp only [run, runShared, hstep.1]
    have hfree := hstep.2
    cases h : step p f (ws []) with
    | next f' w' => rw [h] at hfree; exact runShared_free hp hx u fuel ws.on hfree
    | all cs w' r => rw [h] at hfree; exact hfree.elim
    | done r => exact handled r
    | call c w' r m =>
      rw [h] at hfree
      simp only [Step.within]
      rw [runShared_free hp hx u fuel ws.within hfree.1]
      cases hr : runShared p fuel ws.within c with
      | returned v _ => exact runShared_free hp hx u fuel ws.on (by cases m <;> cases v <;> exact hfree.2)
      | threw e w1 => exact handled (.threw e w1)
      | stuck => rfl
      | outOfFuel => rfl

/-! ## The criterion -/

/-- Whether the program touches no object and no static field, or names no field twice on any path. `order` lists its methods, each before the ones it calls. -/
def independent (order : List Nat) (body : Image) : Bool := match load body with
  | some p => (p.codes.all (·.2.isFree) && p.image.externals.all (·.2.isFree)) || (assoc (readsOf p order) p.image.entry).isSome
  | none => false

theorem Independent.of_check {body : Image} (order : List Nat) (h : independent order body = true) : Independent body := by
  unfold independent at h
  split at h
  case h_2 => cases h
  rename_i p hp
  refine ⟨p, hp, fun args f hf ws hs hok => ?_⟩
  rw [Bool.or_eq_true, Bool.and_eq_true] at h
  rcases h with ⟨h1, h2⟩ | h
  · exact ⟨fun _ => none, mix_ok _ hs hok, mix_shape hs _, fun fuel => runShared_free h1 h2 _ fuel ws (enter_free h1 hf)⟩
  · obtain ⟨R, hR⟩ := Option.isSome_iff_exists.mp h
    obtain ⟨pick, _, h2⟩ := readsOf_sound _ R hR args f hf ws (ws []) hs
    refine ⟨pick, mix_ok _ hs hok, mix_shape hs _, h2 _ (mix_shape hs _) fun t q hq => ⟨by simp [mix, hq], ?_⟩⟩
    intro a e ts g e' ts' g' hg hg'
    rw [mix_at] at hg'
    obtain ⟨o, ho, _⟩ := (hs q).symm.at hg
    rw [ho] at hg'
    cases o <;> simp only [Option.map_some, Option.some.injEq, reduceCtorEq, Obj.inst.injEq] at hg'
    obtain ⟨_, _, rfl⟩ := hg'
    simp [hq, hg]

/-- What a rule says about a method that needs no assumption about other threads. However they change the memory, there is one state of it, in which every field has a value it had
    while the method ran: if the precondition holds there, the method returns, and the postcondition holds there. -/
theorem Independent.holds {c : Contract} {body : Image} (hi : Independent body) (hc : c.Obligation body) : ∃ p, load body = some p ∧
    ∀ args (ws : Moments), (∀ q, (ws []).SameShape p.image (ws q)) → (∀ q, (ws q).Ok p.image) → ArgsOk p.image (ws []).heap c.params args →
      ((p.image.method p.image.entry).any (!·.isStatic) = true → args.head? ≠ some (.ref none)) →
      ∃ pick, Selvage.Holds (c.read p.image ⟨args, (mix ws pick).heap, (mix ws pick).heap, none, (mix ws pick).texts⟩) none c.requires →
        ∃ frame fuel v u, enter p p.image.entry args = some frame ∧ runShared p fuel ws frame = .returned v u ∧
          Selvage.Holds (c.read p.image ⟨args, (mix ws pick).heap, (mix ws pick).heap, v, (mix ws pick).texts⟩) (resultVal c.returns v) c.ensures := by
  obtain ⟨p, hp, hi⟩ := hi
  obtain ⟨p', hp', _, _, hc⟩ := hc
  rw [hp] at hp'; cases hp'
  refine ⟨p, hp, fun args ws hs hok ha hthis => ?_⟩
  cases he : enter p p.image.entry args with
  | none =>
    refine ⟨fun _ => none, fun hreq => ?_⟩
    obtain ⟨frame, _, _, _, h, _⟩ := hc args _ (mix_ok _ hs hok) (ha.shape (mix_shape hs _)) hthis hreq
    rw [he] at h; cases h
  | some f =>
    obtain ⟨pick, h1, h2, h3⟩ := hi args f he ws hs hok
    refine ⟨pick, fun hreq => ?_⟩
    obtain ⟨frame, fuel, v, w', h, hrun, hpost⟩ := hc args _ h1 (ha.shape h2) hthis hreq
    rw [he] at h; cases h
    rw [h3 fuel] at hrun
    cases hr : runShared p fuel ws f with
    | returned v' u => rw [hr] at hrun; cases hrun; exact ⟨f, fuel, v, u, rfl, hr, hpost⟩
    | _ => rw [hr] at hrun; cases hrun

end Selvage.Program
