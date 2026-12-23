/-! Mid point of a binary search, for every pair of bounds an array index can have. -/
theorem mid_short (lo hi : BitVec 32) (h0 : 0 ≤ lo.toInt) (h1 : lo.toInt ≤ hi.toInt) :
    (lo + (hi - lo).sshiftRight 1).toInt = (lo.toInt + hi.toInt) / 2 := by
  have a := BitVec.toInt_lt (x := hi)
  have b := BitVec.toInt_lt (x := lo)
  simp only [BitVec.toInt_add, BitVec.toInt_sshiftRight, BitVec.toInt_sub, Int.shiftRight_eq_div_pow, Int.bmod_def] at *
  omega

/-- `(lo + hi) / 2` is wrong for indices of an array the runtime allows (`Array.MaxLength` = 0x7FFFFFC7). -/
theorem mid_wrong : ∃ lo hi : BitVec 32, 0 ≤ lo.toInt ∧ lo.toInt ≤ hi.toInt ∧ hi.toInt < 0x7FFFFFC7 ∧ ((lo + hi).sdiv 2).toInt < 0 :=
  ⟨1073741824, 1073741824, by decide, by decide, by decide, by decide⟩

/-- Up to 2^30 entries the short form is right. -/
theorem mid_small (lo hi : BitVec 32) (h0 : 0 ≤ lo.toInt) (h1 : lo.toInt ≤ hi.toInt) (h2 : hi.toInt < 2 ^ 30) :
    (lo + hi).toInt = lo.toInt + hi.toInt := by
  simp only [BitVec.toInt_add, Int.bmod_def]; omega

/-- An index below the length of an array can be raised by up to 56 without overflow. -/
theorem step_fits (i n k : Int) (h : i < n) (hn : n ≤ 0x7FFFFFC7) (hk : k ≤ 56) : i + k ≤ 2147483647 := by omega

/-! ## Each place read at most once
`Reader` is a computation that reads shared memory. Between two reads another thread may write anything: the `n`-th
read sees the memory `h n`. -/
section
variable {Loc Val Out : Type} [DecidableEq Loc]

inductive Reader (Loc Val Out : Type) where
  | done (result : Out)
  | read (place : Loc) (next : Val → Reader Loc Val Out)

def Reader.run : Reader Loc Val Out → (Nat → Loc → Val) → Nat → Out
  | .done r, _, _ => r
  | .read l k, h, n => (k (h n l)).run h (n + 1)

/-- On no path a place of `seen` is read, or one twice. -/
def Reader.Once : Reader Loc Val Out → List Loc → Prop
  | .done _, _ => True
  | .read l k, seen => l ∉ seen ∧ ∀ v, (k v).Once (l :: seen)

theorem Reader.snapshot_from (c : Reader Loc Val Out) : ∀ (h : Nat → Loc → Val) (n : Nat) (seen : List Loc) (s : Loc → Val), c.Once seen →
    ∃ s', (∀ l ∈ seen, s' l = s l) ∧ c.run h n = c.run (fun _ => s') 0 := by
  have shift (c : Reader Loc Val Out) (s : Loc → Val) : ∀ n m, c.run (fun _ => s) n = c.run (fun _ => s) m := by
    induction c with
    | done => intros; rfl
    | read l k ih => intro n m; exact ih _ _ _
  induction c with
  | done => intro h n seen s _; exact ⟨s, fun _ _ => rfl, rfl⟩
  | read l k ih =>
    intro h n seen s ho
    obtain ⟨s', hs, hr⟩ := ih (h n l) h (n + 1) (l :: seen) (fun x => if x = l then h n l else s x) (ho.2 _)
    refine ⟨s', fun x hx => ?_, ?_⟩
    · rw [hs x (List.mem_cons_of_mem _ hx)]
      exact ite_eq_right fun (e : x = l) => ho.1 (e ▸ hx)
    · have : s' l = h n l := by rw [hs l (List.mem_cons_self ..)]; exact ite_eq_left rfl
      simp only [Reader.run, this]; rw [hr]; exact shift _ _ _ _

/-- Whatever other threads write meanwhile, the result is one the code has for some fixed memory. So every
    postcondition about the result alone that is proven for all memories holds under races too. -/
theorem Reader.race (c : Reader Loc Val Out) (hc : c.Once []) (s : Loc → Val) (Q : Out → Prop)
    (proven : ∀ m : Loc → Val, Q (c.run (fun _ => m) 0)) (h : Nat → Loc → Val) : Q (c.run h 0) := by
  obtain ⟨m, _, e⟩ := c.snapshot_from h 0 [] s hc
  exact e ▸ proven m

/-- Reading twice breaks it: `x - x` is 0 for every fixed memory, and 1 in this race. -/
theorem twice_fails : ∃ (c : Reader Unit Int Int) (h : Nat → Unit → Int),
    (∀ m : Unit → Int, c.run (fun _ => m) 0 = 0) ∧ c.run h 0 = 1 :=
  ⟨.read () fun a => .read () fun b => .done (b - a), fun n _ => n, fun _ => Int.sub_self _, rfl⟩
end

/-! ## Checking a sorted order instead of proving the sort -/
/-- Neighbours in order are enough for the order of all, whatever produced the list. -/
theorem sorted_of_neighbours {xs : List Int} (h : ∀ i, (hi : i + 1 < xs.length) → xs[i] ≤ xs[i+1]) :
    ∀ i j, (hj : j < xs.length) → (hij : i ≤ j) → xs[i]'(by omega) ≤ xs[j] := by
  intro i j; induction j with
  | zero => intro hj hij; obtain rfl : i = 0 := by omega
            exact Int.le_refl _
  | succ j ih =>
    intro hj hij
    by_cases e : i = j + 1
    · subst e; exact Int.le_refl _
    · exact Int.le_trans (ih (by omega) (by omega)) (h j hj)

#print axioms mid_short
#print axioms mid_wrong
#print axioms Reader.race
#print axioms sorted_of_neighbours
