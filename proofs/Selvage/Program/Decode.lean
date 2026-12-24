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
  | 0x8E :: r => some (.ldlen, off + 1, r)
  | 0x94 :: r => some (.ldelemI4, off + 1, r)
  | 0x96 :: r => some (.ldelemI8, off + 1, r)
  | 0x9A :: r => some (.ldelemRef, off + 1, r)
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
  | 0xFE :: 0x03 :: r => some (.flagUn .gt, off + 2, r)
  | 0xFE :: 0x05 :: r => some (.flagUn .lt, off + 2, r)
  | 0xFE :: 0x06 :: b0 :: b1 :: b2 :: b3 :: r => withToken .ldftn (off + 6) b0 b1 b2 b3 r
  | 0xFE :: 0x15 :: b0 :: b1 :: b2 :: b3 :: r => withToken (fun _ => .address .init) (off + 6) b0 b1 b2 b3 r
  | bytes => (Cil.decodeOne off bytes).map fun (i, next, rest) => (.core i, next, rest)

def decodeCode : Nat → Nat → List Nat → Option (List (Nat × Instr × Nat))
  | _, _, [] => some []
  | 0, _, _ :: _ => none
  | fuel + 1, off, bytes@(_ :: _) => do
    let (i, next, rest) ← decodeOne off bytes
    let tail ← decodeCode fuel next rest
    pure ((off, i, next) :: tail)

/-- A method body with its header (ECMA-335 II.25.4). `localsToken` and `locals` come from the table. -/
def decode (localsToken : Nat) (locals : List Kind) (body : List Nat) : Option Code :=
  if body.all (· < 256) then
    match body with
    | h :: code =>
      if h % 4 = 2 then
        if code.length = h / 4 ∧ localsToken = 0 ∧ locals = [] then (decodeCode code.length 0 code).map fun c => ⟨8, c⟩ else none
      else if h % 4 = 3 then
        match code with
        | f1 :: s0 :: s1 :: c0 :: c1 :: c2 :: c3 :: t0 :: t1 :: t2 :: t3 :: il =>
          let flags := h + 256 * (f1 % 16)
          if f1 / 16 = 3 ∧ flags % 16 = 3 ∧ (flags / 8) % 2 = 0 ∧ uLE [t0, t1, t2, t3] = localsToken
              ∧ (localsToken = 0 → locals = []) ∧ (locals = [] ∨ (flags / 16) % 2 = 1) ∧ il.length = uLE [c0, c1, c2, c3] then
            (decodeCode il.length 0 il).map fun c => ⟨uLE [s0, s1], c⟩
          else none
        | _ => none
      else none
    | [] => none
  else none

/-! ## Addresses (ADR-20)

The model has no addresses. A `Nullable<T>` that has a value is a reference to an object that nothing changes, one without is null. IL calls
its methods on the address of the variable; where the call directly follows, that is the same as passing the value. -/

/-- The offsets to which an instruction jumps. -/
def Instr.targets : Instr → List Nat
  | .core (.br t) | .core (.brfalse t) | .core (.brtrue t) | .core (.bcmp _ t) | .bcmpUn _ t => [t]
  | .switch ts => ts
  | _ => []

/-- What can stand between the address of a new value and the call of its constructor: no jump, no end and no other new value. -/
def Instr.goesOn : Instr → Bool
  | .core .ret | .throw | .address (.loc _) | .address .init => false
  | i => i.targets == []

/-- The value the variable has where the address was asked for. -/
def Address.value : Address → Option Instr
  | .arg n => some (.core (.ldarg n))
  | .loc n => some (.ldloc n)
  | .field t => some (.ldfld t)
  | .init => none

/-- `new T?(v)` in place, behind the address of the local variable `n`: makes the value and stores it. Null has stood on the stack for the
    address. The five bytes of the call are three instructions then. -/
def storeNew (constructors jumped : List Nat) (n : Nat) : List (Nat × Instr × Nat) → Option (List (Nat × Instr × Nat))
  | [] => none
  | (o, i, next) :: rest => if jumped.contains o then none else match i with
    | .call t => if constructors.contains t then some ((o, .newobj t, o + 1) :: (o + 1, .stloc n, o + 2) :: (o + 2, .dropTarget, next) :: rest)
      else (storeNew constructors jumped n rest).map ((o, i, next) :: ·)
    | i => if i.goesOn then (storeNew constructors jumped n rest).map ((o, i, next) :: ·) else none

def markNew (constructors jumped : List Nat) : List (Nat × Instr × Nat) → List (Nat × Instr × Nat)
  | [] => []
  | (o, i, next) :: rest =>
    let rest := markNew constructors jumped rest
    match i with
    | .address (.loc n) => match storeNew constructors jumped n rest with
      | some stored => (o, .target, next) :: stored
      | none => (o, i, next) :: rest
    | _ => (o, i, next) :: rest

/-- Whether a described method reads the value whose address was just asked for: at once, or after a constant as its argument. -/
def readsNext (readers jumped : List Nat) : List (Nat × Instr × Nat) → Bool
  | [] => false
  | (o, i, _) :: rest => !jumped.contains o && match i with
    | .call t => readers.contains t
    | .core (.ldcI4 _) | .core (.ldcI8 _) | .core .convI8 => readsNext readers jumped rest
    | _ => false

/-- `x = null` in place: `initobj` directly behind the address. For a field its object stays on the stack, and the six bytes of `initobj` are two
    instructions then. -/
def markEmpty (jumped : List Nat) : List (Nat × Instr × Nat) → List (Nat × Instr × Nat)
  | (o, .address a, n) :: (o', .address .init, n') :: rest =>
    if jumped.contains o' then (o, .address a, n) :: (o', .address .init, n') :: markEmpty jumped rest else
    match a with
    | .arg i => (o, .noValue, n) :: (o', .starg i, n') :: markEmpty jumped rest
    | .loc i => (o, .noValue, n) :: (o', .stloc i, n') :: markEmpty jumped rest
    | .field t => (o, .core .nop, n) :: (o', .noValue, o' + 1) :: (o' + 1, .stfld t, n') :: markEmpty jumped rest
    | .init => (o, .address .init, n) :: (o', .address .init, n') :: markEmpty jumped rest
  | e :: rest => e :: markEmpty jumped rest
  | [] => []

/-- Resolves the addresses whose use directly follows. What is left is no valid code: an address nobody resolves, and a described method
    that is called on anything but an address. -/
def markReads (readers constructors jumped : List Nat) : Bool → List (Nat × Instr × Nat) → List (Nat × Instr × Nat)
  | _, [] => []
  | asked, (o, i, next) :: rest =>
    let (i, after) := match i, asked with
      | .address a, _ => match a.value with
        | some v => if readsNext readers jumped rest then (v, true) else (i, false)
        | none => (i, false)
      | .call _, true => (i, false)
      | .call t, _ => (if readers.contains t || constructors.contains t then .address .init else i, false)
      | .core (.ldcI4 _), true | .core (.ldcI8 _), true | .core .convI8, true => (i, true)
      | _, _ => (i, false)
    (o, i, next) :: markReads readers constructors jumped after rest

def markAddresses (i : Image) (code : List (Nat × Instr × Nat)) : List (Nat × Instr × Nat) :=
  if i.optionals.isEmpty then code else
  let (constructors, readers) := (i.methods.filter fun m => i.optionals.contains m.owner).partition (·.returns.isNone)
  let jumped := code.flatMap (·.2.1.targets)
  markReads (readers.map (·.token)) (constructors.map (·.token)) jumped false (markNew (constructors.map (·.token)) jumped (markEmpty jumped code))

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
is the call of that method. No method of the assembly has the token of a field. -/
def markConstants (i : Image) (code : List (Nat × Instr × Nat)) : List (Nat × Instr × Nat) :=
  code.map fun
    | (o, .ldsfld t, n) => (o, if (i.method t).isSome then .call t else .ldsfld t, n)
    | e => e

/-- The code of every method that has a body. An abstract one has none; to run it is `stuck`. -/
def loadAll (i : Image) : List Method → Option (List (Nat × Code))
  | [] => some []
  | m :: rest => if m.body = [] then loadAll i rest else do
    let c ← decode m.localsToken m.locals m.body
    let cs ← loadAll i rest
    pure ((m.token, { c with instrs := markTexts i (markConstants i (markAddresses i c.instrs)) }) :: cs)

/-- The exception of `throw new E(…)` if the code starts with it: `n` literals have been pushed. -/
def thrownBy (externals : List (Nat × External)) : Nat → List (Nat × Instr × Nat) → Option Exn
  | n, (_, .ldstr _, _) :: rest | n, (_, .ldnull, _) :: rest => thrownBy externals (n + 1) rest
  | n, (_, .call t, _) :: rest => if isText t then thrownBy externals (n + 1) rest else none
  | n, (_, .newobj t, _) :: (_, .throw, _) :: _ => match assoc externals t with
    | some (.exception e params) => if params = n then some e else none
    | _ => none
  | _, _ => none

/-- Puts `throwNew` where a `throw new E(…)` starts. Strings and the objects of .NET are otherwise outside the model; here
    nothing can happen between the first literal and the `throw`. -/
def markThrows (externals : List (Nat × External)) : List (Nat × Instr × Nat) → List (Nat × Instr × Nat)
  | [] => []
  | (o, i, n) :: rest => (match thrownBy externals 0 ((o, i, n) :: rest) with
      | some e => (o, .throwNew e, n)
      | none => (o, i, n)) :: markThrows externals rest

/-- The program of an image, if every body lies within the profile. -/
def load (image : Image) : Option Program := (loadAll image image.methods).map fun codes =>
  ⟨image, codes.map fun (t, c) => (t, { c with instrs := markThrows image.externals c.instrs })⟩

end Selvage.Program
