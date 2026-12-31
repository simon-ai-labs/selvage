import Selvage.Program.Refines
import Selvage.Program.Satisfiable
import Selvage.Program.Free
import Selvage.Program.Spans

/-!
# Small ranges: every case is run

If the types and the precondition leave few values for every parameter, the program is run in the kernel for each of them and the
postcondition is decided (`Contract.byCases`). That needs no arithmetic and no unrolling of paths: loops, calls of static methods and products of variables
are covered like everything else the model runs. The program must not touch objects or static fields (`Instr.isFree`), because then
its run is the same on every heap (`run_free`).
-/

namespace Selvage.Program
open Selvage

/-! ## All cases -/

def ints (lo hi : Int) : List Int := (List.range (hi - lo + 1).toNat).map fun (n : Nat) => lo + (n : Int)

theorem mem_ints {lo hi n : Int} (h : lo ≤ n ∧ n ≤ hi) : n ∈ ints lo hi :=
  List.mem_map.mpr ⟨(n - lo).toNat, List.mem_range.mpr (by omega), by omega⟩

/-- The values of a type that lie in an interval. -/
def Kind.values (s : Span) : Kind → List Value
  | .bool => [.num (.i32 0), .num (.i32 1)]
  | .int32 => (ints (max s.1 (-2 ^ 31)) (min s.2 (2 ^ 31 - 1))).map fun n => .num (.i32 (BitVec.ofInt 32 n))
  | .int64 => (ints s.1 s.2).map fun n => .num (.i64 (BitVec.ofInt 64 n))
  | .num t => (ints (max s.1 t.range.1) (min s.2 t.range.2)).map fun n => .num (bits t.wide n)
  | _ => []

def every : List (List Value) → (List Value → Bool) → Bool
  | [], f => f []
  | vs :: rest, f => vs.all fun v => every rest fun args => f (v :: args)

/-- The contract reads its arguments, each once and in order, and they are numbers of a fixed width and truth values. -/
def plainAt (n : Nat) : List Kind → List Observation → Bool
  | [], [] => true
  | k :: ks, .value ⟨.arg m, [], true⟩ ty :: os => m == n && (scalarTy (some k) == some ty && Cil.supportedType ty) && plainAt (n + 1) ks os
  | _, _ => false

/-- Of the functions of texts nothing is asked here. -/
def noWorld : World := ⟨[], fun _ => .ref none, .base⟩

def caseHolds (c : Contract) (p : Program) (fuel : Nat) (args : List Value) : Bool :=
  let seen := c.observe.map (·.read p.image ⟨args, [], [], none, noWorld.texts⟩)
  if Selvage.Holds seen none c.requires then
    match enter p p.image.entry args with
    | none => false
    | some f => match run p fuel f noWorld with
      | .returned v _ => decide (Selvage.Holds seen (resultVal c.returns v) c.ensures)
      | _ => false
  else true

def spans (e : Expr) : List Kind → Nat → List (List Value)
  | [], _ => []
  | k :: ks, n => k.values (span n e) :: spans e ks (n + 1)

/-- Runs the program for every argument the precondition can admit. -/
def allCases (c : Contract) (p : Program) (fuel : Nat) : Bool :=
  c.items.isEmpty && p.codes.all (·.2.isFree) && p.image.externals.all (·.2.isFree) && plainAt 0 c.params c.observe && every (spans c.requires c.params 0) (caseHolds c p fuel)

theorem plain_read {i : Image} {a : List Value} {b x b' x' : List Obj} {r r' : Option Value} {t t' : Texts} : ∀ {ks : List Kind} {os : List Observation} {n : Nat},
    plainAt n ks os = true → os.map (·.read i ⟨a, b, x, r, t⟩) = os.map (·.read i ⟨a, b', x', r', t'⟩)
  | [], [], _, _ => rfl
  | [], _ :: _, _, h | _ :: _, [], _, h => by simp [plainAt] at h
  | k :: ks, o :: os, n, h => by
    unfold plainAt at h
    split at h
    · cases ‹_ :: _ = []›
    · rename_i e1 e2
      cases e1; cases e2
      simp only [Bool.and_eq_true] at h
      rw [List.map_cons, List.map_cons, plain_read h.2]
      rfl
    · cases h

theorem every_sound {f : List Value → Bool} : ∀ {l : List (List Value)} {args : List Value}, every l f = true → args.length = l.length →
    (∀ (i : Nat) (vs : List Value) (v : Value), l[i]? = some vs → args[i]? = some v → v ∈ vs) → f args = true
  | [], [], h, _, _ => h
  | vs :: l, v :: args, h, hl, hm => by
    simp only [every, List.all_eq_true] at h
    exact every_sound (f := fun args => f (v :: args)) (h v (hm 0 vs v rfl rfl)) (by simpa using hl) fun i ws w a b => hm (i + 1) ws w (by simpa using a) (by simpa using b)

theorem spans_length (e : Expr) : ∀ (ks : List Kind) (n : Nat), (spans e ks n).length = ks.length
  | [], _ => rfl
  | _ :: ks, n => by simp [spans, spans_length e ks (n + 1)]

theorem spans_get {e : Expr} : ∀ {ks : List Kind} {n i : Nat} {vs : List Value}, (spans e ks n)[i]? = some vs → ∃ k, ks[i]? = some k ∧ vs = k.values (span (n + i) e)
  | [], _, _, _, h => by simp [spans] at h
  | k :: ks, n, 0, vs, h => by simp [spans] at h; exact ⟨k, rfl, h.symm⟩
  | k :: ks, n, i + 1, vs, h => by
    obtain ⟨k', hk, hv⟩ := spans_get (n := n + 1) (by simpa [spans] using h)
    exact ⟨k', by simpa using hk, by rw [hv]; congr 2; omega⟩

theorem plain_get : ∀ {ks : List Kind} {os : List Observation} {n i : Nat} {k : Kind}, plainAt n ks os = true → ks[i]? = some k →
    ∃ ty, os[i]? = some (.value ⟨.arg (n + i), [], true⟩ ty) ∧ scalarTy (some k) = some ty ∧ Cil.supportedType ty = true
  | [], _, _, _, _, _, h => by simp at h
  | _ :: _, [], _, _, _, h, _ => by simp [plainAt] at h
  | k :: ks, o :: os, n, i, k', h, hk => by
    unfold plainAt at h
    split at h
    · cases ‹_ :: _ = []›
    · rename_i e1 e2
      cases e1; cases e2
      simp only [Bool.and_eq_true, beq_iff_eq] at h
      cases i with
      | zero => simp at hk; subst hk; exact ⟨_, by rw [h.1.1]; rfl, h.1.2⟩
      | succ i =>
        obtain ⟨ty, ho, hs⟩ := plain_get h.2 (by simpa using hk)
        exact ⟨ty, by rw [List.getElem?_cons_succ, ho]; congr 4; omega, hs⟩
    · cases h

theorem values_sound {i : Image} {heap : List Obj} {k : Kind} {v : Value} {ty : Ty} {x : Val} {s : Span} (hv : HasKind i heap k v) (hk : scalarTy (some k) = some ty) (hb : Cil.supportedType ty = true)
    (hx : toVal ty v = some x) (hs : x.lies s) : v ∈ k.values s := by
  cases k <;> cases hk <;> try contradiction
  · rcases hv with rfl | rfl <;> simp [Kind.values]
  · obtain ⟨b, rfl⟩ := hv
    cases hx
    have := in32_toInt b; unfold In32 at this
    exact List.mem_map.mpr ⟨b.toInt, mem_ints (by simp only [Selvage.Val.lies] at hs; omega), by rw [BitVec.ofInt_toInt]⟩
  · obtain ⟨b, rfl⟩ := hv
    cases hx
    exact List.mem_map.mpr ⟨b.toInt, mem_ints hs, by rw [BitVec.ofInt_toInt]⟩
  · rename_i t
    obtain ⟨b, rfl, hw, hlo, hhi⟩ := hv
    have back32 (c : BitVec 32) : BitVec.ofInt 32 (c.toNat : Int) = c := by
      apply BitVec.eq_of_toNat_eq; have := toNat_ofInt32 (c.toNat : Int); have := c.isLt; omega
    have back64 (c : BitVec 64) : BitVec.ofInt 64 (c.toNat : Int) = c := by
      apply BitVec.eq_of_toNat_eq; have := toNat_ofInt64 (c.toNat : Int); have := c.isLt; omega
    cases b with
    | i32 b =>
      have := b.isLt
      cases t <;> simp only [wide, NumTy.wide, reduceCtorEq] at hw <;> cases hx <;> simp only [Selvage.Val.lies] at hs <;> simp only [signed, NumTy.slot, NumTy.range] at hlo hhi
      all_goals first
        | exact List.mem_map.mpr ⟨b.toInt, mem_ints (by simp only [NumTy.range]; omega), by simp only [bits, NumTy.wide, Bool.false_eq_true, ite_false, BitVec.ofInt_toInt]⟩
        | exact List.mem_map.mpr ⟨b.toNat, mem_ints (by simp only [NumTy.range]; omega), by simp only [bits, NumTy.wide, Bool.false_eq_true, ite_false, back32]⟩
    | i64 b =>
      have := b.isLt
      cases t <;> simp only [wide, NumTy.wide, reduceCtorEq] at hw <;> cases hx <;> simp only [Selvage.Val.lies] at hs <;> simp only [signed, NumTy.slot, NumTy.range] at hlo hhi
      all_goals first
        | exact List.mem_map.mpr ⟨b.toInt, mem_ints (by simp only [NumTy.range]; omega), by simp only [bits, NumTy.wide, ite_true, BitVec.ofInt_toInt]⟩
        | exact List.mem_map.mpr ⟨b.toNat, mem_ints (by simp only [NumTy.range]; omega), by simp only [bits, NumTy.wide, ite_true, back64]⟩

theorem byCases {c : Contract} {p : Program} (fuel : Nat) (h : allCases c p fuel = true) : Holds c p := by
  simp only [allCases, Bool.and_eq_true, List.isEmpty_iff] at h
  obtain ⟨⟨⟨⟨hitems, hfree⟩, hext⟩, hplain⟩, hall⟩ := h
  have read (v : View) : c.read p.image v = c.observe.map (·.read p.image v) := by simp [Contract.read, hitems]
  intro args w _ hargs _ hreq
  rw [read] at hreq
  have hcase : caseHolds c p fuel args = true := by
    refine every_sound hall (by rw [spans_length, hargs.length]) fun i vs v hvs hv => ?_
    obtain ⟨k, hk, rfl⟩ := spans_get hvs
    obtain ⟨ty, ho, hty, hscalar⟩ := plain_get hplain hk
    obtain ⟨v', hv', hkind⟩ := hargs.get hk
    rw [hv] at hv'; cases hv'
    simp only [Nat.zero_add] at ho ⊢
    have hs := sure_reads (v := ⟨args, w.heap, w.heap, none, w.texts⟩) (old := true) hargs (by rw [hk]; exact hty)
    obtain ⟨x, hx⟩ := Option.isSome_iff_exists.mp hs
    have hread : (c.observe.map (·.read p.image ⟨args, w.heap, w.heap, none, w.texts⟩))[i]? = some x := by
      rw [List.getElem?_map, ho]; simp only [Option.map_some, Observation.read, hx, Option.getD_some]
    refine values_sound hkind hty hscalar ?_ (span_sound hread _ hreq)
    simpa [Place.at, hv, deref] using hx
  have same := fun b x r => plain_read (i := p.image) (a := args) (b := b) (x := x) (b' := []) (x' := []) (r := r) (r' := none) (t := w.texts) (t' := noWorld.texts) hplain
  unfold caseHolds at hcase
  rw [same] at hreq
  simp only [hreq, ↓reduceIte] at hcase
  split at hcase
  · cases hcase
  · rename_i f hf
    split at hcase
    · rename_i v w' hrun
      refine ⟨f, fuel, v, w, hf, ?_, ?_⟩
      · rw [run_free hfree hext w fuel (enter_free hfree hf) noWorld, hrun]; rfl
      · rw [read, same]; exact of_decide_eq_true hcase
    · cases hcase

theorem obligation_byCases {c : Contract} {body : Image} {p : Program} (fuel : Nat) (hload : load body = some p) (hvalid : p.valid = true)
    (htypes : (body.method body.entry).any (fun m => m.params == c.params && m.returns == c.returns) = true) (h : allCases c p fuel = true) :
    c.Obligation body := ⟨p, hload, hvalid, htypes, byCases fuel h⟩

open Lean Meta Elab Tactic in
/-- `sel_cases n` proves the obligation of a program by running it for every admitted input; `n` bounds the instructions of a run. -/
elab "sel_cases " fuel:num : tactic => withMainContext do
  let goal ← getMainGoal
  let some (c, body) := (← whnfR (← instantiateMVars (← goal.getType))).app2? ``Contract.Obligation | throwError "not an obligation about a program"
  let some p := load (← readValue body) | throwError "the program lies outside the profile"
  let program := toExpr p
  let loaded ← byKernel (← mkEq (← mkAppM ``load #[body]) (← mkAppM ``Option.some #[program])) (← mkAppM ``Option.some #[program])
  replaceMainGoal (← goal.apply (← mkAppOptM ``obligation_byCases #[c, body, program, mkRawNatLit fuel.getNat, loaded]))
  evalTactic (← `(tactic| all_goals decide +kernel))

end Selvage.Program
