-- Research note, not part of the product: Sizzle neither ships nor reads this file. See ../dotnet-sources.de.md.
import Sizzle.Cil
import Sizzle.Binding
import Sizzle.Tactics
open Sizzle
/-- the new contract promises at least as much and demands at most as much as the old one -/
def Refines (new old : Contract) : Prop :=
  new.params = old.params ∧ new.returns = old.returns ∧
  (∀ args : List Val, args.map Val.ty = old.params → Holds args none old.requires → Holds args none new.requires) ∧
  (∀ (args : List Val) (r : Val), args.map Val.ty = old.params → r.ty = old.returns → Holds args none old.requires →
     Holds args (some r) new.ensures → Holds args (some r) old.ensures)
/-- once for all contracts and all bodies -/
theorem Refines.obligation {new old : Contract} {body : List Nat} (h : Refines new old) :
    new.Obligation body → old.Obligation body := by
  obtain ⟨hp, hr, pre, post⟩ := h
  rintro ⟨m, hd, hm⟩
  refine ⟨m, hd, fun args ht hq => ?_⟩
  obtain ⟨r, hrun, hty, he⟩ := hm args (hp ▸ ht) (pre args ht hq)
  exact ⟨r, hrun, hr ▸ hty, post args r ht (hr ▸ hty) hq he⟩
#print axioms Refines.obligation
def contract : Contract where
  params := [.int64, .int64]
  returns := .int64
  requires := .binary .and false (.binary .ge false (.param 0 .int64) (.const (.int64 0))) (.binary .ge false (.param 1 .int64) (.const (.int64 0)))
  ensures := .binary .ge false (.result .int64) (.const (.int64 0))
/-- witness from the probe -/
theorem sat : contract.Satisfiable := ⟨[.int64 0, .int64 1], by decide, by decide⟩
#print axioms sat
/-- stronger precondition: the refinement is refuted by the same kind of witness -/
def stronger : Contract := { contract with requires := .binary .and false contract.requires (.binary .gt false (.param 0 .int64) (.const (.int64 0))) }
theorem not_refines : ¬ Refines stronger contract := fun h =>
  absurd (h.2.2.1 [.int64 0, .int64 1] (by decide) (by decide)) (by decide)
#print axioms not_refines
