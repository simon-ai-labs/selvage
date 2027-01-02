import Selvage.Program.Model

/-!
# Decoder of programs (ADR-05)

`load` decodes the body of every method of an image. An opcode of ADR-04 is decoded by the decoder of
ADR-04; here are only the additional ones. A fat header may name local variables; then it must ask for
their initialisation, and its signature token must be the one the table describes.
-/

namespace Selvage.Program
open Selvage.Cil (uLE int8 int32LE jump)

def shortUn (c : UCond) (off d : Nat) (rest : List Nat) : Option (Instr × Nat × List Nat) :=
  (jump (off + 2) (int8 d)).map fun t => (.bcmpUn c t, off + 2, rest)

def longUn (c : UCond) (off b0 b1 b2 b3 : Nat) (rest : List Nat) : Option (Instr × Nat × List Nat) :=
  (jump (off + 5) (int32LE [b0, b1, b2, b3])).map fun t => (.bcmpUn c t, off + 5, rest)

/-- An instruction whose operand is a metadata token. -/
def withToken (k : Nat → Instr) (next b0 b1 b2 b3 : Nat) (rest : List Nat) : Option (Instr × Nat × List Nat) :=
  some (k (uLE [b0, b1, b2, b3]), next, rest)

/-- The targets of a `switch`, relative to the instruction after it. -/
def switchTargets : Nat → Nat → List Nat → Option (List Nat × List Nat)
  | 0, _, rest => some ([], rest)
  | n + 1, next, b0 :: b1 :: b2 :: b3 :: rest => do
    let t ← jump next (int32LE [b0, b1, b2, b3])
    let (ts, rest) ← switchTargets n next rest
    pure (t :: ts, rest)
  | _ + 1, _, _ => none

def decodeOne (off : Nat) : List Nat → Option (Instr × Nat × List Nat)
  | 0x06 :: r => some (.ldloc 0, off + 1, r)
  | 0x07 :: r => some (.ldloc 1, off + 1, r)
  | 0x08 :: r => some (.ldloc 2, off + 1, r)
  | 0x09 :: r => some (.ldloc 3, off + 1, r)
  | 0x0A :: r => some (.stloc 0, off + 1, r)
  | 0x0B :: r => some (.stloc 1, off + 1, r)
  | 0x0C :: r => some (.stloc 2, off + 1, r)
  | 0x0D :: r => some (.stloc 3, off + 1, r)
  | 0x0F :: i :: r => some (.address (.arg i), off + 2, r)
  | 0x10 :: i :: r => some (.starg i, off + 2, r)
  | 0x11 :: i :: r => some (.ldloc i, off + 2, r)
  | 0x12 :: i :: r => some (.address (.loc i), off + 2, r)
  | 0x13 :: i :: r => some (.stloc i, off + 2, r)
  | 0x14 :: r => some (.ldnull, off + 1, r)
  | 0x22 :: a :: b :: c :: d :: r => some (.ldcR4 (uLE [a, b, c, d]).toUInt32, off + 5, r)
  | 0x23 :: a :: b :: c :: d :: e :: f :: g :: h :: r =>
    some (.ldcR8 (uLE [a, b, c, d, e, f, g, h]).toUInt64, off + 9, r)
  | 0x28 :: b0 :: b1 :: b2 :: b3 :: r => withToken .call (off + 5) b0 b1 b2 b3 r
  | 0x34 :: d :: r => shortUn .ge off d r
  | 0x35 :: d :: r => shortUn .gt off d r
  | 0x36 :: d :: r => shortUn .le off d r
  | 0x37 :: d :: r => shortUn .lt off d r
  | 0x41 :: b0 :: b1 :: b2 :: b3 :: r => longUn .ge off b0 b1 b2 b3 r
  | 0x42 :: b0 :: b1 :: b2 :: b3 :: r => longUn .gt off b0 b1 b2 b3 r
  | 0x43 :: b0 :: b1 :: b2 :: b3 :: r => longUn .le off b0 b1 b2 b3 r
  | 0x44 :: b0 :: b1 :: b2 :: b3 :: r => longUn .lt off b0 b1 b2 b3 r
  | 0x45 :: b0 :: b1 :: b2 :: b3 :: r =>
    let n := uLE [b0, b1, b2, b3]
    if 4 * n ≤ r.length then
      let next := off + 5 + 4 * n
      (switchTargets n next r).map fun (ts, rest) => (.switch ts, next, rest)
    else none
  | 0x5B :: r => some (.num .div, off + 1, r)
  | 0x5C :: r => some (.num .divUn, off + 1, r)
  | 0x5D :: r => some (.num .rem, off + 1, r)
  | 0x5E :: r => some (.num .remUn, off + 1, r)
  | 0x62 :: r => some (.shift .shl, off + 1, r)
  | 0x63 :: r => some (.shift .shr, off + 1, r)
  | 0x64 :: r => some (.shift .shrUn, off + 1, r)
  | 0x65 :: r => some (.neg, off + 1, r)
  | 0x66 :: r => some (.not, off + 1, r)
  | 0x67 :: r => some (.conv .i8, off + 1, r)
  | 0x68 :: r => some (.conv .i16, off + 1, r)
  | 0x69 :: r => some (.convI4, off + 1, r)
  | 0x6D :: r => some (.conv .u32, off + 1, r)
  | 0x6E :: r => some (.conv .u64, off + 1, r)
  | 0x6F :: b0 :: b1 :: b2 :: b3 :: r => withToken .callvirt (off + 5) b0 b1 b2 b3 r
  | 0x72 :: b0 :: b1 :: b2 :: b3 :: r => withToken .ldstr (off + 5) b0 b1 b2 b3 r
  | 0x73 :: b0 :: b1 :: b2 :: b3 :: r => withToken .newobj (off + 5) b0 b1 b2 b3 r
  | 0x74 :: b0 :: b1 :: b2 :: b3 :: r => withToken .castclass (off + 5) b0 b1 b2 b3 r
  | 0x75 :: b0 :: b1 :: b2 :: b3 :: r => withToken .isinst (off + 5) b0 b1 b2 b3 r
  | 0x7A :: r => some (.throw, off + 1, r)
  | 0x7B :: b0 :: b1 :: b2 :: b3 :: r => withToken .ldfld (off + 5) b0 b1 b2 b3 r
  | 0x7C :: b0 :: b1 :: b2 :: b3 :: r => withToken (.address ∘ .field) (off + 5) b0 b1 b2 b3 r
  | 0x7D :: b0 :: b1 :: b2 :: b3 :: r => withToken .stfld (off + 5) b0 b1 b2 b3 r
  | 0x7E :: b0 :: b1 :: b2 :: b3 :: r => withToken .ldsfld (off + 5) b0 b1 b2 b3 r
  | 0x80 :: b0 :: b1 :: b2 :: b3 :: r => withToken .stsfld (off + 5) b0 b1 b2 b3 r
  | 0x82 :: r => some (.convOvf .i8 true, off + 1, r)
  | 0x83 :: r => some (.convOvf .i16 true, off + 1, r)
  | 0x84 :: r => some (.convOvf .i32 true, off + 1, r)
  | 0x85 :: r => some (.convOvf .i64 true, off + 1, r)
  | 0x86 :: r => some (.convOvf .u8 true, off + 1, r)
  | 0x87 :: r => some (.convOvf .u16 true, off + 1, r)
  | 0x88 :: r => some (.convOvf .u32 true, off + 1, r)
  | 0x89 :: r => some (.convOvf .u64 true, off + 1, r)
  | 0x8D :: b0 :: b1 :: b2 :: b3 :: r => withToken .newarr (off + 5) b0 b1 b2 b3 r
  | 0x8E :: r => some (.ldlen, off + 1, r)
  | 0x90 :: r => some (.ldelem .i8, off + 1, r)
  | 0x91 :: r => some (.ldelem .u8, off + 1, r)
  | 0x92 :: r => some (.ldelem .i16, off + 1, r)
  | 0x93 :: r => some (.ldelem .u16, off + 1, r)
  | 0x94 :: r => some (.ldelemI4, off + 1, r)
  | 0x95 :: r => some (.ldelem .u32, off + 1, r)
  | 0x96 :: r => some (.ldelemI8, off + 1, r)
  | 0x9A :: r => some (.ldelemRef, off + 1, r)
  | 0x9C :: r => some (.stelem .i8, off + 1, r)
  | 0x9D :: r => some (.stelem .i16, off + 1, r)
  | 0x9E :: r => some (.stelem .i32, off + 1, r)
  | 0x9F :: r => some (.stelem .i64, off + 1, r)
  | 0xA2 :: r => some (.stelemRef, off + 1, r)
  | 0xB3 :: r => some (.convOvf .i8 false, off + 1, r)
  | 0xB4 :: r => some (.convOvf .u8 false, off + 1, r)
  | 0xB5 :: r => some (.convOvf .i16 false, off + 1, r)
  | 0xB6 :: r => some (.convOvf .u16 false, off + 1, r)
  | 0xB7 :: r => some (.convOvfI4, off + 1, r)
  | 0xB8 :: r => some (.convOvf .u32 false, off + 1, r)
  | 0xB9 :: r => some (.convOvf .i64 false, off + 1, r)
  | 0xBA :: r => some (.convOvf .u64 false, off + 1, r)
  | 0xD1 :: r => some (.conv .u16, off + 1, r)
  | 0xD2 :: r => some (.conv .u8, off + 1, r)
  | 0xD7 :: r => some (.num .addOvfUn, off + 1, r)
  | 0xD9 :: r => some (.num .mulOvfUn, off + 1, r)
  | 0xDB :: r => some (.num .subOvfUn, off + 1, r)
  | 0xDC :: r => some (.endfinally, off + 1, r)
  | 0xDD :: b0 :: b1 :: b2 :: b3 :: r => (Cil.jump (off + 5) (Cil.int32LE [b0, b1, b2, b3])).map fun t => (.leave t, off + 5, r)
  | 0xDE :: b0 :: r => (Cil.jump (off + 2) (Cil.int8 b0)).map fun t => (.leave t, off + 2, r)
  | 0xFE :: 0x03 :: r => some (.flagUn .gt, off + 2, r)
  | 0xFE :: 0x05 :: r => some (.flagUn .lt, off + 2, r)
  | 0xFE :: 0x06 :: b0 :: b1 :: b2 :: b3 :: r => withToken .ldftn (off + 6) b0 b1 b2 b3 r
  | 0xFE :: 0x11 :: r => some (.endfilter, off + 2, r)
  | 0xFE :: 0x1A :: r => some (.rethrow, off + 2, r)
  | 0xFE :: 0x16 :: b0 :: b1 :: b2 :: b3 :: r => withToken (.address ∘ .typed) (off + 6) b0 b1 b2 b3 r
  | 0xFE :: 0x15 :: b0 :: b1 :: b2 :: b3 :: r => withToken (.address ∘ .init) (off + 6) b0 b1 b2 b3 r
  | bytes => (Cil.decodeOne off bytes).map fun (i, next, rest) => (.core i, next, rest)

def decodeCode : Nat → Nat → List Nat → Option (List (Nat × Instr × Nat))
  | _, _, [] => some []
  | 0, _, _ :: _ => none
  | fuel + 1, off, bytes@(_ :: _) => do
    let (i, next, rest) ← decodeOne off bytes
    let tail ← decodeCode fuel next rest
    pure ((off, i, next) :: tail)

/-- One clause of the table of protected regions (ECMA-335 II.25.4.6): a `catch`, a `finally`, or a `catch` with a filter, whose offset stands in
    place of the type; `readFilter` finds the type. A fault handler is outside the profile. -/
def region (flags start size handler length type : Nat) : Option Region :=
  if flags = 0 then if type = 0 then none else some ⟨start, start + size, handler, handler + length, some type, none⟩
  else if flags = 1 then some ⟨start, start + size, handler, handler + length, some 0, some (type, type)⟩
  else if flags = 2 then some ⟨start, start + size, handler, handler + length, none, none⟩ else none

def smallClauses : List Nat → Option (List Region)
  | [] => some []
  | f0 :: f1 :: s0 :: s1 :: n :: h0 :: h1 :: l :: t0 :: t1 :: t2 :: t3 :: rest => do
    let r ← region (uLE [f0, f1]) (uLE [s0, s1]) n (uLE [h0, h1]) l (uLE [t0, t1, t2, t3])
    pure (r :: (← smallClauses rest))
  | _ => none

def fatClauses : List Nat → Option (List Region)
  | [] => some []
  | f0 :: f1 :: f2 :: f3 :: s0 :: s1 :: s2 :: s3 :: n0 :: n1 :: n2 :: n3 :: h0 :: h1 :: h2 :: h3 :: l0 :: l1 :: l2 :: l3 :: t0 :: t1 :: t2 :: t3 :: rest => do
    let r ← region (uLE [f0, f1, f2, f3]) (uLE [s0, s1, s2, s3]) (uLE [n0, n1, n2, n3]) (uLE [h0, h1, h2, h3]) (uLE [l0, l1, l2, l3]) (uLE [t0, t1, t2, t3])
    pure (r :: (← fatClauses rest))
  | _ => none

/-- The one section behind the code (ECMA-335 II.25.4.5), which starts at the next multiple of four bytes. -/
def sections (size : Nat) (bytes : List Nat) : Option (List Region) :=
  let pad := (4 - size % 4) % 4
  match bytes.drop pad with
  | 0x01 :: n :: _ :: _ :: clauses => if clauses.length + 4 = n then smallClauses clauses else none
  | 0x41 :: n0 :: n1 :: n2 :: clauses => if clauses.length + 4 = uLE [n0, n1, n2] then fatClauses clauses else none
  | _ => none

/-- A method body with its header (ECMA-335 II.25.4). `localsToken` and `locals` come from the table. -/
def decode (localsToken : Nat) (locals : List Kind) (body : List Nat) : Option Code :=
  if body.all (· < 256) then
    match body with
    | h :: code =>
      if h % 4 = 2 then
        if code.length = h / 4 ∧ localsToken = 0 ∧ locals = [] then (decodeCode code.length 0 code).map fun c => ⟨8, c, [], none⟩ else none
      else if h % 4 = 3 then
        match code with
        | f1 :: s0 :: s1 :: c0 :: c1 :: c2 :: c3 :: t0 :: t1 :: t2 :: t3 :: il =>
          let flags := h + 256 * (f1 % 16)
          if f1 / 16 = 3 ∧ flags % 8 = 3 ∧ uLE [t0, t1, t2, t3] = localsToken
              ∧ (localsToken = 0 → locals = []) ∧ (locals = [] ∨ (flags / 16) % 2 = 1) then
            let size := uLE [c0, c1, c2, c3]
            if (flags / 8) % 2 = 0 then
              if il.length = size then (decodeCode size 0 il).map fun c => ⟨uLE [s0, s1], c, [], none⟩ else none
            else do
              let c ← decodeCode size 0 (il.take size)
              pure ⟨uLE [s0, s1], c, ← sections size (il.drop size), none⟩
          else none
        | _ => none
      else none
    | [] => none
  else none

/-! ## Addresses (ADR-20, ADR-23)

The model has no addresses. A `Nullable<T>` that has a value is a reference to an object that nothing changes, one without is null. IL calls
its methods on the address of the variable; where the call directly follows, that is the same as passing the value.

A struct of the assembly is a reference as well, to an object that only its constructor writes to. The address of a variable that holds one is the
value in it as long as nothing is stored: `Program.valid` refuses a store to the variable while its address is on the stack, and a write through it.

A `BigInteger` is a value of its own (ADR-36). `IsZero` and `IsOne` are called on its address like the methods of a `Nullable<T>`, and `initobj` for its
type makes the zero the table states for the token of the type. -/

/-- The offsets to which an instruction jumps. -/
def Instr.targets : Instr → List Nat
  | .core (.br t) | .core (.brfalse t) | .core (.brtrue t) | .core (.bcmp _ t) | .bcmpUn _ t | .leave t => [t]
  | .switch ts => ts
  | _ => []

/-- What can stand between the address of a new value and the call of its constructor: no jump, no end and no other new value. -/
def Instr.goesOn : Instr → Bool
  | .core .ret | .throw | .endfinally | .rethrow | .endfilter | .address (.loc _) | .address (.init _) => false
  | i => i.targets == []

/-- The value the variable has where the address was asked for. -/
def Address.value : Address → Option Instr
  | .arg n => some (.core (.ldarg n))
  | .loc n => some (.ldloc n)
  | .field t => some (.ldfld t)
  | .init _ | .typed _ => none

/-- A number for each variable of a method: even for the local ones, odd for the parameters. -/
def Address.slot : Address → Nat
  | .arg n => 2 * n + 1
  | .loc n => 2 * n
  | .field _ | .init _ | .typed _ => 0

/-- The token of the constructor that stands for `initobj`: the same row in a table that metadata does not have. Its body does nothing. -/
def zeroOf (type : Nat) : Nat := type + 0x78000000

/-- `new T?(v)` in place, behind the address of the variable `place`: makes the value and stores it with `store`. Null has stood on the stack for the
    address. The five bytes of the call are four instructions then. The variable loses its value first: if the constructor of a struct throws, IL leaves there
    what it has written so far, and the model does not say what that is. The arguments lie on the stack before, so they still see the old value. -/
def storeNew (constructors jumped : List Nat) (place : Address) (store : Instr) : List (Nat × Instr × Nat) → Option (List (Nat × Instr × Nat))
  | [] => none
  | (o, i, next) :: rest => if jumped.contains o then none else match i with
    | .call t => if constructors.contains t then some ((o, .unset place, o + 1) :: (o + 1, .newobj t, o + 2) :: (o + 2, store, o + 3) :: (o + 3, .dropTarget, next) :: rest)
      else (storeNew constructors jumped place store rest).map ((o, i, next) :: ·)
    | i => if i.goesOn then (storeNew constructors jumped place store rest).map ((o, i, next) :: ·) else none

/-- `structs` says which parameters hold a struct; only those are set in place, so that the address of another one is still read. -/
def markNew (constructors jumped : List Nat) (structs : Nat → Bool) : List (Nat × Instr × Nat) → List (Nat × Instr × Nat)
  | [] => []
  | (o, i, next) :: rest =>
    let rest := markNew constructors jumped structs rest
    let made := match i with
      | .address (.loc n) => storeNew constructors jumped (.loc n) (.stloc n) rest
      | .address (.arg n) => if structs n then storeNew constructors jumped (.arg n) (.starg n) rest else none
      | _ => none
    match made with
    | some stored => (o, .target, next) :: stored
    | none => (o, i, next) :: rest

/-- Whether a described method reads the value whose address was just asked for: at once, or after a constant as its argument. -/
def readsNext (readers jumped : List Nat) : List (Nat × Instr × Nat) → Bool
  | [] => false
  | (o, i, _) :: rest => !jumped.contains o && match i with
    | .call t => readers.contains t
    | .core (.ldcI4 _) | .core (.ldcI8 _) | .core .convI8 => readsNext readers jumped rest
    | _ => false

/-- What `a ?? b` with a variable `b` compiles to: behind the address one load of a variable, and directly behind it the call of a described method that takes one argument
    (`defaults`). For a method without an argument the loaded value would be its `this`, and the mark for the address would hide that. -/
def readsLoaded (defaults jumped : List Nat) : List (Nat × Instr × Nat) → Bool
  | (o, i, _) :: (o', .call t, _) :: _ =>
    !jumped.contains o && !jumped.contains o' && defaults.contains t && match i with
      | .core (.ldarg _) | .ldloc _ => true
      | _ => false
  | _ => false

/-- `x = null` in place: `initobj` directly behind the address. For a field its object stays on the stack, and the six bytes of `initobj` are two
    instructions then. For a struct it makes a new one with zeros, for a type in `zeros` the member with its token does. -/
def markEmpty (structs zeros jumped : List Nat) : List (Nat × Instr × Nat) → List (Nat × Instr × Nat)
  | (o, .address a, n) :: (o', .address (.init t), n') :: rest =>
    if jumped.contains o' then (o, .address a, n) :: (o', .address (.init t), n') :: markEmpty structs zeros jumped rest else
    let value := if structs.contains t then .newobj (zeroOf t) else if zeros.contains t then .call t else .noValue
    match a with
    | .arg i => (o, value, n) :: (o', .starg i, n') :: markEmpty structs zeros jumped rest
    | .loc i => (o, value, n) :: (o', .stloc i, n') :: markEmpty structs zeros jumped rest
    | .field f => (o, .core .nop, n) :: (o', value, o' + 1) :: (o' + 1, .stfld f, n') :: markEmpty structs zeros jumped rest
    | a => (o, .address a, n) :: (o', .address (.init t), n') :: markEmpty structs zeros jumped rest
  | e :: rest => e :: markEmpty structs zeros jumped rest
  | [] => []

/-- The value of a parameter or a local variable that holds a struct, in place of its address. The two bytes of the instruction are two
    instructions then. With `next` only where a field or a method of it is read at once; the others can be the place of a new value. -/
def markThis (i : Image) (m : Method) (readers : List Nat) (next : Bool) : List (Nat × Instr × Nat) → List (Nat × Instr × Nat)
  | [] => []
  | (o, a, n) :: rest =>
    let read := !next || match rest with
      | (_, .ldfld _, _) :: _ => true
      | (_, .call t, _) :: _ => readers.contains t
      | _ => false
    let kind := match a with
      | .address (.arg k) => m.params[k]?
      | .address (.loc k) => m.locals[k]?
      | _ => none
    match a with
    | .address place => match place.value with
      | some v => if read && kind.any (·.isStruct i.structs) then (o, v, o + 1) :: (o + 1, .asThis place.slot, n) :: markThis i m readers next rest
        else (o, a, n) :: markThis i m readers next rest
      | none => (o, a, n) :: markThis i m readers next rest
    | _ => (o, a, n) :: markThis i m readers next rest

/-- Resolves the addresses whose use directly follows. What is left is no valid code: an address nobody resolves, and a described method
    that is called on anything but an address. -/
def markReads (readers defaults constructors jumped : List Nat) : Bool → List (Nat × Instr × Nat) → List (Nat × Instr × Nat)
  | _, [] => []
  | asked, (o, i, next) :: rest =>
    let (i, after) := match i, asked with
      | .address a, _ => match a.value with
        | some v => if readsNext readers jumped rest || readsLoaded defaults jumped rest then (v, true) else (i, false)
        | none => (i, false)
      | .call _, true => (i, false)
      | .call t, _ => (if readers.contains t || constructors.contains t then .address (.init 0) else i, false)
      | .core (.ldcI4 _), true | .core (.ldcI8 _), true | .core .convI8, true
      | .core (.ldarg _), true | .ldloc _, true => (i, true)
      | _, _ => (i, false)
    (o, i, next) :: markReads readers defaults constructors jumped after rest

/-- The instance methods of the given types, first the constructors, then the others. -/
def Image.methodsOf (i : Image) (types : List Nat) : List Nat × List Nat :=
  let (constructors, readers) := (i.methods.filter fun m => !m.isStatic && types.contains m.owner).partition (·.returns.isNone)
  (constructors.map (·.token), readers.map (·.token))

/-- The members of `BigInteger` in the table of this kind. -/
def Image.bigs (i : Image) (kind : BigOp → Bool) : List Nat := i.externals.filterMap fun
  | (t, .big op) => if kind op then some t else none
  | _ => none

/-- The address of a local variable that builds a text (ADR-40) is a value of its own. All its members are called on it, and the code of a hole runs while it lies on the
    stack. That of a field or a parameter with such a builder stays unresolved. -/
def markPlaces (m : Method) (code : List (Nat × Instr × Nat)) : List (Nat × Instr × Nat) :=
  code.map fun
    | (o, .address (.loc n), next) => (o, if m.locals[n]? == some .builder then .place n else .address (.loc n), next)
    | e => e

/-- `TryGetValue` with the address of a local variable directly before it (ADR-62): what is left of the address is no instruction, and the call names the variable. Every other
    use stays unresolved. -/
def markTries (i : Image) (jumped : List Nat) : List (Nat × Instr × Nat) → List (Nat × Instr × Nat)
  | (o, .address (.loc n), o') :: (o1, .callvirt t, next) :: rest => match assoc i.externals t with
    | some (.tryGet k) => if jumped.contains o1 then (o, .address (.loc n), o') :: (o1, .callvirt t, next) :: markTries i jumped rest
      else (o, .core .nop, o') :: (o1, .tryGet n k, next) :: markTries i jumped rest
    | _ => (o, .address (.loc n), o') :: (o1, .callvirt t, next) :: markTries i jumped rest
  | e :: rest => e :: markTries i jumped rest
  | [] => []

/-- The decimal text of a number, of an `int` or of a `long`. -/
def External.isDecimal : External → Bool
  | .decimal _ => true
  | _ => false

/-- The text of an `int`, a `long` or an enum (ADR-64, ADR-71), without a jump into it. `n.ToString(CultureInfo.InvariantCulture)`: the address, the culture, the call. An enum: the address, its type, and
    `Object.ToString`; the method that names the values has the token of the type, which no method of the assembly has. In both the value takes the place of the address. A call the
    assembly makes in another way is no valid code. -/
def markNames (i : Image) (jumped : List Nat) : List (Nat × Instr × Nat) → List (Nat × Instr × Nat)
  | (o, .address a, o1) :: (o1', .call c, o2) :: (o2', .call t, next) :: rest =>
    match a.value, decide (assoc i.externals c = some .invariant ∧ (assoc i.externals t).any (·.isDecimal) ∧ !jumped.contains o1' ∧ !jumped.contains o2') with
    | some v, true => (o, v, o1) :: (o1', .core .nop, o2) :: (o2', .call t, next) :: markNames i jumped rest
    | _, _ => (o, .address a, o1) :: (o1', alone c, o2) :: (o2', alone t, next) :: markNames i jumped rest
  | (o, .address a, o1) :: (o1', .address (.typed t), o2) :: (o2', .callvirt c, next) :: rest =>
    match a.value, decide (assoc i.externals c = some .nameOf ∧ !jumped.contains o1' ∧ !jumped.contains o2') with
    | some v, true => (o, v, o1) :: (o1', .core .nop, o2) :: (o2', .call t, next) :: markNames i jumped rest
    | _, _ => (o, .address a, o1) :: (o1', .address (.typed t), o2) :: (o2', .callvirt c, next) :: markNames i jumped rest
  | (o, .call t, next) :: rest => (o, alone t, next) :: markNames i jumped rest
  | e :: rest => e :: markNames i jumped rest
  | [] => []
where
  alone (t : Nat) : Instr := if (assoc i.externals t).any (·.isDecimal) ∧ t < 0x70000000 then .address (.typed 0) else .call t

def markAddresses (i : Image) (m : Method) (code : List (Nat × Instr × Nat)) : List (Nat × Instr × Nat) :=
  let zeros := i.bigs fun op => op == .const 0 || op == .decConst 0
  let decimals := i.bigs (·.makes)
  let asked := i.bigs fun op => op matches .is _
  if i.optionals.isEmpty && i.structs.isEmpty && zeros.isEmpty && asked.isEmpty && decimals.isEmpty then code else
  let (constructors, readers) := i.methodsOf i.optionals
  let (structConstructors, structReaders) := i.methodsOf i.structs
  let jumped := code.flatMap (·.2.1.targets)
  let stored := markNew (constructors ++ structConstructors ++ decimals) jumped (fun n => m.params[n]?.any (·.isStruct i.structs)) (markThis i m structReaders true (markEmpty i.structs zeros jumped code))
  let defaults := readers.filter fun t => i.methods.any fun m => m.token == t && m.params.length == 2
  markReads (readers ++ asked) defaults (constructors ++ decimals) jumped false (markThis i m structReaders false stored)

/-! ## Strings (ADR-21)

A string is a reference to an object that nothing changes and that holds a number; two strings are equal if their numbers are. Whether two equal
strings are the same object is not what the model says, so valid code must not ask for it. -/

/-- The table of the tokens of `ldstr`; no method of the assembly has such a token. -/
def isText (token : Nat) : Bool := token / 0x1000000 == 0x70

/-- A string becomes the call of the method that makes it, and `null` directly before a comparison is marked: a string may be compared with nothing else. -/
def markTexts (i : Image) (code : List (Nat × Instr × Nat)) : List (Nat × Instr × Nat) :=
  if i.text.isNone then code else go code
where
  go : List (Nat × Instr × Nat) → List (Nat × Instr × Nat)
    | [] => []
    | (o, .ldstr t, n) :: rest => (o, if isText t && (i.method t).isSome then .call t else .ldstr t, n) :: go rest
    | (o, .ldnull, n) :: rest => (o, match rest with
        | (_, .core (.binop .ceq), _) :: _ | (_, .flagUn .gt, _) :: _ => .nothing
        | _ => .ldnull, n) :: go rest
    | e :: rest => e :: go rest

/-- A `static readonly` field with a constant (ADR-22): the image has a method with the token of the field that returns what the initializer stores, and a load
is the call of that method. No method of the assembly has the token of a field. `decimal.Zero`, `One` and `MinusOne` are members of the table (ADR-48). -/
def markConstants (i : Image) (code : List (Nat × Instr × Nat)) : List (Nat × Instr × Nat) :=
  code.map fun
    | (o, .ldsfld t, n) => (o, if (i.method t).isSome || (i.bigs (· matches .decConst _)).contains t then .call t else .ldsfld t, n)
    | e => e

/-- A call that returns the same object every time (ADR-29): the image has a static with its token, and the call is the load of it. No static field has the
token of a call. -/
def markStatics (i : Image) (code : List (Nat × Instr × Nat)) : List (Nat × Instr × Nat) :=
  code.map fun
    | (o, .call t, n) => (o, if (assoc i.statics t).isSome && (i.method t).isNone then .ldsfld t else .call t, n)
    | e => e

/-! ## Protected regions (ADR-26)

`run` follows an exception to its handler and `leave` through every `finally`. That is what the runtime does if the regions are as ECMA-335 III.1.7.5 and
I.12.4.2 ask for; `tidy` checks what the model relies on. -/

/-- Whether the instruction never goes on with the next one. -/
def endsBlock : Instr → Bool
  | .core (.br _) | .throw | .leave _ | .endfinally | .rethrow | .endfilter => true
  | _ => false

/-- A piece of the code is entered only at `entry`, and left only by an exception, by `leave` if that is allowed, or by its last instruction. -/
def closed (code : List (Nat × Instr × Nat)) (start stop : Nat) (entry : Option Nat) (leaves : Bool) : Bool :=
  let within (pc : Nat) : Bool := decide (start ≤ pc ∧ pc < stop)
  code.any (·.1 == start) && code.any (·.2.2 == stop) && code.all fun (o, i, next) =>
    if within o then
      i != .core .ret && ((match i with | .leave _ => leaves | _ => false) || i.targets.all within) && (next != stop || endsBlock i)
    else i.targets.all (fun t => !within t || entry == some t) && (next != start || entry == some start || endsBlock i)

/-- Whether two pieces are apart, or one lies in the other. -/
def nested (a b : Nat × Nat) : Bool := decide (a.2 ≤ b.1 ∨ b.2 ≤ a.1 ∨ (a.1 ≤ b.1 ∧ b.2 ≤ a.2) ∨ (b.1 ≤ a.1 ∧ a.2 ≤ b.2))

/-- The whole handler of a clause, with the filter in front of it. -/
def Region.own (r : Region) : Nat × Nat := (match r.filter with | some f => f.1 | none => r.handler, r.last)

def tidy (code : List (Nat × Instr × Nat)) : List Region → Bool
  | [] => true
  | r :: rest =>
    closed code r.start r.stop (some r.start) true && closed code r.handler r.last none r.catches.isSome &&
    decide (r.start < r.stop ∧ 0 < r.own.1 ∧ r.handler < r.last ∧ (r.stop ≤ r.own.1 ∨ r.last ≤ r.start)) &&
    rest.all (fun s =>
      nested (r.start, r.stop) (s.start, s.stop) && nested (r.start, r.stop) s.own &&
      nested r.own (s.start, s.stop) && nested r.own s.own &&
      -- An inner `try` comes first.
      ((r.start, r.stop) == (s.start, s.stop) || !decide (r.start ≤ s.start ∧ s.stop ≤ r.stop))) &&
    tidy code rest

/-- Whether `endfinally` stands only in a `finally` itself, not in a region inside of it, and `rethrow` only in a `catch` and in no other handler inside of it.
    `endfilter` is the last instruction of a filter. -/
def placed (code : List (Nat × Instr × Nat)) (regions : List Region) : Bool := code.all fun (o, i, next) =>
  let within (a b : Nat) : Bool := decide (a ≤ o ∧ o < b)
  let covers (r : Region) (a b : Nat) : Bool := decide (a ≤ r.handler ∧ r.last ≤ b)
  match i with
  | .endfinally => regions.any fun r => r.catches.isNone && within r.handler r.last &&
      regions.all fun s => (!within s.start s.stop || covers r s.start s.stop) && (!within s.handler s.last || covers r s.handler s.last)
  | .rethrow => regions.any fun r => r.catches.isSome && within r.handler r.last && regions.all fun s => !within s.handler s.last || covers r s.handler s.last
  | .endfilter => regions.any fun r => r.filters o && next == r.handler
  | _ => true

/-! ## Exception filters (ADR-37)

The runtime runs the filters in a first pass, before any `finally` between the exception and the handler (ECMA-335 I.12.4.2.5). The model runs a filter when the
search comes to it, behind those `finally` blocks, and it runs it once where the runtime may run it again. Nobody can tell the two apart if the filter
only reads what no such `finally` stores to, and stores to nothing that is read elsewhere. So it may contain only what `Instr.quiet` allows: no heap, no static field
and no call. -/

/-- What the filter reads of the frame, and what an instruction stores to, by `Address.slot`. The address of a variable counts as both. -/
def Instr.asks : Instr → Option Nat
  | .core (.ldarg n) => some (Address.arg n).slot
  | .ldloc n => some (Address.loc n).slot
  | .address (.arg n) => some (Address.arg n).slot
  | .address (.loc n) => some (Address.loc n).slot
  | _ => none

def Instr.sets : Instr → Option Nat
  | .starg n => some (Address.arg n).slot
  | .stloc n => some (Address.loc n).slot
  | .address (.arg n) => some (Address.arg n).slot
  | .address (.loc n) => some (Address.loc n).slot
  | _ => none

def Instr.quiet : Instr → Bool
  | .core .ret => false
  | .core _ | .ldloc _ | .stloc _ | .ldnull | .neg | .not | .convI4 | .convOvfI4 | .num _ | .shift _ | .conv _ | .convOvf _ _ | .flagUn _ | .bcmpUn _ _ | .switch _ | .endfilter => true
  | _ => false

def between (code : List (Nat × Instr × Nat)) (start stop : Nat) : List (Nat × Instr × Nat) := code.filter fun e => decide (start ≤ e.1 ∧ e.1 < stop)

/-- Finds the type of a filter: C# starts it with `isinst T; dup; brtrue body; pop; ldc.i4.0; br end`, and `end` is the `endfilter`. A `catch when` without a type
    starts with `pop`; it has the type 0, which no table of metadata has and which every exception is of. -/
def readFilter (code : List (Nat × Instr × Nat)) (r : Region) : Option Region := match r.filter with
  | none => some r
  | some (block, _) => match between code block r.handler with
    | (_, .isinst t, _) :: (_, .core .dup, _) :: (_, .core (.brtrue body), _) :: (_, .core .pop, _) :: (_, .core (.ldcI4 z), _) :: (_, .core (.br e), next) :: _ =>
      if t ≠ 0 ∧ z = 0 ∧ body = next ∧ code.contains (e, .endfilter, r.handler) then some { r with catches := some t, filter := some (block, body) } else none
    | (_, .core .pop, _) :: _ => some { r with catches := some 0, filter := some (block, block) }
    | _ => none

/-- Whether every path through these instructions stores to the local variable before it reads it. `at` are the offsets a path has come to without a store;
    all jumps lead forward. -/
def setFirst (n : Nat) : List Nat → List (Nat × Instr × Nat) → Bool
  | _, [] => true
  | at', (o, i, next) :: rest =>
    if at'.contains o then
      if i = .ldloc n then false else if i = .stloc n then setFirst n at' rest
      else setFirst n (i.targets ++ (if endsBlock i then at' else next :: at')) rest
    else setFirst n at' rest

/-- Whether nothing but this filter can tell whether it has stored to the local variable: any other load of it, in this or in another filter, comes after a store
    there, and one outside of the filters directly behind a store. -/
def unseen (code : List (Nat × Instr × Nat)) (regions : List Region) (jumped : List Nat) (n : Nat) : Bool :=
  regions.all (fun r => r.filter.all fun f => setFirst n [f.2] (between code f.2 r.handler)) &&
  code.all (fun (o, i, _) => i != .address (.loc n) &&
    (i != .ldloc n || regions.any (·.filters o) || (!jumped.contains o && code.any fun (_, j, next) => j == .stloc n && next == o)))

/-- Whether the runs of a `finally` between an exception in the `try` and the handler leave alone what the filter reads. -/
def undisturbed (code : List (Nat × Instr × Nat)) (regions : List Region) (r : Region) (body : List (Nat × Instr × Nat)) : Bool :=
  let inside (n : Nat) : Bool := decide (r.start ≤ n ∧ n < r.stop)
  regions.all fun s => s.catches.isSome || !(decide (r.start ≤ s.start ∧ s.stop ≤ r.stop) || inside s.handler) ||
    (between code s.handler s.last).all fun (_, i, _) => i.sets.all fun v => body.all fun (_, j, _) => j.asks != some v

/-- What lies on the stack between the instructions of a type test. -/
inductive OnTop where
  | nothing | exception | answer | null
  deriving DecidableEq

/-- Puts `caughtIs` in place of a type test of the exception, which `name` holds. Its answer is 0 where IL has null and 1 elsewhere; so it may only be asked for null,
    at once, and that null becomes 0. Everything else that a filter may not contain is `none`. -/
def markTests (jumped : List Nat) (name : Option Nat) : OnTop → List (Nat × Instr × Nat) → Option (List (Nat × Instr × Nat))
  | .nothing, [] => some []
  | _, [] => none
  | asked, (o, i, next) :: rest =>
    let to (i : Instr) (asked : OnTop) := (markTests jumped name asked rest).map ((o, i, next) :: ·)
    if asked ≠ .nothing ∧ jumped.contains o then none else
    match asked, i with
    | .exception, .isinst t => if t = 0 then none else to (.caughtIs t) .answer
    | .answer, .ldnull => to (.core (.ldcI4 0)) .null
    | .answer, .core (.brtrue t) => to (.core (.brtrue t)) .nothing
    | .answer, .core (.brfalse t) => to (.core (.brfalse t)) .nothing
    | .null, .flagUn .gt => to (.flagUn .gt) .nothing
    | .null, .core (.binop .ceq) => to (.core (.binop .ceq)) .nothing
    | .nothing, .ldloc n => if name = some n then to .ldnull .exception else to (.ldloc n) .nothing
    | .nothing, i => if i.quiet && (i.sets.isNone || i.sets != name.map (2 * ·)) then to i .nothing else none
    | _, _ => none

/-- The filter as the model runs it. The exception lies on the stack; it is dropped, kept in a local variable for type tests, or tested at once. -/
def markBody (jumped : List Nat) : List (Nat × Instr × Nat) → Option (List (Nat × Instr × Nat))
  | (o, .core .pop, next) :: rest => (markTests jumped none .nothing rest).map ((o, .core .pop, next) :: ·)
  | (o, .stloc n, next) :: rest => (markTests jumped (some n) .nothing rest).map ((o, .core .pop, next) :: ·)
  | (o, .isinst t, next) :: rest => if t = 0 then none else (markTests jumped none .answer rest).map ((o, .caughtIs t, next) :: ·)
  | _ => none

/-- The code with every filter as the model runs it, or `none` if one of them is not what it describes. -/
def markFilters (code : List (Nat × Instr × Nat)) (regions : List Region) : Option (List (Nat × Instr × Nat)) :=
  let jumped := code.flatMap (·.2.1.targets)
  regions.foldlM (init := code) fun done r => match r.filter with
    | none => some done
    | some (block, start) => do
      let body := between code start r.handler
      let within (n : Nat) : Bool := decide (block ≤ n ∧ n < r.handler)
      if closed code block r.handler none false
          && regions.all (fun s => s == r || !(within s.start || within s.own.1 || within s.handler))
          && body.all (fun (o, i, _) => i.targets.all (decide <| o < ·))
          && body.all (fun (_, i, _) => match i with | .stloc n => unseen code regions jumped n | _ => true)
          && undisturbed code regions r body then
        let marked ← markBody jumped body
        some (done.filter (fun e => decide (e.1 < start)) ++ marked ++ done.filter fun e => decide (r.handler ≤ e.1))
      else none

/-! ## `lock` (ADR-27)

A run is that of one thread. For it `Monitor.Enter` only checks for null, and `Monitor.Exit` does nothing if the run has entered before. The second holds in the code
that C# makes for `lock`, and only there the two calls get a meaning. -/

/-- Whether the region is what C# makes for `lock`: the local variable with the object, and the one that says whether it was entered. -/
def lockOf (externals : List (Nat × External)) (code : List (Nat × Instr × Nat)) (r : Region) : Option (Nat × Nat) :=
  let calls (t : Nat) (e : External) : Bool := assoc externals t == some e
  let part (a b : Nat) := code.filter fun e => decide (a ≤ e.1 ∧ e.1 < b)
  match r.catches, part r.start r.stop, (part r.handler r.last).filter (·.2.1 != .core .nop), (code.filter fun e => decide (e.2.2 ≤ r.start)).reverse with
  | none, (s, .ldloc o, a) :: (a', .address (.loc t), b) :: (b', .call enter, _) :: rest,
      [(_, .ldloc t', _), (_, .core (.brfalse f), _), (_, .ldloc o', _), (l, .call leave, _), (e, .endfinally, _)], (_, .stloc t'', n) :: (_, .core (.ldcI4 z), n') :: _ =>
    if calls enter .monitorEnter && calls leave .monitorExit && t == t' && t == t'' && o == o' && o != t && decide (l < f ∧ f ≤ e) && z == 0 && n == r.start && s == r.start && a == a' && b == b'
        && n' + 1 ≤ n && rest.all (fun e => ![.stloc o, .stloc t, .address (.loc o), .address (.loc t)].contains e.2.1)
        && code.all (fun e => !(e.2.1.targets.any fun q => decide (n' ≤ q ∧ q ≤ b)))
        then some (o, t) else none
  | _, _, _, _ => none

/-- `Enter` throws for null and then notes that it was entered; the seven bytes of the two instructions are four instructions then. `Exit` drops its argument. -/
def markLock (r : Region) (taken : Nat) : List (Nat × Instr × Nat) → List (Nat × Instr × Nat)
  | (o, .address (.loc t), n) :: (o', .call m, n') :: rest =>
    if t = taken ∧ r.guards o then (o, .core (.brtrue (o' + 1)), o') :: (o', .throwNew .argumentNull, o' + 1) :: (o' + 1, .core (.ldcI4 1), o' + 2) :: (o' + 2, .stloc t, n') :: markLock r taken rest
    else (o, .address (.loc t), n) :: markLock r taken ((o', .call m, n') :: rest)
  | (o, .call m, n) :: rest => (o, if r.handler ≤ o ∧ o < r.last then .core .pop else .call m, n) :: markLock r taken rest
  | e :: rest => e :: markLock r taken rest
  | [] => []

def markLocks (i : Image) (c : Code) : List (Nat × Instr × Nat) :=
  c.regions.foldl (init := c.instrs) fun done r => match lockOf i.externals c.instrs r with
    | some (_, taken) => markLock r taken done
    | none => done

/-! ## `foreach` over a list (ADR-80)

The enumerator of a list is the list and two numbers here: the variable of the enumerator holds the list, and two variables behind those of the method hold how many entries the loop has gone
through and how many the list had at the start. The image has three methods with the tokens of the members: `GetEnumerator` gives the number of entries, `MoveNext` throws if it is another one now,
and otherwise gives the next number or 0 at the end, and `get_Current` gives the entry with this number. That is what .NET does as long as a list only gets longer, and as long as nobody else sees
the enumerator. So the calls get a meaning only in the code that C# makes for `foreach`, and a program that can change a list in another way and goes through one is none at all (`Image.keepsLists`). -/

/-- Whether a call of this can change a list in another way than to make it longer. No case for everything else: who adds one has to say it. -/
def External.changesList : External → Bool
  | .objectInit | .delegateNew | .delegateInvoke _ _ | .exception _ _ | .listCount | .listItem _ _ | .sequenceLength | .sequenceItem _ | .comparerNew | .sequenceEqual | .reverseInts | .iteratorEqual
  | .monitorEnter | .monitorExit | .join _ | .joinAll | .character _ | .ask _ | .tryGet _ | .decimal _ | .invariant | .nameOf
  | .eachStart | .eachNext | .eachEntry | .eachEnd | .big _ | .builder _ | .opaque _ _ | .sequenceNew _ _ => false
  | .sequenceAdd _ => true

def External.isEach : External → Bool
  | .eachStart | .eachNext | .eachEntry | .eachEnd => true
  | _ => false

/-- .NET counts the changes of a list, and `MoveNext` throws after one. The model has the number of entries instead, which tells only whether the list got longer. The change can be in any method and under any name of the list, so this is about the whole program. -/
def Image.keepsLists (i : Image) : Bool := !(i.externals.any (·.2.isEach) && i.externals.any (·.2.changesList))

/-- Where a jump leads, and where a handler or a filter starts. -/
def entered (c : Code) : List Nat := c.instrs.flatMap (·.2.1.targets) ++ c.regions.flatMap fun r => r.handler :: (r.filter.map fun f => [f.1, f.2]).getD []

/-- The variable on which an enumerator is asked: its address for the one of `List<T>`, a struct, and its value for the one of an interface. -/
def Instr.holder : Instr → Option Nat
  | .address (.loc e) | .ldloc e => some e
  | _ => none

def Instr.calls : Instr → Option Nat
  | .call t | .callvirt t => some t
  | _ => none

/-- The variables that an enumerator is stored to directly behind `GetEnumerator`. -/
def enumerators (i : Image) (m : Method) (code : List (Nat × Instr × Nat)) : List Nat :=
  let stored := (code.zip code.tail).filterMap fun
    | ((_, .callvirt t, _), (_, .stloc e, _)) => if assoc i.externals t = some .eachStart then some e else none
    | _ => none
  (List.range m.locals.length).filter stored.contains

/-- What the code of `foreach` at the start of this list becomes, and how many instructions it replaces. `numbers` are the variables with the two numbers for that of an enumerator. Nothing may
    jump between the instructions. `MoveNext` is asked only until it says no (`fresh`). `get_Current` has an entry only where `MoveNext` has found one: it is asked only at the start of the body, to
which only `MoveNext` leads (`found`). -/
def eachAt (i : Image) (jumped : List Nat) (numbers : Nat → Option (Nat × Nat)) (fresh : Nat → Nat → Nat → Bool) (found : Nat → Nat → Bool) : List (Nat × Instr × Nat) → Option (List (Nat × Instr × Nat) × Nat)
  | (o, .callvirt t, _) :: (o1, .stloc e, n) :: _ => match numbers e, decide (assoc i.externals t = some .eachStart ∧ !jumped.contains o1) with
    | some (p, count), true => some ([(o, .core .dup, o + 1), (o + 1, .callvirt t, o + 2), (o + 2, .stloc count, o + 3), (o + 3, .core (.ldcI4 0), o + 4), (o + 4, .stloc p, o1), (o1, .stloc e, n)], 2)
    | _, _ => none
  | (o, h, _) :: (o1, a, n1) :: rest => match h.holder with
    | none => none
    | some e => match numbers e with
      | none => none
      | some (p, count) => if jumped.contains o1 then none else match a.calls, a, rest with
        | some t, _, _ => match assoc i.externals t, rest with
          | some .eachNext, (o2, .core (.brtrue _), _) :: (_, .leave out, _) :: _ => if jumped.contains o2 || !fresh o e out then none else
            some ([(o, .ldloc e, o1), (o1, .ldloc p, o1 + 1), (o1 + 1, .ldloc count, o1 + 2), (o1 + 2, .call t, o1 + 3), (o1 + 3, .core .dup, o1 + 4), (o1 + 4, .stloc p, n1)], 2)
          | some .eachEntry, _ => if found o e then some ([(o, .ldloc e, o1), (o1, .ldloc p, o1 + 1), (o1 + 1, .call t, n1)], 2) else none
          | _, _ => none
        -- `((IDisposable)e).Dispose()` of the struct does nothing.
        | none, .address (.typed _), (o2, .callvirt t, n) :: _ =>
          if assoc i.externals t = some .eachEnd ∧ !jumped.contains o2 then some ([(o, .ldloc e, o1), (o1, .core .nop, o2), (o2, .core .pop, n)], 3) else none
        -- `if (e != null) e.Dispose()` does nothing for the enumerator of a list. Without optimisation a `nop` stands behind the call.
        | none, .core (.brfalse f), (o2, .ldloc e', o3) :: (o3', .callvirt t, n) :: after =>
          if assoc i.externals t = some .eachEnd ∧ e' = e ∧ !jumped.contains o2 ∧ !jumped.contains o3' ∧ (f = n ∨ after.head? = some (n, .core .nop, f)) then
            some ([(o, .ldloc e, o1), (o1, .core .pop, o2), (o2, .ldloc e, o3), (o3', .core .pop, n)], 4) else none
        | _, _, _ => none
  | _ => none

/-- Every other use of one of these variables or members is no valid code. `Dispose` is that of any class. -/
def leftEach (i : Image) (own : Nat → Bool) (instr : Instr) : Instr :=
  let uses : Bool := match instr with
    | .ldloc n | .stloc n | .address (.loc n) => own n
    | .call t | .callvirt t | .newobj t | .ldftn t => (assoc i.externals t).any fun e => e.isEach && e != .eachEnd
    | _ => false
  if uses then .address (.typed 0) else instr

def markEachFrom (i : Image) (jumped : List Nat) (numbers : Nat → Option (Nat × Nat)) (fresh : Nat → Nat → Nat → Bool) (found : Nat → Nat → Bool) (own : Nat → Bool) : Nat → List (Nat × Instr × Nat) → List (Nat × Instr × Nat)
  | 0, _ | _, [] => []
  | fuel + 1, e :: rest => match eachAt i jumped numbers fresh found (e :: rest) with
    | some (new, count) => new ++ markEachFrom i jumped numbers fresh found own fuel (rest.drop (count - 1))
    | none => (e.1, leftEach i own e.2.1, e.2.2) :: markEachFrom i jumped numbers fresh found own fuel rest

/-- Whether this offset lies in a `try` with a `finally` that is entered only directly behind a new enumerator in the variable, and `out` leads out of every region that starts there. No other enumerator
    is stored to the variable in them. So whoever leaves comes back with another enumerator only. An enumerator that has come to its end stays there, and the number 0 would begin again. -/
def leavesAtEnd (i : Image) (c : Code) (jumped : List Nat) (o e out : Nat) : Bool := (c.instrs.zip c.instrs.tail).any fun
  | ((_, .callvirt t, _), (_, .stloc e', start)) =>
    let own := c.regions.filter (·.start == start)
    assoc i.externals t == some .eachStart && e' == e && !jumped.contains start && own.any (fun r => r.catches.isNone && r.guards o) && own.all fun r =>
      !(r.guards out || decide (r.handler ≤ out ∧ out < r.last)) && c.instrs.all fun (o', i, _) => !(r.guards o' && i == .stloc e)
  | _ => false

/-- Whether the only way to this offset is the `brtrue` directly behind `MoveNext` on this variable. -/
def onlyFound (i : Image) (c : Code) (jumped : List Nat) (at' e : Nat) : Bool :=
  let asked := (c.instrs.zip (c.instrs.tail.zip c.instrs.tail.tail)).filterMap fun
    | ((_, h, _), (o1, a, _), (o2, _, _)) => if h.holder = some e ∧ (a.calls.bind (assoc i.externals)) = some .eachNext ∧ !jumped.contains o1 ∧ !jumped.contains o2 then some o2 else none
  at' != 0 && c.instrs.all (fun (o, i, next) => (!i.targets.contains at' || i == .core (.brtrue at') && asked.contains o) && (next != at' || endsBlock i)) &&
    c.regions.all fun r => r.handler != at' && r.filter.all fun f => f.1 != at' && f.2 != at'

/-- `foreach` over a list, and the code as it is without one. Behind the variables of the method the extractor has put one for each enumerator with the number of entries gone through, and then one for each with the
    length at the start. -/
def markEach (i : Image) (m : Method) (c : Code) : Code :=
  if !i.externals.any (·.2.isEach) then c else
  let es := enumerators i m c.instrs
  let first := m.locals.length - 2 * es.length
  let es := if m.locals.drop first = List.replicate (2 * es.length) .int32 then es else []
  let numbers (e : Nat) : Option (Nat × Nat) := (es.idxOf? e).map fun k => (first + k, first + es.length + k)
  let jumped := entered c
  let own (n : Nat) : Bool := es.contains n || decide (!es.isEmpty ∧ first ≤ n)
  { c with maxStack := if es.isEmpty then c.maxStack else c.maxStack + 2, instrs := markEachFrom i jumped numbers (leavesAtEnd i c jumped) (onlyFound i c jumped) own c.instrs.length c.instrs }

/-- The code of every method that has a body. An abstract one has none; to run it is `stuck`. -/
def loadAll (i : Image) : List Method → Option (List (Nat × Code))
  | [] => some []
  | m :: rest => if m.body = [] then loadAll i rest else do
    let c ← decode m.localsToken m.locals m.body
    let c := { c with regions := ← c.regions.mapM (readFilter c.instrs) }
    if tidy c.instrs c.regions && placed c.instrs c.regions then
      let c := { c with instrs := ← markFilters c.instrs c.regions }
      let c := markEach i m c
      let cs ← loadAll i rest
      pure ((m.token, { c with instrs := markTexts i (markConstants i (markAddresses i m (markPlaces m (markNames i (c.instrs.flatMap (·.2.1.targets)) (markTries i (c.instrs.flatMap (·.2.1.targets)) (markStatics i (markLocks i c))))))) }) :: cs)
    else none

/-- The exception of `throw new E(…)` if the code starts with it or with the last of its arguments: `n` literals have been pushed. The arguments before
    them lie on the stack, which `Program.valid` checks; the code has read them, and what they are does not matter. -/
def thrownBy (externals : List (Nat × External)) : Nat → List (Nat × Instr × Nat) → Option Exn
  | n, (_, .ldstr _, _) :: rest | n, (_, .ldnull, _) :: rest => thrownBy externals (n + 1) rest
  | n, (_, .call t, _) :: rest => if isText t then thrownBy externals (n + 1) rest else none
  | n, (_, .newobj t, _) :: (_, .throw, _) :: _ => match assoc externals t with
    | some (.exception e params) => if n ≤ params then some e else none
    | _ => none
  | _, _ => none

/-- Puts `throwNew` where a `throw new E(…)` starts, or where its last arguments do that are literals. Strings and the objects of .NET are otherwise outside
    the model; here nothing can happen between this place and the `throw`. -/
def markThrows (externals : List (Nat × External)) : List (Nat × Instr × Nat) → List (Nat × Instr × Nat)
  | [] => []
  | (o, i, n) :: rest => (match thrownBy externals 0 ((o, i, n) :: rest) with
      | some e => (o, .throwNew e, n)
      | none => (o, i, n)) :: markThrows externals rest

/-! ## The texts of the program and its rule (ADR-31) -/

/-- The bytes of a number, the lowest first. -/
def bytesOf : Nat → Nat → List Nat
  | 0, _ => []
  | k + 1, n => n % 256 :: bytesOf k (n / 256)

/-- Every text has a number of 96 bits with its first character on top, and each number is higher than the one before. So no two texts have the same (`ordered_same` in `Numbers.lean`). -/
def ordered : List (Nat × List Nat) → Bool
  | [] => true
  | (n, units) :: rest => decide (n < 2 ^ 96) && n / 2 ^ 80 == units.headD 0 && decide (units.length < 2 ^ 31) && units.all (· < 65536) &&
      (match rest with | [] => true | (m, _) :: _ => decide (n < m)) && ordered rest

/-- The number that these code units say in decimal. -/
def saidBy (units : List Nat) : Int :=
  let value (digits : List Nat) : Nat := digits.foldl (fun n d => 10 * n + (d - 48)) 0
  if units.headD 0 = 45 then -(value units.tail : Int) else value units

/-- A text that is the decimal one of a `long` has the number `decimal` gives it, and no other text has a number of this form (ADR-71): see `literal_same` in `Numbers.lean`. -/
def marksDecimal (text : Nat × List Nat) : Bool :=
  let n := saidBy text.2
  if text.2.length ≤ 20 ∧ -9223372036854775808 ≤ n ∧ n ≤ 9223372036854775807 ∧ text.2 = decimalUnits n then (text.1 : Int) == (decimal (.ofInt 64 n)).1
  else text.1 / 2 ^ 64 % 2 ^ 16 != 1

/-- What the method that stands for a literal begins with, behind a header of one byte: the call of the constant that is the number, and `ldc.i4` with the length. -/
def saysText (i : Image) (body : List Nat) (n length : Nat) : Bool :=
  match body with
  | _ :: 0x28 :: b0 :: b1 :: b2 :: b3 :: rest =>
    let token := b0 + 256 * (b1 + 256 * (b2 + 256 * b3))
    (i.method token).isNone && assoc i.externals token == some (.big (.const n)) && rest.take 5 == 0x20 :: bytesOf 4 length
  | _ => false

/-- The method that stands for a literal says the number and the length of a text of the table. -/
def namesTexts (i : Image) : Bool :=
  ordered i.literals && i.literals.all marksDecimal && i.methods.all fun m => !isText m.token || i.literals.any fun (n, units) => saysText i m.body n units.length

/-- The program of an image, if every body lies within the profile. -/
def load (image : Image) : Option Program := if !(namesTexts image && image.keepsLists) then none else (loadAll image image.methods).bind fun codes =>
  some ⟨image, codes.map fun (t, c) => (t, { c with instrs := markThrows image.externals c.instrs })⟩

end Selvage.Program
