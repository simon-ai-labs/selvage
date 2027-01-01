import Selvage.Program.Common

/-!
Programs that do not touch the heap, for `Cases` and `Threads`. A module of its own, so that it is compiled beside `Sound` and `Correct` and not after them.
-/

namespace Selvage.Program
open Selvage

/-! ## Programs that do not touch the heap -/

def Instr.isFree : Instr → Bool
  | .ldfld _ | .stfld _ | .ldsfld _ | .stsfld _ | .newobj _ | .callvirt _ | .ldftn _
  | .ldlen | .ldelemI4 | .ldelemI8 | .ldelemRef | .isinst _ | .castclass _ | .address _ | .noValue | .newarr _ | .ldelem _ | .stelem _ | .stelemRef | .target | .dropTarget | .unset _ | .place _ | .nothing | .tryGet _ _ => false
  | _ => true

/-- What a method outside the assembly does without the heap. The described methods of .NET read or make objects. The first character of a text stands in its number. -/
def External.isFree : External → Bool
  | .character index => index == 0
  | .objectInit | .delegateNew | .delegateInvoke _ _ | .opaque _ _ | .big _ | .exception _ _ => true
  | _ => false

def Code.isFree (c : Code) : Bool := c.instrs.all fun i => i.2.1.isFree

def Res.within (u : World) : Res → Res
  | .returned v _ => .returned v u
  | .threw e _ => .threw e u
  | r => r

def Step.within (u : World) : Step → Step
  | .next f _ => .next f u
  | .call c _ r m => .call c u r m
  | .all cs _ r => .all cs u r
  | .done r => .done (r.within u)

/-- The frame runs code without heap access; what it calls or continues with does so too. -/
def Step.isFree : Step → Prop
  | .next f _ => f.code.isFree = true
  | .call c _ r _ => c.code.isFree = true ∧ r.code.isFree = true
  | .all _ _ _ => False
  | .done _ => True

theorem fetch_free {l : List (Nat × Instr × Nat)} {pc : Nat} {i : Instr} {n : Nat} (h : l.all (fun i => i.2.1.isFree) = true)
    (hf : fetch l pc = some (i, n)) : i.isFree = true := by
  induction l with
  | nil => cases hf
  | cons a l ih =>
    simp only [List.all_cons, Bool.and_eq_true] at h
    simp only [fetch] at hf
    split at hf
    · cases hf; exact h.1
    · exact ih h.2 hf

theorem enter_free {p : Program} {t : Nat} {args : List Value} {f : Frame} (hp : p.codes.all (·.2.isFree) = true)
    (h : enter p t args = some f) : f.code.isFree = true := by
  unfold enter at h
  split at h
  · rename_i m c hm hc
    split at h
    · cases h; exact List.all_eq_true.mp hp _ (assoc_mem hc)
    · cases h
  · cases h

theorem leave_free {c : Code} (pc t : Nat) (h : c.isFree = true) : (c.leave pc t).1.isFree = true := by
  unfold Code.leave; split <;> exact h

theorem exec_free {p : Program} (hp : p.codes.all (·.2.isFree) = true) (hx : p.image.externals.all (·.2.isFree) = true) {f : Frame} (hf : f.code.isFree = true) {i : Instr}
    (hi : i.isFree = true) (n : Nat) (w u : World) : exec p f u n i = (exec p f w n i).within u ∧ (exec p f w n i).isFree := by
  cases i <;> simp only [Instr.isFree, Bool.false_eq_true] at hi
  case call t =>
    simp only [exec]
    split
    · split
      · split
        · rename_i he; exact ⟨rfl, enter_free hp he, hf⟩
        · exact ⟨rfl, trivial⟩
      · exact ⟨rfl, trivial⟩
    · cases he : assoc p.image.externals t with
      | none => exact ⟨rfl, trivial⟩
      | some e =>
        have := List.all_eq_true.mp hx _ (assoc_mem he)
        cases e
        case character index =>
          simp only [External.isFree, beq_iff_eq] at this
          subst this
          simp only [Texts.at]
          (repeat' split) <;> first | exact ⟨rfl, hf⟩ | exact ⟨rfl, trivial⟩ | simp_all
        all_goals
          simp only [External.isFree, Bool.false_eq_true] at this <;>
            (repeat' split) <;> first | exact ⟨rfl, hf⟩ | exact ⟨rfl, trivial⟩ | simp_all
  all_goals
    simp only [exec]
    repeat' split
    all_goals first | exact ⟨rfl, leave_free _ _ hf⟩ | exact ⟨rfl, hf⟩ | exact ⟨rfl, trivial⟩

theorem land_free {i : Image} {c c' : Code} {pc pc' : Nat} {e : Exn} {x : Bool} (hc : c.isFree = true) (h : c.land i pc e = .handler c' pc' x) :
    c'.isFree = true := by
  have go (rs : List Region) : ∀ {pc e}, Code.land.go i c pc e rs = .handler c' pc' x → c'.isFree = true := by
    induction rs with
    | nil => intro _ _ h; cases h
    | cons r rest ih =>
      intro _ _ h
      simp only [Code.land.go] at h
      repeat' split at h
      all_goals first | exact ih h | (cases h; exact hc) | cases h
  unfold Code.land at h
  repeat' split at h
  all_goals first | exact go _ h | cases h

theorem handle_free {p : Program} {f : Frame} {go : Frame → World → Res} {u : World} (hf : f.code.isFree = true)
    (h : ∀ g : Frame, g.code.isFree = true → ∀ w, go g u = (go g w).within u) (r : Res) :
    f.handle p go (r.within u) = (f.handle p go r).within u := by
  cases r with
  | threw e w' =>
    simp only [Res.within, Frame.handle]
    split
    · rename_i hl; exact h _ (land_free hf hl) w'
    · rfl
    · rfl
  | _ => rfl

theorem run_free {p : Program} (hp : p.codes.all (·.2.isFree) = true) (hx : p.image.externals.all (·.2.isFree) = true) (u : World) : ∀ (fuel : Nat) {f : Frame}, f.code.isFree = true →
    ∀ w, run p fuel f u = (run p fuel f w).within u
  | 0, _, _, _ => rfl
  | fuel + 1, f, hf, w => by
    have hstep : step p f u = (step p f w).within u ∧ (step p f w).isFree := by
      unfold step
      split
      · exact ⟨rfl, trivial⟩
      · rename_i i n h; exact exec_free hp hx hf (fetch_free hf h) n w u
    have handled := handle_free (p := p) (go := run p fuel) (u := u) hf (fun g hg w => run_free hp hx u fuel hg w)
    simp only [run, hstep.1]
    have hfree := hstep.2
    cases h : step p f w with
    | next f' w' => rw [h] at hfree; simp only [Step.within]; exact run_free hp hx u fuel hfree w'
    | all cs w' r => rw [h] at hfree; exact hfree.elim
    | done r => exact handled r
    | call c w' r m =>
      rw [h] at hfree
      simp only [Step.within]
      rw [run_free hp hx u fuel hfree.1 w']
      cases run p fuel c w' with
      | returned v w'' =>
        simp only [Res.within]
        have : (r.push (m.or v)).code.isFree = true := by cases m.or v <;> exact hfree.2
        exact run_free hp hx u fuel this w''
      | threw e w'' => exact handled (.threw e w'')
      | _ => rfl

end Selvage.Program
