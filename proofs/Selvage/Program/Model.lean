import Selvage.Cil
import Selvage.Program.Finite

/-!
# Semantics of programs with objects (ADR-05)

The model of ADR-04 runs one method on integers. This one runs a method together with every method of
the same assembly it can reach, on a heap of objects. Arithmetic, comparisons and constants are those
of `Selvage.Cil.Semantics`; they are used here, not written down a second time. New are references,
local variables, fields, calls, `newobj` and delegates (ECMA-335 Partition III, 3 and 4).

An `Image` is what the extractor read out of the assembly: the bytes of the bodies, and a table that says
what the metadata tokens in them name. What the table does not describe ends in `stuck`, so that no
proof can rely on it. In particular:

- a call is run, never assumed; a target that is not fixed is `stuck`;
- a field is read or written only on an object whose class declares it;
- a method outside the assembly, a string and a static field without a stated invariant are `stuck`.

A null reference where an object is needed ends in `threw`, as does a checked overflow and `throw`. There are
no handlers that catch in the profile, and a `finally` changes nothing about the exception (`inlineFinally` in `Decode.lean`), so a `threw` of a called
method ends the whole run.
-/

namespace Selvage.Program
open Selvage.Cil (SVal BinOp Cond)

/-- A value on the evaluation stack, in an argument, a local variable or a field. `none` is the null reference. -/
inductive Value where
  | num (value : SVal)
  | ref (address : Option Nat)
  | code (method : Nat)
  /-- What `ldlen` pushes: a native unsigned integer (ECMA-335 III.4.12). -/
  | size (length : Nat)
  deriving DecidableEq, Repr

/-- The integer types of C#. On the evaluation stack there are only 32 and 64 bits; the type says which numbers a slot holds and how an
    operation reads them. -/
inductive NumTy where
  | i8 | u8 | i16 | u16 | i32 | u32 | i64 | u64
  deriving DecidableEq, Repr

def NumTy.wide : NumTy → Bool
  | .i64 | .u64 => true
  | _ => false

/-- The smallest and the largest number of the type. -/
def NumTy.range : NumTy → Int × Int
  | .i8 => (-128, 127)
  | .u8 => (0, 255)
  | .i16 => (-32768, 32767)
  | .u16 => (0, 65535)
  | .i32 => (-2147483648, 2147483647)
  | .u32 => (0, 4294967295)
  | .i64 => (-9223372036854775808, 9223372036854775807)
  | .u64 => (0, 18446744073709551615)

/-- What a slot of the type holds, read as a signed number: a narrow type is extended to 32 bits, a wider one takes all its bits. -/
def NumTy.slot : NumTy → Int × Int
  | .u32 => NumTy.range .i32
  | .u64 => NumTy.range .i64
  | t => t.range

/-- The number of the type with the same low bits. -/
def NumTy.wrap (t : NumTy) (n : Int) : Int := (n - t.range.1) % (t.range.2 - t.range.1 + 1) + t.range.1

/-- The type of a slot. A reference names its class by token where the assembly defines it. Enums are the
    integer behind them. `other` is every type the model does not describe. -/
inductive Kind where
  | bool | int32 | int64
  | num (type : NumTy)
  | ref (cls : Option Nat)
  /-- A one-dimensional array with lower bound zero, or with `list` a `System.Collections.Generic.List<T>`. -/
  | items (list : Bool) (elem : Kind)
  | other
  deriving DecidableEq, Repr

/-- What decoding leaves for a later step to replace: what an instruction with an address names (`markAddresses`, ADR-20), and the two instructions that
leave a protected region (`inlineFinally`, ADR-24). -/
inductive Address where
  | arg (index : Nat)
  | loc (index : Nat)
  | field (token : Nat)
  /-- `initobj` for a type: the address lies on the stack. -/
  | init (type : Nat)
  | leave (target : Nat)
  | endfinally
  deriving DecidableEq, Repr

/-- Operations on two integers beyond those of ADR-04. -/
inductive NumOp where
  | addOvfUn | subOvfUn | mulOvfUn | div | divUn | rem | remUn
  deriving DecidableEq, Repr

inductive Shift where
  | shl | shr | shrUn
  deriving DecidableEq, Repr

@[match_pattern] abbrev Kind.array (elem : Kind) : Kind := .items false elem
@[match_pattern] abbrev Kind.list (elem : Kind) : Kind := .items true elem

/-- Unsigned comparisons. -/
inductive UCond where
  | ge | gt | le | lt
  deriving DecidableEq, Repr

/-- The exception that ends a run. The first three are raised by an instruction (ECMA-335 III, the exceptions of each
    instruction); all but `other` can be made by `new` and thrown. `other` is any exception the model does not follow. -/
inductive Exn where
  | overflow
  | nullReference
  | divideByZero
  | argument
  | argumentNull
  | argumentOutOfRange
  | invalidOperation
  | notSupported
  | notImplemented
  | arithmetic
  | format
  | indexOutOfRange
  | other
  deriving DecidableEq, Repr

inductive Instr where
  | core (instr : Cil.Instr)
  | starg (index : Nat)
  | ldloc (index : Nat)
  | stloc (index : Nat)
  | ldnull
  /-- A string. `markTexts` replaces it by the call of the method that stands for it, where the image describes strings (ADR-21). -/
  | ldstr (text : Nat)
  | neg
  | convI4
  | convOvfI4
  | not
  | num (op : NumOp)
  | shift (op : Shift)
  | conv (to : NumTy)
  | convOvf (to : NumTy) (un : Bool)
  | flagUn (cond : UCond)
  | bcmpUn (cond : UCond) (target : Nat)
  | switch (targets : List Nat)
  | ldfld (field : Nat)
  | stfld (field : Nat)
  | ldsfld (field : Nat)
  | stsfld (field : Nat)
  | newobj (constructor : Nat)
  | call (method : Nat)
  | callvirt (method : Nat)
  | ldftn (method : Nat)
  | throw
  /-- `throw new E(…)` with literals as arguments, at the offset where the first of them is pushed; see `markThrows`. -/
  | throwNew (exn : Exn)
  | ldlen
  | ldelemI4
  | ldelemI8
  | ldelemRef
  /-- `is` and the type patterns of C#, for a class of the assembly. -/
  | isinst (cls : Nat)
  /-- A cast to a class of the assembly. -/
  | castclass (cls : Nat)
  /-- An instruction that no later step resolved. It is no valid code of the profile and has no meaning. -/
  | address (of : Address)
  /-- What `markAddresses` puts in place of addresses: an empty `Nullable`, null where the address of a variable about to be set stood, and the
      end of that place. Apart from what counts as valid code they are `ldnull` and `pop`. -/
  | noValue
  | target
  | dropTarget
  /-- `ldnull` directly before a comparison, where the image describes strings. Apart from what counts as valid code it is `ldnull`. -/
  | nothing
  /-- Makes a struct on the stack the address of its variable, on which its method is called (ADR-23). Apart from what counts as valid code it is
      `nop`. The number names the variable, see `Address.slot`. -/
  | asThis (slot : Nat)
  deriving DecidableEq, Repr

/-- An instance field: its class and its type. -/
structure Field where
  token : Nat
  owner : Nat
  kind : Kind
  deriving DecidableEq, Repr

/-- A class of the assembly. `bases` holds the class itself and the classes of the assembly it derives from. -/
structure Class where
  token : Nat
  bases : List Nat
  isSealed : Bool
  deriving DecidableEq, Repr

/-- A method with its body. `params` begins with `this` for an instance method. `isVirtual` says that a class
    may override it: it is virtual, and neither the method nor its class is final. An abstract method has an empty `body`. -/
structure Method where
  token : Nat
  owner : Nat
  isStatic : Bool
  isVirtual : Bool
  params : List Kind
  returns : Option Kind
  localsToken : Nat
  locals : List Kind
  body : List Nat
  deriving DecidableEq, Repr

/-- What a method token outside the assembly names. -/
inductive External where
  /-- `System.Object::.ctor`: does nothing. -/
  | objectInit
  /-- The constructor of a delegate type. -/
  | delegateNew
  /-- `Invoke` of a delegate type; `params` without the delegate itself. -/
  | delegateInvoke (params : List Kind) (returns : Option Kind)
  /-- The constructor of an exception of .NET that takes this many references. -/
  | exception (exn : Exn) (params : Nat)
  /-- `Count` of `List<T>`. -/
  | listCount
  /-- The indexer of `List<T>`, reading. -/
  | listItem (elem : Kind)
  /-- `EqualityComparer<T>.Create(equals, getHashCode)`. -/
  | comparerNew
  /-- `Enumerable.SequenceEqual(first, second, comparer)`, for arrays and lists and a comparer of `comparerNew`. -/
  | sequenceEqual
  | reverseInts
  | iteratorEqual
  /-- Any other method. Only its signature is known; for `newobj` without the new object. -/
  | opaque (params : List Kind) (returns : Option Kind)
  deriving DecidableEq, Repr

/-- What is known about a static field at every point of the program. Only for the fields in which the C# compiler
    keeps delegates; the extractor checks every store to them in the assembly. -/
inductive Static where
  /-- Null, or a delegate to this method, with an object to call it on (`bound`) or without. -/
  | cache (method : Nat) (bound : Bool)
  /-- An object of this class, never null. -/
  | instance (cls : Nat)
  deriving DecidableEq, Repr

/-- A program as the extractor read it out of the assembly. -/
structure Image where
  entry : Nat
  methods : List Method
  externals : List (Nat × External)
  fields : List Field
  classes : List Class
  /-- Object class, called virtual method, method that runs. -/
  overrides : List (Nat × Nat × Nat)
  statics : List (Nat × Static)
  /-- The classes that stand for a `Nullable<T>` (ADR-20). IL calls their methods on the address of the value; one without a result is a constructor. -/
  optionals : List Nat := []
  /-- The class that stands for `string` (ADR-21). What it holds tells two strings apart that differ. -/
  text : Option Nat := none
  /-- The structs of the assembly (ADR-23). An instance method of one is called on an address; one without a result is a constructor. -/
  structs : List Nat := []
  deriving DecidableEq, Repr

/-- A `try` with a `finally` directly behind it: the offsets where the one and the other start, and where the `finally` ends. -/
structure Region where
  start : Nat
  handler : Nat
  stop : Nat
  deriving DecidableEq, Repr

/-- A decoded body. -/
structure Code where
  maxStack : Nat
  instrs : List (Nat × Instr × Nat)
  regions : List Region := []
  deriving DecidableEq, Repr

/-- An image with its bodies decoded, in the order of `Image.methods`. -/
structure Program where
  image : Image
  codes : List (Nat × Code)
  deriving DecidableEq, Repr

def assoc {α : Type} : List (Nat × α) → Nat → Option α
  | [], _ => none
  | (k, v) :: rest, key => if k = key then some v else assoc rest key

def Image.method (i : Image) (t : Nat) : Option Method := i.methods.find? (·.token == t)
def Image.field (i : Image) (t : Nat) : Option Field := i.fields.find? (·.token == t)
def Image.cls (i : Image) (t : Nat) : Option Class := i.classes.find? (·.token == t)
def Image.target (i : Image) (cls method : Nat) : Option Nat :=
  (i.overrides.find? fun o => o.1 == cls && o.2.1 == method).map (·.2.2)

/-- An object. `exact` is its class if the assembly defines it; `types` are all classes of the assembly it is an
    instance of. A delegate has the object it is called on and its method. -/
inductive Obj where
  | inst (exact : Option Nat) (types : List Nat) (fields : Nat → Value)
  | delegate (target : Option Nat) (method : Nat)
  /-- An array, or a `List<T>`. No instruction of the profile changes the entries. -/
  | items (list : Bool) (elem : Kind) (items : List Value)
  /-- A finite reverse iterator over an unchanged int array. -/
  | reverseIterator (source : List Value)
  /-- What `comparerNew` makes: `Equals` calls the delegate with this target and method. -/
  | comparer (target : Option Nat) (method : Nat)

@[match_pattern] abbrev Obj.array (elem : Kind) (items : List Value) : Obj := .items false elem items
@[match_pattern] abbrev Obj.list (elem : Kind) (items : List Value) : Obj := .items true elem items

structure World where
  heap : List Obj
  statics : Nat → Value

structure Frame where
  method : Method
  code : Code
  args : List Value
  locals : List Value
  stack : List Value
  pc : Nat

inductive Res where
  | returned (value : Option Value) (world : World)
  | threw (exn : Exn)
  | stuck
  | outOfFuel

inductive Step where
  | next (frame : Frame) (world : World)
  /-- Runs `callee`; then `resume` goes on with `made` on the stack, or with the returned value. -/
  | call (callee : Frame) (world : World) (resume : Frame) (made : Option Value)
  /-- Runs these calls until the first one that returns `false`; then `resume` goes on with `true` if there is none. -/
  | all (calls : List Frame) (world : World) (resume : Frame)
  | done (result : Res)

/-- A slot of this type can hold the value. A `bool` is 0 or 1: a store would cut off any other value. -/
def Kind.accepts : Kind → Value → Bool
  | .bool, .num (.i32 b) => b == 0 || b == 1
  | .int32, .num (.i32 _) => true
  | .int64, .num (.i64 _) => true
  | .num t, .num (.i32 b) => !t.wide && decide (t.slot.1 ≤ b.toInt ∧ b.toInt ≤ t.slot.2)
  | .num t, .num (.i64 b) => t.wide && decide (t.slot.1 ≤ b.toInt ∧ b.toInt ≤ t.slot.2)
  | .ref _, .ref _ => true
  | .items _ _, .ref _ => true
  | _, _ => false

def acceptAll : List Kind → List Value → Bool
  | [], [] => true
  | k :: ks, v :: vs => k.accepts v && acceptAll ks vs
  | _, _ => false

/-- The value of a slot before the first store. -/
def Kind.zero : Kind → Value
  | .bool | .int32 => .num (.i32 0)
  | .int64 => .num (.i64 0)
  | .num t => if t.wide then .num (.i64 0) else .num (.i32 0)
  | .ref _ | .items _ _ => .ref none
  | .other => .code 0

/-- The arguments of a call in the order of the parameters, and the rest of the stack. -/
def popArgs (n : Nat) (stack : List Value) : Option (List Value × List Value) :=
  if n ≤ stack.length then some ((stack.take n).reverse, stack.drop n) else none

def enter (p : Program) (t : Nat) (args : List Value) : Option Frame :=
  match p.image.method t, assoc p.codes t with
  | some m, some c =>
    if acceptAll m.params args then some ⟨m, c, args, m.locals.map Kind.zero, [], 0⟩ else none
  | _, _ => none

/-- A new object of the class: every field holds the zero of its type. -/
def Image.blank (i : Image) (c : Class) : Obj :=
  .inst (some c.token) c.bases fun t => match i.field t with
    | some f => f.kind.zero
    | none => .code 0

/-- Unsigned comparison of integers; `cgt.un` also compares a reference with null (ECMA-335 III.1.5). -/
def compareUn : UCond → Value → Value → Option Bool
  | c, .num (.i32 a), .num (.i32 b) => some (rel c a.toNat b.toNat)
  | c, .num (.i64 a), .num (.i64 b) => some (rel c a.toNat b.toNat)
  | .gt, .ref a, .ref none => some a.isSome
  | _, _, _ => none
where
  rel : UCond → Nat → Nat → Bool
    | .ge, x, y => decide (y ≤ x)
    | .gt, x, y => decide (y < x)
    | .le, x, y => decide (x ≤ y)
    | .lt, x, y => decide (x < y)

/-- Signed comparison of integers, identity of references. -/
def compare : Cond → Value → Value → Option Bool
  | c, .num a, .num b => Cil.compare c a b
  | .eq, .ref a, .ref b => some (decide (a = b))
  | .ne, .ref a, .ref b => some (decide (a ≠ b))
  | _, _, _ => none

def binop : BinOp → Value → Value → Except Cil.Fault Value
  | op, .num a, .num b => (Cil.binop op a b).map .num
  | .ceq, .ref a, .ref b => .ok (.num (Cil.flag (decide (a = b))))
  | _, _, _ => .error .invalid

/-! ### Integers of every width and sign

The operands are read as numbers, signed or unsigned as the instruction says; the result is the exact one, brought to the width of
the stack (ECMA-335 III.3). -/

def wide : SVal → Bool
  | .i32 _ => false
  | .i64 _ => true

def signed : SVal → Int
  | .i32 b => b.toInt
  | .i64 b => b.toInt

def unsigned : SVal → Int
  | .i32 b => b.toNat
  | .i64 b => b.toNat

/-- The low 64 or 32 bits of a number. -/
def bits (wide : Bool) (n : Int) : SVal := if wide then .i64 (BitVec.ofInt 64 n) else .i32 (BitVec.ofInt 32 n)

def unsignedRange (wide : Bool) (n : Int) : Bool := decide (0 ≤ n ∧ n < if wide then 18446744073709551616 else 4294967296)
def signedRange (wide : Bool) (n : Int) : Bool :=
  if wide then decide (-9223372036854775808 ≤ n ∧ n < 9223372036854775808) else decide (-2147483648 ≤ n ∧ n < 2147483648)

/-- A checked operation throws if the exact result does not fit, a division for the divisor zero and for the one quotient that does not fit.
    For that quotient ECMA-335 leaves the remainder open, so it is `stuck`. -/
def numOp (op : NumOp) (a b : SVal) : Except Cil.Fault SVal :=
  if wide a = wide b then
    let within (n : Int) := if unsignedRange (wide a) n then .ok (bits (wide a) n) else .error .overflow
    match op with
    | .addOvfUn => within (unsigned a + unsigned b)
    | .subOvfUn => within (unsigned a - unsigned b)
    | .mulOvfUn => within (unsigned a * unsigned b)
    | .div => if signed b = 0 then .error .overflow else
        let q := (signed a).tdiv (signed b)
        if signedRange (wide a) q then .ok (bits (wide a) q) else .error .overflow
    | .divUn => if unsigned b = 0 then .error .overflow else .ok (bits (wide a) ((unsigned a).tdiv (unsigned b)))
    | .rem => if signed b = 0 then .error .overflow else
        if signedRange (wide a) ((signed a).tdiv (signed b)) then .ok (bits (wide a) ((signed a).tmod (signed b))) else .error .invalid
    | .remUn => if unsigned b = 0 then .error .overflow else .ok (bits (wide a) ((unsigned a).tmod (unsigned b)))
  else .error .invalid

/-- A shift by the width of the value or more is not specified. -/
def shiftOp (op : Shift) (a : SVal) (count : Nat) : Option SVal :=
  if count < (if wide a then 64 else 32) then some (bits (wide a) (match op with
    | .shl => signed a * 2 ^ count
    | .shr => signed a / 2 ^ count
    | .shrUn => unsigned a / 2 ^ count))
  else none

/-- `conv.u8` extends 32 bits with zeros, every other conversion reads the sign. -/
def convert (to : NumTy) (a : SVal) : SVal := bits to.wide (to.wrap (if to = .u64 then unsigned a else signed a))

def convertChecked (to : NumTy) (un : Bool) (a : SVal) : Except Cil.Fault SVal :=
  let n := if un then unsigned a else signed a
  if to.range.1 ≤ n ∧ n ≤ to.range.2 then .ok (bits to.wide n) else .error .overflow

def complement : SVal → SVal
  | .i32 b => .i32 (~~~b)
  | .i64 b => .i64 (~~~b)

/-- What `brfalse` jumps for: zero and null. -/
def isZero : Value → Option Bool
  | .num v => some (Cil.isZero v)
  | .ref a => some a.isNone
  | .code _ | .size _ => none

/-- The field of an object, if its class has it. -/
def Image.load (i : Image) (heap : List Obj) (address field : Nat) : Option Value :=
  match i.field field, heap[address]? with
  | some f, some (.inst _ types fields) => if types.contains f.owner then some (fields field) else none
  | _, _ => none

def setField (o : Obj) (field : Nat) (v : Value) : Obj :=
  match o with
  | .inst exact types fields => .inst exact types fun t => if t = field then v else fields t
  | .delegate t m => .delegate t m
  | .items l k vs => .items l k vs
  | .reverseIterator xs => .reverseIterator xs
  | .comparer t m => .comparer t m

/-- Stores a value the type of the field can hold. -/
def Image.store (i : Image) (heap : List Obj) (address field : Nat) (v : Value) : Option (List Obj) :=
  match i.field field, i.load heap address field with
  | some f, some _ => if f.kind.accepts v then some (heap.modify address (setField · field v)) else none
  | _, _ => none

/-- The entry of an array or a list: `none` for a value the instruction does not read, `some none` for an index out of range.
    Both are shorter than 2^31, so a negative index lies beyond its end. -/
def element (heap : List Obj) (list : Bool) (k : Kind) (address : Nat) (index : BitVec 32) : Option (Option Value) :=
  match heap[address]? with
  | some (.items l _ items) => if l = list then match items[index.toNat]? with
      | some v => if k.accepts v then some (some v) else none
      | none => some none
    else none
  | _ => none

/-- The method a virtual call runs. It is fixed if no class can override it, or by the class of the object. -/
def Image.dispatch (i : Image) (heap : List Obj) (m : Method) (address : Nat) : Option Nat :=
  if m.isVirtual then
    match heap[address]? with
    | some (.inst (some cls) _ _) => i.target cls m.token
    | _ => none
  else some m.token

/-- A delegate can be made of a static method without an object, and of an instance method with one. -/
def Image.canBind (i : Image) (target : Option Nat) (method : Nat) : Bool :=
  match i.method method with
  | some m => !m.isVirtual && m.isStatic == target.isNone
  | none => false

/-- What a division raises: a divisor of zero, or a quotient that does not fit. Every other arithmetic raises an overflow. -/
def NumOp.fault (op : NumOp) (b : Cil.SVal) : Exn :=
  match op with
  | .div | .rem => if signed b = 0 then .divideByZero else .overflow
  | .divUn | .remUn => if unsigned b = 0 then .divideByZero else .overflow
  | _ => .overflow

/-- The object a delegate is called on, as the first argument, if it has one. -/
def bound : Option Nat → List Value
  | some o => [.ref (some o)]
  | none => []

/-- The calls of a delegate for these arguments. -/
def enterAll (p : Program) (method : Nat) (target : Option Nat) : List (Value × Value) → Option (List Frame)
  | [] => some []
  | (x, y) :: rest => match enter p method (bound target ++ [x, y]), enterAll p method target rest with
    | some c, some cs => some (c :: cs)
    | _, _ => none

def exec (p : Program) (f : Frame) (w : World) (next : Nat) (instr : Instr) : Step :=
  let go (pc : Nat) (stack : List Value) : Step := .next { f with pc := pc, stack := stack } w
  let stuck : Step := .done .stuck
  let load (list : Bool) (k : Kind) : Step := match f.stack with
    | .num (.i32 _) :: .ref none :: _ => .done (.threw .nullReference)
    | .num (.i32 n) :: .ref (some a) :: s => match element w.heap list k a n with
      | some (some v) => go next (v :: s)
      | some none => .done (.threw (if list then .argumentOutOfRange else .indexOutOfRange))
      | none => stuck
    | _ => stuck
  let enterWith (t : Nat) (args rest : List Value) (w : World) (made : Option Value) : Step :=
    match enter p t args with
    | some callee => .call callee w { f with pc := next, stack := rest } made
    | none => stuck
  match instr with
  | .core i => match i, f.stack with
    | .nop, s => go next s
    | .ldarg n, s => match f.args[n]? with
      | some v => go next (v :: s)
      | none => stuck
    | .ldcI4 v, s => go next (.num (.i32 v) :: s)
    | .ldcI8 v, s => go next (.num (.i64 v) :: s)
    | .dup, v :: s => go next (v :: v :: s)
    | .pop, _ :: s => go next s
    | .convI8, .num (.i32 a) :: s => go next (.num (.i64 (a.signExtend 64)) :: s)
    | .convI8, .num (.i64 a) :: s => go next (.num (.i64 a) :: s)
    | .binop op, b :: a :: s => match binop op a b with
      | .ok v => go next (v :: s)
      | .error .overflow => .done (.threw .overflow)
      | .error .invalid => stuck
    | .br t, s => go t s
    | .brfalse t, v :: s => match isZero v with
      | some z => go (if z then t else next) s
      | none => stuck
    | .brtrue t, v :: s => match isZero v with
      | some z => go (if z then next else t) s
      | none => stuck
    | .bcmp c t, b :: a :: s => match compare c a b with
      | some r => go (if r then t else next) s
      | none => stuck
    | .ret, s => match f.method.returns, s with
      | none, [] => .done (.returned none w)
      | some k, [v] => if k.accepts v then .done (.returned (some v) w) else stuck
      | _, _ => stuck
    | _, _ => stuck
  | .starg n => match f.method.params[n]?, f.stack with
    | some k, v :: s => if k.accepts v then .next { f with pc := next, stack := s, args := f.args.set n v } w else stuck
    | _, _ => stuck
  | .ldloc n => match f.locals[n]? with
    | some v => go next (v :: f.stack)
    | none => stuck
  | .stloc n => match f.method.locals[n]?, f.stack with
    | some k, v :: s => if k.accepts v then .next { f with pc := next, stack := s, locals := f.locals.set n v } w else stuck
    | _, _ => stuck
  | .ldnull => go next (.ref none :: f.stack)
  | .ldstr _ => stuck
  | .neg => match f.stack with
    | .num (.i32 a) :: s => go next (.num (.i32 (-a)) :: s)
    | .num (.i64 a) :: s => go next (.num (.i64 (-a)) :: s)
    | _ => stuck
  | .convI4 => match f.stack with
    | .num (.i32 a) :: s => go next (.num (.i32 a) :: s)
    | .num (.i64 a) :: s => go next (.num (.i32 (a.truncate 32)) :: s)
    | .size n :: s => go next (.num (.i32 (.ofNat 32 n)) :: s)
    | _ => stuck
  | .convOvfI4 => match f.stack with
    | .num (.i32 a) :: s => go next (.num (.i32 a) :: s)
    | .num (.i64 a) :: s => if Cil.Fits32 a.toInt then go next (.num (.i32 (a.truncate 32)) :: s) else .done (.threw .overflow)
    | _ => stuck
  | .not => match f.stack with
    | .num a :: s => go next (.num (complement a) :: s)
    | _ => stuck
  | .num op => match f.stack with
    | .num b :: .num a :: s => match numOp op a b with
      | .ok v => go next (.num v :: s)
      | .error .overflow => .done (.threw (op.fault b))
      | .error .invalid => stuck
    | _ => stuck
  | .shift op => match f.stack with
    | .num (.i32 b) :: .num a :: s => match shiftOp op a b.toNat with
      | some v => go next (.num v :: s)
      | none => stuck
    | _ => stuck
  | .conv t => match f.stack with
    | .num a :: s => go next (.num (convert t a) :: s)
    | _ => stuck
  | .convOvf t un => match f.stack with
    | .num a :: s => match convertChecked t un a with
      | .ok v => go next (.num v :: s)
      | .error _ => .done (.threw .overflow)
    | _ => stuck
  | .flagUn c => match f.stack with
    | b :: a :: s => match compareUn c a b with
      | some r => go next (.num (Cil.flag r) :: s)
      | none => stuck
    | _ => stuck
  | .bcmpUn c t => match f.stack with
    | b :: a :: s => match compareUn c a b with
      | some r => go (if r then t else next) s
      | none => stuck
    | _ => stuck
  | .switch ts => match f.stack with
    | .num (.i32 v) :: s => go (ts[v.toNat]?.getD next) s
    | _ => stuck
  | .ldfld t => match f.stack with
    | .ref none :: _ => .done (.threw .nullReference)
    | .ref (some a) :: s => match p.image.load w.heap a t with
      | some v => go next (v :: s)
      | none => stuck
    | _ => stuck
  | .stfld t => match f.stack with
    | _ :: .ref none :: _ => .done (.threw .nullReference)
    | v :: .ref (some a) :: s => match p.image.store w.heap a t v with
      | some heap => .next { f with pc := next, stack := s } { w with heap := heap }
      | none => stuck
    | _ => stuck
  | .ldsfld t => match assoc p.image.statics t with
    | some _ => go next (w.statics t :: f.stack)
    | none => stuck
  | .stsfld t => match assoc p.image.statics t, f.stack with
    | some _, v :: s => .next { f with pc := next, stack := s } { w with statics := fun u => if u = t then v else w.statics u }
    | _, _ => stuck
  | .ldftn t => match p.image.method t with
    | some _ => go next (.code t :: f.stack)
    | none => stuck
  | .throw => .done (.threw .other)
  | .throwNew e => .done (.threw e)
  | .ldlen => match f.stack with
    | .ref none :: _ => .done (.threw .nullReference)
    | .ref (some a) :: s => match w.heap[a]? with
      | some (.array _ items) => go next (.size items.length :: s)
      | _ => stuck
    | _ => stuck
  | .ldelemI4 => load false .int32
  | .ldelemI8 => load false .int64
  | .ldelemRef => load false (.ref none)
  | .isinst t => match p.image.cls t, f.stack with
    | some _, .ref none :: s => go next (.ref none :: s)
    | some _, .ref (some a) :: s => match w.heap[a]? with
      | some (.inst _ types _) => go next (.ref (if types.contains t then some a else none) :: s)
      | _ => stuck
    | _, _ => stuck
  -- A cast that fails throws `InvalidCastException`, which no rule can name; here it has no answer, so nothing is proven about it.
  | .castclass t => match p.image.cls t, f.stack with
    | some _, .ref none :: s => go next (.ref none :: s)
    | some _, .ref (some a) :: s => match w.heap[a]? with
      | some (.inst _ types _) => if types.contains t then go next (.ref (some a) :: s) else stuck
      | _ => stuck
    | _, _ => stuck
  | .address _ => stuck
  | .noValue | .target | .nothing => go next (.ref none :: f.stack)
  | .dropTarget => match f.stack with
    | _ :: s => go next s
    | [] => stuck
  | .asThis _ => go next f.stack
  | .newobj t => match p.image.method t with
    | some m => match p.image.cls m.owner, popArgs (m.params.length - 1) f.stack with
      | some c, some (args, rest) =>
        let object := Value.ref (some w.heap.length)
        enterWith t (object :: args) rest { w with heap := w.heap ++ [p.image.blank c] } (some object)
      | _, _ => stuck
    | none => match assoc p.image.externals t, f.stack with
      | some .delegateNew, .code m :: .ref target :: s =>
        if p.image.canBind target m then
          .next { f with pc := next, stack := .ref (some w.heap.length) :: s } { w with heap := w.heap ++ [.delegate target m] }
        else stuck
      | _, _ => stuck
  | .call t => match p.image.method t with
    | some m => match popArgs m.params.length f.stack with
      | some (args, rest) => enterWith t args rest w none
      | none => stuck
    | none => match assoc p.image.externals t, f.stack with
      | some .objectInit, .ref _ :: s => go next s
      | some .comparerNew, .ref _ :: .ref none :: _ => .done (.threw .argumentNull)
      | some .comparerNew, .ref _ :: .ref (some d) :: s => match w.heap[d]? with
        | some (.delegate target m) =>
          .next { f with pc := next, stack := .ref (some w.heap.length) :: s } { w with heap := w.heap ++ [.comparer target m] }
        | _ => stuck
      | some .reverseInts, .ref none :: _ => .done (.threw .argumentNull)
      | some .reverseInts, .ref (some a) :: s => match w.heap[a]? with
        | some (.array .int32 xs) =>
          .next { f with pc := next, stack := .ref (some w.heap.length) :: s }
            { w with heap := w.heap ++ [.reverseIterator xs] }
        | _ => stuck
      | some .iteratorEqual, .ref (some b) :: .ref (some a) :: s =>
        match w.heap[a]?, w.heap[b]? with
        | some (.reverseIterator xs), some (.reverseIterator ys) =>
          match (Finite.recent xs ys).1 with
          | some equal => go next (.num (.i32 (if equal then 1 else 0)) :: s)
          | none => .done (.threw .other)
        | _, _ => stuck
      | some .sequenceEqual, .ref _ :: .ref _ :: .ref none :: _ | some .sequenceEqual, .ref _ :: .ref none :: .ref _ :: _ => .done (.threw .argumentNull)
      | some .sequenceEqual, .ref (some c) :: .ref (some b) :: .ref (some a) :: s =>
        match w.heap[a]?, w.heap[b]?, w.heap[c]? with
        | some (.items _ _ xs), some (.items _ _ ys), some (.comparer target m) =>
          if (p.image.method m).any (·.returns == some .bool) then
            if xs.length = ys.length then match enterAll p m target (xs.zip ys) with
              | some calls => .all calls w { f with pc := next, stack := s }
              | none => stuck
            else go next (.num (.i32 0) :: s)
          else stuck
        | _, _, _ => stuck
      | _, _ => stuck
  | .callvirt t => match p.image.method t with
    | some m => match popArgs m.params.length f.stack with
      | some (.ref none :: _, _) => .done (.threw .nullReference)
      | some (.ref (some a) :: args, rest) => match p.image.dispatch w.heap m a with
        | some target => enterWith target (.ref (some a) :: args) rest w none
        | none => stuck
      | _ => stuck
    | none => match assoc p.image.externals t with
      | some (.delegateInvoke params returns) => match popArgs (params.length + 1) f.stack with
        | some (.ref none :: _, _) => .done (.threw .nullReference)
        | some (.ref (some a) :: args, rest) => match w.heap[a]? with
          | some (.delegate target m) =>
            if (p.image.method m).any (·.returns == returns) then
              enterWith m (match target with | some o => .ref (some o) :: args | none => args) rest w none
            else stuck
          | _ => stuck
        | _ => stuck
      | some .listCount => match f.stack with
        | .ref none :: _ => .done (.threw .nullReference)
        | .ref (some a) :: s => match w.heap[a]? with
          | some (.list _ items) => go next (.num (.i32 (.ofNat 32 items.length)) :: s)
          | _ => stuck
        | _ => stuck
      | some (.listItem k) => load true k
      | _ => stuck

def fetch : List (Nat × Instr × Nat) → Nat → Option (Instr × Nat)
  | [], _ => none
  | (o, i, n) :: rest, pc => if o = pc then some (i, n) else fetch rest pc

def step (p : Program) (f : Frame) (w : World) : Step :=
  match fetch f.code.instrs f.pc with
  | none => .done .stuck
  | some (i, next) => exec p f w next i

def Frame.push (f : Frame) : Option Value → Frame
  | some v => { f with stack := v :: f.stack }
  | none => f

/-- Runs these frames until the first one that returns `false`, and returns whether there is none. -/
def runAll (go : Frame → World → Res) : List Frame → World → Res
  | [], w => .returned (some (.num (.i32 1))) w
  | c :: cs, w => match go c w with
    | .returned (some (.num (.i32 b))) w' => if b = 0 then .returned (some (.num (.i32 0))) w' else runAll go cs w'
    | .returned _ _ => .stuck
    | r => r

/-- Runs a frame to its return. A call runs the called method with the same fuel limit. -/
def run (p : Program) : Nat → Frame → World → Res
  | 0, _, _ => .outOfFuel
  | fuel + 1, f, w => match step p f w with
    | .next f' w' => run p fuel f' w'
    | .call callee w' resume made => match run p fuel callee w' with
      | .returned v w'' => run p fuel (resume.push (made.or v)) w''
      | r => r
    | .all calls w' resume => match runAll (run p fuel) calls w' with
      | .returned v w'' => run p fuel (resume.push v) w''
      | r => r
    | .done r => r

end Selvage.Program
