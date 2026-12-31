namespace Selvage.Backend.Lean;

/// <summary>
/// The names of the types in the metadata. The tables keep the namespace, the name and the type around a nested one apart, and the runtime compares them one by one; everything here compares one text. That says the
/// same only where no two types read alike (issue 292). The runtime also compares the bytes, and one that is no UTF-8 is lost in the text.
/// </summary>
public static partial class ProgramExtractor
{
    private sealed partial class Reader
    {
        /// <summary>Refuses an assembly in which the text of a name could stand for two types.</summary>
        public void RequireDistinctNames()
        {
            if (image.Likeness is { } likeness)
            {
                throw new Refused(likeness);
            }
        }
    }

    /// <summary>
    /// Why the text of a name could stand for two types, null if no name can: a reference with a dot or a slash in its name reads like another one, and so does a nested one with a namespace; the brackets and the
    /// bar are names <see cref="ProgramTypes"/> has for itself. No compiler writes such a reference. An own type can have any name, as long as no other one reads alike.
    /// <para>Every byte that is no UTF-8 reads as U+FFFD, in the name of a method, a field or an assembly as well, so an override could be taken for that of another method. No name with this character is let through, also where
    /// it is written out: a DLL next to this one could have the other name.</para>
    /// </summary>
    internal static string? LikenessOf(AssemblyImage image)
    {
        var md = image.Metadata;
        if (ComparedNames(md).Select(md.GetString).FirstOrDefault(n => n.Contains('\uFFFD', StringComparison.Ordinal)) is { } lost)
        {
            return $"The assembly has the name '{lost}' in its metadata. Its character U+FFFD can stand for bytes that are no UTF-8, so the name could be taken for another one; that is outside the profile.";
        }

        foreach (var type in md.TypeReferences.Select(md.GetTypeReference))
        {
            var (space, name) = (md.GetString(type.Namespace), md.GetString(type.Name));
            if (name.AsSpan().IndexOfAny("./[]|") >= 0 || (space.Length > 0 && type.ResolutionScope.Kind == HandleKind.TypeReference))
            {
                return $"The assembly refers to a type with the name '{name}' and the namespace '{space}'. No compiler writes the two like that, and the type could be taken for another one; that is outside the profile.";
            }
        }

        return image.Types.FirstOrDefault(g => g.Skip(1).Any()) is { } alike
            ? $"The assembly has two types whose namespace and name read {alike.Key}. No compiler writes that, and one could be taken for the other; that is outside the profile." : null;
    }

    /// <summary>The names that something here compares: those of types, methods, fields and assemblies.</summary>
    private static IEnumerable<StringHandle> ComparedNames(MetadataReader md)
        => md.TypeDefinitions.Select(md.GetTypeDefinition).SelectMany(t => new[] { t.Namespace, t.Name })
            .Concat(md.TypeReferences.Select(md.GetTypeReference).SelectMany(t => new[] { t.Namespace, t.Name }))
            .Concat(md.MethodDefinitions.Select(m => md.GetMethodDefinition(m).Name))
            .Concat(md.FieldDefinitions.Select(f => md.GetFieldDefinition(f).Name))
            .Concat(md.MemberReferences.Select(m => md.GetMemberReference(m).Name))
            .Concat(md.AssemblyReferences.Select(a => md.GetAssemblyReference(a).Name));
}
