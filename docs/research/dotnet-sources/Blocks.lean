-- Research note, not part of the product: Selvage neither ships nor reads this file. See ../dotnet-sources.de.md.
import Selvage.Cil
import Selvage.Tactics
open Selvage Selvage.Cil
namespace Branch
def method : Method where
  maxStack := 8
  code := [(0, .ldarg 0, 1), (1, .ldarg 1, 2), (2, .bcmp .gt 7, 4), (4, .ldcI4 (0 : BitVec 32), 5), (5, .convI8, 6), (6, .ret, 7), (7, .ldarg 0, 8), (8, .ldarg 1, 9), (9, .binop .subOvf, 10), (10, .ret, 11)]
variable (a b : BitVec 64) (k : Nat)
/-- one lemma per basic block, each a single evaluation -/
theorem b0 : run method [.i64 a, .i64 b] (k + 3) 0 [] = run method [.i64 a, .i64 b] k (bif test (b.toInt < a.toInt) then 7 else 4) [] := by
  show Step.andThen (match some (test (b.toInt < a.toInt)) with | some true => goto 8 7 [] | some false => goto 8 4 [] | none => .done .stuck) (run method [.i64 a, .i64 b] k) = _
  cases test (b.toInt < a.toInt) <;> rfl
theorem b4 : run method [.i64 a, .i64 b] (k + 3) 4 [] = .returned (.i64 0) := rfl
theorem b7 : run method [.i64 a, .i64 b] (k + 4) 7 [] = bif test (Fits64 (a.toInt - b.toInt)) then .returned (.i64 (a - b)) else .threw := by
  show Step.andThen (match checked (test (Fits64 (a.toInt - b.toInt))) (.i64 (a - b)) with | .ok v => goto 8 10 [v] | .error .overflow => .done .threw | .error .invalid => .done .stuck) (run method [.i64 a, .i64 b] (k+1)) = _
  cases test (Fits64 (a.toInt - b.toInt)) <;> rfl
#print axioms b0
#print axioms b7
end Branch
