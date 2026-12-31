using Microsoft.VisualStudio.Extensibility;

namespace Selvage.VisualStudio;

[VisualStudioContribution]
internal sealed class SelvageExtension : Extension
{
    public override ExtensionConfiguration ExtensionConfiguration => new()
    {
        Metadata = new(
            id: "Selvage.VisualStudio.7c1c1a52-5b5f-4a52-9d11-2f3f2f6f0c11",
            version: ExtensionAssemblyVersion,
            publisherName: "simon-ai-labs",
            displayName: "Selvage",
            description: "Shows while you type whether your C# methods keep the rules written on them. Only a build confirms a proof."),
    };
}
