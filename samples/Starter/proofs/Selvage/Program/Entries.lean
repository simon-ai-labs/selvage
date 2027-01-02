import Selvage.Program.Loop

/-!
# Conditions over entries where a loop has an invariant (issue 580)

`Rule.lean` says what `xs.Take(n).All(x => …)` means. Here that value becomes a term: `Term.every` says that the condition holds at every position below the
bound. A rule without an invariant is proven with a position that stands for any other one (`Loop.lean`); at the head of a loop that is not enough, because what
holds for the entries passed so far is known there and has to be shown again for one entry more. `Instances.lean` removes the terms before `omega` sees them.
-/

namespace Selvage.Program
open Selvage

/-! ## The condition for one entry -/

/-- What a field of this reference holds. -/
def fieldValue (l : Loc) (f : Field) : Option SVal :=
  match f.kind with
  | .bool => some (.i32 (.flag (.eq (.field l f.token) (.lit 1))))
  | .int32 => some (.i32 (.field l f.token))
  | .int64 => some (.i64 (.field l f.token))
  | .num t => some (if t.wide then .i64 (.field l f.token) else .i32 (.field l f.token))
  | .ref _ | .items _ _ => some (.loc (.field l f.token))
  | .big | .dec => some (.big (.field l f.token))
  | .single | .double | .other | .builder => none

/-- The value along these fields, and that no reference on the way is null. Unlike `derefVC` this makes no path, because it stands below `Term.every`. -/
def walk (i : Image) (params : List Kind) : SVal → List Nat → Option (Term × SVal)
  | v, [] => some (.tt, v)
  | .loc l, f :: fs => match i.field f, (locClass i params l).bind i.cls with
    | some fd, some c => if c.bases.contains fd.owner then match fieldValue l fd with
        | some v => (walk i params v fs).map fun r => ((isNull l).mkNot.mkAnd r.1, r.2)
        | none => none
      else none
    | _, _ => none
  | _, _ :: _ => none

/-- The place as the call sees it. An entry itself has none. -/
def Place.outer (q : Place) : Option Place :=
  match q.root with
  | .arg (n + 2) => some { q with root := .arg n }
  | .arg _ => none
  | .result => some q
def Observation.outer : Observation → Option Observation
  | .value q ty => q.outer.map (.value · ty)
  | .isNull q => q.outer.map .isNull
  | .same q r => match q.outer, r.outer with
    | some q, some r => some (.same q r)
    | _, _ => none
  | .joined _ _ | .asked _ _ _ | .entry .. => none

def ofEntry (i : Image) (params : List Kind) (x : SVal) : Observation → Option (Ty × Option (Term × Term))
  | .value q ty => if q.outer.isSome then none else match walk i params x q.fields with
    | some (d, v) => (valueTerm ty v).map fun t => (ty, some (d, t))
    | none => none
  | .isNull q => if q.outer.isSome then none else match walk i params x q.fields with
    | some (d, v) => (sameTerm v .null).map fun t => (.bool, some (d, t))
    | none => none
  | _ => none

def steady : Ty × Option (Term × Term) → Bool
  | (_, none) => true
  | (_, some (d, t)) => d.fixed && t.fixed

/-- What the condition reads: of the call as it was observed outside, of the entry as terms about the current position. -/
def conditionEnv (i : Image) (params : List Kind) (x : SVal) : List Observation → List (Ty × Option (Term × Term)) → Option (List (Ty × Option (Term × Term)))
  | [], _ => some []
  | o :: os, env => match o.outer, env with
    | some _, e :: env => if steady e then (conditionEnv i params x os env).map (e :: ·) else none
    | some _, [] => none
    | none, env => match ofEntry i params x o, conditionEnv i params x os env with
      | some e, some es => some (e :: es)
      | _, _ => none

section
variable {E : Env}

theorem fieldValue_sound (hE : E.world.Ok E.image) {l : Loc} {a f : Nat} {fd : Field} {exact : Option Nat} {types : List Nat} {values : Nat → Value} {v : SVal}
    (hf : E.image.field f = some fd) (hl : E.loc l = some a) (ho : E.world.heap[a]? = some (.inst exact types values)) (h : fieldValue l fd = some v) :
    v.den E = values f ∧ ∀ n, v.Ok E n := by
  have hh : (readBase l fd ⟨[], [], [], [], [], none⟩ fun u _ => .done (if u = v then .tt else .ff)).holds E := by
    unfold fieldValue at h; unfold readBase
    generalize fd.kind = kind at h
    cases kind <;> cases h <;> simp only [firstRead, List.contains_nil, Bool.false_eq_true, ite_false, ite_true, VC.holds, Env.prop] <;> intros <;> trivial
  obtain ⟨u, _, _, _, h1, h2, h3⟩ := readBase_sound hE hf hl ho hh
  split at h3
  · rename_i e; subst e; exact ⟨h1, h2⟩
  · simp only [VC.holds, Env.prop] at h3

theorem load_inst {i : Image} {heap : List Obj} {a f : Nat} {fd : Field} {exact : Option Nat} {types : List Nat} {values : Nat → Value}
    (hf : i.field f = some fd) (ho : heap[a]? = some (.inst exact types values)) (ht : types.contains fd.owner = true) : i.step heap a f = some (values f) := by
  simp only [Image.step, ho, Image.load, hf, ht, ite_true]

/-- The objects from before the call are as they were. -/
def Keeps (E : Env) (W : World) : Prop := ∀ a, a < E.world.heap.length → ∀ f, E.image.step W.heap a f = E.image.step E.world.heap a f

theorem walk_sound (hE : E.world.Ok E.image) {W : World} (hk : Keeps E W) (old : Bool) : ∀ {fs : List Nat} {v u : SVal} {d : Term},
    (∀ n, v.Ok E n) → walk E.image E.params v fs = some (d, u) →
    (E.prop d → deref E.image (if old then E.world.heap else W.heap) (v.den E) fs = some (u.den E) ∧ ∀ n, u.Ok E n) ∧
      (¬ E.prop d → deref E.image (if old then E.world.heap else W.heap) (v.den E) fs = none)
  | [], v, u, d, hv, h => by
    simp only [walk, Option.some.injEq, Prod.mk.injEq] at h; obtain ⟨rfl, rfl⟩ := h
    exact ⟨fun _ => ⟨by simp [deref], hv⟩, fun h => (h (by simp [Env.prop])).elim⟩
  | f :: fs, v, u, d, hv, h => by
    unfold walk at h
    split at h
    · rename_i e; cases e
    · rename_i l f' fs' e; cases e
      split at h
      case h_2 => cases h
      rename_i fd c hf hc
      split at h
      case isFalse => cases h
      rename_i hown
      split at h
      case h_2 => cases h
      rename_i v' hv'
      obtain ⟨⟨d', u'⟩, hwalk, he⟩ := Option.map_eq_some_iff.mp h
      simp only [Prod.mk.injEq] at he; obtain ⟨rfl, rfl⟩ := he
      simp only [prop_mkAnd, prop_mkNot, isNull_iff, SVal.den]
      cases hl : E.loc l with
      | none => exact ⟨fun h => (h.1 rfl).elim, fun _ => by simp [deref]⟩
      | some a =>
        obtain ⟨exact, types, values, ho, hsub, _⟩ := known_inst (hv 0) hl hc
        obtain ⟨hden, hok⟩ := fieldValue_sound hE hf hl ho hv'
        have hstep : E.image.step (if old then E.world.heap else W.heap) a f = some (values f) := by
          have h0 := load_inst (i := E.image) hf ho (by simpa using hsub _ (by simpa using hown))
          cases old
          · simp only [Bool.false_eq_true, ite_false]; rw [hk a (List.getElem?_eq_some_iff.mp ho).1]; exact h0
          · exact h0
        obtain ⟨h1, h2⟩ := walk_sound hE hk old hok hwalk
        simp only [deref, hstep, ← hden]
        exact ⟨fun h => h1 h.2, fun h => h2 fun h' => h ⟨by simp, h'⟩⟩
    · cases h

theorem ofEntry_sound (hE : E.world.Ok E.image) {W : World} (hk : Keeps E W) {x : SVal} (hx : ∀ n, x.Ok E n) {o : Observation}
    {t : Ty × Option (Term × Term)} (h : ofEntry E.image E.params x o = some t) (args : List Value) (r : Option Value) (texts : Texts) :
    ObsRep E t (o.read E.image ⟨x.den E :: x.den E :: args, E.world.heap, W.heap, r, texts⟩) := by
  have start {q : Place} (hq : ¬ q.outer.isSome = true) : q.at E.image ⟨x.den E :: x.den E :: args, E.world.heap, W.heap, r, texts⟩ =
      deref E.image (if q.old then E.world.heap else W.heap) (x.den E) q.fields := by
    unfold Place.outer at hq; unfold Place.at
    split at hq
    · simp at hq
    · rename_i n hne hroot
      rw [hroot]
      rcases n with _ | _ | n
      · rfl
      · rfl
      · exact (hne n rfl).elim
    · simp at hq
  cases o with
  | value q ty =>
    simp only [ofEntry] at h
    split at h
    · cases h
    rename_i hq
    split at h
    case h_2 => cases h
    rename_i d v hwalk
    obtain ⟨t', ht, rfl⟩ := Option.map_eq_some_iff.mp h
    obtain ⟨h1, h2⟩ := walk_sound hE hk q.old hx hwalk
    simp only [Observation.read, start hq]
    refine ⟨fun hd => ?_, fun hd => by rw [h2 hd]; exact missing_ty ty⟩
    obtain ⟨h1, hok⟩ := h1 hd
    obtain ⟨y, hy, hyr⟩ := valueTerm_sound (hok 0) ht
    rw [h1]; simpa [hy] using hyr
  | isNull q =>
    simp only [ofEntry] at h
    split at h
    · cases h
    rename_i hq
    split at h
    case h_2 => cases h
    rename_i d v hwalk
    obtain ⟨t', ht, rfl⟩ := Option.map_eq_some_iff.mp h
    obtain ⟨h1, h2⟩ := walk_sound hE hk q.old hx hwalk
    simp only [Observation.read, start hq]
    refine ⟨fun hd => ?_, fun hd => by rw [h2 hd]; exact missing_ty .bool⟩
    obtain ⟨h1, hok⟩ := h1 hd
    obtain ⟨a, b, hv, hb, hab⟩ := same_sound (hok 0) (n := 0) (u := .null) trivial ht
    simp only [SVal.den, Value.ref.injEq] at hb; subst hb
    rw [h1, hv]; exact ⟨_, rfl, by rw [← hab]; cases a <;> simp⟩
  | same | joined | asked | entry => simp only [ofEntry] at h; cases h

theorem outer_read {o o' : Observation} (h : o.outer = some o') (i : Image) (v : View) (x y : Value) :
    o.read i { v with args := x :: y :: v.args } = o'.read i v := by
  have place {q q' : Place} (h : q.outer = some q') : q.at i { v with args := x :: y :: v.args } = q'.at i v := by
    unfold Place.outer at h
    split at h
    · rename_i n hroot; cases h; simp only [Place.at, hroot, List.getElem?_cons_succ]
    · cases h
    · rename_i hroot; cases h; simp only [Place.at, hroot]
  cases o with
  | value q ty => obtain ⟨q', hq, rfl⟩ := Option.map_eq_some_iff.mp h; simp only [Observation.read, place hq]
  | isNull q => obtain ⟨q', hq, rfl⟩ := Option.map_eq_some_iff.mp h; simp only [Observation.read, place hq]
  | same q r =>
    simp only [Observation.outer] at h
    split at h
    · rename_i q' r' hq hr; cases h; simp only [Observation.read, place hq, place hr]
    · cases h
  | joined | asked | entry => cases h

theorem obs_at {e : Ty × Option (Term × Term)} {v : Val} (hs : steady e = true) (h : ObsRep E e v) (i : Nat) (junk : Nat → Value) : ObsRep (E.at i junk) e v := by
  obtain ⟨ty, o⟩ := e
  cases o with
  | none => exact h
  | some dt =>
    obtain ⟨d, t⟩ := dt
    simp only [steady, Bool.and_eq_true] at hs
    obtain ⟨_, hd⟩ := term_fixed E i junk d hs.1
    obtain ⟨ht, hp⟩ := term_fixed E i junk t hs.2
    simp only [ObsRep, hd]
    refine ⟨fun h' => ?_, h.2⟩
    have := h.1 h'
    cases ty <;> simp only [ValRep, ht, hp] at this ⊢ <;> exact this

/-- The observations of the condition, at the position `i`. -/
theorem conditionEnv_sound (hE : E.world.Ok E.image) {W : World} {i : Nat} {junk : Nat → Value} (hk : Keeps E W) {x : SVal}
    (hx : ∀ n, x.Ok (E.at i junk) n) {args : List Value} {r : Option Value} {texts : Texts} : ∀ {os : List Observation} {env env' : List (Ty × Option (Term × Term))},
    EnvRep E env ((os.filterMap Observation.outer).map (·.read E.image ⟨args, E.world.heap, W.heap, r, texts⟩)) → conditionEnv E.image E.params x os env = some env' →
    EnvRep (E.at i junk) env' (os.map (·.read E.image ⟨x.den (E.at i junk) :: x.den (E.at i junk) :: args, E.world.heap, W.heap, r, texts⟩))
  | [], _, _, _, h => by simp only [conditionEnv, Option.some.injEq] at h; subst h; exact .nil
  | o :: os, env, env', henv, h => by
    simp only [conditionEnv] at h
    split at h
    · rename_i o' e env ho
      simp only [List.filterMap_cons, ho, List.map_cons] at henv
      split at h
      case isFalse => cases h
      rename_i hs
      obtain ⟨es, hes, rfl⟩ := Option.map_eq_some_iff.mp h
      cases henv with
      | cons h1 h2 =>
        refine .cons ?_ (conditionEnv_sound hE hk hx h2 hes)
        have := outer_read ho E.image ⟨args, E.world.heap, W.heap, r, texts⟩ (x.den (E.at i junk)) (x.den (E.at i junk))
        simp only at this ⊢; rw [this]; exact obs_at hs h1 i junk
    · cases h
    · rename_i ho
      simp only [List.filterMap_cons, ho] at henv
      split at h
      case h_2 => cases h
      rename_i e es he hes
      cases h
      exact .cons (ofEntry_sound (E := E.at i junk) hE hk hx he args r texts) (conditionEnv_sound hE hk hx henv hes)
end

/-! ## The value of the clause -/

section
variable (params : List Kind) (p : Program)

/-- The bound, and the condition under which it is a number. Without one, all entries count. -/
def belowVC (args : List SVal) (result : Option SVal) (l : Loc) (w : SWorld) (k : Option (Term × Term) → SWorld → VC) : Option Observation → VC
  | none => k (some (.tt, .len l)) w
  | some o => observeVC params p args result w (fun e w => match e with
    | (.int32, b) => k b w
    | _ => .fail) o

/-- `Items.read` for a condition about the entries of one array or list. -/
def clauseVC (args : List SVal) (result : Option SVal) (it : Items) (w : SWorld) (k : Ty × Option (Term × Term) → SWorld → VC) : VC :=
  if it.anyOrder = true ∨ it.left ≠ it.right ∨ w.writes ≠ [] then .fail else
  placeVC params p args result it.left w fun v w => match v with
    | none => k (if it.count then .int32 else .bool, none) w
    | some .null => k (if it.count then (.int32, none) else (.bool, some (.tt, .tt))) w
    | some (.loc l) => match (locItems p.image params l).bind fun e => itemValue l e.2 with
      | some (x, _) => if l.fixed = true then belowVC params p args result l w (fun below w =>
          observeAll params p args result (it.observe.filterMap Observation.outer) w fun env w =>
            match (conditionEnv p.image params x it.observe env).bind fun env => translate env none it.same with
            | some (.bool, d, v) => if it.count then (match below with
              | some (ok, n) => k (.int32, some ((isNull l).mkNot.mkAnd ok, .amount l n (d.mkAnd v))) w
              | none => k (.int32, none) w) else match below with
              | some (ok, n) => k (.bool, some ((isNull l).mkOr ok, (isNull l).mkOr (.every l n (d.mkAnd v)))) w
              | none => k (.bool, some (isNull l, .tt)) w
            | _ => .fail) it.upTo else .fail
      | none => .fail
    | some _ => .fail

def clausesVC (args : List SVal) (result : Option SVal) : List Items → SWorld → (List (Ty × Option (Term × Term)) → SWorld → VC) → VC
  | [], w, k => k [] w
  | it :: rest, w, k => clauseVC params p args result it w fun t w => clausesVC args result rest w fun ts w => k (t :: ts) w

/-- Everything a clause reads, in the order of `Contract.read`. -/
def readingVC (args : List SVal) (result : Option SVal) (os : List Observation) (its : List Items) (w : SWorld) (k : List (Ty × Option (Term × Term)) → SWorld → VC) : VC :=
  observeAll params p args result os w fun env w => clausesVC params p args result its w fun more w => k (env ++ more) w
end

section
variable {E : Env} {p : Program} (hi : p.image = E.image) (hE : E.world.Ok E.image) {args : List SVal} {result : Option SVal}

theorem zip_self_all {α : Type} (f : α → α → Bool) (xs : List α) : ((xs.zip xs).all fun e => f e.1 e.2) = xs.all fun x => f x x := by
  induction xs with
  | nil => rfl
  | cons x xs ih => simp only [List.zip_cons_cons, List.all_cons, ih]

theorem zip_self_count {α : Type} (f : α → α → Bool) (xs : List α) : ((xs.zip xs).countP fun e => f e.1 e.2) = xs.countP fun x => f x x := by
  induction xs with
  | nil => rfl
  | cons x xs ih => simp only [List.zip_cons_cons, List.countP_cons, ih]

theorem take_count {α : Type} {f : α → Bool} : ∀ (xs : List α) (m : Nat), (xs.take m).countP f = (List.range xs.length).countP fun i => decide (i < m) && xs[i]?.any f
  | [], m => by simp
  | x :: xs, 0 => by simp
  | x :: xs, m + 1 => by
    rw [List.take_succ_cons, List.countP_cons, take_count xs m, List.length_cons, List.range_succ_eq_map, List.countP_cons, List.countP_map]
    simp [Function.comp_def]

/-- The condition says true exactly if its term holds. -/
theorem truth_of {F : Env} {env : List (Ty × Option (Term × Term))} {v : View} {it : Items} {i : Image} {x y : Value} {d t : Term}
    (henv : EnvRep F env (it.observe.map (·.read i { v with args := x :: y :: v.args }))) (h : translate env none it.same = some (.bool, d, t)) :
    it.entries i v x y = true ↔ F.prop (d.mkAnd t) := by
  have hm := translate_sound (r := none) henv (by intro ty t h; cases h) it.same h
  simp only [Items.entries, prop_mkAnd]
  by_cases hd : F.prop d
  · obtain ⟨z, hz, q, rfl, hq⟩ := hm.1 hd
    rw [hz]; simp [hd, hq]
  · obtain ⟨e, he⟩ := hm.2 hd
    rw [he]; simp [hd]

theorem take_all {α : Type} {f : α → Bool} {xs : List α} {n : Nat} : (xs.take n).all f = true ↔ ∀ i x, i < n → xs[i]? = some x → f x = true := by
  rw [List.all_eq_true]
  constructor
  · intro h i x hi hx
    exact h x (List.mem_iff_getElem?.mpr ⟨i, by rw [List.getElem?_take_of_lt hi]; exact hx⟩)
  · intro h x hx
    obtain ⟨i, hi⟩ := List.mem_iff_getElem?.mp hx
    rw [List.getElem?_take] at hi
    split at hi
    · rename_i hn; exact h i x hn hi
    · cases hi

include hi hE in
theorem belowVC_sound {l : Loc} {it : Items} {w : SWorld} {W : World}
    {k : Option (Term × Term) → SWorld → VC} (hr : Rep E w W) (ha : AllOk E w.news.length args) (hres : OptOk E w.news.length result)
    (h : (belowVC E.params p args result l w k it.upTo).holds E) :
    ∃ b w', w.Same w' ∧ Rep E w' W ∧ (k b w').holds E ∧ ∀ xs, E.items (E.loc l) = xs → match b with
      | none => it.cut E.image (viewOf E args W result) xs = none
      | some (ok, n) => (¬ E.prop ok → it.cut E.image (viewOf E args W result) xs = none) ∧
          (E.prop ok → ∃ m, it.cut E.image (viewOf E args W result) xs = some (xs.take m) ∧ ∀ i : Nat, i < xs.length → (i < m ↔ (i : Int) < E.int n)) := by
  unfold Items.cut
  cases hup : it.upTo with
  | none =>
    rw [hup] at h
    refine ⟨_, w, .refl w, hr, h, fun xs hxs => ⟨fun h => (h (by simp [Env.prop])).elim, fun _ => ⟨xs.length, by simp, fun i hi => ?_⟩⟩⟩
    simp only [Env.int, hxs]; omega
  | some o =>
    rw [hup] at h
    obtain ⟨⟨ty, e⟩, w', h1, h2, h, h3⟩ := observe_sound hi hE hr ha hres h
    simp only at h ⊢
    split at h
    case h_2 => exact h.elim
    rename_i b e; simp only [Prod.mk.injEq] at e; obtain ⟨rfl, rfl⟩ := e
    refine ⟨_, w', h1, h2, h, fun xs hxs => ?_⟩
    have out (h3 : (o.read E.image (viewOf E args W result)).ty ≠ .int32) :
        (match o.read E.image (viewOf E args W result) with | .int32 b => some (xs.take b.toInt.toNat) | _ => none) = none := by
      split
      · rename_i b hb; rw [hb] at h3; exact (h3 rfl).elim
      · rfl
    cases e with
    | none => exact out h3
    | some b =>
      obtain ⟨d, t⟩ := b
      refine ⟨fun hd => out (h3.2 hd), fun hd => ?_⟩
      obtain ⟨b, hb, hn⟩ := h3.1 hd
      rw [hb]
      exact ⟨_, rfl, fun i _ => by rw [hn]; omega⟩

include hi hE in
theorem clauseVC_sound {it : Items} {w : SWorld} {W : World} {k : Ty × Option (Term × Term) → SWorld → VC}
    (hr : Rep E w W) (ha : AllOk E w.news.length args) (hres : OptOk E w.news.length result) (h : (clauseVC E.params p args result it w k).holds E) :
    ∃ t w', w.Same w' ∧ Rep E w' W ∧ (k t w').holds E ∧ ObsRep E t (it.read E.image (viewOf E args W result)) := by
  unfold clauseVC at h
  split at h
  · exact h.elim
  rename_i hc
  simp only [not_or, Bool.not_eq_true, Classical.not_not] at hc
  obtain ⟨ho, hsame, hw⟩ := hc
  obtain ⟨r, w1, hs1, hr1, hok, h, hat⟩ := place_sound hi hE hr ha hres h
  have hat' := hsame ▸ hat
  unfold Items.read
  rw [hat, hat', ho]
  split at h
  · exact ⟨_, w1, hs1, hr1, h, by cases it.count <;> simp [ObsRep, missing, Val.ty]⟩
  · refine ⟨_, w1, hs1, hr1, h, ?_⟩
    simp only [Option.map_some, SVal.den]
    cases it.count
    · exact .sure ⟨true, rfl, by simp [Env.prop]⟩
    · simp [ObsRep, missing, Val.ty]
  case h_4 => exact h.elim
  rename_i l
  split at h
  case h_2 => exact h.elim
  rename_i x known hx
  obtain ⟨⟨lb, e⟩, hitems, hx⟩ := Option.bind_eq_some_iff.mp hx
  simp only at hx
  split at h
  case isFalse => exact h.elim
  rename_i hfix
  rw [hi] at hitems
  have hkn : E.Knows l := hok (.loc l) rfl
  have hw1 : w1.writes = [] := by rw [hs1.writes]; exact hw
  have keeps : Keeps E W := fun a ha f => step_later hr1 hw1 ha f
  obtain ⟨b, w2, hs2, hr2, h, hb⟩ := belowVC_sound hi hE (it := it) hr1 (by rw [hs1.news]; exact ha) (by rw [hs1.news]; exact hres) h
  replace hb := hb _ rfl
  obtain ⟨env, w3, hs3, hr3, h, henv⟩ := observeAll_sound hi hE hr2 (by rw [hs2.news, hs1.news]; exact ha) (by rw [hs2.news, hs1.news]; exact hres) h
  have hs : w.Same w3 := (hs1.trans hs2).trans hs3
  simp only [Option.map_some, SVal.den]
  split at h
  case h_2 => exact h.elim
  rename_i d v htr
  obtain ⟨env', hcond, htr⟩ := Option.bind_eq_some_iff.mp htr
  rw [hi] at hcond
  cases hl : E.loc l with
  | none =>
    have hnull : E.prop (isNull l) := (isNull_iff l).mpr hl
    cases hcount : it.count <;> simp only [hcount, Bool.false_eq_true, ite_true, ite_false] at h ⊢ <;> split at h
    · exact ⟨_, w3, hs, hr3, h, ⟨fun _ => ⟨true, rfl, by simp [hnull]⟩, fun h => (h (by simp [hnull])).elim⟩⟩
    · exact ⟨_, w3, hs, hr3, h, ⟨fun _ => ⟨true, rfl, by simp [Env.prop]⟩, fun h => (h hnull).elim⟩⟩
    · exact ⟨_, w3, hs, hr3, h, ⟨fun hd => by simp [hnull] at hd, fun _ => by simp [missing, Val.ty]⟩⟩
    · exact ⟨_, w3, hs, hr3, h, by simp [ObsRep, missing, Val.ty]⟩
  | some a =>
    obtain ⟨xs, hxs⟩ := hkn.2 _ _ hitems a hl
    have hxs' : W.heap[a]? = some (.items lb e xs) := hr1.arrays a _ _ _ hxs
    have hnull : ¬ E.prop (isNull l) := by rw [isNull_iff, hl]; simp
    have hlist : E.items (E.loc l) = xs := items_eq hl hxs
    rw [hlist] at hb
    have hget (q : Bool) : (if q = true then (viewOf E args W result).before else (viewOf E args W result).after)[a]? = some (.items lb e xs) := by
      cases q
      · exact hxs'
      · exact hxs
    have cond (i : Nat) (hi' : i < xs.length) : Env.prop { E with index := i } (d.mkAnd v) ↔ it.entries E.image (viewOf E args W result) xs[i] xs[i] = true := by
      have hl' : (E.at i E.junk).loc l = some a := by rw [loc_fixed E i E.junk hfix]; exact hl
      obtain ⟨hx1, hx2, _⟩ := itemValue_sound (E := E.at i E.junk) (q := none) hE hl' hitems hxs hi' hx
      have hx1 : x.den (E.at i E.junk) = xs[i] := by rw [show (E.at i E.junk).spot none = i from rfl, List.getElem?_eq_getElem hi'] at hx1; exact (Option.some.inj hx1).symm
      have henv' := conditionEnv_sound (i := i) (junk := E.junk) hE keeps hx2 henv hcond
      rw [hx1] at henv'
      exact (truth_of henv' htr).symm
    simp only [hget, ← hsame]
    cases b with
    | some b =>
      obtain ⟨ok, n⟩ := b
      cases hcount : it.count <;> simp only [hcount, Bool.false_eq_true, ite_true, ite_false] at h ⊢
      · refine ⟨_, w3, hs, hr3, h, fun hd => ?_, fun hd => ?_⟩
        · have hok : E.prop ok := by rw [prop_mkOr] at hd; exact hd.resolve_left hnull
          obtain ⟨m, hcut, hm⟩ := hb.2 hok
          simp only [hcut]
          refine ⟨_, rfl, ?_⟩
          simp only [beq_self_eq_true, Bool.true_and, zip_self_all, prop_mkOr, hnull, false_or, take_all, Env.prop, hlist]
          constructor
          · intro h i hlt hbelow
            rw [cond i hlt]; exact h i _ ((hm i hlt).mpr hbelow) (List.getElem?_eq_getElem hlt)
          · intro h i y hlt hy
            obtain ⟨hlen, rfl⟩ := List.getElem?_eq_some_iff.mp hy
            exact (cond i hlen).mp (h i hlen ((hm i hlen).mp hlt))
        · simp only [hb.1 (fun hok => hd (by rw [prop_mkOr]; exact .inr hok))]; simp [missing, Val.ty]
      · refine ⟨_, w3, hs, hr3, h, fun hd => ?_, fun hd => ?_⟩
        · have hok : E.prop ok := by rw [prop_mkAnd] at hd; exact hd.2
          obtain ⟨m, hcut, hm⟩ := hb.2 hok
          simp only [hcut]
          refine ⟨_, rfl, ?_⟩
          have hlen := (hE.arrays a lb e xs hxs).1
          have hle := List.countP_le_length (p := fun x => it.entries E.image (viewOf E args W result) x x) (l := xs.take m)
          rw [List.length_take] at hle
          rw [zip_self_count (fun x y => it.entries E.image (viewOf E args W result) x y), BitVec.toInt_eq_toNat_of_lt (by rw [BitVec.toNat_ofNat]; omega), BitVec.toNat_ofNat,
            Nat.mod_eq_of_lt (by omega), take_count]
          simp only [Env.int, hlist]
          congr 1
          refine List.countP_congr fun i hi => ?_
          have hi : i < xs.length := List.mem_range.mp hi
          simp only [decide_eq_true_eq, Bool.and_eq_true, List.getElem?_eq_getElem hi, Option.any_some, cond i hi, hm i hi]
        · have hok : ¬ E.prop ok := fun hok => hd (by rw [prop_mkAnd, prop_mkNot]; exact ⟨hnull, hok⟩)
          simp only [hb.1 hok]; simp [missing, Val.ty]
    | none =>
      simp only at hb
      cases hcount : it.count <;> simp only [hcount, Bool.false_eq_true, ite_true, ite_false] at h ⊢
      · refine ⟨_, w3, hs, hr3, h, fun hd => (hnull hd).elim, fun _ => ?_⟩
        simp only [hb]; simp [missing, Val.ty]
      · refine ⟨_, w3, hs, hr3, h, ?_⟩
        simp only [hb]; simp [ObsRep, missing, Val.ty]

include hi hE in
theorem clausesVC_sound : ∀ {its : List Items} {w : SWorld} {W : World} {k : List (Ty × Option (Term × Term)) → SWorld → VC},
    Rep E w W → AllOk E w.news.length args → OptOk E w.news.length result → (clausesVC E.params p args result its w k).holds E →
    ∃ ts w', w.Same w' ∧ Rep E w' W ∧ (k ts w').holds E ∧ EnvRep E ts (its.map (·.read E.image (viewOf E args W result)))
  | [], w, _, _, hr, _, _, h => ⟨[], w, .refl w, hr, h, .nil⟩
  | it :: its, w, W, k, hr, ha, hres, h => by
    simp only [clausesVC] at h
    obtain ⟨t, w1, h1, h2, h, h4⟩ := clauseVC_sound hi hE hr ha hres h
    obtain ⟨ts, w2, h1', h2', h, h4'⟩ := clausesVC_sound h2 (by rw [h1.news]; exact ha) (by rw [h1.news]; exact hres) h
    exact ⟨t :: ts, w2, h1.trans h1', h2', h, .cons h4 h4'⟩

include hi hE in
theorem readingVC_sound {os : List Observation} {its : List Items} {w : SWorld} {W : World} {k : List (Ty × Option (Term × Term)) → SWorld → VC}
    (hr : Rep E w W) (ha : AllOk E w.news.length args) (hres : OptOk E w.news.length result) (h : (readingVC E.params p args result os its w k).holds E) :
    ∃ ts w', w.Same w' ∧ Rep E w' W ∧ (k ts w').holds E ∧
      EnvRep E ts (os.map (·.read E.image (viewOf E args W result)) ++ its.map (·.read E.image (viewOf E args W result))) := by
  obtain ⟨ts, w1, h1, h2, h, h4⟩ := observeAll_sound hi hE hr ha hres h
  obtain ⟨us, w2, h1', h2', h, h4'⟩ := clausesVC_sound hi hE h2 (by rw [h1.news]; exact ha) (by rw [h1.news]; exact hres) h
  exact ⟨_, w2, h1.trans h1', h2', h, h4.append h4'⟩
end

end Selvage.Program
