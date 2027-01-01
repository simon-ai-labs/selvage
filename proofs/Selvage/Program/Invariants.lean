import Selvage.Program.Outcomes

/-!
# Rules with exceptions and with loops (ADR-05)

`HoldsT` is what `Spec.Throws` says: where one of the conditions holds, the method ends in exactly this exception; where none
does, it returns and the postcondition holds. The conditions are read before the call. A condition without a value, and two
that hold together and name different exceptions, are a violation.

An `Invariant` is an aid of the proof and no part of the statement: whatever invariant, measure, offset or shape it has, `looping` proves
the rule about the method as it is. The invariant and that the measure is not negative are shown where the run first comes to the
head; from there, a run from any state with the invariant ends, or comes to the head again with the invariant and a smaller measure,
or comes to the head of a later loop. The induction over the measure gives that the loop ends.
-/

namespace Selvage.Program
open Selvage

/-! ## The conditions -/

/-- `head`: offset of the instruction with which every round starts. `observe` counts the arguments of the call first, then the
    arguments as they are at the head, then the local variables. -/
structure Invariant where
  head : Nat
  observe : List Observation
  invariant : Expr
  measure : Expr

/-- A number of the type. -/
def Kind.isNumber : Kind → Bool
  | .bool | .int32 | .int64 | .num _ | .big | .dec => true
  | _ => false

/-! ## The state at a head (issue 580)

A round starts at any state of a `HeadShape`: an argument, a local variable, a field or an entry of an object that the method has made is either a value that
is the same each time (the argument that was passed, null, the object itself), or any value of its type. The objects made before the loop are the same
ones in every round. That every arrival has the shape is shown in `meeting`, and with it that no object from before the call was changed there: nothing is
assumed about it. A shape is a guess of the proof as the invariant is, and no part of the statement. -/

/-- A slot at the head. -/
inductive Slot where
  /-- Any value of this type; a reference leads to an object from before the call, or is null. -/
  | any (kind : Kind)
  /-- Always this value. It speaks only about the arguments of the call and the heap before it. -/
  | is (value : SVal)
  deriving DecidableEq, Repr

/-- An object that the method has made before the loop. Its slots stand in the shape. -/
inductive Made where
  | inst (cls : Class) (fields : List Nat)
  | items (list : Bool) (elem : Kind) (length : Nat)
  /-- A list that does not have the same number of entries in each round (ADR-81). Its slots are the length and the first `front` entries; one behind the last says nothing. -/
  | grown (elem : Kind) (front : Nat)
  /-- One that never changes, such as a text or a delegate. -/
  | same (object : SObj)
  deriving DecidableEq, Repr

/-- `slots`: the arguments, the local variables and what is in the objects of `news`, in this order. -/
structure HeadShape where
  slots : List Slot
  news : List Made
  deriving Repr

/-- A loop of the proof: what the user wrote, and the shape. -/
structure Cut where
  loop : Invariant
  shape : HeadShape

def withShapes (loops : List Invariant) (shapes : List HeadShape) : List Cut := List.zipWith Cut.mk loops shapes

/-- A slot that is always the same takes the place of an unknown that nothing uses. -/
def Slot.kind : Slot → Kind
  | .any k => k
  | .is _ => .big

def HeadShape.kinds (s : HeadShape) : List Kind := s.slots.map Slot.kind

def fill : List Slot → List SVal → List SVal
  | .any _ :: ss, v :: vs => v :: fill ss vs
  | .is u :: ss, _ :: vs => u :: fill ss vs
  | _, _ => []

def SVal.isJunk : SVal → Bool
  | .junk _ => true
  | _ => false

/-- The arguments of the call, the slots, and what the types of the unknowns say. What kind of value a slot holds can be seen. -/
def HeadShape.state (c : Contract) (s : HeadShape) : Option (List SVal × List SVal × Term) :=
  match start (c.params ++ s.kinds) 0 with
  | some (all, known) => if (fill s.slots (all.drop c.params.length)).any (·.isJunk) = true then none else some (all.take c.params.length, fill s.slots (all.drop c.params.length), known)
  | none => none

/-- It means the same in every round: it names only the first `n` arguments, and no position of a comparison. -/
def Loc.early (n : Nat) : Loc → Bool
  | .arg i => Nat.blt i n
  | .field l _ | .len l | .over l _ | .rest l _ | .cut l _ => l.early n
  | .entry a b | .plus a b | .minus a b => a.early n && b.early n
  | .static _ | .target _ | .lit _ => true
  | .item _ => false
def Term.early (n : Nat) : Term → Bool
  | .lit _ | .tt | .ff => true
  | .arg i => Nat.blt i n
  | .field l _ | .addr l | .len l => l.early n
  | .entry l p => l.early n && p.early n
  | .wrap32 a | .wrap64 a | .uns32 a | .uns64 a | .flag a | .not a | .div a _ | .mod a _ => a.early n
  | .add a b | .sub a b | .mul a b | .eq a b | .lt a b | .le a b | .and a b | .or a b => a.early n && b.early n
  | _ => false
def SVal.early (n : Nat) : SVal → Bool
  | .i32 t | .i64 t | .size t | .big t => t.early n
  | .null | .new _ | .code _ | .single _ | .double _ | .place _ => true
  | .loc l => l.early n
  | .built a b => a.early n && b.early n
  | .junk _ => false
def SObj.early (n : Nat) : SObj → Bool
  | .inst _ fields => fields.all (·.2.early n)
  | .delegate t _ | .comparer t _ => t.early n
  | .items _ _ vs => vs.all (·.early n)
  | .grown .. => false

/-- Under which condition the value is one of this type that every round can start with: no reference to an object made by the method. -/
def kindTerm (i : Image) (params : List Kind) (k : Kind) (v : SVal) : Option Term :=
  if k.isNumber then acceptTerm k v else match k, v with
    | .ref _, .null | .items _ _, .null => some .tt
    | .ref c, .loc l =>
      if c = none ∨ locClass i params l = c then some .tt else match c.bind i.cls, (locClass i params l).bind i.cls with
        | some d, some e => if !d.isSealed && d.bases.all e.bases.contains then some .tt else none
        | _, _ => none
    | .items b e, .loc l => if locItems i params l = some (b, e) then some .tt else none
    | _, _ => none

def fitAll (i : Image) (params : List Kind) (n : Nat) : List Slot → List SVal → Option Term
  | [], [] => some .tt
  | .any k :: ss, v :: vs => match kindTerm i params k v, fitAll i params n ss vs with
    | some p, some q => some (p.mkAnd q)
    | _, _ => none
  | .is u :: ss, v :: vs => if u = v ∧ u.early n = true then fitAll i params n ss vs else none
  | _, _ => none

def Made.size : Made → Nat
  | .inst _ fs => fs.length
  | .items _ _ n => n
  | .grown _ n => n + 1
  | .same _ => 0
def Made.build : Made → List SVal → SObj
  | .inst c fs, vs => .inst c (fs.zip vs)
  | .items l k _, vs => .items l k vs
  | .grown k _, .big t :: vs => .grown k t vs
  | .grown k _, _ => .grown k (.lit 0) []
  | .same o, _ => o

/-- What is in the fields; one that the constructor left alone has the zero of its type. -/
def fieldsOf (i : Image) (fields : List (Nat × SVal)) : List Nat → Option (List SVal)
  | [] => some []
  | f :: fs => match (match assoc fields f with | some v => some v | none => (i.field f).map (szero ·.kind)), fieldsOf i fields fs with
    | some v, some vs => some (v :: vs)
    | _, _ => none

/-- What is in the object, if it is the one of the shape. -/
def Made.slots (i : Image) (n : Nat) : Made → SObj → Option (List SVal)
  | .inst c fs, .inst c' fields => if c = c' ∧ fields.all (fs.contains ·.1) = true then fieldsOf i fields fs else none
  | .items l k n, .items l' k' vs => if (l = l' ∧ k = k') ∧ vs.length = n then some vs else none
  | .grown k n, .items true k' vs => if k = k' then some (.big (.lit vs.length) :: (List.range n).map fun j => (vs[j]?).getD (szero k)) else none
  | .grown k n, .grown k' length front => if k = k' ∧ n ≤ front.length then some (.big length :: front.take n) else none
  | .same o, o' => if o = o' ∧ o.early n = true then some [] else none
  | _, _ => none

def buildAll : List Made → List SVal → List SObj
  | [], _ => []
  | m :: ms, vs => m.build (vs.take m.size) :: buildAll ms (vs.drop m.size)
def slotsOf (i : Image) (n : Nat) : List Made → List SObj → Option (List SVal)
  | [], [] => some []
  | m :: ms, o :: os => match m.slots i n o, slotsOf i n ms os with
    | some vs, some us => some (vs ++ us)
    | _, _ => none
  | _, _ => none

def outcomeVC (env : List (Ty × Option (Term × Term))) (k : Option Exn → SWorld → VC) : Asked → Option Exn → SWorld → VC
  | [], e, w => k e w
  | (x, c) :: rest, e, w => match translate env none c with
    | some (.bool, d, v) => need d (branch v w fun b w =>
        if b then (if e = none ∨ e = some x then outcomeVC env k rest (some x) w else .fail) else outcomeVC env k rest e w)
    | _ => .fail

/-- Up to where the method starts. -/
def opening (c : Contract) (asked : Asked) (p : Program) (m : Method) (kinds : List Kind) (args : List SVal) (known : Term)
    (k : Option Exn → SWorld → VC) : VC :=
  if !c.items.isEmpty then .fail else
  VC.prune (.assume known (.assume (thisTerm m.isStatic args) (
    observeAll kinds p args none c.observe ⟨[], [], [], learn [] (thisTerm m.isStatic args) true, [], none⟩ fun env w =>
      match translate env none c.requires with
      | some (.bool, d, v) => given w (d.mkAnd v) fun _ => outcomeVC env k asked none { w with path := learn w.path (d.mkAnd v) true }
      | _ => .fail)))

/-- What is left when the method returns. -/
def closing (c : Contract) (p : Program) (kinds : List Kind) (args : List SVal) (expect : Option Exn) (r : Option SVal) (w : SWorld) : VC :=
  if expect.isSome || !c.items.isEmpty then .fail else
  observeAll kinds p args r c.observe w fun env _ => match scalarResult c.returns r with
    | some result => match translate env result c.ensures with
      | some (.bool, d, v) => .done (d.mkAnd v)
      | _ => .fail
    | none => .fail

/-- An exception is an end only if the rule asks for it. -/
def raising (expect : Option Exn) (e : Exn) (_ : SWorld) : VC := if expect = some e then .done .tt else .fail

def loopAt (pc : Nat) : List Cut → Nat → Option (Nat × Cut)
  | [], _ => none
  | l :: ls, n => if l.loop.head = pc then some (n, l) else loopAt pc ls (n + 1)

/-- Invariant and measure as terms: when both have a value, whether the invariant holds, the measure. -/
def annotation (l : Invariant) (env : List (Ty × Option (Term × Term))) : Option (Term × Term × Term) :=
  match translate env none l.invariant, translate env none l.measure with
  | some (.bool, d, v), some (ty, d', t) => if ty = .bool then none else some (d.mkAnd d', v, t)
  | _, _ => none

/-- The state is one of the shape of this head. -/
def hasShape (c : Contract) (l : Cut) (p : Program) (kinds : List Kind) (f : SFrame) (w : SWorld) : Bool := match slotsOf p.image c.params.length l.shape.news w.news with
  | some us => (fitAll p.image kinds c.params.length l.shape.slots (f.args ++ (f.locals ++ us))).isSome
  | none => false

/-- At the head of a loop: the state has the shape, nothing from before the call was changed, and `k` says what else has to hold of what the loop observes. -/
def meeting (c : Contract) (l : Cut) (p : Program) (m : Method) (code : Code) (kinds : List Kind) (args : List SVal) (f : SFrame) (w : SWorld)
    (k : List (Ty × Option (Term × Term)) → VC) : VC :=
  if f.stack = [] ∧ f.method = m ∧ f.code = code ∧ w.writes = [] ∧ w.statics = [] ∧ w.rule = none ∧ f.args.length = m.params.length ∧
      f.locals.length = m.locals.length then
    match slotsOf p.image c.params.length l.shape.news w.news, l.shape.state c with
    | some us, some _ => match fitAll p.image kinds c.params.length l.shape.slots (f.args ++ (f.locals ++ us)) with
      | some ok => need ok (observeAll kinds p (args ++ (f.args ++ f.locals)) none l.loop.observe w fun env _ => k env)
      | none => .fail
    | _, _ => .fail
  else .fail

/-- What is left at the head of a loop. `last`: the loop the run started in, and the measure there. -/
def arriving (c : Contract) (cuts : List Cut) (p : Program) (m : Method) (code : Code) (kinds : List Kind) (args : List SVal) (last : Option (Nat × Term))
    (f : SFrame) (w : SWorld) : VC :=
  match loopAt f.pc cuts 0 with
  | none => .fail
  | some (n, l) =>
    if last.all (·.1 ≤ n) = true then
      meeting c l p m code kinds args f w fun env => match annotation l.loop env with
        | some (d, v, t) => .done (d.mkAnd (v.mkAnd ((Term.mkLe (.lit 0) t).mkAnd (match last with
          | some (i, t0) => if i = n then t.mkLt t0 else .tt
          | none => .tt))))
        | none => .fail
    else .fail

/-- What is asked where a run ends: at the head of a loop, at a return, at an exception. The arguments are those of `arriving`, `closing` and `raising`. -/
structure Ending where
  arrive : Method → Code → List Kind → List SVal → Option (Nat × Term) → SFrame → SWorld → VC
  close : List Kind → List SVal → Option Exn → Option SVal → SWorld → VC
  raise : Option Exn → Exn → SWorld → VC

/-- What a proof of the rule asks. Only this value has a theorem; `Obligations` asks for parts of it. -/
def Ending.whole (c : Contract) (cuts : List Cut) (p : Program) : Ending := ⟨arriving c cuts p, closing c p, raising⟩

/-- The run from the start of the method to its end or to the first head. -/
def firstWith (ending : Ending) (c : Contract) (asked : Asked) (cuts : List Cut) (p : Program) (fuel : Nat) : VC :=
  match start c.params 0, p.image.method p.image.entry, assoc p.codes p.image.entry with
  | some (args, known), some m, some code => opening c asked p m c.params args known fun e w =>
      enterVC p p.image.entry args fun f =>
        runX c.params p (fun x => e == some x) (ending.raise e) (fun pc => cuts.any (·.loop.head == pc)) (ending.arrive m code c.params args none) false fuel f w (ending.close c.params args e)
  | _, _, _ => .fail

def firstVC (c : Contract) (asked : Asked) (cuts : List Cut) (p : Program) (fuel : Nat) : VC := firstWith (.whole c cuts p) c asked cuts p fuel

/-- One round of the `n`-th loop, from any state of its shape. The conditions of the rule were read before the call; the invariant and what follows see the
    objects that the method has made by then. -/
def roundWith (ending : Ending) (c : Contract) (asked : Asked) (cuts : List Cut) (p : Program) (fuel n : Nat) : VC :=
  match p.image.method p.image.entry, assoc p.codes p.image.entry, cuts[n]? with
  | some m, some code, some l => match l.shape.state c with
    | some (args, vs, known) =>
      let kinds := c.params ++ l.shape.kinds
      let as := vs.take m.params.length
      let rest := vs.drop m.params.length
      let ls := rest.take m.locals.length
      let news := buildAll l.shape.news (rest.drop m.locals.length)
      opening c asked p m kinds args known fun e w =>
        observeAll kinds p (args ++ (as ++ ls)) none l.loop.observe { w with news := news } fun env w => match annotation l.loop env with
          | some (d, v, t) =>
            let holds := d.mkAnd (v.mkAnd (Term.mkLe (.lit 0) t))
            .assume holds (runX kinds p (fun x => e == some x) (ending.raise e) (fun pc => cuts.any (·.loop.head == pc)) (ending.arrive m code kinds args (some (n, t))) true fuel
              ⟨m, code, as, ls, [], l.loop.head⟩ { w with path := learn w.path holds true } (ending.close kinds args e))
          | none => .fail
    | none => .fail
  | _, _, _ => .fail

def roundVC (c : Contract) (asked : Asked) (cuts : List Cut) (p : Program) (fuel n : Nat) : VC := roundWith (.whole c cuts p) c asked cuts p fuel n

def allVC (c : Contract) (asked : Asked) (cuts : List Cut) (p : Program) (fuel : Nat) : List VC :=
  firstVC c asked cuts p fuel :: (List.range cuts.length).map (roundVC c asked cuts p fuel)

/-! ## Soundness -/

theorem read_plain {c : Contract} (h : c.items.isEmpty = true) (i : Image) (v : View) : c.read i v = c.observe.map (·.read i v) := by
  simp only [Contract.read]; cases hc : c.items <;> simp_all

section
variable {E : Env} {p : Program}

/-- A condition that was translated holds exactly if its term does. -/
theorem truth_sound {env : List (Ty × Option (Term × Term))} {vs : List Val} {result : Option (Ty × Term)} {r : Option Val} (he : EnvRep E env vs)
    (hres : ∀ ty t, result = some (ty, t) → ∃ v, r = some v ∧ ValRep E ty t v) {e : Expr} {d v : Term}
    (h : translate env result e = some (.bool, d, v)) : Selvage.Holds vs r e ↔ E.prop (d.mkAnd v) := by
  have hm := translate_sound he hres e h
  rw [prop_mkAnd]; unfold Selvage.Holds
  constructor
  · intro hr
    by_cases hd : E.prop d
    · obtain ⟨x, hx, b, rfl, hb⟩ := hm.1 hd
      rw [hr] at hx; cases hx
      exact ⟨hd, hb.mp rfl⟩
    · obtain ⟨e, he⟩ := hm.2 hd
      rw [hr] at he; cases he
  · intro ⟨hd, hv⟩
    obtain ⟨x, hx, b, rfl, hb⟩ := hm.1 hd
    rw [hx, hb.mpr hv]

theorem outcomeVC_sound {env : List (Ty × Option (Term × Term))} {vs : List Val} (he : EnvRep E env vs) {W : World} {k : Option Exn → SWorld → VC}
    (asked : Asked) {e : Option Exn} {w : SWorld} (hr : Rep E w W) (h : (outcomeVC env k asked e w).holds E) :
    ∃ e' w', outcome vs asked e = some e' ∧ w.Same w' ∧ Rep E w' W ∧ (k e' w').holds E := by
  induction asked generalizing e w with
  | nil => exact ⟨e, w, rfl, .refl w, hr, h⟩
  | cons t rest ih =>
    obtain ⟨x, c⟩ := t
    simp only [outcomeVC] at h
    split at h
    case h_2 => exact h.elim
    rename_i d v ht
    obtain ⟨hd, h⟩ := need_sound h
    obtain ⟨b, w1, hs, hp, hb, h⟩ := branch_sound hr.path h
    have hr1 := hr.same hs hp
    obtain ⟨y, hy, b', rfl, hb'⟩ := (translate_sound (r := none) he (by intro ty t h; cases h) c ht).1 hd
    have : b' = b := by rw [Bool.eq_iff_iff, hb', hb]
    subst this
    cases b' with
    | true =>
      simp only [ite_true] at h
      split at h
      · rename_i hx
        obtain ⟨e', w2, h1, h2, h3, h4⟩ := ih hr1 h
        exact ⟨e', w2, by simp only [outcome, hy, hx, ite_true]; exact h1, hs.trans h2, h3, h4⟩
      · exact h.elim
    | false =>
      simp only [Bool.false_eq_true, ite_false] at h
      obtain ⟨e', w2, h1, h2, h3, h4⟩ := ih hr1 h
      exact ⟨e', w2, by simp only [outcome, hy]; exact h1, hs.trans h2, h3, h4⟩

theorem opening_sound (hi : p.image = E.image) (hE : E.world.Ok E.image) {c : Contract} {asked : Asked} {m : Method} {args : List SVal} {known : Term}
    {k : Option Exn → SWorld → VC} (hknown : E.prop known) (hok : ∀ n, AllOk E n args)
    (hthis : m.isStatic = false → (args.map (SVal.den E)).head? ≠ some (.ref none))
    (hreq : Selvage.Holds (c.read E.image ⟨args.map (SVal.den E), E.world.heap, E.world.heap, none, E.world.texts⟩) none c.requires)
    (h : (opening c asked p m E.params args known k).holds E) :
    ∃ e w, outcome (c.read E.image ⟨args.map (SVal.den E), E.world.heap, E.world.heap, none, E.world.texts⟩) asked none = some e ∧
      Rep E w E.world ∧ (w.news = [] ∧ w.writes = [] ∧ w.statics = []) ∧ (k e w).holds E := by
  have htrue : E.prop (thisTerm m.isStatic args) := by
    unfold thisTerm
    split
    · split
      · simp [Env.prop]
      · rename_i l rest hs
        simp only [Env.prop, isNull_iff]
        intro hl
        exact hthis (by simpa using hs) (by simp [SVal.den, hl])
    · simp [Env.prop]
  unfold opening at h
  split at h
  · exact h.elim
  rename_i hitems
  have hread := read_plain (by simpa using hitems : c.items.isEmpty = true)
  rw [hread] at hreq ⊢
  replace h := prune_sound h hknown htrue
  have hp0 : PathOk E (learn [] (thisTerm m.isStatic args) true) := learn_sound (by intro e he; cases he) (by simpa using htrue)
  obtain ⟨env, w1, hs1, hr1, h, henv⟩ := observeAll_sound hi hE (result := none) (initial_rep hp0 (by intro r h; cases h)) (hok _) (by intro u hu; cases hu) h
  simp only [viewOf, Option.map_none] at henv
  split at h
  case h_2 => exact h.elim
  rename_i d v htr
  have hdv := (truth_sound (r := none) henv (by intro ty t h; cases h) htr).mp hreq
  replace h := given_sound hr1.path h hdv
  have hs2 : w1.Same { w1 with path := learn w1.path (d.mkAnd v) true } := ⟨rfl, rfl, rfl, rfl⟩
  obtain ⟨e, w2, h1, h2, h3, h4⟩ := outcomeVC_sound henv asked (hr1.same hs2 (learn_sound hr1.path (by simpa using hdv))) h
  exact ⟨e, w2, h1, h3, ⟨by rw [h2.news, hs2.news, hs1.news], by rw [h2.writes, hs2.writes, hs1.writes], by rw [h2.statics, hs2.statics, hs1.statics]⟩, h4⟩

theorem closing_sound (hi : p.image = E.image) (hE : E.world.Ok E.image) {c : Contract} {args : List SVal} {e : Option Exn} (hok : ∀ n, AllOk E n args)
    {r : Option SVal} {w : SWorld} {W : World} (hr : Rep E w W) (hrok : OptOk E w.news.length r) (h : (closing c p E.params args e r w).holds E) :
    e = none ∧ Selvage.Holds (c.read E.image ⟨args.map (SVal.den E), E.world.heap, W.heap, r.map (SVal.den E), E.world.texts⟩)
      (resultVal c.returns (r.map (SVal.den E))) c.ensures := by
  unfold closing at h
  split at h
  · exact h.elim
  rename_i he
  simp only [Bool.or_eq_true, Bool.not_eq_true', not_or, Bool.not_eq_false, Bool.not_eq_true] at he
  rw [read_plain he.2]
  refine ⟨by simpa using he.1, ?_⟩
  obtain ⟨env, w4, _, _, h, henv⟩ := observeAll_sound hi hE hr (hok _) hrok h
  split at h
  case h_2 => exact h.elim
  rename_i t ht
  split at h
  case h_2 => exact h.elim
  rename_i d v htr
  exact (truth_sound henv (scalar_sound hrok ht) htr).mpr h

/-! ### The same value in every round -/

/-- Two starts with the same arguments of the call and the same heap. Only what stands in the slots behind the first `n` is another one. -/
structure Env.Alike (n : Nat) (E F : Env) : Prop where
  image : F.image = E.image
  world : F.world = E.world
  args : ∀ i, i < n → F.args[i]? = E.args[i]?
  params : ∀ i, i < n → F.params[i]? = E.params[i]?

section
variable {n : Nat} {F : Env}

theorem loc_early (h : E.Alike n F) {l : Loc} (hl : l.early n = true) : F.loc l = E.loc l ∧ F.position l = E.position l := by
  have slot (r : Option Nat) (f : Nat) : F.slot r f = E.slot r f := by simp only [Env.slot, h.image, h.world]
  have items (r : Option Nat) : F.items r = E.items r := by simp only [Env.items, h.world]
  induction l with
  | arg i => simp only [Env.loc, Env.position, h.args i (Nat.blt_eq.mp hl), and_self]
  | field l f ih => simp only [Env.loc, Env.position, slot, (ih hl).1, and_self]
  | static t => simp only [Env.loc, Env.position, h.world, and_self]
  | target t => simp only [Env.loc, Env.position, h.world, and_self]
  | item l => cases hl
  | entry l p ihl ihp =>
    simp only [Loc.early, Bool.and_eq_true] at hl
    simp only [Env.loc, Env.position, items, (ihl hl.1).1, (ihp hl.2).2, and_self]
  | lit n => simp only [Env.loc, Env.position, and_self]
  | len l ih => simp only [Env.loc, Env.position, items, (ih hl).1, and_self]
  | plus a b iha ihb | minus a b iha ihb =>
    simp only [Loc.early, Bool.and_eq_true] at hl
    simp only [Env.loc, Env.position, (iha hl.1).2, (ihb hl.2).2, and_self]
  | over a k ih | rest a k ih | cut a k ih => simp only [Env.loc, Env.position, (ih hl).2, and_self]

theorem term_early (h : E.Alike n F) {t : Term} (ht : t.early n = true) : F.int t = E.int t ∧ (F.prop t ↔ E.prop t) := by
  have slot (r : Option Nat) (f : Nat) : F.slot r f = E.slot r f := by simp only [Env.slot, h.image, h.world]
  have items (r : Option Nat) : F.items r = E.items r := by simp only [Env.items, h.world]
  induction t with
  | lit | tt | ff => constructor <;> simp [Env.int, Env.prop]
  | arg i => exact ⟨by simp only [Env.int, h.args i (Nat.blt_eq.mp ht)], by simp [Env.prop]⟩
  | field l f => exact ⟨by simp only [Env.int, slot, (loc_early h ht).1], by simp [Env.prop]⟩
  | addr l => exact ⟨by simp only [Env.int, (loc_early h ht).1], by simp [Env.prop]⟩
  | len l => exact ⟨by simp only [Env.int, items, (loc_early h ht).1], by simp [Env.prop]⟩
  | entry l p =>
    simp only [Term.early, Bool.and_eq_true] at ht
    exact ⟨by simp only [Env.int, items, (loc_early h ht.1).1, (loc_early h ht.2).2], by simp [Env.prop]⟩
  | wrap32 a ih | wrap64 a ih | uns32 a ih | uns64 a ih | div a _ ih | mod a _ ih => exact ⟨by simp only [Env.int, (ih ht).1], by simp [Env.prop]⟩
  | flag a ih =>
    have := (ih ht).2
    refine ⟨?_, by simp [Env.prop]⟩
    by_cases hp : E.prop a <;> simp [Env.int, hp, this]
  | not a ih => exact ⟨by simp [Env.int], by simp only [Env.prop, (ih ht).2]⟩
  | add a b iha ihb | sub a b iha ihb | mul a b iha ihb =>
    simp only [Term.early, Bool.and_eq_true] at ht
    exact ⟨by simp only [Env.int, (iha ht.1).1, (ihb ht.2).1], by simp [Env.prop]⟩
  | eq a b iha ihb | lt a b iha ihb | le a b iha ihb | and a b iha ihb | or a b iha ihb =>
    simp only [Term.early, Bool.and_eq_true] at ht
    exact ⟨by simp [Env.int], by simp only [Env.prop, (iha ht.1).1, (ihb ht.2).1, (iha ht.1).2, (ihb ht.2).2]⟩
  | _ => cases ht

theorem items_early (h : E.Alike n F) {l : Loc} (hl : l.early n = true) : locItems E.image F.params l = locItems E.image E.params l := by
  cases l with
  | arg i => simp only [locItems, h.params i (Nat.blt_eq.mp hl)]
  | _ => rfl

theorem class_early (h : E.Alike n F) {l : Loc} (hl : l.early n = true) : locClass E.image F.params l = locClass E.image E.params l := by
  cases l with
  | arg i => simp only [locClass, h.params i (Nat.blt_eq.mp hl)]
  | field l f => simp only [locClass, items_early h (l := l) hl]
  | entry l p =>
    simp only [Loc.early, Bool.and_eq_true] at hl
    simp only [locClass, items_early h hl.1]
  | item l => cases hl
  | _ => rfl

theorem value_early (h : E.Alike n F) {v : SVal} (hv : v.early n = true) : v.den F = v.den E ∧ ∀ N, v.Ok E N → v.Ok F N := by
  cases v with
  | i32 t | i64 t | size t | big t => simp only [SVal.den, SVal.Ok, (term_early h hv).1, true_and]; exact fun _ h => h
  | null | code | single | double | place => exact ⟨rfl, fun _ h => h⟩
  | new m => exact ⟨by simp only [SVal.den, h.world], fun _ h => h⟩
  | loc l =>
    have h1 := (loc_early h hv).1
    have h2 := items_early h hv
    have h3 := class_early h hv
    simp only [SVal.den, SVal.Ok, Env.Knows, h.image, h.world, h1, h2, h3, true_and]; exact fun _ h => h
  | built a b =>
    simp only [SVal.early, Bool.and_eq_true] at hv
    simp only [SVal.den, SVal.Ok, (term_early h hv.1).1, (term_early h hv.2).1, true_and]; exact fun _ h => h
  | junk => cases hv
end

/-! ### The slots -/

theorem number_kind {i : Image} {heap : List Obj} {k : Kind} {v : Value} (hk : k.isNumber = true) (h : k.accepts v = true) : HasKind i heap k v := by
  unfold Kind.accepts at h
  split at h <;> simp_all [Kind.isNumber, HasKind]
  all_goals simp [wide, signed, h]

theorem kindTerm_sound {k : Kind} {v : SVal} {ok : Term} {N : Nat} (hv : v.Ok E N) (h : kindTerm E.image E.params k v = some ok) (hp : E.prop ok) :
    HasKind E.image E.world.heap k (v.den E) := by
  unfold kindTerm at h
  split at h
  · rename_i hk; exact number_kind hk (accept_sound h hp)
  split at h
  · exact ⟨none, rfl, fun a ha => by cases ha⟩
  · exact ⟨none, rfl, fun a ha => by cases ha⟩
  · rename_i c l
    refine ⟨_, rfl, fun a ha => ?_⟩
    obtain ⟨o, ho, hco⟩ := hv.1 a ha
    refine ⟨o, ho, ?_⟩
    split at h
    · rename_i hc; rcases hc with rfl | hc
      · trivial
      · rw [← hc]; exact hco
    · split at h
      · rename_i d e hd he
        split at h
        · rename_i hsub
          simp only [Bool.and_eq_true, Bool.not_eq_true', List.all_eq_true, List.contains_iff_mem] at hsub
          simp only [Conforms, he] at hco
          obtain ⟨exact, types, values, rfl, h1, _⟩ := hco
          simp only [Conforms, hd]
          exact ⟨exact, types, values, rfl, fun b hb => h1 b (hsub.2 b hb), fun hs => by rw [hsub.1] at hs; cases hs⟩
        · cases h
      · cases h
  · rename_i b e l _
    split at h
    · rename_i hl; exact ⟨_, rfl, hv.2 b e hl⟩
    · cases h
  · cases h

/-- What a round that starts here takes for its unknowns. -/
noncomputable def held (E : Env) : List Slot → List SVal → List Value
  | .any _ :: ss, v :: vs => v.den E :: held E ss vs
  | .is _ :: ss, _ :: vs => .big 0 :: held E ss vs
  | _, _ => []

theorem fitAll_sound {n N : Nat} : ∀ {ss : List Slot} {us : List SVal} {ok : Term}, fitAll E.image E.params n ss us = some ok → E.prop ok → AllOk E N us →
    ArgsOk E.image E.world.heap (ss.map Slot.kind) (held E ss us) ∧
      ∀ F, E.Alike n F → ∀ vs : List SVal, vs.map (SVal.den F) = held E ss us → AllOk F N vs →
        (fill ss vs).map (SVal.den F) = us.map (SVal.den E) ∧ AllOk F N (fill ss vs)
  | [], [], _, _, _, _ => ⟨.nil, fun _ _ vs _ _ => by cases vs <;> exact ⟨rfl, fun v hv => by cases hv⟩⟩
  | .any k :: ss, u :: us, ok, h, hp, hu => by
    simp only [fitAll] at h
    split at h <;> cases h
    rename_i p q h1 h2
    rw [prop_mkAnd] at hp
    obtain ⟨i1, i2⟩ := fitAll_sound h2 hp.2 hu.tail
    refine ⟨.cons (kindTerm_sound hu.head h1 hp.1) i1, fun F hF vs hvs hok => ?_⟩
    cases vs with
    | nil => cases hvs
    | cons v vs =>
      simp only [held, List.map_cons, List.cons.injEq] at hvs
      obtain ⟨j1, j2⟩ := i2 F hF vs hvs.2 hok.tail
      exact ⟨by simp only [fill, List.map_cons, hvs.1, j1], AllOk.cons hok.head j2⟩
  | .is w :: ss, u :: us, ok, h, hp, hu => by
    simp only [fitAll] at h
    split at h
    case isFalse => cases h
    rename_i hw; obtain ⟨rfl, hw⟩ := hw
    obtain ⟨i1, i2⟩ := fitAll_sound h hp hu.tail
    refine ⟨.cons ⟨0, rfl⟩ i1, fun F hF vs hvs hok => ?_⟩
    cases vs with
    | nil => cases hvs
    | cons v vs =>
      simp only [held, List.map_cons, List.cons.injEq] at hvs
      obtain ⟨j1, j2⟩ := i2 F hF vs hvs.2 hok.tail
      obtain ⟨k1, k2⟩ := value_early hF hw
      exact ⟨by simp only [fill, List.map_cons, k1, j1], AllOk.cons (k2 N hu.head) j2⟩
  | [], _ :: _, _, h, _, _ => by simp [fitAll] at h
  | .any _ :: _, [], _, h, _, _ => by simp [fitAll] at h
  | .is _ :: _, [], _, h, _, _ => by simp [fitAll] at h

/-! ### The objects made before -/

theorem fieldsOf_sound {i : Image} {n N : Nat} {F : Env} {fields : List (Nat × SVal)} (hok : ∀ e ∈ fields, e.2.Ok E N) :
    ∀ {fs : List Nat} {us : List SVal}, fieldsOf i fields fs = some us → AllOk E N us ∧ us.length = fs.length ∧
      ∀ vs : List SVal, vs.map (SVal.den F) = us.map (SVal.den E) → AllOk F N vs →
        (∀ e ∈ fs.zip vs, e.2.Ok F N) ∧ ∀ f ∈ fs, ∀ fd, i.field f = some fd →
          ((assoc (fs.zip vs) f).getD (szero fd.kind)).den F = ((assoc fields f).getD (szero fd.kind)).den E
  | [], us, h => by
    cases h
    exact ⟨fun v hv => (by cases hv), rfl, fun vs _ _ => ⟨fun e he => (by cases he), fun f hf => (by cases hf)⟩⟩
  | f :: fs, us, h => by
    simp only [fieldsOf] at h
    split at h
    case h_2 => cases h
    rename_i u us hu hus
    cases h
    obtain ⟨i1, i2, i3⟩ := fieldsOf_sound (n := n) (F := F) hok hus
    have huok : u.Ok E N := by
      split at hu
      · rename_i v hv; cases hu; exact hok _ (assoc_mem hv)
      · obtain ⟨fd, _, rfl⟩ := Option.map_eq_some_iff.mp hu; exact ok_szero _ _
    refine ⟨AllOk.cons huok i1, by simp [i2], fun vs hvs hv => ?_⟩
    cases vs with
    | nil => cases hvs
    | cons v vs =>
      simp only [List.map_cons, List.cons.injEq] at hvs
      obtain ⟨j1, j2⟩ := i3 vs hvs.2 hv.tail
      refine ⟨fun e he => ?_, fun g hg fd hfd => ?_⟩
      · rcases List.mem_cons.mp he with rfl | he
        · exact hv.head
        · exact j1 e he
      · simp only [List.zip_cons_cons, assoc]
        split
        · rename_i hfg; subst hfg
          simp only [Option.getD_some, hvs.1]
          split at hu
          · rename_i w hw; cases hu; rw [hw]; rfl
          · rename_i hw; rw [hfd] at hu; cases hu; rw [hw]; rfl
        · rename_i hfg
          rcases List.mem_cons.mp hg with rfl | hg
          · exact (hfg rfl).elim
          · exact j2 g hg fd hfd

theorem assoc_zip_none {fs : List Nat} {vs : List SVal} {f : Nat} (h : f ∉ fs) : assoc (fs.zip vs) f = none := by
  cases hx : assoc (fs.zip vs) f with
  | none => rfl
  | some v => exact (h (List.of_mem_zip (assoc_mem hx)).1).elim

theorem object_early {n N : Nat} {F : Env} (hF : E.Alike n F) {o : SObj} (ho : o.early n = true) (hok : o.Ok E N) :
    o.Ok F N ∧ ∀ O, o.Rep E E.image O → o.Rep F E.image O := by
  cases o with
  | inst c fields =>
    simp only [SObj.early, List.all_eq_true] at ho
    refine ⟨fun e he => (value_early hF (ho e he)).2 N (hok e he), ?_⟩
    rintro O ⟨values, rfl, hval⟩
    refine ⟨values, rfl, fun f fd hf => ?_⟩
    rw [hval f fd hf]
    cases hx : assoc fields f with
    | none => simp only [Option.getD_none, den_szero]
    | some v => exact (value_early hF (ho _ (assoc_mem hx))).1.symm
  | grown => cases ho
  | items l k vs =>
    simp only [SObj.early, List.all_eq_true] at ho
    refine ⟨⟨hok.1, fun v hv => (value_early hF (ho v hv)).2 N (hok.2 v hv)⟩, ?_⟩
    rintro O rfl
    show _ = _
    congr 1
    exact List.map_congr_left fun v hv => (value_early hF (ho v hv)).1.symm
  | delegate t c | comparer t c =>
    have ht := value_early hF ho
    refine ⟨⟨ht.2 N hok.1, fun l hl => ?_⟩, ?_⟩
    · subst hl; rw [(loc_early hF ho).1]; exact hok.2 l rfl
    · rintro O rfl; show _ = _; rw [ht.1]

/-- The slots of a list that grows: a number and the first entries. -/
theorem grown_values {F : Env} {t : Term} {us vs : List SVal} (hj : ∀ v ∈ vs, v.isJunk = false) (h : vs.map (SVal.den F) = (SVal.big t :: us).map (SVal.den E)) :
    ∃ t' ws, vs = .big t' :: ws ∧ F.int t' = E.int t ∧ ws.map (SVal.den F) = us.map (SVal.den E) := by
  cases vs with
  | nil => cases h
  | cons v ws =>
    simp only [List.map_cons, List.cons.injEq] at h
    have hj := hj v (List.mem_cons_self ..)
    cases v <;> simp only [SVal.den, reduceCtorEq, false_and, Value.big.injEq] at h
    case junk => cases hj
    exact ⟨_, ws, rfl, h.1, h.2⟩

theorem made_sound {n N : Nat} {F : Env} (hF : E.Alike n F) {m : Made} {o : SObj} {us : List SVal} (hok : o.Ok E N) (h : m.slots E.image n o = some us) :
    AllOk E N us ∧ us.length = m.size ∧ ∀ vs : List SVal, (∀ v ∈ vs, v.isJunk = false) → vs.map (SVal.den F) = us.map (SVal.den E) → AllOk F N vs →
      (m.build vs).Ok F N ∧ ∀ O, o.Rep E E.image O → (m.build vs).Rep F E.image O := by
  unfold Made.slots at h
  split at h
  · rename_i c fs c' fields
    split at h
    case isFalse => cases h
    rename_i hc; obtain ⟨rfl, hc⟩ := hc
    obtain ⟨h1, h2, h3⟩ := fieldsOf_sound (n := n) (F := F) hok h
    refine ⟨h1, h2, fun vs hj hvs hv => ?_⟩
    obtain ⟨j1, j2⟩ := h3 vs hvs hv
    refine ⟨j1, ?_⟩
    rintro O ⟨values, rfl, hval⟩
    refine ⟨values, rfl, fun f fd hf => ?_⟩
    rw [hval f fd hf]
    by_cases hin : f ∈ fs
    · exact (j2 f hin fd hf).symm
    · have hnone : assoc fields f = none := by
        cases hx : assoc fields f with
        | none => rfl
        | some v => exact (hin (by simpa using List.all_eq_true.mp hc _ (assoc_mem hx))).elim
      rw [assoc_zip_none hin, hnone]; simp only [Option.getD_none, den_szero]
  · rename_i l k len l' k' vs'
    split at h
    case isFalse => cases h
    rename_i hk; obtain ⟨⟨rfl, rfl⟩, hlen⟩ := hk
    cases h
    refine ⟨hok.2, hlen, fun vs hj hvs hv => ⟨⟨?_, hv⟩, ?_⟩⟩
    · have := congrArg List.length hvs; simp only [List.length_map] at this; rw [this]; exact hok.1
    · rintro O rfl; show _ = _; rw [hvs]
  · rename_i k len k' vs'
    split at h
    case isFalse => cases h
    rename_i hk; subst hk
    cases h
    have hall : AllOk E N ((List.range len).map fun j => (vs'[j]?).getD (szero k)) := by
      intro v hv
      obtain ⟨j, _, rfl⟩ := List.mem_map.mp hv
      cases hx : vs'[j]? with
      | none => exact ok_szero _ _
      | some u => exact hok.2 u (List.mem_of_getElem? hx)
    refine ⟨AllOk.cons trivial hall, by simp [Made.size], fun vs hj hvs hv => ?_⟩
    obtain ⟨t, front, rfl, ht, hf⟩ := grown_values hj hvs
    refine ⟨fun v h => hv v (List.mem_cons_of_mem _ h), ?_⟩
    rintro O rfl
    refine ⟨_, rfl, by rw [ht, List.length_map]; simp only [Env.int], by rw [List.length_map]; exact hok.1, fun j v hj hlt => ?_⟩
    rw [List.length_map] at hlt
    have h1 := congrArg (·[j]?) hf
    simp only [List.getElem?_map, hj, Option.map_some] at h1
    have hr : j < len := by
      rcases Nat.lt_or_ge j len with h | h
      · exact h
      · rw [List.getElem?_eq_none (by simpa using h)] at h1; cases h1
    rw [List.getElem?_range hr] at h1
    simp only [Option.map_some, Option.some.injEq, List.getElem?_eq_getElem hlt, Option.getD_some] at h1
    rw [List.getElem?_map, List.getElem?_eq_getElem hlt, Option.map_some, h1]
  · rename_i k len k' length front'
    split at h
    case isFalse => cases h
    rename_i hk; obtain ⟨rfl, hle⟩ := hk
    cases h
    refine ⟨AllOk.cons trivial (fun v hv => hok v (List.mem_of_mem_take hv)), by simp [Made.size, Nat.min_eq_left hle], fun vs hj hvs hv => ?_⟩
    obtain ⟨t, front, rfl, ht, hf⟩ := grown_values hj hvs
    refine ⟨fun v h => hv v (List.mem_cons_of_mem _ h), ?_⟩
    rintro O ⟨us, rfl, hlen, hmax, hfront⟩
    refine ⟨us, rfl, by rw [ht]; exact hlen, hmax, fun j v hj hlt => ?_⟩
    have h1 := congrArg (·[j]?) hf
    simp only [List.getElem?_map, hj, Option.map_some] at h1
    cases hx : (front'.take len)[j]? with
    | none => rw [hx] at h1; cases h1
    | some u =>
      rw [hx] at h1
      simp only [Option.map_some, Option.some.injEq] at h1
      rw [List.getElem?_take] at hx
      split at hx
      · rw [hfront j u hx hlt, h1]
      · cases hx
  · rename_i o' o
    split at h
    case isFalse => cases h
    rename_i ho; obtain ⟨rfl, ho⟩ := ho
    cases h
    exact ⟨fun v hv => (by cases hv), rfl, fun vs _ _ _ => object_early hF ho hok⟩
  · cases h

theorem slotsOf_sound {n N : Nat} {F : Env} (hF : E.Alike n F) : ∀ {ms : List Made} {os : List SObj} {us : List SVal}, (∀ o ∈ os, o.Ok E N) →
    slotsOf E.image n ms os = some us → AllOk E N us ∧ ∀ vs : List SVal, (∀ v ∈ vs, v.isJunk = false) → vs.map (SVal.den F) = us.map (SVal.den E) → AllOk F N vs →
      (buildAll ms vs).length = os.length ∧ (∀ o ∈ buildAll ms vs, o.Ok F N) ∧
      ∀ (j : Nat) (o' : SObj), (buildAll ms vs)[j]? = some o' → ∃ o, os[j]? = some o ∧ ∀ O, o.Rep E E.image O → o'.Rep F E.image O
  | [], [], _, _, h => by
    cases h
    exact ⟨fun v hv => (by cases hv), fun vs _ _ _ => ⟨rfl, fun o ho => (by cases ho), fun j o' ho => (by simp [buildAll] at ho)⟩⟩
  | m :: ms, o :: os, us, hok, h => by
    simp only [slotsOf] at h
    split at h <;> cases h
    rename_i us1 us2 h1 h2
    obtain ⟨i1, i2, i3⟩ := made_sound hF (hok o (List.mem_cons_self ..)) h1
    obtain ⟨j1, j2⟩ := slotsOf_sound hF (fun o ho => hok o (List.mem_cons_of_mem _ ho)) h2
    refine ⟨fun v hv => (List.mem_append.mp hv).elim (i1 v) (j1 v), fun vs hj hvs hv => ?_⟩
    have a1 : (vs.take m.size).map (SVal.den F) = us1.map (SVal.den E) := by rw [List.map_take, hvs, ← i2]; simp
    have a2 : (vs.drop m.size).map (SVal.den F) = us2.map (SVal.den E) := by rw [List.map_drop, hvs, ← i2]; simp
    obtain ⟨k1, k2⟩ := i3 _ (fun v h => hj v (List.mem_of_mem_take h)) a1 (fun v h => hv v (List.mem_of_mem_take h))
    obtain ⟨l1, l2, l3⟩ := j2 _ (fun v h => hj v (List.mem_of_mem_drop h)) a2 (fun v h => hv v (List.mem_of_mem_drop h))
    refine ⟨by simp [buildAll, l1], fun o ho => ?_, fun j o' ho => ?_⟩
    · rcases List.mem_cons.mp ho with rfl | ho
      · exact k1
      · exact l2 o ho
    · cases j with
      | zero => simp only [buildAll, List.getElem?_cons_zero, Option.some.injEq] at ho; subst ho; exact ⟨o, rfl, k2⟩
      | succ j => simp only [buildAll, List.getElem?_cons_succ] at ho; simpa using l3 j o' ho
  | [], _ :: _, _, _, h => by simp [slotsOf] at h
  | _ :: _, [], _, _, h => by simp [slotsOf] at h

/-- The heap is the one of the next round: the objects made so far are described by the slots, and everything from before the call is as it was. -/
theorem rep_again {n : Nat} {F : Env} {w : SWorld} {W : World} (hF : E.Alike n F) (hr : Rep E w W) (hw : w.writes = []) (hs : w.statics = []) {news : List SObj}
    (hlen : news.length = w.news.length) (hok : ∀ o ∈ news, o.Ok F w.news.length)
    (hrep : ∀ (j : Nat) (o' : SObj), news[j]? = some o' → ∃ o, w.news[j]? = some o ∧ ∀ O, o.Rep E E.image O → o'.Rep F E.image O) :
    Rep F ⟨news, [], [], [], [], none⟩ W where
  size := by rw [hF.world, hlen]; exact hr.size
  old := by
    intro a exact types values h
    rw [hF.world] at h
    obtain ⟨values', h1, h2⟩ := hr.old a exact types values h
    exact ⟨values', h1, fun f => by rw [h2 f, hw]; rfl⟩
  delegates := by rw [hF.world]; exact hr.delegates
  arrays := by rw [hF.world]; exact hr.arrays
  iterators := by rw [hF.world]; exact hr.iterators
  comparers := by rw [hF.world]; exact hr.comparers
  news := by
    intro j o' h
    obtain ⟨o, h1, h2⟩ := hrep j o' h
    obtain ⟨O, h3, h4⟩ := hr.news j o h1
    exact ⟨O, by rw [hF.world]; exact h3, by rw [hF.image]; exact h2 O h4⟩
  statics := by intro t; rw [hr.statics t, hs, hF.world]; rfl
  newsOk := by rw [hlen]; exact hok
  writesOk := by intro e h; cases h
  staticsOk := by intro e h; cases h
  path := by intro e h; cases h
  rule := by intro r h; cases h
  texts := by rw [hF.world]; exact hr.texts

/-- The run is at the head of the loop, in a state of its shape: `E` holds the unknowns of the shape. `W` is the world of the call and `V` the one now. The
    invariant holds, and `n` is the measure. -/
structure AtLoop (c : Contract) (p : Program) (m : Method) (code : Code) (l : Cut) (args : List Value) (W V : World) (g : Frame) (n : Int)
    (E : Env) (as vs : List SVal) (known : Term) : Prop where
  image : p.image = E.image
  world : W = E.world
  rule : E.rule = none
  params : c.params ++ l.shape.kinds = E.params
  fits : ArgsOk E.image E.world.heap E.params E.args
  state : l.shape.state c = some (as, vs, known)
  passed : as.map (SVal.den E) = args
  sizes : (vs.take m.params.length).length = m.params.length
  frame : g = ⟨m, code, (vs.take m.params.length).map (SVal.den E), ((vs.drop m.params.length).take m.locals.length).map (SVal.den E), [], l.loop.head⟩
  ok : AllOk E (buildAll l.shape.news ((vs.drop m.params.length).drop m.locals.length)).length vs
  rep : Rep E ⟨buildAll l.shape.news ((vs.drop m.params.length).drop m.locals.length), [], [], [], [], none⟩ V
  invariant : Selvage.Holds (l.loop.observe.map (·.read p.image ⟨args ++ (g.args ++ g.locals), W.heap, V.heap, none, W.texts⟩)) none l.loop.invariant
  measure : ∃ v, eval (l.loop.observe.map (·.read p.image ⟨args ++ (g.args ++ g.locals), W.heap, V.heap, none, W.texts⟩)) none l.loop.measure = .ok v ∧
    numberOf v.ty v = some n
  low : 0 ≤ n

theorem ArgsOk.append {i : Image} {heap : List Obj} {ks ls : List Kind} {vs us : List Value} (h : ArgsOk i heap ks vs) (h' : ArgsOk i heap ls us) :
    ArgsOk i heap (ks ++ ls) (vs ++ us) := by
  induction h with
  | nil => exact h'
  | cons hk _ ih => exact .cons hk ih

theorem ArgsOk.length {i : Image} {heap : List Obj} {ks : List Kind} {vs : List Value} (h : ArgsOk i heap ks vs) : vs.length = ks.length := by
  induction h with
  | nil => rfl
  | cons _ _ ih => simp [ih]

theorem annotation_sound {l : Invariant} {env : List (Ty × Option (Term × Term))} {vs : List Val} (he : EnvRep E env vs) {d v t : Term}
    (h : annotation l env = some (d, v, t)) :
    (E.prop d → (Selvage.Holds vs none l.invariant ↔ E.prop v) ∧ ∃ x, eval vs none l.measure = .ok x ∧ numberOf x.ty x = some (E.int t)) ∧
    (∀ x, Selvage.Holds vs none l.invariant → eval vs none l.measure = .ok x → E.prop d) := by
  unfold annotation at h
  split at h
  case h_2 => cases h
  rename_i d1 v1 ty d2 t2 h1 h2
  split at h
  · cases h
  rename_i hty
  cases h
  have m1 := truth_sound (r := none) he (by intro ty t h; cases h) h1
  have m2 := translate_sound (r := none) he (by intro ty t h; cases h) l.measure h2
  rw [prop_mkAnd] at m1
  constructor
  · intro hd
    rw [prop_mkAnd] at hd
    refine ⟨m1.trans ⟨fun h => h.2, fun h => ⟨hd.1, h⟩⟩, ?_⟩
    obtain ⟨x, hx, hrep⟩ := m2.1 hd.2
    exact ⟨x, hx, by rw [hrep.ty]; exact hrep.numberOf hty⟩
  · intro x hinv hx
    rw [prop_mkAnd]
    refine ⟨(m1.mp hinv).1, ?_⟩
    by_cases hd : E.prop d2
    · exact hd
    · obtain ⟨e, he⟩ := m2.2 hd
      rw [hx] at he; cases he

theorem loopAt_sound {pc : Nat} : ∀ {cuts : List Cut} {n j : Nat} {l : Cut}, loopAt pc cuts n = some (j, l) →
    n ≤ j ∧ cuts[j - n]? = some l ∧ l.loop.head = pc
  | [], _, _, _, h => by cases h
  | a :: rest, n, j, l, h => by
    simp only [loopAt] at h
    split at h
    · cases h; rename_i hp; exact ⟨Nat.le_refl _, by simp, hp⟩
    · obtain ⟨h1, h2, h3⟩ := loopAt_sound h
      refine ⟨by omega, ?_, h3⟩
      have : j - n = (j - (n + 1)) + 1 := by omega
      rw [this]; simpa using h2

/-- The state is one a round can start from. -/
theorem meeting_sound (hi : p.image = E.image) (hE : E.world.Ok E.image) {c : Contract} {l : Cut} {m : Method} {code : Code} {args : List SVal}
    {ps : List Kind} {us : List Value} (hps : E.params = c.params ++ ps) (has : E.args = args.map (SVal.den E) ++ us)
    (hfits : ArgsOk E.image E.world.heap c.params (args.map (SVal.den E)))
    {f : SFrame} {w : SWorld} {V : World} (hr : Rep E w V) (ha : AllOk E w.news.length args) (hf : f.Ok E w.news.length) (hpc : l.loop.head = f.pc)
    {k : List (Ty × Option (Term × Term)) → VC} (h : (meeting c l p m code E.params args f w k).holds E) :
    ∃ env, (k env).holds E ∧ EnvRep E env (l.loop.observe.map (·.read p.image ⟨args.map (SVal.den E) ++ ((f.den E).args ++ (f.den E).locals), E.world.heap, V.heap, none, E.world.texts⟩)) ∧
      ∀ n, Selvage.Holds (l.loop.observe.map (·.read p.image ⟨args.map (SVal.den E) ++ ((f.den E).args ++ (f.den E).locals), E.world.heap, V.heap, none, E.world.texts⟩)) none l.loop.invariant →
        (∃ v, eval (l.loop.observe.map (·.read p.image ⟨args.map (SVal.den E) ++ ((f.den E).args ++ (f.den E).locals), E.world.heap, V.heap, none, E.world.texts⟩)) none l.loop.measure = .ok v ∧
          numberOf v.ty v = some n) → 0 ≤ n →
        ∃ F as vs known, AtLoop c p m code l (args.map (SVal.den E)) E.world V (f.den E) n F as vs known := by
  unfold meeting at h
  split at h
  case isFalse => exact h.elim
  rename_i hc
  obtain ⟨hstack, hmethod, hcode, hwrites, hstatics, _, hlargs, hllocals⟩ := hc
  split at h
  case h_2 => exact h.elim
  rename_i us' st hslots hstate
  split at h
  case h_2 => exact h.elim
  rename_i ok hfit
  obtain ⟨hok, h⟩ := need_sound h
  have hall : AllOk E w.news.length (args ++ (f.args ++ f.locals)) := by
    intro v hv
    simp only [List.mem_append] at hv
    rcases hv with hv | hv | hv
    · exact ha v hv
    · exact hf.args v hv
    · exact hf.locals v hv
  obtain ⟨env, w1, _, _, h, henv⟩ := observeAll_sound hi hE (result := none) hr hall (by intro u hu; cases hu) h
  simp only [viewOf, Option.map_none, List.map_append] at henv
  refine ⟨env, h, by rw [hi]; exact henv, fun n hinv hmeas hlow => ?_⟩
  clear h
  have hlen : (args.map (SVal.den E)).length = c.params.length := hfits.length
  let F : Env := { image := E.image, params := c.params ++ l.shape.kinds, args := args.map (SVal.den E) ++ held E l.shape.slots (f.args ++ (f.locals ++ us')), world := E.world }
  have hF : E.Alike c.params.length F :=
    ⟨rfl, rfl, fun i hl => by rw [has]; show (_ ++ _)[i]? = _; rw [List.getElem?_append_left (by omega), List.getElem?_append_left (by omega)],
      fun i hl => by rw [hps]; show (_ ++ _)[i]? = _; rw [List.getElem?_append_left hl, List.getElem?_append_left hl]⟩
  rw [hi] at hslots hfit
  obtain ⟨husok, hbuild⟩ := slotsOf_sound hF hr.newsOk hslots
  have hslotsOk : AllOk E w.news.length (f.args ++ (f.locals ++ us')) := by
    intro v hv
    simp only [List.mem_append] at hv
    rcases hv with hv | hv | hv
    · exact hf.args v hv
    · exact hf.locals v hv
    · exact husok v hv
  obtain ⟨hheld, hfill⟩ := fitAll_sound hfit hok hslotsOk
  have hFfits : ArgsOk F.image F.world.heap F.params F.args := hfits.append hheld
  obtain ⟨as, vs, known⟩ := st
  have hstate' := hstate
  unfold HeadShape.state at hstate'
  split at hstate'
  case h_2 => cases hstate'
  rename_i all known' hstart
  split at hstate'
  case isTrue => cases hstate'
  rename_i hplain
  simp only [List.any_eq_true, not_exists, not_and, Bool.not_eq_true] at hplain
  cases hstate'
  obtain ⟨_, hden, hallok⟩ := start_sound (E := F) hFfits hstart
  have hden : all.map (SVal.den F) = args.map (SVal.den E) ++ held E l.shape.slots (f.args ++ (f.locals ++ us')) := hden
  have h1 : (all.take c.params.length).map (SVal.den F) = args.map (SVal.den E) := by rw [List.map_take, hden, ← hlen]; simp
  have h2 : (all.drop c.params.length).map (SVal.den F) = held E l.shape.slots (f.args ++ (f.locals ++ us')) := by rw [List.map_drop, hden, ← hlen]; simp
  obtain ⟨h3, h4⟩ := hfill F hF _ h2 (fun v hv => hallok _ v (List.mem_of_mem_drop hv))
  generalize hvs : fill l.shape.slots (all.drop c.params.length) = vs at h3 h4 hstate hplain
  have hvlen : vs.length = f.args.length + (f.locals.length + us'.length) := by have := congrArg List.length h3; simpa using this
  have h5 : (vs.take m.params.length).map (SVal.den F) = f.args.map (SVal.den E) := by rw [List.map_take, h3, ← hlargs]; simp
  have h6 : (vs.drop m.params.length).map (SVal.den F) = (f.locals ++ us').map (SVal.den E) := by rw [List.map_drop, h3, ← hlargs]; simp
  have h7 : ((vs.drop m.params.length).take m.locals.length).map (SVal.den F) = f.locals.map (SVal.den E) := by rw [List.map_take, h6, ← hllocals]; simp
  have h8 : ((vs.drop m.params.length).drop m.locals.length).map (SVal.den F) = us'.map (SVal.den E) := by rw [List.map_drop, h6, ← hllocals]; simp
  obtain ⟨b1, b2, b3⟩ := hbuild _ (fun v hv => hplain v (List.mem_of_mem_drop (List.mem_of_mem_drop hv))) h8 (fun v hv => h4 v (List.mem_of_mem_drop (List.mem_of_mem_drop hv)))
  exact ⟨F, _, vs, known, {
    image := hi, world := rfl, rule := rfl, params := rfl, fits := hFfits, state := hstate, passed := h1
    sizes := by rw [List.length_take, hvlen, hlargs]; omega
    frame := by simp only [SFrame.den, h5, h7, hstack, hmethod, hcode, hpc, List.map_nil]
    ok := by rw [b1]; exact h4
    rep := rep_again hF hr hwrites hstatics b1 b2 b3
    invariant := hinv, measure := hmeas, low := hlow }⟩

theorem arriving_sound (hi : p.image = E.image) (hE : E.world.Ok E.image) {c : Contract} {cuts : List Cut} {m : Method} {code : Code} {args : List SVal}
    {ps : List Kind} {us : List Value} (hps : E.params = c.params ++ ps) (has : E.args = args.map (SVal.den E) ++ us)
    (hfits : ArgsOk E.image E.world.heap c.params (args.map (SVal.den E)))
    {last : Option (Nat × Term)} {f : SFrame} {w : SWorld} {V : World} (hr : Rep E w V) (ha : AllOk E w.news.length args) (hf : f.Ok E w.news.length)
    (h : (arriving c cuts p m code E.params args last f w).holds E) :
    ∃ (j : Nat) (l : Cut) (n : Int) (F : Env) (as vs : List SVal) (known : Term), cuts[j]? = some l ∧
      AtLoop c p m code l (args.map (SVal.den E)) E.world V (f.den E) n F as vs known ∧ ∀ i t, last = some (i, t) → i ≤ j ∧ (i = j → n < E.int t) := by
  unfold arriving at h
  split at h
  · exact h.elim
  rename_i j l hl
  obtain ⟨_, hget, hpc⟩ := loopAt_sound hl
  split at h
  case isFalse => exact h.elim
  rename_i hlast
  obtain ⟨env, h, henv, hat⟩ := meeting_sound hi hE hps has hfits hr ha hf hpc h
  split at h
  case h_2 => exact h.elim
  rename_i d v t hann
  have hd := (prop_mkAnd E _ _).mp h
  have hv := (prop_mkAnd E _ _).mp hd.2
  have ht := (prop_mkAnd E _ _).mp hv.2
  obtain ⟨hinv, x, hx, hxn⟩ := (annotation_sound henv hann).1 hd.1
  obtain ⟨F, as, vs, known, hloop⟩ := hat (E.int t) (hinv.mpr hv.1) ⟨x, hx, hxn⟩ (by have := ht.1; rw [prop_mkLe] at this; simpa [Env.int] using this)
  refine ⟨j, l, E.int t, F, as, vs, known, by simpa using hget, hloop, ?_⟩
  intro i t0 he
  subst he
  refine ⟨by simpa using hlast, fun hij => ?_⟩
  have := ht.2
  simp only [hij, ite_true, prop_mkLt] at this
  exact this
end

/-- What every start of the rule gives. -/
structure Begun (c : Contract) (p : Program) (args : List Value) (W : World) : Prop where
  world : W.Ok p.image
  fits : ArgsOk p.image W.heap c.params args
  this : (p.image.method p.image.entry).any (!·.isStatic) = true → args.head? ≠ some (.ref none)
  requires : Selvage.Holds (c.read p.image ⟨args, W.heap, W.heap, none, W.texts⟩) none c.requires

/-- `EndsAs` for a run that goes on in the world `V`. What the rule says about the time before the call is still read from `W`. -/
def EndsFrom (c : Contract) (p : Program) (args : List Value) (W V : World) (frame : Frame) : Option (Option Exn) → Prop
  | some none => ∃ v w', Ends p frame V (.returned v w') ∧
      Selvage.Holds (c.read p.image ⟨args, W.heap, w'.heap, v, W.texts⟩) (resultVal c.returns v) c.ensures
  | some (some e) => ∃ w', Ends p frame V (.threw e w')
  | none => False

theorem EndsFrom.start {c : Contract} {p : Program} {args : List Value} {W : World} {g : Frame} : ∀ {o}, EndsFrom c p args W W g o → EndsAs c p args W g o
  | some none, h => h
  | some (some _), h => h
  | none, h => h

/-- The run from here ends as asked, or it comes to a head. -/
def Goes (c : Contract) (asked : Asked) (cuts : List Cut) (p : Program) (m : Method) (code : Code) (args : List Value) (W V : World) (g : Frame)
    (next : Nat → Int → Prop) : Prop :=
  EndsFrom c p args W V g (outcome (c.read p.image ⟨args, W.heap, W.heap, none, W.texts⟩) asked none) ∨
  ∃ (j : Nat) (l : Cut) (n : Int) (g' : Frame) (V' : World) (F : Env) (as vs : List SVal) (known : Term), cuts[j]? = some l ∧
    AtLoop c p m code l args W V' g' n F as vs known ∧ next j n ∧ ∀ r, Ends p g' V' r → Ends p g V r

theorem ran_goes {E : Env} {p : Program} (hi : p.image = E.image) (hE : E.world.Ok E.image) {c : Contract} {asked : Asked} {cuts : List Cut} {m : Method} {code : Code}
    {args : List SVal} {ps : List Kind} {us : List Value} (hps : E.params = c.params ++ ps) (has : E.args = args.map (SVal.den E) ++ us)
    (hfits : ArgsOk E.image E.world.heap c.params (args.map (SVal.den E)))
    (hok : ∀ n, AllOk E n args) {last : Option (Nat × Term)} {e : Option Exn} {n : Nat} {g : Frame} {V : World}
    (he : outcome (c.read E.image ⟨args.map (SVal.den E), E.world.heap, E.world.heap, none, E.world.texts⟩) asked none = some e)
    (h : Ran E p (raising e) (arriving c cuts p m code E.params args last) (closing c p E.params args e) n g V) :
    Goes c asked cuts p m code (args.map (SVal.den E)) E.world V g fun j n => ∀ i t, last = some (i, t) → i ≤ j ∧ (i = j → n < E.int t) := by
  unfold Goes
  rw [hi, he]
  cases h with
  | returned v w' W' h1 h2 h3 h4 h5 =>
    obtain ⟨rfl, h⟩ := closing_sound hi hE hok h2 h3 h5
    exact .inl ⟨_, W', h1, by rw [hi]; exact h⟩
  | threw x w' W' h1 _ _ h =>
    unfold raising at h
    split at h
    · rename_i hx; subst hx; exact .inl ⟨W', h1⟩
    · exact h.elim
  | cut f' w' W' h1 h2 h3 h4 h5 =>
    obtain ⟨j, l, n, F, as, vs, known, h6, h7, h8⟩ := arriving_sound hi hE hps has hfits h2 (hok _) h3 h5
    exact .inr ⟨j, l, n, _, W', F, as, vs, known, h6, h7, h8, h1⟩

theorem firstVC_sound {c : Contract} {asked : Asked} {cuts : List Cut} {p : Program} {fuel : Nat} {args : List Value} {W : World} (s : Begun c p args W)
    (h : ∀ E, (firstVC c asked cuts p fuel).holds E) :
    ∃ m code frame, p.image.method p.image.entry = some m ∧ assoc p.codes p.image.entry = some code ∧ enter p p.image.entry args = some frame ∧
      Goes c asked cuts p m code args W W frame fun _ _ => True := by
  have h := h { image := p.image, params := c.params, args := args, world := W }
  generalize hEdef : ({ image := p.image, params := c.params, args := args, world := W } : Env) = E at h
  have hi : p.image = E.image := by rw [← hEdef]
  have hparams : c.params = E.params := by rw [← hEdef]
  have hargs : args = E.args := by rw [← hEdef]
  have hworld : W = E.world := by rw [← hEdef]
  have hE : E.world.Ok E.image := by rw [← hEdef]; exact s.world
  have hfits : ArgsOk E.image E.world.heap E.params E.args := by rw [← hEdef]; exact s.fits
  unfold firstVC firstWith at h
  simp only [Ending.whole] at h
  split at h
  case h_2 => exact h.elim
  rename_i vs known m code hstart hm hcode
  rw [hparams] at hstart h
  obtain ⟨hknown, hden, hok⟩ := start_sound hfits hstart
  have hthis := s.this
  have hreq := s.requires
  rw [hargs, ← hden] at hthis
  rw [hargs, ← hden, hworld, hi] at hreq
  obtain ⟨e, w, he, hr, hw, h⟩ := opening_sound hi hE hknown hok (fun hs => hthis (by simp [hm, hs])) hreq h
  obtain ⟨f, hf, hfok, h⟩ := enterVC_sound (hok w.news.length) h
  refine ⟨m, code, f.den E, hm, hcode, by rw [hargs, ← hden]; exact hf, ?_⟩
  have := ran_goes (ps := []) (us := []) hi hE (by rw [hparams]; simp) (by rw [hden]; simp) (by rw [hden, hparams]; exact hfits) hok he
    (runX_sound hi hE (fun r hr => by subst hEdef; cases hr) fuel hr hfok h)
  rw [hargs, ← hden, hworld]
  rcases this with h | ⟨j, l, n, g, V, F, as, us, k, h1, h2, _, h3⟩
  · exact .inl h
  · exact .inr ⟨j, l, n, g, V, F, as, us, k, h1, h2, trivial, h3⟩

theorem roundVC_sound {c : Contract} {asked : Asked} {cuts : List Cut} {p : Program} {fuel : Nat} {args : List Value} {W V : World} (s : Begun c p args W)
    {m : Method} {code : Code} (hm : p.image.method p.image.entry = some m) (hcode : assoc p.codes p.image.entry = some code)
    {i : Nat} {l : Cut} (hl : cuts[i]? = some l) {n : Int} {g : Frame} {E : Env} {as vs : List SVal} {known : Term}
    (hg : AtLoop c p m code l args W V g n E as vs known) (h : ∀ E, (roundVC c asked cuts p fuel i).holds E) :
    Goes c asked cuts p m code args W V g fun j n' => i ≤ j ∧ (i = j → n' < n) := by
  have h := h E
  have hi := hg.image
  have hworld := hg.world
  have hE : E.world.Ok E.image := by rw [← hi, ← hworld]; exact s.world
  have hlen := s.fits.length
  unfold roundVC roundWith at h
  simp only [Ending.whole, hm, hcode, hl, hg.state, hg.params] at h
  have hstate := hg.state
  unfold HeadShape.state at hstate
  split at hstate
  case h_2 => cases hstate
  rename_i all known' hstart
  split at hstate
  case isTrue => cases hstate
  simp only [Option.some.injEq, Prod.mk.injEq] at hstate
  obtain ⟨hall, _, hknown'⟩ := hstate
  subst hknown'
  rw [hg.params] at hstart
  obtain ⟨hknown, hden, hok⟩ := start_sound hg.fits hstart
  have hasok : ∀ n, AllOk E n as := fun n v hv => by rw [← hall] at hv; exact hok n v (List.mem_of_mem_take hv)
  have hthis := s.this
  have hreq := s.requires
  rw [← hg.passed] at hthis
  rw [← hg.passed, hworld, hi] at hreq
  obtain ⟨e, w, he, hr, hw, h⟩ := opening_sound hi hE hknown hasok (fun hs => hthis (by simp [hm, hs])) hreq h
  generalize hnews : buildAll l.shape.news ((vs.drop m.params.length).drop m.locals.length) = news at h
  have hrep := hg.rep
  have hvsok := hg.ok
  rw [hnews] at hrep hvsok
  have hr' : Rep E { w with news := news } V := hrep.again rfl hw.2.1 hw.2.2 hr.path (fun r hr' => hr.rule r hr')
  have h1 : AllOk E news.length (vs.take m.params.length) := fun v hv => hvsok v (List.mem_of_mem_take hv)
  have h2 : AllOk E news.length ((vs.drop m.params.length).take m.locals.length) := fun v hv => hvsok v (List.mem_of_mem_drop (List.mem_of_mem_take hv))
  obtain ⟨env, w1, hs1, hr1, h, henv⟩ := observeAll_sound hi hE (result := none) hr' (by
    intro v hv
    simp only [List.mem_append] at hv
    rcases hv with hv | hv | hv
    · exact hasok _ v hv
    · exact h1 v hv
    · exact h2 v hv) (by intro u hu; cases hu) h
  have hframe := hg.frame
  have hgargs : g.args = (vs.take m.params.length).map (SVal.den E) := by rw [hframe]
  have hglocals : g.locals = ((vs.drop m.params.length).take m.locals.length).map (SVal.den E) := by rw [hframe]
  simp only [viewOf, Option.map_none, List.map_append, hg.passed, ← hgargs, ← hglocals] at henv
  split at h
  case h_2 => exact h.elim
  rename_i d v t hann
  have hinv := hg.invariant
  obtain ⟨x, hx, hxn⟩ := hg.measure
  rw [hworld, hi] at hinv hx
  have hd := (annotation_sound henv hann).2 x hinv hx
  obtain ⟨hiff, x', hx', hxn'⟩ := (annotation_sound henv hann).1 hd
  rw [hx] at hx'; cases hx'
  rw [hxn] at hxn'
  have hnt : n = E.int t := by simpa using hxn'
  have hlow := hg.low
  have hholds : E.prop (d.mkAnd (v.mkAnd (Term.mkLe (.lit 0) t))) := by
    rw [prop_mkAnd, prop_mkAnd, prop_mkLe]
    exact ⟨hd, hiff.mp hinv, by simp only [Env.int]; omega⟩
  replace h := h hholds
  have hs2 : w1.Same { w1 with path := learn w1.path (d.mkAnd (v.mkAnd (Term.mkLe (.lit 0) t))) true } := ⟨rfl, rfl, rfl, rfl⟩
  have hnl : w1.news = news := hs1.news
  have hran := runX_sound hi hE (fun r hr => by rw [hg.rule] at hr; cases hr) fuel (hr1.same hs2 (learn_sound hr1.path (by simpa using hholds)))
    ⟨by rw [hnl]; exact h1, by rw [hnl]; exact h2, by intro v hv; cases hv⟩ h
  have hsplit : E.args = as.map (SVal.den E) ++ (all.drop c.params.length).map (SVal.den E) := by rw [← hden, ← hall, ← List.map_append, List.take_append_drop]
  have := ran_goes hi hE hg.params.symm hsplit (by rw [hg.passed, ← hi, ← hworld]; exact s.fits) hasok he hran
  rw [hg.passed, ← hworld] at this
  have hfr : SFrame.den E ⟨m, code, vs.take m.params.length, (vs.drop m.params.length).take m.locals.length, [], l.loop.head⟩ = g := by rw [hframe]; rfl
  rw [hfr] at this
  rcases this with h | ⟨j, l', n', g', V', F, as', us', k, h1, h2, h3, h4⟩
  · exact .inl h
  · exact .inr ⟨j, l', n', g', V', F, as', us', k, h1, h2, by have := h3 i t rfl; rw [hnt]; exact this, h4⟩

theorem EndsFrom.before {c : Contract} {p : Program} {args : List Value} {W V V' : World} {g g' : Frame} {o : Option (Option Exn)}
    (h : ∀ r, Ends p g' V' r → Ends p g V r) (he : EndsFrom c p args W V' g' o) : EndsFrom c p args W V g o := by
  match o, he with
  | some none, ⟨v, w', h1, h2⟩ => exact ⟨v, w', h _ h1, h2⟩
  | some (some e), ⟨w', he⟩ => exact ⟨w', h _ he⟩

/-- Every round makes the measure smaller or goes on to a later loop, so the run ends. -/
theorem loop_ends {c : Contract} {asked : Asked} {cuts : List Cut} {p : Program} {fuel : Nat} {args : List Value} {W : World} (s : Begun c p args W)
    {m : Method} {code : Code} (hm : p.image.method p.image.entry = some m) (hcode : assoc p.codes p.image.entry = some code)
    (h : ∀ i, i < cuts.length → ∀ E, (roundVC c asked cuts p fuel i).holds E) (i : Nat) (l : Cut) (hl : cuts[i]? = some l) (n : Int) (g : Frame) (V : World)
    (E : Env) (as vs : List SVal) (known : Term) (hg : AtLoop c p m code l args W V g n E as vs known) :
    EndsFrom c p args W V g (outcome (c.read p.image ⟨args, W.heap, W.heap, none, W.texts⟩) asked none) := by
  have hlt : i < cuts.length := by
    rcases Nat.lt_or_ge i cuts.length with h | h
    · exact h
    · rw [List.getElem?_eq_none h] at hl; cases hl
  rcases roundVC_sound s hm hcode hl hg (h i hlt) with h' | ⟨j, l', n', g', V', F, as', us', k, h1, h2, h3, h4⟩
  · exact h'
  · have hlow := h2.low
    have : cuts.length - j < cuts.length - i ∨ cuts.length - j = cuts.length - i ∧ n'.toNat < n.toNat := by
      rcases Nat.lt_or_ge i j with hij | hij
      · left; omega
      · have e : i = j := by omega
        have := h3.2 e
        right; exact ⟨by rw [e], by omega⟩
    exact (loop_ends s hm hcode h j l' h1 n' g' V' F as' us' k h2).before h4
termination_by (cuts.length - i, n.toNat)
decreasing_by
  rcases this with h | ⟨h, h'⟩
  · exact Prod.Lex.left _ _ h
  · rw [h]; exact Prod.Lex.right _ h'

theorem allVC_sound {c : Contract} {asked : Asked} {cuts : List Cut} {p : Program} {fuel : Nat} (h : ∀ vc ∈ allVC c asked cuts p fuel, ∀ E, vc.holds E) :
    HoldsT c asked p := by
  intro args W hW hA hthis hreq
  have s : Begun c p args W := ⟨hW, hA, hthis, hreq⟩
  obtain ⟨m, code, frame, hm, hcode, hf, hgo⟩ := firstVC_sound s (h _ (List.mem_cons_self ..))
  refine ⟨frame, hf, EndsFrom.start ?_⟩
  rcases hgo with h' | ⟨j, l, n, g, V, F, as, vs, k, h1, h2, _, h4⟩
  · exact h'
  · refine (loop_ends (fuel := fuel) s hm hcode (fun i hi => h _ ?_) j l h1 n g V F as vs k h2).before h4
    exact List.mem_cons_of_mem _ (List.mem_map.mpr ⟨i, List.mem_range.mpr hi, rfl⟩)

/-- The conditions of a rule with exceptions, loops or both give the rule. -/
theorem throwing {c : Contract} {asked : Asked} {cuts : List Cut} {body : Image} {p : Program} {fuel : Nat} (hload : load body = some p)
    (hvalid : p.valid = true) (htypes : (body.method body.entry).any (fun m => m.params == c.params && m.returns == c.returns) = true)
    (h : ∀ vc ∈ allVC c asked cuts p fuel, ∀ E, vc.holds E) : c.Throwing asked body :=
  ⟨p, hload, hvalid, htypes, allVC_sound h⟩

/-- The same for a rule without exceptions; its statement does not mention the loops. -/
theorem looping {c : Contract} {cuts : List Cut} {body : Image} {p : Program} {fuel : Nat} (hload : load body = some p)
    (hvalid : p.valid = true) (htypes : (body.method body.entry).any (fun m => m.params == c.params && m.returns == c.returns) = true)
    (h : ∀ vc ∈ allVC c [] cuts p fuel, ∀ E, vc.holds E) : c.Obligation body := by
  obtain ⟨q, h1, h2, h3, h4⟩ := throwing hload hvalid htypes h
  exact ⟨q, h1, h2, h3, h4.plain⟩

end Selvage.Program
