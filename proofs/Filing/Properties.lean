import Filing.Model

/-!
# Lokale Eigenschaften (LS-35)

Jede der sieben Regeln gilt fuer jeden Zustand und jedes Ereignis des Modells, auch fuer
Zustaende, die vom Start aus nicht erreichbar sind. Die Beweise zerlegen Zustand und Ereignis
vollstaendig; es gibt keine Stichprobe.
-/

namespace Filing

theorem f01 : Rules.F01 := by
  intro s a r h
  rcases s with ⟨v, ap, p⟩
  cases v <;> cases p <;> cases a <;> rcases ap with _ | w <;> (try cases w) <;> simp_all [step]

theorem f02 : Rules.F02 := by
  refine ⟨?_, ?_⟩
  · intro s a h
    rcases s with ⟨v, ap, p⟩
    cases v <;> cases p <;> cases a <;> rcases ap with _ | w <;> (try cases w) <;> simp_all [step]
  · intro s a r ne h
    rcases s with ⟨v, ap, p⟩
    cases v <;> cases p <;> cases a <;> rcases ap with _ | w <;> (try cases w) <;> simp_all [step]

theorem f03 : Rules.F03 := by
  intro s a h
  rcases s with ⟨v, ap, p⟩
  cases v <;> cases p <;> cases a <;> rcases ap with _ | w <;> (try cases w) <;> simp_all [step]

theorem f04 : Rules.F04 := by
  refine ⟨?_, ?_⟩
  · intro s a h
    rcases s with ⟨v, ap, p⟩
    cases v <;> cases p <;> cases a <;> rcases ap with _ | w <;> (try cases w) <;> simp_all [step]
  · intro s a h
    rcases s with ⟨v, ap, p⟩
    cases v <;> cases p <;> cases a <;> rcases ap with _ | w <;> (try cases w) <;> simp_all [step]

theorem f05 : Rules.F05 := by
  intro s opened approved
  rcases s with ⟨v, ap, p⟩
  simp_all [step]

theorem f06 : Rules.F06 := by
  intro s a h
  rcases s with ⟨v, ap, p⟩
  cases v <;> cases p <;> cases a <;> rcases ap with _ | w <;> (try cases w) <;> simp_all [step]

theorem f07 : Rules.F07 := by
  intro s a h
  rcases s with ⟨v, ap, p⟩
  cases v <;> cases p <;> cases a <;> rcases ap with _ | w <;> (try cases w) <;> simp_all [step]

/-- Der erlaubte Versand ist im Modell erreichbar: B gibt frei, danach wird Version 1 versandt. -/
theorem allowed_send_reachable :
    (step (step init .approveB).next .send).emitted = some .v1 := by decide

/-- Kleinste Gegenfolge zu einer wirksam bleibenden alten Freigabe: nach B-Freigabe und
    Aenderung erzeugt `send` keine Versandabsicht. -/
theorem stale_approval_blocked :
    (step (step (step init .approveB).next .edit).next .send).emitted = none := by decide

/-- Selbstfreigabe reicht nicht. -/
theorem self_approval_blocked : (step (step init .approveA).next .send).emitted = none := by decide

/-- Fremder Mandant wird nicht akzeptiert. -/
theorem other_tenant_blocked : (step (step init .approveB).next .sendOther).emitted = none := by decide

/-- Kein Doppelversand. -/
theorem double_send_blocked :
    (step (step (step init .approveB).next .send).next .send).emitted = none := by decide

/-- Kein Versand nach Storno. -/
theorem send_after_cancel_blocked :
    (step (step (step init .approveB).next .cancel).next .send).emitted = none := by decide

end Filing
