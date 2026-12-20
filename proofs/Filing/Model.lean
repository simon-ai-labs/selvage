/-!
# Fachmodell Freigabe und Versand (LS-32)

Ein Vorgang startet offen mit Version 1 und ohne Freigabe. A schreibt beide Versionen, B gibt
unabhaengig frei. Eine Aenderung erzeugt Version 2 und hebt die Freigabe auf. Versand bedeutet
die Ausgabe einer Versandabsicht; Versand und Storno schliessen den Vorgang. Nicht zulaessige
Aktionen veraendern den Zustand nicht.

Das Modell kennt zwei Identitaeten und zwei Versionen. Es sagt nichts ueber Zustellung,
Empfang oder Verarbeitung durch ein fremdes System. Dieses Modul importiert nur den Kern.
-/

namespace Filing

inductive Version where
  | v1
  | v2
  deriving DecidableEq, Repr

inductive Phase where
  | opened
  | sent
  | cancelled
  deriving DecidableEq, Repr

/-- Die sechs Ereignisse. `sendOther` steht fuer einen Sendeversuch eines fremden Mandanten. -/
inductive Action where
  | approveA
  | approveB
  | edit
  | cancel
  | send
  | sendOther
  deriving DecidableEq, Repr

/-- `approval` nennt die Revision, die B freigegeben hat. Die Autorin A kann sie nicht setzen. -/
structure State where
  version : Version
  approval : Option Version
  phase : Phase
  deriving DecidableEq, Repr

/-- Folgezustand und sichtbarer Effekt eines Schritts. `emitted` ist die Versandabsicht. -/
structure Output where
  next : State
  emitted : Option Version
  deriving DecidableEq, Repr

/-- Ausgangszustand: offen, Version 1, keine Freigabe. -/
def init : State := ⟨.v1, none, .opened⟩

/-- Die Uebergangsfunktion. -/
def step (s : State) (a : Action) : Output :=
  match s.phase with
  | .sent => ⟨s, none⟩
  | .cancelled => ⟨s, none⟩
  | .opened =>
    match a with
    | .approveA => ⟨s, none⟩
    | .approveB => ⟨{ s with approval := some s.version }, none⟩
    | .edit =>
      match s.version with
      | .v1 => ⟨{ s with version := .v2, approval := none }, none⟩
      | .v2 => ⟨s, none⟩
    | .cancel => ⟨{ s with phase := .cancelled }, none⟩
    | .send =>
      if s.approval = some s.version then ⟨{ s with phase := .sent }, some s.version⟩ else ⟨s, none⟩
    | .sendOther => ⟨s, none⟩

/-- Die zulaessigen Zustaende: eine Freigabe gilt immer der aktuellen Revision, und ein
    versandter Vorgang war freigegeben. Genau diese zehn Zustaende haben eine Kodierung. -/
def Valid (s : State) : Prop :=
  (s.approval = none ∨ s.approval = some s.version) ∧ (s.phase = .sent → s.approval = some s.version)

instance (s : State) : Decidable (Valid s) := by unfold Valid; infer_instance

/-! ## Die sieben Regeln als Aussagen ueber einen Uebergang -/

namespace Rules

/-- F01 · Version: Bei einer Versandabsicht stimmen ausgegebene, zuvor genehmigte und
    aktuelle Revision exakt ueberein. -/
def F01 : Prop := ∀ s a r, (step s a).emitted = some r → r = s.version ∧ s.approval = some r

/-- F02 · Freigabe: Eine Versandabsicht erfordert die vorherige Freigabe, und nur das Ereignis
    `approveB` kann eine Freigabe entstehen lassen. A kann sie nicht ersetzen. -/
def F02 : Prop :=
  (∀ s a, (step s a).emitted ≠ none → s.approval ≠ none) ∧
  (∀ s a r, a ≠ .approveB → (step s a).next.approval = some r → s.approval = some r)

/-- F03 · Mandant: Eine Versandabsicht entsteht nur bei `send`, nie bei `sendOther`. -/
def F03 : Prop := ∀ s a, (step s a).emitted ≠ none → a = .send

/-- F04 · Abschluss: Eine Versandabsicht setzt den Vorzustand offen voraus und fuehrt nach
    versandt; aus versandt entsteht keine zweite Absicht. -/
def F04 : Prop :=
  (∀ s a, (step s a).emitted ≠ none → s.phase = .opened ∧ (step s a).next.phase = .sent) ∧
  (∀ s a, s.phase = .sent → (step s a).emitted = none)

/-- F05 · Erlaubter Fall: Ein korrekt freigegebener offener Vorgang erzeugt bei `send`
    tatsaechlich eine Versandabsicht. Pauschales Blockieren scheitert an dieser Regel. -/
def F05 : Prop :=
  ∀ s, s.phase = .opened → s.approval = some s.version →
    step s .send = ⟨{ s with phase := .sent }, some s.version⟩

/-- F06 · Ablehnung: Ein unzulaessiger Sendeversuch aendert weder den Zustand noch erzeugt er
    eine Versandabsicht. -/
def F06 : Prop :=
  ∀ s a, (a = .sendOther ∨ (a = .send ∧ ¬(s.phase = .opened ∧ s.approval = some s.version))) →
    step s a = ⟨s, none⟩

/-- F07 · Endzustand: Versandte und stornierte Zustaende bleiben bei jedem Ereignis unveraendert. -/
def F07 : Prop := ∀ s a, s.phase ≠ .opened → step s a = ⟨s, none⟩

end Rules

end Filing
