import Selvage.Program.Conditions

/-!
# Loops over two arrays or lists (ADR-10, ADR-14)

A rule that compares two arrays or lists entry by entry holds for every length. `enterLoop` and `aroundLoop` yield what is left to
show: that every run reaches the head of the loop or returns, and that one pass from the head does the same. The invariant is not
written by anyone. It follows from the rule: before position `i` all entries are the same. `Loop` says which slot counts and which
slots do not change. In any order, "the same" means that an entry of the left one occurs equally often in both, and a method that is
proven to count (`Count.lean`) says how often. `Loop` is a guess; a wrong one leaves conditions open.
`loop_sound` proves that both together give the rule. Nothing here is trusted.

A rule may compare several pairs (ADR-73). One of them, the lead, bounds the position. Before position `i` all entries of every pair are
the same that have a position there. A comparison that needs the result of the call says nothing before the return.

A condition for the entries of the result (ADR-76) is decided at the return. What a method returns is a new array, whose entries are known,
or a list from before the call. For the second case the condition is also followed about the parameters that `Loop.origins` names.
-/

namespace Selvage.Program
open Selvage

/-! ## Conditions -/

/-- What the condition `q` of a scan and the condition `t` of the rule have to do with each other at every position: the one gives the other, they exclude each other, or one of them holds (ADR-74). -/
inductive LinkKind where
  | sub | sup | apart | cover
  deriving DecidableEq, Repr

/-- A scan of the run and a comparison of the rule about the same array or list. -/
structure Link where
  scan : Nat
  pair : Nat
  kind : LinkKind
  deriving DecidableEq, Repr

/-- What every arrival at `head` has in common. `.i32 .index` marks a slot that counts the passes, `.i32 .tally` one that counts the
    entries found so far, `.junk` one whose value does not matter; the junk of slot `n` has the number `n`, arguments before local variables. -/
structure Loop where
  /-- `false` for a body without a loop: then nothing arrives. -/
  loops : Bool := true
  head : Nat
  args : List SVal
  locals : List SVal
  facts : List Term
  /-- The comparison whose length bounds the position. -/
  lead : Nat := 0
  /-- On a way without the loop: the comparison for which the position is one that refutes it, if there is such a position. -/
  witness : Option Nat := none
  choices : List (List Nat × Nat) := []
  /-- The parameters about which a condition for the entries of the result is followed as well. -/
  origins : List Nat := []
  scans : List Scan := []
  links : List Link := []
  deriving Repr

/-- The slots of an arrival are those of `Loop`, at the position `next` and with the number `tally`. -/
def slotsVC (next : Term) (tally : Option Term) : Nat → List SVal → List SVal → VC → VC
  | _, [], [], rest => rest
  | n, want :: wants, got :: gots, rest => match want with
    | .junk m => if m = n then slotsVC next tally (n + 1) wants gots rest else .fail
    | .i32 .index => match got with
      | .i32 t => .need (.eq t next) (slotsVC next tally (n + 1) wants gots rest)
      | _ => .fail
    | .i32 .tally => match got, tally with
      | .i32 t, some n' => .need (.eq t n') (slotsVC next tally (n + 1) wants gots rest)
      | _, _ => .fail
    | v => if v.fixed = true ∧ got = v then slotsVC next tally (n + 1) wants gots rest else .fail
  | _, _, _, _ => .fail

def factsVC : List Term → VC → VC
  | [], rest => rest
  | t :: ts, rest => if t.fixed then .need t (factsVC ts rest) else .fail

/-- An arrival at the head: nothing changed, the slots fit, and `goal` holds. -/
def arriveVC (L : Loop) (m : Method) (code : Code) (next : Term) (tally : Option Term) (goal : Term) (g : SFrame) (w : SWorld) : VC :=
  if L.loops = true ∧ w.pure = true ∧ g.method = m ∧ g.code = code ∧ g.stack.isEmpty = true ∧ g.pc = L.head then
    slotsVC next tally 0 (L.args ++ L.locals) (g.args ++ g.locals) (if g.args.length = L.args.length then factsVC L.facts (.done goal) else .fail)
  else .fail

section
variable (params : List Kind) (p : Program)

/-- Runs until the frame returns or arrives at `head` again. -/
def runToVC (head : Nat) : Nat → SFrame → SWorld → (SFrame → SWorld → VC) → (Option SVal → SWorld → VC) → VC
  | 0, _, _, _, _ => .fail
  | fuel + 1, f, w, arrive, k => match seek f.code f.pc with
    | none => .fail
    | some (instr, next) => execVC params p f w next instr
        (fun f w => if f.pc = head then arrive f w else runToVC head fuel f w arrive k)
        (fun callee w resume made =>
          let goOn := fun v w => if resume.pc = head then arrive (resume.push (made.or v)) w else runToVC head fuel (resume.push (made.or v)) w arrive k
          joinVC p callee w (runVC params p fuel callee w) (fun _ => .fail) (fun _ => runVC params p fuel callee w goOn) goOn)
        k (runVC params p fuel)
end

/-- The two parameters a comparison of all entries is about. -/
def Items.params (it : Items) (params : List Kind) (args : List SVal) : Option (Nat × Nat) :=
  if it.upTo.isSome = true ∨ (it.count = true ∧ it.anyOrder = true) then none else
  match it.left, it.right with
  | ⟨.arg a, [], _⟩, ⟨.arg b, [], _⟩ => match params[a]?, params[b]? with
    | some (.items _ ka), some (.items _ kb) => if ka ≠ .other ∧ kb ≠ .other ∧ args[a]? = some (.loc (.arg a)) ∧ args[b]? = some (.loc (.arg b)) ∧ (it.count = true → a = b) then some (a, b) else none
    | _, _ => none
  | _, _ => none

/-- The comparisons of a rule with their parameters. One of them may be in any order, and it reads nothing but the entries. -/
def pairsOf (i : Image) (params : List Kind) (args : List SVal) : List Items → Option (List Pair)
  | [] => some []
  | it :: its => match it.params params args, pairsOf i params args its with
    | some (a, b), some ps => if it.plain i params = true ∧ (it.anyOrder = true → it.own = true ∧ ps.all (!·.items.anyOrder) = true) then some (⟨it, a, b⟩ :: ps) else none
    | _, _ => none

def isNull2 (a b : Nat) : Term := .or (isNull (.arg a)) (isNull (.arg b))

/-- What the result of the comparison has to do with null and with the lengths. -/
def sameKnown (n a b : Nat) : Term :=
  .and (.or (sameTrue n) (sameFalse n)) (.and (.or (.not (.and (isNull (.arg a)) (isNull (.arg b)))) (sameTrue n))
    (.and (.or (.iff (isNull (.arg a)) (isNull (.arg b))) (sameFalse n))
      (.or (isNull2 a b) (.or (.eq (.len (.arg a)) (.len (.arg b))) (sameFalse n)))))

def sameKnowns : Nat → List Pair → List Term
  | _, [] => []
  | n, q :: qs => sameKnown n q.left q.right :: sameKnowns (n + 1) qs

def lengthTerms : List Pair → List Term
  | [] => []
  | q :: qs => lengthTerm (.arg q.left) :: lengthTerm (.arg q.right) :: lengthTerms qs

/-- What the number of entries that are the same has to do with the length and with the result of the comparison, for an array or a list compared with itself (ADR-74). -/
def totalKnown (n a : Nat) : Term :=
  .and (lengthTerm (.arg a)) (.and (.and (.le (.lit 0) (.total n)) (.le (.total n) (.len (.arg a))))
    (.and (.or (sameFalse n) (.eq (.total n) (.len (.arg a)))) (.or (sameTrue n) (.lt (.total n) (.len (.arg a))))))

/-- Only where something asks for a number: a rule without `Count` and a run without a scan need none of it. -/
def totalKnowns (all : Bool) : Nat → List Pair → List Term
  | _, [] => []
  | n, q :: qs => if q.left = q.right ∧ q.items.anyOrder = false ∧ (all || q.items.count) = true then totalKnown n q.left :: totalKnowns all (n + 1) qs else totalKnowns all (n + 1) qs

/-! ### Conditions for the entries of the result -/

/-- A condition for every entry of the returned array or list. -/
def Items.atResult (it : Items) : Bool :=
  decide (it.left = ⟨.result, [], false⟩ ∧ it.right = ⟨.result, [], false⟩) && !it.anyOrder && it.upTo.isNone && !it.count

/-- The same condition for the entries of parameter `a`. -/
def Items.about (it : Items) (a : Nat) : Items := { it with left := ⟨.arg a, [], false⟩, right := ⟨.arg a, [], false⟩ }

/-- The comparisons a run is about: those of the rule, and in place of a condition for the entries of the result the same one for each of these parameters. -/
def compared (origins : List Nat) : List Items → List Items
  | [] => []
  | it :: its => if it.atResult then origins.map it.about ++ compared origins its else it :: compared origins its

/-- The value a comparison of two parameters has in the expressions of the contract; with `count` it is the number, which null does not have. -/
def Items.value (n : Nat) (it : Items) : Ty × Option (Term × Term) :=
  if it.count then match it.left.root with
    | .arg a => (.int32, some (.not (isNull (.arg a)), .total n))
    | .result => (.int64, none)
  else (.bool, some (.tt, sameTrue n))

/-- The value the comparisons have in the precondition. One that needs the result of the call cannot be used there. No comparison is a `long`. -/
def startEntries (origins : List Nat) : Nat → List Items → List (Ty × Option (Term × Term))
  | _, [] => []
  | n, it :: its => if it.atResult then (.int64, none) :: startEntries origins (n + origins.length) its
    else (if it.late = true then (.int64, none) else it.value n) :: startEntries origins (n + 1) its

section
variable (params : List Kind) (p : Program) (args : List SVal) (r : Option SVal)

/-- `t`, and the condition holds for each of these values. -/
def eachVC (it : Items) : List SVal → Term → SWorld → (Term → SWorld → VC) → VC
  | [], t, w, k => k t w
  | v :: vs, t, w, k => sameVC params p args r it v v w fun u w => eachVC it vs (t.mkAnd u) w k

/-- Of a list from before the call that nothing else is known of: without entries every condition holds. -/
def emptyVC (l : Loc) (w : SWorld) (k : Ty × Option (Term × Term) → SWorld → VC) : VC :=
  match locItems p.image params l with
  | some _ => .need (.eq (.len l) (.lit 0)) (k (.bool, some (.tt, .tt)) w)
  | none => k (.int64, none) w

/-- The result of a query (ADR-75): at every position of its source where it has an entry, the condition holds for that entry. -/
def gatheredVC (ps : List Pair) (it : Items) (s : Scan) (gives : SVal) (w : SWorld) (k : Ty × Option (Term × Term) → SWorld → VC) : VC :=
  match start params 0 with
  | some (args, _) => if w.steady = true then
      .all (.assume (insideTerm s.of) (pathVC w.anywhere.path (knownVC params p args ⟨ps, [], [], []⟩ s.of none w.anywhere fun w =>
          .assume s.holds (sameVC params p args r it gives gives { w with path := learn w.path s.holds true } fun t _ => .done t))))
        (k (.bool, some (.tt, .tt)) w)
    else k (.int64, none) w
  | none => k (.int64, none) w

/-- The value of a condition for the entries of what was returned. Of parameter `a` it is that of the comparison in its place, `n` being the first of them. -/
def returnedVC (ps : List Pair) (origins : List Nat) (n : Nat) (it : Items) (w : SWorld) (k : Ty × Option (Term × Term) → SWorld → VC) : VC :=
  match r with
  | some .null => k (.bool, some (.tt, .tt)) w
  | some (.loc (.arg a)) => match origins.findIdx? (· == a) with
    | some m => k (.bool, some (.tt, sameTrue (n + m))) w
    | none => emptyVC params p (.arg a) w k
  | some (.loc l) => emptyVC params p l w k
  | some (.new m) => match w.news[m]? with
    | some (.items _ vs) => eachVC params p args r it vs .tt w fun t w => k (.bool, some (.tt, t)) w
    | some (.gathered _ _ s gives _) => gatheredVC params p r ps it s gives w k
    | _ => k (.int64, none) w
  | _ => k (.int64, none) w

/-- The value the comparisons have in the postcondition. -/
def resultEntriesVC (ps : List Pair) (origins : List Nat) : Nat → List Items → SWorld → (List (Ty × Option (Term × Term)) → SWorld → VC) → VC
  | _, [], w, k => k [] w
  | n, it :: its, w, k => if it.atResult then returnedVC params p args r ps origins n it w fun t w => resultEntriesVC ps origins (n + origins.length) its w fun ts w => k (t :: ts) w
    else resultEntriesVC ps origins (n + 1) its w fun ts w => k (it.value n :: ts) w
end

def inBoth (a b : Nat) : Term := .and (.lt .index (.len (.arg a))) (.lt .index (.len (.arg b)))

/-- Without a position that is left, or one that refutes it, the comparison yields `true`. -/
def unrefuted (n a b : Nat) : Term := .or (isNull2 a b) (.or (.not (.eq (.len (.arg a)) (.len (.arg b)))) (sameTrue n))

/-- What the comparisons of these two parameters say about the entries at the current position, which refutes the comparison `wit` if one does. -/
def instancesVC (params : List Kind) (p : Program) (args : List SVal) (r : Option SVal) (a b wit : Nat) (at_ : Option Nat := none) : Nat → List Pair → SWorld → (SWorld → VC) → VC
  | _, [], w, k => k w
  | n, q :: qs, w, k => if q.left = a ∧ q.right = b ∧ q.items.anyOrder = false then
      entriesVC params p args r q.items (.arg a) (.arg b) w (fun _ _ t w => .assume (.or t (sameFalse n))
        (if n = wit then .assume (.or (unrefuted n a b) (.not t)) (instancesVC params p args r a b wit at_ (n + 1) qs w k) else instancesVC params p args r a b wit at_ (n + 1) qs w k)) at_
    else instancesVC params p args r a b wit at_ (n + 1) qs w k

/-- The same about every entry that a scan has found on this way. -/
def foundVC (params : List Kind) (p : Program) (args : List SVal) (r : Option SVal) (ps : List Pair) : Nat → List Scan → SWorld → (SWorld → VC) → VC
  | _, [], w, k => k w
  | n, s :: ss, w, k => match s.of with
    | .arg a => if s.simple = true ∧ verdict w.path (foundTerm n) = some true then
        instancesVC params p args r a a ps.length (some n) 0 ps w fun w => foundVC params p args r ps (n + 1) ss w k
      else foundVC params p args r ps (n + 1) ss w k
    | _ => foundVC params p args r ps (n + 1) ss w k

def witnessVC (params : List Kind) (p : Program) (args : List SVal) (r : Option SVal) (ps : List Pair) (wit : Option Nat) (w : SWorld) (k : SWorld → VC) : VC :=
  match wit with
  | none => k w
  | some n => match ps[n]? with
    | none => .fail
    | some q => if q.items.anyOrder = true then .fail else branch (inBoth q.left q.right) w fun inside w =>
      if inside then instancesVC params p args r q.left q.right n none 0 ps w k else .assume (unrefuted n q.left q.right) (k w)

/-- After the return: no object from before changed, and the postcondition holds. -/
def returnVC (c : Contract) (p : Program) (ps : List Pair) (args : List SVal) (origins : List Nat) (wit : Option Nat) (scans : List Scan) (r : Option SVal) (w : SWorld) : VC :=
  if w.writes.isEmpty = true then
    observeAll c.params p args r c.observe w fun env w => witnessVC c.params p args r ps wit w fun w => foundVC c.params p args r ps 0 scans w fun w =>
      resultEntriesVC c.params p args r ps origins 0 c.items w fun same _ => match scalarResult c.returns r with
      | some result => match translate (env ++ same) result c.ensures with
        | some (.bool, d, v) => .done (d.mkAnd v)
        | _ => .fail
      | none => .fail
  else .fail

/-- What a link says about the numbers, and what it asks for at every position. -/
def Link.says (k : Link) (l : Loc) : Term := match k.kind with
  | .sub => .le (.number k.scan) (.total k.pair)
  | .sup => .le (.total k.pair) (.number k.scan)
  | .apart => .le (.add (.number k.scan) (.total k.pair)) (.len l)
  | .cover => .le (.len l) (.add (.number k.scan) (.total k.pair))
def Link.asks (k : Link) (q t : Term) : Term := match k.kind with
  | .sub => .or (.not q) t
  | .sup => .or (.not t) q
  | .apart => .not (.and q t)
  | .cover => .or q t

def linksVC (params : List Kind) (p : Program) (args : List SVal) (r : Compared) (w : SWorld) : List Link → VC → VC
  | [], rest => rest
  | k :: ks, rest => match r.pairs[k.pair]?, r.scans[k.scan]? with
    | some q, some s => match s.of with
      | .arg a => if q.left = a ∧ q.right = a ∧ q.items.anyOrder = false ∧ q.items.late = false ∧ s.simple = true then
          .all (.assume (insideTerm (.arg a)) (knownVC params p args r (.arg a) none w.anywhere fun w =>
              entriesVC params p args none q.items (.arg a) (.arg a) w fun _ _ t _ => .done (k.asks s.holds t)))
            (.assume (k.says (.arg a)) (linksVC params p args r w ks rest))
        else .fail
      | _ => .fail
    | _, _ => .fail

def assumeAll : List Term → VC → VC
  | [], rest => rest
  | t :: ts, rest => .assume t (assumeAll ts rest)

/-- From the start to the first arrival, or to the return. -/
def enterLoop (c : Contract) (p : Program) (fuel : Nat) (counters : List Nat) (L : Loop) : VC :=
  match start c.params 0, p.image.method p.image.entry with
  | some (args, known), some m => match pairsOf p.image c.params args (compared L.origins c.items) with
    | none => .fail
    | some ps => .assume known (.assume (thisTerm m.isStatic args) (
      observeAll c.params p args none c.observe ⟨[], [], [], learn [] (thisTerm m.isStatic args) true, [], some ⟨ps, counters, L.choices, L.scans⟩⟩ fun env w =>
        match translate (env ++ startEntries L.origins 0 c.items) none c.requires with
        | some (.bool, d, v) => .assume (d.mkAnd v) (assumeAll (sameKnowns 0 ps) (assumeAll (totalKnowns (!L.scans.isEmpty) 0 ps) (
          linksVC c.params p args ⟨ps, counters, L.choices, L.scans⟩ { w with path := learn w.path (d.mkAnd v) true } L.links (
          enterVC p p.image.entry args fun f =>
            runToVC c.params p L.head fuel f { w with path := learn w.path (d.mkAnd v) true }
              (arriveVC L f.method f.code (.lit 0) none .tt) (returnVC c p ps args L.origins L.witness L.scans)))))
        | _ => .fail))
  | _, _ => .fail

/-- What has to hold of the two entries at the current position. -/
def matchedVC (params : List Kind) (p : Program) (args : List SVal) (it : Items) (a b : Nat) (w : SWorld) (k : Term → SWorld → VC) : VC :=
  if it.anyOrder = true then .assume (countTerm (.arg a) (.arg a)) (.assume (countTerm (.arg b) (.arg a))
    (k (.eq (.count (.arg a) (.arg a)) (.count (.arg b) (.arg a))) w))
  else entriesVC params p args none it (.arg a) (.arg b) w fun _ _ t w => k t w

/-- What is known of every comparison at the current position, and what has to hold for the next one. -/
def passVC (params : List Kind) (p : Program) (args : List SVal) (lead : Pair) (inside : Bool) : Nat → List Pair → Term → SWorld → (Term → SWorld → VC) → VC
  | _, [], goal, w, k => k goal w
  | n, q :: qs, goal, w, k =>
    if q.items.late then passVC params p args lead inside (n + 1) qs goal w k else
    let go := fun (ins : Bool) w => if ins then matchedVC params p args q.items q.left q.right w fun t w =>
        .assume (.or t (sameFalse n)) (passVC params p args lead inside (n + 1) qs (goal.mkAnd t) w k)
      else .assume (unrefuted n q.left q.right) (passVC params p args lead inside (n + 1) qs goal w k)
    if q.left = lead.left ∧ q.right = lead.right then go inside w else branch (inBoth q.left q.right) w go

def learnAll (path : List (Term × Bool)) : List Term → List (Term × Bool)
  | [] => path
  | t :: ts => learnAll (learn path t true) ts

/-- One pass, from any arrival to the next one or to the return. -/
def aroundLoop (c : Contract) (p : Program) (fuel : Nat) (counters : List Nat) (L : Loop) : VC :=
  match start c.params 0, p.image.method p.image.entry, assoc p.codes p.image.entry with
  | some (args, known), some m, some code => match pairsOf p.image c.params args (compared L.origins c.items) with
    | none => .fail
    | some ps => match ps[L.lead]? with
      | none => .fail
      | some q =>
        .assume known (assumeAll L.facts (.assume (.and (.le (.lit 0) .index) (.and (.lt .index (.lit 2147483648)) (.and (.le .index (.len (.arg q.left))) (.le .index (.len (.arg q.right))))))
          (assumeAll (lengthTerms ps) (assumeAll (sameKnowns 0 ps) (
            branch (inBoth q.left q.right) ⟨[], [], [], learnAll [] L.facts, [], some ⟨ps, counters, L.choices, L.scans⟩⟩ fun inside w =>
              passVC c.params p args q inside 0 ps (if inside then .tt else .ff) w fun goal w =>
                runToVC c.params p L.head fuel ⟨m, code, L.args, L.locals, [], L.head⟩ w
                  (arriveVC L m code (.add .index (.lit 1)) none goal) (returnVC c p ps args L.origins none L.scans))))))
  | _, _, _ => .fail

variable {E : Env}

/-! ## Arrivals -/

theorem slots_sound {next : Term} {tally : Option Term} {i : Nat} {junk : Nat → Value} (hn : E.int next = i)
    (ht : ∀ t, tally = some t → E.int t = (E.at i junk).int .tally) {rest : VC} :
    ∀ (wants gots : List SVal) (n k : Nat), AllOk E k gots → (∀ j v, gots[j]? = some v → junk (n + j) = v.den E) →
      (slotsVC next tally n wants gots rest).holds E →
      rest.holds E ∧ gots.map (SVal.den E) = wants.map (SVal.den (E.at i junk)) ∧ AllOk (E.at i junk) 0 wants
  | [], [], _, _, _, _, h => ⟨h, rfl, by intro v hv; cases hv⟩
  | [], _ :: _, _, _, _, _, h => h.elim
  | want :: wants, [], _, _, _, _, h => by simp only [slotsVC] at h; exact h.elim
  | want :: wants, got :: gots, n, k, hok, hj, h => by
    have ih := slots_sound (rest := rest) hn ht wants gots (n + 1) k hok.tail
      (fun j v hv => by have := hj (j + 1) v (by simpa using hv); rwa [show n + (j + 1) = n + 1 + j by omega] at this)
    have h0 : junk n = got.den E := by simpa using hj 0 got (by simp)
    simp only [slotsVC] at h
    split at h
    · split at h
      · rename_i e; subst e
        obtain ⟨h1, h2, h3⟩ := ih h
        exact ⟨h1, by simp only [List.map_cons, h2, SVal.den, List.cons.injEq, and_true]; exact h0.symm, AllOk.cons trivial h3⟩
      · exact h.elim
    · split at h
      · rename_i t
        obtain ⟨he, h⟩ := h
        obtain ⟨h1, h2, h3⟩ := ih (h he)
        have ht : E.int t = i := by simpa only [Env.prop, hn] using he
        have hin : In32 (i : Int) := by have := hok.head; simp only [SVal.Ok, ht] at this; exact this
        refine ⟨h1, ?_, AllOk.cons ?_ h3⟩
        · simp only [List.map_cons, h2, SVal.den, ht, List.cons.injEq, and_true]; simp only [Env.int, Env.at]
        · simp only [SVal.Ok, Env.int, Env.at]; exact hin
      · exact h.elim
    · split at h
      · rename_i t n'
        obtain ⟨he, h⟩ := h
        obtain ⟨h1, h2, h3⟩ := ih (h he)
        have he : E.int t = (E.at i junk).int .tally := by rw [← ht n' rfl]; simpa only [Env.prop] using he
        have hin : In32 ((E.at i junk).int .tally) := by have := hok.head; simp only [SVal.Ok, he] at this; exact this
        exact ⟨h1, by simp only [List.map_cons, h2, SVal.den, he], AllOk.cons hin h3⟩
      · exact h.elim
    · split at h
      · rename_i e
        obtain ⟨e1, e2⟩ := e; subst e2
        obtain ⟨h1, h2, h3⟩ := ih h
        have := sval_fixed E i junk e1 k 0
        exact ⟨h1, by simp only [List.map_cons, h2, this.1], AllOk.cons (this.2 hok.head) h3⟩
      · exact h.elim

theorem facts_sound {ts : List Term} {rest : VC} (h : (factsVC ts rest).holds E) :
    rest.holds E ∧ ∀ t ∈ ts, t.fixed = true ∧ E.prop t := by
  induction ts with
  | nil => exact ⟨h, by intro t ht; cases ht⟩
  | cons t ts ih =>
    simp only [factsVC] at h
    split at h
    · rename_i hf
      obtain ⟨h1, h2⟩ := ih (h.2 h.1)
      exact ⟨h1, fun u hu => by 
        rcases List.mem_cons.mp hu with rfl | hu
        · exact ⟨hf, h.1⟩
        · exact h2 u hu⟩
    · exact h.elim

theorem assumeAll_sound {ts : List Term} {rest : VC} (h : (assumeAll ts rest).holds E) (ht : ∀ t ∈ ts, E.prop t) : rest.holds E := by
  induction ts with
  | nil => exact h
  | cons t ts ih => exact ih (h (ht t (List.mem_cons_self ..))) fun u hu => ht u (List.mem_cons_of_mem _ hu)

theorem learnAll_sound {ts : List Term} {path : List (Term × Bool)} (hp : PathOk E path) (ht : ∀ t ∈ ts, E.prop t) :
    PathOk E (learnAll path ts) := by
  induction ts generalizing path with
  | nil => exact hp
  | cons t ts ih =>
    exact ih (learn_sound hp (by simp [ht t (List.mem_cons_self ..)])) fun u hu => ht u (List.mem_cons_of_mem _ hu)

section
variable {p : Program} (hi : p.image = E.image) (hE : E.world.Ok E.image) (hR : E.RuleOk p)

include hi hE hR in
theorem runTo_sound (head fuel : Nat) {f : SFrame} {w : SWorld} {W : World} {arrive : SFrame → SWorld → VC}
    {k : Option SVal → SWorld → VC} (hr : Rep E w W) (hf : f.Ok E w.news.length)
    (h : (runToVC E.params p head fuel f w arrive k).holds E) :
    (Returns p (fun v W' => ∃ u w', v = u.map (SVal.den E) ∧ Rep E w' W' ∧ OptOk E w'.news.length u ∧ (k u w').holds E) (f.den E) W) ∨
    ∃ g w' W', Reaches p (f.den E) W (g.den E) W' ∧ Rep E w' W' ∧ g.Ok E w'.news.length ∧ (arrive g w').holds E := by
  induction fuel generalizing f w W with
  | zero => exact h.elim
  | succ fuel ih =>
    simp only [runToVC, seek_eq] at h
    split at h
    · exact h.elim
    rename_i instr next hfetch
    have hstep : step p (f.den E) W = exec p (f.den E) W next instr := by simp only [step, SFrame.den, hfetch]
    have := exec_sound (m := f.method) (code := f.code) (pc := f.pc) hi hE hR instr
      (fun i junk _ _ _ _ hr hf h => by
        obtain ⟨n, v, w', W', h1, h2, h3, _, h5⟩ := run_sound (E := E.at i junk) fuel hi hE (hR.at i junk) hr hf h
        exact ⟨n, v, w', W', h1, h2, h3, h5⟩) hr hf.args hf.locals hf.stack h
    generalize hs : exec p (f.den E) W next instr = s at this
    rw [hs] at hstep
    cases this with
    | next f' w' W' hr' hf' hn hk =>
      split at hk
      · exact .inr ⟨f', w', W', .next hstep .refl, hr', hf', hk⟩
      · rcases ih hr' hf' hk with h | ⟨g, w2, W2, h1, h2, h3, h4⟩
        · exact .inl (.of_reaches (.next hstep .refl) h)
        · exact .inr ⟨g, w2, W2, .next hstep h1, h2, h3, h4⟩
    | call c w' r made W' hr' hc hres hmade hn hk =>
      obtain ⟨n, v, w2, W2, h1, h2, h3, h4, h5⟩ : ∃ n v w2 W2, run p n (c.den E) W' = .returned (v.map (SVal.den E)) W2 ∧ Rep E w2 W2 ∧
          OptOk E w2.news.length v ∧ w'.news.length ≤ w2.news.length ∧
          (if r.pc = head then arrive (r.push (made.or v)) w2 else runToVC E.params p head fuel (r.push (made.or v)) w2 arrive k).holds E := by
        rcases joinVC_sound hr' (fun k h => run_sound fuel hi hE hR hr' hc h) hk with hk | ⟨_, _, _, hk⟩ | ⟨n, v, w2, W2, h1, h2, h3, h4, h5⟩
        · exact run_sound fuel hi hE hR hr' hc hk
        · exact hk.elim
        · exact ⟨n, v, w2, W2, h1, h2, h3, h4, h5⟩
      have hok : (r.push (made.or v)).Ok E w2.news.length := by
        have hr2 := hres.mono h4
        cases made with
        | some o => exact ⟨hr2.args, hr2.locals, AllOk.cons ((hmade o rfl).mono h4) hr2.stack⟩
        | none => cases v with
          | some o => exact ⟨hr2.args, hr2.locals, AllOk.cons (h3 o rfl) hr2.stack⟩
          | none => exact hr2
      have hpush : ((r.den E).push ((made.map (SVal.den E)).or (v.map (SVal.den E)))) = (r.push (made.or v)).den E := by
        rw [push_den]; cases made <;> cases v <;> rfl
      have reach {g W3} (h : Reaches p ((r.push (made.or v)).den E) W2 g W3) : Reaches p (f.den E) W g W3 :=
        .call hstep h1 (by rw [hpush]; exact h)
      split at h5
      · exact .inr ⟨_, w2, W2, reach .refl, h2, hok, h5⟩
      · rcases ih h2 hok h5 with h | ⟨g, w3, W3, h1', h2', h3', h4'⟩
        · exact .inl (.of_reaches (reach .refl) h)
        · exact .inr ⟨g, w3, W3, reach h1', h2', h3', h4'⟩
    | counted c r v w' _ W1 hr' hok hn hc hk _ =>
      obtain ⟨n, hc⟩ := hc
      have reach {g W3} (h : Reaches p ((r.push (some v)).den E) W1 g W3) : Reaches p (f.den E) W g W3 := .call hstep hc (by rw [push_den] at h; exact h)
      split at hk
      · exact .inr ⟨_, w', W1, reach .refl, hr', hok, hk⟩
      · rcases ih hr' hok hk with h | ⟨g, w3, W3, h1', h2', h3', h4'⟩
        · exact .inl (.of_reaches (reach .refl) h)
        · exact .inr ⟨g, w3, W3, reach h1', h2', h3', h4'⟩
    | all cs r v w' W1 W' hr' hok hn hc hk _ =>
      obtain ⟨n, hc⟩ := hc
      have reach {g W3} (h : Reaches p ((r.push (some v)).den E) W' g W3) : Reaches p (f.den E) W g W3 := .all hstep hc (by rw [push_den] at h; exact h)
      split at hk
      · exact .inr ⟨_, w', W', reach .refl, hr', hok, hk⟩
      · rcases ih hr' hok hk with h | ⟨g, w3, W3, h1', h2', h3', h4'⟩
        · exact .inl (.of_reaches (reach .refl) h)
        · exact .inr ⟨g, w3, W3, reach h1', h2', h3', h4'⟩
    | done v w' W' hr' hv hn hk =>
      exact .inl ⟨1, _, W', by simp only [run, hstep, Frame.handle], v, w', rfl, hr', hv, hk⟩
end

/-- What an arrival means. -/
theorem arrive_sound {L : Loop} {m : Method} {code : Code} {next goal : Term} {tally : Option Term} {g : SFrame} {w : SWorld} {W : World} {j : Nat}
    (hn : E.int next = j) (ht : ∀ junk t, tally = some t → E.int t = (E.at j junk).int .tally) (hr : Rep E w W) (hg : g.Ok E w.news.length)
    (h : (arriveVC L m code next tally goal g w).holds E) :
    L.loops = true ∧ W = E.world ∧ E.prop goal ∧ (∀ t ∈ L.facts, t.fixed = true ∧ E.prop t) ∧ ∃ junk,
      g.den E = (SFrame.mk m code L.args L.locals [] L.head).den (E.at j junk) ∧ (SFrame.mk m code L.args L.locals [] L.head).Ok (E.at j junk) 0 := by
  unfold arriveVC at h
  split at h
  case isFalse => exact h.elim
  rename_i hc
  obtain ⟨h0, h1, h2, h3, h4, h5⟩ := hc
  let J' : Nat → Value := fun n => (((g.args ++ g.locals)[n]?).map (SVal.den E)).getD (.code 0)
  have hgs : AllOk E w.news.length (g.args ++ g.locals) := fun v hv => (List.mem_append.mp hv).elim (hg.args v) (hg.locals v)
  obtain ⟨h, hd, ho⟩ := slots_sound (junk := J') hn (ht J') _ _ 0 _ hgs (fun j v hv => by simp [J', hv]) h
  split at h
  case isFalse => exact h.elim
  rename_i hlen
  obtain ⟨hgoal, hfacts⟩ := facts_sound h
  refine ⟨h0, pure_world hr h1, hgoal, hfacts, J', ?_, fun v hv => ho v (List.mem_append_left _ hv), fun v hv => ho v (List.mem_append_right _ hv),
    by intro v hv; cases hv⟩
  have hd' : g.args.map (SVal.den E) ++ g.locals.map (SVal.den E) = L.args.map (SVal.den (E.at j J')) ++ L.locals.map (SVal.den (E.at j J')) := by
    rw [← List.map_append, ← List.map_append]; exact hd
  obtain ⟨e1, e2⟩ := List.append_inj hd' (by simp [hlen])
  simp only [List.isEmpty_iff] at h4
  simp only [SFrame.den, h2, h3, h4, h5, e1, e2, List.map_nil]

/-! ## The comparison -/

/-- All entries before this position are the same. -/
def Env.Before (E : Env) (it : Items) (a b n : Nat) : Prop :=
  ∀ (k : Nat) x y, k < n → (E.items (E.loc (.arg a)))[k]? = some x → (E.items (E.loc (.arg b)))[k]? = some y →
    E.matched it (E.items (E.loc (.arg a))) (E.items (E.loc (.arg b))) x y = true

theorem compares_true {it : Items} {a b n : Nat} (hn : (E.items (E.loc (.arg a))).length ≤ n) (h : E.Before it a b n)
    (ha : E.loc (.arg a) ≠ none) (hb : E.loc (.arg b) ≠ none) (hl : (E.items (E.loc (.arg a))).length = (E.items (E.loc (.arg b))).length) :
    E.compares it a b = true := by
  unfold Env.compares
  split
  · rfl
  · simp only [Bool.and_eq_true, List.all_eq_true]
    refine ⟨by simp [hl], ?_⟩
    intro e he
    obtain ⟨k, hk⟩ := List.mem_iff_getElem?.mp he
    obtain ⟨h1, h2⟩ := List.getElem?_zip_eq_some.mp hk
    have := (List.getElem?_eq_some_iff.mp h1).1
    exact h k _ _ (by omega) h1 h2
  · rename_i h1 h2
    cases hx : E.loc (.arg a) with
    | none => exact (ha hx).elim
    | some x => cases hy : E.loc (.arg b) with
      | none => exact (hb hy).elim
      | some y => exact (h2 _ _ hx hy).elim

theorem compares_false {it : Items} {a b k : Nat} {x y : Value} (hx : (E.items (E.loc (.arg a)))[k]? = some x)
    (hy : (E.items (E.loc (.arg b)))[k]? = some y) (h : E.matched it (E.items (E.loc (.arg a))) (E.items (E.loc (.arg b))) x y = false) : E.compares it a b = false := by
  unfold Env.compares
  split
  · rename_i h1 _; rw [h1] at hx; simp [Env.items] at hx
  · rw [Bool.and_eq_false_iff]; right
    rw [List.all_eq_false]
    exact ⟨(x, y), List.mem_iff_getElem?.mpr ⟨k, List.getElem?_zip_eq_some.mpr ⟨hx, hy⟩⟩, by simp [h]⟩
  · rfl

theorem prop_same {n : Nat} : (E.prop (sameTrue n) ↔ E.same n = true) ∧ (E.prop (sameFalse n) ↔ E.same n = false) := by
  constructor <;> simp only [sameTrue, sameFalse, Env.prop, Env.int] <;> cases E.same n <;> simp

theorem sameKnown_holds {it : Items} {n a b : Nat} (h : E.same n = E.compares it a b) : E.prop (sameKnown n a b) := by
  simp only [sameKnown, isNull2, Env.prop, isNull_iff, prop_same, h]
  refine ⟨by cases E.compares it a b <;> simp, ?_⟩
  unfold Env.compares
  cases hx : E.loc (.arg a) <;> cases hy : E.loc (.arg b) <;> simp [Env.int, hx, hy]
  rename_i x y
  by_cases hl : (E.items (some x)).length = (E.items (some y)).length
  · exact .inl (by rw [hl])
  · exact .inr fun h => (hl h).elim

theorem params_spec {it : Items} {ks : List Kind} {args : List SVal} {a b : Nat} (h : it.params ks args = some (a, b)) :
    ∃ o o' la lb ka kb, it.left = ⟨.arg a, [], o⟩ ∧ it.right = ⟨.arg b, [], o'⟩ ∧ ks[a]? = some (.items la ka) ∧ ks[b]? = some (.items lb kb) ∧
      ka ≠ .other ∧ kb ≠ .other ∧
      args[a]? = some (.loc (.arg a)) ∧ args[b]? = some (.loc (.arg b)) ∧ it.upTo = none ∧ (it.count = true → a = b ∧ it.anyOrder = false) := by
  unfold Items.params at h
  split at h
  · cases h
  rename_i hall
  simp only [not_or, Bool.not_eq_true, Option.isSome_eq_false_iff, Option.isNone_iff_eq_none, not_and] at hall
  split at h
  · rename_i h1 h2
    split at h
    · rename_i h3 h4
      split at h
      · rename_i h5; cases h; exact ⟨_, _, _, _, _, _, h1, h2, h3, h4, h5.1, h5.2.1, h5.2.2.1, h5.2.2.2.1, hall.1, fun hc => ⟨h5.2.2.2.2 hc, hall.2 hc⟩⟩
      · cases h
    · cases h
  · cases h

theorem zip_all_fst {α β : Type} (f : α → Bool) : ∀ (xs : List α) (ys : List β), xs.length = ys.length →
    ((xs.zip ys).all fun e => f e.1) = xs.all f
  | [], _, _ => rfl
  | x :: xs, [], h => by simp at h
  | x :: xs, y :: ys, h => by
    simp only [List.zip_cons_cons, List.all_cons, zip_all_fst f xs ys (by simpa using h)]

theorem zip_self_all {α : Type} (f : α → α → Bool) : ∀ xs : List α, ((xs.zip xs).all fun e => f e.1 e.2) = xs.all fun x => f x x
  | [] => rfl
  | x :: xs => by simp only [List.zip_cons_cons, List.all_cons, zip_self_all f xs]

theorem all_congr {α : Type} {f g : α → Bool} : ∀ (xs : List α), (∀ x ∈ xs, f x = g x) → xs.all f = xs.all g
  | [], _ => rfl
  | x :: xs, h => by
    simp only [List.all_cons, h x (List.mem_cons_self ..), all_congr xs fun y hy => h y (List.mem_cons_of_mem _ hy)]

/-- What two parameters are at the places a comparison reads. -/
theorem items_places {it : Items} {args : List SVal} {a b : Nat} (hp : it.params E.params args = some (a, b)) (r : Option Value) (H : List Obj) :
    it.left.at E.image ⟨args.map (SVal.den E), E.world.heap, H, r, E.world.texts⟩ = some (.ref (E.loc (.arg a))) ∧
      it.right.at E.image ⟨args.map (SVal.den E), E.world.heap, H, r, E.world.texts⟩ = some (.ref (E.loc (.arg b))) := by
  obtain ⟨o, o', la, lb, ka, kb, h1, h2, h3, h4, _, _, h5, h6, _, _⟩ := params_spec hp
  constructor
  · simp only [h1, Place.at, List.getElem?_map, h5, Option.map_some, deref, SVal.den]
  · simp only [h2, Place.at, List.getElem?_map, h6, Option.map_some, deref, SVal.den]

/-- A comparison is true or false, or a number, or has no value. -/
theorem items_ty (i : Image) (v : View) (it : Items) : (it.read i v).ty ≠ .int64 := by
  unfold Items.read
  cases it.count <;> (repeat' split) <;> simp [missing] <;> (repeat' split) <;> simp [missing, Val.ty]

/-- How many entries are the same as themselves: the number of entries that meet a condition. -/
def Env.tallied (E : Env) (it : Items) (a : Nat) : Nat := (E.items (E.loc (.arg a))).countP fun x => E.entries it x x

/-- What the comparison says on the start. -/
def Env.reads (E : Env) (it : Items) (a b : Nat) : Val :=
  if it.count then if E.loc (.arg a) = none then missing .int32 else .int32 (.ofNat 32 (E.tallied it a)) else .bool (E.compares it a b)

theorem countP_zip_self {α : Type} (f : α × α → Bool) : ∀ xs : List α, (xs.zip xs).countP f = xs.countP fun x => f (x, x)
  | [] => rfl
  | x :: xs => by simp only [List.zip_cons_cons, List.countP_cons, countP_zip_self f xs]

/-- The comparison of the rule is the comparison on the start, in every later heap without changes. -/
theorem items_read (hE : E.world.Ok E.image) (hA : ArgsOk E.image E.world.heap E.params E.args) {w : SWorld} {W : World} (hr : Rep E w W) (hw : w.writes = []) {it : Items}
    (hplain : it.plain E.image E.params = true) {args : List SVal} {a b : Nat} (hp : it.params E.params args = some (a, b))
    (ha : AllOk E 0 args) (hargs : args.map (SVal.den E) = E.args) {r : Option Value} (hlate : it.late = true → r = E.result) :
    it.read E.image ⟨args.map (SVal.den E), E.world.heap, W.heap, r, E.world.texts⟩ = E.reads it a b := by
  obtain ⟨pa, pb⟩ := items_places hp r W.heap
  obtain ⟨o, o', la, lb, ka, kb, h1, h2, h3, h4, hka, hkb, h5, h6, hup, hcount⟩ := params_spec hp
  have ga := (ha.get h5).2 la ka (by simp only [locItems, h3])
  have gb := (ha.get h6).2 lb kb (by simp only [locItems, h4])
  have later {u v : Value} (hu : E.Known u) (hv : E.Known v) := entries_later hE hr hw hA hplain hu hv hlate
  rw [← hargs] at later
  unfold Items.read Env.reads Items.cut
  rw [pa, pb, hup]
  cases hc : it.count with
  | true =>
    obtain ⟨rfl, _⟩ := hcount hc
    simp only [ite_true]
    cases hx : E.loc (.arg a) with
    | none => simp
    | some x =>
      obtain ⟨xs, hxs⟩ := ga x hx
      have gx (q : Bool) : (if q = true then E.world.heap else W.heap)[x]? = some (.items la ka xs) := by
        cases q
        · exact hr.arrays x _ _ _ hxs
        · exact hxs
      have kx : ∀ v ∈ xs, E.Known v := fun v hv => known_of_kind ((hE.arrays x _ _ xs hxs).2 v hv) hka
      simp only [gx, reduceCtorEq, ite_false, countP_zip_self, Env.tallied, hx, items_eq rfl hxs]
      congr 2
      exact List.countP_congr fun v hv => by rw [later (kx v hv) (kx v hv)]
  | false =>
    simp only [Bool.false_eq_true, ite_false]
    unfold Env.compares
    cases hx : E.loc (.arg a) with
    | none => cases hy : E.loc (.arg b) <;> rfl
    | some x => cases hy : E.loc (.arg b) with
      | none => rfl
      | some y =>
        obtain ⟨xs, hxs⟩ := ga x hx
        obtain ⟨ys, hys⟩ := gb y hy
        have gx (q : Bool) : (if q = true then E.world.heap else W.heap)[x]? = some (.items la ka xs) := by
          cases q
          · exact hr.arrays x _ _ _ hxs
          · exact hxs
        have gy (q : Bool) : (if q = true then E.world.heap else W.heap)[y]? = some (.items lb kb ys) := by
          cases q
          · exact hr.arrays y _ _ _ hys
          · exact hys
        have kx : ∀ v ∈ xs, E.Known v := fun v hv => known_of_kind ((hE.arrays x _ _ xs hxs).2 v hv) hka
        have ky : ∀ v ∈ ys, E.Known v := fun v hv => known_of_kind ((hE.arrays y _ _ ys hys).2 v hv) hkb
        simp only [gx, gy, items_eq rfl hxs, items_eq rfl hys]
        by_cases hl : xs.length = ys.length
        · congr 1
          rw [show (xs.length == ys.length) = true by simp [hl], Bool.true_and, Bool.true_and]
          unfold Env.matched
          split
          · rw [zip_all_fst (fun v => xs.countP (E.entries it · v) == ys.countP (E.entries it · v)) xs ys hl]
            refine all_congr xs fun v hv => ?_
            rw [List.countP_congr (l := xs) (q := (E.entries it · v)) (fun u hu => by rw [later (kx u hu) (kx v hv)]),
              List.countP_congr (l := ys) (q := (E.entries it · v)) (fun u hu => by rw [later (ky u hu) (kx v hv)])]
          · refine all_congr _ fun e he => ?_
            have := List.of_mem_zip he
            exact later (kx _ this.1) (ky _ this.2)
        · rw [show (xs.length == ys.length) = false by simp [hl], Bool.false_and, Bool.false_and]

section
variable {p : Program} (hi : p.image = E.image) (hE : E.world.Ok E.image)

theorem EnvRep.append {xs ys : List (Ty × Option (Term × Term))} {vs us : List Val} (h : EnvRep E xs vs) (h' : EnvRep E ys us) :
    EnvRep E (xs ++ ys) (vs ++ us) := by
  induction h with
  | nil => exact h'
  | cons h _ ih => exact .cons h ih

/-- What is used of the comparisons of a rule. -/
structure PairsOk (E : Env) (args : List SVal) (r : Option Value) (ps : List Pair) : Prop where
  params : ∀ q ∈ ps, q.items.params E.params args = some (q.left, q.right)
  plain : ∀ q ∈ ps, q.items.plain E.image E.params = true
  late : ∀ q ∈ ps, q.items.late = true → r = E.result

theorem pairsOf_spec {i : Image} {ks : List Kind} {args : List SVal} : ∀ {its : List Items} {ps : List Pair}, pairsOf i ks args its = some ps →
    ps.map (·.items) = its ∧ (∀ q ∈ ps, q.items.params ks args = some (q.left, q.right) ∧ q.items.plain i ks = true ∧ (q.items.anyOrder = true → q.items.own = true)) ∧
      ∀ q ∈ ps, q.items.anyOrder = true → ps.find? (·.items.anyOrder) = some q
  | [], _, h => by cases h; exact ⟨rfl, (by intro _ h; cases h), (by intro _ h; cases h)⟩
  | it :: its, ps, h => by
    simp only [pairsOf] at h
    split at h
    case h_2 => cases h
    rename_i a b ps' hp hps
    split at h
    case isFalse => cases h
    rename_i hc
    cases h
    obtain ⟨h1, h2, h3⟩ := pairsOf_spec hps
    refine ⟨by simp [h1], fun q hq => ?_, fun q hq ho => ?_⟩
    · rcases List.mem_cons.mp hq with rfl | hq
      · exact ⟨hp, hc.1, fun h => (hc.2 h).1⟩
      · exact h2 q hq
    · rcases List.mem_cons.mp hq with rfl | hq
      · simp only at ho; simp [ho]
      · have : it.anyOrder = false := by
          cases hi : it.anyOrder with
          | false => rfl
          | true => have := List.all_eq_true.mp (hc.2 hi).2 q hq; rw [ho] at this; cases this
        simp only [List.find?_cons, this]; exact h3 q hq ho

/-- The pairs from position `n` on, each with what `Term.same` says about it. -/
def Env.Sames (E : Env) (n : Nat) (ps : List Pair) : Prop := ∀ (m : Nat) (q : Pair), ps[m]? = some q → E.same (n + m) = E.compares q.items q.left q.right

theorem Env.Sames.head {n : Nat} {q : Pair} {qs : List Pair} (h : E.Sames n (q :: qs)) : E.same n = E.compares q.items q.left q.right := h 0 q rfl
theorem Env.Sames.tail {n : Nat} {q : Pair} {qs : List Pair} (h : E.Sames n (q :: qs)) : E.Sames (n + 1) qs := fun m q' hq => by
  have := h (m + 1) q' (by simpa using hq); rwa [show n + (m + 1) = n + 1 + m by omega] at this

/-- The numbers of the pairs from position `n` on, each compared with itself. -/
def Env.Totals (E : Env) (n : Nat) (ps : List Pair) : Prop := ∀ (m : Nat) (q : Pair), ps[m]? = some q → E.total (n + m) = E.tallied q.items q.left

theorem Env.Totals.tail {n : Nat} {q : Pair} {qs : List Pair} (h : E.Totals n (q :: qs)) : E.Totals (n + 1) qs := fun m q' hq => by
  have := h (m + 1) q' (by simpa using hq); rwa [show n + (m + 1) = n + 1 + m by omega] at this

/-- Where an array or a list is compared with itself, the comparison is true if all of its entries count. -/
theorem compares_self {it : Items} {a : Nat} (ho : it.anyOrder = false) : E.compares it a a = true ↔ E.tallied it a = (E.items (E.loc (.arg a))).length := by
  unfold Env.compares Env.tallied
  cases hx : E.loc (.arg a) with
  | none => simp [Env.items]
  | some x =>
    simp only [beq_self_eq_true, Bool.true_and, Env.matched, ho, Bool.false_eq_true, ite_false]
    rw [List.countP_eq_length, List.all_eq_true]
    constructor
    · intro h y hy
      obtain ⟨i, hi⟩ := List.mem_iff_getElem?.mp hy
      exact h (y, y) (List.mem_iff_getElem?.mpr ⟨i, List.getElem?_zip_eq_some.mpr ⟨hi, hi⟩⟩)
    · intro h e he
      obtain ⟨i, hi⟩ := List.mem_iff_getElem?.mp he
      obtain ⟨h1, h2⟩ := List.getElem?_zip_eq_some.mp hi
      rw [h1] at h2; cases e; simp only [Option.some.injEq] at h2; subst h2
      exact h _ (List.mem_of_getElem? h1)

theorem totalKnowns_hold {all : Bool} : ∀ {ps : List Pair} {n : Nat}, E.Sames n ps → E.Totals n ps → (∀ q ∈ ps, E.prop (lengthTerm (.arg q.left))) → ∀ t ∈ totalKnowns all n ps, E.prop t
  | [], _, _, _, _, _, h => by cases h
  | q :: qs, n, hs, ht, hl, t, h => by
    have rest := totalKnowns_hold (all := all) hs.tail ht.tail fun q hq => hl q (List.mem_cons_of_mem _ hq)
    simp only [totalKnowns] at h
    split at h
    case isFalse => exact rest t h
    rename_i hc
    rcases List.mem_cons.mp h with rfl | h
    case inr => exact rest t h
    have ht : E.total n = E.tallied q.items q.left := ht 0 q rfl
    have hle : E.tallied q.items q.left ≤ (E.items (E.loc (.arg q.left))).length := List.countP_le_length
    have hself := compares_self (E := E) (a := q.left) hc.2.1
    have hsame := hs.head
    rw [← hc.1] at hsame
    refine ⟨hl q (List.mem_cons_self ..), ?_⟩
    have hz : E.int (.lit 0) = 0 := by simp only [Env.int]
    have hi : E.int (.total n) = E.tallied q.items q.left := by simp only [Env.int, ht]
    have hn : E.int (.len (.arg q.left)) = (E.items (E.loc (.arg q.left))).length := by simp only [Env.int]
    simp only [Env.prop, prop_same, hz, hi, hn, hsame]
    cases hcmp : E.compares q.items q.left q.left with
    | true => have := hself.mp hcmp; refine ⟨⟨by omega, by omega⟩, .inr (by omega), .inl rfl⟩
    | false =>
      have : E.tallied q.items q.left ≠ (E.items (E.loc (.arg q.left))).length := fun h => by rw [hself.mpr h] at hcmp; cases hcmp
      refine ⟨⟨by omega, by omega⟩, .inl rfl, .inr (by omega)⟩

/-- The comparisons from position `n` on have the values the contract uses, and each about a parameter names it. -/
def Env.Values (E : Env) (v : View) (args : List SVal) (returned : Bool) (n : Nat) (its : List Items) : Prop :=
  ∀ (m : Nat) (it : Items), its[m]? = some it → (it.late = false ∨ returned = true → ObsRep E (it.value (n + m)) (it.read E.image v) ∧ (it.count = false → it.read E.image v = .bool (E.same (n + m)))) ∧
    ∀ a o, it.left = ⟨.arg a, [], o⟩ → args[a]? = some (.loc (.arg a))

theorem Env.Values.tail {v : View} {args : List SVal} {b : Bool} {n : Nat} {its its' : List Items} (h : E.Values v args b n (its ++ its')) : E.Values v args b (n + its.length) its' :=
  fun m it hm => by
    have := h (its.length + m) it (by rw [List.getElem?_append_right (by omega)]; simpa using hm)
    rwa [← Nat.add_assoc] at this

/-- What `Items.value` says of a pair is what the comparison says on the start. -/
theorem value_rep {n : Nat} {q : Pair} (ht : E.total n = E.tallied q.items q.left) (hs : E.same n = E.compares q.items q.left q.right) (hroot : q.items.left.root = .arg q.left)
    (hl : (E.items (E.loc (.arg q.left))).length ≤ 0x7FFFFFC7) : ObsRep E (q.items.value n) (E.reads q.items q.left q.right) := by
  unfold Items.value Env.reads
  split
  · rw [hroot]
    have hle : E.tallied q.items q.left ≤ (E.items (E.loc (.arg q.left))).length := List.countP_le_length
    have hi : E.int (.total n) = E.tallied q.items q.left := by simp only [Env.int, ht]
    refine ⟨fun hd => ?_, fun hd => ?_⟩
    · simp only [Env.prop, isNull_iff] at hd
      rw [ite_eq_right hd]
      exact ⟨_, rfl, by rw [hi, BitVec.toInt_eq_toNat_of_lt] <;> simp only [BitVec.toNat_ofNat] <;> omega⟩
    · simp only [Env.prop, isNull_iff, Classical.not_not] at hd
      rw [ite_eq_left hd]; simp [missing]
  · exact .sure ⟨_, rfl, by rw [prop_same.1, hs]⟩

theorem values_hold (hE : E.world.Ok E.image) (hA : ArgsOk E.image E.world.heap E.params E.args) {args : List SVal} (hok : AllOk E 0 args) (hden : args.map (SVal.den E) = E.args)
    {w : SWorld} {W : World} (hr : Rep E w W) (hw : w.writes = []) {ps : List Pair} {r : Option Value} {returned : Bool} (hs : E.Sames 0 ps) (ht : E.Totals 0 ps)
    (hl : ∀ q ∈ ps, (E.items (E.loc (.arg q.left))).length ≤ 0x7FFFFFC7)
    (hpar : ∀ q ∈ ps, q.items.params E.params args = some (q.left, q.right)) (hplain : ∀ q ∈ ps, q.items.plain E.image E.params = true)
    (hlate : returned = true → ∀ q ∈ ps, q.items.late = true → r = E.result) :
    E.Values ⟨args.map (SVal.den E), E.world.heap, W.heap, r, E.world.texts⟩ args returned 0 (ps.map (·.items)) := fun m it hm => by
  rw [List.getElem?_map] at hm
  obtain ⟨q, hq, rfl⟩ := Option.map_eq_some_iff.mp hm
  have hmem := List.mem_of_getElem? hq
  obtain ⟨_, _, _, _, _, _, h1, _, _, _, _, _, h5, _, _, _⟩ := params_spec (hpar q hmem)
  refine ⟨fun hl' => ?_, fun a o ha => ?_⟩
  · rw [items_read hE hA hr hw (hplain q hmem) (hpar q hmem) hok hden fun h => by
      rcases hl' with hl' | hl'
      · rw [hl'] at h; cases h
      · exact hlate hl' q hmem h]
    refine ⟨value_rep (ht m q hq) (hs m q hq) (by rw [h1]) (hl q hmem), fun hc => ?_⟩
    unfold Env.reads
    rw [hc, hs m q hq]; rfl
  · rw [h1] at ha; cases ha; exact h5

theorem atResult_spec {it : Items} (h : it.atResult = true) :
    it.left = ⟨.result, [], false⟩ ∧ it.right = ⟨.result, [], false⟩ ∧ it.anyOrder = false ∧ it.upTo = none ∧ it.count = false := by
  simp only [Items.atResult, Bool.and_eq_true, decide_eq_true_eq, Bool.not_eq_true', Option.isNone_iff_eq_none] at h
  exact ⟨h.1.1.1.1, h.1.1.1.2, h.1.1.2, h.1.2, h.2⟩

/-- If the call returns parameter `a`, the condition for the entries of the result is the one for those of the parameter. -/
theorem about_read {it : Items} (h : it.atResult = true) {a : Nat} {i : Image} {v : View} (hv : v.args[a]? = v.result) : (it.about a).read i v = it.read i v := by
  obtain ⟨h1, h2, _, _, _⟩ := atResult_spec h
  have e1 : (it.about a).left.at i v = it.left.at i v := by rw [h1]; simp only [Items.about, Place.at, hv]; rfl
  have e2 : (it.about a).right.at i v = it.right.at i v := by rw [h2]; simp only [Items.about, Place.at, hv]; rfl
  have o1 : (it.about a).left.old = it.left.old := by rw [h1]; rfl
  have o2 : (it.about a).right.old = it.right.old := by rw [h2]; rfl
  unfold Items.read
  rw [e1, e2, o1, o2]; rfl

theorem startEntries_rep {origins : List Nat} {v : View} {args : List SVal} : ∀ {its : List Items} {n : Nat}, E.Values v args false n (compared origins its) →
    EnvRep E (startEntries origins n its) (its.map (·.read E.image v))
  | [], _, _ => .nil
  | it :: its, n, h => by
    simp only [startEntries]
    simp only [compared] at h
    split
    · rename_i ha
      rw [ite_eq_left ha] at h
      refine .cons (items_ty _ _ _) (startEntries_rep (args := args) ?_)
      have := h.tail; rwa [List.length_map] at this
    · rename_i ha
      rw [ite_eq_right ha] at h
      obtain ⟨h1, _⟩ := h 0 it rfl
      refine .cons ?_ (startEntries_rep (Env.Values.tail (its := [it]) h))
      show ObsRep E _ (it.read E.image v)
      split
      · exact items_ty _ _ _
      · rename_i hl
        exact (h1 (.inl (by simpa using hl))).1

include hi hE in
theorem eachVC_sound {args : List SVal} {r : Option SVal} {it : Items} {W : World} (hok : ∀ n, AllOk E n args) :
    ∀ {vs : List SVal} {t : Term} {w : SWorld} {k : Term → SWorld → VC}, Rep E w W → AllOk E w.news.length vs → OptOk E w.news.length r → (eachVC E.params p args r it vs t w k).holds E →
      ∃ t' w', w.Same w' ∧ Rep E w' W ∧ (k t' w').holds E ∧ (E.prop t' ↔ E.prop t ∧
        ∀ v ∈ vs, it.entries E.image ⟨args.map (SVal.den E), E.world.heap, W.heap, r.map (SVal.den E), E.world.texts⟩ (v.den E) (v.den E) = true)
  | [], t, w, _, hr, _, _, h => ⟨t, w, .refl w, hr, h, by simp⟩
  | v :: vs, t, w, k, hr, hv, hro, h => by
    obtain ⟨u, w1, hs1, hr1, h, hu⟩ := sameVC_sound hi hE hr (AllOk.cons hv.head (AllOk.cons hv.head (hok _))) hro h
    obtain ⟨t', w', hs2, hr2, h, ht⟩ := eachVC_sound hok hr1 (by rw [hs1.news]; exact hv.tail) (by rw [hs1.news]; exact hro) h
    refine ⟨t', w', hs1.trans hs2, hr2, h, ?_⟩
    rw [ht, prop_mkAnd, hu]
    simp only [List.mem_cons, forall_eq_or_imp, and_assoc]

include hi in
theorem emptyVC_sound {args : List SVal} {l : Loc} {it : Items} {w : SWorld} {W : World} {k : Ty × Option (Term × Term) → SWorld → VC}
    (hat : it.atResult = true) (hr : Rep E w W) (hl : E.Knows l) (h : (emptyVC E.params p l w k).holds E) :
    ∃ t, (k t w).holds E ∧ ObsRep E t (it.read E.image ⟨args.map (SVal.den E), E.world.heap, W.heap, some (.ref (E.loc l)), E.world.texts⟩) := by
  obtain ⟨h1, h2, ho, hup, hc⟩ := atResult_spec hat
  unfold emptyVC at h
  rw [hi] at h
  split at h
  · rename_i e he
    obtain ⟨b, kd⟩ := e
    refine ⟨_, h.2 h.1, .sure ⟨true, ?_, by simp [Env.prop]⟩⟩
    have hlen := h.1
    unfold Items.read Items.cut
    rw [h1, h2, hc, hup, ho]
    cases hq : E.loc l with
    | none => rfl
    | some a =>
      obtain ⟨xs, hxs⟩ := hl.2 b kd he a hq
      have hnil : xs = [] := by
        simp only [Env.prop] at hlen; simp only [Env.int, items_eq hq hxs] at hlen
        exact List.eq_nil_of_length_eq_zero (by omega)
      subst hnil
      simp only [Place.at, deref, hr.arrays a b kd _ hxs, Bool.false_eq_true, ite_false]; rfl
  · exact ⟨_, h, items_ty _ _ _⟩

include hi hE in
theorem gatheredVC_sound (hA : ArgsOk E.image E.world.heap E.params E.args) {ps : List Pair} (hsames : E.Sames 0 ps) {args : List SVal} (hok : ∀ n, AllOk E n args) (hden : args.map (SVal.den E) = E.args)
    (hps : ∀ q ∈ ps, q.items.params E.params args = some (q.left, q.right)) {m : Nat} {it : Items} {l : Bool} {elem : Kind} {s : Scan} {gives : SVal} {size : Term} {w : SWorld} {W : World}
    {k : Ty × Option (Term × Term) → SWorld → VC} (hat : it.atResult = true) (hr : Rep E w W) (hw : w.writes = []) (hm : w.news[m]? = some (.gathered l elem s gives size))
    (h : (gatheredVC E.params p (some (.new m)) ps it s gives w k).holds E) :
    ∃ t, (k t w).holds E ∧ ObsRep E t (it.read E.image ⟨args.map (SVal.den E), E.world.heap, W.heap, some (.ref (some (E.world.heap.length + m))), E.world.texts⟩) := by
  obtain ⟨h1, h2, ho, hup, hc⟩ := atResult_spec hat
  have unknown (h : (k (.int64, none) w).holds E) : ∃ t, (k t w).holds E ∧
      ObsRep E t (it.read E.image ⟨args.map (SVal.den E), E.world.heap, W.heap, some (.ref (some (E.world.heap.length + m))), E.world.texts⟩) := ⟨_, h, items_ty _ _ _⟩
  unfold gatheredVC at h
  split at h
  case h_2 => exact unknown h
  rename_i args' _ hstart
  split at h
  case isFalse => exact unknown h
  rename_i hst
  obtain ⟨hall, h⟩ := h
  refine ⟨_, h, .sure ⟨true, ?_, by simp [Env.prop]⟩⟩
  obtain ⟨O, hO, hrep⟩ := hr.news m _ hm
  have hrep : O = .items l elem (E.gathered s gives) := hrep
  subst hrep
  obtain ⟨_, _, hsimple, hfixed, hgives, _, hP⟩ := hr.newsOk _ (List.mem_of_getElem? hm)
  have hmlt : m < w.news.length := (List.getElem?_eq_some_iff.mp hm).1
  have hpairs : ∀ (n : Nat) (q : Pair), ps[n]? = some q → E.same n = E.compares q.items q.left q.right ∧ E.Knows (.arg q.left) ∧ E.Knows (.arg q.right) := by
    intro n q hq
    obtain ⟨_, _, _, _, _, _, _, _, _, _, _, _, hga, hgb, _, _⟩ := params_spec (hps q (List.mem_of_getElem? hq))
    exact ⟨by have := hsames n q hq; rwa [Nat.zero_add] at this, (hok 0).get hga, (hok 0).get hgb⟩
  have one : ∀ i < (E.items (E.loc s.of)).length, E.meets s i = true →
      it.entries E.image ⟨args.map (SVal.den E), E.world.heap, W.heap, some (.ref (some (E.world.heap.length + m))), E.world.texts⟩
        (gives.den (E.at i fun _ => .code 0)) (gives.den (E.at i fun _ => .code 0)) = true := by
    intro i hib hmeets
    let E' := E.at i fun _ => .code 0
    have hl' : E'.loc s.of = E.loc s.of := loc_fixed E i _ hfixed
    have hin : E'.position none < (E'.items (E'.loc s.of)).length := by rw [hl']; exact hib
    have hbody := hall i (fun _ => .code 0) (by
      show E'.int .index < E'.int (.len s.of)
      have h1 : E'.int .index = i := by simp only [Env.int]; rfl
      have h2 : E'.int (.len s.of) = (E.items (E.loc s.of)).length := by simp only [Env.int, hl']; rfl
      rw [h1, h2]; omega)
    obtain ⟨_, hden', hok'⟩ := start_sound (E := E') hA hstart
    have hrep' : Rep E' w.anywhere W := rep_at hst hr i _
    replace hbody := pathVC_sound hrep'.path hbody
    obtain ⟨w2, hs2, hr2, hbody⟩ := knownVC_sound (E := E') hi hE hok' hden' hA hpairs hin hrep' hw hbody
    have hh : E'.prop s.holds := by simpa only [Env.meets, decide_eq_true_eq] using hmeets
    replace hbody := hbody hh
    have hs3 : w2.Same { w2 with path := learn w2.path s.holds true } := ⟨rfl, rfl, rfl, rfl⟩
    have hg : gives.Ok E' w2.news.length := (hP i hib hmeets _).mono (Nat.zero_le _)
    obtain ⟨t, _, _, _, ht, hiff⟩ := sameVC_sound (E := E') (res := some (.new m)) hi hE (hr2.same hs3 (learn_sound hr2.path (by simpa using hh))) (AllOk.cons hg (AllOk.cons hg (hok' _)))
      (by intro u hu; cases hu; show m < w2.news.length; rw [hs2.news]; exact hmlt) hbody
    have := hiff.mp ht
    rw [show args'.map (SVal.den E') = args.map (SVal.den E) from hden'.trans hden.symm] at this
    exact this
  unfold Items.read Items.cut
  simp only [h1, h2, hc, hup, ho, Place.at, deref, Option.map_some, hO, Bool.false_eq_true, ite_false, beq_self_eq_true, Bool.true_and]
  congr 1
  refine (zip_self_all _ _).trans (List.all_eq_true.mpr fun x hx => ?_)
  obtain ⟨i, hi', rfl⟩ := List.mem_map.mp hx
  obtain ⟨hi1, hi2⟩ := List.mem_filter.mp hi'
  exact one i (List.mem_range.mp hi1) hi2

include hi hE in
theorem returnedVC_sound (hA : ArgsOk E.image E.world.heap E.params E.args) {ps : List Pair} (hsames : E.Sames 0 ps) {args : List SVal} {r : Option SVal} {origins : List Nat} {n : Nat} {it : Items} {w : SWorld} {W : World} {k : Ty × Option (Term × Term) → SWorld → VC}
    (hat : it.atResult = true) (hok : ∀ n, AllOk E n args) (hden : args.map (SVal.den E) = E.args) (hps : ∀ q ∈ ps, q.items.params E.params args = some (q.left, q.right)) (hr : Rep E w W) (hw : w.writes = []) (hro : OptOk E w.news.length r)
    (hv : E.Values ⟨args.map (SVal.den E), E.world.heap, W.heap, r.map (SVal.den E), E.world.texts⟩ args true n (origins.map it.about))
    (h : (returnedVC E.params p args r ps origins n it w k).holds E) :
    ∃ t w', w.Same w' ∧ Rep E w' W ∧ (k t w').holds E ∧ ObsRep E t (it.read E.image ⟨args.map (SVal.den E), E.world.heap, W.heap, r.map (SVal.den E), E.world.texts⟩) := by
  obtain ⟨h1, h2, ho, hup, hc⟩ := atResult_spec hat
  have unknown {u : SWorld} (h : (k (.int64, none) u).holds E) (hs : w.Same u) (hr : Rep E u W) : ∃ t w', w.Same w' ∧ Rep E w' W ∧ (k t w').holds E ∧
      ObsRep E t (it.read E.image ⟨args.map (SVal.den E), E.world.heap, W.heap, r.map (SVal.den E), E.world.texts⟩) := ⟨_, u, hs, hr, h, items_ty _ _ _⟩
  unfold returnedVC at h
  split at h
  · refine ⟨_, w, .refl w, hr, h, .sure ⟨true, ?_, by simp [Env.prop]⟩⟩
    unfold Items.read
    rw [h1, h2, hc]; rfl
  · rename_i a
    split at h
    · rename_i m hm
      refine ⟨_, w, .refl w, hr, h, .sure ⟨E.same (n + m), ?_, by rw [prop_same.1]⟩⟩
      obtain ⟨hlt, heq, _⟩ := List.findIdx?_eq_some_iff_getElem.mp hm
      have hget : (origins.map it.about)[m]? = some (it.about a) := by
        rw [List.getElem?_map, List.getElem?_eq_getElem hlt, Option.map_some, eq_of_beq heq]
      obtain ⟨h3, h4⟩ := hv m _ hget
      rw [← (h3 (.inr rfl)).2 hc]
      exact (about_read hat (by simp only [List.getElem?_map, h4 a false rfl, Option.map_some])).symm
    · obtain ⟨t, h, ht⟩ := emptyVC_sound (args := args) hi hat hr (hro _ rfl) h
      exact ⟨t, w, .refl w, hr, h, ht⟩
  · obtain ⟨t, h, ht⟩ := emptyVC_sound (args := args) hi hat hr (hro _ rfl) h
    exact ⟨t, w, .refl w, hr, h, ht⟩
  · rename_i m
    split at h
    · rename_i elem vs hm
      obtain ⟨O, hO, hrep⟩ := hr.news m _ hm
      have hrep : O = .items false elem (vs.map (SVal.den E)) := hrep
      subst hrep
      have hvs : AllOk E w.news.length vs := (hr.newsOk _ (List.mem_of_getElem? hm)).2
      obtain ⟨t, w', hs, hr', h, ht⟩ := eachVC_sound hi hE hok hr hvs hro h
      refine ⟨_, w', hs, hr', h, .sure ⟨vs.all fun v => it.entries E.image ⟨args.map (SVal.den E), E.world.heap, W.heap, some (.ref (some (E.world.heap.length + m))), E.world.texts⟩ (v.den E) (v.den E), ?_, ?_⟩⟩
      · unfold Items.read Items.cut
        simp only [h1, h2, hc, hup, ho, Place.at, deref, Option.map_some, SVal.den, hO, Bool.false_eq_true, ite_false, beq_self_eq_true, Bool.true_and]
        congr 1
        exact (zip_self_all _ _).trans List.all_map
      · rw [ht, List.all_eq_true]
        simp only [Env.prop, true_and]; rfl
    · rename_i hm
      obtain ⟨t, h, ht⟩ := gatheredVC_sound hi hE hA hsames hok hden hps hat hr hw hm h
      exact ⟨t, w, .refl w, hr, h, ht⟩
    · exact unknown h (.refl w) hr
  · exact unknown h (.refl w) hr

include hi hE in
theorem resultEntriesVC_sound (hA : ArgsOk E.image E.world.heap E.params E.args) {ps : List Pair} (hsames : E.Sames 0 ps) {args : List SVal} {r : Option SVal} {origins : List Nat} {W : World}
    (hok : ∀ n, AllOk E n args) (hden : args.map (SVal.den E) = E.args) (hps : ∀ q ∈ ps, q.items.params E.params args = some (q.left, q.right)) :
    ∀ {its : List Items} {n : Nat} {w : SWorld} {k : List (Ty × Option (Term × Term)) → SWorld → VC}, Rep E w W → w.writes = [] → OptOk E w.news.length r →
      E.Values ⟨args.map (SVal.den E), E.world.heap, W.heap, r.map (SVal.den E), E.world.texts⟩ args true n (compared origins its) →
      (resultEntriesVC E.params p args r ps origins n its w k).holds E →
      ∃ ts w', (k ts w').holds E ∧ EnvRep E ts (its.map (·.read E.image ⟨args.map (SVal.den E), E.world.heap, W.heap, r.map (SVal.den E), E.world.texts⟩))
  | [], _, w, _, _, _, _, _, h => ⟨[], w, h, .nil⟩
  | it :: its, n, w, k, hr, hw, hro, hv, h => by
    simp only [resultEntriesVC] at h
    simp only [compared] at hv
    split at h
    · rename_i ha
      rw [ite_eq_left ha] at hv
      obtain ⟨t, w1, hs, hr1, h, ht⟩ := returnedVC_sound hi hE hA hsames ha hok hden hps hr hw hro (fun m it' hm => hv m it' (by
        rw [List.getElem?_append_left (List.getElem?_eq_some_iff.mp hm).1]; exact hm)) h
      obtain ⟨ts, w2, h, hts⟩ := resultEntriesVC_sound hA hsames hok hden hps hr1 (by rw [hs.writes]; exact hw) (by rw [hs.news]; exact hro) (by have := hv.tail; rwa [List.length_map] at this) h
      exact ⟨_, w2, h, .cons ht hts⟩
    · rename_i ha
      rw [ite_eq_right ha] at hv
      obtain ⟨ts, w2, h, hts⟩ := resultEntriesVC_sound hA hsames hok hden hps hr hw hro (Env.Values.tail (its := [it]) hv) h
      refine ⟨_, w2, h, .cons ?_ hts⟩
      show ObsRep E _ (it.read E.image _)
      exact ((hv 0 it rfl).1 (.inr rfl)).1

theorem sameKnowns_hold : ∀ {ps : List Pair} {n : Nat}, E.Sames n ps → ∀ t ∈ sameKnowns n ps, E.prop t
  | [], _, _, _, h => by cases h
  | q :: qs, n, hs, t, h => by
    rcases List.mem_cons.mp h with rfl | h
    · exact sameKnown_holds hs.head
    · exact sameKnowns_hold hs.tail t h

/-- If one position refutes the comparison, the current one does. -/
def Env.Refuted (E : Env) (q : Pair) : Prop :=
  E.compares q.items q.left q.right = false → E.loc (.arg q.left) ≠ none → E.loc (.arg q.right) ≠ none →
    (E.items (E.loc (.arg q.left))).length = (E.items (E.loc (.arg q.right))).length →
    ∃ x y, (E.items (E.loc (.arg q.left)))[E.index]? = some x ∧ (E.items (E.loc (.arg q.right)))[E.index]? = some y ∧ E.entries q.items x y = false

/-- A position refutes the comparison, or none does. -/
theorem refuted_exists (E : Env) {q : Pair} (ho : q.items.anyOrder = false) : ∃ i, ∀ junk, (E.at i junk).Refuted q := by
  by_cases h : ∃ (i : Nat) (x y : Value), (E.items (E.loc (.arg q.left)))[i]? = some x ∧ (E.items (E.loc (.arg q.right)))[i]? = some y ∧ E.entries q.items x y = false
  · obtain ⟨i, x, y, h1, h2, h3⟩ := h
    exact ⟨i, fun _ _ _ _ _ => ⟨x, y, h1, h2, h3⟩⟩
  · refine ⟨0, fun _ hf ha hb hl => ?_⟩
    have := compares_true (E := E) (it := q.items) (a := q.left) (b := q.right) (n := (E.items (E.loc (.arg q.left))).length) (Nat.le_refl _) (by
      intro k x y _ hx hy
      cases he : E.entries q.items x y with
      | true => simp only [Env.matched, ho, Bool.false_eq_true, ite_false, he]
      | false => exact (h ⟨k, x, y, hx, hy, he⟩).elim) ha hb hl
    rw [show E.compares q.items q.left q.right = false from hf] at this; cases this

theorem inBoth_prop {a b : Nat} : E.prop (inBoth a b) ↔ E.index < (E.items (E.loc (.arg a))).length ∧ E.index < (E.items (E.loc (.arg b))).length := by
  simp only [inBoth, Env.prop]; simp only [Env.int]; omega

theorem unrefuted_holds {n : Nat} {q : Pair} (hs : E.same n = E.compares q.items q.left q.right)
    (h : E.loc (.arg q.left) ≠ none → E.loc (.arg q.right) ≠ none → (E.items (E.loc (.arg q.left))).length = (E.items (E.loc (.arg q.right))).length →
      E.compares q.items q.left q.right = true) : E.prop (unrefuted n q.left q.right) := by
  simp only [unrefuted, isNull2, Env.prop, isNull_iff, prop_same.1, hs]
  by_cases ha : E.loc (.arg q.left) = none
  · exact .inl (.inl ha)
  by_cases hb : E.loc (.arg q.right) = none
  · exact .inl (.inr hb)
  by_cases hl : (E.items (E.loc (.arg q.left))).length = (E.items (E.loc (.arg q.right))).length
  · exact .inr (.inr (h ha hb hl))
  · refine .inr (.inl ?_)
    simp only [Env.int]; intro h; exact hl (by exact_mod_cast h)

/-- The entries of a parameter that a comparison is about. -/
theorem pair_knows {args : List SVal} {r : Option Value} {ps : List Pair} (hps : PairsOk E args r ps) (hok : AllOk E 0 args) {q : Pair} (hq : q ∈ ps) :
    E.Knows (.arg q.left) ∧ E.Knows (.arg q.right) ∧ (∃ l k, locItems E.image E.params (.arg q.left) = some (l, k) ∧ k ≠ .other) ∧
      ∃ l k, locItems E.image E.params (.arg q.right) = some (l, k) ∧ k ≠ .other := by
  obtain ⟨_, _, la, lb, ka, kb, _, _, hpa, hpb, hka, hkb, hga, hgb, _, _⟩ := params_spec (hps.params q hq)
  exact ⟨hok.get hga, hok.get hgb, ⟨la, ka, by simp only [locItems, hpa], hka⟩, ⟨lb, kb, by simp only [locItems, hpb], hkb⟩⟩

include hi hE in
/-- What the condition at the current position means. -/
theorem entry_prop (hA : ArgsOk E.image E.world.heap E.params E.args) {args : List SVal} (hok : ∀ n, AllOk E n args) (hden : args.map (SVal.den E) = E.args) {r : Option SVal} {ps : List Pair}
    (hps : PairsOk E args (r.map (SVal.den E)) ps) {q : Pair} (hq : q ∈ ps) {w : SWorld} {W : World} {k : SVal → SVal → Term → SWorld → VC} {at_ : Option Nat} (hr : Rep E w W) (hw : w.writes = [])
    (hro : OptOk E w.news.length r)
    (ha : E.position at_ < (E.items (E.loc (.arg q.left))).length) (hb : E.position at_ < (E.items (E.loc (.arg q.right))).length)
    (h : (entriesVC E.params p args r q.items (.arg q.left) (.arg q.right) w k at_).holds E) :
    ∃ x y t w', (E.items (E.loc (.arg q.left)))[E.position at_]? = some (x.den E) ∧ (E.items (E.loc (.arg q.right)))[E.position at_]? = some (y.den E) ∧
      (E.prop t ↔ E.entries q.items (x.den E) (y.den E) = true) ∧ w.Same w' ∧ Rep E w' W ∧ (k x y t w').holds E := by
  obtain ⟨hka, hkb, ⟨_, _, hta, hoa⟩, ⟨_, _, htb, hob⟩⟩ := pair_knows hps (hok 0) hq
  obtain ⟨x, y, t, w', gx, gy, _, _, ht, h1, h2, h3⟩ := entriesVC_sound hi hE hok hr hro hka hkb ha hb h
  refine ⟨x, y, t, w', gx, gy, ?_, h1, h2, h3⟩
  rw [ht, hden, entries_later hE hr hw hA (hps.plain q hq) (entry_known hE hka hta hoa (List.mem_of_getElem? gx)) (entry_known hE hkb htb hob (List.mem_of_getElem? gy)) (hps.late q hq)]

include hi hE in
theorem instancesVC_sound (hA : ArgsOk E.image E.world.heap E.params E.args) {args : List SVal} (hok : ∀ n, AllOk E n args) (hden : args.map (SVal.den E) = E.args) {r : Option SVal} {W : World}
    {a b wit : Nat} {at_ : Option Nat} (ha : E.position at_ < (E.items (E.loc (.arg a))).length) (hb : E.position at_ < (E.items (E.loc (.arg b))).length) :
    ∀ {ps : List Pair} {n : Nat} {w : SWorld} {k : SWorld → VC}, PairsOk E args (r.map (SVal.den E)) ps → E.Sames n ps → (∀ m q, ps[m]? = some q → n + m = wit → q.items.anyOrder = false → at_ = none ∧ E.Refuted q) →
      Rep E w W → w.writes = [] → OptOk E w.news.length r → (instancesVC E.params p args r a b wit at_ n ps w k).holds E → ∃ w', w.Same w' ∧ Rep E w' W ∧ (k w').holds E
  | [], _, w, _, _, _, _, hr, _, _, h => ⟨w, .refl w, hr, h⟩
  | q :: qs, n, w, k, hps, hs, hwit, hr, hw, hro, h => by
    have hps' : PairsOk E args (r.map (SVal.den E)) qs := ⟨fun q hq => hps.params q (List.mem_cons_of_mem _ hq), fun q hq => hps.plain q (List.mem_cons_of_mem _ hq), fun q hq => hps.late q (List.mem_cons_of_mem _ hq)⟩
    have hwit' : ∀ m q, qs[m]? = some q → n + 1 + m = wit → q.items.anyOrder = false → at_ = none ∧ E.Refuted q := fun m q' hq e => hwit (m + 1) q' (by simpa using hq) (by omega)
    simp only [instancesVC] at h
    split at h
    · rename_i hc
      obtain ⟨rfl, rfl, ho⟩ := hc
      obtain ⟨x, y, t, w1, gx, gy, ht, hs1, hr1, h⟩ := entry_prop hi hE hA hok hden hps (List.mem_cons_self ..) hr hw hro ha hb h
      have hw1 : w1.writes = [] := by rw [hs1.writes]; exact hw
      have hro1 : OptOk E w1.news.length r := by rw [hs1.news]; exact hro
      have hmatch : E.matched q.items (E.items (E.loc (.arg q.left))) (E.items (E.loc (.arg q.right))) (x.den E) (y.den E) = E.entries q.items (x.den E) (y.den E) := by
        simp only [Env.matched, ho, Bool.false_eq_true, ite_false]
      replace h := h (by
        simp only [Env.prop, prop_same.2, hs.head]
        cases he : E.entries q.items (x.den E) (y.den E) with
        | true => exact .inl (ht.mpr he)
        | false => exact .inr (compares_false gx gy (by rw [hmatch, he])))
      have rest (h : (instancesVC E.params p args r q.left q.right wit at_ (n + 1) qs w1 k).holds E) : ∃ w', w.Same w' ∧ Rep E w' W ∧ (k w').holds E := by
        obtain ⟨w', h1, h2, h3⟩ := instancesVC_sound hA hok hden ha hb hps' hs.tail hwit' hr1 hw1 hro1 h
        exact ⟨w', hs1.trans h1, h2, h3⟩
      split at h
      · rename_i hn
        refine rest (h ?_)
        by_cases he : E.entries q.items (x.den E) (y.den E) = true
        · refine .inl (unrefuted_holds hs.head fun hla hlb hl => ?_)
          cases hcmp : E.compares q.items q.left q.right with
          | true => rfl
          | false =>
            obtain ⟨hnone, hrefuted⟩ := hwit 0 q rfl (by omega) ho
            subst hnone
            obtain ⟨x', y', gx', gy', he'⟩ := hrefuted hcmp hla hlb hl
            simp only [Env.position, Option.elim_none] at gx gy
            rw [gx] at gx'; rw [gy] at gy'; cases gx'; cases gy'
            rw [he] at he'; cases he'
        · exact .inr fun h => he (ht.mp h)
      · exact rest h
    · exact instancesVC_sound hA hok hden ha hb hps' hs.tail hwit' hr hw hro h

/-- Every scan from position `n` on has its number and its place. -/
def Env.Scans (E : Env) (n : Nat) (ss : List Scan) : Prop := ∀ (m : Nat) (s : Scan), ss[m]? = some s → s.simple = true → s.of.fixed = true → E.Scanned (n + m) s

theorem foundTerm_iff {n : Nat} : E.prop (foundTerm n) ↔ 0 < E.hits n := by
  have h1 : E.int (.lit 0) = 0 := by simp only [Env.int]
  have h2 : E.int (.number n) = E.hits n := by simp only [Env.int]
  simp only [foundTerm, Env.prop, h1, h2]; omega

include hi hE in
theorem foundVC_sound (hA : ArgsOk E.image E.world.heap E.params E.args) {args : List SVal} (hok : ∀ n, AllOk E n args) (hden : args.map (SVal.den E) = E.args) {r : Option SVal} {W : World}
    {ps : List Pair} (hps : PairsOk E args (r.map (SVal.den E)) ps) (hs : E.Sames 0 ps) :
    ∀ {ss : List Scan} {n : Nat} {w : SWorld} {k : SWorld → VC}, E.Scans n ss → Rep E w W → w.writes = [] → OptOk E w.news.length r →
      (foundVC E.params p args r ps n ss w k).holds E → ∃ w', w.Same w' ∧ Rep E w' W ∧ (k w').holds E
  | [], _, w, _, _, hr, _, _, h => ⟨w, .refl w, hr, h⟩
  | s :: ss, n, w, k, hss, hr, hw, hro, h => by
    have hss' : E.Scans (n + 1) ss := fun m s' hs' => by
      have := hss (m + 1) s' (by simpa using hs'); rwa [show n + (m + 1) = n + 1 + m by omega] at this
    simp only [foundVC] at h
    split at h
    case h_2 => exact foundVC_sound hA hok hden hps hs hss' hr hw hro h
    rename_i a ha
    split at h
    case isFalse => exact foundVC_sound hA hok hden hps hs hss' hr hw hro h
    rename_i hc
    have h0 := foundTerm_iff.mp ((verdict_sound hr.path hc.2).mp rfl)
    have hpl := ((hss 0 s rfl hc.1 (by rw [ha]; rfl)).2 h0).1
    rw [ha] at hpl
    obtain ⟨w1, hs1, hr1, h⟩ := instancesVC_sound (at_ := some n) hi hE hA hok hden hpl hpl hps hs (fun m q hq e => absurd (List.getElem?_eq_some_iff.mp hq).1 (by omega)) hr hw hro h
    obtain ⟨w2, hs2, hr2, h⟩ := foundVC_sound hA hok hden hps hs hss' hr1 (by rw [hs1.writes]; exact hw) (by rw [hs1.news]; exact hro) h
    exact ⟨w2, hs1.trans hs2, hr2, h⟩

include hi hE in
theorem witnessVC_sound (hA : ArgsOk E.image E.world.heap E.params E.args) {args : List SVal} (hok : ∀ n, AllOk E n args) (hden : args.map (SVal.den E) = E.args) {r : Option SVal} {W : World}
    {ps : List Pair} {wit : Option Nat} {w : SWorld} {k : SWorld → VC} (hps : PairsOk E args (r.map (SVal.den E)) ps) (hs : E.Sames 0 ps) (hwit : ∀ n q, wit = some n → ps[n]? = some q → q.items.anyOrder = false → E.Refuted q)
    (hr : Rep E w W) (hw : w.writes = []) (hro : OptOk E w.news.length r) (h : (witnessVC E.params p args r ps wit w k).holds E) : ∃ w', w.Same w' ∧ Rep E w' W ∧ (k w').holds E := by
  unfold witnessVC at h
  split at h
  · exact ⟨w, .refl w, hr, h⟩
  rename_i n
  split at h
  · exact h.elim
  rename_i q hq
  split at h
  · exact h.elim
  rename_i ho
  simp only [Bool.not_eq_true] at ho
  obtain ⟨inside, w1, hs1, hp1, hb, h⟩ := branch_sound hr.path h
  have hr1 := hr.same hs1 hp1
  rw [inBoth_prop] at hb
  have hsame := by have := hs n q hq; rwa [Nat.zero_add] at this
  cases inside
  · refine ⟨w1, hs1, hr1, h (unrefuted_holds hsame fun ha hb' hl => ?_)⟩
    cases hcmp : E.compares q.items q.left q.right with
    | true => rfl
    | false =>
      obtain ⟨_, _, gx, gy, _⟩ := hwit n q rfl hq ho hcmp ha hb' hl
      have := hb.mpr ⟨(List.getElem?_eq_some_iff.mp gx).1, (List.getElem?_eq_some_iff.mp gy).1⟩
      cases this
  · obtain ⟨h1, h2⟩ := hb.mp rfl
    obtain ⟨w', h3', h3, h4⟩ := instancesVC_sound (at_ := none) hi hE hA hok hden h1 h2 hps hs (fun m q' hq' e ho => ⟨rfl, hwit n q' rfl (by rw [← e, Nat.zero_add]; exact hq') ho⟩) hr1
      (by rw [hs1.writes]; exact hw) (by rw [hs1.news]; exact hro) h
    exact ⟨w', hs1.trans h3', h3, h4⟩

include hE in
/-- A list is never longer than an array can be. -/
theorem short {args : List SVal} (hok : ∀ n, AllOk E n args) {it : Items} {a b : Nat} (hpar : it.params E.params args = some (a, b)) :
    (∀ r, E.loc (.arg a) = some r → (E.items (some r)).length ≤ 0x7FFFFFC7) ∧ ∀ r, E.loc (.arg b) = some r → (E.items (some r)).length ≤ 0x7FFFFFC7 := by
  obtain ⟨_, _, la, lb, ka, kb, _, _, hpa, hpb, _, _, hga, hgb, _, _⟩ := params_spec hpar
  have one {n : Nat} {l : Bool} {k : Kind} (hk : E.Knows (.arg n)) (hp : E.params[n]? = some (.items l k)) : ∀ r, E.loc (.arg n) = some r → (E.items (some r)).length ≤ 0x7FFFFFC7 := by
    intro r hq
    obtain ⟨xs, hxs⟩ := hk.2 l k (by simp only [locItems, hp]) r hq
    rw [items_eq rfl hxs]; exact (hE.arrays r l k xs hxs).1
  exact ⟨one ((hok 0).get hga) hpa, one ((hok 0).get hgb) hpb⟩

include hE in
theorem short_length {args : List SVal} (hok : ∀ n, AllOk E n args) {it : Items} {a b : Nat} (hpar : it.params E.params args = some (a, b)) :
    (E.items (E.loc (.arg a))).length ≤ 0x7FFFFFC7 := by
  cases hq : E.loc (.arg a) with
  | none => simp [Env.items]
  | some x => exact (short hE hok hpar).1 x hq

include hi hE in
/-- What the return has to show gives the postcondition. -/
theorem returnVC_sound (hA : ArgsOk E.image E.world.heap E.params E.args) {c : Contract} {args : List SVal} {ps : List Pair} {origins : List Nat} {wit : Option Nat} {scans : List Scan} {r : Option SVal} {w : SWorld} {W : World} (ht : E.Totals 0 ps) (hss : E.Scans 0 scans)
    (hc : ps.map (·.items) = compared origins c.items) (hcp : c.params = E.params) (hps : PairsOk E args (r.map (SVal.den E)) ps) (hs : E.Sames 0 ps) (hwit : ∀ n q, wit = some n → ps[n]? = some q → q.items.anyOrder = false → E.Refuted q)
    (hr : Rep E w W) (hok : ∀ n, AllOk E n args) (hden : args.map (SVal.den E) = E.args) (hro : OptOk E w.news.length r) (h : (returnVC c p ps args origins wit scans r w).holds E) :
    Selvage.Holds (c.read p.image ⟨args.map (SVal.den E), E.world.heap, W.heap, r.map (SVal.den E), E.world.texts⟩) (resultVal c.returns (r.map (SVal.den E))) c.ensures := by
  unfold returnVC at h
  split at h
  case isFalse => exact h.elim
  rename_i hw
  rw [hcp] at h
  obtain ⟨env, w', hs', hr', h, henv⟩ := observeAll_sound hi hE hr (hok _) hro h
  simp only [List.isEmpty_iff] at hw
  obtain ⟨w2, hs2, hr2, h⟩ := witnessVC_sound hi hE hA hok hden hps hs hwit hr' (by rw [hs'.writes]; exact hw) (by rw [hs'.news]; exact hro) h
  obtain ⟨w3, hs3, hr3, h⟩ := foundVC_sound hi hE hA hok hden hps hs hss hr2 (by rw [hs2.writes, hs'.writes]; exact hw) (by rw [hs2.news, hs'.news]; exact hro) h
  have hvalues := values_hold (returned := true) hE hA (hok 0) hden hr hw hs ht (fun q hq => short_length hE hok (hps.params q hq)) hps.params hps.plain fun _ => hps.late
  rw [hc] at hvalues
  obtain ⟨same, _, h, hsame⟩ := resultEntriesVC_sound hi hE hA hs hok hden hps.params hr3 (by rw [hs3.writes, hs2.writes, hs'.writes]; exact hw) (by rw [hs3.news, hs2.news, hs'.news]; exact hro) hvalues h
  split at h
  case h_2 => exact h.elim
  rename_i t hres
  split at h
  case h_2 => exact h.elim
  rename_i d v htr
  have hread : EnvRep E (env ++ same) (c.read p.image ⟨args.map (SVal.den E), E.world.heap, W.heap, r.map (SVal.den E), E.world.texts⟩) := by
    rw [hi]; exact henv.append hsame
  have hm := translate_sound hread (scalar_sound hro hres) c.ensures htr
  have hfin := (prop_mkAnd E _ _).mp h
  obtain ⟨x, hx, b, rfl, hb⟩ := hm.1 hfin.1
  unfold Selvage.Holds
  rw [hx, hb.mpr hfin.2]

theorem lengthTerm_short {n : Nat} (h : ∀ r, E.loc (.arg n) = some r → (E.items (some r)).length ≤ 0x7FFFFFC7) : E.prop (lengthTerm (.arg n)) := by
  have : ((E.items (E.loc (.arg n))).length : Int) ≤ 0x7FFFFFC7 := by
    cases hq : E.loc (.arg n) with
    | none => exact Int.le_of_lt (by show ((0 : Nat) : Int) < _; omega)
    | some r => exact Int.ofNat_le.mpr (h r hq)
  simp only [lengthTerm, Env.prop]; simp only [Env.int]; omega

include hE in
theorem lengthTerms_hold {args : List SVal} (hok : ∀ n, AllOk E n args) : ∀ {ps : List Pair}, (∀ q ∈ ps, q.items.params E.params args = some (q.left, q.right)) →
    ∀ t ∈ lengthTerms ps, E.prop t
  | [], _, _, h => by cases h
  | q :: qs, hpar, t, h => by
    have := short hE hok (hpar q (List.mem_cons_self ..))
    rcases List.mem_cons.mp h with rfl | h
    · exact lengthTerm_short this.1
    rcases List.mem_cons.mp h with rfl | h
    · exact lengthTerm_short this.2
    · exact lengthTerms_hold hok (fun q hq => hpar q (List.mem_cons_of_mem _ hq)) t h

include hi hE in
theorem matchedVC_sound (hA : ArgsOk E.image E.world.heap E.params E.args) {args : List SVal} (hok : ∀ n, AllOk E n args) (hden : args.map (SVal.den E) = E.args)
    {it : Items} {a b : Nat} (hpar : it.params E.params args = some (a, b)) (hplain : it.plain E.image E.params = true) (hlate : it.late = false)
    {w : SWorld} {k : Term → SWorld → VC} (hr : Rep E w E.world) (hw : w.writes = []) (heq : it.anyOrder = true → E.equal = E.entries it)
    (ha : E.index < (E.items (E.loc (.arg a))).length) (hb : E.index < (E.items (E.loc (.arg b))).length)
    (h : (matchedVC E.params p args it a b w k).holds E) :
    ∃ t w' x y, (E.items (E.loc (.arg a)))[E.index]? = some x ∧ (E.items (E.loc (.arg b)))[E.index]? = some y ∧
      (E.prop t ↔ E.matched it (E.items (E.loc (.arg a))) (E.items (E.loc (.arg b))) x y = true) ∧ w.Same w' ∧ Rep E w' E.world ∧ (k t w').holds E := by
  have hps : PairsOk E args none [⟨it, a, b⟩] := ⟨by simpa using hpar, by simpa using hplain, by intro q hq h; rw [List.mem_singleton.mp hq, hlate] at h; cases h⟩
  have ma := short hE hok hpar |>.1
  have mb := short hE hok hpar |>.2
  unfold matchedVC at h
  split at h
  · rename_i horder
    have gx := List.getElem?_eq_getElem ha
    have gy := List.getElem?_eq_getElem hb
    have bound (l : Nat) (m : ∀ r, E.loc (.arg l) = some r → (E.items (some r)).length ≤ 0x7FFFFFC7) : E.prop (countTerm (.arg l) (.arg a)) := by
      have h1 : E.int (.count (.arg l) (.arg a)) = ((E.items (E.loc (.arg l))).countP (E.equal · (((E.items (E.loc (.arg a)))[E.index]?).getD (.code 0))) : Nat) := by
        simp only [Env.int]
      have h2 := List.countP_le_length (p := (E.equal · (((E.items (E.loc (.arg a)))[E.index]?).getD (.code 0)))) (l := E.items (E.loc (.arg l)))
      have h3 : (E.items (E.loc (.arg l))).length ≤ 0x7FFFFFC7 := by
        cases hq : E.loc (.arg l) with
        | none => simp [Env.items]
        | some r => exact m r hq
      have e0 : E.int (.lit 0) = 0 := by simp only [Env.int]
      have e1 : E.int (.lit 0x7FFFFFC7) = 0x7FFFFFC7 := by simp only [Env.int]
      simp only [countTerm, Env.prop, h1, e0, e1]; omega
    refine ⟨_, w, _, _, gx, gy, ?_, .refl w, hr, h (bound a ma) (bound b mb)⟩
    unfold Env.matched
    rw [horder]
    simp only [Env.prop, ite_true, beq_iff_eq, ← heq horder]
    simp only [Env.int, gx, Option.getD_some]
    omega
  · rename_i horder
    obtain ⟨x, y, t, w', gx, gy, ht, h1, h2, h3⟩ := entry_prop (at_ := none) hi hE hA hok hden (r := none) hps (List.mem_singleton.mpr rfl) hr hw (by intro u hu; cases hu) ha hb h
    refine ⟨t, w', _, _, gx, gy, ?_, h1, h2, h3⟩
    unfold Env.matched
    rw [ht]; simp only [horder]; exact Iff.rfl

/-- What `Term.count` speaks about. -/
def Env.Counted (E : Env) (ps : List Pair) : Prop := ∀ q ∈ ps, q.items.anyOrder = true → E.equal = E.entries q.items

include hi hE in
theorem passVC_sound (hA : ArgsOk E.image E.world.heap E.params E.args) {args : List SVal} (hok : ∀ n, AllOk E n args) (hden : args.map (SVal.den E) = E.args)
    {lead : Pair} {inside : Bool} (hin : inside = true ↔ E.prop (inBoth lead.left lead.right)) :
    ∀ {ps : List Pair} {n : Nat} {goal : Term} {w : SWorld} {k : Term → SWorld → VC}, (∀ q ∈ ps, q.items.params E.params args = some (q.left, q.right)) → (∀ q ∈ ps, q.items.plain E.image E.params = true) →
      E.Sames n ps → E.Counted ps → (∀ q ∈ ps, q.items.late = false → E.Before q.items q.left q.right E.index) →
      Rep E w E.world → w.writes = [] → (passVC E.params p args lead inside n ps goal w k).holds E →
      ∃ goal' w', w.Same w' ∧ Rep E w' E.world ∧ (k goal' w').holds E ∧ (E.prop goal' → E.prop goal ∧ ∀ q ∈ ps, q.items.late = false → E.Before q.items q.left q.right (E.index + 1))
  | [], _, goal, w, _, _, _, _, _, _, hr, _, h => ⟨goal, w, .refl w, hr, h, fun hg => ⟨hg, by intro q hq; cases hq⟩⟩
  | q :: qs, n, goal, w, k, hpar, hplain, hs, hc, hbef, hr, hw, h => by
    have rest {goal : Term} {w1 : SWorld} (hs1 : w.Same w1) (hr1 : Rep E w1 E.world) (h : (passVC E.params p args lead inside (n + 1) qs goal w1 k).holds E) :
        ∃ goal' w', w.Same w' ∧ Rep E w' E.world ∧ (k goal' w').holds E ∧ (E.prop goal' → E.prop goal ∧ ∀ q ∈ qs, q.items.late = false → E.Before q.items q.left q.right (E.index + 1)) := by
      obtain ⟨goal', w', h1, h2, h3, h4⟩ := passVC_sound hA hok hden hin (fun q hq => hpar q (List.mem_cons_of_mem _ hq)) (fun q hq => hplain q (List.mem_cons_of_mem _ hq)) hs.tail
        (fun q hq => hc q (List.mem_cons_of_mem _ hq)) (fun q hq => hbef q (List.mem_cons_of_mem _ hq)) hr1 (by rw [hs1.writes]; exact hw) h
      exact ⟨goal', w', hs1.trans h1, h2, h3, h4⟩
    simp only [passVC] at h
    split at h
    · rename_i hl
      obtain ⟨goal', w', h1, h2, h3, h4⟩ := rest (.refl w) hr h
      refine ⟨goal', w', h1, h2, h3, fun hg => ⟨(h4 hg).1, fun q' hq' hl' => ?_⟩⟩
      rcases List.mem_cons.mp hq' with rfl | hq'
      · rw [hl] at hl'; cases hl'
      · exact (h4 hg).2 q' hq' hl'
    rename_i hl
    simp only [Bool.not_eq_true] at hl
    have hb0 := hbef q (List.mem_cons_self ..) hl
    obtain ⟨ins, w1, hs1, hr1, hins, h⟩ : ∃ ins w1, w.Same w1 ∧ Rep E w1 E.world ∧ (ins = true ↔ E.prop (inBoth q.left q.right)) ∧
        VC.holds (if ins = true then matchedVC E.params p args q.items q.left q.right w1 fun t w => .assume (.or t (sameFalse n)) (passVC E.params p args lead inside (n + 1) qs (goal.mkAnd t) w k)
          else .assume (unrefuted n q.left q.right) (passVC E.params p args lead inside (n + 1) qs goal w1 k)) E := by
      split at h
      · rename_i e; exact ⟨inside, w, .refl w, hr, by rw [e.1, e.2]; exact hin, h⟩
      · obtain ⟨b, w1, h1, h2, h3, h4⟩ := branch_sound hr.path h
        exact ⟨b, w1, h1, hr.same h1 h2, h3, h4⟩
    rw [inBoth_prop] at hins
    cases ins
    · have hout : ¬ (E.index < (E.items (E.loc (.arg q.left))).length ∧ E.index < (E.items (E.loc (.arg q.right))).length) := fun h => by have := hins.mpr h; cases this
      obtain ⟨goal', w', h1, h2, h3, h4⟩ := rest hs1 hr1 (h (unrefuted_holds hs.head fun ha hb hl => compares_true (n := E.index) (by omega) hb0 ha hb hl))
      refine ⟨goal', w', h1, h2, h3, fun hg => ⟨(h4 hg).1, fun q' hq' hl' => ?_⟩⟩
      rcases List.mem_cons.mp hq' with rfl | hq'
      · intro j x y hj hx hy
        have := (List.getElem?_eq_some_iff.mp hx).1; have := (List.getElem?_eq_some_iff.mp hy).1
        exact hb0 j x y (by omega) hx hy
      · exact (h4 hg).2 q' hq' hl'
    · obtain ⟨ha, hb⟩ := hins.mp rfl
      simp only [ite_true] at h
      obtain ⟨t, w2, x, y, gx, gy, ht, hs2, hr2, h⟩ := matchedVC_sound hi hE hA hok hden (hpar q (List.mem_cons_self ..)) (hplain q (List.mem_cons_self ..)) hl hr1
        (by rw [hs1.writes]; exact hw) (hc q (List.mem_cons_self ..)) ha hb h
      obtain ⟨goal', w', h1, h2, h3, h4⟩ := rest (hs1.trans hs2) hr2 (h (by
        simp only [Env.prop, prop_same.2, hs.head]
        cases he : E.matched q.items (E.items (E.loc (.arg q.left))) (E.items (E.loc (.arg q.right))) x y with
        | true => exact .inl (ht.mpr he)
        | false => exact .inr (compares_false gx gy he)))
      refine ⟨goal', w', h1, h2, h3, fun hg => ?_⟩
      obtain ⟨h5, h6⟩ := h4 hg
      obtain ⟨hg1, hg2⟩ := (prop_mkAnd E _ _).mp h5
      refine ⟨hg1, fun q' hq' hl' => ?_⟩
      rcases List.mem_cons.mp hq' with rfl | hq'
      · intro j x' y' hj hx hy
        by_cases hki : j < E.index
        · exact hb0 j x' y' hki hx hy
        · obtain rfl : j = E.index := by omega
          rw [gx] at hx; rw [gy] at hy; cases hx; cases hy; exact ht.mp hg2
      · exact h6 q' hq' hl'

end

/-! ## Scans and comparisons (ADR-74) -/

theorem countP_places {α : Type} (f : α → Bool) : ∀ xs : List α, xs.countP f = (List.range xs.length).countP fun i => xs[i]?.any f
  | [] => rfl
  | x :: xs => by
    rw [List.countP_cons, countP_places f xs, List.length_cons, List.range_succ_eq_map, List.countP_cons, List.countP_map]
    congr 1

theorem countP_apart {α : Type} {f g : α → Bool} : ∀ {xs : List α}, (∀ x ∈ xs, ¬ (f x = true ∧ g x = true)) → xs.countP f + xs.countP g ≤ xs.length
  | [], _ => by simp
  | x :: xs, h => by
    have := countP_apart (xs := xs) fun y hy => h y (List.mem_cons_of_mem _ hy)
    have hx := h x (List.mem_cons_self ..)
    simp only [List.countP_cons, List.length_cons]
    cases hf : f x <;> cases hg : g x <;> simp_all <;> omega

theorem countP_cover {α : Type} {f g : α → Bool} : ∀ {xs : List α}, (∀ x ∈ xs, f x = true ∨ g x = true) → xs.length ≤ xs.countP f + xs.countP g
  | [], _ => by simp
  | x :: xs, h => by
    have := countP_cover (xs := xs) fun y hy => h y (List.mem_cons_of_mem _ hy)
    have hx := h x (List.mem_cons_self ..)
    simp only [List.countP_cons, List.length_cons]
    cases hf : f x <;> cases hg : g x <;> simp_all <;> omega

section
variable {p : Program} (hi : p.image = E.image) (hE : E.world.Ok E.image)

include hi hE in
theorem linksVC_sound (hA : ArgsOk E.image E.world.heap E.params E.args) {args : List SVal} (hok : ∀ i junk n, AllOk (E.at i junk) n args) (hden : ∀ i junk, args.map (SVal.den (E.at i junk)) = E.args)
    {r : Compared} (hpar : ∀ q ∈ r.pairs, q.items.params E.params args = some (q.left, q.right)) (hplain : ∀ q ∈ r.pairs, q.items.plain E.image E.params = true)
    (hs : E.Sames 0 r.pairs) (ht : E.Totals 0 r.pairs) (hss : E.Scans 0 r.scans) {w : SWorld} (hr : Rep E w E.world) (hst : w.steady = true) {rest : VC} :
    ∀ {ks : List Link}, (linksVC E.params p args r w ks rest).holds E → rest.holds E
  | [], h => h
  | k :: ks, h => by
    simp only [linksVC] at h
    split at h
    case h_2 => exact h.elim
    rename_i q s hq hsc
    split at h
    case h_2 => exact h.elim
    rename_i a hof
    split at h
    case isFalse => exact h.elim
    rename_i hc
    obtain ⟨rfl, hright, horder, hlate, hsimple⟩ := hc
    obtain ⟨hall, h⟩ := h
    refine linksVC_sound hA hok hden hpar hplain hs ht hss hr hst (h ?_)
    have hm := List.mem_of_getElem? hq
    have hscan := (hss k.scan s hsc hsimple (by rw [hof]; rfl)).1
    rw [Nat.zero_add, hof] at hscan
    have htotal := ht k.pair q hq
    rw [Nat.zero_add, Env.tallied, countP_places] at htotal
    have hw : w.writes = [] := by simp only [SWorld.steady, Bool.and_eq_true, List.isEmpty_iff] at hst; exact hst.1.1
    -- What is asked at a position says what both conditions have to do with each other there.
    have each : ∀ i ∈ List.range (E.items (E.loc (.arg q.left))).length,
        ∃ qi ti : Prop, (E.meets s i = true ↔ qi) ∧ (((E.items (E.loc (.arg q.left)))[i]?.any fun x => E.entries q.items x x) = true ↔ ti) ∧
          (match k.kind with | .sub => ¬ qi ∨ ti | .sup => ¬ ti ∨ qi | .apart => ¬ (qi ∧ ti) | .cover => qi ∨ ti) := by
      intro i hi'
      have hin := List.mem_range.mp hi'
      let E' := E.at i fun _ => .code 0
      have hpairs : ∀ (m : Nat) (q : Pair), r.pairs[m]? = some q → E'.same m = E'.compares q.items q.left q.right ∧ E'.Knows (.arg q.left) ∧ E'.Knows (.arg q.right) := fun m q' hq' => by
        obtain ⟨_, _, _, _, _, _, _, _, _, _, _, _, hga, hgb, _, _⟩ := params_spec (hpar q' (List.mem_of_getElem? hq'))
        exact ⟨by have := hs m q' hq'; rwa [Nat.zero_add] at this, (hok i _ 0).get hga, (hok i _ 0).get hgb⟩
      have hinside : E'.prop (insideTerm (.arg q.left)) := by
        have h1 : E'.int .index = i := by simp only [Env.int]; rfl
        have h2 : E'.int (.len (.arg q.left)) = (E.items (E.loc (.arg q.left))).length := by simp only [Env.int]; rfl
        show E'.int .index < E'.int _
        rw [h1, h2]; omega
      have hrep : Rep E' w.anywhere E.world := rep_at hst hr i _
      obtain ⟨w1, hs1, hr1, hbody⟩ := knownVC_sound (E := E') (at_ := none) (l := .arg q.left) hi hE (hok i _) (hden i _) hA hpairs hin hrep hw (hall i _ hinside)
      have hw1 : w1.writes = [] := hs1.writes.trans hw
      have hone : PairsOk E' args ((none : Option SVal).map (SVal.den E')) [q] :=
        ⟨fun q' h' => by rw [List.mem_singleton.mp h']; exact hpar q hm, fun q' h' => by rw [List.mem_singleton.mp h']; exact hplain q hm,
          fun q' h' hl => by rw [List.mem_singleton.mp h', hlate] at hl; cases hl⟩
      have hbody' : (entriesVC E'.params p args none q.items (.arg q.left) (.arg q.right) w1 fun _ _ t _ => .done (k.asks s.holds t)).holds E' := by rw [hright]; exact hbody
      obtain ⟨x, y, t, _, gx, gy, hent, _, _, hdone⟩ := entry_prop (E := E') (at_ := none) hi hE hA (hok i _) (hden i _) hone (List.mem_singleton.mpr rfl) hr1 hw1 (by intro u hu; cases hu)
        hin (by rw [hright]; exact hin) hbody'
      replace gx : (E.items (E.loc (.arg q.left)))[i]? = some (x.den E') := gx
      replace gy : (E.items (E.loc (.arg q.right)))[i]? = some (y.den E') := gy
      rw [hright] at gy
      have hxy := Option.some.inj (gx.symm.trans gy)
      refine ⟨E'.prop s.holds, E'.prop t, by simp only [Env.meets, decide_eq_true_eq]; exact Iff.rfl, ?_, ?_⟩
      · rw [gx, Option.any_some, hent, ← hxy]; exact Iff.rfl
      · replace hdone : E'.prop (k.asks s.holds t) := hdone
        cases hk : k.kind <;> simpa only [Link.asks, hk, Env.prop] using hdone
    have hn : E.int (.number k.scan) = E.hits k.scan := by simp only [Env.int]
    have hto : E.int (.total k.pair) = E.total k.pair := by simp only [Env.int]
    have hlen : E.int (.len (.arg q.left)) = (E.items (E.loc (.arg q.left))).length := by simp only [Env.int]
    have hadd : E.int (.add (.number k.scan) (.total k.pair)) = (E.hits k.scan + E.total k.pair : Nat) := by simp only [Env.int, Int.natCast_add]
    have hrange := List.length_range (n := (E.items (E.loc (.arg q.left))).length)
    cases hk : k.kind <;> simp only [hk] at each <;> simp only [Link.says, hk, Env.prop, hn, hto, hlen, hadd, hscan, htotal, Int.ofNat_le]
    · refine List.countP_mono_left fun i hi' h => ?_
      obtain ⟨_, _, h1, h2, h3⟩ := each i hi'
      exact h2.mpr (h3.resolve_left fun h' => h' (h1.mp h))
    · refine List.countP_mono_left fun i hi' h => ?_
      obtain ⟨_, _, h1, h2, h3⟩ := each i hi'
      exact h1.mpr (h3.resolve_left fun h' => h' (h2.mp h))
    · refine Nat.le_trans (countP_apart fun i hi' h => ?_) (Nat.le_of_eq hrange)
      obtain ⟨_, _, h1, h2, h3⟩ := each i hi'
      exact h3 ⟨h1.mp h.1, h2.mp h.2⟩
    · refine Nat.le_trans (Nat.le_of_eq hrange.symm) (countP_cover fun i hi' => ?_)
      obtain ⟨_, _, h1, h2, h3⟩ := each i hi'
      exact h3.imp h1.mpr h2.mpr
end

/-- The first position that meets a condition, if there is one. -/
theorem first_place (f : Nat → Bool) (n : Nat) (h : 0 < (List.range n).countP f) :
    (List.range n).findIdx f < n ∧ f ((List.range n).findIdx f) = true ∧ ∀ i < (List.range n).findIdx f, f i = false := by
  obtain ⟨i, hi, hf⟩ := List.countP_pos_iff.mp h
  have hlt : (List.range n).findIdx f < (List.range n).length := List.findIdx_lt_length.mpr ⟨i, hi, hf⟩
  have hat := List.findIdx_getElem (w := hlt)
  rw [List.getElem_range] at hat
  refine ⟨by simpa using hlt, hat, fun j hj => ?_⟩
  have := List.not_of_lt_findIdx hj
  rw [List.getElem_range] at this
  simpa using this

/-! ## The rule -/

/-- The method counts from every start. -/
def Items.Counted (it : Items) (p : Program) (t : Nat) : Prop :=
  ∀ W : World, W.Ok p.image → Counts p W (fun x y => it.entries p.image ⟨[], W.heap, W.heap, none, W.texts⟩ x y) t

/-- A comparison in any order is one of the rule itself. -/
theorem compared_ordered {origins : List Nat} {it : Items} (ho : it.anyOrder = true) : ∀ {its : List Items}, it ∈ compared origins its → it ∈ its
  | [], h => h
  | q :: qs, h => by
    simp only [compared] at h
    split at h
    · rename_i ha
      rcases List.mem_append.mp h with h | h
      · obtain ⟨a, _, rfl⟩ := List.mem_map.mp h
        have : q.anyOrder = true := ho
        rw [(atResult_spec ha).2.2.1] at this; cases this
      · exact List.mem_cons_of_mem _ (compared_ordered ho h)
    · rcases List.mem_cons.mp h with rfl | h
      · exact List.mem_cons_self ..
      · exact List.mem_cons_of_mem _ (compared_ordered ho h)

/-- What the call returns, if it does. -/
theorem result_exists (p : Program) (args : List Value) (W : World) : ∃ res : Option Value, ∀ f n v W',
    Selvage.Program.enter p p.image.entry args = some f → run p n f W = .returned v W' → res = v := by
  by_cases h : ∃ f n v W', Selvage.Program.enter p p.image.entry args = some f ∧ run p n f W = .returned v W'
  · obtain ⟨f, n, v, W', h1, h2⟩ := h
    refine ⟨v, fun f' n' v' W2 h1' h2' => ?_⟩
    rw [h1] at h1'; cases h1'
    have e1 := run_more h2 n'
    have e2 := run_more h2' n
    rw [Nat.add_comm] at e2; rw [e1] at e2; cases e2; rfl
  · exact ⟨none, fun f n v W' h1 h2 => (h ⟨f, n, v, W', h1, h2⟩).elim⟩

theorem loop_sound {c : Contract} {p : Program} (fuel : Nat) (counters : List Nat) (L : Loop)
    (counted : ∀ it ∈ c.items, it.anyOrder = true → ∀ t ∈ counters, it.Counted p t)
    (enter : ∀ E, (enterLoop c p fuel counters L).holds E) (around : L.loops = true → ∀ E, (aroundLoop c p fuel counters L).holds E) : Holds c p := by
  intro args W hW hA hthis hreq
  have h := enter
  unfold enterLoop at h
  split at h
  case h_2 => exact (h { image := p.image, params := [], args := [], world := W }).elim
  rename_i vs known m hstart hm
  split at h
  · exact (h { image := p.image, params := [], args := [], world := W }).elim
  rename_i ps hpairs
  obtain ⟨hitems, hspec, hfind⟩ := pairsOf_spec hpairs
  obtain ⟨res, hres⟩ := result_exists p args W
  -- The start, at any position.
  let R : Option Compared := some ⟨ps, counters, L.choices, L.scans⟩
  let E1 : Env := { image := p.image, params := c.params, args := args, world := W, result := res }
  let E0 : Env := { E1 with
    same := fun n => (ps[n]?).any fun q => E1.compares q.items q.left q.right
    equal := ((ps.find? (·.items.anyOrder)).map fun q => E1.entries q.items).getD fun _ _ => false
    total := fun n => (ps[n]?.map fun q => E1.tallied q.items q.left).getD 0
    hits := fun n => (L.scans[n]?.map fun s => (List.range (E1.items (E1.loc s.of)).length).countP (E1.meets s)).getD 0
    place := fun n => (L.scans[n]?.map fun s => (List.range (E1.items (E1.loc s.of)).length).findIdx (E1.meets s)).getD 0
    rule := R }
  let E : Nat → (Nat → Value) → Env := fun i J => E0.at i J
  have hs (i J) : (E i J).Sames 0 ps := fun n q hq => by
    show (ps[0 + n]?).any _ = _
    rw [Nat.zero_add, hq]; rfl
  have htot (i J) : (E i J).Totals 0 ps := fun n q hq => by
    show (ps[0 + n]?.map _).getD 0 = _
    rw [Nat.zero_add, hq]; rfl
  have hscans (i J) : (E i J).Scans 0 L.scans := fun n s hsc hsimple hfixed => by
    rw [Nat.zero_add]
    have hsp := hsimple
    simp only [Scan.simple, Bool.and_eq_true] at hsp
    have hm : (E i J).meets s = E1.meets s := by
      funext j
      have := (term_placed (E := E1.at j fun _ => .code 0) (E' := (E i J).at j fun _ => .code 0) (q := none) rfl rfl rfl rfl hsp.2).2
      rw [term_placed_none hsp.2] at this
      exact (@decide_eq_decide _ _ (Classical.propDecidable _) (Classical.propDecidable _)).mpr this.symm
    have hl : (E i J).items ((E i J).loc s.of) = E1.items (E1.loc s.of) := by
      have h1 : (E i J).loc s.of = E0.loc s.of := loc_fixed E0 i J hfixed
      have h2 := loc_placed (E := E1) (E' := E0) (q := none) rfl rfl rfl rfl hsp.1
      rw [loc_placed_none hsp.1] at h2
      rw [h1, ← h2]; rfl
    have hh : (E i J).hits n = (List.range (E1.items (E1.loc s.of)).length).countP (E1.meets s) := by
      show (L.scans[n]?.map _).getD 0 = _
      rw [hsc]; rfl
    have hp : (E i J).place n = (List.range (E1.items (E1.loc s.of)).length).findIdx (E1.meets s) := by
      show (L.scans[n]?.map _).getD 0 = _
      rw [hsc]; rfl
    unfold Env.Scanned
    rw [hl, hm, hh, hp]
    exact ⟨rfl, fun h => first_place _ _ h⟩
  have hcounted (i J) : (E i J).Counted ps := fun q hq ho => by
    show ((ps.find? (·.items.anyOrder)).map fun q => E1.entries q.items).getD (fun _ _ => false) = _
    rw [hfind q hq ho]; rfl
  have facts0 (i J) := start_sound (E := E i J) hA hstart
  have hden (i J) : vs.map (SVal.den (E i J)) = args := (facts0 i J).2.1
  have hok (i J) := (facts0 i J).2.2
  have hpar : ∀ q ∈ ps, q.items.params c.params vs = some (q.left, q.right) := fun q hq => (hspec q hq).1
  have hplain : ∀ q ∈ ps, q.items.plain p.image c.params = true := fun q hq => (hspec q hq).2.1
  have hR (i J) : (E i J).RuleOk p := fun r hr => by
    cases hr
    refine ⟨hA, fun n q hq => ?_, fun q hq => ?_, fun n s hsc hsimple hfixed => by have := hscans i J n s hsc hsimple hfixed; rwa [Nat.zero_add] at this⟩
    · have hm := List.mem_of_getElem? hq
      obtain ⟨_, _, _, _, _, _, _, _, _, _, _, _, hga, hgb, _, _⟩ := params_spec (hpar q hm)
      exact ⟨by have := hs i J n q hq; rwa [Nat.zero_add] at this, (hok i J 0).get hga, (hok i J 0).get hgb⟩
    · have hm := List.mem_of_find?_eq_some hq
      have ho : q.items.anyOrder = true := by have := List.find?_some hq; simpa using this
      have heq := hcounted i J q hm ho
      refine ⟨heq, fun t ht => ?_⟩
      have hc := counted q.items (compared_ordered ho (by rw [← hitems]; exact List.mem_map_of_mem hm)) ho t ht W hW
      rw [heq]
      have : (E i J).entries q.items = fun x y => q.items.entries p.image ⟨[], W.heap, W.heap, none, W.texts⟩ x y := by
        funext x y
        exact entries_own ((hspec q hm).2.2 ho) (fun o ho' => (plain_mem (hplain q hm) ho').1) _ _ _ _ x y
      rw [this]; exact hc
  -- What the result of the call says.
  let Q : Option Value → World → Prop := fun v W' => res = v → Selvage.Holds (c.read p.image ⟨args, W.heap, W'.heap, v, W.texts⟩) (resultVal c.returns v) c.ensures
  have post (i J) {wit : Option Nat} {r w' W'} (hwit : ∀ n q, wit = some n → ps[n]? = some q → q.items.anyOrder = false → (E i J).Refuted q) (hr : Rep (E i J) w' W') (hro : OptOk (E i J) w'.news.length r)
      (h : (returnVC c p ps vs L.origins wit L.scans r w').holds (E i J)) : Q (r.map (SVal.den (E i J))) W' := fun he => by
    have := returnVC_sound (E := E i J) rfl hW hA (htot i J) (hscans i J) hitems rfl ⟨hpar, hplain, fun _ _ _ => he.symm⟩ (hs i J) hwit hr (hok i J) (hden i J) hro h
    rw [hden] at this; exact this
  -- The way to the loop, at a position that refutes the chosen comparison, if there is one.
  obtain ⟨i0, hi0⟩ : ∃ i0, ∀ J n q, L.witness = some n → ps[n]? = some q → q.items.anyOrder = false → (E i0 J).Refuted q := by
    cases hwn : L.witness with
    | none => exact ⟨0, by intro _ _ _ h; cases h⟩
    | some n => cases hq : ps[n]? with
      | none => exact ⟨0, by intro _ n' q h hq'; cases h; rw [hq] at hq'; cases hq'⟩
      | some q => cases ho : q.items.anyOrder with
        | true => exact ⟨0, by intro _ n' q' h hq' ho'; cases h; rw [hq] at hq'; cases hq'; rw [ho] at ho'; cases ho'⟩
        | false =>
          obtain ⟨i, hi⟩ := refuted_exists E0 ho
          exact ⟨i, by intro J n' q' h hq' _; cases h; rw [hq] at hq'; cases hq'; exact hi J⟩
  let F := E i0 fun _ => .code 0
  replace h := h F
  replace h := h (facts0 i0 _).1
  have htrue : F.prop (thisTerm m.isStatic vs) := by
    unfold thisTerm
    split
    · split
      · simp [Env.prop]
      · rename_i l rest hs
        simp only [Env.prop, isNull_iff]
        intro hl
        have := hthis (by simp [hm, hs])
        rw [← hden i0 fun _ => .code 0] at this
        exact this (by simp only [List.map_cons, List.head?_cons, SVal.den]; rw [hl])
    · simp [Env.prop]
  replace h := h htrue
  have hp0 : PathOk F (learn [] (thisTerm m.isStatic vs) true) := learn_sound (by intro e he; cases he) (by simpa using htrue)
  obtain ⟨env, w1, hs1, hr1, h, henv⟩ := observeAll_sound (E := F) rfl hW (result := none) (initial_rep hp0 (fun _ h => h)) (hok i0 _ _) (by intro u hu; cases hu) h
  split at h
  case h_2 => exact h.elim
  rename_i d v htr
  have hread : EnvRep F (env ++ startEntries L.origins 0 c.items) (c.read p.image ⟨args, W.heap, W.heap, none, W.texts⟩) := by
    simp only [viewOf] at henv
    have := values_hold (E := F) (returned := false) hW hA (hok i0 _ 0) (hden i0 _) hr1 hs1.writes (r := none) (hs i0 _) (htot i0 _) (fun q hq => short_length (E := F) hW (hok i0 _) (hpar q hq)) hpar hplain (by intro h; cases h)
    rw [hitems] at this
    have := startEntries_rep this
    rw [hden] at henv this
    exact henv.append this
  have hmeans := translate_sound (r := none) hread (by intro ty t h; cases h) c.requires htr
  have hdv : F.prop (d.mkAnd v) := by
    unfold Selvage.Holds at hreq
    by_cases hd : F.prop d
    · obtain ⟨x, hx, b, rfl, hb⟩ := hmeans.1 hd
      rw [hreq] at hx; cases hx
      simp [hd, ← hb]
    · obtain ⟨e, he⟩ := hmeans.2 hd
      rw [hreq] at he; cases he
  replace h := assumeAll_sound (h hdv) (sameKnowns_hold (hs i0 _))
  replace h := assumeAll_sound h (totalKnowns_hold (hs i0 _) (htot i0 _) fun q hq => lengthTerm_short (short (E := F) hW (hok i0 _) (hpar q hq)).1)
  replace h := linksVC_sound (E := F) (r := ⟨ps, counters, L.choices, L.scans⟩) (w := { w1 with path := learn w1.path (d.mkAnd v) true }) rfl hW hA (fun i J n => hok i J n) (fun i J => hden i J) hpar hplain
    (hs i0 _) (htot i0 _) (hscans i0 _) (hr1.same ⟨rfl, rfl, rfl, rfl⟩ (learn_sound hr1.path (by simpa using hdv))) (by simp [SWorld.steady, hs1.writes, hs1.news, hs1.statics]) h
  obtain ⟨f, hf, hfok, h⟩ := enterVC_sound (hok i0 _ w1.news.length) h
  rw [hden] at hf
  have hs2 : w1.Same { w1 with path := learn w1.path (d.mkAnd v) true } := ⟨rfl, rfl, rfl, rfl⟩
  have hr2 := hr1.same hs2 (learn_sound hr1.path (by simpa using hdv))
  suffices hret : Returns p Q (f.den F) W by
    obtain ⟨n, r, W', hrun, hq⟩ := hret
    exact ⟨f.den F, n, r, W', hf, hrun, hq (hres _ _ _ _ hf hrun)⟩
  -- What an arrival means.
  have arrival (i J) {j : Nat} {next goal : Term} {m' : Method} {code : Code} {g : SFrame} {w' : SWorld} {W' : World}
      (hn : (E i J).int next = j) (hr : Rep (E i J) w' W') (hg : g.Ok (E i J) w'.news.length)
      (h : (arriveVC L m' code next none goal g w').holds (E i J)) :
      L.loops = true ∧ W' = W ∧ (E i J).prop goal ∧ (∀ t ∈ L.facts, t.fixed = true ∧ (E i J).prop t) ∧ ∃ J', g.den (E i J) = (SFrame.mk m' code L.args L.locals [] L.head).den (E j J') ∧
        (SFrame.mk m' code L.args L.locals [] L.head).Ok (E j J') 0 := by
    exact arrive_sound (E := E i J) (j := j) hn (by intro _ t h; cases h) hr hg h
  let Before : Nat → Prop := fun i => ∀ q ∈ ps, q.items.late = false → F.Before q.items q.left q.right i
  -- The loop.
  have hloop : L.loops = true → ∀ code, assoc p.codes p.image.entry = some code → ∀ lead, ps[L.lead]? = some lead → ∀ n (g : Frame) (u : World),
      (∃ i J, u = W ∧ g = (SFrame.mk m code L.args L.locals [] L.head).den (E i J) ∧ (SFrame.mk m code L.args L.locals [] L.head).Ok (E i J) 0 ∧
        i < 2147483648 ∧ (i ≤ (F.items (F.loc (.arg lead.left))).length ∧ i ≤ (F.items (F.loc (.arg lead.right))).length) ∧ (∀ t ∈ L.facts, (E i J).prop t) ∧ Before i ∧
          n = (F.items (F.loc (.arg lead.left))).length - i) → Returns p Q g u := by
    intro hl code hcode lead hlead
    refine loop_rule _ ?_
    rintro n g u ⟨i, J, rfl, rfl, hfr, hlt, ⟨hia, hib⟩, hfacts, hbef, rfl⟩
    have h := around hl (E i J)
    unfold aroundLoop at h
    rw [hstart, hm, hcode] at h
    simp only [hpairs, hlead] at h
    have hmax := (short (E := E i J) hW (hok i J) (hpar lead (List.mem_of_getElem? hlead))).1
    have hmax : (F.items (F.loc (.arg lead.left))).length ≤ 0x7FFFFFC7 := by
      cases hq : F.loc (.arg lead.left) with
      | none => simp [Env.items]
      | some r => exact hmax r hq
    replace h := assumeAll_sound (h (facts0 i J).1) hfacts
    replace h := h (by
      simp only [Env.prop]; simp only [Env.int]
      have e1 : (E i J).index = i := rfl
      have e2 : (E i J).items ((E i J).loc (.arg lead.left)) = F.items (F.loc (.arg lead.left)) := rfl
      have e3 : (E i J).items ((E i J).loc (.arg lead.right)) = F.items (F.loc (.arg lead.right)) := rfl
      rw [e1, e2, e3]; omega)
    replace h := assumeAll_sound (assumeAll_sound h (lengthTerms_hold hW (hok i J) hpar)) (sameKnowns_hold (hs i J))
    have hp1 : PathOk (E i J) (learnAll [] L.facts) := learnAll_sound (by intro e he; cases he) hfacts
    obtain ⟨inside, w2, hsame, hpath, hb, h⟩ := branch_sound hp1 h
    have hr3 : Rep (E i J) w2 u := (initial_rep hp1 (fun _ h => h)).same hsame hpath
    obtain ⟨goal, w3, hsame', hr4, h, hstep⟩ := passVC_sound (E := E i J) rfl hW hA (hok i J) (hden i J) hb hpar hplain (hs i J) (hcounted i J) hbef hr3
      (by rw [hsame.writes]) h
    have hfr' : (SFrame.mk m code L.args L.locals [] L.head).Ok (E i J) w3.news.length := by rw [hsame'.news, hsame.news]; exact hfr
    rcases runTo_sound (E := E i J) rfl hW (hR i J) L.head fuel hr4 hfr' h with ⟨n, r, W', hrun, r', w', rfl, hr', hro, hk⟩ | ⟨g, w', W', hreach, hr', hg, hk⟩
    · exact .inl ⟨n, _, W', hrun, post i J (by intro _ _ h; cases h) hr' hro hk⟩
    · right
      obtain ⟨_, rfl, hgoal, hfacts', J', hden', hok'⟩ := arrival i J (j := i + 1) (by simp only [Env.int]; simp [E, Env.at]) hr' hg hk
      obtain ⟨hg0, hnext⟩ := hstep hgoal
      have hin : inside = true := by cases inside <;> simp_all [Env.prop]
      have hlen := inBoth_prop.mp (hb.mp hin)
      replace hlen : i < (F.items (F.loc (.arg lead.left))).length ∧ i < (F.items (F.loc (.arg lead.right))).length := hlen
      refine ⟨_, _, _, ?_, ⟨i + 1, J', rfl, hden', hok', by omega, ⟨by omega, by omega⟩, fun t ht => ?_, hnext, rfl⟩, hreach⟩
      · omega
      · exact (term_fixed (E i J) (i + 1) J' t (hfacts' t ht).1).2.mpr (hfacts' t ht).2
  -- Both parts together.
  have hwit : ∀ n q, L.witness = some n → ps[n]? = some q → q.items.anyOrder = false → F.Refuted q := hi0 _
  rcases runTo_sound (E := F) rfl hW (hR i0 _) L.head fuel hr2 hfok h with ⟨n, r, W', hrun, r', w', rfl, hr', hro, hk⟩ | ⟨g, w', W', hreach, hr', hg, hk⟩
  · exact ⟨n, _, W', hrun, post i0 _ hwit hr' hro hk⟩
  · obtain ⟨hl, rfl, _, hfacts', J', hden', hok'⟩ := arrival i0 _ (j := 0) (by simp [Env.int]) hr' hg hk
    have hfm : f.method = m ∧ assoc p.codes p.image.entry = some f.code := by
      simp only [Selvage.Program.enter] at hf
      split at hf
      · rename_i m' code h1 h2
        split at hf
        · simp only [Option.some.injEq, SFrame.den, Frame.mk.injEq] at hf
          rw [hm] at h1; cases h1
          exact ⟨hf.1.symm, by rw [h2, hf.2.1]⟩
        · cases hf
      · cases hf
    rw [hfm.1] at hden' hok'
    obtain ⟨lead, hlead⟩ : ∃ lead, ps[L.lead]? = some lead := by
      have h := around hl F
      unfold aroundLoop at h
      rw [hstart, hm, hfm.2] at h
      simp only [hpairs] at h
      split at h
      · exact h.elim
      · rename_i q hq; exact ⟨q, hq⟩
    refine .of_reaches hreach (hloop hl _ hfm.2 lead hlead _ _ _ ⟨0, J', rfl, hden', hok', by omega, ⟨Nat.zero_le _, Nat.zero_le _⟩, fun t ht => ?_, fun _ _ _ k _ _ hk => absurd hk (by omega), rfl⟩)
    exact (term_fixed F 0 J' t (hfacts' t ht).1).2.mpr (hfacts' t ht).2

theorem loop_obligation {c : Contract} {body : Image} (p : Program) (fuel : Nat) (counters : List Nat) (L : Loop) (hload : load body = some p)
    (hvalid : p.valid = true)
    (htypes : (body.method body.entry).any (fun m => m.params == c.params && m.returns == c.returns) = true)
    (counted : ∀ it ∈ c.items, it.anyOrder = true → ∀ t ∈ counters, it.Counted p t)
    (enter : ∀ E, (enterLoop c p fuel counters L).holds E) (around : L.loops = true → ∀ E, (aroundLoop c p fuel counters L).holds E) : c.Obligation body :=
  ⟨p, hload, hvalid, htypes, loop_sound fuel counters L counted enter around⟩

end Selvage.Program
