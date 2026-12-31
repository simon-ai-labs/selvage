import Selvage.Program.Rule

/-!
What `Sound`, `Correct` and `Threads` all use: how a table is read, and that more fuel changes no result. These lemmas need the rules of the machine only (`Rule`), so that
`Threads` does not have to wait for the correctness of the executor. Lake compiles a module when all its imports are ready.
-/

namespace Selvage.Program
open Selvage

theorem assoc_mem {α : Type} {l : List (Nat × α)} {k : Nat} {v : α} (h : assoc l k = some v) : (k, v) ∈ l := by
  induction l with
  | nil => simp [assoc] at h
  | cons e rest ih =>
    obtain ⟨k', v'⟩ := e
    simp only [assoc] at h
    split at h
    · cases h; subst_vars; exact List.mem_cons_self ..
    · exact List.mem_cons_of_mem _ (ih h)

/-- More fuel changes no result of the calls of `SequenceEqual`. -/
theorem runAll_ends {go go' : Frame → World → Res} (hgo : ∀ f w r, r ≠ .outOfFuel → go f w = r → go' f w = r) :
    ∀ (cs : List Frame) (w : World) (r : Res), r ≠ .outOfFuel → runAll go cs w = r → runAll go' cs w = r
  | [], _, _, _, h => h
  | c :: cs, w, r, hne, h => by
    simp only [runAll] at h ⊢
    cases hc : go c w with
    | returned v w' =>
      rw [hc] at h; rw [hgo _ _ _ (by simp) hc]
      revert h
      split
      · rename_i e; cases e
        split
        · exact id
        split
        · exact id
        · exact runAll_ends hgo cs _ r hne
      · exact id
      · rename_i e; exact id
    | outOfFuel => rw [hc] at h; exact absurd h.symm hne
    | threw e w1 => rw [hc] at h; rw [hgo _ _ _ (by simp) hc]; exact h
    | stuck => rw [hc] at h; rw [hgo _ _ _ (by simp) hc]; exact h

/-- The same for what follows an exception. -/
theorem handle_ends {p : Program} {go go' : Frame → World → Res} (hgo : ∀ f w r, r ≠ .outOfFuel → go f w = r → go' f w = r) (f : Frame) (q : Res)
    {r : Res} (hne : r ≠ .outOfFuel) (h : f.handle p go q = r) : f.handle p go' q = r := by
  unfold Frame.handle at h ⊢
  split at h
  · split at h
    · exact hgo _ _ _ hne h
    · exact h
    · exact h
  · exact h

theorem ends_more {p : Program} (extra : Nat) : ∀ (fuel : Nat) {f : Frame} {w : World} {r : Res}, r ≠ .outOfFuel → run p fuel f w = r →
    run p (fuel + extra) f w = r
  | 0, _, _, _, hne, h => absurd h.symm hne
  | fuel + 1, f, w, r, hne, h => by
    have more := fun (f : Frame) (w : World) (r : Res) (hne : r ≠ .outOfFuel) (h : run p fuel f w = r) => ends_more extra fuel hne h
    rw [Nat.add_right_comm]
    simp only [run] at h ⊢
    cases hs : step p f w with
    | next f' w' => rw [hs] at h; exact more _ _ _ hne h
    | done r' => rw [hs] at h; exact handle_ends more f r' hne h
    | call callee w' resume made =>
      rw [hs] at h
      simp only at h ⊢
      cases hc : run p fuel callee w' with
      | returned v w'' => rw [hc] at h; rw [more _ _ _ (by simp) hc]; exact more _ _ _ hne h
      | outOfFuel => rw [hc] at h; exact absurd h.symm hne
      | threw e w1 => rw [hc] at h; rw [more _ _ _ (by simp) hc]; exact handle_ends more f _ hne h
      | stuck => rw [hc] at h; rw [more _ _ _ (by simp) hc]; exact h
    | all calls w' resume =>
      rw [hs] at h
      simp only at h ⊢
      have more' := runAll_ends more calls w'
      cases hc : runAll (run p fuel) calls w' with
      | returned v w'' => rw [hc] at h; rw [more' _ (by simp) hc]; exact more _ _ _ hne h
      | outOfFuel => rw [hc] at h; exact absurd h.symm hne
      | threw e w1 => rw [hc] at h; rw [more' _ (by simp) hc]; exact handle_ends more f _ hne h
      | stuck => rw [hc] at h; rw [more' _ (by simp) hc]; exact h

theorem run_more {p : Program} {n : Nat} {f : Frame} {w : World} {v w'} (h : run p n f w = .returned v w') (k : Nat) :
    run p (n + k) f w = .returned v w' := ends_more k n (by simp) h

end Selvage.Program
