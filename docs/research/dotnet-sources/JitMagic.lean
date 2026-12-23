-- Research note, not part of the product: Selvage neither ships nor reads this file. See ../dotnet-sources.de.md.
/-!
The hand-picked entries of RyuJIT's table for unsigned division by a constant,
`MagicDivide::TryGetUnsignedMagic` in src/coreclr/jit/utils.cpp:3480-3514 (dotnet/runtime 9ab2f025),
are right for every dividend. `sat` is the saturating increment of src/coreclr/jit/lower.cpp:8741.
-/
def div (w m : Nat) (inc : Bool) (post x : Nat) : Nat :=
  (if inc then min (x + 1) (2 ^ w - 1) else x) * m / 2 ^ w / 2 ^ post

theorem table32 (x : Nat) (h : x < 2 ^ 32) :
    div 32 0xaaaaaaab false 1 x = x / 3 ∧ div 32 0xcccccccd false 2 x = x / 5 ∧
    div 32 0xaaaaaaab false 2 x = x / 6 ∧ div 32 0x49249249 true 1 x = x / 7 ∧
    div 32 0x38e38e39 false 1 x = x / 9 ∧ div 32 0xcccccccd false 3 x = x / 10 ∧
    div 32 0xba2e8ba3 false 3 x = x / 11 ∧ div 32 0xaaaaaaab false 3 x = x / 12 := by
  simp only [div, Bool.false_eq_true, ite_false, ite_true]
  refine ⟨?_, ?_, ?_, ?_, ?_, ?_, ?_, ?_⟩ <;> omega

theorem table64 (x : Nat) (h : x < 2 ^ 64) :
    div 64 0xaaaaaaaaaaaaaaab false 1 x = x / 3 ∧ div 64 0xcccccccccccccccd false 2 x = x / 5 ∧
    div 64 0xaaaaaaaaaaaaaaab false 2 x = x / 6 ∧ div 64 0x9249249249249249 true 2 x = x / 7 ∧
    div 64 0xe38e38e38e38e38f false 3 x = x / 9 ∧ div 64 0xcccccccccccccccd false 3 x = x / 10 ∧
    div 64 0x2e8ba2e8ba2e8ba3 false 1 x = x / 11 ∧ div 64 0xaaaaaaaaaaaaaaab false 3 x = x / 12 := by
  simp only [div, Bool.false_eq_true, ite_false, ite_true]
  refine ⟨?_, ?_, ?_, ?_, ?_, ?_, ?_, ?_⟩ <;> omega

#print axioms table32
#print axioms table64
