namespace Selvage.Fixtures;

/// <summary>The production code takes one <see cref="AssemblyImage"/> for everything. Most tests ask one question about bytes they have just compiled; these make the image for them.</summary>
public static class ImageOverloads
{
    extension(CilExtractor)
    {
        public static (CilExtraction? Extraction, string? Reason) Extract(byte[] bytes, int methodToken, string? beside = null)
        {
            using var image = new AssemblyImage(bytes);
            return CilExtractor.Extract(image, methodToken, beside);
        }
    }

    extension(ProgramExtractor)
    {
        public static ProgramExtraction Extract(byte[] bytes, int methodToken, IEnumerable<FieldName> named, IReadOnlyDictionary<string, ProgramKind>? foreign = null, bool loops = false, bool counts = false,
            Func<string, System.Numerics.BigInteger>? texts = null, bool throws = false, string? beside = null, bool floatingPoint = false)
        {
            using var image = new AssemblyImage(bytes);
            return ProgramExtractor.Extract(image, methodToken, named, foreign, loops, counts, texts, throws, beside, floatingPoint);
        }
    }

    extension(CodeConstants)
    {
        public static IReadOnlySet<long> Of(byte[] bytes, int methodToken)
        {
            using var image = new AssemblyImage(bytes);
            return CodeConstants.Of(image, methodToken, Selvage.Frontend.Ir.IrText.Written);
        }
    }

    extension(AssemblyInspector)
    {
        public static bool HasNativeCode(byte[] bytes)
        {
            using var image = new AssemblyImage(bytes);
            return AssemblyInspector.HasNativeCode(image);
        }

        public static string? StorageMismatch(byte[] bytes, IReadOnlyList<IrStorage> storage)
        {
            using var image = new AssemblyImage(bytes);
            return AssemblyInspector.StorageMismatch(image, storage);
        }
    }

    extension(ProofPlan)
    {
        public static ProofPlan For(IrRule bound, CodeRule? source, byte[] bytes, int methodToken, IReadOnlyDictionary<string, EnumFact> enums, string? beside, IReadOnlyList<CatalogExample>? examples = null)
        {
            using var image = new AssemblyImage(bytes);
            return ProofPlan.For(bound, source, image, methodToken, enums, beside, examples);
        }
    }

    extension(LoopPlaces)
    {
        public static (IReadOnlyList<LoopPlace>? Places, string? Problem) Find(string dll, ProgramMethod method, IReadOnlyList<IrLoop> loops, string subject)
        {
            using var image = AssemblyImage.Read(dll);
            return LoopPlaces.Find(image, dll, method, loops, subject);
        }
    }
}
