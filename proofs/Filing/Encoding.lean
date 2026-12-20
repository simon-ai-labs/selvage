import Filing.Trace

/-!
# Kodierung als Ganzzahlen (LS-36)

    state  = v + 2 * a + 4 * p
    action = 0..5   -- approveA, approveB, edit, cancel, send, sendOther
    output = nextState + 16 * emittedVersion      -- emittedVersion 0 bedeutet: keine Absicht
    Fehlerwert = -1

Die beiden Kodierungen mit p = 1 und a = 0 (4 und 5) sind ungueltig. `decideInt` ist die
separat formulierte Ganzzahlfunktion; die kompilierte Methode wird in `FilingCil` mit ihr
verbunden. Dieses Modul beweist Rundlauf, Einzelschritt, Bereichsaussage und Verkettung,
ohne CIL zu importieren.
-/

namespace Filing

def encVersion : Version → Int
  | .v1 => 0
  | .v2 => 1

def encPhase : Phase → Int
  | .opened => 0
  | .sent => 1
  | .cancelled => 2

def encState (s : State) : Int :=
  encVersion s.version + 2 * (if s.approval.isSome then 1 else 0) + 4 * encPhase s.phase

def encAction : Action → Int
  | .approveA => 0
  | .approveB => 1
  | .edit => 2
  | .cancel => 3
  | .send => 4
  | .sendOther => 5

def encEmitted : Option Version → Int
  | none => 0
  | some .v1 => 1
  | some .v2 => 2

def encOutput (o : Output) : Int := encState o.next + 16 * encEmitted o.emitted

/-- Dekodiert genau die zehn zulaessigen Zustaende. -/
def decState (x : Int) : Option State :=
  if x = 0 then some ⟨.v1, none, .opened⟩
  else if x = 1 then some ⟨.v2, none, .opened⟩
  else if x = 2 then some ⟨.v1, some .v1, .opened⟩
  else if x = 3 then some ⟨.v2, some .v2, .opened⟩
  else if x = 6 then some ⟨.v1, some .v1, .sent⟩
  else if x = 7 then some ⟨.v2, some .v2, .sent⟩
  else if x = 8 then some ⟨.v1, none, .cancelled⟩
  else if x = 9 then some ⟨.v2, none, .cancelled⟩
  else if x = 10 then some ⟨.v1, some .v1, .cancelled⟩
  else if x = 11 then some ⟨.v2, some .v2, .cancelled⟩
  else none

def decAction (x : Int) : Option Action :=
  if x = 0 then some .approveA
  else if x = 1 then some .approveB
  else if x = 2 then some .edit
  else if x = 3 then some .cancel
  else if x = 4 then some .send
  else if x = 5 then some .sendOther
  else none

def decEmitted (x : Int) : Option (Option Version) :=
  if x = 0 then some none
  else if x = 1 then some (some .v1)
  else if x = 2 then some (some .v2)
  else none

/-- Dekodiert eine Ausgabe. Der Fehlerwert und jede andere ungueltige Zahl ergeben `none`. -/
def decOutput (x : Int) : Option Output :=
  if x < 0 then none
  else
    match decState (x % 16), decEmitted (x / 16) with
    | some next, some emitted => some ⟨next, emitted⟩
    | _, _ => none

/-- Die Entscheidung als Ganzzahlfunktion, in der Gestalt der kompilierten Methode. -/
def decideInt (state action : Int) : Int :=
  if state < 0 ∨ state > 11 ∨ action < 0 ∨ action > 5 then -1
  else if state = 4 ∨ state = 5 then -1
  else if state ≥ 4 then state
  else if action = 1 then (if state < 2 then state + 2 else state)
  else if action = 2 then (if state = 0 ∨ state = 2 then 1 else state)
  else if action = 3 then state + 8
  else if action = 4 then (if state ≥ 2 then state + 4 + 16 * (state - 1) else state)
  else state

/-! ## Rundlauf -/

theorem decState_encState (s : State) (h : Valid s) : decState (encState s) = some s := by
  rcases s with ⟨v, ap, p⟩
  cases v <;> cases p <;> rcases ap with _ | w <;> (try cases w) <;> simp_all [Valid] <;> decide

theorem decAction_encAction (a : Action) : decAction (encAction a) = some a := by
  cases a <;> decide

theorem decOutput_encOutput (s : State) (a : Action) (h : Valid s) :
    decOutput (encOutput (step s a)) = some (step s a) := by
  rcases s with ⟨v, ap, p⟩
  cases v <;> cases p <;> cases a <;> rcases ap with _ | w <;> (try cases w) <;> simp_all [Valid] <;> decide

/-- Der Fehlerwert ist keine Ausgabe. -/
theorem decOutput_error : decOutput (-1) = none := by decide

/-- Der effektfreie Wert 0 ist keine Uebermittlung. -/
theorem encEmitted_zero (e : Option Version) : encEmitted e = 0 ↔ e = none := by
  rcases e with _ | w <;> (try cases w) <;> decide

/-! ## Einzelschritt -/

/-- Fuer jeden zulaessigen Zustand und jedes Ereignis liefert die Ganzzahlfunktion genau die
    kodierte Ausgabe des Modells. Alle 60 Kanten. -/
theorem decideInt_step (s : State) (a : Action) (h : Valid s) :
    decideInt (encState s) (encAction a) = encOutput (step s a) := by
  rcases s with ⟨v, ap, p⟩
  cases v <;> cases p <;> cases a <;> rcases ap with _ | w <;> (try cases w) <;> simp_all [Valid] <;> decide

/-- Bereichsaussage: Jede Eingabe, die keinen zulaessigen Zustand oder kein Ereignis kodiert,
    ergibt den Fehlerwert. Gilt fuer alle ganzen Zahlen. -/
theorem decideInt_invalid (x y : Int) (h : decState x = none ∨ decAction y = none) :
    decideInt x y = -1 := by
  by_cases range : x < 0 ∨ x > 11 ∨ y < 0 ∨ y > 5
  · unfold decideInt; simp only [range, ↓reduceIte]
  · have cx : x = 0 ∨ x = 1 ∨ x = 2 ∨ x = 3 ∨ x = 4 ∨ x = 5 ∨ x = 6 ∨ x = 7 ∨ x = 8 ∨ x = 9 ∨ x = 10 ∨ x = 11 := by omega
    have cy : y = 0 ∨ y = 1 ∨ y = 2 ∨ y = 3 ∨ y = 4 ∨ y = 5 := by omega
    rcases cx with rfl | rfl | rfl | rfl | rfl | rfl | rfl | rfl | rfl | rfl | rfl | rfl <;>
      rcases cy with rfl | rfl | rfl | rfl | rfl | rfl <;>
      first
        | decide
        | (exfalso; revert h; decide)

/-- Umkehrung: Ein von -1 verschiedenes Ergebnis entsteht nur aus einer zulaessigen Kodierung. -/
theorem decideInt_ok (x y : Int) (h : decideInt x y ≠ -1) :
    ∃ s a, Valid s ∧ decState x = some s ∧ decAction y = some a := by
  cases hs : decState x with
  | none => exact absurd (decideInt_invalid x y (Or.inl hs)) h
  | some s =>
    cases ha : decAction y with
    | none => exact absurd (decideInt_invalid x y (Or.inr ha)) h
    | some a =>
      refine ⟨s, a, ?_, rfl, rfl⟩
      unfold decState at hs
      repeat' split at hs
      all_goals first
        | (cases hs; decide)
        | (cases hs)

/-! ## Verkettung -/

/-- Ausfuehrung einer Folge kodierter Ereignisse mit der Ganzzahlfunktion. Der naechste Zustand
    ist der zurueckgegebene (`out % 16`); ein Fehlerwert beendet die Folge. -/
def runInt (state : Int) : List Int → Option (Int × List Int)
  | [] => some (state, [])
  | action :: rest =>
    let out := decideInt state action
    if out < 0 then none
    else
      match runInt (out % 16) rest with
      | none => none
      | some (final, emitted) => some (final, if out / 16 = 0 then emitted else (out / 16) :: emitted)

theorem encOutput_parts (s : State) (a : Action) (h : Valid s) :
    0 ≤ encOutput (step s a) ∧ encOutput (step s a) % 16 = encState (step s a).next ∧
      encOutput (step s a) / 16 = encEmitted (step s a).emitted := by
  rcases s with ⟨v, ap, p⟩
  cases v <;> cases p <;> cases a <;> rcases ap with _ | w <;> (try cases w) <;> simp_all [Valid] <;> decide

/-- Verkettung: Fuer jeden zulaessigen Zustand und jede Ereignisfolge liefert die wiederholte
    Anwendung der Ganzzahlfunktion den kodierten Endzustand und genau die Versandabsichten des
    Modells, als Versionsnummern 1 oder 2. -/
theorem runInt_trace (s : State) (l : List Action) (h : Valid s) :
    runInt (encState s) (l.map encAction) =
      some (encState (final s l), (emissions s l).map (fun r => encEmitted (some r))) := by
  induction l generalizing s with
  | nil => rfl
  | cons a rest ih =>
    obtain ⟨nonneg, modulo, quotient⟩ := encOutput_parts s a h
    have next := ih (step s a).next (valid_step s a h)
    simp only [List.map_cons, runInt, decideInt_step s a h, modulo, quotient, next, final, emissions]
    simp only [show ¬ encOutput (step s a) < 0 from by omega, ↓reduceIte]
    cases e : (step s a).emitted with
    | none => simp [encEmitted]
    | some r => cases r <;> simp [encEmitted]

/-- Aus der Verkettung und den Folgeneigenschaften: Die Ganzzahlfunktion gibt entlang jeder
    Ereignisfolge ab dem Startzustand hoechstens eine Versandabsicht aus. -/
theorem runInt_at_most_one (l : List Action) :
    ∃ final emitted, runInt 0 (l.map encAction) = some (final, emitted) ∧ emitted.length ≤ 1 := by
  have h := runInt_trace init l valid_init
  refine ⟨_, _, h, ?_⟩
  simpa using at_most_one_emission init l

end Filing
