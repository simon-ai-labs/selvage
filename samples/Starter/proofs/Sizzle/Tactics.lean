import Sizzle.Binding

/-!
# Standardbeweise (LS-22)

Strukturlemmata, die `Holds` ueber die Knoten eines Vertrags zerlegen, und die Taktik
`sz_unfold`, die ein Vertragspraedikat auf konkreten Argumenten in eine Aussage ueber
mathematische ganze Zahlen ueberfuehrt. Danach schliesst `omega` lineare Ganzzahlarithmetik.

Die Zerlegung ist begrenzt: `sz_unfold` ist ein einzelner `simp only`-Aufruf ueber eine feste
Lemmamenge, ohne Suche. Ein nicht geschlossenes Ziel bleibt als Restziel stehen und wird
von der Pipeline als `Unknown` gemeldet; ein erlaubter Handbeweis kann es schliessen.
-/

namespace Sizzle

/-- Das Praedikat wertet fehlerfrei zu `false` aus. -/
def Fails (params : List Val) (result : Option Val) (predicate : Expr) : Prop :=
  eval params result predicate = .ok (.bool false)

variable {ps : List Val} {r : Option Val} {c : Bool} {l rr a b cnd : Expr}

theorem holds_and : Holds ps r (.binary .and c l rr) ↔ Holds ps r l ∧ Holds ps r rr := by
  simp only [Holds, eval]
  cases hl : eval ps r l with
  | error e => simp
  | ok v =>
    cases v with
    | bool x =>
      cases x with
      | false => simp
      | true =>
        cases hr : eval ps r rr with
        | error e => simp
        | ok w => cases w <;> simp
    | int32 _ => simp
    | int64 _ => simp

theorem fails_and : Fails ps r (.binary .and c l rr) ↔ Fails ps r l ∨ (Holds ps r l ∧ Fails ps r rr) := by
  simp only [Holds, Fails, eval]
  cases hl : eval ps r l with
  | error e => simp
  | ok v =>
    cases v with
    | bool x =>
      cases x with
      | false => simp
      | true =>
        cases hr : eval ps r rr with
        | error e => simp
        | ok w => cases w <;> simp
    | int32 _ => simp
    | int64 _ => simp

theorem holds_or : Holds ps r (.binary .or c l rr) ↔ Holds ps r l ∨ (Fails ps r l ∧ Holds ps r rr) := by
  simp only [Holds, Fails, eval]
  cases hl : eval ps r l with
  | error e => simp
  | ok v =>
    cases v with
    | bool x =>
      cases x with
      | true => simp
      | false =>
        cases hr : eval ps r rr with
        | error e => simp
        | ok w => cases w <;> simp
    | int32 _ => simp
    | int64 _ => simp

theorem fails_or : Fails ps r (.binary .or c l rr) ↔ Fails ps r l ∧ Fails ps r rr := by
  simp only [Fails, eval]
  cases hl : eval ps r l with
  | error e => simp
  | ok v =>
    cases v with
    | bool x =>
      cases x with
      | true => simp
      | false =>
        cases hr : eval ps r rr with
        | error e => simp
        | ok w => cases w <;> simp
    | int32 _ => simp
    | int64 _ => simp

theorem holds_cond : Holds ps r (.cond cnd a b) ↔
    (Holds ps r cnd ∧ Holds ps r a) ∨ (Fails ps r cnd ∧ Holds ps r b) := by
  simp only [Holds, Fails, eval]
  cases hc : eval ps r cnd with
  | error e => simp
  | ok v =>
    cases v with
    | bool x => cases x <;> simp
    | int32 _ => simp
    | int64 _ => simp

theorem holds_not : Holds ps r (.unary .not c a) ↔ Fails ps r a := by
  simp only [Holds, Fails, eval]
  cases ha : eval ps r a with
  | error e => simp
  | ok v => cases v with
    | bool x => cases x <;> simp [unop]
    | int32 _ => simp [unop]
    | int64 _ => simp [unop]

theorem fails_not : Fails ps r (.unary .not c a) ↔ Holds ps r a := by
  simp only [Holds, Fails, eval]
  cases ha : eval ps r a with
  | error e => simp
  | ok v => cases v with
    | bool x => cases x <;> simp [unop]
    | int32 _ => simp [unop]
    | int64 _ => simp [unop]

/-- Eine typgerechte Argumentliste fuer zwei `long`-Parameter besteht aus zwei 64-Bit-Werten. -/
theorem args_int64_int64 {args : List Val} (typed : args.map Val.ty = [.int64, .int64]) :
    ∃ x y : BitVec 64, args = [.int64 x, .int64 y] := by
  match args, typed with
  | [.int64 x, .int64 y], _ => exact ⟨x, y, rfl⟩

/-- Eine typgerechte Argumentliste fuer zwei `int`-Parameter besteht aus zwei 32-Bit-Werten. -/
theorem args_int32_int32 {args : List Val} (typed : args.map Val.ty = [.int32, .int32]) :
    ∃ x y : BitVec 32, args = [.int32 x, .int32 y] := by
  match args, typed with
  | [.int32 x, .int32 y], _ => exact ⟨x, y, rfl⟩

theorem toInt_ofInt_64 {n : Int} (fits : -2 ^ 63 ≤ n ∧ n < 2 ^ 63) : (BitVec.ofInt 64 n).toInt = n := by
  rw [BitVec.toInt_ofInt]; simp only [Int.bmod_def]; omega

theorem toInt_ofInt_32 {n : Int} (fits : -2 ^ 31 ≤ n ∧ n < 2 ^ 31) : (BitVec.ofInt 32 n).toInt = n := by
  rw [BitVec.toInt_ofInt]; simp only [Int.bmod_def]; omega

theorem toInt_range_64 (x : BitVec 64) : -2 ^ 63 ≤ x.toInt ∧ x.toInt < 2 ^ 63 := by
  have h1 := BitVec.le_toInt x
  have h2 := BitVec.toInt_lt (x := x)
  constructor <;> omega

theorem toInt_range_32 (x : BitVec 32) : -2 ^ 31 ≤ x.toInt ∧ x.toInt < 2 ^ 31 := by
  have h1 := BitVec.le_toInt x
  have h2 := BitVec.toInt_lt (x := x)
  constructor <;> omega

/-- Ein 32-Bit-Wert mit bekannter Ganzzahldeutung ist das zugehoerige Literal. Damit lassen sich
    endliche Wertebereiche vollstaendig aufzaehlen. -/
theorem eq_ofInt_32 {x : BitVec 32} {n : Int} (h : x.toInt = n) : x = BitVec.ofInt 32 n := by
  rw [← h, BitVec.ofInt_toInt]

theorem eq_ofInt_64 {x : BitVec 64} {n : Int} (h : x.toInt = n) : x = BitVec.ofInt 64 n := by
  rw [← h, BitVec.ofInt_toInt]

/-- Ueberfuehrt `Holds`/`Fails` auf konkreten Argumenten in Ganzzahlaussagen.
    `sz_unfold` wirkt auf das Ziel, `sz_unfold at h` auf eine Hypothese. -/
syntax "sz_unfold" (" at " ident)? : tactic

macro_rules
  | `(tactic| sz_unfold) => `(tactic| (
      -- Phase 1: nur die Struktur zerlegen, Blaetter bleiben als `Holds`/`Fails` stehen.
      try simp only [holds_and, holds_or, holds_cond, holds_not, fails_and, fails_or, fails_not]
      -- Phase 2: Blaetter auswerten.
      simp only [Holds, Fails, eval, binop, unop, fit64, fit32, Val.ty,
        List.getElem?_cons_zero, List.getElem?_cons_succ, List.getElem?_nil,
        ite_true, ite_false, reduceIte, reduceCtorEq,
        Except.ok.injEq, Val.bool.injEq, Val.int64.injEq, Val.int32.injEq,
        decide_eq_true_eq, decide_eq_false_iff_not, Bool.not_eq_true', Bool.not_eq_false',
        BitVec.toInt_zero, BitVec.reduceToInt, ge_iff_le, gt_iff_lt]))
  | `(tactic| sz_unfold at $h:ident) => `(tactic| (
      try simp only [holds_and, holds_or, holds_cond, holds_not, fails_and, fails_or, fails_not] at $h:ident
      simp only [Holds, Fails, eval, binop, unop, fit64, fit32, Val.ty,
        List.getElem?_cons_zero, List.getElem?_cons_succ, List.getElem?_nil,
        ite_true, ite_false, reduceIte, reduceCtorEq,
        Except.ok.injEq, Val.bool.injEq, Val.int64.injEq, Val.int32.injEq,
        decide_eq_true_eq, decide_eq_false_iff_not, Bool.not_eq_true', Bool.not_eq_false',
        BitVec.toInt_zero, BitVec.reduceToInt, ge_iff_le, gt_iff_lt] at $h:ident))

/-- Schliesst die nach `sz_unfold` verbleibende lineare Ganzzahlaussage. Bereichsbedingungen
    geprüfter Arithmetik und `toInt (ofInt n)` werden mit `omega` als Nebenbedingung entladen;
    dafuer muessen die Wertebereiche der beteiligten Variablen im Kontext stehen
    (`toInt_range_64`). Was `omega` nicht entscheidet, bleibt als Restziel offen. -/
macro "sz_arith" : tactic => `(tactic| (
  try simp (disch := omega) only [ite_eq_left, ite_eq_right, toInt_ofInt_64, toInt_ofInt_32, BitVec.toInt_zero, BitVec.reduceToInt,
    Except.ok.injEq, Val.bool.injEq, decide_eq_true_eq, decide_eq_false_iff_not, reduceCtorEq,
    ge_iff_le, gt_iff_lt, and_true, true_and, and_false, false_and, or_false, false_or]
  try omega))

/-- Wertet gepruefte Arithmetik in einer Hypothese aus: `toInt (ofInt n)` wird zu `n`, sobald
    `omega` aus dem uebrigen Kontext zeigt, dass `n` darstellbar ist. Die Hypothese bleibt dafuer
    als Kopie im Kontext. -/
syntax "sz_facts" " at " ident : tactic

macro_rules
  | `(tactic| sz_facts at $h:ident) => `(tactic| (
      have hcopy := $h
      try simp (disch := omega) only [ite_eq_left, ite_eq_right, toInt_ofInt_64, toInt_ofInt_32, BitVec.toInt_zero, BitVec.reduceToInt,
        Except.ok.injEq, Val.bool.injEq, decide_eq_true_eq, decide_eq_false_iff_not, reduceCtorEq,
        ge_iff_le, gt_iff_lt, and_true, true_and, and_false, false_and, or_false, false_or] at $h:ident))

end Sizzle

/-! Selbsttest der Zerlegung am Vertrag I01. -/
section SelfTest
open Sizzle

private def i01 : Contract where
  params := [.int64, .int64]
  returns := .int64
  requires := .binary .and false
    (.binary .ge false (.param 0 .int64) (.const (.int64 0)))
    (.binary .ge false (.param 1 .int64) (.const (.int64 0)))
  ensures := .binary .and false
    (.binary .ge false (.result .int64) (.const (.int64 0)))
    (.cond (.binary .ge false (.param 0 .int64) (.param 1 .int64))
      (.binary .eq false (.result .int64) (.binary .sub true (.param 0 .int64) (.param 1 .int64)))
      (.binary .eq false (.result .int64) (.const (.int64 0))))

example (t p : BitVec 64) (h : Holds [.int64 t, .int64 p] none i01.requires) :
    0 ≤ t.toInt ∧ 0 ≤ p.toInt := by
  simp only [i01] at h
  sz_unfold at h
  simpa using h

example (t p res : BitVec 64) (ht : 0 ≤ t.toInt) (hp : 0 ≤ p.toInt)
    (hres : res.toInt = if p.toInt < t.toInt then t.toInt - p.toInt else 0) :
    Holds [.int64 t, .int64 p] (some (.int64 res)) i01.ensures := by
  simp only [i01]
  sz_unfold
  have rt := toInt_range_64 t
  have rp := toInt_range_64 p
  sz_arith

end SelfTest
