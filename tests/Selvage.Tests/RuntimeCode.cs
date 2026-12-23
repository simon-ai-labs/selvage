using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Selvage.Tests;

/// <summary>
/// Methods made of raw IL in an assembly of their own, compiled by the runtime without optimisation or with all of it. The two
/// attributes are the documented way to ask for either; the first call already runs the code that is meant.
/// </summary>
internal static class RuntimeCode
{
    /// <param name="parameters">Width of each parameter in bits.</param>
    /// <param name="returns">Width of the result in bits.</param>
    public static MethodInfo Load(int returns, IReadOnlyList<int> parameters, byte[] il, int maxStack, bool optimised)
    {
        var metadata = new MetadataBuilder();
        metadata.AddModule(0, metadata.GetOrAddString("Case.dll"), metadata.GetOrAddGuid(Guid.NewGuid()), default, default);
        metadata.AddAssembly(metadata.GetOrAddString("Case"), new Version(1, 0, 0, 0), default, default, 0, AssemblyHashAlgorithm.None);
        var core = metadata.AddAssemblyReference(metadata.GetOrAddString("System.Runtime"), new Version(10, 0, 0, 0), default,
            metadata.GetOrAddBlob(new byte[] { 0xB0, 0x3F, 0x5F, 0x7F, 0x11, 0xD5, 0x0A, 0x3A }), 0, default);
        var root = metadata.AddTypeReference(core, metadata.GetOrAddString("System"), metadata.GetOrAddString("Object"));
        metadata.AddTypeDefinition(0, default, metadata.GetOrAddString("<Module>"), default, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
        metadata.AddTypeDefinition(TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed, default, metadata.GetOrAddString("Case"), root,
            MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));

        static void Width(SignatureTypeEncoder type, int bits)
        {
            if (bits == 64)
            {
                type.Int64();
            }
            else
            {
                type.Int32();
            }
        }

        var signature = new BlobBuilder();
        new BlobEncoder(signature).MethodSignature().Parameters(parameters.Count, r => Width(r.Type(), returns), p =>
        {
            foreach (var parameter in parameters)
            {
                Width(p.AddParameter().Type(), parameter);
            }
        });
        var bodies = new BlobBuilder();
        var body = new MethodBodyStreamEncoder(bodies).AddMethodBody(il.Length, maxStack);
        new BlobWriter(body.Instructions).WriteBytes(il);
        metadata.AddMethodDefinition(MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodImplAttributes.NoInlining | (optimised ? MethodImplAttributes.AggressiveOptimization : MethodImplAttributes.NoOptimization),
            metadata.GetOrAddString("Run"), metadata.GetOrAddBlob(signature), body.Offset, MetadataTokens.ParameterHandle(1));

        var image = new BlobBuilder();
        new ManagedPEBuilder(new PEHeaderBuilder(imageCharacteristics: Characteristics.Dll | Characteristics.ExecutableImage), new MetadataRootBuilder(metadata), bodies).Serialize(image);
        return Assembly.Load(image.ToArray()).GetType("Case")!.GetMethod("Run")!;
    }
}
