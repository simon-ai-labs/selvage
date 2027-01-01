#:property PublishAot=false
// Lists the methods that somebody has written in a DLL, for eng/ci/proven.py share: dotnet run eng/ci/methods.cs -- <dll>...
// One line per method: SHA-256 of the DLL, token of the method, name of the file. Left out is what cannot carry a rule or what nobody has written: a method without code, a constructor, and what the
// compiler or a generator of source code adds, such as the members of a record. They say so with an attribute.
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;

foreach (var path in args)
{
    var bytes = File.ReadAllBytes(path);
    using var file = new PEReader(new MemoryStream(bytes));
    var reader = file.GetMetadataReader();
    var digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
    foreach (var handle in reader.MethodDefinitions)
    {
        var method = reader.GetMethodDefinition(handle);
        var name = reader.GetString(method.Name);
        // The entry point that waits for an asynchronous Main is called <Main> and has no attribute.
        if (method.RelativeVirtualAddress != 0 && name is not (".ctor" or ".cctor") && name[0] != '<'
            && !IsGenerated(reader, method.GetCustomAttributes()) && !IsInGeneratedType(reader, method.GetDeclaringType()))
        {
            Console.WriteLine($"{digest}  0x{MetadataTokens.GetToken(handle):X8}  {Path.GetFileName(path)}");
        }
    }
}

static bool IsInGeneratedType(MetadataReader reader, TypeDefinitionHandle type)
    => !type.IsNil && (IsGenerated(reader, reader.GetTypeDefinition(type).GetCustomAttributes()) || IsInGeneratedType(reader, reader.GetTypeDefinition(type).GetDeclaringType()));

static bool IsGenerated(MetadataReader reader, CustomAttributeHandleCollection attributes)
    => attributes.Any(a => NameOf(reader, reader.GetCustomAttribute(a).Constructor) is "CompilerGeneratedAttribute" or "GeneratedCodeAttribute");

// Both attributes are types of .NET, so their constructors are references and no definitions.
static string NameOf(MetadataReader reader, EntityHandle constructor)
    => constructor.Kind == HandleKind.MemberReference && reader.GetMemberReference((MemberReferenceHandle)constructor).Parent is { Kind: HandleKind.TypeReference } type
        ? reader.GetString(reader.GetTypeReference((TypeReferenceHandle)type).Name) : "";
