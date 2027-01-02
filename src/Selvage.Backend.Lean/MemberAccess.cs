namespace Selvage.Backend.Lean;

/// <summary>
/// Whether a type may use a type or a member of its assembly. The runtime throws where it may not (ECMA-335 I.8.5.3). The model knows no access, so
/// the reason goes to somebody who refuses the code. A C# compiler does not write it.
/// </summary>
/// <param name="md">The assembly.</param>
/// <param name="kinds">Its types.</param>
public sealed class MemberAccess(MetadataReader md, ProgramKinds kinds)
{
    /// <summary>Why <paramref name="from"/> may not use the member an instruction names, or a type argument in it; null if it may. Whether another assembly lets it is not asked here.</summary>
    /// <param name="member">A method, a field, a reference to one, or a generic method with its type arguments.</param>
    /// <param name="from">The type the code is in.</param>
    /// <param name="name">The name of the method the code is in.</param>
    /// <param name="offset">Where in its code.</param>
    public string? ToMember(EntityHandle member, TypeDefinitionHandle from, string name, int offset)
    {
        foreach (var argument in Arguments(member))
        {
            if (ToType(argument, from, name, offset) is { } reason)
            {
                return reason;
            }
        }

        var (owner, attributes, called) = member.Kind switch
        {
            HandleKind.MethodDefinition when md.GetMethodDefinition((MethodDefinitionHandle)member) is var m => (m.GetDeclaringType(), (int)m.Attributes, m.Name),
            HandleKind.FieldDefinition when md.GetFieldDefinition((FieldDefinitionHandle)member) is var f => (f.GetDeclaringType(), (int)f.Attributes, f.Name),
            _ => default,
        };
        return owner.IsNil || (IsVisible(owner, from) && Reaches(MetadataFlags.OfMember(attributes), owner, from)) ? null : NoAccess($"{kinds.NameOf(owner)}::{md.GetString(called)}", name, offset);
    }

    /// <summary>The same for a type of the assembly.</summary>
    /// <param name="type">The type an instruction names.</param>
    /// <param name="from">The type the code is in.</param>
    /// <param name="name">The name of the method the code is in.</param>
    /// <param name="offset">Where in its code.</param>
    public string? ToType(TypeDefinitionHandle type, TypeDefinitionHandle from, string name, int offset) => IsVisible(type, from) ? null : NoAccess(kinds.NameOf(type), name, offset);

    private static string NoAccess(string to, string name, int offset) => $"{name} has no access to {to} (IL offset {offset}); the runtime throws there.";

    /// <summary>The types of the assembly among the type arguments of a generic method or of the generic type a member belongs to. The runtime asks for access to them as well.</summary>
    private IReadOnlyCollection<TypeDefinitionHandle> Arguments(EntityHandle member)
    {
        var named = kinds.WithStrings();
        if (member.Kind == HandleKind.MethodSpecification)
        {
            md.GetMethodSpecification((MethodSpecificationHandle)member).DecodeSignature(named, []);
        }
        else if (member.Kind == HandleKind.MemberReference && md.GetMemberReference((MemberReferenceHandle)member).Parent is { Kind: HandleKind.TypeSpecification } type)
        {
            md.GetTypeSpecification((TypeSpecificationHandle)type).DecodeSignature(named, []);
        }

        return named.Defined;
    }

    /// <summary>Whether every type around <paramref name="type"/> lets <paramref name="from"/> see the one inside.</summary>
    public bool IsVisible(TypeDefinitionHandle type, TypeDefinitionHandle from)
    {
        for (var at = type; md.GetTypeDefinition(at).GetDeclaringType() is { IsNil: false } outer; at = outer)
        {
            if (!Reaches(MetadataFlags.OfNestedType((int)md.GetTypeDefinition(at).Attributes), outer, from))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Access within one assembly: a private member from its type and those nested in it, a protected one also from derived types.</summary>
    private bool Reaches(AccessScope scope, TypeDefinitionHandle owner, TypeDefinitionHandle from)
    {
        if (MetadataFlags.Reaches(scope, same: false, derives: false))
        {
            return true;
        }

        for (var at = from; !at.IsNil; at = md.GetTypeDefinition(at).GetDeclaringType())
        {
            // The base classes are read only where they count.
            if (MetadataFlags.Reaches(scope, at == owner, derives: false) || (MetadataFlags.Reaches(scope, same: false, derives: true) && Derives(at, owner)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether one type of the assembly derives from the other, by way of classes of the assembly alone.</summary>
    public bool Derives(TypeDefinitionHandle type, TypeDefinitionHandle from)
    {
        for (var at = md.GetTypeDefinition(type).BaseType; at.Kind == HandleKind.TypeDefinition && !at.IsNil; at = md.GetTypeDefinition((TypeDefinitionHandle)at).BaseType)
        {
            if ((TypeDefinitionHandle)at == from)
            {
                return true;
            }
        }

        return false;
    }
}
