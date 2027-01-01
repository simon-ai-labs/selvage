import Selvage.Program.Texts
import Selvage.Program.Bounded

/-!
# Facts about products, quotients and common digits

`omega` treats a product of two unknowns, a quotient with an unknown divisor, `bitAnd` of two unknowns and a rounded sum of `decimal` as names without a meaning.
`sel_facts` looks for them in the goal and in what is known on the path, and adds what the ranges of their operands say about them. Every
fact is a theorem below, its conditions are proven by `sel_linear`, which is `omega` with an end; which facts are tried proves nothing.
-/

namespace Selvage.Program
open Lean Meta Elab Tactic

section
variable {a b c l l' u u' : Int}

theorem product_ll (h : l ≤ a) (h' : l' ≤ b) : l * b + l' * a - l * l' ≤ a * b := by
  have := Int.mul_nonneg (Int.sub_nonneg_of_le h) (Int.sub_nonneg_of_le h')
  rw [Int.sub_mul, Int.mul_sub, Int.mul_sub, Int.mul_comm a l'] at this; omega
theorem product_uu (h : a ≤ u) (h' : b ≤ u') : u * b + u' * a - u * u' ≤ a * b := by
  have := Int.mul_nonneg (Int.sub_nonneg_of_le h) (Int.sub_nonneg_of_le h')
  rw [Int.sub_mul, Int.mul_sub, Int.mul_sub, Int.mul_comm a u'] at this; omega
theorem product_lu (h : l ≤ a) (h' : b ≤ u') : a * b ≤ l * b + u' * a - l * u' := by
  have := Int.mul_nonneg (Int.sub_nonneg_of_le h) (Int.sub_nonneg_of_le h')
  rw [Int.sub_mul, Int.mul_sub, Int.mul_sub, Int.mul_comm a u'] at this; omega
theorem product_ul (h : a ≤ u) (h' : l' ≤ b) : a * b ≤ u * b + l' * a - u * l' := by
  have := Int.mul_nonneg (Int.sub_nonneg_of_le h) (Int.sub_nonneg_of_le h')
  rw [Int.sub_mul, Int.mul_sub, Int.mul_sub, Int.mul_comm a l'] at this; omega

/-- A number times itself is not negative. -/
theorem square (a : Int) : 0 ≤ a * a := by
  rcases Int.le_total 0 a with h | h
  · exact Int.mul_nonneg h h
  · exact Int.mul_nonneg_of_nonpos_of_nonpos h h

/-- The squares of a difference and of a sum, written out. -/
theorem squares (a b : Int) : 0 ≤ a * a - 2 * (a * b) + b * b ∧ 0 ≤ a * a + 2 * (a * b) + b * b := by
  have h1 := square (a - b)
  have h2 := square (a + b)
  rw [Int.sub_mul, Int.mul_sub, Int.mul_sub, Int.mul_comm b a] at h1
  rw [Int.add_mul, Int.mul_add, Int.mul_add, Int.mul_comm b a] at h2
  omega

/-- Two products with a common factor are ordered as their other factors are. -/
theorem ordered_l (h : a ≤ c) (h' : l ≤ b) : l * c - l * a ≤ c * b - a * b := by
  have := Int.mul_nonneg (Int.sub_nonneg_of_le h) (Int.sub_nonneg_of_le h')
  rw [Int.sub_mul, Int.mul_sub, Int.mul_sub, Int.mul_comm c l, Int.mul_comm a l] at this; omega
theorem ordered_u (h : a ≤ c) (h' : b ≤ u) : c * b - a * b ≤ u * c - u * a := by
  have := Int.mul_nonneg (Int.sub_nonneg_of_le h) (Int.sub_nonneg_of_le h')
  rw [Int.sub_mul, Int.mul_sub, Int.mul_sub, Int.mul_comm c u, Int.mul_comm a u] at this; omega

/-- Two products of numbers that are not negative are ordered if their factors are. -/
theorem ordered_both (h0 : 0 ≤ a) (h0' : 0 ≤ b) (h : a ≤ c) (h' : b ≤ l) : a * b ≤ c * l :=
  Int.mul_le_mul h h' h0' (by omega)
theorem ordered_cross (h0 : 0 ≤ a) (h0' : 0 ≤ b) (h : a ≤ l) (h' : b ≤ c) : a * b ≤ c * l := by
  rw [Int.mul_comm c l]; exact ordered_both h0 h0' h h'

/-- No integer lies between two neighbours, so their product is not negative. -/
theorem neighbours (h : a ≤ b + 1 ∧ b ≤ a + 1) : 0 ≤ a * b := by
  rcases Int.le_total 0 a with ha | ha <;> rcases Int.le_total 0 b with hb | hb
  · exact Int.mul_nonneg ha hb
  · rcases (show a = 0 ∨ b = 0 by omega) with e | e <;> simp [e]
  · rcases (show a = 0 ∨ b = 0 by omega) with e | e <;> simp [e]
  · exact Int.mul_nonneg_of_nonpos_of_nonpos ha hb

theorem quotient (h : 0 ≤ a) (h' : 1 ≤ b) : 0 ≤ a.tdiv b ∧ a.tdiv b ≤ a ∧ b * a.tdiv b ≤ a ∧ a < b * a.tdiv b + b := by
  rw [Int.tdiv_eq_ediv_of_nonneg h]
  have h1 := Int.mul_ediv_add_emod a b
  have h2 := Int.emod_nonneg a (show b ≠ 0 by omega)
  have h3 := Int.emod_lt_of_pos a (show 0 < b by omega)
  exact ⟨Int.ediv_nonneg h (by omega), Int.ediv_le_self _ h, by omega, by omega⟩

/-- Whatever the signs: a divisor of 1 or -1 keeps the size of the number, any other at least halves it. -/
theorem quotient_signed (h : b ≠ 0) : b = 1 ∧ a.tdiv b = a ∨ b = -1 ∧ a.tdiv b = -a ∨
    (b < -1 ∨ 1 < b) ∧ (0 ≤ a ∧ -a ≤ 2 * a.tdiv b ∧ 2 * a.tdiv b ≤ a ∨ a ≤ 0 ∧ a ≤ 2 * a.tdiv b ∧ 2 * a.tdiv b ≤ -a) := by
  have pos (x y : Int) (hx : 0 ≤ x) (hy : 2 ≤ y) : 0 ≤ x.tdiv y ∧ 2 * x.tdiv y ≤ x := by
    obtain ⟨h1, _, h3, _⟩ := quotient hx (show 1 ≤ y by omega)
    have := Int.mul_le_mul_of_nonneg_right hy h1
    omega
  by_cases h1 : b = 1
  · subst h1; simp
  by_cases h2 : b = -1
  · subst h2; right; left; exact ⟨rfl, by rw [Int.tdiv_neg, Int.tdiv_one]⟩
  right; right
  refine ⟨by omega, ?_⟩
  rcases Int.le_total 0 a with ha | ha <;> rcases Int.le_total 0 b with hb | hb
  · have := pos a b ha (by omega); left; omega
  · have := pos a (-b) ha (by omega); rw [Int.tdiv_neg] at this; left; omega
  · have := pos (-a) b (by omega) (by omega); rw [Int.neg_tdiv] at this; right; omega
  · have := pos (-a) (-b) (by omega) (by omega); rw [Int.neg_tdiv, Int.tdiv_neg] at this; right; omega

/-- What two numbers have in common in binary is in each of them. -/
theorem common (h : 0 ≤ a) (h' : 0 ≤ b) (ha : a < 18446744073709551616) (hb : b < 18446744073709551616) :
    0 ≤ bitAnd a b ∧ bitAnd a b ≤ a ∧ bitAnd a b ≤ b := by
  obtain ⟨m, rfl⟩ := Int.eq_ofNat_of_zero_le h
  obtain ⟨n, rfl⟩ := Int.eq_ofNat_of_zero_le h'
  rw [bitAnd_mask (by omega)]
  have : ((m : Int) % 2 ^ 65).toNat = m := by omega
  have h1 : m &&& n ≤ m := Nat.and_le_left
  have h2 : m &&& n ≤ n := Nat.and_le_right
  rw [this]; omega

/-- What two numbers have in common, what is in one of them, and what is in exactly one of them have as many digits as they have. -/
theorem common_digits (k : Nat) (hk : k ≤ 64) (p : Int) (hp : p = 2 ^ k) (h : -p ≤ a ∧ a < p) (h' : -p ≤ b ∧ b < p) :
    (-p ≤ bitAnd a b ∧ bitAnd a b < p) ∧ (-p ≤ a + b - bitAnd a b ∧ a + b - bitAnd a b < p) ∧
    (-p ≤ a + b - 2 * bitAnd a b ∧ a + b - 2 * bitAnd a b < p) := by
  have top : (2 : Int) ^ k ≤ 2 ^ 64 := by
    have : 2 ^ k ≤ 2 ^ 64 := Nat.pow_le_pow_right (by decide) hk
    have cast : ((2 ^ k : Nat) : Int) = 2 ^ k := by simp
    omega
  subst hp
  have ha : In65 a := by unfold In65; omega
  have hb : In65 b := by unfold In65; omega
  have w (c : Int) (h : -2 ^ k ≤ c ∧ c < 2 ^ k) : (BitVec.ofInt (k + 1) c).toInt = c :=
    BitVec.toInt_ofInt_eq_self (by omega) (by simpa using h.1) (by simpa using h.2)
  obtain ⟨h1, h2, h3⟩ := fits_digits (w := k + 1) (by omega) (w a h) (w b h') ha hb
  rw [← bitOr_eq ha hb, ← bitXor_eq ha hb, h1, h2, h3]
  have low (x : BitVec (k + 1)) : -2 ^ k ≤ x.toInt ∧ x.toInt < 2 ^ k := by
    have h1 := BitVec.le_toInt x; have h2 := BitVec.toInt_lt (x := x); simpa using And.intro h1 h2
  exact ⟨low _, low _, low _⟩

/-- What is in one of two numbers has the one number in it. -/
theorem absorbed (ha : -18446744073709551616 ≤ a ∧ a < 18446744073709551616) (hb : -18446744073709551616 ≤ b ∧ b < 18446744073709551616) :
    bitAnd (a + b - bitAnd a b) a = a ∧ bitAnd (a + b - bitAnd a b) b = b := by
  have ha' : In65 a := by unfold In65; omega
  have hb' : In65 b := by unfold In65; omega
  have e : BitVec.ofInt 65 (bitOr a b) = BitVec.ofInt 65 a ||| BitVec.ofInt 65 b := BitVec.ofInt_toInt
  rw [← bitOr_eq ha' hb']
  constructor
  · unfold bitAnd; rw [e, show (BitVec.ofInt 65 a ||| BitVec.ofInt 65 b) &&& BitVec.ofInt 65 a = BitVec.ofInt 65 a by ext i hi; simp; grind, toInt_ofInt65 ha']
  · unfold bitAnd; rw [e, show (BitVec.ofInt 65 a ||| BitVec.ofInt 65 b) &&& BitVec.ofInt 65 b = BitVec.ofInt 65 b by ext i hi; simp; grind, toInt_ofInt65 hb']

theorem common_same (h : a = c) (h' : b = l) : bitAnd a b = bitAnd c l := by rw [h, h']

theorem apart (k : Nat) (hk : k ≤ 64) (p : Int) (hp : p = 2 ^ k) (h : a % p = 0) (h0 : 0 ≤ b) (h1 : b < p) : bitAnd a b = 0 := by
  subst hp; exact bitAnd_disjoint hk h h0 h1
theorem apart' (k : Nat) (hk : k ≤ 64) (p : Int) (hp : p = 2 ^ k) (h : a % p = 0) (h0 : 0 ≤ b) (h1 : b < p) : bitAnd b a = 0 := by
  rw [bitAnd_comm]; exact apart k hk p hp h h0 h1

/-- The low digits of what two numbers have in common are what their low digits have in common. -/
theorem common_low (k : Nat) (hk : k ≤ 64) (p : Int) (hp : p = 2 ^ k) (a b : Int) : bitAnd a b % p = bitAnd (a % p) (b % p) := by
  subst hp
  have h1 : (0 : Int) < 2 ^ k := Int.pow_pos (by decide)
  have h2 : 2 ^ k ≤ 2 ^ 64 := Nat.pow_le_pow_right (by decide) hk
  have cast : ((2 ^ k : Nat) : Int) = 2 ^ k := by simp
  obtain ⟨n, hn⟩ := Int.eq_ofNat_of_zero_le (Int.emod_nonneg b (show (2 : Int) ^ k ≠ 0 by omega))
  obtain ⟨m, hm⟩ := Int.eq_ofNat_of_zero_le (Int.emod_nonneg a (show (2 : Int) ^ k ≠ 0 by omega))
  have h3 := Int.emod_lt_of_pos b h1
  have h4 := Int.emod_lt_of_pos a h1
  have low (c : Int) (r : Nat) (h : c % 2 ^ k = r) : (BitVec.ofInt 65 c).toNat % 2 ^ k = r := by
    have := mod_down (a := c) (n := 65) (k := k) (by omega)
    rw [BitVec.toNat_ofInt]; have e : ((2 ^ 65 : Nat) : Int) = 2 ^ 65 := by simp
    rw [e]; omega
  have hr : bitAnd (a % 2 ^ k) (b % 2 ^ k) = ((m &&& n : Nat) : Int) := by
    rw [hn, bitAnd_mask (by omega), hm]
    have : ((m : Int) % 2 ^ 65).toNat = m := by omega
    rw [this]
  have hl : bitAnd a b % 2 ^ k = (((BitVec.ofInt 65 a &&& BitVec.ofInt 65 b).toNat % 2 ^ k : Nat) : Int) := by
    unfold bitAnd
    generalize BitVec.ofInt 65 a &&& BitVec.ofInt 65 b = x
    have d : (2 : Int) ^ k ∣ 2 ^ 65 := ⟨2 ^ (65 - k), by rw [← Int.pow_add]; congr 1; omega⟩
    rw [BitVec.toInt_eq_msb_cond, Int.natCast_emod, cast]
    split
    · have e : ((2 ^ 65 : Nat) : Int) = 2 ^ 65 := by simp
      rw [e, Int.sub_emod, Int.emod_eq_zero_of_dvd d]; simp
    · rfl
  rw [hl, hr, BitVec.toNat_and, Nat.and_mod_two_pow, low a m hm, low b n hn]
end

private def int? (e : Lean.Expr) : Option Int := e.int?

/-- The terms `omega` has no meaning for, inner ones first. -/
private partial def opaqueTerms (e : Lean.Expr) (found : Array Lean.Expr) : Array Lean.Expr :=
  if e.hasLooseBVars then found else
  let found := e.getAppArgs.foldl (fun f a => opaqueTerms a f) found
  let new := match e.getAppFnArgs with
    | (``HMul.hMul, #[.const ``Int _, _, _, _, a, b]) => (int? a).isNone && (int? b).isNone
    | (``Int.tdiv, #[_, b]) => (int? b).isNone
    | (``Selvage.bitAnd, #[_, _]) => true
    | (``Dec.round, #[_]) => true
    | _ => false
  if new && !found.contains e then found.push e else found

/-- The numbers a term is compared with. -/
private partial def limits (e : Lean.Expr) (t : Lean.Expr) (found : Array Int) : Array Int :=
  let found := e.getAppArgs.foldl (fun f a => limits a t f) found
  let add (a b : Lean.Expr) := if a == t then match int? b with
    | some n => #[n - 1, n, n + 1].foldl (fun f n => if f.contains n then f else f.push n) found
    | none => found else found
  match e.getAppFnArgs with
  | (``LE.le, #[_, _, a, b]) | (``LT.lt, #[_, _, a, b]) | (``GE.ge, #[_, _, a, b]) | (``GT.gt, #[_, _, a, b]) | (``Eq, #[_, a, b]) =>
    if a == t then add a b else add b a
  | _ => found

/-- The numbers an unknown is compared with. -/
private partial def limitsOfAll (e : Lean.Expr) (found : Array Int) : Array Int :=
  let found := e.getAppArgs.foldl (fun f a => limitsOfAll a f) found
  let add (a b : Lean.Expr) (found : Array Int) := match a.isFVar, int? b with
    | true, some n => #[n - 1, n, n + 1].foldl (fun f n => if f.contains n then f else f.push n) found
    | _, _ => found
  match e.getAppFnArgs with
  | (``LE.le, #[_, _, a, b]) | (``LT.lt, #[_, _, a, b]) | (``Eq, #[_, a, b]) => add a b (add b a found)
  | _ => found

def byOmega (type : Lean.Expr) : TacticM (Option Lean.Expr) := do
  let state ← saveState
  let goal ← mkFreshExprMVar type
  try
    let rest ← Tactic.run goal.mvarId! (evalTactic (← `(tactic| sel_linear)))
    if rest.isEmpty then return some (← instantiateMVars goal) else state.restore; return none
  catch _ => state.restore; return none

private def fact (proof : Lean.Expr) : TacticM Unit := withMainContext do
  let type ← instantiateMVars (← inferType proof)
  if (← getLCtx).any fun d => d.type == type then return
  let goal ← (← getMainGoal).assert `fact type proof
  let (_, goal) ← goal.intro1
  replaceMainGoal [goal]

/-- What is known on the path, and the goal. -/
private def known : TacticM (Array Lean.Expr) := withMainContext do
  let mut all := #[← instantiateMVars (← (← getMainGoal).getType)]
  for d in ← getLCtx do
    unless d.isImplementationDetail do
      if ← isProp d.type then all := all.push (← instantiateMVars d.type)
  return all

/-- Candidates for a lower and an upper bound of a term. -/
private partial def range (all : Array Lean.Expr) (e : Lean.Expr) : TacticM (Option Int × Option Int) := do
  if let some n := int? e then return (some n, some n)
  let both (f : Int → Int → Int) (a b : Option Int) : Option Int := do return f (← a) (← b)
  match e.getAppFnArgs with
  | (``HAdd.hAdd, #[_, _, _, _, a, b]) => let (l, u) ← range all a; let (l', u') ← range all b; return (both (· + ·) l l', both (· + ·) u u')
  | (``HSub.hSub, #[_, _, _, _, a, b]) => let (l, u) ← range all a; let (l', u') ← range all b; return (both (· - ·) l u', both (· - ·) u l')
  | (``HDiv.hDiv, #[_, _, _, _, a, b]) =>
    let (l, u) ← range all a
    return match int? b with | some k => if 0 < k then (l.map (· / k), u.map (· / k)) else (none, none) | none => (none, none)
  | (``HMul.hMul, #[_, _, _, _, a, b]) =>
    let (l, u) ← range all a; let (l', u') ← range all b
    match l, u, l', u' with
    | some l, some u, some l', some u' => let p := [l * l', l * u', u * l', u * u']; return (p.min?, p.max?)
    | some l, _, some l', _ => return (if 0 ≤ l && 0 ≤ l' then some (l * l') else none, none)
    | _, _, _, _ => return (none, none)
  | _ =>
    -- A remainder has bounds of its own; what the path says can be stronger.
    let own := match e.getAppFnArgs with | (``HMod.hMod, #[_, _, _, _, _, b]) => (match int? b with | some k => #[0, k - 1] | none => #[0]) | _ => #[0]
    let numbers := all.foldl (fun f h => limits h e f) own
    -- An unknown can be bounded by another one, as the position of a loop is by the number of its passes.
    let numbers := if e.isFVar then all.foldl (fun f h => limitsOfAll h f) numbers else numbers
    let sorted := numbers.qsort (· < ·)
    -- What holds for one number holds for every weaker one, so half of the candidates go with each question.
    let first (ns : Array Int) (p : Int → MetaM Lean.Expr) : TacticM (Option Int) := do
      let mut low := 0
      let mut high := ns.size
      while low < high do
        let middle := (low + high) / 2
        if (← byOmega (← p ns[middle]!)).isSome then high := middle else low := middle + 1
      return ns[low]?
    return (← first sorted.reverse fun n => mkAppM ``LE.le #[toExpr n, e], ← first sorted fun n => mkAppM ``LE.le #[e, toExpr n])

/-- The bounds of a term, each with its proof. -/
private def bounds (seen : IO.Ref (Std.HashMap Lean.Expr (Option Lean.Expr × Option Lean.Expr))) (all : Array Lean.Expr) (e : Lean.Expr) :
    TacticM (Option Lean.Expr × Option Lean.Expr) := do
  if let some known := (← seen.get)[e]? then return known
  let (l, u) ← range all e
  let prove (n : Option Int) (p : Int → MetaM Lean.Expr) : TacticM (Option Lean.Expr) := match n with
    | some n => do byOmega (← p n)
    | none => return none
  let result := (← prove l fun n => mkAppM ``LE.le #[toExpr n, e], ← prove u fun n => mkAppM ``LE.le #[e, toExpr n])
  seen.modify (·.insert e result)
  return result

/-- More terms than this are not looked at. -/
private def most := 24

/-- Adds the facts. The goal is refuted, so that it counts as known where it bounds an operand. -/
elab "sel_facts" : tactic => withMainContext do
  let seen ← IO.mkRef {}
  let mut done : Array Lean.Expr := #[]
  for _ in [0:most] do
    let all ← known
    let some e := (all.foldl (fun f h => opaqueTerms h f) #[]).find? (!done.contains ·) | break
    done := done.push e
    withMainContext do
      match e.getAppFnArgs with
      | (``HMul.hMul, #[_, _, _, _, a, b]) =>
        -- A sum as a factor: the product is a sum of products.
        let split := match a.getAppFnArgs, b.getAppFnArgs with
          | (``HAdd.hAdd, _), _ => some (``Int.add_mul) | (``HSub.hSub, _), _ => some (``Int.sub_mul)
          | _, (``HAdd.hAdd, _) => some (``Int.mul_add) | _, (``HSub.hSub, _) => some (``Int.mul_sub)
          | (``HMul.hMul, _), _ => some (``Int.mul_assoc) | _, (``HMul.hMul, _) => some (``Int.mul_left_comm) | _, _ => none
        if let some law := split then
          let args := if (``Int.add_mul == law || ``Int.sub_mul == law || ``Int.mul_assoc == law) then #[a.appFn!.appArg!, a.appArg!, b] else #[a, b.appFn!.appArg!, b.appArg!]
          fact (← mkAppM law args)
        for (c, other) in done.filterMap fun d => match d.getAppFnArgs with | (``HMul.hMul, #[_, _, _, _, c, d']) => some (c, d') | _ => none do
          withMainContext do
          if c == b && other == a && a != b then fact (← mkAppM ``Int.mul_comm #[a, b])
          else if other == b && c != a then
            for (x, y) in [(a, c), (c, a)] do
              if let some h ← byOmega (← mkAppM ``LE.le #[x, y]) then
                let (l, u) ← bounds seen all b
                if let some l := l then fact (← mkAppM ``ordered_l #[h, l])
                if let some u := u then withMainContext do fact (← mkAppM ``ordered_u #[h, u])
          else if c != a then
            -- No factor in common, as in `(i - 1) * i` and `n * (n + 1)` after the last pass. If the factors are equal, both directions hold.
            let zero := toExpr (0 : Int)
            for (x, y, z, w) in [(a, b, c, other), (c, other, a, b)] do
              for (law, z', w') in [(``ordered_both, z, w), (``ordered_cross, w, z)] do
                let some h ← byOmega (← mkAppM ``LE.le #[x, z']) | continue
                let some h' ← byOmega (← mkAppM ``LE.le #[y, w']) | continue
                let some h0 ← byOmega (← mkAppM ``LE.le #[zero, x]) | continue
                let some h0' ← byOmega (← mkAppM ``LE.le #[zero, y]) | continue
                withMainContext do fact (← mkAppM law #[h0, h0', h, h'])
                break
        if a == b then withMainContext do fact (← mkAppM ``square #[a])
        else withMainContext do
          let one := toExpr (1 : Int)
          if let some h ← byOmega (mkAnd (← mkAppM ``LE.le #[a, ← mkAppM ``HAdd.hAdd #[b, one]]) (← mkAppM ``LE.le #[b, ← mkAppM ``HAdd.hAdd #[a, one]])) then
            fact (← mkAppM ``neighbours #[h])
        let (l, u) ← withMainContext do bounds seen all a
        let (l', u') ← withMainContext do bounds seen all b
        for (law, h, h') in [(``product_ll, l, l'), (``product_uu, u, u'), (``product_lu, l, u'), (``product_ul, u, l')] do
          if let (some h, some h') := (h, h') then withMainContext do fact (← mkAppM law #[h, h'])
      | (``Int.tdiv, #[a, b]) =>
        if let (some h, some h') := (← byOmega (← mkAppM ``LE.le #[toExpr (0 : Int), a]), ← byOmega (← mkAppM ``LE.le #[toExpr (1 : Int), b])) then
          fact (← mkAppM ``quotient #[h, h'])
        else if let some h ← byOmega (← mkAppM ``Ne #[b, toExpr (0 : Int)]) then fact (← mkAppOptM ``quotient_signed #[some a, some b, some h])
      | (``Selvage.bitAnd, #[a, b]) =>
        let zero := toExpr (0 : Int)
        if a != b && done.any (·.getAppFnArgs == (``Selvage.bitAnd, #[b, a])) then fact (← mkAppM ``bitAnd_comm #[a, b])
        let between (e : Lean.Expr) (limit : Int) : TacticM (Option Lean.Expr) := do
          byOmega (mkAnd (← mkAppM ``LE.le #[toExpr (-limit), e]) (← mkAppM ``LT.lt #[e, toExpr limit]))
        for (whole, part) in [(a, b), (b, a)] do
          let (``HSub.hSub, #[_, _, _, _, sum, both]) := whole.getAppFnArgs | continue
          let (``HAdd.hAdd, #[_, _, _, _, x, y]) := sum.getAppFnArgs | continue
          unless both.getAppFnArgs == (``Selvage.bitAnd, #[x, y]) && (part == x || part == y) do continue
          if let (some h, some h') := (← between x (2 ^ 64), ← between y (2 ^ 64)) then
            withMainContext do fact (← mkAppM ``absorbed #[h, h'])
            unless whole == a do withMainContext do fact (← mkAppM ``bitAnd_comm #[a, b])
            -- The term is one of its operands; nothing else about it is needed.
            return
        for (c, d) in done.filterMap fun t => match t.getAppFnArgs with | (``Selvage.bitAnd, #[c, d]) => some (c, d) | _ => none do
          unless (c == a && d == b) || (c == b && d == a) do
            if let some h ← byOmega (← mkEq a c) then
              if let some h' ← byOmega (← mkEq b d) then withMainContext do fact (← mkAppM ``common_same #[h, h'])
        for k in [7, 8, 15, 16, 31, 32, 63, 64] do
          if let some h ← withMainContext do between a (2 ^ k) then
            if let some h' ← withMainContext do between b (2 ^ k) then
              withMainContext do
                let p := toExpr (2 ^ k : Int)
                fact (← mkAppM ``common_digits #[toExpr k, ← mkDecideProof (← mkAppM ``LE.le #[toExpr k, toExpr 64]), p,
                  ← mkDecideProof (← mkEq p (← mkAppM ``HPow.hPow #[toExpr (2 : Int), toExpr k])), h, h'])
              break
        let (some h, some h') := (← byOmega (← mkAppM ``LE.le #[zero, a]), ← byOmega (← mkAppM ``LE.le #[zero, b])) |
          for k in [32, 64] do
            let p := toExpr (2 ^ k : Int)
            -- Only where the path asks for the number with this many digits: every fact makes two new terms.
            unless all.any fun h => (h.find? (· == p)).isSome do continue
            fact (← mkAppM ``common_low #[toExpr k, ← mkDecideProof (← mkAppM ``LE.le #[toExpr k, toExpr 64]), p,
              ← mkDecideProof (← mkEq p (← mkAppM ``HPow.hPow #[toExpr (2 : Int), toExpr k])), a, b])
          return
        let top := toExpr (18446744073709551616 : Int)
        if let (some t, some t') := (← byOmega (← mkAppM ``LT.lt #[a, top]), ← byOmega (← mkAppM ``LT.lt #[b, top])) then
          fact (← mkAppM ``common #[h, h', t, t'])
        for (law, x, y, hy) in [(``apart, a, b, h'), (``apart', b, a, h)] do
          -- The smallest power of two above the one; the other must be a multiple of it.
          let some (_, n) := some (← withMainContext do range all y) | continue
          let some n := n | continue
          let some k := (List.range 65).find? fun k => n < 2 ^ k | continue
          let p := toExpr (2 ^ k : Int)
          withMainContext do
            let some hm ← byOmega (← mkEq (← mkAppM ``HMod.hMod #[x, p]) zero) | return
            let some hlt ← byOmega (← mkAppM ``LT.lt #[y, p]) | return
            fact (← mkAppM law #[toExpr k, ← mkDecideProof (← mkAppM ``LE.le #[toExpr k, toExpr 64]), p,
              ← mkDecideProof (← mkEq p (← mkAppM ``HPow.hPow #[toExpr (2 : Int), toExpr k])), hm, hy, hlt])
      | (``Dec.round, #[n]) =>
        -- What a sum does not go beyond, its rounded value does not go beyond either, if a `decimal` holds it.
        let limit := toExpr (Dec.limit : Int)
        let least := toExpr (-(Dec.limit : Int))
        let some below ← byOmega (← mkAppM ``LT.lt #[n, limit]) | return
        let some above ← byOmega (← mkAppM ``LT.lt #[least, n]) | return
        for k in all.foldl (fun f h => limits h e f) #[0] do
          if k.natAbs < Dec.limit && Dec.round k == k then
            let k := toExpr k
            let held ← mkDecideProof (← mkAppM ``And #[← mkAppM ``LT.lt #[least, k], ← mkAppM ``And #[← mkAppM ``LT.lt #[k, limit], ← mkEq (← mkAppM ``Dec.round #[k]) k]])
            if let some h ← byOmega (← mkAppM ``LE.le #[n, k]) then fact (← mkAppM ``Dec.round_le #[held, h, above])
            else if let some h ← byOmega (← mkAppM ``LE.le #[k, n]) then fact (← mkAppM ``Dec.le_round #[held, h, below])
        for m in done.filterMap fun d => match d.getAppFnArgs with | (``Dec.round, #[m]) => some m | _ => none do
          withMainContext do
            if m == n then return
            for (x, y) in [(m, n), (n, m)] do
              if let some h ← byOmega (← mkAppM ``LE.le #[x, y]) then
                if let (some hx, some hy) := (← byOmega (← mkAppM ``LT.lt #[least, x]), ← byOmega (← mkAppM ``LT.lt #[y, limit])) then
                  fact (← mkAppM ``Dec.round_mono #[h, hx, hy])
      | _ => pure ()
  -- The square of a sum, where it stands written out: no single product says that it is not negative.
  let factors (e : Lean.Expr) := match e.getAppFnArgs with | (``HMul.hMul, #[_, _, _, _, a, b]) => some (a, b) | _ => none
  let products := done.filterMap factors
  for (a, b) in products do
    if a != b && products.contains (a, a) && products.contains (b, b) then withMainContext do fact (← mkAppM ``squares #[a, b])

/-- Fails if nothing on the path has facts that could remove a wrap. -/
elab "sel_quotients" : tactic => do
  if ((← known).foldl (fun f h => opaqueTerms h f) #[]).isEmpty then throwError "no product, quotient or bits"

/-- The condition of a choice inside a term, inner ones first. -/
private partial def choice? (e : Lean.Expr) : Option Lean.Expr :=
  e.getAppArgs.findSome? choice? <|> match e.getAppFnArgs with
    | (``ite, #[_, c, _, _, _]) => if c.hasLooseBVars then none else some c
    | _ => none

/-- The condition of a choice that `omega` does not see, because it stands in a term without a meaning for it. -/
def openChoice : TacticM (Option Lean.Expr) := do
  return ((← known).foldl (fun f h => opaqueTerms h f) #[]).findSome? choice?

/-! ### Many independent choices (issue 362)

`omega` splits every `if` in a sum, so each one doubles its work. Often only the bounds of a choice matter. -/

theorem choice_bounds (p : Prop) [Decidable p] (a b l u : Int) (ha : l ≤ a ∧ a ≤ u) (hb : l ≤ b ∧ b ≤ u) :
    l ≤ (if p then a else b) ∧ (if p then a else b) ≤ u := by
  split <;> assumption

/-- The choices between numbers that `omega` would split, each once. What stands inside another choice belongs to that one. -/
private partial def numberChoices (e : Lean.Expr) (found : Array Lean.Expr) : Array Lean.Expr :=
  if e.isAppOfArity ``ite 5 && e.appFn!.appFn!.appFn!.appFn!.appArg!.isConstOf ``Int && !e.hasLooseBVars then
    if found.contains e then found else found.push e
  else match e with
    | .app f a => numberChoices a (numberChoices f found)
    | .mdata _ e => numberChoices e found
    | .lam _ t b _ | .forallE _ t b _ => numberChoices b (numberChoices t found)
    | _ => found

/-- The smallest and the largest number a choice between literals can be, also through choices inside it. -/
private partial def ends (e : Lean.Expr) : Option (Int × Int) := match e.getAppFnArgs with
  | (``ite, #[_, _, _, a, b]) => do
    let (l, u) ← ends a
    let (l', u') ← ends b
    return (min l l', max u u')
  | _ => (int? e).map fun n => (n, n)

private partial def conditionsOf (e : Lean.Expr) : List Lean.Expr := match e.getAppFnArgs with
  | (``ite, #[_, c, _, a, b]) => c :: (conditionsOf a ++ conditionsOf b)
  | _ => []

private partial def proveEnds (l u : Lean.Expr) (e : Lean.Expr) : MetaM Lean.Expr := match e.getAppFnArgs with
  | (``ite, #[_, c, d, a, b]) => return mkAppN (mkConst ``choice_bounds) #[c, d, a, b, l, u, ← proveEnds l u a, ← proveEnds l u b]
  | _ => do mkDecideProof (mkAnd (← mkAppM ``LE.le #[l, e]) (← mkAppM ``LE.le #[e, u]))

/-- Fewer choices than this in one goal are left to `omega`. -/
private def manyChoices := 6

/-- Replaces each choice between literals by an unknown of which only the bounds are known, if there are many, and asks `omega` then. A condition that
    several choices ask stays where it is, because the rule may need that they are answered alike, unless there are many of those too. The bounds forget
    which side was taken, so that this fails says nothing: whoever calls it goes on with the goal as it was. -/
elab "sel_bounds" : tactic => do
  let choices := (← known).foldl (fun f h => numberChoices h f) #[]
  if choices.size < manyChoices then throwError "only a few choices"
  let bounded := choices.filter fun e => (ends e).isSome
  let asked := choices.map fun e => (conditionsOf e).eraseDups
  let alone := bounded.filter fun e => (conditionsOf e).all fun c => (asked.filter (·.contains c)).size < 2
  let replaced := if choices.size - alone.size < manyChoices then alone else bounded
  if choices.size - replaced.size ≥ manyChoices then throwError "too many choices without bounds"
  -- An outer one goes before a choice that stands inside it and elsewhere too.
  for e in replaced.qsort fun a b => b.sizeWithoutSharing < a.sizeWithoutSharing do
    withMainContext do
      let some (l, u) := ends e | return
      fact (← proveEnds (toExpr l) (toExpr u) e)
      withMainContext do
        let all := (← getLCtx).foldl (fun all d => if d.isImplementationDetail then all else all.push d.fvarId) #[]
        let (_, _, goal) ← (← getMainGoal).generalizeHyp #[{ expr := e, xName? := `choice }] all
        replaceMainGoal [goal]
  evalTactic (← `(tactic| sel_linear))

/-- The variables of which a remainder is taken. -/
private partial def reduced (e : Lean.Expr) (found : Array (Lean.Expr × Lean.Expr)) : Array (Lean.Expr × Lean.Expr) :=
  let found := e.getAppArgs.foldl (fun f a => reduced a f) found
  match e.getAppFnArgs with
  | (``HMod.hMod, #[_, _, _, _, a, k]) => if a.isFVar && (int? k).isSome && !found.contains (a, k) then found.push (a, k) else found
  | _ => found

/-- `sel_ranges` replaces `y % k ≤ 1000` by `y ≤ 1000`; that `y` is not negative was known from the remainder alone.
    The bounds that allow the step are therefore kept as facts. -/
elab "sel_kept" : tactic => withMainContext do
  for (a, k) in (← known).foldl (fun f h => reduced h f) #[] do
    withMainContext do
      if let some low ← byOmega (← mkAppM ``LE.le #[toExpr (0 : Int), a]) then
        if let some high ← byOmega (← mkAppM ``LT.lt #[a, k]) then
          fact low
          withMainContext do fact high

theorem resolve_same {x y : Int} {p : Prop} (h : ¬ x = y ∨ p) (e : x = y) : p := h.resolve_left fun n => n e

/-! ### Joined texts (ADR-31)

`joinInt` and `charInt` are names for `omega`. What a joined number is depends on which of the two texts is empty, so `sel_joins` decides that first, by a case for
every length the path leaves open, and adds what follows then. -/

/-- The joined numbers and the characters in a term, inner ones first. -/
private partial def textTerms (e : Lean.Expr) (found : Array Lean.Expr) : Array Lean.Expr :=
  if e.hasLooseBVars then found else
  let found := e.getAppArgs.foldl (fun f a => textTerms a f) found
  if (e.isAppOfArity ``joinInt 5 || e.isAppOfArity ``charInt 3 || e.isAppOfArity ``askInt 4 || e.isAppOfArity ``leadInt 1 || e.isAppOfArity ``digitsInt 1) && !found.contains e then found.push e else found

/-- `¬ x = y ∨ rest` for two unknowns: what holds if two strings are the same object. -/
private def alias? (h : Lean.Expr) : Option (Lean.Expr × Lean.Expr × Lean.Expr) := match h.getAppFnArgs with
  | (``Or, #[no, rest]) => match no.getAppFnArgs with
    | (``Not, #[same]) => match same.getAppFnArgs with
      | (``Eq, #[.const ``Int _, x, y]) => if (int? y).isNone then some (x, y, rest) else none
      | _ => none
    | _ => none
  | _ => none

/-- The first step on a path about joined texts. What would hold if two strings were the same object is kept only where they are: `omega` would try both for every
    pair. Then the choices the path has decided are taken, and equal sides go. Fails on every other path. -/
elab "sel_texts" : tactic => do
  -- The length of a joined text is a `min`; nothing else yields one.
  unless (← known).any fun h => (h.find? fun e => e.isConstOf ``joinInt || e.isConstOf ``charInt || e.isConstOf ``askInt || e.isConstOf ``leadInt || e.isConstOf ``digitsInt || e.isConstOf ``Min.min).isSome do throwError "no joined text"
  let mut parts := true
  while parts do
    parts := false
    if let some d := (← withMainContext getLCtx).foldl (init := none) fun f d => if d.type.isAppOf ``And && !d.isImplementationDetail then f <|> some d else f then
      parts := true
      let cases ← (← getMainGoal).cases d.fvarId
      replaceMainGoal (cases.toList.map (·.mvarId))
  let mut aliases := #[]
  for d in ← withMainContext getLCtx do
    if let some (x, y, _) := alias? (← instantiateMVars d.type) then aliases := aliases.push (d.fvarId, x, y)
  let mut held := #[]
  for (h, x, y) in aliases do
    -- Asked without the other ones; the two are the same object only where the path says so.
    let same ← withMainContext do
      let state ← saveState
      let goal ← mkFreshExprSyntheticOpaqueMVar (← mkEq x y)
      try
        let bare ← goal.mvarId!.tryClearMany (aliases.map (·.1))
        let rest ← Tactic.run bare (evalTactic (← `(tactic| sel_linear)))
        if rest.isEmpty then pure (some (← instantiateMVars goal)) else state.restore; pure none
      catch _ => state.restore; pure none
    if let some same := same then held := held.push (h, same)
  for (h, same) in held do
    withMainContext do fact (← mkAppM ``resolve_same #[mkFVar h, same])
  replaceMainGoal [← (← getMainGoal).tryClearMany (aliases.map (·.1))]
  withMainContext do
    let mut facts : SimpTheorems := {}
    for law in [``ite_true, ``ite_false, ``true_and, ``and_true, ``false_and, ``and_false, ``true_or, ``or_true, ``false_or, ``or_false,
        ``not_true_eq_false, ``not_false_eq_true, ``eq_self, ``Classical.em] do
      facts ← facts.addConst law
    let mut decided := 0
    for d in ← getLCtx do
      let type ← instantiateMVars d.type
      if d.isImplementationDetail || !(← isProp type) then continue
      let (statement, no) := match type.getAppFnArgs with | (``Not, #[p]) => (p, true) | _ => (type, false)
      if statement.isAppOfArity ``Eq 3 || statement.isAppOfArity ``LE.le 4 || statement.isAppOfArity ``LT.lt 4 then
        facts ← facts.add (.other (.num `shown decided)) #[] (← mkAppM (if no then ``eq_false else ``eq_true) #[d.toExpr])
        decided := decided + 1
    let context ← Simp.mkContext (simpTheorems := #[facts]) (congrTheorems := ← getSimpCongrTheorems)
    let (left, _) ← simpTarget (← getMainGoal) context (mayCloseGoal := true)
    replaceMainGoal left.toList

private def provesZero (e : Lean.Expr) : TacticM (Option Lean.Expr) := do byOmega (← mkEq e (toExpr (0 : Int)))
private def provesPositive (e : Lean.Expr) : TacticM (Option Lean.Expr) := do byOmega (← mkAppM ``LE.le #[toExpr (1 : Int), e])
private def provesNumber (e : Lean.Expr) : TacticM (Option Lean.Expr) := do
  byOmega (mkAnd (← mkAppM ``LE.le #[toExpr (-9223372036854775808 : Int), e]) (← mkAppM ``LE.le #[e, toExpr (9223372036854775807 : Int)]))
private def provesLength (e : Lean.Expr) : TacticM (Option Lean.Expr) := do byOmega (← mkAppM ``LE.le #[e, toExpr (2147483647 : Int)])

/-- The ints whose decimal texts stand in the statement as numbers. -/
private partial def decimals (e : Lean.Expr) (found : Array Int) : Array Int :=
  let found := e.getAppArgs.foldl (fun f a => decimals a f) found
  match e.int? with
  | some v =>
    let n := (BitVec.ofInt 32 v).toInt
    if v / 4294967296 % 65536 == 57025 && (decimal (.ofInt 32 n)).1.toInt == v && !found.contains n then found.push n else found
  | none => found

/-- Adds what is certain on this path about every joined number and every character. -/
private def settle : TacticM Unit := do
  let mut joined : Array Lean.Expr := #[]
  let mut characters : Array Lean.Expr := #[]
  let mut answers : Array Lean.Expr := #[]
  let mut written : Array Lean.Expr := #[]
  let same (law : Name) (e other : Lean.Expr) : TacticM Unit := withMainContext do
    let rec equal : List (Lean.Expr × Lean.Expr) → TacticM (Option (List Lean.Expr))
      | [] => return some []
      | (x, y) :: rest => do
        let some h ← (if x == y then return some (← mkEqRefl x) else do byOmega (← mkEq x y)) | return none
        return (← equal rest).map (h :: ·)
    if let some hs ← equal ((e.getAppArgs.toList.drop 1).zip (other.getAppArgs.toList.drop 1) |>.take (if law == ``join_same then 4 else 1)) then
      fact (← mkAppM law (#[e.getAppArgs[0]!] ++ hs.toArray ++ if law == ``join_same then #[] else #[e.getAppArgs[2]!]))
  for e in (← withMainContext known).foldl (fun f h => textTerms h f) #[] do
    match e.getAppFnArgs with
    | (``charInt, #[E, a, i]) => withMainContext do fact (← mkAppM ``char_range #[E, a, i])
    | (``joinInt, #[E, a, la, b, lb]) => withMainContext do fact (← mkAppM ``join_range #[E, a, la, b, lb])
    | (``askInt, #[E, q, a, k]) => withMainContext do fact (← mkAppM ``ask_range #[E, q, a, k])
    | (``leadInt, #[a]) => withMainContext do fact (← mkAppM ``lead_range #[a])
    | (``digitsInt, #[a]) => withMainContext do fact (← mkAppM ``digits_range #[a])
    | _ => pure ()
    match e.getAppFnArgs with
    | (``askInt, #[E, q, a, k]) =>
      for other in answers do
        if other.getAppArgs[1]! == q then withMainContext do
          if let (some h, some h') := (← byOmega (← mkEq a other.getAppArgs[2]!), ← byOmega (← mkEq k other.getAppArgs[3]!)) then fact (← mkAppM ``ask_same #[E, q, h, h'])
      answers := answers.push e
    | (``charInt, #[_, _, i]) =>
      for other in characters do
        if other.getAppArgs[2]! == i then same ``char_same e other
      characters := characters.push e
    | (``leadInt, #[a]) | (``digitsInt, #[a]) => unless written.contains a do
      for other in written do withMainContext do fact (← mkAppM ``written_same #[a, other])
      written := written.push a
    | (``joinInt, #[E, a, la, b, lb]) =>
      if let some h ← withMainContext do provesZero la then
        withMainContext do if let some hb ← provesNumber b then fact (← mkAppM ``join_left #[E, a, lb, h, hb])
      else if let (some h, some hm) := (← withMainContext do provesPositive la, ← withMainContext do provesLength la) then
        if let some h' ← withMainContext do provesZero lb then
          withMainContext do if let some ha ← provesNumber a then fact (← mkAppM ``join_right #[E, b, h, hm, h', ha])
        else if let (some h', some hm') := (← withMainContext do provesPositive lb, ← withMainContext do provesLength lb) then
          withMainContext do if let some ha ← provesNumber a then fact (← mkAppM ``join_first #[E, b, h, hm, h', hm', ha])
          for other in joined do same ``join_same e other
          joined := joined.push e
        else
          for other in joined do same ``join_same e other
          joined := joined.push e
      else
        for other in joined do same ``join_same e other
        joined := joined.push e
    | _ => pure ()
  unless written.isEmpty do
    -- A text the path names that is the one of an int: `decimal` puts that int into the lower half of its number.
    for n in (← withMainContext known).foldl (fun f h => decimals h f) #[] do
      let (l, d) := (toExpr (leadInt n), toExpr (digitsInt n))
      for a in written do withMainContext do
        let is ← mkDecideProof (mkAnd (← mkEq (← mkAppM ``leadInt #[toExpr n]) l) (← mkEq (← mkAppM ``digitsInt #[toExpr n]) d))
        fact (← mkAppM ``written_as #[a, toExpr n, l, d, is])

/-- A length of which the path does not say whether it is zero, where that decides what a joined number is. -/
private def openLength : TacticM (Option Lean.Expr) := withMainContext do
  for e in (← known).foldl (fun f h => textTerms h f) #[] do
    if let (``joinInt, #[_, _, la, _, lb]) := e.getAppFnArgs then
      if (← provesZero la).isSome then continue
      if (← provesPositive la).isNone then return some la
      if (← provesZero lb).isNone && (← provesPositive lb).isNone then return some lb
  return none

/-- More open lengths than this are not taken apart: each one doubles the paths. -/
private def mostLengths := 6

/-- Decides a path about joined texts. Fails if there is none on it, or if it stays open. -/
elab "sel_joins" : tactic => do
  if ((← known).foldl (fun f h => textTerms h f) #[]).isEmpty then throwError "no joined text"
  let decided : TacticM Bool := do
    let state ← saveState
    try settle; evalTactic (← `(tactic| sel_linear)); return true
    catch _ => state.restore; return false
  let rec go : Nat → TacticM Unit
    | 0 => do unless (← openLength).isNone && (← decided) do throwError "a path about texts stays open"
    | left + 1 => do
      let some l ← openLength | unless ← decided do throwError "a path about texts stays open"
      withMainContext do
        let zero ← Term.exprToSyntax (← mkEq l (toExpr (0 : Int)))
        evalTactic (← `(tactic| by_cases _h : $zero))
        for g in ← getUnsolvedGoals do
          setGoals [g]
          go left
        setGoals []
  unless ← decided do go mostLengths

end Selvage.Program
