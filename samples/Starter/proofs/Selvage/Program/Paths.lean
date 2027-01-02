import Selvage.Program.Decode

/-!
# Valid code on every path of a program (ADR-08, extended by ADR-05)

The runtime compiles each method as a whole and refuses it if an instruction on some path is invalid. This is the check of
`Selvage.Cil.Paths` for the larger profile: one stack shape for every offset that a path reaches, for every
method of the image, whether a run reaches the method or not.
-/

namespace Selvage.Program

/-- What the runtime distinguishes on the stack. -/
inductive Shape where
  | i32 | i64 | ref | code | size
  /-- A `Nullable<T>`. It is a reference in the model, and code that uses it as one is not valid. -/
  | optional
  /-- The address of a variable about to be set. -/
  | address
  /-- A string where the image describes strings. It is a reference in the model that must not be compared with another one. -/
  | text
  /-- The null a string may be compared with. -/
  | nothing
  /-- A struct of the assembly (ADR-23). It is a reference in the model, and code that uses it as one is not valid. -/
  | value
  /-- The address of a struct in this variable (`Address.slot`), on which its methods run. It can be read, and only its constructor writes
      through it. -/
  | this (slot : Nat)
  /-- A `BigInteger` (ADR-36): only its members compute with it. -/
  | big
  /-- A `decimal` (ADR-48), the same. -/
  | dec
  | single | double
  /-- An array of strings (ADR-29). An entry of it is a string and never a mere reference; the array itself is no object of an unknown type either. -/
  | texts
  /-- What `Enumerable.Reverse` returns (ADR-13). .NET may return the same object twice and the model does not, so only the comparison of two of them takes it. -/
  | reversed
  /-- The address of a variable that builds a text (ADR-40). Only the members of the builder use it, and no kind has this shape: it is not stored, handed on or returned. -/
  | builder
  /-- A new builder of a text on the stack. It can be stored to its variable or dropped. A second one would write to the same memory, so it is not copied. -/
  | built
  deriving DecidableEq, Repr

def Kind.shape : Kind → Option Shape
  | .bool | .int32 => some .i32
  | .int64 => some .i64
  | .num t => some (if t.wide then .i64 else .i32)
  | .ref _ | .items _ _ => some .ref
  -- Nothing reads the builder of a text as a whole, and only `stloc` stores a new one.
  | .other | .builder => none
  | .single => some .single
  | .double => some .double
  | .big => some .big
  | .dec => some .dec

/-- Only the described methods of `Nullable<T>` and `string` themselves (`inside`) look into the object that stands for the value. -/
def Image.shapeOf (i : Image) (inside : Bool) : Kind → Option Shape
  | .ref (some c) => some (if i.structs.contains c then .value else if inside then .ref else if i.optionals.contains c then .optional else if i.text = some c then .text else .ref)
  | .items false (.ref (some c)) => some (if i.text = some c then .texts else .ref)
  | k => k.shape

/-- Whether a value goes where a type is asked for. Null is a string as well, and an array of strings. -/
def fits (want : Option Shape) (v : Shape) : Bool := want == some v || (want == some .text || want == some .texts) && v == .ref

/-- Where a program hands arrays of strings on (`follow`), such an array is also an object nothing is known about. -/
def fitsHanded (want : Option Shape) (v : Shape) : Bool := fits want v || want == some .ref && v == .texts

/-- For a method outside the assembly, which the model does not run or which has no use for a string, a string is an object, and so is an array of strings. -/
def fitsOutside (want : Option Shape) (v : Shape) : Bool := fits want v || want == some .ref && (v == .text || v == .texts)

/-- Takes the arguments of a call from the stack; the last parameter lies on top. -/
def takeKinds (fits : Option Shape → Shape → Bool) (shape : Kind → Option Shape) (params : List Kind) (stack : List Shape) : Option (List Shape) :=
  go params.reverse stack
where
  go : List Kind → List Shape → Option (List Shape)
    | [], s => some s
    | k :: ks, v :: s => if fits (shape k) v then go ks s else none
    | _ :: _, [] => none

/-- A delegate may take or give an object where its method takes or gives a string, so no string goes through one. An array of strings does where the program
    hands them on. -/
def noText (handed : Bool) (shape : Kind → Option Shape) (kinds : List Kind) : Bool := kinds.all fun k => shape k != some .text && (handed || shape k != some .texts)

def afterCall (fits : Option Shape → Shape → Bool) (shape : Kind → Option Shape) (params : List Kind) (returns : Option Kind) (next : Nat) (stack : List Shape) : Option (List (Nat × List Shape)) :=
  match takeKinds fits shape params stack, returns with
  | some rest, none => some [(next, rest)]
  | some rest, some k => (shape k).map fun s => [(next, s :: rest)]
  | none, _ => none

/-- Whether `this` is the address of a struct in the method. -/
def Image.onStruct (i : Image) (m : Method) : Bool := !m.isStatic && i.structs.contains m.owner

/-- Whether an object whose field has this owner is a struct. -/
def Image.holds (i : Image) (f : Field) (v : Shape) : Bool :=
  match v with
  | .value | .this _ => i.structs.contains f.owner
  | .ref => !i.structs.contains f.owner
  | _ => false

/-- The instruction on this stack. With `handed` an array of strings may go on as a mere object, for example as `IReadOnlyList<string>`. Any object may then be one,
    so `ldelem.ref` reads only from what is known to be an array of strings: otherwise a string would come back as a reference that can be compared. -/
def follow (handed : Bool) (i : Image) (m : Method) (next : Nat) (stack : List Shape) : Instr → Option (List (Nat × List Shape)) :=
  let shape := i.shapeOf (i.optionals.contains m.owner || i.text == some m.owner)
  let fits := if handed then fitsHanded else fits
  let noText := noText handed shape
  -- An address on the stack would show what is stored to its variable.
  let store (k : Option Kind) (to : Address) := match k, stack with
    | some k, v :: s => if fits (shape k) v ∧ ¬ s.contains (.this to.slot) then some [(next, s)] else none
    | _, _ => none
  fun
  | .core c => match c, stack with
    | .nop, s => some [(next, s)]
    | .ldarg n, s => if n = 0 ∧ i.onStruct m then some [(next, .this (Address.arg 0).slot :: s)] else ((m.params[n]?).bind shape).map fun k => [(next, k :: s)]
    | .ldcI4 _, s => some [(next, .i32 :: s)]
    | .ldcI8 _, s => some [(next, .i64 :: s)]
    | .dup, v :: s => if v = .address ∨ v = .built then none else some [(next, v :: v :: s)]
    | .pop, v :: s => if v = .address then none else some [(next, s)]
    | .convI8, .i32 :: s | .convI8, .i64 :: s => some [(next, .i64 :: s)]
    | .binop .ceq, .ref :: .ref :: s | .binop .ceq, .nothing :: .ref :: s | .binop .ceq, .nothing :: .text :: s | .binop .ceq, .nothing :: .texts :: s => some [(next, .i32 :: s)]
    -- Whether two arrays of strings are one object says nothing about the strings in them.
    | .binop .ceq, .texts :: .texts :: s | .binop .ceq, .texts :: .ref :: s | .binop .ceq, .ref :: .texts :: s => some [(next, .i32 :: s)]
    | .binop op, .single :: .single :: s | .binop op, .double :: .double :: s =>
      match op with
      | .ceq | .clt | .cgt => some [(next, .i32 :: s)]
      | _ => none
    | .binop op, .i32 :: .i32 :: s => some [(next, if op.width .w32 = .w32 then .i32 :: s else .i64 :: s)]
    | .binop op, .i64 :: .i64 :: s => some [(next, if op.width .w64 = .w32 then .i32 :: s else .i64 :: s)]
    | .br t, s => some [(t, s)]
    | .brfalse t, v :: s | .brtrue t, v :: s => if v = .i32 ∨ v = .i64 ∨ v = .ref ∨ v = .text ∨ v = .texts then some [(t, s), (next, s)] else none
    | .bcmp c t, .ref :: .ref :: s | .bcmp c t, .texts :: .texts :: s | .bcmp c t, .texts :: .ref :: s | .bcmp c t, .ref :: .texts :: s => if c = .eq ∨ c = .ne then some [(t, s), (next, s)] else none
    | .bcmp _ t, .single :: .single :: s | .bcmp _ t, .double :: .double :: s
    | .bcmp _ t, .i32 :: .i32 :: s | .bcmp _ t, .i64 :: .i64 :: s => some [(t, s), (next, s)]
    | .ret, s => match m.returns, s with
      | none, [] => some []
      | some k, [v] => if fits (shape k) v then some [] else none
      | _, _ => none
    | _, _ => none
  | .starg n => if n = 0 ∧ i.onStruct m then none else store m.params[n]? (.arg n)
  | .ldloc n => ((m.locals[n]?).bind shape).map fun k => [(next, k :: stack)]
  | .stloc n => match m.locals[n]?, stack with
    | some .builder, .built :: s => some [(next, s)]
    | k, _ => store k (.loc n)
  | .nothing => some [(next, .nothing :: stack)]
  | .ldnull | .ldstr _ => some [(next, .ref :: stack)]
  | .ldcR4 _ => some [(next, .single :: stack)]
  | .ldcR8 _ => some [(next, .double :: stack)]
  | .neg => match stack with
    | .single :: _ | .double :: _ | .i32 :: _ | .i64 :: _ => some [(next, stack)]
    | _ => none
  | .not => match stack with
    | .i32 :: _ | .i64 :: _ => some [(next, stack)]
    | _ => none
  | .convI4 => match stack with
    | .i32 :: s | .i64 :: s | .size :: s => some [(next, .i32 :: s)]
    | _ => none
  | .convOvfI4 => match stack with
    | .i32 :: s | .i64 :: s => some [(next, .i32 :: s)]
    | _ => none
  | .num _ => match stack with
    | .i32 :: .i32 :: s => some [(next, .i32 :: s)]
    | .i64 :: .i64 :: s => some [(next, .i64 :: s)]
    | _ => none
  | .shift _ => match stack with
    | .i32 :: .i32 :: s => some [(next, .i32 :: s)]
    | .i32 :: .i64 :: s => some [(next, .i64 :: s)]
    | _ => none
  | .conv t | .convOvf t _ => match stack with
    | .i32 :: s | .i64 :: s => some [(next, (if t.wide then .i64 else .i32) :: s)]
    | _ => none
  | .flagUn c => match stack with
    | .single :: .single :: s | .double :: .double :: s
    | .i32 :: .i32 :: s | .i64 :: .i64 :: s => some [(next, .i32 :: s)]
    | .ref :: .ref :: s | .nothing :: .ref :: s | .nothing :: .text :: s | .nothing :: .texts :: s => if c = .gt then some [(next, .i32 :: s)] else none
    | _ => none
  | .bcmpUn _ t => match stack with
    | .single :: .single :: s | .double :: .double :: s
    | .i32 :: .i32 :: s | .i64 :: .i64 :: s => some [(t, s), (next, s)]
    | _ => none
  | .switch ts => match stack with
    | .i32 :: s => some ((next, s) :: ts.map fun t => (t, s))
    | _ => none
  | .ldfld t => match i.field t, stack with
    | some f, v :: s => if i.holds f v then (shape f.kind).map fun k => [(next, k :: s)] else none
    | _, _ => none
  | .stfld t => match i.field t, stack with
    | some f, v :: o :: s =>
      -- Only the constructor of a struct writes to it, and only to the one it makes.
      let own := i.structs.contains f.owner
      if fits (shape f.kind) v ∧ i.holds f o ∧ (own → o = .this (Address.arg 0).slot ∧ i.onStruct m ∧ m.returns.isNone ∧ f.owner = m.owner) then some [(next, s)] else none
    | _, _ => none
  | .ldsfld t => (assoc i.statics t).map fun _ => [(next, .ref :: stack)]
  | .stsfld t => match assoc i.statics t, stack with
    -- No field holds what `Array.Empty` returns.
    | some (.emptyArray _), _ => none
    | some _, .ref :: s => some [(next, s)]
    | _, _ => none
  | .ldftn t => match i.method t with
    | some m => if noText (m.params ++ m.returns.toList) then some [(next, .code :: stack)] else none
    | none => none
  | .throwNew _ => some []
  | .throw => match stack with
    | .ref :: _ => some []
    | _ => none
  | .ldlen => match stack with
    | .ref :: s | .texts :: s => some [(next, .size :: s)]
    | _ => none
  | .ldelemI4 => match stack with
    | .i32 :: .ref :: s => some [(next, .i32 :: s)]
    | _ => none
  | .ldelemI8 => match stack with
    | .i32 :: .ref :: s => some [(next, .i64 :: s)]
    | _ => none
  | .ldelemRef => match stack with
    | .i32 :: .ref :: s => if handed then none else some [(next, .ref :: s)]
    | .i32 :: .texts :: s => some [(next, .text :: s)]
    | _ => none
  | .ldelem t => match stack with
    | .i32 :: .ref :: s => some [(next, (if t.wide then .i64 else .i32) :: s)]
    | _ => none
  | .newarr t => match assoc i.entries t, stack with
    | some elem, .i32 :: s => (shape (.array elem)).map fun k => [(next, k :: s)]
    | _, _ => none
  | .stelem t => match stack with
    | v :: .i32 :: .ref :: s => if v = (if t.wide then .i64 else .i32) then some [(next, s)] else none
    | _ => none
  -- A string goes only into an array of strings, so that no other load brings it back as a reference.
  | .stelemRef => match stack with
    | .ref :: .i32 :: .ref :: s | .ref :: .i32 :: .texts :: s | .text :: .i32 :: .texts :: s => some [(next, s)]
    | _ => none
  | .isinst t | .castclass t => match i.cls t, stack with
    | some _, .ref :: s => some [(next, .ref :: s)]
    | _, _ => none
  | .leave t => some [(t, [])]
  | .endfinally | .rethrow => some []
  | .caughtIs t => match assoc i.caught t, stack with
    | some _, .ref :: s => some [(next, .i32 :: s)]
    | _, _ => none
  | .endfilter => if stack = [.i32] then some [] else none
  | .address _ => none
  | .place _ => some [(next, .builder :: stack)]
  | .tryGet n k => match m.locals[n]?, stack with
    | some k', v :: .ref :: s => if k = k' ∧ (k = .int32 ∨ k = .int64) ∧ (v = .i32 ∨ v = .i64 ∨ v = .text) then some [(next, .i32 :: s)] else none
    | _, _ => none
  | .noValue => some [(next, .optional :: stack)]
  | .target => some [(next, .address :: stack)]
  | .dropTarget => match stack with
    | .address :: s => some [(next, s)]
    | _ => none
  | .unset _ => some [(next, stack)]
  | .asThis slot => match stack with
    | .value :: s => some [(next, .this slot :: s)]
    | _ => none
  | .newobj t => match i.method t with
    | some m => if m.isStatic ∨ m.returns.isSome then none else afterCall fits shape m.params.tail (some (.ref (some m.owner))) next stack
    | none => match assoc i.externals t, stack with
      | some .delegateNew, .code :: .ref :: s => some [(next, .ref :: s)]
      | some (.opaque params none), s => afterCall fitsOutside shape params (some (.ref none)) next s
      | some (.exception _ params), s => afterCall fitsOutside shape (List.replicate params (.ref none)) (some (.ref none)) next s
      | some (.builder .start), .i32 :: .i32 :: s => if i.text.isSome then some [(next, .built :: s)] else none
      | some (.big op), s => if op.makes then afterCall fits shape op.params (some .dec) next s else none
      | _, _ => none
  | .call t => match i.method t with
    | some c =>
      if i.onStruct c then
        -- `markNew` has made every other call of a constructor a `newobj`.
        if c.returns.isNone then none else match takeKinds fits shape c.params.tail stack with
        | some (.this _ :: s) => afterCall fits shape [] c.returns next s
        | _ => none
      else afterCall fits shape c.params c.returns next stack
    | none => match assoc i.externals t with
      | some .objectInit => afterCall fitsOutside shape [.ref none] none next stack
      | some .comparerNew => afterCall fitsOutside shape [.ref none, .ref none] (some (.ref none)) next stack
      | some .reverseInts => match stack with
        | .ref :: s => some [(next, .reversed :: s)]
        | _ => none
      -- What is joined are strings, and an object that is none has no text; the run is `stuck` there.
      | some (.join parts) => match i.text with
        | some c => afterCall fits shape (List.replicate parts (.ref (some c))) (some (.ref (some c))) next stack
        | none => none
      | some .joinAll => match i.text with
        | some c => afterCall fits shape [.items false (.ref (some c))] (some (.ref (some c))) next stack
        | none => none
      | some (.decimal wide) => match i.text with
        | some c => afterCall fits shape [if wide then .int64 else .int32] (some (.ref (some c))) next stack
        | none => none
      | some (.character _) => afterCall fits shape [.big] (some (.num .u16)) next stack
      -- A list of strings is an array of them for the check, and nothing here reads its entries.
      | some (.ask _) => match stack with
        | .i64 :: .ref :: s | .i64 :: .texts :: s | .big :: .ref :: s | .big :: .texts :: s => some [(next, .i64 :: s)]
        | _ => none
      | some .iteratorEqual => match stack with
        | .reversed :: .reversed :: s => some [(next, .i32 :: s)]
        | _ => none
      | some .sequenceEqual => afterCall fitsOutside shape [.ref none, .ref none, .ref none] (some .bool) next stack
      | some (.big op) => afterCall fits shape op.params (some op.returns) next stack
      | some (.builder op) => match i.text with
        | some c => match op, stack with
          | .start, .i32 :: .i32 :: .builder :: s => some [(next, s)]
          | .literal, v :: .builder :: s | .part, v :: .builder :: s => if fits (shape (.ref (some c))) v then some [(next, s)] else none
          | .finish, .builder :: s => (shape (.ref (some c))).map fun k => [(next, k :: s)]
          | _, _ => none
        | none => none
      | some (.sequenceNew list elem) => afterCall fits shape [] (some (.items list elem)) next stack
      | some (.sequenceAdd elem) => afterCall fits shape [.ref none, elem] none next stack
      | some (.opaque params returns) => afterCall fitsOutside shape params returns next stack
      | _ => none
  | .callvirt t => match i.method t with
    | some m => if m.isStatic ∨ i.onStruct m then none else afterCall fits shape m.params m.returns next stack
    | none => match assoc i.externals t with
      | some (.delegateInvoke params returns) => if noText (params ++ returns.toList) then afterCall fits shape (.ref none :: params) returns next stack else none
      | some .listCount => afterCall fitsOutside shape [.ref none] (some .int32) next stack
      | some (.listItem elem _) => afterCall fitsOutside shape [.ref none, .int32] (some elem) next stack
      | some .sequenceLength => afterCall fitsOutside shape [.ref none] (some .int32) next stack
      | some (.sequenceItem elem) => afterCall fitsOutside shape [.ref none, .int32] (some elem) next stack
      | some (.opaque params returns) => afterCall fitsOutside shape params returns next stack
      | _ => none

abbrev Shapes := List (Nat × List Shape)

def followAt (handed : Bool) (i : Image) (m : Method) (c : Code) (pc : Nat) (stack : List Shape) : Option (List (Nat × List Shape)) :=
  match fetch c.instrs pc with
  | none => none
  | some (instr, next) => follow handed i m next stack instr

/-- What a value is where two paths meet: a string or an array of strings, if one of them brings it and the other null (ADR-25). -/
def Shape.join (a b : Shape) : Option Shape :=
  if a = b then some a else if (a = .text ∧ b = .ref) ∨ (a = .ref ∧ b = .text) then some .text
  else if (a = .texts ∧ b = .ref) ∨ (a = .ref ∧ b = .texts) then some .texts else none

def joinAll : List Shape → List Shape → Option (List Shape)
  | [], [] => some []
  | a :: as, b :: bs => match a.join b, joinAll as bs with
    | some c, some cs => some (c :: cs)
    | _, _ => none
  | _, _ => none

/-- Whether a stack is one of those that `want` describes. -/
def covers (want stack : List Shape) : Bool := joinAll want stack == some want

/-- Visits every offset with the shape of the first path that reaches it, and again where another path makes it a wider one. -/
def shapes (handed : Bool) (i : Image) (m : Method) (c : Code) : Nat → List (Nat × List Shape) → Shapes → Shapes
  | 0, _, table => table
  | _, [], table => table
  | fuel + 1, (pc, stack) :: work, table =>
    let visit (stack : List Shape) := shapes handed i m c fuel ((followAt handed i m c pc stack).getD [] ++ work) ((pc, stack) :: table.filter (·.1 != pc))
    match assoc table pc with
    | none => visit stack
    | some known => match joinAll known stack with
      | some wider => if wider = known then shapes handed i m c fuel work table else visit wider
      | none => shapes handed i m c fuel work table

/-- The stack a handler starts with. -/
def Region.shape (r : Region) : List Shape := if r.catches.isSome then [.ref] else []

/-- Where the runtime enters the handler and the filter in front of it. The type test at the start of a filter is always the same code: it needs two places on the stack. -/
def Region.entries (r : Region) : List (Nat × List Shape) := (r.handler, r.shape) :: match r.filter with | some f => [(f.2, [.ref])] | none => []

/-- As in `Selvage.Cil.consistent`: a wrong table makes a valid method fail, never an invalid one pass. -/
def consistent (handed : Bool) (i : Image) (m : Method) (c : Code) (table : Shapes) : Bool :=
  assoc table 0 == some [] &&
  -- A `try` is entered, and its `finally` started, with nothing on the stack, a `catch` with the exception (ECMA-335 III.1.7.5 and I.12.4.2.8).
  c.regions.all (fun r => (assoc table r.start).all (· == []) && r.entries.all (fun e => assoc table e.1 == some e.2) && r.filter.all (fun f => f.1 == f.2 || decide (2 ≤ c.maxStack))) &&
  table.all fun (pc, stack) => match followAt handed i m c pc stack with
    | none => false
    | some after => after.all fun (pc', stack') => decide (stack'.length ≤ c.maxStack) && (assoc table pc').any (covers · stack')

/-- An upper bound for the entries of the work list, if every offset is visited once. -/
def successors : List (Nat × Instr × Nat) → Nat
  | [] => 2
  | (_, .switch ts, _) :: rest => ts.length + 1 + successors rest
  | _ :: rest => 2 + successors rest

def distinct : List Nat → Bool
  | [] => true
  | t :: rest => !rest.contains t && distinct rest

/-- Whether no two methods, fields or classes share a token. Some of the tokens are of no table of metadata; see `SyntheticTokens.cs`. -/
def Image.named (i : Image) : Bool := distinct (i.methods.map (·.token)) && distinct (i.fields.map (·.token)) && distinct (i.classes.map (·.token))

/-- `markEach` puts up to two values more on the stack than the code of `foreach` does, between the instructions of the assembly. At those themselves the stack is as deep as the header allows. -/
def asDeep (i : Image) (m : Method) (table : Shapes) : Bool := !i.externals.any (·.2.isEach) ||
  (decode m.localsToken m.locals m.body).any fun c => c.instrs.all (fun e => (assoc table e.1).all fun stack => decide (stack.length ≤ c.maxStack)) &&
    c.regions.all fun r => r.filter.all fun f => decide (2 ≤ c.maxStack) || !c.instrs.any fun e => e.1 == f.1 && e.2.1 matches .isinst _

/-- Every path through every method of the image that has a body is valid code. Read from the bodies as they are, without `markThrows`;
    `markAddresses` has resolved the addresses, and what it left is not valid. All methods follow the same reading of arrays of strings, see `follow`. -/
def Program.valid (p : Program) : Bool :=
  let codes := (loadAll p.image p.image.methods).getD []
  p.image.named && [false, true].any fun handed => p.image.methods.all fun m => m.body == [] || match assoc codes m.token with
    | some c =>
      let table := shapes handed p.image m c ((successors c.instrs + 2 * c.regions.length) * (c.maxStack + 1)) ((0, []) :: c.regions.flatMap Region.entries) []
      consistent handed p.image m c table && asDeep p.image m table
    | none => false

end Selvage.Program
