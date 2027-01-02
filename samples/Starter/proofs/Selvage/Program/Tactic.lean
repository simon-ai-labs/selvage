import Selvage.Program.Count
import Selvage.Program.Traversal
import Selvage.Program.Invariants
import Selvage.Program.Instances
import Selvage.Program.Facts

/-!
# The standard proof about a program (ADR-05)

`sel_program n` proves `Contract.Obligation` for an image. It runs `conditions` and lets the
kernel check that the result is what that function yields. What is left is linear
integer arithmetic for `omega`. For a rule that compares two arrays or lists it guesses a `Loop` from the body and does the same with
`enterLoop` and `aroundLoop`; a body without a loop has to compare them in one call. In any order, it also guesses the loop of every
method that may count, and does the same with `countEnter` and `countAround`.
`sel_outcomes n loops` proves a rule that names exceptions, or whose method has loops with the given
invariants, from `allVC`. `n` bounds the number of instructions on one path. What a path has already asked is looked
up first (`sel_compared`, `sel_answered`), and assumptions that leave a choice are given to `omega` only if it needs them (`sel_omega`). Where `omega` alone does not decide, `sel_ranges` removes the wraps and `sel_facts` adds proven facts about products, quotients and
bits; there is no other strategy, and a statement that is still undecided stays as an open goal.
Wherever `omega` stands in this text, the scripts call `sel_linear`: the same procedure, which gives up when it needs too many constraints.
-/

namespace Selvage.Program
open Lean Meta Elab Tactic

theorem obligation' {c : Contract} {body : Image} {p : Program} {fuel : Nat} {vc : VC} (hload : load body = some p)
    (hvalid : p.valid = true)
    (htypes : (body.method body.entry).any (fun m => m.params == c.params && m.returns == c.returns) = true)
    (hvc : conditions c p fuel = vc) (h : ∀ E, vc.holds E) : c.Obligation body :=
  obligation p fuel hload hvalid htypes fun _ _ _ => hvc ▸ h _

section
variable (E : Env)
theorem int_lit (n : Int) : E.int (.lit n) = n := by simp only [Env.int]
theorem int_add (a b : Term) : E.int (.add a b) = E.int a + E.int b := by simp only [Env.int]
theorem int_sub (a b : Term) : E.int (.sub a b) = E.int a - E.int b := by simp only [Env.int]
theorem int_mul (a b : Term) : E.int (.mul a b) = E.int a * E.int b := by simp only [Env.int]
theorem int_div (a : Term) (k : Int) : E.int (.div a k) = E.int a / k := by simp only [Env.int]
theorem int_mod (a : Term) (k : Int) : E.int (.mod a k) = E.int a % k := by simp only [Env.int]
theorem int_quot (a b : Term) : E.int (.quot a b) = (E.int a).tdiv (E.int b) := by simp only [Env.int]
theorem int_band (a b : Term) : E.int (.band a b) = bitAnd (E.int a) (E.int b) := by simp only [Env.int]
theorem int_wrap32 (a : Term) : E.int (.wrap32 a) = (E.int a + 2147483648) % 4294967296 - 2147483648 := by simp only [Env.int]
theorem int_wrap64 (a : Term) : E.int (.wrap64 a) = (E.int a + 9223372036854775808) % 18446744073709551616 - 9223372036854775808 := by
  simp only [Env.int]
theorem int_uns32 (a : Term) : E.int (.uns32 a) = E.int a % 4294967296 := by simp only [Env.int]
theorem int_uns64 (a : Term) : E.int (.uns64 a) = E.int a % 18446744073709551616 := by simp only [Env.int]
theorem int_dec (a : Term) : E.int (.dec a) = Dec.round (E.int a) := by simp only [Env.int]
open Classical in
theorem int_flag (p : Term) : E.int (.flag p) = if E.prop p then 1 else 0 := by simp only [Env.int]
open Classical in
theorem int_ite (p a b : Term) : E.int (.ite p a b) = if E.prop p then E.int a else E.int b := by simp only [Env.int]
end

/-- What is left of `Env.int` after unfolding is an unknown: an argument, a field, an address, or a place that does not exist
    and whose value does not matter. -/
private def isAtom (e : Lean.Expr) : Bool := e.isAppOfArity ``Env.int 2

/-- Replaces every unknown by a variable, so that `omega` compares names and not terms. -/
elab "sel_unknowns" : tactic => withMainContext do
  let goal ← getMainGoal
  let target ← instantiateMVars (← goal.getType)
  let mut atoms : Array Lean.Expr := #[]
  let mut seen : ExprSet := {}
  let found ← IO.mkRef (#[] : Array Lean.Expr)
  let _ ← Meta.transform target (pre := fun e => do
    if isAtom e then found.modify (·.push e); return .done e else return .continue)
  for e in ← found.get do
    unless seen.contains e do
      seen := seen.insert e
      atoms := atoms.push e
  let (_, goal) ← goal.generalize (atoms.map fun e => { expr := e, xName? := some `x })
  replaceMainGoal [goal]

/-! ## Conditions for every position

The body of a `VC.all` speaks about another position than the rest, so it becomes a goal of its own. -/

def VC.rest : VC → VC
  | .need p v => .need p v.rest
  | .assume p v => .assume p v.rest
  | .fork p a b => .fork p a.rest b.rest
  | .all _ v => v.rest
  | v => v

def VC.bodies : VC → List VC
  | .need _ v | .assume _ v => v.bodies
  | .fork _ a b => a.bodies ++ b.bodies
  | .all b v => b :: v.bodies
  | _ => []

def AllHold (vs : List VC) : Prop := ∀ v ∈ vs, ∀ E, v.holds E

theorem AllHold.nil : AllHold [] := fun _ h => by cases h
theorem AllHold.cons {v : VC} {vs : List VC} (h : ∀ E, v.holds E) (hs : AllHold vs) : AllHold (v :: vs) := fun u hu =>
  (List.mem_cons.mp hu).elim (fun e => e ▸ h) (hs u)

theorem holds_of_parts : ∀ {v : VC}, (∀ E, v.rest.holds E) → AllHold v.bodies → ∀ E, v.holds E := by
  have key : ∀ (v : VC) (E : Env), v.rest.holds E → AllHold v.bodies → v.holds E := by
    intro v
    induction v with
    | done => intro E h _; exact h
    | fail => intro E h _; exact h
    | need p v ih => intro E h hb; exact ⟨h.1, fun hp => ih E (h.2 hp) hb⟩
    | assume p v ih => intro E h hb hp; exact ih E (h hp) hb
    | fork p a b iha ihb =>
      intro E h hb
      exact ⟨fun hp => iha E (h.1 hp) fun v hv => hb v (List.mem_append_left _ hv), fun hp => ihb E (h.2 hp) fun v hv => hb v (List.mem_append_right _ hv)⟩
    | all b v _ ih =>
      intro E h hb
      exact ⟨fun i junk => hb b (List.mem_cons_self ..) _, ih E h fun u hu => hb u (List.mem_cons_of_mem _ hu)⟩
  intro v h hb E
  exact key v E (h E) hb

/-! ## The loop of a body

What stands here is a guess and proves nothing: `loop_sound` asks for the conditions of whatever `Loop` comes out. The slots at an
arrival are not visible from outside a `VC`, so the runs below write them into the goal of the arrival. -/

private def packSlot : SVal → Term
  | .i32 t => .eq t .tt
  | .i64 t => .lt t .tt
  | .null => .tt
  | .loc l => .not (.addr l)
  | _ => .ff

private def pack (g : SFrame) (w : SWorld) : VC :=
  let list (ts : List Term) := ts.foldr Term.and .tt
  .done (.and (list (g.args.map packSlot)) (.and (list (g.locals.map packSlot)) (list (w.path.map fun e => if e.2 then e.1 else .not e.1))))

private def unpackList : Term → List Term
  | .and a b => a :: unpackList b
  | _ => []

/-- The number of a slot whose value is not known. -/
private def unpackSlot (n : Nat) : Term → SVal
  | .eq t .tt => .i32 t
  | .lt t .tt => .i64 t
  | .tt => .null
  | .not (.addr l) => .loc l
  | _ => .junk n

private def unpack : Term → Option (List SVal × List SVal × List Term)
  | .and a (.and l f) =>
    let args := (unpackList a).mapIdx unpackSlot
    some (args, (unpackList l).mapIdx fun i t => unpackSlot (args.length + i) t, unpackList f)
  | _ => none

private partial def arrivals : VC → List (List SVal × List SVal × List Term)
  | .done t => (unpack t).toList
  | .fail => []
  | .need _ r | .assume _ r | .all _ r => arrivals r
  | .fork _ a b => arrivals a ++ arrivals b

private def targets : Instr → List Nat
  | .core (.br t) | .core (.brfalse t) | .core (.brtrue t) | .core (.bcmp _ t) | .bcmpUn _ t => [t]
  | .switch ts => ts
  | _ => []

/-- Where a loop may begin: the targets of jumps into the range of a backward jump, first those from outside. -/
private def heads (code : List (Nat × Instr × Nat)) : List Nat :=
  let jumps := code.flatMap fun (pc, i, _) => (targets i).map (pc, ·)
  let back := jumps.filter fun (pc, t) => t ≤ pc
  (back.flatMap fun (last, first) => (jumps.filter fun (pc, t) => (pc < first || last < pc) && first ≤ t && t ≤ last).map (·.2) ++ [first]).eraseDups

/-- Whether something is added to the value. How much is for `omega`. -/
private def grows (v : Term) : SVal → Bool
  | .i32 (.wrap32 (.add a b)) | .i32 (.add a b) => a = v ∨ b = v
  | _ => false

private def isNext : SVal → Bool
  | .i32 (.wrap32 (.add .index (.lit 1))) | .i32 (.add .index (.lit 1)) => true
  | _ => false

/-- What an arrival at the position `next` leaves of a slot. -/
private def settle (n : Nat) (want got : SVal) : SVal :=
  match want with
  | .i32 .index => if got = want then .i32 (.lit 0) else if isNext got then want else .junk n
  | .i32 .tally => if got = want ∨ grows .tally got then want else .junk n
  | .junk _ => want
  | _ => if want = got ∧ want.fixed then want else .junk n

private def settleAll (offset : Nat) (wants gots : List SVal) : List SVal :=
  (wants.zip gots).mapIdx fun i (w, g) => settle (offset + i) w g

/-- Runs one pass until the slots no longer change. Every round changes a slot, and no slot changes more than twice. -/
private def settled (run : Loop → List (List SVal × List SVal × List Term)) : Nat → Loop → Loop
  | 0, L => L
  | n + 1, L =>
    let next := (run L).foldl (fun L (a, l, _) => { L with args := settleAll 0 L.args a, locals := settleAll L.args.length L.locals l }) L
    if next.args = L.args ∧ next.locals = L.locals then L else settled run n next

/-- What a run to a loop and one pass of it leave, for a guess of the slots. -/
private structure Search where
  head : Nat
  first : List (List SVal × List SVal × List Term)
  pass : Loop → List (List SVal × List SVal × List Term)

private def Search.guess (q : Search) (adjust : Loop → Loop) : Option Loop := do
  let (a, l, facts) :: more := q.first | none
  -- A slot that holds zero may count. Whatever depends on the way to the loop is not known.
  let count := fun v => if v = .i32 (.lit 0) then .i32 .index else v
  let agree := fun (offset : Nat) (vs : List SVal) (others : List (List SVal)) => vs.mapIdx fun i v =>
    if v.fixed ∧ others.all (·[i]? = some v) then count v else .junk (offset + i)
  let L : Loop := {
    head := q.head
    args := agree 0 a (more.map (·.1))
    locals := agree a.length l (more.map (·.2.1))
    facts := facts.filter fun t => t.fixed && more.all (·.2.2.contains t) }
  return settled q.pass (2 * (a.length + l.length)) (adjust L)

/-- The loop of the entry. A body without one gets a `Loop` that nothing reaches. -/
def guessLoop (c : Contract) (p : Program) (fuel : Nat) (counters : List Nat) (choices : List (List Nat × Nat)) (scans : List Scan) (origins : List Nat := []) : Option Loop := do
  let (args, _) ← start c.params 0
  let m ← p.image.method p.image.entry
  let code ← assoc p.codes p.image.entry
  let pairs ← pairsOf p.image c.params args (compared origins c.items)
  let rule := some ⟨pairs, counters, choices, scans⟩
  let heads := heads code.instrs
  if heads.isEmpty then return { loops := false, head := code.instrs.foldl (fun n (pc, _, _) => max n (pc + 1)) 0, args := [], locals := [], facts := [], choices, scans, origins }
  heads.findSome? fun head => Search.guess {
    head
    -- With what the precondition says, as in `enterLoop`.
    first := arrivals (observeAll c.params p args none c.observe ⟨[], [], [], [], [], rule⟩ fun env w =>
      match translate (env ++ startEntries origins 0 c.items) none c.requires with
      | some (.bool, d, v) => enterVC p p.image.entry args fun f =>
        runToVC c.params p head fuel f { w with path := learn w.path (d.mkAnd v) true } pack fun _ _ => .fail
      | _ => .fail)
    pass := fun L => arrivals (runToVC c.params p head fuel ⟨m, code, L.args, L.locals, [], head⟩
      ⟨[], [], [], learnAll [] L.facts, [], rule⟩ pack fun _ _ => .fail) } ({ · with choices, scans, origins })

/-- A call that decides one of several comparisons, and nobody has said which. -/
private def unpackKey : Term → List Nat
  | .add (.lit n) t => n.toNat :: unpackKey t
  | _ => []
private def undecidedIn : VC → Option (List Nat)
  | .need .ff (.done t) => if (unpackKey t).isEmpty then none else some (unpackKey t)
  | .need _ v | .assume _ v => undecidedIn v
  | .fork _ a b | .all a b => undecidedIn a <|> undecidedIn b
  | _ => none

/-- A scan that nobody has listed: the marker of `unlisted`. -/
private def unlistedIn : VC → Option Scan
  | .need .ff (.done (.iff (.addr l) t)) => some ⟨l, t⟩
  | .need _ v | .assume _ v => unlistedIn v
  | .fork _ a b | .all a b => unlistedIn a <|> unlistedIn b
  | _ => none

/-- Of the slots that hold zero at first, one that grows by 1 in every pass is the position, and any other one that grows is the
    number found so far. -/
private def tallies (pass : Loop → List (List SVal × List SVal × List Term)) (L : Loop) : Loop :=
  let ends := pass L
  let slot := fun (gots : List (List SVal)) (i : Nat) (v : SVal) =>
    let gots := gots.filterMap (·[i]?)
    if v = .i32 .index ∧ gots.any (grows .index) ∧ gots.all (fun g => g = v ∨ grows .index g) ∧ !gots.all isNext then .i32 .tally else v
  { L with args := L.args.mapIdx (slot (ends.map (·.1))), locals := L.locals.mapIdx (slot (ends.map (·.2.1))) }

/-- The loop of a method that takes an array or a list and a value and returns a number. -/
def guessCount (p : Program) (fuel t : Nat) : Option Loop := do
  let m ← p.image.method t
  let [.items _ _, _] := m.params | none
  let some .int32 := m.returns | none
  let code ← assoc p.codes t
  let (args, _) ← start m.params 0
  (heads code.instrs).findSome? fun head =>
    let pass := fun (L : Loop) => arrivals (runToVC m.params p head fuel ⟨m, code, L.args, L.locals, [], head⟩
      ⟨[], [], [], learnAll [] L.facts, [], none⟩ pack fun _ _ => .fail)
    Search.guess {
      head
      first := arrivals (enterVC p t args fun f => runToVC m.params p head fuel f ⟨[], [], [], [(isNull (.arg 0), false)], [], none⟩ pack fun _ _ => .fail)
      pass } (tallies pass)

/-- The methods that may count, each with its loop. -/
def guessCounts (p : Program) (fuel : Nat) : List (Nat × Loop) :=
  p.image.methods.filterMap fun m => if m.token = p.image.entry then none else (guessCount p fuel m.token).map (m.token, ·)

/-! ## Reading a rule

`conditions` runs in the tactic, so the contract and the image have to be there as values. They are read out of
their terms constructor by constructor. A mistake here cannot prove anything: the kernel evaluates
`conditions` on the terms themselves and compares. -/

/-- A term in normal form: a number, or a constructor with its fields. -/
inductive Data where
  | nat (n : Nat)
  | node (name : Name) (fields : List Data)

partial def readData (e : Lean.Expr) : MetaM Data := do
  let e ← ofExceptKernelException (Kernel.whnf (← getEnv) (← getLCtx) e)
  if let .lit (.natVal n) := e then return .nat n
  let some name := e.getAppFn.constName? | throwError "not a closed term: {e}"
  let .ctorInfo info ← getConstInfo name | throwError "not a constructor: {e}"
  let fields := e.getAppArgs.toList.drop info.numParams
  match name, fields with
  | ``Nat.zero, _ => return .nat 0
  | ``Nat.succ, [n] => match ← readData n with
    | .nat n => return .nat (n + 1)
    | _ => throwError "not a number: {e}"
  | ``BitVec.ofFin, [n] => readData n
  | ``Fin.mk, n :: _ => readData n
  | _, _ => return .node name (← fields.mapM readData)

class FromData (α : Type) where
  get : Data → Option α
export FromData (get)

instance : FromData Nat := ⟨fun | .nat n => some n | _ => none⟩
instance : FromData Int := ⟨fun
  | .node ``Int.ofNat [.nat n] => some n
  | .node ``Int.negSucc [.nat n] => some (.negSucc n)
  | _ => none⟩
instance {n : Nat} : FromData (BitVec n) := ⟨fun | .nat b => some (BitVec.ofNat n b) | _ => none⟩
instance : FromData Bool := ⟨fun | .node ``Bool.true _ => some true | .node ``Bool.false _ => some false | _ => none⟩
instance {α : Type} [FromData α] : FromData (Option α) := ⟨fun
  | .node ``Option.none _ => some none
  | .node ``Option.some [v] => (get v).map some
  | _ => none⟩
instance {α β : Type} [FromData α] [FromData β] : FromData (α × β) := ⟨fun
  | .node ``Prod.mk [a, b] => return (← get a, ← get b)
  | _ => none⟩
partial def getList {α : Type} [FromData α] : Data → Option (List α)
  | .node ``List.nil _ => some []
  | .node ``List.cons [v, vs] => return (← get v) :: (← getList vs)
  | _ => none
instance {α : Type} [FromData α] : FromData (List α) := ⟨getList⟩

instance : FromData NumTy := ⟨fun
  | .node n _ => [(``NumTy.i8, NumTy.i8), (``NumTy.u8, .u8), (``NumTy.i16, .i16), (``NumTy.u16, .u16), (``NumTy.i32, .i32), (``NumTy.u32, .u32),
      (``NumTy.i64, .i64), (``NumTy.u64, .u64)].lookup n
  | _ => none⟩
partial def getKind : Data → Option Kind
  | .node ``Kind.num [t] => (get t).map .num
  | .node ``Kind.bool _ => some .bool
  | .node ``Kind.int32 _ => some .int32
  | .node ``Kind.int64 _ => some .int64
  | .node ``Kind.ref [c] => (get c).map .ref
  | .node ``Kind.items [l, k] => return .items (← get l) (← getKind k)
  | .node ``Kind.other _ => some .other
  | .node ``Kind.single _ => some .single
  | .node ``Kind.double _ => some .double
  | .node ``Kind.big _ => some .big
  | .node ``Kind.dec _ => some .dec
  | .node ``Kind.builder _ => some .builder
  | _ => none
instance : FromData Kind := ⟨getKind⟩
instance : FromData Field := ⟨fun
  | .node ``Field.mk [t, o, k] => return ⟨← get t, ← get o, ← get k⟩
  | _ => none⟩
instance : FromData Class := ⟨fun
  | .node ``Class.mk [t, b, s] => return ⟨← get t, ← get b, ← get s⟩
  | _ => none⟩
instance : FromData Method := ⟨fun
  | .node ``Method.mk [t, o, s, v, p, r, lt, l, b] =>
    return ⟨← get t, ← get o, ← get s, ← get v, ← get p, ← get r, ← get lt, ← get l, ← get b⟩
  | _ => none⟩
instance : FromData Exn := ⟨fun
  | .node n _ => [(``Exn.overflow, Exn.overflow), (``Exn.nullReference, .nullReference), (``Exn.divideByZero, .divideByZero),
      (``Exn.argument, .argument), (``Exn.argumentNull, .argumentNull), (``Exn.argumentOutOfRange, .argumentOutOfRange),
      (``Exn.invalidOperation, .invalidOperation), (``Exn.notSupported, .notSupported), (``Exn.notImplemented, .notImplemented),
      (``Exn.arithmetic, .arithmetic), (``Exn.format, .format), (``Exn.indexOutOfRange, .indexOutOfRange), (``Exn.other, .other)].lookup n
  | _ => none⟩
instance : FromData Cil.Cond := ⟨fun
  | .node n _ => [(``Cil.Cond.eq, Cil.Cond.eq), (``Cil.Cond.ne, .ne), (``Cil.Cond.lt, .lt), (``Cil.Cond.le, .le), (``Cil.Cond.gt, .gt), (``Cil.Cond.ge, .ge)].lookup n
  | _ => none⟩
instance : FromData BigOp := ⟨fun
  | .node ``BigOp.const [n] => return .const (← get n)
  | .node ``BigOp.ofInt [w] => return .ofInt (← get w)
  | .node ``BigOp.toInt [w] => return .toInt (← get w)
  | .node ``BigOp.neg _ => some .neg
  | .node ``BigOp.add _ => some .add
  | .node ``BigOp.sub _ => some .sub
  | .node ``BigOp.mul _ => some .mul
  | .node ``BigOp.compare [c, l, r] => return .compare (← get c) (← get l) (← get r)
  | .node ``BigOp.is [n] => return .is (← get n)
  | .node ``BigOp.decConst [n] => return .decConst (← get n)
  | .node ``BigOp.decOf [w] => return .decOf (← get w)
  | .node ``BigOp.decNew [w, u] => return .decNew (← get w) (← get u)
  | .node ``BigOp.decParts _ => some .decParts
  | .node ``BigOp.decNeg _ => some .decNeg
  | .node ``BigOp.decAdd _ => some .decAdd
  | .node ``BigOp.decSub _ => some .decSub
  | .node ``BigOp.decCompare [c] => return .decCompare (← get c)
  | _ => none⟩
instance : FromData BuilderOp := ⟨fun
  | .node n _ => [(``BuilderOp.start, BuilderOp.start), (``BuilderOp.literal, .literal), (``BuilderOp.part, .part), (``BuilderOp.finish, .finish)].lookup n
  | _ => none⟩
instance : FromData External := ⟨fun
  | .node ``External.objectInit _ => some .objectInit
  | .node ``External.delegateNew _ => some .delegateNew
  | .node ``External.delegateInvoke [p, r] => return .delegateInvoke (← get p) (← get r)
  | .node ``External.exception [e, n] => return .exception (← get e) (← get n)
  | .node ``External.listCount _ => some .listCount
  | .node ``External.listItem [k, e] => return .listItem (← get k) (← get e)
  | .node ``External.sequenceLength _ => some .sequenceLength
  | .node ``External.sequenceItem [k] => return .sequenceItem (← get k)
  | .node ``External.sequenceNew [l, k] => return .sequenceNew (← get l) (← get k)
  | .node ``External.sequenceAdd [k] => return .sequenceAdd (← get k)
  | .node ``External.comparerNew _ => some .comparerNew
  | .node ``External.reverseInts _ => some .reverseInts
  | .node ``External.iteratorEqual _ => some .iteratorEqual
  | .node ``External.sequenceEqual _ => some .sequenceEqual
  | .node ``External.monitorEnter _ => some .monitorEnter
  | .node ``External.monitorExit _ => some .monitorExit
  | .node ``External.join [n] => return .join (← get n)
  | .node ``External.joinAll _ => some .joinAll
  | .node ``External.character [n] => return .character (← get n)
  | .node ``External.ask [q] => return .ask (← get q)
  | .node ``External.tryGet [k] => return .tryGet (← get k)
  | .node ``External.decimal [wide] => return .decimal (← get wide)
  | .node ``External.invariant _ => some .invariant
  | .node ``External.nameOf _ => some .nameOf
  | .node ``External.eachStart _ => some .eachStart
  | .node ``External.eachNext _ => some .eachNext
  | .node ``External.eachEntry _ => some .eachEntry
  | .node ``External.eachEnd _ => some .eachEnd
  | .node ``External.big [op] => return .big (← get op)
  | .node ``External.builder [op] => return .builder (← get op)
  | .node ``External.opaque [p, r] => return .opaque (← get p) (← get r)
  | _ => none⟩
instance : FromData Static := ⟨fun
  | .node ``Static.cache [m, b] => return .cache (← get m) (← get b)
  | .node ``Static.instance [c] => return .instance (← get c)
  | .node ``Static.emptyArray [k] => return .emptyArray (← get k)
  | _ => none⟩
instance : FromData Image := ⟨fun
  | .node ``Image.mk [e, m, x, f, c, o, s, a, t, v, h, l, n] => return ⟨← get e, ← get m, ← get x, ← get f, ← get c, ← get o, ← get s, ← get a, ← get t, ← get v, ← get h, ← get l, ← get n⟩
  | _ => none⟩

instance : FromData Ty := ⟨fun
  | .node ``Ty.bool _ => some .bool
  | .node ``Ty.int32 _ => some .int32
  | .node ``Ty.int64 _ => some .int64
  | .node ``Ty.uint32 _ => some .uint32
  | .node ``Ty.uint64 _ => some .uint64
  | .node ``Ty.big _ => some .big
  | _ => none⟩
instance : FromData Val := ⟨fun
  | .node ``Val.bool [b] => (get b).map .bool
  | .node ``Val.int32 [b] => (get b).map .int32
  | .node ``Val.int64 [b] => (get b).map .int64
  | .node ``Val.uint32 [b] => (get b).map .uint32
  | .node ``Val.uint64 [b] => (get b).map .uint64
  | .node ``Val.big [n] => (get n).map .big
  | _ => none⟩
instance : FromData Op1 := ⟨fun
  | .node ``Op1.not _ => some .not
  | .node ``Op1.neg _ => some .neg
  | .node ``Op1.round _ => some .round
  | _ => none⟩
instance : FromData Op2 := ⟨fun
  | .node n _ => [(``Op2.add, Op2.add), (``Op2.sub, .sub), (``Op2.mul, .mul), (``Op2.div, .div), (``Op2.rem, .rem), (``Op2.bitAnd, .bitAnd),
      (``Op2.bitOr, .bitOr), (``Op2.bitXor, .bitXor), (``Op2.eq, .eq), (``Op2.ne, .ne), (``Op2.lt, .lt), (``Op2.le, .le),
      (``Op2.gt, .gt), (``Op2.ge, .ge), (``Op2.and, .and), (``Op2.or, .or)].lookup n
  | _ => none⟩
partial def getExpr : Data → Option Selvage.Expr
  | .node ``Selvage.Expr.const [v] => return .const (← get v)
  | .node ``Selvage.Expr.param [i, t] => return .param (← get i) (← get t)
  | .node ``Selvage.Expr.result [t] => return .result (← get t)
  | .node ``Selvage.Expr.unary [o, c, a] => return .unary (← get o) (← get c) (← getExpr a)
  | .node ``Selvage.Expr.binary [o, c, a, b] => return .binary (← get o) (← get c) (← getExpr a) (← getExpr b)
  | .node ``Selvage.Expr.cond [c, a, b] => return .cond (← getExpr c) (← getExpr a) (← getExpr b)
  | .node ``Selvage.Expr.widen [a] => return .widen (← getExpr a)
  | .node ``Selvage.Expr.widenUn [a] => return .widenUn (← getExpr a)
  | .node ``Selvage.Expr.widenBig [a] => return .widenBig (← getExpr a)
  | _ => none
instance : FromData Selvage.Expr := ⟨getExpr⟩
instance : FromData Root := ⟨fun
  | .node ``Root.arg [i] => (get i).map .arg
  | .node ``Root.result _ => some .result
  | _ => none⟩
instance : FromData Place := ⟨fun
  | .node ``Place.mk [r, f, o] => return ⟨← get r, ← get f, ← get o⟩
  | _ => none⟩
partial def getJoined : Data → Option Joined
  | .node ``Joined.place [p] => (get p).map .place
  | .node ``Joined.literal [n, l] => return .literal (← get n) (← get l)
  | .node ``Joined.join [a, b] => return .join (← getJoined a) (← getJoined b)
  | .node ``Joined.decimal [p] => (get p).map .decimal
  | _ => none
instance : FromData Joined := ⟨getJoined⟩
instance : FromData Key := ⟨fun
  | .node ``Key.place [p] => return .place (← get p)
  | .node ``Key.literal [n] => return .literal (← get n)
  | _ => none⟩
instance : FromData Observation := ⟨fun
  | .node ``Observation.value [p, t] => return .value (← get p) (← get t)
  | .node ``Observation.isNull [p] => return .isNull (← get p)
  | .node ``Observation.same [p, q] => return .same (← get p) (← get q)
  | .node ``Observation.joined [t, l] => return .joined (← get t) (← get l)
  | .node ``Observation.asked [p, k, ty] => return .asked (← get p) (← get k) (← get ty)
  | .node ``Observation.entry [p, q, fs, ty] => return .entry (← get p) (← get q) (← get fs) (← get ty)
  | _ => none⟩
instance : FromData Items := ⟨fun
  | .node ``Items.mk [l, r, o, s, a, u, c] => return ⟨← get l, ← get r, ← get o, ← get s, ← get a, ← get u, ← get c⟩
  | _ => none⟩
instance : FromData Contract := ⟨fun
  | .node ``Contract.mk [p, r, o, i, q, e] => return ⟨← get p, ← get r, ← get o, ← get i, ← get q, ← get e⟩
  | _ => none⟩

def readValue {α : Type} [FromData α] (e : Lean.Expr) : MetaM α := do
  match get (← readData e) with
  | some v => return v
  | none => throwError "unexpected term: {e}"

instance {n : Nat} : ToExpr (BitVec n) where
  toExpr b := mkApp2 (mkConst ``BitVec.ofNat) (toExpr n) (toExpr b.toNat)
  toTypeExpr := mkApp (mkConst ``BitVec) (toExpr n)

deriving instance ToExpr for Cil.BinOp
deriving instance ToExpr for Cil.Cond
deriving instance ToExpr for Cil.Instr
deriving instance ToExpr for NumTy
deriving instance ToExpr for NumOp
deriving instance ToExpr for Shift
deriving instance ToExpr for Kind
deriving instance ToExpr for UCond
deriving instance ToExpr for Exn
deriving instance ToExpr for Region
deriving instance ToExpr for Pending
deriving instance ToExpr for Address
deriving instance ToExpr for Instr
deriving instance ToExpr for Field
deriving instance ToExpr for Class
deriving instance ToExpr for Method
deriving instance ToExpr for BigOp
deriving instance ToExpr for BuilderOp
deriving instance ToExpr for External
deriving instance ToExpr for Static
deriving instance ToExpr for Image
deriving instance ToExpr for Code
deriving instance ToExpr for Program
deriving instance ToExpr for SVal
deriving instance ToExpr for Scan
deriving instance ToExpr for LinkKind
deriving instance ToExpr for Link
deriving instance ToExpr for Loop

/-- `rfl` for a closed equation, left to the kernel. -/
def byKernel (statement value : Lean.Expr) : MetaM Lean.Expr := do
  mkExpectedTypeHint (← mkEqRefl value) statement

theorem holds_of_eq {a b : VC} (h : a = b) (hb : ∀ E, b.holds E) : ∀ E, a.holds E := h ▸ hb
theorem holds_of_eqs {a r : VC} {bs : List VC} (h1 : a.rest = r) (h2 : a.bodies = bs) (hr : ∀ E, r.holds E) (hb : AllHold bs) : ∀ E, a.holds E :=
  holds_of_parts (h1 ▸ hr) (h2 ▸ hb)

/-- A goal `∀ E, vc.holds E`. -/
private def holdsGoal (vc : Lean.Expr) : MetaM Lean.Expr := do
  mkFreshExprMVar (← withLocalDeclD `E (mkConst ``Env) fun E => do mkForallFVars #[E] (← mkAppM ``VC.holds #[vc, E]))

/-- A proof of `∀ E, conds.holds E` for conditions with this value, and what is left to show for it. -/
private def withConditions (conds : Lean.Expr) (value : VC) : MetaM (Lean.Expr × List MVarId) := do
  if value.bodies.isEmpty then
    let vc := toExpr value
    let goal ← holdsGoal vc
    return (← mkAppM ``holds_of_eq #[← byKernel (← mkEq conds vc) vc, goal], [goal.mvarId!])
  let rest := toExpr value.rest
  let bodies := toExpr value.bodies
  let first ← holdsGoal rest
  let mut proof := mkConst ``AllHold.nil
  let mut goals := []
  for b in value.bodies.reverse do
    let goal ← holdsGoal (toExpr b)
    proof ← mkAppM ``AllHold.cons #[goal, proof]
    goals := goal.mvarId! :: goals
  let h1 ← byKernel (← mkEq (← mkAppM ``VC.rest #[conds]) rest) rest
  let h2 ← byKernel (← mkEq (← mkAppM ``VC.bodies #[conds]) bodies) bodies
  return (← mkAppM ``holds_of_eqs #[h1, h2, first, proof], first.mvarId! :: goals)

/-- Closes a goal or fails. What it does is said below, where the steps are. -/
syntax "sel_probe" : tactic

/-- Whether the conditions hold as far as the steps below can see. Nothing of the attempt is kept. -/
private def probe (vcs : List VC) : TacticM Bool := do
  let start ← saveState
  let mut holds := true
  for vc in vcs do
    if holds then
      holds ← tryCatchRuntimeEx (do
        let goal ← holdsGoal (toExpr vc)
        setGoals [goal.mvarId!]
        evalTactic (← `(tactic| (intro E; sel_probe)))
        return (← getUnsolvedGoals).isEmpty) fun _ => return false
  start.restore
  return holds

/-- What a rule with several comparisons leaves open is tried out: which of them a call decides, which one bounds the position, and for which
    one the position refutes it. A wrong guess leaves conditions open, as the first one does if none fits. -/
private def guessAbout (c : Contract) (p : Program) (fuel : Nat) (counters : List Nat) (origins : List Nat) : TacticM (Option Loop) := do
  let some (args, _) := start c.params 0 | return none
  let some pairs := pairsOf p.image c.params args (compared origins c.items) | return none
  let conds := fun (L : Loop) => enterLoop c p fuel counters L :: if L.loops then [aroundLoop c p fuel counters L] else []
  let text := fun (v : VC) => toString (repr v)
  let mut choices := []
  let mut scans : List Scan := []
  let mut found := none
  repeat
    let some L := guessLoop c p fuel counters choices scans origins | break
    found := some L
    let before := conds L
    if let some s := before.findSome? unlistedIn then
      if scans.contains s then break
      scans := scans ++ [s]
      continue
    let some key := before.findSome? undecidedIn | break
    let (a :: b :: _) := key | break
    let others := (before.flatMap VC.bodies).map text
    let candidates := (Compared.candidates a b 0 pairs).map (·.1)
    let some first := candidates.head? | break
    let fits ← candidates.findM? fun n => do
      let bodies := (conds { L with choices := choices ++ [(key, n)] }).flatMap VC.bodies
      probe (bodies.filter fun v => !others.contains (text v))
    choices := choices ++ [(key, fits.getD first)]
  let some L := found | return none
  let numbered := pairs.zipIdx
  -- What a scan of the run has to do with a comparison of the rule about the same entries is tried out too (ADR-74).
  let plain := (enterLoop c p fuel counters L).bodies.map text
  let mut links : List Link := []
  for (s, k) in scans.zipIdx do
    for (q, n) in numbered do
      if s.of = .arg q.left ∧ q.left = q.right ∧ q.items.anyOrder = false ∧ q.items.late = false ∧ s.simple = true then
        for kind in [LinkKind.sub, .sup, .apart, .cover] do
          let bodies := (enterLoop c p fuel counters { L with links := [⟨k, n, kind⟩] }).bodies
          if ← probe (bodies.filter fun v => !plain.contains (text v)) then links := links ++ [⟨k, n, kind⟩]
  let L : Loop := { L with links }
  -- One comparison for every two parameters.
  let leads := if L.loops then (numbered.filter fun (q, n) => !(pairs.take n).any fun r => r.left = q.left ∧ r.right = q.right).map (·.2) else [0]
  let lead ← if leads.length ≤ 1 then pure 0 else do
    let fits ← leads.findM? fun lead => let vc := aroundLoop c p fuel counters { L with lead }; probe (vc.rest :: vc.bodies)
    pure (fits.getD 0)
  let L := { L with lead }
  if pairs.length ≤ 1 ∧ pairs.all (!·.items.late) then return some L
  if ← probe [(enterLoop c p fuel counters L).rest] then return some L
  let witness ← (numbered.filter (!·.1.items.anyOrder)).findM? fun (_, n) => probe [(enterLoop c p fuel counters { L with witness := some n }).rest]
  return some { L with witness := witness.map (·.2) }

/-- A condition for the entries of the result is followed about the parameters the method can return. In a loop it then has to hold at every
    position, so this is tried out: about all of them, about one, and about none. -/
private def guessComparisons (c : Contract) (p : Program) (fuel : Nat) (counters : List Nat) : TacticM (Option Loop) := do
  unless c.items.any (·.atResult) do return ← guessAbout c p fuel counters []
  let some (.items _ entry) := c.returns | return none
  let all := c.params.zipIdx.filterMap fun (k, n) => match k with
    | .items _ k => if k = entry ∧ k ≠ .other then some n else none
    | _ => none
  let some code := assoc p.codes p.image.entry | return none
  if (heads code.instrs).isEmpty then return ← guessAbout c p fuel counters all
  let sets := (all :: (if all.length > 1 then all.map ([·]) ++ [[]] else if all.isEmpty then [] else [[]])).filter fun o => !(compared o c.items).isEmpty
  let mut first := none
  for origins in sets do
    if let some L ← guessAbout c p fuel counters origins then
      first := first <|> some L
      if ← probe ((enterLoop c p fuel counters L :: if L.loops then [aroundLoop c p fuel counters L] else []).flatMap fun vc => vc.rest :: vc.bodies) then return some L
  return first

/-- Whether some method of the program is one of the described searches through an array or a list. -/
private def hasScan (p : Program) : Bool := p.image.methods.any fun m => (scanOf p m.token).isSome

/-- Whether some method of the program is the loop behind `ToArray` and `ToList`. -/
private def hasGather (p : Program) : Bool := p.image.methods.any fun m => (gatherOf p m.token).isSome

elab "sel_conditions " fuel:num : tactic => withMainContext do
  let goal ← getMainGoal
  let target ← whnfR (← instantiateMVars (← goal.getType))
  let some (contract, body) := target.app2? ``Contract.Obligation | throwError "not a rule about a program"
  let rule : Contract ← readValue contract
  let image : Image ← readValue body
  let some decoded := load image | throwError "the body does not decode"
  let loaded ← mkAppM ``load #[body]
  let program := toExpr decoded
  let steps := mkRawNatLit fuel.getNat
  let hload ← byKernel (← mkEq loaded (← mkAppM ``Option.some #[program])) (← mkAppM ``Option.some #[program])
  if let some (e, _) := image.externals.find? (·.2 == .iteratorEqual) then
    let some (r, _) := image.externals.find? (·.2 == .reverseInts)
      | throwError "finite traversal requires two Reverse<int> calls on int arrays"
    unless ← isDefEq contract (mkConst ``Traversal.rule) do
      throwError "finite traversal requires two non-null int arrays and ordered SameValues"
    let proof ← mkAppOptM ``Traversal.verified #[body, program, toExpr r, toExpr e, hload]
    let (args, _, _) ← forallMetaTelescope (← inferType proof)
    goal.assign (mkAppN proof args)
    replaceMainGoal (args.toList.map (·.mvarId!))
    return
  let steps' := fuel.getNat
  let ordered := rule.inAnyOrder
  let counts := if ordered.isEmpty then [] else guessCounts decoded steps'
  let counters := counts.map (·.1)
  -- A rule that compares nothing needs what the other path knows of a scan, or of a query, only where there is one.
  let queried := hasGather decoded
  let guess ← if rule.items.isEmpty ∧ !(hasScan decoded) ∧ !queried ∨ 1 < ordered.length then pure none else guessComparisons rule decoded steps' counters
  if rule.items.isEmpty ∧ guess.all (fun L => L.scans.isEmpty && !queried) then
    let conds ← mkAppM ``conditions #[contract, program, steps]
    let vc := toExpr (conditions rule decoded fuel.getNat)
    let hvc ← byKernel (← mkEq conds vc) vc
    let proof ← mkAppOptM ``obligation' #[contract, body, program, steps, vc, hload]
    let (args, _, _) ← forallMetaTelescope (← inferType proof)
    let [valid, types, conditions, rest] := args.toList | throwError "unexpected statement"
    conditions.mvarId!.assign hvc
    goal.assign (mkAppN proof args)
    replaceMainGoal [valid.mvarId!, types.mvarId!, rest.mvarId!]
  else
    unless ordered.length ≤ 1 do throwError "the rule compares more than one pair in any order"
    let some guess := guess | throwError "the body has no loop the proof can follow"
    let list ← mkAppM ``Contract.inAnyOrder #[contract]
    let item ← match ordered with
      | [] => pure none
      | _ => do
        let found ← ofExceptKernelException (Kernel.whnf (← getEnv) (← getLCtx) list)
        let some (_, item, _) := found.app3? ``List.cons | throwError "unexpected term: {found}"
        pure (some item)
    let single ← mkListLit (mkConst ``Items) item.toList
    let hitems ← byKernel (← mkEq list single) single
    let mut goals := []
    let mut counted := none
    if let (some item, [it]) := (item, ordered) then
      let mut all ← mkAppOptM ``AllCounted.nil #[item, program, steps]
      for (t, L) in counts.reverse do
        let token := toExpr t
        let loop := toExpr L
        let (enter, first) ← withConditions (← mkAppM ``countEnter #[program, steps, token, loop]) (countEnter decoded steps' t L)
        let (around, second) ← withConditions (← mkAppM ``countAround #[item, program, steps, token, loop]) (countAround it decoded steps' t L)
        all ← mkAppM ``AllCounted.cons #[loop, enter, around, all]
        goals := first ++ second ++ goals
      counted := some all
    let loop := toExpr guess
    let tokens := toExpr counters
    let (enter, first) ← withConditions (← mkAppM ``enterLoop #[contract, program, steps, tokens, loop]) (enterLoop rule decoded fuel.getNat counters guess)
    let yes := toExpr true
    let loops ← mkEq (← mkAppM ``Loop.loops #[loop]) yes
    let (around, second) ← if guess.loops then do
        let (around, second) ← withConditions (← mkAppM ``aroundLoop #[contract, program, steps, tokens, loop]) (aroundLoop rule decoded fuel.getNat counters guess)
        pure (← withLocalDeclD `h loops fun h => mkLambdaFVars #[h] around, second)
      else
        let goal ← mkFreshExprMVar (← mkArrow loops (← withLocalDeclD `E (mkConst ``Env) fun E => do
          mkForallFVars #[E] (← mkAppM ``VC.holds #[← mkAppM ``aroundLoop #[contract, program, steps, tokens, loop], E])))
        let [] ← goal.mvarId!.intro1 >>= fun (h, g) => g.cases h <&> (·.toList) | throwError "unexpected loop"
        pure (goal, [])
    let proof ← match item with
      | some item => mkAppOptM ``loop_obligation' #[contract, body, item, program, steps, tokens, loop, hitems, hload]
      | none => mkAppOptM ``loop_ordered #[contract, body, program, steps, loop, hload]
    let (args, _, _) ← forallMetaTelescope (← inferType proof)
    let (valid, types, enters, passes) ← match args.toList, counted with
      | [valid, types, counts, enters, passes], some all => do
        counts.mvarId!.assign all
        pure (valid, types, enters, passes)
      | [valid, types, enters, passes], none => pure (valid, types, enters, passes)
      | _, _ => throwError "unexpected statement"
    enters.mvarId!.assign enter
    passes.mvarId!.assign around
    goal.assign (mkAppN proof args)
    replaceMainGoal ([valid.mvarId!, types.mvarId!] ++ goals ++ first ++ second)

/-- The next assumption or the next conjunct. A negation at the end stays the question of the path: as an assumption, its choices would be
    one more thing for `omega` to split. -/
elab "sel_next" : tactic => withMainContext do
  let target ← instantiateMVars (← (← getMainGoal).getType)
  if target.isForall then
    let (_, goal) ← (← getMainGoal).intro1
    replaceMainGoal [goal]
  else if target.isAppOfArity ``And 2 then evalTactic (← `(tactic| apply And.intro))
  else throwError "neither an assumption nor a conjunct"

/-- One path after the other. -/
macro "sel_paths" : tactic => `(tactic| repeat' sel_next)

/-! An arithmetic result that the path keeps in range does not wrap around. `omega` splits every remainder into cases, so a chain of them
takes it long; these facts remove them one by one. -/
theorem fits32 {a : Int} (h : -2147483648 ≤ a) (h' : a < 2147483648) : (a + 2147483648) % 4294967296 - 2147483648 = a := by omega
theorem fits64 {a : Int} (h : -9223372036854775808 ≤ a) (h' : a < 9223372036854775808) :
    (a + 9223372036854775808) % 18446744073709551616 - 9223372036854775808 = a := by omega
theorem below {a k : Int} (h : 0 ≤ a) (h' : a < k) : a % k = a := Int.emod_eq_of_lt h h'
theorem chosen {c : Prop} [Decidable c] {a b : Int} (h : c) : (if c then a else b) = a := ite_eq_left h
theorem other {c : Prop} [Decidable c] {a b : Int} (h : ¬ c) : (if c then a else b) = b := ite_eq_right h

/-- Removes what does not wrap around on this path, and choices that are decided. -/
macro "sel_ranges" place:(Parser.Tactic.location)? : tactic => `(tactic| simp (disch := sel_linear) only [↓fits32, ↓fits64, below, chosen, other] $[$place]?)

/-! ## Exceptions as a result, and loops with an invariant -/

instance : FromData Invariant := ⟨fun
  | .node ``Invariant.mk [h, o, i, m, s] => return ⟨← get h, ← get o, ← get i, ← get m, ← get s⟩
  | _ => none⟩

deriving instance ToExpr for SObj
deriving instance ToExpr for Slot
deriving instance ToExpr for Made
deriving instance ToExpr for HeadShape

/-! ### The shape of a head (issue 580)

What stands here is a guess and proves nothing: `allVC` shows that every arrival has the shape. The runs are the ones of `allVC` and yield only a `VC`, so
they write the state of an arrival into its goal. -/

private def listTerm (ts : List Term) : Term := ts.foldr Term.and .tt

private def valueAsTerm : SVal → Term
  | .i32 t => .eq t .tt
  | .i64 t => .lt t .tt
  | .null => .tt
  | .loc l => .not (.addr l)
  | .new n => .le (.lit n) .tt
  | .code n => .le (.lit n) .ff
  | .size t => .eq t .ff
  | .big t => .lt t .ff
  | .single b => .or (.lit b.toNat) .tt
  | .double b => .or (.lit b.toNat) .ff
  | .place n => .or .tt (.lit n)
  | .built a b => .iff a b
  | .junk _ => .ff

private def termAsValue : Term → SVal
  | .eq t .tt => .i32 t
  | .lt t .tt => .i64 t
  | .tt => .null
  | .not (.addr l) => .loc l
  | .le (.lit n) .tt => .new n.toNat
  | .le (.lit n) .ff => .code n.toNat
  | .eq t .ff => .size t
  | .lt t .ff => .big t
  | .or (.lit b) .tt => .single (.ofNat b.toNat)
  | .or (.lit b) .ff => .double (.ofNat b.toNat)
  | .or .tt (.lit n) => .place n.toNat
  | .iff a b => .built a b
  | _ => .junk 0

/-- A type of an entry, as digits. -/
private def kindAsList : Kind → List Nat
  | .bool => [0]
  | .int32 => [1]
  | .int64 => [2]
  | .num t => [3, match t with | .i8 => 0 | .u8 => 1 | .i16 => 2 | .u16 => 3 | .i32 => 4 | .u32 => 5 | .i64 => 6 | .u64 => 7]
  | .ref none => [4]
  | .ref (some c) => [5, c]
  | .items b k => 6 :: b.toNat :: kindAsList k
  | .single => [7]
  | .double => [8]
  | .big => [9]
  | .dec => [10]
  | .builder => [11]
  | .other => [12]

private def listAsKind : List Nat → Kind
  | [0] => .bool
  | [1] => .int32
  | [2] => .int64
  | [3, t] => .num (match t with | 0 => .i8 | 1 => .u8 | 2 => .i16 | 3 => .u16 | 4 => .i32 | 5 => .u32 | 6 => .i64 | _ => .u64)
  | [4] => .ref none
  | [5, c] => .ref (some c)
  | 6 :: b :: k => .items (b == 1) (listAsKind k)
  | [7] => .single
  | [8] => .double
  | [9] => .big
  | [10] => .dec
  | [11] => .builder
  | _ => .other

private def numbersTerm (ns : List Nat) : Term := listTerm (ns.map fun (n : Nat) => .lit n)
private def termNumbers (t : Term) : List Nat := (unpackList t).filterMap fun | .lit n => some n.toNat | _ => none

private def objectAsTerm : SObj → Term
  | .inst c fields => .add (.and (.lit c.token) (.and (.lit c.isSealed.toNat) (numbersTerm c.bases))) (listTerm (fields.map fun (f, v) => .and (.lit f) (valueAsTerm v)))
  | .delegate t m => .sub (valueAsTerm t) (.lit m)
  | .comparer t m => .mul (valueAsTerm t) (.lit m)
  | .items k vs => .quot (numbersTerm (kindAsList k)) (listTerm (vs.map valueAsTerm))
  -- There is no loop-head shape for a query sequence; the decoder below refuses this marker.
  | .growing _ _ | .gathered _ _ _ _ _ => .lit 0

private def termAsObject : Term → Option SObj
  | .add (.and (.lit t) (.and (.lit s) bases)) fields => some (.inst ⟨t.toNat, termNumbers bases, s == 1⟩ ((unpackList fields).filterMap fun
    | .and (.lit f) v => some (f.toNat, termAsValue v)
    | _ => none))
  | .sub t (.lit m) => some (.delegate (termAsValue t) m.toNat)
  | .mul t (.lit m) => some (.comparer (termAsValue t) m.toNat)
  | .quot k vs => some (.items (listAsKind (termNumbers k)) ((unpackList vs).map termAsValue))
  | _ => none

example : termAsObject (.lit 0) = none := rfl

/-- The state at a head: where, the arguments and the local variables, and the objects made so far. -/
private structure Arrival where
  head : Nat
  slots : List SVal
  news : List SObj

/-- `.flag`: `VC.prune` leaves a statement alone that the path does not know word for word. -/
private def Ending.noted : Ending where
  arrive _ _ _ _ _ f w := .done (.flag (.and (.lit f.pc) (.and (listTerm ((f.args ++ f.locals).map valueAsTerm)) (listTerm (w.news.map objectAsTerm)))))
  close _ _ _ _ _ := .done .tt
  raise _ _ _ := .done .tt

private partial def noted : VC → List Arrival
  | .done (.flag (.and (.lit pc) (.and slots news))) => [⟨pc.toNat, (unpackList slots).map termAsValue, (unpackList news).filterMap termAsObject⟩]
  | .done _ | .fail => []
  | .need _ r | .assume _ r | .all _ r => noted r
  | .fork _ a b => noted a ++ noted b

/-- A slot that held the same at every arrival holds it always. Any other one holds any value of its type. -/
private def Slot.of (n : Nat) (kind : Kind) (vs : List SVal) : Slot := match vs with
  | v :: rest => if v.early n && rest.all (· == v) then .is v else .any kind
  | [] => .any kind

private def Made.of (i : Image) (n : Nat) (os : List SObj) : Option (Made × List Slot) := do
  let o :: rest := os | none
  if o.early n && rest.all (· == o) then return (.same o, [])
  match o with
  | .inst c _ =>
    let all := os.filterMap fun | .inst c' fs => if c' = c then some fs else none | _ => none
    let fields := (all.flatMap (·.map (·.1))).eraseDups
    let slots ← fields.mapM fun f => do
      let fd ← i.field f
      return Slot.of n fd.kind (all.map fun fs => (assoc fs f).getD (szero fd.kind))
    return (.inst c fields, slots)
  | .items k vs =>
    let all := os.filterMap fun | .items _ vs => some vs | _ => none
    return (.items k vs.length, (List.range vs.length).map fun j => Slot.of n k (all.filterMap (·[j]?)))
  | _ => none

private def HeadShape.of (i : Image) (n : Nat) (kinds : List Kind) (found : List Arrival) : HeadShape :=
  let slots := kinds.mapIdx fun j k => Slot.of n k (found.filterMap (·.slots[j]?))
  let count := (found.map (·.news.length)).foldl min ((found.head?.map (·.news.length)).getD 0)
  let news := (List.range count).filterMap fun j => Made.of i n (found.filterMap (·.news[j]?))
  ⟨slots ++ news.flatMap (·.2), news.map (·.1)⟩

/-- The loops with the shapes of their heads: runs to them and around them until no arrival changes a shape. Every round makes a slot that was always the
    same one that holds any value, so there are not more rounds than slots. -/
partial def guessCuts (c : Contract) (asked : Asked) (loops : List Invariant) (p : Program) (fuel : Nat) : List Cut :=
  let kinds := match p.image.method p.image.entry with
    | some m => m.params ++ m.locals
    | none => []
  let cuts (found : List Arrival) : List Cut := loops.map fun l => ⟨l, HeadShape.of p.image c.params.length kinds (found.filter (·.head = l.head))⟩
  let rec go (found : List Arrival) (known : List (Option (List Slot × List Made))) : List Cut :=
    let now := cuts found
    let marks := now.map fun l => if found.any (·.head = l.loop.head) then some (l.shape.slots, l.shape.news) else none
    let changed := (List.range now.length).filter fun j => marks[j]? != known[j]? && (marks[j]?.join).isSome
    if changed.isEmpty then now else
      go (found ++ changed.flatMap fun j => noted (roundWith .noted c asked now p fuel j)) marks
  go (noted (firstWith .noted c asked (cuts []) p fuel)) (loops.map fun _ => none)

/-! ### Conditions about every entry (issue 580) -/

/-- What a condition names: `f` for each place, `g` for each part. -/
private partial def placesOf {α : Type} (f : Loc → List α) : Loc → List α
  | l => f l ++ match l with
    | .field l _ | .len l | .item l _ | .over l _ | .rest l _ | .cut l _ => placesOf f l
    | .entry a b | .plus a b | .minus a b => placesOf f a ++ placesOf f b
    | _ => []
/-- The places a term reads, with whether it asks which object stands there. -/
private partial def termPlaces : Term → List (Loc × Bool)
  | .arg i => [(.arg i, false)]
  | .field l f => [(.field l f, false)]
  | .addr l => [(l, true)]
  | .len l | .item l _ => [(l, false)]
  | .entry l p => [(.entry l p, false)]
  | .every l n p | .amount l n p => (l, false) :: termPlaces n ++ termPlaces p
  | .count a b => [(a, false), (b, false)]
  | .add a b | .sub a b | .mul a b | .quot a b | .band a b | .ask _ a b | .eq a b | .lt a b | .le a b | .iff a b | .and a b | .or a b => termPlaces a ++ termPlaces b
  | .div a _ | .mod a _ | .char a _ | .cap a | .written _ a | .wrap32 a | .wrap64 a | .uns32 a | .uns64 a | .dec a | .flag a | .not a => termPlaces a
  | .join a b c d => termPlaces a ++ termPlaces b ++ termPlaces c ++ termPlaces d
  | .ite a b c => termPlaces a ++ termPlaces b ++ termPlaces c
  | .lit _ | .index | .same _ | .number _ | .total _ | .tally | .tt | .ff => []
/-- Every condition about all entries in a term, with whether it helps the proof if it holds (`true`) or if it does not (`false`). In an equation it can do both. -/
private partial def everyIn (holds : Bool) : Term → List (Every × Bool)
  | .every l n p => [(⟨l, n, p⟩, holds)]
  | .and a b | .or a b => everyIn holds a ++ everyIn holds b
  | .not a => everyIn (!holds) a
  | .add a b | .sub a b | .mul a b | .quot a b | .band a b | .ask _ a b | .eq a b | .lt a b | .le a b | .iff a b => both a ++ both b
  | .div a _ | .mod a _ | .char a _ | .cap a | .written _ a | .wrap32 a | .wrap64 a | .uns32 a | .uns64 a | .dec a | .flag a => both a
  | .join a b c d => both a ++ both b ++ both c ++ both d
  | .ite a b c => both a ++ both b ++ both c
  | _ => []
where both (t : Term) : List (Every × Bool) := everyIn true t ++ everyIn false t
private def VC.every : VC → List (Every × Bool)
  | .done p => everyIn false p
  | .fail => []
  | .need p v => everyIn true p ++ everyIn false p ++ v.every
  | .assume p v => everyIn true p ++ v.every
  | .fork p a b => everyIn true p ++ everyIn false p ++ a.every ++ b.every
  | .all a b => a.every ++ b.every
private def VC.terms : VC → List Term
  | .done p => [p]
  | .fail => []
  | .need p v | .assume p v => p :: v.terms
  | .fork p a b => p :: (a.terms ++ b.terms)
  | .all a b => a.terms ++ b.terms

/-- Every number of entries in a term. -/
private partial def amountsIn : Term → List Every
  | .amount l n p => [⟨l, n, p⟩]
  | .add a b | .sub a b | .mul a b | .quot a b | .band a b | .ask _ a b | .eq a b | .lt a b | .le a b | .iff a b | .and a b | .or a b => amountsIn a ++ amountsIn b
  | .div a _ | .mod a _ | .char a _ | .cap a | .written _ a | .wrap32 a | .wrap64 a | .uns32 a | .uns64 a | .dec a | .flag a | .not a => amountsIn a
  | .join a b c d => amountsIn a ++ amountsIn b ++ amountsIn c ++ amountsIn d
  | .ite a b c => amountsIn a ++ amountsIn b ++ amountsIn c
  | _ => []

/-- The condition as the steps below can read it, with a proof that it is enough, and what is left to show. The positions are those at which the run reads an
    entry of the same array or list, and those that refute the other conditions about it. Where it reads the same list at two positions, they may be the same one. -/
def withInstances (vc : VC) : MetaM (Lean.Expr × MVarId) := do
  let used := vc.every.eraseDups
  let amounts := (vc.terms.flatMap amountsIn).eraseDups
  let qs := (used.map (·.1) ++ amounts).eraseDups
  let open_ (vc : Lean.Expr) : MetaM Lean.Expr := do mkFreshExprSyntheticOpaqueMVar (← (← holdsGoal vc).mvarId!.getType)
  let parts := (vc.terms.flatMap termPlaces).eraseDups
  let places := parts.map (·.1)
  let entries := (places.flatMap (placesOf fun (l : Loc) => match l with | .entry l p => [(l, p)] | _ => [])).eraseDups
  let moved := entries.zipIdx.flatMap fun ((l, p), k) => (entries.drop (k + 1)).flatMap fun (l', q) =>
    if l = l' then parts.filterMap fun (a, addr) => if a.moved p q ≠ a ∧ parts.contains (a.moved p q, addr) then some (Fact.moved p q a addr) else none else []
  if qs.isEmpty ∧ moved.isEmpty then
    let goal ← open_ (toExpr vc)
    return (goal, goal.mvarId!)
  let n := (places.flatMap (placesOf fun (l : Loc) => match l with | .arg i => [i + 1] | _ => [])).foldl max 0
  let read := (places.flatMap (placesOf fun (l : Loc) => match l with | .entry l p => [(l, p)] | .field l f => (entryOf f).toList.map fun i => (l, Loc.lit (Int.ofNat i)) | _ => [])).eraseDups
  let facts := moved ++ qs.zipIdx.flatMap fun (q, j) =>
    let here := read.filterMap fun (l, p) => if l = q.of then some p else none
    let refuting := qs.zipIdx.filterMap fun (r, m) => if m ≠ j ∧ r.of = q.of ∧ used.contains (r, false) then some (Loc.arg (n + m)) else none
    (if used.contains (q, true) then (here ++ refuting).map (Fact.held j) else []) ++
      (if used.contains (q, false) then .refuted j :: here.map (Fact.apart j) else []) ++
      if !amounts.contains q then [] else .size j :: qs.zipIdx.flatMap fun (r, m) =>
        if m = j ∨ !amounts.contains r ∨ r.of ≠ q.of ∨ r.body ≠ q.body then [] else (if j < m then [.level j m] else []) ++ here.map (Fact.next j m)
  let (n', qs', facts') := (mkRawNatLit n, toExpr qs, toExpr facts)
  let found := toExpr (vc.instances n qs facts)
  let goal ← open_ found
  let same ← byKernel (← mkEq (← mkAppM ``VC.instances #[n', qs', facts', toExpr vc]) found) found
  return (← mkAppM ``instances_sound #[← mkAppM ``holds_of_eq #[same, goal]], goal.mvarId!)

theorem all_of_eq {a b : List VC} (h : a = b) (hb : AllHold b) : ∀ vc ∈ a, ∀ E, vc.holds E := by subst h; exact hb

/-- `sel_outcome_conditions fuel loops` for a rule that names exceptions, or whose method has loops with an invariant. One goal is left for
    the way to the first loop and one for each loop. -/
elab "sel_outcome_conditions " fuel:num ppSpace loops:term:max : tactic => withMainContext do
  let goal ← getMainGoal
  let target ← whnfR (← instantiateMVars (← goal.getType))
  let listed ← elabTermEnsuringType loops (some (← mkAppM ``List #[mkConst ``Invariant]))
  let (contract, asked, body, name) ← match target.getAppFnArgs with
    | (``Contract.Throwing, #[c, a, b]) => pure (c, some a, b, ``throwing)
    | (``Contract.Obligation, #[c, b]) => pure (c, none, b, ``looping)
    | _ => throwError "not a rule about a program"
  let rule : Contract ← readValue contract
  let exceptions : Asked ← match asked with
    | some a => readValue a
    | none => pure []
  let loops : List Invariant ← readValue listed
  let image : Image ← readValue body
  let some decoded := load image | throwError "the body does not decode"
  let loaded ← mkAppM ``load #[body]
  let program := toExpr decoded
  let steps := mkRawNatLit fuel.getNat
  let hload ← byKernel (← mkEq loaded (← mkAppM ``Option.some #[program])) (← mkAppM ``Option.some #[program])
  let askedTerm ← match asked with
    | some a => pure a
    | none => mkAppOptM ``List.nil #[← mkAppM ``Prod #[mkConst ``Exn, mkConst ``Selvage.Expr]]
  let cuts := guessCuts rule exceptions loops decoded fuel.getNat
  let shapes ← mkAppM ``withShapes #[listed, toExpr (cuts.map (·.shape))]
  let conds ← mkAppM ``allVC #[contract, askedTerm, shapes, program, steps]
  let found := allVC rule exceptions cuts decoded fuel.getNat
  let vcs := toExpr found
  let hvc ← byKernel (← mkEq conds vcs) vcs
  let mut goals := []
  let mut proof := mkConst ``AllHold.nil
  for vc in found.reverse do
    let (holds, left) ← withInstances vc
    goals := left :: goals
    proof ← mkAppM ``AllHold.cons #[holds, proof]
  let all ← mkAppM ``all_of_eq #[hvc, proof]
  let given := if asked.isSome then #[contract, askedTerm, shapes, body, program, steps, hload] else #[contract, shapes, body, program, steps, hload]
  let whole ← mkAppOptM name (given.map some)
  let (args, _, _) ← forallMetaTelescope (← inferType whole)
  let [valid, types, rest] := args.toList | throwError "unexpected statement"
  rest.mvarId!.assign all
  goal.assign (mkAppN whole args)
  replaceMainGoal (valid.mvarId! :: types.mvarId! :: goals)


/-- The condition under which a comparison of strings has a value ends in this. As an assumption it says nothing and leaves `omega` a choice. -/
theorem or_neg (p : Prop) : (p ∨ ¬ p) = True := eq_true (Classical.em p)

/-- The conditions as statements about unknown integers, one goal per path. -/
macro "sel_split" : tactic => `(tactic| (
  -- The conditions of a long method are nested deeper than the 512 levels Lean allows by default.
  set_option maxRecDepth 4096 in
  simp only [VC.holds, Env.prop, or_neg, int_lit, int_add, int_sub, int_mul, int_div, int_mod, int_quot, int_band, int_wrap32, int_wrap64, int_uns32, int_uns64, int_dec, int_flag, int_ite, int_join, int_char, int_ask, int_cap, int_written, Bool.false_eq_true, ite_true, ite_false,
    true_iff, iff_true, false_iff, iff_false, not_true_eq_false, not_false_eq_true, true_and, and_true, false_and, and_false,
    true_or, or_true, false_or, or_false, true_implies, false_implies, implies_true, ite_true, ite_false]
  try sel_unknowns
  sel_paths))

/-- Runs a step that rewrites with what the path knows and may not come to an end: on a path that cannot be taken a fact can be `x = x + 1`. `try` does not
    catch that Lean gives up on such a step because it goes too deep, so the whole proof would end there. Here it is a step that failed, as any other. -/
elab "sel_or_fail " step:tacticSeq : tactic => do
  let start ← saveState
  tryCatchRuntimeEx (evalTactic step) fun e => do
    unless e.isMaxRecDepth do throw e
    start.restore
    throwError "the step does not come to an end"

/-- A comparison of two numbers without a choice in it. -/
private def isComparison (e : Lean.Expr) : Bool :=
  let compares := match e.getAppFnArgs with
    | (``Eq, #[.const ``Int _, _, _]) | (``LE.le, #[.const ``Int _, _, _, _]) | (``LT.lt, #[.const ``Int _, _, _, _]) => true
    | _ => false
  compares && !e.hasLooseBVars && (e.find? (·.isConstOf ``ite)).isNone

/-- The comparisons in a statement, each once. -/
private def comparisonsOf (e : Lean.Expr) (found : Array Lean.Expr := #[]) : MetaM (Array Lean.Expr) := do
  let all ← IO.mkRef found
  e.forEach fun e => do
    if isComparison e then all.modify fun all => if all.contains e then all else all.push e
  all.get

/-- What is left of a statement once its comparisons are decided. -/
private def connectives : MetaM SimpTheorems := do
  let mut laws : SimpTheorems := {}
  for law in [``ite_true, ``ite_false, ``true_and, ``and_true, ``false_and, ``and_false, ``true_or, ``or_true, ``false_or, ``or_false,
      ``iff_true, ``true_iff, ``iff_false, ``false_iff, ``not_true_eq_false, ``not_false_eq_true, ``eq_self, ``iff_self] do
    laws ← laws.addConst law
  return laws

/-- The comparisons an assumption states or denies, each with its proof. A choice between statements is none. -/
private partial def stated (type proof : Lean.Expr) (found : Array (Lean.Expr × Bool × Lean.Expr)) : Array (Lean.Expr × Bool × Lean.Expr) :=
  match type.getAppFnArgs with
  | (``And, #[a, b]) => stated b (mkApp3 (mkConst ``And.right) a b proof) (stated a (mkApp3 (mkConst ``And.left) a b proof) found)
  | (``Not, #[a]) => if isComparison a then found.push (a, false, proof) else found
  | _ => if isComparison type then found.push (type, true, proof) else found

/-- Whether an assumption leaves a choice, as "these are two objects, or their fields are equal" does. -/
private def leavesChoice (type : Lean.Expr) : Bool := (type.find? (·.isConstOf ``Or)).isSome

/-- The assumptions of a goal with their statements. -/
private def assumptions : MetaM (Array (LocalDecl × Lean.Expr)) := do
  let mut all := #[]
  for d in ← getLCtx do
    unless d.isImplementationDetail do
      if ← isProp d.type then all := all.push (d, ← instantiateMVars d.type)
  return all

/-- Replaces every comparison of `subjects` that the path states or denies word for word, or with its sides exchanged. -/
private def byStated (subjects : Array Lean.Expr) : MetaM (Option Simp.Context) := do
  let mut asked := #[]
  for e in subjects do asked ← comparisonsOf e asked
  let mut facts ← connectives
  let mut known := 0
  for (d, type) in ← assumptions do
    -- An assumption with a choice may be the one to simplify, and must not be used on itself.
    if leavesChoice type then continue
    for (c, holds, proof) in stated type d.toExpr #[] do
      let add (facts : SimpTheorems) (proof : Lean.Expr) := do
        facts.add (.other (.num `stated known)) #[] (← mkAppM (if holds then ``eq_true else ``eq_false) #[proof])
      if asked.contains c then
        facts ← add facts proof
        known := known + 1
      if let some (type, a, b) := c.eq? then
        if asked.contains (← mkEq b a) then
          facts ← add facts (← if holds then mkEqSymm proof else mkAppOptM ``Ne.symm #[type, a, b, proof])
          known := known + 1
  if known = 0 then return none
  return some (← Simp.mkContext (simpTheorems := #[facts]) (congrTheorems := ← getSimpCongrTheorems))

/-- Decides a statement with `omega`, without some of the assumptions, and returns `p = False` or `p = True`: `simp` would use a proof of an equality
    to replace its left side, and does not find `¬ p` in the `p → False` that `omega` proves. -/
private def decided? (p : Lean.Expr) (without : Array FVarId := #[]) : TacticM (Option Lean.Expr) := do
  for (type, reading) in [(mkNot p, ``eq_false), (p, ``eq_true)] do
    let state ← saveState
    let goal ← mkFreshExprMVar type
    try
      let rest ← Tactic.run (← goal.mvarId!.tryClearMany without) (evalTactic (← `(tactic| sel_linear)))
      if rest.isEmpty then return some (mkApp2 (mkConst reading) p (← instantiateMVars goal))
    catch _ => pure ()
    state.restore
  return none

private def unknownsOf (e : Lean.Expr) : FVarIdSet := (collectFVars {} e).fvarSet
private def within (a b : FVarIdSet) : Bool := a.all fun x => b.contains x

/-- The statements with a choice in an assumption, a conjunction taken apart, each by its unknowns. -/
private partial def choicesOf (type : Lean.Expr) : Array FVarIdSet :=
  let parts := match type.getAppFnArgs with
    | (``And, #[a, b]) => choicesOf a ++ choicesOf b
    | _ => #[]
  if leavesChoice type then parts.push (unknownsOf type) else parts

/-- The parts of a statement that join others with "and" or "or", outer ones first. -/
private partial def partsOf (e : Lean.Expr) (found : Array Lean.Expr := #[]) : Array Lean.Expr :=
  if e.hasLooseBVars then found else
  let found := match e.getAppFnArgs with
    | (``And, _) | (``Or, _) => if found.contains e then found else found.push e
    | _ => found
  e.getAppArgs.foldl (fun found a => partsOf a found) found

/-- Decides the parts of the question that the path has answered in other words. After a joined call (ADR-38) the path knows one statement about all
    comparisons of the call, and the rule may ask for it with the sides exchanged. Such a part speaks about the same unknowns as the answer, or about some
    of them if the path has already removed the others from the question (issue 171), so `omega` gets only what the path says about the unknowns of the
    answer. What stands in an answered part is not asked again. -/
elab "sel_answered" : tactic => withMainContext do
  let goal ← getMainGoal
  let all ← assumptions
  let known := all.map fun (d, type) => (d.fvarId, unknownsOf type, choicesOf type)
  let mut facts ← connectives
  let mut answered : Array Lean.Expr := #[]
  for part in partsOf (← instantiateMVars (← goal.getType)) do
    -- `simp` starts inside. A decided part of a decided part would change that one before its own answer is found.
    if answered.any fun outer => (outer.find? (· == part)).isSome then continue
    let word (reading : Name) (d : LocalDecl) := mkApp2 (mkConst reading) part d.toExpr
    let stated := (all.find? (·.2 == part)).map fun (d, _) => word ``eq_true d
    if let some proof := stated <|> (all.find? (·.2 == mkNot part)).map fun (d, _) => word ``eq_false d then
      facts ← facts.add (.other (.num `answered answered.size)) #[] proof
      answered := answered.push part
      continue
    unless leavesChoice part do continue
    let mine := unknownsOf part
    let answers (exactly : Bool) := known.find? fun (_, _, choices) => choices.any fun c => within mine c && (!exactly || within c mine)
    let some (_, about, _) := answers true <|> answers false | continue
    if let some proof ← decided? part (known.filterMap fun (h, unknowns, _) => if within unknowns about then none else some h) then
      facts ← facts.add (.other (.num `answered answered.size)) #[] proof
      answered := answered.push part
  if answered.isEmpty then throwError "the path answers no part"
  let context ← Simp.mkContext (simpTheorems := #[facts]) (congrTheorems := ← getSimpCongrTheorems)
  replaceMainGoal (← simpTarget goal context).1.toList

/-- Removes from each choice among the assumptions the parts that another assumption denies as a whole. A rule about exceptions says that one of its conditions
    holds, and the path has denied each: `omega` would go through the combinations of all their comparisons. Fails if there is no such part. -/
elab "sel_denied" : tactic => withMainContext do
  let all ← assumptions
  let denied := all.filterMap fun (d, type) => match type.getAppFnArgs with
    | (``Not, #[p]) => if p.isAppOf ``And || p.isAppOf ``Or then some (p, mkApp2 (mkConst ``eq_false) p d.toExpr) else none
    | _ => none
  -- A denial is no choice to simplify: it would be used on itself.
  let choices := all.filter fun (_, type) => (type.isAppOf ``Or || type.isAppOf ``And) && (partsOf type).any fun part => denied.any (·.1 == part)
  if choices.isEmpty then throwError "no part of a choice is denied"
  let mut facts ← connectives
  for ((_, proof), n) in denied.zipIdx do facts ← facts.add (.other (.num `denied n)) #[] proof
  let context ← Simp.mkContext (simpTheorems := #[facts]) (congrTheorems := ← getSimpCongrTheorems)
  let (left, _) ← simpGoal (← getMainGoal) context (simplifyTarget := false) (fvarIdsToSimp := choices.map (·.1.fvarId))
  replaceMainGoal (left.map (·.2)).toList

/-- Decides the question by the comparisons the path states or denies. -/
elab "sel_compared" : tactic => withMainContext do
  let goal ← getMainGoal
  let some context ← byStated #[← instantiateMVars (← goal.getType)] | throwError "the path states no comparison of the question"
  replaceMainGoal (← simpTarget goal context).1.toList

/-- Looks up what the assumptions state: first for the question, then for the choices among the assumptions, until nothing changes. -/
private partial def lookUp (goal : MVarId) : MetaM (Option MVarId) := goal.withContext do
  let goal? ← match ← byStated #[← instantiateMVars (← goal.getType)] with
    | some context => (·.1) <$> simpTarget goal context
    | none => pure (some goal)
  let some goal := goal? | return none
  let [goal] ← goal.casesRec fun d => return (← instantiateMVars d.type).isAppOfArity ``And 2 && leavesChoice d.type
    | throwError "a conjunction has one case"
  goal.withContext do
    let choices := (← assumptions).filter (leavesChoice ·.2)
    let some context ← byStated (choices.map (·.2)) | return some goal
    let (left, _) ← simpGoal goal context (simplifyTarget := false) (fvarIdsToSimp := choices.map (·.1.fvarId))
    let some (_, goal) := left | return none
    lookUp goal

/-- Decides what the path has already asked. The path went one way at every comparison of the method, so a rule that repeats these
    comparisons is decided by looking them up; `omega` would go through the combinations of all of them. The choices among the assumptions
    are decided in the same way: that two references are one object says that their fields are equal, and so on along the fields. -/
elab "sel_stated" : tactic => do
  replaceMainGoal (← lookUp (← getMainGoal)).toList

/-- `omega` without the assumptions that leave a choice. Most paths do not need them, and each one doubles the cases. Fails if there are none. -/
elab "sel_omega_stated" : tactic => withMainContext do
  let choices := (← assumptions).filter (leavesChoice ·.2)
  if choices.isEmpty then throwError "no assumption leaves a choice"
  replaceMainGoal [← (← getMainGoal).tryClearMany (choices.map (·.1.fvarId))]
  evalTactic (← `(tactic| sel_linear))

/-- "These are two objects, or their fields are equal", and several of these. -/
private partial def saysSameObject (type : Lean.Expr) : Bool :=
  match type.getAppFnArgs with
  | (``And, #[a, b]) => saysSameObject a && saysSameObject b
  | (``Or, #[a, _]) => match a.getAppFnArgs with
    | (``Not, #[a]) => match a.getAppFnArgs with
      | (``Eq, #[_, x, y]) => x.isFVar && y.isFVar
      | _ => false
    | _ => false
  | _ => false

/-- `omega` without the assumptions that two references may be one object. A comparison of two objects field by field never needs them, and
    there is one for each pair of references. Fails if there are none. -/
elab "sel_omega_apart" : tactic => withMainContext do
  let same := (← assumptions).filter (saysSameObject ·.2)
  if same.isEmpty then throwError "no assumption is about one object"
  replaceMainGoal [← (← getMainGoal).tryClearMany (same.map (·.1.fvarId))]
  evalTactic (← `(tactic| sel_linear))

/-- One path, first without the assumptions that leave a choice, then with what is left of them. -/
elab "sel_omega" : tactic => withMainContext do
  if (← assumptions).any (leavesChoice ·.2) then
    evalTactic (← `(tactic| first
      | sel_omega_stated
      | (sel_or_fail sel_stated
         all_goals first
           | sel_omega_stated
           | sel_omega_apart
           | sel_linear)))
  else evalTactic (← `(tactic| sel_linear))

/-- Whether an assumption is one that `VC.instances` gives: that a condition about every entry holds, or something else; or that a number of entries is not above its bound, or zero. Where a pass takes one of two numbers, `sel_unknowns` gives
    no names, because the `if` keeps the terms in its instance. -/
private partial def saysOfEvery (type : Lean.Expr) : Bool :=
  let named (e : Lean.Expr) := match e.getAppFnArgs with
    | (``Eq, #[_, a, b]) => (a.isFVar || isAtom a) && b.int? == some 1
    | _ => false
  match type.getAppFnArgs with
  | (``Or, #[a, b]) => named a || a.isAppOfArity ``Not 1 && named a.appArg! || (match a.getAppFnArgs, b.getAppFnArgs with
    | (``LE.le, #[_, _, c, _]), (``Eq, #[_, c', zero]) => c.isFVar && c == c' && zero.int? == some 0
    | _, _ => false)
  | (``And, #[_, b]) => saysOfEvery b
  | _ => false

/-- One path with conditions about every entry. They leave many choices, and `lia` looks at a choice only when it matters. `omega` would go through all combinations. -/
elab "sel_every" : tactic => withMainContext do
  unless (← assumptions).any (saysOfEvery ·.2) do throwError "no condition about every entry"
  evalTactic (← `(tactic| lia))

/-- Fewer comparisons than this in one goal are left to `omega` together. -/
private def manyComparisons := 6

/-- Decides the comparisons of a goal one by one, by what the path says, and removes the choices they stand in. `omega` alone would go
    through the combinations of them. A question that is denied is not touched: `omega` assumes it and looks for one contradiction, which is
    faster than an answer for each comparison. A path that cannot be taken is closed. Fails if there are only a few or none can be decided. -/
elab "sel_decided" : tactic => withMainContext do
  let goal ← getMainGoal
  let target ← instantiateMVars (← goal.getType)
  if target.isAppOfArity ``Not 1 then throwError "a denied question"
  let comparisons ← comparisonsOf target
  if comparisons.size < manyComparisons then throwError "only a few comparisons"
  -- On a path that cannot be taken every comparison can be decided, one way as well as the other. One question closes it. It is asked only here: on a
  -- possible path `omega` fails only after it has tried everything, which costs more than it saves where there are few comparisons (issue 170).
  if let some no ← byOmega (mkConst ``False) then
    goal.assign (← mkFalseElim target no)
    replaceMainGoal []
    return
  let mut facts ← connectives
  let mut decided := 0
  for c in comparisons do
    if let some proof ← decided? c then
      facts ← facts.add (.other (.num `decided decided)) #[] proof
      decided := decided + 1
  if decided = 0 then throwError "nothing is decided"
  let context ← Simp.mkContext (simpTheorems := #[facts]) (congrTheorems := ← getSimpCongrTheorems)
  let (left, _) ← simpTarget goal context
  replaceMainGoal left.toList

/-- One path, by what is known about its products, quotients and common digits. -/
macro "sel_by_facts" : tactic => `(tactic| (
  apply Classical.byContradiction
  intro _
  sel_facts
  first
    | sel_linear
    -- A second round: what simplified the operands of a quotient lets the quotient itself be simplified.
    | (sel_quotients
       try sel_ranges at *
       try sel_ranges at *
       all_goals (
         sel_facts
         sel_linear))))

/-- More choices than this are not taken apart: each one doubles the paths. -/
private def mostChoices := 4

/-- Takes the choices apart that stand in a product, a quotient or common digits and that the path does not decide. `omega` splits the
    others itself, but these terms are names for it. Fails if there is none. -/
elab "sel_choices" : tactic => do
  let rec go : Nat → TacticM Unit
    | 0 => withMainContext do
      if (← openChoice).isSome then throwError "too many choices"
    | left + 1 => withMainContext do
      let some c ← openChoice | return
      let c ← Term.exprToSyntax c
      evalTactic (← `(tactic| (by_cases _h : $c) <;> try sel_ranges at *))
      let mut rest := []
      for g in ← getUnsolvedGoals do
        setGoals [g]
        go left
        rest := rest ++ (← getUnsolvedGoals)
      setGoals rest
  unless (← openChoice).isSome do throwError "no choice"
  go mostChoices

/-- One path that `omega` alone does not decide. What `sel_ranges` simplifies can already be the whole goal, so nothing after it may ask for one. -/
macro "sel_harder" : tactic => `(tactic| (
  -- From here on the question is refuted, so that it counts as known.
  try intro _
  sel_kept
  try sel_ranges at *
  all_goals first
    | sel_linear
    | sel_joins
    | sel_by_facts
    | (sel_choices
       all_goals first
         | sel_linear
         | sel_by_facts)))

/-- Decides every path it can; the others stay as open goals. -/
macro "sel_terms" : tactic => `(tactic| (
  sel_split
  all_goals try sel_texts
  all_goals try sel_or_fail sel_compared
  all_goals try sel_or_fail sel_answered
  all_goals try sel_or_fail sel_denied
  all_goals try sel_bounds
  all_goals try sel_every
  all_goals try sel_decided
  all_goals try sel_omega
  all_goals first
    | sel_harder
    | skip))

/-- The same for a question where one open path is already the answer: it fails at the first one and does not look at the others. -/
macro "sel_all_terms" : tactic => `(tactic| (
  sel_split
  all_goals try sel_texts
  all_goals try sel_or_fail sel_compared
  all_goals try sel_or_fail sel_answered
  all_goals try sel_or_fail sel_denied
  all_goals try sel_bounds
  all_goals try sel_every
  all_goals try sel_decided
  first
    | (all_goals first
        | sel_omega
        | sel_harder)
    | fail "a path stays open"))

macro_rules | `(tactic| sel_probe) => `(tactic| sel_all_terms)

macro "sel_program " fuel:num : tactic => `(tactic| (
  sel_conditions $fuel
  · decide +kernel
  · decide +kernel
  all_goals (
    intro E
    sel_terms)))

/-- The same for a rule that names exceptions, or whose method has loops with the given invariants. -/
macro "sel_outcomes " fuel:num ppSpace loops:term:max : tactic => `(tactic| (
  sel_outcome_conditions $fuel $loops
  · decide +kernel
  · decide +kernel
  all_goals (
    intro E
    sel_terms)))

-- issue 351
theorem Returns.of_done {p : Program} {Q f w v u}
    (h : step p f w = .done (.returned v u)) (post : Q v u) :
    Returns p Q f w := ⟨1, v, u, by rw [run, h]; rfl, post⟩

/-- Follow a loop-free frame until return, leaving one postcondition per path.
    Debug builds may store a comparison as a flag before branching. Split that
    flag only when reduction stops, and never split inside the postcondition. -/
macro "sel_float_run" : tactic =>
  `(tactic| (
    repeat' first
      | refine Returns.of_reaches (.next rfl .refl) ?_
      | (fail_if_success refine Returns.of_done rfl ?_
         first | (unfold Selvage.Cil.flag; split) | split)
    all_goals refine Returns.of_done rfl ?_))

end Selvage.Program
