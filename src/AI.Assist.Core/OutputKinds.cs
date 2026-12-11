namespace AI.Assist.Core;

/// <summary>What kind of assembly a project produces. It decides how the compiler reads top-level statements.</summary>
public sealed class OutputKinds : IOutputKinds
{
    public Microsoft.CodeAnalysis.OutputKind Parse(string? outputType)
    {
        if (string.IsNullOrWhiteSpace(outputType))
        {
            return Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary;
        }

        switch (outputType!.Trim().ToLowerInvariant())
        {
            case "exe":
                return Microsoft.CodeAnalysis.OutputKind.ConsoleApplication;
            case "winexe":
                return Microsoft.CodeAnalysis.OutputKind.WindowsApplication;
            case "module":
                return Microsoft.CodeAnalysis.OutputKind.NetModule;
            default:
                return Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary;
        }
    }
}
