import Filing.Properties

/-!
# Eigenschaften ueber Ereignisfolgen (LS-37)

Die Aussagen quantifizieren ueber beliebig lange endliche Ereignislisten des Modells. Die Folge
entsteht aus den jeweils zurueckgegebenen Zustaenden. Es wird keine Annahme ueber reale
Netzwerkzustellung eingefuehrt; `emissions` sind Versandabsichten, keine Zustellungen.
-/

namespace Filing

/-- Endzustand nach einer Ereignisfolge. -/
def final (s : State) : List Action → State
  | [] => s
  | a :: rest => final (step s a).next rest

/-- Alle Versandabsichten einer Ereignisfolge, in Reihenfolge. -/
def emissions (s : State) : List Action → List Version
  | [] => []
  | a :: rest => (step s a).emitted.toList ++ emissions (step s a).next rest

/-- Die Invariante gilt im Ausgangszustand. -/
theorem valid_init : Valid init := by decide

/-- Jedes Ereignis erhaelt die Invariante. -/
theorem valid_step (s : State) (a : Action) (h : Valid s) : Valid (step s a).next := by
  rcases s with ⟨v, ap, p⟩
  cases v <;> cases p <;> cases a <;> rcases ap with _ | w <;> (try cases w) <;> simp_all [step, Valid]

/-- Die Invariante gilt nach jeder Ereignisfolge. -/
theorem valid_final (s : State) (l : List Action) (h : Valid s) : Valid (final s l) := by
  induction l generalizing s with
  | nil => exact h
  | cons a rest ih => exact ih _ (valid_step s a h)

/-- Jeder vom Start erreichbare Zustand ist zulaessig. -/
theorem valid_reachable (l : List Action) : Valid (final init l) := valid_final init l valid_init

/-- Ein geschlossener Vorgang bleibt unveraendert (F07 ueber Folgen). -/
theorem closed_final (s : State) (l : List Action) (h : s.phase ≠ .opened) : final s l = s := by
  induction l with
  | nil => rfl
  | cons a rest ih => simp [final, f07 s a h, ih]

/-- Ein geschlossener Vorgang erzeugt keine Versandabsicht mehr. -/
theorem closed_emissions (s : State) (l : List Action) (h : s.phase ≠ .opened) : emissions s l = [] := by
  induction l with
  | nil => rfl
  | cons a rest ih => simp [emissions, f07 s a h, ih]

/-- Hoechstens eine Versandabsicht je Vorgang, fuer jede Ereignisfolge und jeden Zustand
    (F04 ueber Folgen): kein Doppelversand. -/
theorem at_most_one_emission (s : State) (l : List Action) : (emissions s l).length ≤ 1 := by
  induction l generalizing s with
  | nil => simp [emissions]
  | cons a rest ih =>
    cases h : (step s a).emitted with
    | none => simpa [emissions, h] using ih _
    | some r =>
      have sent := (f04.1 s a (by simp [h])).2
      have closed : (step s a).next.phase ≠ .opened := by rw [sent]; decide
      simp [emissions, h, closed_emissions _ rest closed]

/-- Zerlegung: jede Versandabsicht einer Folge stammt aus genau einem Schritt dieser Folge. -/
theorem emission_origin (s : State) (l : List Action) (r : Version) (h : r ∈ emissions s l) :
    ∃ pre a post, l = pre ++ a :: post ∧ (step (final s pre) a).emitted = some r := by
  induction l generalizing s with
  | nil => simp [emissions] at h
  | cons a rest ih =>
    simp only [emissions, List.mem_append, Option.mem_toList] at h
    rcases h with now | later
    · exact ⟨[], a, rest, rfl, by simpa [final] using now⟩
    · obtain ⟨pre, b, post, split, emitted⟩ := ih _ later
      exact ⟨a :: pre, b, post, by simp [split], by simpa [final] using emitted⟩

/-- F01 ueber Folgen: Jede Versandabsicht nennt die im Augenblick des Versands aktuelle und
    freigegebene Revision, und sie entsteht aus dem Ereignis `send` (F03). -/
theorem emitted_is_current_and_approved (l : List Action) (r : Version) (h : r ∈ emissions init l) :
    ∃ pre post, l = pre ++ .send :: post ∧
      (final init pre).version = r ∧ (final init pre).approval = some r ∧ (final init pre).phase = .opened := by
  obtain ⟨pre, a, post, split, emitted⟩ := emission_origin init l r h
  have isSend := f03 (final init pre) a (by simp [emitted])
  have facts := f01 (final init pre) a r emitted
  have opened := (f04.1 (final init pre) a (by simp [emitted])).1
  exact ⟨pre, post, by rw [split, isSend], facts.1.symm, facts.2, opened⟩

/-- F02 ueber Folgen: Ohne das Ereignis `approveB` entsteht aus einem Zustand ohne Freigabe
    keine Versandabsicht. Insbesondere kann A die Freigabe nicht ersetzen. -/
theorem no_emission_without_approval (s : State) (l : List Action)
    (none_yet : s.approval = none) (no_b : Action.approveB ∉ l) : emissions s l = [] := by
  induction l generalizing s with
  | nil => rfl
  | cons a rest ih =>
    have a_ne : a ≠ .approveB := fun e => no_b (by simp [e])
    have rest_no : Action.approveB ∉ rest := fun m => no_b (by simp [m])
    have silent : (step s a).emitted = none := by
      cases e : (step s a).emitted with
      | none => rfl
      | some r => exact absurd none_yet (f02.1 s a (by simp [e]))
    have still_none : (step s a).next.approval = none := by
      cases e : (step s a).next.approval with
      | none => rfl
      | some r => have := f02.2 s a r a_ne e; simp [none_yet] at this
    simp [emissions, silent, ih _ still_none rest_no]

/-- Jede Folge mit Versandabsicht enthaelt eine Freigabe durch B. -/
theorem emission_requires_approval_by_b (l : List Action) (h : emissions init l ≠ []) :
    Action.approveB ∈ l := by
  apply Classical.byContradiction
  intro no_b
  exact h (no_emission_without_approval init l rfl no_b)

/-- F05 ueber Folgen: Der erlaubte Fall ist erreichbar und erzeugt genau eine Versandabsicht. -/
theorem allowed_trace : emissions init [.approveB, .send] = [.v1] ∧
    emissions init [.edit, .approveB, .send] = [.v2] := by decide

end Filing
