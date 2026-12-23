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
  | 0x10 :: i :: r => some (.starg i, off + 2, r)
  | 0x11 :: i :: r => some (.ldloc i, off + 2, r)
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
  | 0x65 :: r => some (.neg, off + 1, r)
  | 0x69 :: r => some (.convI4, off + 1, r)
  | 0x6F :: b0 :: b1 :: b2 :: b3 :: r => withToken .callvirt (off + 5) b0 b1 b2 b3 r
  | 0x72 :: _ :: _ :: _ :: _ :: r => some (.ldstr, off + 5, r)
  | 0x73 :: b0 :: b1 :: b2 :: b3 :: r => withToken .newobj (off + 5) b0 b1 b2 b3 r
  | 0x7A :: r => some (.throw, off + 1, r)
  | 0x7B :: b0 :: b1 :: b2 :: b3 :: r => withToken .ldfld (off + 5) b0 b1 b2 b3 r
  | 0x7D :: b0 :: b1 :: b2 :: b3 :: r => withToken .stfld (off + 5) b0 b1 b2 b3 r
  | 0x7E :: b0 :: b1 :: b2 :: b3 :: r => withToken .ldsfld (off + 5) b0 b1 b2 b3 r
  | 0x80 :: b0 :: b1 :: b2 :: b3 :: r => withToken .stsfld (off + 5) b0 b1 b2 b3 r
  | 0x8E :: r => some (.ldlen, off + 1, r)
  | 0x94 :: r => some (.ldelemI4, off + 1, r)
  | 0x96 :: r => some (.ldelemI8, off + 1, r)
  | 0x9A :: r => some (.ldelemRef, off + 1, r)
  | 0xB7 :: r => some (.convOvfI4, off + 1, r)
  | 0xFE :: 0x03 :: r => some (.flagUn .gt, off + 2, r)
  | 0xFE :: 0x05 :: r => some (.flagUn .lt, off + 2, r)
  | 0xFE :: 0x06 :: b0 :: b1 :: b2 :: b3 :: r => withToken .ldftn (off + 6) b0 b1 b2 b3 r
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

/-- The code of every method that has a body. An abstract one has none; to run it is `stuck`. -/
def loadAll : List Method → Option (List (Nat × Code))
  | [] => some []
  | m :: rest => if m.body = [] then loadAll rest else do
    let c ← decode m.localsToken m.locals m.body
    let cs ← loadAll rest
    pure ((m.token, c) :: cs)

/-- The program of an image, if every body lies within the profile. -/
def load (image : Image) : Option Program := (loadAll image.methods).map fun codes => ⟨image, codes⟩

end Selvage.Program
