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

A null reference where an object is needed raises an exception, as does a checked overflow and `throw`. `run` looks for a handler (ADR-26), first in the
method itself and then in the one that called it; without one the run ends in `threw`.
-/

namespace Selvage.Program
open Selvage.Cil (SVal BinOp Cond)

/-- A value on the evaluation stack, in an argument, a local variable or a field. `none` is the null reference. -/
inductive Value where
  | num (value : SVal)
  | single (bits : UInt32)
  | double (bits : UInt64)
  | ref (address : Option Nat)
  | code (method : Nat)
  /-- What `ldlen` pushes: a native unsigned integer (ECMA-335 III.4.12). -/
  | size (length : Nat)
  /-- A `System.Numerics.BigInteger` (ADR-36): an integer without a width. -/
  | big (value : Int)
  /-- The address of a local variable of the same frame that holds a `built` (ADR-40). No parameter, field, result or variable takes it (`Kind.accepts`), and in valid code no
      static field either (`Program.valid`), so it never reaches another frame. -/
  | place (index : Nat)
  /-- A `DefaultInterpolatedStringHandler` (ADR-40): the number and the length of the text it has put together so far. -/
  | built (text : BitVec 64 × BitVec 32)
  deriving DecidableEq, Repr

/-- The integer types of C#. On the evaluation stack there are only 32 and 64 bits; the type says which numbers a slot holds and how an
    operation reads them. -/
inductive NumTy where
  | i8 | u8 | i16 | u16 | i32 | u32 | i64 | u64
  deriving DecidableEq, Repr

/-- How many bytes an entry of the type takes in an array. -/
def NumTy.bytes : NumTy → Nat
  | .i8 | .u8 => 1
  | .i16 | .u16 => 2
  | .i32 | .u32 => 4
  | .i64 | .u64 => 8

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
  | single | double
  | num (type : NumTy)
  | ref (cls : Option Nat)
  /-- A one-dimensional array with lower bound zero, or with `list` a `System.Collections.Generic.List<T>`. -/
  | items (list : Bool) (elem : Kind)
  | other
  /-- `System.Numerics.BigInteger` (ADR-36). -/
  | big
  /-- `System.Decimal` (ADR-48). A value of it is the integer that counts units of `10^-28`; the kind keeps it apart from a `BigInteger`. -/
  | dec
  /-- `System.Runtime.CompilerServices.DefaultInterpolatedStringHandler` (ADR-40). Only a local variable has this type; for any other slot the extractor says `other`. -/
  | builder
  deriving DecidableEq, Repr

/-- What decoding leaves for a later step to replace: what an instruction with an address names (`markAddresses`, ADR-20). -/
inductive Address where
  | arg (index : Nat)
  | loc (index : Nat)
  | field (token : Nat)
  /-- `initobj` for a type: the address lies on the stack. -/
  | init (type : Nat)
  /-- `constrained.` for a type in front of a virtual call: the address lies below the arguments. -/
  | typed (type : Nat)
  deriving DecidableEq, Repr

/-- Operations on two integers beyond those of ADR-04. -/
inductive NumOp where
  | addOvfUn | subOvfUn | mulOvfUn | div | divUn | rem | remUn
  deriving DecidableEq, Repr

inductive Shift where
  | shl | shr | shrUn
  deriving DecidableEq, Repr

/-- The size of an entry of this type: its bytes, and 0 for a reference. An instruction for the entries of an array works only on entries of its size. -/
def Kind.size : Kind → Option Nat
  | .bool => some 1
  | .int32 => some 4
  | .int64 => some 8
  | .num t => some t.bytes
  | .ref _ | .items _ _ => some 0
  | .single | .double | .other | .big | .dec | .builder => none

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
  /-- Raw IEEE encodings, including the sign of zero and all NaN bits. -/
  | ldcR4 (bits : UInt32)
  | ldcR8 (bits : UInt64)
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
  /-- Leaves a `try` or a `catch`; every `finally` on the way runs first. -/
  | leave (target : Nat)
  /-- The end of a `finally`: goes on with what had led to it. -/
  | endfinally
  /-- `throw;` in a `catch`. -/
  | rethrow
  /-- `is` in an exception filter: drops the caught exception from the stack and says whether it is of the type; see `markFilters`. -/
  | caughtIs (type : Nat)
  /-- The end of an exception filter: with 1 the handler runs, with 0 the search for one goes on. -/
  | endfilter
  /-- `throw new E(…)`, at the offset where the literals at the end of its arguments start, or at the `newobj` if there are none; see `markThrows`. -/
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
  /-- What `markAddresses` puts directly before the constructor of a new value that is made in place (ADR-23): the variable has no value until the store behind it.
      IL writes the fields one after the other, and an exception of the constructor leaves what it has written so far. -/
  | unset (place : Address)
  /-- The address of a local variable that builds a text; `markPlaces` puts it in place of `address` (ADR-40). -/
  | place (index : Nat)
  /-- `TryGetValue` of a dictionary with the address of this local variable, of this kind; `markTries` puts it in place of the call (ADR-62). It takes the key and the dictionary. -/
  | tryGet (index : Nat) (kind : Kind)
  /-- `ldnull` directly before a comparison, where the image describes strings. Apart from what counts as valid code it is `ldnull`. -/
  | nothing
  /-- Makes a struct on the stack the address of its variable, on which its method is called (ADR-23). Apart from what counts as valid code it is
      `nop`. The number names the variable, see `Address.slot`. -/
  | asThis (slot : Nat)
  /-- A new array; the token names the type of its entries (ADR-29). -/
  | newarr (type : Nat)
  /-- `ldelem.i1`, `.u1`, `.i2`, `.u2` and `.u4`. -/
  | ldelem (type : NumTy)
  /-- `stelem.i1`, `.i2`, `.i4` and `.i8`; the sign does not matter. -/
  | stelem (type : NumTy)
  | stelemRef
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

/-- A member of `System.Numerics.BigInteger` (ADR-36) or, from `decConst` on, of `System.Decimal` (ADR-48) that the model computes itself. -/
inductive BigOp where
  /-- `Zero`, `One`, and what `initobj` leaves. -/
  | const (n : Int)
  /-- `op_Implicit` from `int`, or from `long` with `wide`. -/
  | ofInt (wide : Bool)
  /-- `op_Explicit` to `int`, or to `long` with `wide`. It throws where the number does not fit, checked or not. -/
  | toInt (wide : Bool)
  | neg | add | sub | mul
  /-- A comparison; an operand is a `long` where its flag is set, otherwise a `BigInteger`. -/
  | compare (cond : Cond) (left right : Bool)
  /-- `IsZero` and `IsOne`, on the value that `markAddresses` puts in place of its address. -/
  | is (n : Int)
  /-- `Zero`, `One`, `MinusOne`, and what `initobj` leaves: this many units. -/
  | decConst (n : Int)
  /-- `op_Implicit` from `int`, or from `long` with `wide`. -/
  | decOf (wide : Bool)
  /-- The constructor for an `int` or a `long`, or with `unsigned` for a `uint` or a `ulong`. C# writes them for constants. -/
  | decNew (wide unsigned : Bool)
  /-- The constructor from the three words, the sign and the scale, which C# writes for a constant with digits behind the point. -/
  | decParts
  | decNeg | decAdd | decSub
  | decCompare (cond : Cond)
  deriving DecidableEq, Repr

/-- The members of `DefaultInterpolatedStringHandler` that C# calls for an interpolated text whose holes are strings (ADR-40). Each is called on the address of the
    variable and changes what is in it; the constructor can also make a new one on the stack. -/
inductive BuilderOp where
  /-- The constructor with the length of the literals and the number of holes. The two only say how much memory it asks for, and there is not enough for any number:
      see `BuilderOp.asks`. -/
  | start
  /-- `AppendLiteral(string)`. It throws for null. -/
  | literal
  /-- `AppendFormatted(string)`. Null counts as the empty text. -/
  | part
  /-- `ToStringAndClear()`. -/
  | finish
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
  /-- `Count` of `List<T>`, and of `IReadOnlyCollection<T>` for a list behind it (ADR-61). -/
  | listCount
  /-- The indexer of `List<T>`, reading, or that of `IReadOnlyList<T>`. An index outside ends in `outside`: `List<T>` throws `ArgumentOutOfRangeException`, and behind the interface
  it is `other`, because the classes C# makes for `[a, b]` throw another exception (ADR-61). -/
  | listItem (elem : Kind) (outside : Exn)
  /-- The constructor of `List<T>` without a parameter, or with `sized` the one that takes a capacity (ADR-81). -/
  | listNew (elem : Kind) (sized : Bool)
  /-- `List<T>.Add`. -/
  | listAdd (elem : Kind)
  /-- The indexer of `List<T>`, writing. -/
  | listSet (elem : Kind)
  /-- `EqualityComparer<T>.Create(equals, getHashCode)`. -/
  | comparerNew
  /-- `Enumerable.SequenceEqual(first, second, comparer)`, for arrays and lists and a comparer of `comparerNew`. -/
  | sequenceEqual
  | reverseInts
  | iteratorEqual
  /-- `Monitor.Enter(object, ref bool)` and `Monitor.Exit(object)`. They have a meaning only as C# uses them for `lock`; see `markLocks` in `Decode.lean`. -/
  | monitorEnter
  | monitorExit
  /-- `string.Concat` with this many strings (ADR-31). -/
  | join (parts : Nat)
  /-- `string.Concat` with an array of strings (ADR-31). -/
  | joinAll
  /-- The character at this index of the text with the number on the stack, for an index from 1 on (ADR-31). It is not in the assembly; `get_Chars` calls it. -/
  | character (index : Nat)
  /-- What the object answers to the question about the key (`Texts.ask`, ADR-62). It is not in the assembly; what stands for `Contains`, `ContainsKey` and the indexer of a dictionary calls it. No instruction changes the
  objects it is called with: that is up to the extractor, which refuses a program that asks a `List<T>` and changes one of the same type (ADR-81). -/
  | ask (question : Nat)
  /-- `TryGetValue` of a dictionary with values of this kind (ADR-62). It has a meaning only as C# uses it for a local variable; see `markTries` in `Decode.lean`. -/
  | tryGet (kind : Kind)
  /-- `int.ToString(IFormatProvider)`, and `CultureInfo.InvariantCulture`, which has a meaning only directly before it (ADR-64); see `markNames` in `Decode.lean`. The first makes the
  decimal text of the number. -/
  | decimal
  | invariant
  /-- `Object.ToString`, which has a meaning only for an enum of the assembly; see `markNames`. -/
  | nameOf
  /-- What `foreach` calls on a list (ADR-80): `GetEnumerator`, and on the enumerator `MoveNext`, `get_Current` and `Dispose`. They have a meaning only as C# uses them for `foreach`; see `markEach`
  in `Decode.lean`. What the first three do stands in methods of the image with their tokens. -/
  | eachStart
  | eachNext
  | eachEntry
  | eachEnd
  | big (op : BigOp)
  | builder (op : BuilderOp)
  /-- Any other method. Only its signature is known; for `newobj` without the new object. -/
  | opaque (params : List Kind) (returns : Option Kind)
  deriving DecidableEq, Repr

/-- What is known about a static field at every point of the program. Only for the fields in which the C# compiler
    keeps delegates and for `static readonly` fields with a new object (ADR-30); the extractor checks every store to them in the assembly. -/
inductive Static where
  /-- Null, or a delegate to this method, with an object to call it on (`bound`) or without. -/
  | cache (method : Nat) (bound : Bool)
  /-- An object of this class or of a derived one, never null. Of a class that is not in the table nothing is known. -/
  | instance (cls : Nat)
  /-- What `Array.Empty<T>()` returns: the same array without entries at every call (ADR-29). -/
  | emptyArray (elem : Kind)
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
  /-- The types a `catch` or a type test in an exception filter names, and the exceptions of each. One that has `other` has them all (ADR-26). For a type a filter
      names it says which exceptions are of the type, so the type is known to be a class (ADR-37). -/
  caught : List (Nat × List Exn) := []
  /-- The texts the program and its rule name, each with its number and its UTF-16 code units (ADR-31); `load` checks `namesTexts`. -/
  literals : List (Nat × List Nat) := []
  /-- What the operand of a `newarr` names: the type of the entries (ADR-29). -/
  entries : List (Nat × Kind) := []
  deriving DecidableEq, Repr

/-- One entry of the table of protected regions: the `try` from `start` to `stop`, its handler from `handler` to `last`, and the type the handler catches;
    `none` for a `finally`. An exception filter starts at the first number of `filter` and ends where the handler starts; the second one is where it goes on if the
    exception is of the type `catches` (ADR-37). -/
structure Region where
  start : Nat
  stop : Nat
  handler : Nat
  last : Nat
  catches : Option Nat
  filter : Option (Nat × Nat) := none
  deriving DecidableEq, Repr

/-- What a handler goes on with when it ends: where `leave` was going, or the exception. -/
inductive Pending where
  | goto (target : Nat)
  | raising (exn : Exn)
  | caught (exn : Exn)
  /-- A filter decides about this exception. -/
  | filtering (exn : Exn)
  deriving DecidableEq, Repr

/-- A decoded body. `pending` changes while it runs; a body as decoded has none. -/
structure Code where
  maxStack : Nat
  instrs : List (Nat × Instr × Nat)
  regions : List Region := []
  pending : Option Pending := none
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

/-! ### Protected regions (ADR-26)

The table lists an inner `try` before an outer one, and the clauses of one `try` in the order in which they are tried (ECMA-335 I.12.4.2.5); `tidy` in
`Decode.lean` checks it. -/

def Region.guards (r : Region) (pc : Nat) : Bool := decide (r.start ≤ pc ∧ pc < r.stop)

/-- Where `leave` goes: into the innermost `finally` whose `try` it leaves, and to its target if there is none. -/
def Code.leave (c : Code) (pc target : Nat) : Code × Nat :=
  match c.regions.find? fun r => r.catches.isNone && r.guards pc && !r.guards target with
  | some r => ({ c with pending := some (.goto target) }, r.handler)
  | none => ({ c with pending := none }, target)

/-- Where an exception goes. -/
inductive Landing where
  /-- This exception goes out of the method. It is not the one that was raised if a filter raised that. -/
  | out (exn : Exn)
  /-- To the handler at this offset; a `catch` finds the exception on the stack. -/
  | handler (code : Code) (pc : Nat) (exception : Bool)
  /-- The model does not say whether the clause catches this exception. -/
  | unknown

/-- Whether the instruction lies in the filter of the clause. -/
def Region.filters (r : Region) (pc : Nat) : Bool := r.filter.any fun f => decide (f.1 ≤ pc ∧ pc < r.handler)

/-- For an instruction in a filter the start of its `try` and the clauses behind it: there the search goes on if the filter says no. -/
def filterAt (pc : Nat) : List Region → Option (Nat × List Region)
  | [] => none
  | r :: rest => if r.filters pc then some (r.start, rest) else filterAt pc rest

/-- An exception that leaves a filter is dropped, and the filter has said no (ECMA-335 I.12.4.2.5; `ExceptionHandling.cs` of the runtime): the search goes on
    with the exception the filter was asked about. `endfilter` with 0 is the same. -/
def Code.land (i : Image) (c : Code) (pc : Nat) (e : Exn) : Landing := match filterAt pc c.regions with
  | none => go pc e c.regions
  | some (start, rest) => match c.pending with
    | some (.filtering e) => go start e rest
    | _ => .unknown
where
  go (pc : Nat) (e : Exn) : List Region → Landing
    | [] => .out e
    | r :: rest => if r.guards pc then match r.catches with
        | none => .handler { c with pending := some (.raising e) } r.handler false
        | some type => match assoc i.caught type with
          | none => .unknown
          | some es => if es.contains e || es.contains .other then match r.filter with
                | none => .handler { c with pending := some (.caught e) } r.handler true
                | some (_, body) => .handler { c with pending := some (.filtering e) } body true
            else if e = .other then .unknown else go pc e rest
      else go pc e rest

/-- Whether the exception is of the type; `none` if the model does not say it. -/
def Image.isOf (i : Image) (type : Nat) (e : Exn) : Option Bool := match assoc i.caught type with
  | none => none
  | some es => if es.contains e || es.contains .other then some true else if e = .other then none else some false

/-- An object. `exact` is its class if the assembly defines it; `types` are all classes of the assembly it is an
    instance of. A delegate has the object it is called on and its method. -/
inductive Obj where
  | inst (exact : Option Nat) (types : List Nat) (fields : Nat → Value)
  | delegate (target : Option Nat) (method : Nat)
  /-- An array, or a `List<T>`. `elem` is the type it was made with. `stelem` changes the entries of an array, `listSet` those of a list, and `listAdd` makes a list longer. -/
  | items (list : Bool) (elem : Kind) (items : List Value)
  /-- A finite reverse iterator over the int array at this address. It reads the entries when it runs, not when it is made (`Reverse.cs`). -/
  | reverseIterator (source : Nat)
  /-- What `comparerNew` makes: `Equals` calls the delegate with this target and method. -/
  | comparer (target : Option Nat) (method : Nat)

@[match_pattern] abbrev Obj.array (elem : Kind) (items : List Value) : Obj := .items false elem items
@[match_pattern] abbrev Obj.list (elem : Kind) (items : List Value) : Obj := .items true elem items

/-- What the model does not say about texts, as functions of their numbers (ADR-31). A statement holds for all of them, and no instruction changes them. -/
structure Texts where
  /-- The lower 48 bits of the number of two joined texts. The upper 16 bits are the first character. -/
  join : BitVec 64 → BitVec 64 → BitVec 48
  /-- The character at an index from 1 on; the index `0x1000 + n` is the place `n` characters before the last one (ADR-60). -/
  char : BitVec 64 → Nat → BitVec 16
  /-- What a set, a list or a dictionary answers (ADR-62): for question 0 not 0 if the object at the address has the key, for question 1 the value it has for the key. -/
  ask : Nat → Nat → BitVec 64 → BitVec 64 := fun _ _ _ => 0

/-- Two such functions, where nothing depends on them. -/
def Texts.base : Texts := ⟨fun _ _ => 0, fun _ _ => 0, fun _ _ _ => 0⟩

structure World where
  heap : List Obj
  statics : Nat → Value
  texts : Texts

structure Frame where
  method : Method
  code : Code
  args : List Value
  locals : List Value
  stack : List Value
  pc : Nat

inductive Res where
  | returned (value : Option Value) (world : World)
  | threw (exn : Exn) (world : World)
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
  | .single, .single _ | .double, .double _ => true
  | .big, .big _ | .dec, .big _ => true
  | .builder, .built _ => true
  | _, _ => false

def acceptAll : List Kind → List Value → Bool
  | [], [] => true
  | k :: ks, v :: vs => k.accepts v && acceptAll ks vs
  | _, _ => false

/-- The value of a slot before the first store. For a local variable that holds a struct see `Image.unset`. -/
def Kind.zero : Kind → Value
  | .bool | .int32 => .num (.i32 0)
  | .int64 => .num (.i64 0)
  | .num t => if t.wide then .num (.i64 0) else .num (.i32 0)
  | .ref _ | .items _ _ => .ref none
  | .other => .code 0
  | .single => .single 0
  | .double => .double 0
  | .big | .dec => .big 0
  | .builder => .built (0, 0)

/-- Whether the kind is a struct of the assembly. -/
def Kind.isStruct (structs : List Nat) : Kind → Bool
  | .ref (some c) => structs.contains c
  | _ => false

/-- What a local variable of a new frame holds. IL starts one that holds a struct with zeros in all fields, which `Kind.zero` does not say: that would be null.
    The variable has no value then, the same as behind `Instr.unset`: whoever uses what is in it before the first store is `stuck`. One that builds a text has none before
    its constructor either. -/
def Image.unset (i : Image) (k : Kind) : Value := if k.isStruct i.structs || k == .builder then .code 0 else k.zero

/-- The arguments of a call in the order of the parameters, and the rest of the stack. -/
def popArgs (n : Nat) (stack : List Value) : Option (List Value × List Value) :=
  if n ≤ stack.length then some ((stack.take n).reverse, stack.drop n) else none

def enter (p : Program) (t : Nat) (args : List Value) : Option Frame :=
  match p.image.method t, assoc p.codes t with
  | some m, some c =>
    if acceptAll m.params args then some ⟨m, c, args, m.locals.map p.image.unset, [], 0⟩ else none
  | _, _ => none

/-- A new object of the class: every field holds the zero of its type. -/
def Image.blank (i : Image) (c : Class) : Obj :=
  .inst (some c.token) c.bases fun t => match i.field t with
    | some f => f.kind.zero
    | none => .code 0

namespace Floats
open Float.Model

/-- Boolean result of a comparison or the decision to take a branch, once both operands
    have been unpacked from the same format. The target offset does not affect the decision.
    The decoder represents bne.un by .ne. No other instruction is a comparison. -/
def comparisonResult (a b : UnpackedFloat) : Instr → Option Bool
  | .core (.binop .ceq) | .core (.bcmp .eq _) => some (a.beq b)
  | .core (.bcmp .ne _) => some (!a.beq b)
  | .core (.binop .clt) | .core (.bcmp .lt _) => some (a.lt b)
  | .core (.binop .cgt) | .core (.bcmp .gt _) => some (b.lt a)
  | .core (.bcmp .le _) => some (a.le b)
  | .core (.bcmp .ge _) => some (b.le a)
  | .flagUn .lt | .bcmpUn .lt _ => some (!b.le a)
  | .flagUn .gt | .bcmpUn .gt _ => some (!a.le b)
  | .bcmpUn .le _ => some (!b.lt a)
  | .bcmpUn .ge _ => some (!a.lt b)
  | _ => none

/-- Unpack at the width of the load. A mixed pair would require a conversion. -/
def compareValues (instr : Instr) : Value → Value → Option Bool
  | .single a, .single b => comparisonResult (Float32.Model.ofBits a).unpack (Float32.Model.ofBits b).unpack instr
  | .double a, .double b => comparisonResult (Float.Model.ofBits a).unpack (Float.Model.ofBits b).unpack instr
  | _, _ => none

end Floats

/-- Unsigned comparison of integers; `cgt.un` also compares a reference with null (ECMA-335 III.1.5). -/
def compareUn : UCond → Value → Value → Option Bool
  | c, .num (.i32 a), .num (.i32 b) => some (rel c a.toNat b.toNat)
  | c, .num (.i64 a), .num (.i64 b) => some (rel c a.toNat b.toNat)
  | .gt, .ref a, .ref none => some a.isSome
  | c, a, b => Floats.compareValues (.bcmpUn c 0) a b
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
  | c, a, b => Floats.compareValues (.core (.bcmp c 0)) a b

def binop : BinOp → Value → Value → Except Cil.Fault Value
  | op, .num a, .num b => (Cil.binop op a b).map .num
  | .ceq, .ref a, .ref b => .ok (.num (Cil.flag (decide (a = b))))
  | op, a, b => match Floats.compareValues (.core (.binop op)) a b with
    | some r => .ok (.num (Cil.flag r))
    | none => .error .invalid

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
  | .single _ | .double _ | .code _ | .size _ | .big _ | .place _ | .built _ => none

/-! ### BigInteger (ADR-36)

The members compute on integers, as `dotnet/runtime` v11.0.0, `System.Runtime.Numerics/src/System/Numerics/BigInteger.cs` does up to the limit of
memory (assumption A34). -/

def long (isLong : Bool) : Kind := if isLong then .int64 else .big

/-- The parameters of the member, with the value it is called on, and what it returns. -/
def BigOp.params : BigOp → List Kind
  | .const _ => []
  | .ofInt wide => [if wide then .int64 else .int32]
  | .toInt _ | .neg | .is _ => [.big]
  | .add | .sub | .mul => [.big, .big]
  | .compare _ left right => [long left, long right]
  | .decConst _ => []
  | .decOf wide | .decNew wide _ => [if wide then .int64 else .int32]
  | .decParts => [.int32, .int32, .int32, .bool, .num .u8]
  | .decNeg => [.dec]
  | .decAdd | .decSub | .decCompare _ => [.dec, .dec]

def BigOp.returns : BigOp → Kind
  | .toInt wide => if wide then .int64 else .int32
  | .compare _ _ _ | .is _ | .decCompare _ => .bool
  | .decConst _ | .decOf _ | .decNew _ _ | .decParts | .decNeg | .decAdd | .decSub => .dec
  | _ => .big

/-- The integer an operand stands for. -/
def Value.number : Value → Int
  | .big n => n
  | .num v => signed v
  | _ => 0

def orders : Cond → Int → Int → Bool
  | .eq, a, b => decide (a = b)
  | .ne, a, b => decide (a ≠ b)
  | .lt, a, b => decide (a < b)
  | .le, a, b => decide (a ≤ b)
  | .gt, a, b => decide (a > b)
  | .ge, a, b => decide (a ≥ b)

/-- The constructors of `decimal`. -/
def BigOp.makes : BigOp → Bool
  | .decNew _ _ | .decParts => true
  | _ => false

/-- Whether the model says what the member does for these numbers: for a scale above 28 the constructor of `decimal` throws another exception. -/
def BigOp.covers : BigOp → List Int → Bool
  | .decParts, [_, _, _, _, scale] => decide (scale ≤ 28)
  | _, _ => true

/-- The result of the member on arguments of its types; `none` where it throws `OverflowException`. -/
def BigOp.apply : BigOp → List Int → Option Value
  | .const n, _ => some (.big n)
  | .ofInt _, [a] => some (.big a)
  | .toInt wide, [a] => if signedRange wide a then some (.num (bits wide a)) else none
  | .neg, [a] => some (.big (-a))
  | .add, [a, b] => some (.big (a + b))
  | .sub, [a, b] => some (.big (a - b))
  | .mul, [a, b] => some (.big (a * b))
  | .compare c _ _, [a, b] => some (.num (Cil.flag (match c with
    | .eq => decide (a = b) | .ne => decide (a ≠ b) | .lt => decide (a < b) | .le => decide (a ≤ b) | .gt => decide (a > b) | .ge => decide (a ≥ b))))
  | .is n, [a] => some (.num (Cil.flag (decide (a = n))))
  | .decConst n, _ => some (.big n)
  | .decOf _, [a] => some (.big (a * Dec.one))
  | .decNew _ false, [a] => some (.big (a * Dec.one))
  | .decNew wide true, [a] => some (.big (a % (if wide then 18446744073709551616 else 4294967296) * Dec.one))
  | .decParts, [lo, mid, hi, negative, scale] => some (.big (Dec.ofParts lo mid hi negative scale))
  | .decNeg, [a] => some (.big (-a))
  | .decAdd, [a, b] => (Dec.round? (a + b)).map .big
  | .decSub, [a, b] => (Dec.round? (a - b)).map .big
  | .decCompare c, [a, b] => some (.num (Cil.flag (orders c a b)))
  | _, _ => none

/-- What the member leaves on the stack, below its result: no result where it throws, and nothing at all for operands of other types. -/
def BigOp.run (op : BigOp) (stack : List Value) : Option (Option Value × List Value) :=
  match popArgs op.params.length stack with
  | some (args, rest) => if acceptAll op.params args && op.covers (args.map Value.number) then some (op.apply (args.map Value.number), rest) else none
  | none => none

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

def setEntry (o : Obj) (index : Nat) (v : Value) : Obj :=
  match o with
  | .items l k vs => .items l k (vs.set index v)
  | o => o

/-- Puts an entry behind the last one. -/
def addEntry (o : Obj) (v : Value) : Obj :=
  match o with
  | .items l k vs => .items l k (vs ++ [v])
  | o => o

/-- What a store into an array finds at this index: `none` where the model says nothing, `some none` for an index out of range. -/
def storeEntry (heap : List Obj) (address : Nat) (index : BitVec 32) (fits : Kind → Bool) (v : Value) : Option (Option (List Obj)) :=
  match heap[address]? with
  | some (.items false elem items) =>
    if index.toNat < items.length then if fits elem then some (some (heap.modify address (setEntry · index.toNat v))) else none
    else some none
  | _ => none

/-- Whether an array of these entries takes the reference: null, or an object that is known to be of the class of the entries. A string is one where the
    image describes strings. For any other object .NET throws `ArrayTypeMismatchException` or not; the model says nothing. -/
def takes (heap : List Obj) (r : Option Nat) : Kind → Bool
  | .ref c => match r, c with
    | none, _ => true
    | some a, some c => match heap[a]? with
      | some (.inst _ types _) => types.contains c
      | _ => false
    | some _, none => false
  | _ => false

/-! ### Lists the program makes (ADR-81)

`System.Private.CoreLib/src/System/Collections/Generic/List.cs` of `dotnet/runtime` v11.0.0. A list is an object on the heap, so two names for it see the same entries. Its capacity
and its version are not modelled: without `Capacity` and without an enumerator, which the extractor describes neither of, nothing can read them. -/

/-- The entries of the list at this address, if it is a `List<T>` with entries of this type. -/
def listEntries (heap : List Obj) (address : Nat) (k : Kind) : Option (List Value) :=
  match heap[address]? with
  | some (.items true elem items) => if elem = k then some items else none
  | _ => none

/-- Whether a list of these entries takes the value: a number of the type, null, or an object that is known to be of the class. The type of the parameter says so for valid code. -/
def listTakes (heap : List Obj) (k : Kind) : Value → Bool
  | .ref r => takes heap r k
  | v => k.accepts v

/-- The entry of an array or a list: `none` for a value the instruction does not read, `some none` for an index out of range.
    Both are shorter than 2^31, so a negative index lies beyond its end. -/
def element (heap : List Obj) (list : Bool) (k : Kind) (address : Nat) (index : BitVec 32) : Option (Option Value) :=
  match heap[address]? with
  | some (.items l elem items) => if l = list ∧ k.size = elem.size then match items[index.toNat]? with
      | some v => if k.accepts v then some (some v) else none
      | none => some none
    else none
  | _ => none

/-! ### Joined texts (ADR-31) -/

/-- The fields of the class that stands for `string`: the one for the number and the one for the length. -/
def Image.textFields (i : Image) : Option (Nat × Nat) :=
  match i.text with
  | none => none
  | some c => match i.fields.find? (fun f => f.owner == c && f.kind == .int64), i.fields.find? (fun f => f.owner == c && f.kind == .int32) with
    | some number, some length => some (number.token, length.token)
    | _, _ => none

/-- The class that stands for `string`. -/
def Image.textClass (i : Image) : Option Class := i.text.bind i.cls

/-- The number and the length of a text: null counts as the empty text, and of the field for the length only the lower 31 bits count. -/
def Image.textOf (i : Image) (heap : List Obj) : Value → Option (BitVec 64 × BitVec 32)
  | .ref none => some (0, 0)
  | .ref (some a) => match i.textFields with
    | some (number, length) => match i.load heap a number, i.load heap a length with
      | some (.num (.i64 n)), some (.num (.i32 l)) => some (n, l &&& 0x7FFFFFFF)
      | _, _ => none
    | none => none
  | _ => none

/-- The length of two joined texts. A sum no `int` can hold becomes the largest one: `string.Concat` makes no such text, it throws `OutOfMemoryException`. -/
def joinedLength (a b : BitVec 32) : BitVec 32 := .ofNat 32 (min (a.toNat + b.toNat) 0x7FFFFFFF)

/-- The digits of a number with at most `fuel + 1` of them, as UTF-16 code units. -/
def digitUnits : Nat → Nat → List Nat
  | 0, n => [48 + n % 10]
  | fuel + 1, n => if n < 10 then [48 + n] else digitUnits fuel (n / 10) ++ [48 + n % 10]

/-- What `int.ToString` makes of a number with the invariant culture: a minus sign for a negative one, then its digits (ADR-64). -/
def decimalUnits (n : Int) : List Nat := (if n < 0 then [45] else []) ++ digitUnits 9 n.natAbs

/-- The number of the text of an `int`: its first character, 16 bits no other text has below it, and the `int` itself. So two of them are the same text exactly if the numbers are the same.
    `namesTexts` checks that the literals keep to it, and for the texts of an input a proof holds whatever numbers they have. -/
def decimalMark : BitVec 16 := 0xDEC1

def decimal (n : BitVec 32) : BitVec 64 × BitVec 32 :=
  let units := decimalUnits n.toInt
  (BitVec.ofNat 16 (units.headD 0) ++ (decimalMark ++ n), .ofNat 32 units.length)

/-- Two joined texts. An empty one leaves the other as it is. Otherwise the first character is that of the first text, the lengths add up, and nothing else
    is said than that the number depends on the two numbers. -/
def Texts.joined (t : Texts) (a b : BitVec 64 × BitVec 32) : BitVec 64 × BitVec 32 :=
  if a.2 = 0 then b else if b.2 = 0 then a else (a.1.extractLsb' 48 16 ++ t.join a.1 b.1, joinedLength a.2 b.2)

/-- Joins from left to right. -/
def Texts.all (t : Texts) (parts : List (BitVec 64 × BitVec 32)) : BitVec 64 × BitVec 32 := parts.foldl t.joined (0, 0)

/-- The texts of these values. -/
def Image.textsOf (i : Image) (heap : List Obj) : List Value → Option (List (BitVec 64 × BitVec 32))
  | [] => some []
  | v :: vs => match i.textOf heap v, i.textsOf heap vs with
    | some t, some ts => some (t :: ts)
    | _, _ => none

/-- The object of a text, as the constructor for the literals makes it. -/
def Image.textObj (i : Image) (c : Class) (t : BitVec 64 × BitVec 32) : Option Obj :=
  match i.textFields with
  | some (number, length) => some (setField (setField (i.blank c) number (.num (.i64 t.1))) length (.num (.i32 t.2)))
  | none => none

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

/-- The numbers for which the constructor finds enough memory. It asks for the length and eleven more characters for each hole, and at least for 256; for a sum no array can
    have it throws. C# hands on the numbers of the text in the source. -/
def BuilderOp.asks (length holes : BitVec 32) : Bool := decide (length.toNat ≤ 65535 ∧ holes.toNat ≤ 65535)

/-- What the member leaves in the variable `n` it is called on, and on the stack (`DefaultInterpolatedStringHandler.cs` of the runtime). `some none` is the
    `NullReferenceException` of a literal that is null. Behind `finish` the variable has no value until the next constructor; C# does not use it there. -/
def BuilderOp.run (i : Image) (heap : List Obj) (texts : Texts) (locals : List Value) (op : BuilderOp) (stack : List Value) : Option (Option (List Value × List Value × Option Obj)) :=
  match op, stack with
  | .start, .num (.i32 holes) :: .num (.i32 length) :: .place n :: s => if BuilderOp.asks length holes then some (some (locals.set n (.built (0, 0)), s, none)) else none
  | .literal, .ref none :: .place _ :: _ => some none
  | .literal, v :: .place n :: s | .part, v :: .place n :: s => match locals[n]?, i.textOf heap v with
    | some (.built t), some u => some (some (locals.set n (.built (texts.joined t u)), s, none))
    | _, _ => none
  | .finish, .place n :: s => match locals[n]?, i.textClass with
    | some (.built t), some c => (i.textObj c t).map fun o => some (locals.set n (.code 0), .ref (some heap.length) :: s, some o)
    | _, _ => none
  | _, _ => none

/-- The number that stands for a key: the integer, or the number of a text. Null has none. -/
def Image.keyOf (i : Image) (heap : List Obj) : Value → Option (BitVec 64)
  | .num (.i32 b) => some (b.signExtend 64)
  | .num (.i64 b) => some b
  | .ref (some a) => (i.textOf heap (.ref (some a))).map (·.1)
  | _ => none

/-- The value a dictionary keeps, in the variable it is written to. -/
def Kind.kept : Kind → BitVec 64 → Option Value
  | .int32, b => some (.num (.i32 (b.setWidth 32)))
  | .int64, b => some (.num (.i64 b))
  | _, _ => none

/-- Whether these are strings. The model does not say which strings are the same object, so none goes to a comparer, whose method can ask for it. -/
def Image.areTexts (i : Image) : Kind → Bool
  | .ref (some c) => i.text == some c
  | _ => false

def exec (p : Program) (f : Frame) (w : World) (next : Nat) (instr : Instr) : Step :=
  let go (pc : Nat) (stack : List Value) : Step := .next { f with pc := pc, stack := stack } w
  let stuck : Step := .done .stuck
  let load (list : Bool) (outside : Exn) (k : Kind) : Step := match f.stack with
    | .num (.i32 _) :: .ref none :: _ => .done (.threw .nullReference w)
    | .num (.i32 n) :: .ref (some a) :: s => match element w.heap list k a n with
      | some (some v) => go next (v :: s)
      | some none => .done (.threw outside w)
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
      | .error .overflow => .done (.threw .overflow w)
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
  | .ldcR4 bits => go next (.single bits :: f.stack)
  | .ldcR8 bits => go next (.double bits :: f.stack)
  | .ldstr _ => stuck
  | .neg => match f.stack with
    | .single a :: s => go next (.single (a ^^^ 0x80000000) :: s)
    | .double a :: s => go next (.double (a ^^^ 0x8000000000000000) :: s)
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
    | .num (.i64 a) :: s => if Cil.Fits32 a.toInt then go next (.num (.i32 (a.truncate 32)) :: s) else .done (.threw .overflow w)
    | _ => stuck
  | .not => match f.stack with
    | .num a :: s => go next (.num (complement a) :: s)
    | _ => stuck
  | .num op => match f.stack with
    | .num b :: .num a :: s => match numOp op a b with
      | .ok v => go next (.num v :: s)
      | .error .overflow => .done (.threw (op.fault b) w)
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
      | .error _ => .done (.threw .overflow w)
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
    | .ref none :: _ => .done (.threw .nullReference w)
    | .ref (some a) :: s => match p.image.load w.heap a t with
      | some v => go next (v :: s)
      | none => stuck
    | _ => stuck
  | .stfld t => match f.stack with
    | _ :: .ref none :: _ => .done (.threw .nullReference w)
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
  | .throw => .done (.threw .other w)
  | .throwNew e => .done (.threw e w)
  | .ldlen => match f.stack with
    | .ref none :: _ => .done (.threw .nullReference w)
    | .ref (some a) :: s => match w.heap[a]? with
      | some (.array _ items) => go next (.size items.length :: s)
      | _ => stuck
    | _ => stuck
  | .ldelemI4 => load false .indexOutOfRange .int32
  | .ldelemI8 => load false .indexOutOfRange .int64
  | .ldelemRef => load false .indexOutOfRange (.ref none)
  | .ldelem t => load false .indexOutOfRange (.num t)
  -- An array longer than `Array.MaxLength` ends in an `OutOfMemoryException`, which the model does not follow.
  | .newarr t => match assoc p.image.entries t, f.stack with
    | some elem, .num (.i32 n) :: s =>
      if n.toInt < 0 then .done (.threw .overflow w)
      else if n.toNat ≤ 0x7FFFFFC7 then
        .next { f with pc := next, stack := .ref (some w.heap.length) :: s } { w with heap := w.heap ++ [.array elem (List.replicate n.toNat elem.zero)] }
      else stuck
    | _, _ => stuck
  | .stelem t => match f.stack with
    | .num _ :: .num (.i32 _) :: .ref none :: _ => .done (.threw .nullReference w)
    | .num v :: .num (.i32 n) :: .ref (some a) :: s =>
      match storeEntry w.heap a n (fun elem => (Kind.num t).size == elem.size && elem.accepts (.num v)) (.num v) with
      | some (some heap) => .next { f with pc := next, stack := s } { w with heap := heap }
      | some none => .done (.threw .indexOutOfRange w)
      | none => stuck
    | _ => stuck
  | .stelemRef => match f.stack with
    | .ref _ :: .num (.i32 _) :: .ref none :: _ => .done (.threw .nullReference w)
    | .ref r :: .num (.i32 n) :: .ref (some a) :: s => match storeEntry w.heap a n (takes w.heap r) (.ref r) with
      | some (some heap) => .next { f with pc := next, stack := s } { w with heap := heap }
      | some none => .done (.threw .indexOutOfRange w)
      | none => stuck
    | _ => stuck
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
  | .leave t =>
    let to := f.code.leave f.pc t
    .next { f with code := to.1, pc := to.2, stack := [] } w
  | .endfinally => match f.code.pending with
    | some (.goto t) =>
      let to := f.code.leave f.pc t
      .next { f with code := to.1, pc := to.2, stack := [] } w
    | some (.raising e) => .done (.threw e w)
    | _ => stuck
  | .rethrow => match f.code.pending with
    | some (.caught e) => .done (.threw e w)
    | _ => stuck
  | .caughtIs t => match f.code.pending, f.stack with
    | some (.filtering e), _ :: s => match p.image.isOf t e with
      | some b => go next (.num (.i32 (if b then 1 else 0)) :: s)
      | none => stuck
    | _, _ => stuck
  -- ECMA-335 III.3.34 knows the answers 0 and 1 only. `Code.land` goes on behind the filter with the exception it was asked about.
  | .endfilter => match f.code.pending, f.stack with
    | some (.filtering e), [.num (.i32 v)] => if v = 0 then .done (.threw e w) else match f.code.regions.find? (·.filters f.pc) with
      | some r => if v = 1 then .next { f with code := { f.code with pending := some (.caught e) }, pc := r.handler, stack := [.code 0] } w else stuck
      | none => stuck
    | _, _ => stuck
  | .address _ => stuck
  | .noValue | .target | .nothing => go next (.ref none :: f.stack)
  | .dropTarget => match f.stack with
    | _ :: s => go next s
    | [] => stuck
  -- No slot takes this value and no instruction computes with it (`Kind.accepts`): whoever reads the variable now and uses what is in it is `stuck`.
  | .unset (.arg n) => .next { f with pc := next, args := f.args.set n (.code 0) } w
  | .unset (.loc n) => .next { f with pc := next, locals := f.locals.set n (.code 0) } w
  | .unset _ => stuck
  | .asThis _ => go next f.stack
  | .place n => go next (.place n :: f.stack)
  -- Without the key the variable is 0 afterwards. Null is no key: `Dictionary` throws for it.
  | .tryGet n k => match f.stack with
    | _ :: .ref none :: _ => .done (.threw .nullReference w)
    | .ref none :: .ref (some _) :: _ => .done (.threw .argumentNull w)
    | key :: .ref (some a) :: s => match p.image.keyOf w.heap key with
      | some b => match k.kept (if w.texts.ask 0 a b = 0 then 0 else w.texts.ask 1 a b) with
        | some v => .next { f with pc := next, stack := .num (.i32 (if w.texts.ask 0 a b = 0 then 0 else 1)) :: s, locals := f.locals.set n v } w
        | none => stuck
      | none => stuck
    | _ => stuck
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
      | some (.listNew k false), s => .next { f with pc := next, stack := .ref (some w.heap.length) :: s } { w with heap := w.heap ++ [.list k []] }
      -- Above `Array.MaxLength` .NET throws an `OutOfMemoryException`, which the model does not follow.
      | some (.listNew k true), .num (.i32 n) :: s =>
        if n.toInt < 0 then .done (.threw .argumentOutOfRange w)
        else if n.toNat ≤ 0x7FFFFFC7 then .next { f with pc := next, stack := .ref (some w.heap.length) :: s } { w with heap := w.heap ++ [.list k []] }
        else stuck
      -- In a `try` C# makes the builder of a text on the stack and stores it then (ADR-40).
      | some (.builder .start), .num (.i32 holes) :: .num (.i32 length) :: s => if BuilderOp.asks length holes then go next (.built (0, 0) :: s) else stuck
      -- The constructors of `decimal`.
      | some (.big op), s => if op.makes then match op.run s with
          | some (some v, rest) => go next (v :: rest)
          | _ => stuck
        else stuck
      | _, _ => stuck
  | .call t => match p.image.method t with
    | some m => match popArgs m.params.length f.stack with
      | some (args, rest) => enterWith t args rest w none
      | none => stuck
    | none => match assoc p.image.externals t, f.stack with
      | some .objectInit, .ref _ :: s => go next s
      | some (.join n), s => match popArgs n s, p.image.textClass with
        | some (args, rest), some c => match p.image.textsOf w.heap args with
          | some parts => match p.image.textObj c (w.texts.all parts) with
            | some o => .next { f with pc := next, stack := .ref (some w.heap.length) :: rest } { w with heap := w.heap ++ [o] }
            | none => stuck
          | none => stuck
        | _, _ => stuck
      -- The entries are read now, and the new text does not change with them. For null .NET throws an `ArgumentNullException`; that has no meaning here.
      | some .joinAll, .ref (some a) :: s => match w.heap[a]?, p.image.textClass with
        | some (.items false elem entries), some c => if elem = .ref (some c.token) then match p.image.textsOf w.heap entries with
            | some parts => match p.image.textObj c (w.texts.all parts) with
              | some o => .next { f with pc := next, stack := .ref (some w.heap.length) :: s } { w with heap := w.heap ++ [o] }
              | none => stuck
            | none => stuck
          else stuck
        | _, _ => stuck
      | some (.character index), .num (.i64 n) :: s => go next (.num (.i32 ((w.texts.char n index).setWidth 32)) :: s)
      | some .decimal, .num (.i32 n) :: s => match p.image.textClass with
        | some c => match p.image.textObj c (Program.decimal n) with
          | some o => .next { f with pc := next, stack := .ref (some w.heap.length) :: s } { w with heap := w.heap ++ [o] }
          | none => stuck
        | none => stuck
      | some (.ask question), .num (.i64 key) :: .ref (some a) :: s => go next (.num (.i64 (w.texts.ask question a key)) :: s)
      | some .comparerNew, .ref _ :: .ref none :: _ => .done (.threw .argumentNull w)
      | some .comparerNew, .ref _ :: .ref (some d) :: s => match w.heap[d]? with
        | some (.delegate target m) =>
          .next { f with pc := next, stack := .ref (some w.heap.length) :: s } { w with heap := w.heap ++ [.comparer target m] }
        | _ => stuck
      | some .reverseInts, .ref none :: _ => .done (.threw .argumentNull w)
      | some .reverseInts, .ref (some a) :: s => match w.heap[a]? with
        | some (.array .int32 _) =>
          .next { f with pc := next, stack := .ref (some w.heap.length) :: s }
            { w with heap := w.heap ++ [.reverseIterator a] }
        | _ => stuck
      | some .iteratorEqual, .ref (some b) :: .ref (some a) :: s =>
        match w.heap[a]?, w.heap[b]? with
        | some (.reverseIterator x), some (.reverseIterator y) => match w.heap[x]?, w.heap[y]? with
          | some (.array .int32 xs), some (.array .int32 ys) => match (Finite.recent xs ys).1 with
            | some equal => go next (.num (.i32 (if equal then 1 else 0)) :: s)
            | none => .done (.threw .other w)
          | _, _ => stuck
        | _, _ => stuck
      | some .sequenceEqual, .ref _ :: .ref _ :: .ref none :: _ | some .sequenceEqual, .ref _ :: .ref none :: .ref _ :: _ => .done (.threw .argumentNull w)
      | some .sequenceEqual, .ref (some c) :: .ref (some b) :: .ref (some a) :: s =>
        match w.heap[a]?, w.heap[b]?, w.heap[c]? with
        | some (.items _ kx xs), some (.items _ ky ys), some (.comparer target m) =>
          if (p.image.method m).any (·.returns == some .bool) ∧ p.image.areTexts kx = false ∧ p.image.areTexts ky = false then
            if xs.length = ys.length then match enterAll p m target (xs.zip ys) with
              | some calls => .all calls w { f with pc := next, stack := s }
              | none => stuck
            else go next (.num (.i32 0) :: s)
          else stuck
        | _, _, _ => stuck
      | some (.big op), s => match op.run s with
        | some (some v, rest) => go next (v :: rest)
        | some (none, _) => .done (.threw .overflow w)
        | none => stuck
      | some (.builder op), s => match op.run p.image w.heap w.texts f.locals s with
        | some (some (locals, s, made)) => .next { f with pc := next, stack := s, locals := locals } { w with heap := w.heap ++ made.toList }
        | some none => .done (.threw .nullReference w)
        | none => stuck
      | _, _ => stuck
  | .callvirt t => match p.image.method t with
    | some m => match popArgs m.params.length f.stack with
      | some (.ref none :: _, _) => .done (.threw .nullReference w)
      | some (.ref (some a) :: args, rest) => match p.image.dispatch w.heap m a with
        | some target => enterWith target (.ref (some a) :: args) rest w none
        | none => stuck
      | _ => stuck
    | none => match assoc p.image.externals t with
      | some (.delegateInvoke params returns) => match popArgs (params.length + 1) f.stack with
        | some (.ref none :: _, _) => .done (.threw .nullReference w)
        | some (.ref (some a) :: args, rest) => match w.heap[a]? with
          | some (.delegate target m) =>
            if (p.image.method m).any (·.returns == returns) then
              enterWith m (match target with | some o => .ref (some o) :: args | none => args) rest w none
            else stuck
          | _ => stuck
        | _ => stuck
      | some .listCount => match f.stack with
        | .ref none :: _ => .done (.threw .nullReference w)
        | .ref (some a) :: s => match w.heap[a]? with
          | some (.list _ items) => go next (.num (.i32 (.ofNat 32 items.length)) :: s)
          | _ => stuck
        | _ => stuck
      | some (.listItem k outside) => load true outside k
      -- A list grows up to `Array.MaxLength`; behind that `Add` throws an `OutOfMemoryException`, which the model does not follow.
      | some (.listAdd k) => match f.stack with
        | _ :: .ref none :: _ => .done (.threw .nullReference w)
        | v :: .ref (some a) :: s => match listEntries w.heap a k with
          | some items => if items.length < 0x7FFFFFC7 ∧ listTakes w.heap k v = true then
              .next { f with pc := next, stack := s } { w with heap := w.heap.modify a (addEntry · v) } else stuck
          | none => stuck
        | _ => stuck
      | some (.listSet k) => match f.stack with
        | _ :: .num (.i32 _) :: .ref none :: _ => .done (.threw .nullReference w)
        | v :: .num (.i32 n) :: .ref (some a) :: s => match listEntries w.heap a k with
          | some items => if n.toNat < items.length then
              if listTakes w.heap k v then .next { f with pc := next, stack := s } { w with heap := w.heap.modify a (setEntry · n.toNat v) } else stuck
            else .done (.threw .argumentOutOfRange w)
          | none => stuck
        | _ => stuck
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

/-- Whether every array and list of the first heap has the same entries in the second one. -/
def keepsArrays (heap heap' : List Obj) : Bool :=
  (List.range heap.length).all fun a => match heap[a]?, heap'[a]? with
    | some (.items _ _ xs), some (.items _ _ ys) => xs == ys
    | some (.items _ _ _), _ => false
    | _, _ => true

/-- Runs these frames until the first one that returns `false`, and returns whether there is none. The frames were made with the entries at the start, while
    .NET reads each entry when its call begins; so a call that changed an array is `stuck`. -/
def runAll (go : Frame → World → Res) : List Frame → World → Res
  | [], w => .returned (some (.num (.i32 1))) w
  | c :: cs, w => match go c w with
    | .returned (some (.num (.i32 b))) w' =>
      if keepsArrays w.heap w'.heap = false then .stuck else if b = 0 then .returned (some (.num (.i32 0))) w' else runAll go cs w'
    | .returned _ _ => .stuck
    | r => r

/-- What a result other than a return means for the frame: an exception goes to a handler of the method, if one is there. The object on the stack of a
    `catch` is one the model says nothing about: it can be dropped, and no other instruction of the profile takes it. -/
def Frame.handle (f : Frame) (p : Program) (go : Frame → World → Res) : Res → Res
  | .threw e w => match f.code.land p.image f.pc e with
    | .handler code pc exception => go { f with code := code, pc := pc, stack := if exception then [.code 0] else [] } w
    | .out e => .threw e w
    | .unknown => .stuck
  | r => r

/-- Runs a frame to its return. A call runs the called method with the same fuel limit. -/
def run (p : Program) : Nat → Frame → World → Res
  | 0, _, _ => .outOfFuel
  | fuel + 1, f, w => match step p f w with
    | .next f' w' => run p fuel f' w'
    | .call callee w' resume made => match run p fuel callee w' with
      | .returned v w'' => run p fuel (resume.push (made.or v)) w''
      | r => f.handle p (run p fuel) r
    | .all calls w' resume => match runAll (run p fuel) calls w' with
      | .returned v w'' => run p fuel (resume.push v) w''
      | r => f.handle p (run p fuel) r
    | .done r => f.handle p (run p fuel) r

end Selvage.Program
