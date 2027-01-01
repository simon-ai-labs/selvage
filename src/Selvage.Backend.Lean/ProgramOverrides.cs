using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace Selvage.Backend.Lean;

/// <summary>
/// Whether another method can stand in the place of a virtual one in a way that its name does not show: through a row of the table <c>MethodImpl</c>
/// (ECMA-335 II.22.27), <c>.override</c> in IL (ADR-05).
/// </summary>
public static partial class ProgramExtractor
{
    /// <summary>A virtual method as an override finds it: its name, and what its parameters and its result are. The types are texts of <see cref="TypeTexts"/>.</summary>
    private sealed record Signed(string Name, string Parameters, string Returns);

    /// <summary>A class with its type arguments, written with the type parameters of the lowest class of its line.</summary>
    private readonly record struct Level(TypeDefinitionHandle Type, ImmutableArray<string> Arguments);

    /// <summary>A class and the classes above it, the lowest first, as far as the assembly has them.</summary>
    /// <param name="IsOpen">Whether a class other than <c>Object</c> follows that is not read here, and with it the explicit overrides it has.</param>
    private sealed record Line(List<Level> Levels, bool IsOpen)
    {
        public int Of(TypeDefinitionHandle type) => Levels.FindIndex(l => l.Type == type);
    }

    /// <summary>A method that a class puts into a place, by its name or with a row.</summary>
    /// <param name="Level">The class in its line.</param>
    /// <param name="Place">The place the method goes into.</param>
    /// <param name="Own">The place the method has by its name.</param>
    /// <param name="Shape">What two methods in one place have in common.</param>
    /// <param name="IsBody">Whether a row of the class puts the method anywhere, which can be another place than this one.</param>
    private readonly record struct Taken(int Level, string Place, string Own, string Shape, bool IsBody);

    /// <summary>The start of the name of a place whose first method is in a class that is not read here.</summary>
    private const string Outside = "::";

    /// <summary>
    /// Writes types so that two texts are the same only if the types are. Around the scope of a name stand marks: without them the texts of two types can only
    /// differ if the types do, because a type keeps its name when an assembly forwards it.
    /// </summary>
    private sealed class TypeTexts(ProgramKinds kinds) : ISignatureTypeProvider<string, ImmutableArray<string>>
    {
        private static string Scoped(EntityHandle scope, string name) => $"\u0001{MetadataTokens.GetToken(scope):X8}\u0002{name}";

        /// <summary>The length in front keeps any name from looking like two.</summary>
        public static string Parts(IEnumerable<string> parts) => string.Concat(parts.Select(p => $"{p.Length}:{p}"));

        /// <summary>The text without the scopes, all of which have the same length.</summary>
        public static string Loose(string text) => Regex.Replace(text, "\u0001[0-9A-F]{8}\u0002", "");

        public string GetPrimitiveType(PrimitiveTypeCode typeCode) => "System." + typeCode;
        public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => Scoped(EntityHandle.ModuleDefinition, kinds.NameOf(handle));

        public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
        {
            EntityHandle scope = handle;
            while (scope.Kind == HandleKind.TypeReference)
            {
                scope = reader.GetTypeReference((TypeReferenceHandle)scope).ResolutionScope;
            }

            return Scoped(scope, kinds.Parent(handle).Name);
        }

        public string GetTypeFromSpecification(MetadataReader reader, ImmutableArray<string> genericContext, TypeSpecificationHandle handle, byte rawTypeKind)
            => reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

        public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) => "<" + Parts([genericType, .. typeArguments]);

        [Verify]
        public string GetSZArrayType(string elementType)
        {
            Spec.Ensures((string r) => r == "[]" + elementType);

            return "[]" + elementType;
        }

        public string GetArrayType(string elementType, ArrayShape shape) => $"[{shape.Rank};{string.Join(',', shape.Sizes)};{string.Join(',', shape.LowerBounds)}]{elementType}";

        [Verify]
        public string GetByReferenceType(string elementType)
        {
            Spec.Ensures((string r) => r == "&" + elementType);

            return "&" + elementType;
        }

        [Verify]
        public string GetPointerType(string elementType)
        {
            Spec.Ensures((string r) => r == "*" + elementType);

            return "*" + elementType;
        }

        [Verify]
        public string GetPinnedType(string elementType)
        {
            Spec.Ensures((string r) => r == "^" + elementType);

            return "^" + elementType;
        }

        public string GetFunctionPointerType(MethodSignature<string> signature) => $"({signature.Header.RawValue}" + Parts([signature.ReturnType, .. signature.ParameterTypes]);
        public string GetGenericMethodParameter(ImmutableArray<string> genericContext, int index) => $"!!{index}";
        public string GetGenericTypeParameter(ImmutableArray<string> genericContext, int index) => index < genericContext.Length ? genericContext[index] : $"!?{index}";
        public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => (isRequired ? "!" : "?") + Parts([modifier, unmodifiedType]);
    }

    private sealed partial class Reader
    {
        private readonly Dictionary<TypeDefinitionHandle, Line> lines = [];
        private ILookup<TypeDefinitionHandle, TypeDefinitionHandle>? derivedOf;

        /// <summary>
        /// Refuses a virtual method if a row, in its class or in one below it down to <paramref name="type"/>, can put another method in its place. A row ties two places: its body
        /// stands in both, and what a class below puts into one of them, the runtime can put into the other one too. That is how it keeps overrides with another result type
        /// together. It can write that into the table of the base class as well, so for a tied place the classes derived from <paramref name="type"/> count.
        /// A row that gives the method itself a further place changes nothing for it.
        /// </summary>
        private void RefuseReplaced(int method, TypeDefinitionHandle type)
        {
            if ((md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(method)).Attributes & MethodAttributes.Virtual) == 0 || !IsTied(method, type, type))
            {
                return;
            }

            foreach (var below in Below(type))
            {
                if (Above(below).Of(type) < 0)
                {
                    throw new Refused($"{kinds.NameOf(below)} derives from a class of the assembly through a reference to another assembly. Whether it overrides {Name(method)} explicitly is not known here; that is outside the profile.");
                }

                IsTied(method, type, below);
            }
        }

        /// <summary>
        /// Whether the place of the method is tied to another one, or can be, by the classes from <paramref name="last"/> up. If they can replace the method for an object of
        /// <paramref name="type"/>, it is refused.
        /// </summary>
        private bool IsTied(int method, TypeDefinitionHandle type, TypeDefinitionHandle last)
        {
            var line = Above(last);
            var places = Places(line);
            var (place, shape) = places[method];
            if (line.Levels.TrueForAll(l => md.GetTypeDefinition(l.Type).GetMethodImplementations().Count == 0))
            {
                return line.IsOpen && IsOutside(place);
            }

            var taken = line.Levels.SelectMany((_, at) => Taking(line, at, places)).Where(t => t.Shape == shape).ToList();
            HashSet<string> tied = [place];
            while (taken.Exists(t => tied.Contains(t.Own) && tied.Add(t.Place)))
            {
            }

            var (of, owner) = (line.Of(type), line.Of(md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(method)).GetDeclaringType()));
            // For the place itself the classes from that of the object up to that of the method count, which took it over from those above. For a tied place all
            // count, but above the method not what tied it.
            var by = taken.FindIndex(t => t.Own != place && tied.Contains(t.Place)
                && ((t.Level >= of && t.Level <= owner) || (t.Place != place && (t.Level < of || !tied.Contains(t.Own)))));
            if (by >= 0)
            {
                throw new Refused($"{Name(method)} is overridden explicitly in {kinds.NameOf(line.Levels[taken[by].Level].Type)}; that is outside the profile.");
            }

            // The rows of a class that is not read here can tie any of its places. Which way round does not matter then.
            HashSet<string> near = [place];
            while (taken.Exists(t => (IsNear(t.Own) || IsNear(t.Place)) && near.Add(t.Own) | near.Add(t.Place)))
            {
            }

            bool IsNear(string other) => near.Contains(other) || (line.IsOpen && IsOutside(other) && near.Any(IsOutside));
            if (!line.IsOpen || !near.Any(IsOutside))
            {
                return tied.Count > 1;
            }

            // The runtime of .NET 11.0.1 (PropagateCovariantReturnMethodImplSlots) carries over only a method that a row of its class puts somewhere, and only to a place that still
            // has the method of the base class.
            by = taken.FindIndex(t => t.IsBody && t.Level < owner && t.Own != place && near.Contains(t.Place) && !taken.Exists(o => o.Level == t.Level && o.Own == place));
            if (by >= 0)
            {
                throw new Refused($"{Name(method)} can be replaced by an explicit override in {kinds.NameOf(line.Levels[taken[by].Level].Type)}: a base class of another assembly can tie the two methods, "
                    + "and its own overrides are not known here; that is outside the profile.");
            }

            return true;
        }

        private static bool IsOutside(string place) => place.StartsWith(Outside, StringComparison.Ordinal);

        /// <summary>The class and those above it. A generic class of the assembly is read as well.</summary>
        private Line Above(TypeDefinitionHandle last)
        {
            if (lines.TryGetValue(last, out var known))
            {
                return known;
            }

            var levels = new List<Level>();
            EntityHandle at = last;
            ImmutableArray<string> arguments = [.. md.GetTypeDefinition(last).GetGenericParameters().Select((_, i) => $"!{i}")];
            while (at.Kind == HandleKind.TypeDefinition && !at.IsNil && !levels.Exists(l => l.Type == at))
            {
                levels.Add(new Level((TypeDefinitionHandle)at, arguments));
                (at, arguments) = Instance(md.GetTypeDefinition((TypeDefinitionHandle)at).BaseType, arguments);
            }

            // Object has no rows.
            return lines[last] = new Line(levels, !at.IsNil && !(at.Kind == HandleKind.TypeReference && kinds.IsCore(at) && kinds.Parent(at).Name == "System.Object"));
        }

        /// <summary>A type without its type arguments, and these (ECMA-335 II.23.2.12).</summary>
        private (EntityHandle Type, ImmutableArray<string> Arguments) Instance(EntityHandle type, ImmutableArray<string> context)
        {
            if (type.Kind != HandleKind.TypeSpecification)
            {
                return (type, []);
            }

            var blob = md.GetBlobReader(md.GetTypeSpecification((TypeSpecificationHandle)type).Signature);
            if (blob.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance)
            {
                return (type, []);
            }

            blob.ReadByte();
            var generic = blob.ReadTypeHandle();
            var decoder = new SignatureDecoder<string, ImmutableArray<string>>(new TypeTexts(kinds), md, context);
            var arguments = new string[blob.ReadCompressedInteger()];
            for (var i = 0; i < arguments.Length; i++)
            {
                arguments[i] = decoder.DecodeType(ref blob);
            }

            return (generic, [.. arguments]);
        }

        /// <summary>
        /// The classes of the assembly derived from the class. A base class that only has the name of one of the assembly counts as that one, whichever assembly the
        /// reference gives, because that one can forward it.
        /// </summary>
        private List<TypeDefinitionHandle> Below(TypeDefinitionHandle type)
        {
            if (derivedOf is null)
            {
                derivedOf = md.TypeDefinitions.SelectMany(t => Instance(md.GetTypeDefinition(t).BaseType, []).Type switch
                {
                    { Kind: HandleKind.TypeDefinition, IsNil: false } own => [(TypeDefinitionHandle)own],
                    { Kind: HandleKind.TypeReference } other => image.Types[kinds.Parent(other).Name],
                    _ => [],
                }, (t, above) => (Type: t, Above: above)).ToLookup(t => t.Above, t => t.Type);
            }

            List<TypeDefinitionHandle> below = [type];
            for (var i = 0; i < below.Count; i++)
            {
                below.AddRange(derivedOf[below[i]].Except(below));
            }

            return below[1..];
        }

        /// <summary>
        /// The virtual methods of the classes, each with its shape and its place in the table of virtual methods (ECMA-335 II.10.3): that of the nearest method above it with
        /// the same name and signature, or a new one. A place is called by the token of its first method, or by name and signature if that is not in these classes.
        /// </summary>
        private Dictionary<int, (string Place, string Shape)> Places(Line line)
        {
            var places = new Dictionary<int, (string Place, string Shape)>();
            var above = new List<(int Level, int Token, Signed Method)>();
            for (var level = line.Levels.Count - 1; level >= 0; level--)
            {
                foreach (var handle in md.GetTypeDefinition(line.Levels[level].Type).GetMethods().Where(h => (md.GetMethodDefinition(h).Attributes & MethodAttributes.Virtual) != 0))
                {
                    var (method, token) = (md.GetMethodDefinition(handle), MetadataTokens.GetToken(handle));
                    var signed = Signature(method, line.Levels[level].Arguments);
                    var isNew = (method.Attributes & MethodAttributes.NewSlot) != 0;
                    // With type arguments two methods of one class can look the same. They count as one, because an override does not say which it means.
                    var nearest = above.FindLast(m => (!isNew || m.Level == level) && (isNew ? m.Method == signed : IsSame(signed, m.Method, m.Token)));
                    places[token] = (nearest.Method is not null ? places[nearest.Token].Place : isNew ? ProgramText.Token(token) : NameOutside(signed), Shape(signed));
                    above.Add((level, token, signed));
                }
            }

            return places;
        }

        /// <summary>What a class of the line puts into which place: the methods its rows name, and those that override by their name.</summary>
        private IEnumerable<Taken> Taking(Line line, int level, Dictionary<int, (string Place, string Shape)> places)
        {
            var at = line.Levels[level];
            var type = md.GetTypeDefinition(at.Type);
            // A row for an interface does not change the table of the class.
            var rows = type.GetMethodImplementations().Select(md.GetMethodImplementation).Where(r => Meant(r.MethodDeclaration, at, line, places) is not null).ToList();
            foreach (var row in rows)
            {
                if (Meant(row.MethodDeclaration, at, line, places) is { } place && Meant(row.MethodBody, at, line, places) is { } own)
                {
                    yield return new Taken(level, place.Place, own.Place, own.Shape, true);
                }
            }

            foreach (var token in type.GetMethods().Select(m => MetadataTokens.GetToken(m)))
            {
                if (places.TryGetValue(token, out var own) && own.Place != ProgramText.Token(token))
                {
                    yield return new Taken(level, own.Place, own.Place, own.Shape, rows.Exists(r => MetadataTokens.GetToken(r.MethodBody) == token || r.MethodBody.Kind == HandleKind.MemberReference));
                }
            }
        }

        /// <summary>The place and the shape of a method that a row names; null for a method of an interface.</summary>
        private (string Place, string Shape)? Meant(EntityHandle method, Level at, Line line, Dictionary<int, (string Place, string Shape)> places)
        {
            if (method.Kind == HandleKind.MethodDefinition)
            {
                if (places.TryGetValue(MetadataTokens.GetToken(method), out var known))
                {
                    return known;
                }

                // A class that is not in the line can stand above it, if a reference leads there. Any other one the runtime does not take here.
                var definition = md.GetMethodDefinition((MethodDefinitionHandle)method);
                var above = Signature(definition, Above(definition.GetDeclaringType()).Levels[0].Arguments);
                return kinds.IsClass(definition.GetDeclaringType()) ? (NameOutside(above), Shape(above)) : null;
            }

            var reference = md.GetMemberReference((MemberReferenceHandle)method);
            var (parent, arguments) = Instance(reference.Parent, at.Arguments);
            if (parent.Kind == HandleKind.MethodDefinition)
            {
                return Meant(parent, at, line, places);
            }

            if (md.GetTypeDefinition(at.Type).GetInterfaceImplementations().Any(i => md.GetInterfaceImplementation(i).Interface == reference.Parent)
                || (parent.Kind == HandleKind.TypeDefinition && !kinds.IsClass((TypeDefinitionHandle)parent)))
            {
                return null;
            }

            if (parent.Kind == HandleKind.TypeDefinition)
            {
                // Compared as the class itself is written, before its type arguments.
                var own = Above((TypeDefinitionHandle)parent);
                var named = Signature(reference, own.Levels[0].Arguments);
                foreach (var (type, inner) in own.Levels)
                {
                    foreach (var handle in md.GetTypeDefinition(type).GetMethods())
                    {
                        if (places.TryGetValue(MetadataTokens.GetToken(handle), out var place) && IsSame(named, Signature(md.GetMethodDefinition(handle), inner), MetadataTokens.GetToken(handle)))
                        {
                            return place;
                        }
                    }
                }
            }
            else if (line.Levels.Exists(l => kinds.NameOf(l.Type) == kinds.Parent(parent).Name))
            {
                throw new Refused($"{kinds.NameOf(at.Type)} overrides {Declared(method)} explicitly through a reference to a class that has the name of one of the assembly; that is outside the profile.");
            }

            var signed = Signature(reference, arguments);
            return (NameOutside(signed), Shape(signed));
        }

        private Signed Signature(MethodDefinition method, ImmutableArray<string> arguments) => Signature(md.GetString(method.Name), method.DecodeSignature(new TypeTexts(kinds), arguments));

        private Signed Signature(MemberReference method, ImmutableArray<string> arguments) => Signature(md.GetString(method.Name), method.DecodeMethodSignature(new TypeTexts(kinds), arguments));

        private static Signed Signature(string name, MethodSignature<string> signature)
            => new(name, $"{signature.Header.RawValue}`{signature.GenericParameterCount}{TypeTexts.Parts(signature.ParameterTypes)}", signature.ReturnType);

        /// <summary>
        /// What the methods in one place have in common (ECMA-335 II.22.27, I.8.7.1): the parameters, and the result if it is a number or none. A class can take the place of
        /// another one as the result.
        /// </summary>
        private static string Shape(Signed method)
            => TypeTexts.Loose(method.Parameters) + (method.Returns.StartsWith("System.", StringComparison.Ordinal) && method.Returns is not ("System.String" or "System.Object") ? method.Returns : "");

        private static string NameOutside(Signed method) => Outside + TypeTexts.Loose(TypeTexts.Parts([method.Name, method.Parameters, method.Returns]));

        /// <summary>
        /// Whether a method overrides another one by its name and signature. If the two differ only in the assemblies their types come from, that is not known here: one
        /// can forward the type to the other.
        /// </summary>
        private bool IsSame(Signed method, Signed other, int token)
        {
            if (method != other && method.Name == other.Name && TypeTexts.Loose(method.Parameters) == TypeTexts.Loose(other.Parameters) && TypeTexts.Loose(method.Returns) == TypeTexts.Loose(other.Returns))
            {
                throw new Refused($"A method overrides {Name(token)}, or has only the same name: its signature names a type of the same name from another assembly; that is outside the profile.");
            }

            return method == other;
        }
    }
}
