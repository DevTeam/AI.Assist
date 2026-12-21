using System.Text;
using Microsoft.CodeAnalysis;

namespace AI.Assist.Core;

/// <summary>
/// The single display shape of a signature: qualified, with modifiers, types and parameters. Default
/// values are left out on purpose: the display format would print the literal of a parameter, and
/// the map is an index of declarations, never a copy of the code.
/// </summary>
public sealed class SymbolFormat : ISymbolFormat
{
    public SymbolDisplayFormat Signature { get; } = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        memberOptions:
            SymbolDisplayMemberOptions.IncludeAccessibility
            | SymbolDisplayMemberOptions.IncludeModifiers
            | SymbolDisplayMemberOptions.IncludeType
            | SymbolDisplayMemberOptions.IncludeParameters
            | SymbolDisplayMemberOptions.IncludeExplicitInterface,
        parameterOptions:
            SymbolDisplayParameterOptions.IncludeExtensionThis
            | SymbolDisplayParameterOptions.IncludeType
            | SymbolDisplayParameterOptions.IncludeParamsRefOut
            | SymbolDisplayParameterOptions.IncludeName,
        delegateStyle: SymbolDisplayDelegateStyle.NameAndSignature,
        propertyStyle: SymbolDisplayPropertyStyle.ShowReadWriteDescriptor,
        kindOptions: SymbolDisplayKindOptions.IncludeMemberKeyword | SymbolDisplayKindOptions.IncludeTypeKeyword,
        miscellaneousOptions:
            SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers
            | SymbolDisplayMiscellaneousOptions.UseSpecialTypes);

    public string KindOf(ISymbol symbol)
    {
        switch (symbol)
        {
            case INamedTypeSymbol named:
                switch (named.TypeKind)
                {
                    case TypeKind.Class:
                        return named.IsRecord ? "record" : "class";
                    case TypeKind.Struct:
                        return named.IsRecord ? "record struct" : "struct";
                    case TypeKind.Interface:
                        return "interface";
                    case TypeKind.Enum:
                        return "enum";
                    case TypeKind.Delegate:
                        return "delegate";
                    default:
                        return named.TypeKind.ToString().ToLowerInvariant();
                }

            case IMethodSymbol method:
                switch (method.MethodKind)
                {
                    case MethodKind.Constructor:
                        return "constructor";
                    case MethodKind.StaticConstructor:
                        return "static constructor";
                    case MethodKind.UserDefinedOperator:
                    case MethodKind.Conversion:
                        return "operator";
                    case MethodKind.Destructor:
                        return "destructor";
                    default:
                        return method.IsExtensionMethod ? "extension method" : "method";
                }

            case IPropertySymbol:
                return "property";
            case IFieldSymbol field:
                return field.IsConst ? "const" : "field";
            case IEventSymbol:
                return "event";
            case IParameterSymbol:
                return "parameter";
            default:
                return symbol.Kind.ToString().ToLowerInvariant();
        }
    }

    public string Compact(ISymbol symbol)
    {
        var text = symbol.ToDisplayString(Signature);
        var builder = new StringBuilder(text.Length);
        var space = false;
        foreach (var symbolChar in text)
        {
            if (char.IsWhiteSpace(symbolChar))
            {
                space = true;
                continue;
            }

            if (space && builder.Length > 0)
            {
                builder.Append(' ');
            }

            space = false;
            builder.Append(symbolChar);
        }

        return builder.ToString();
    }

    public string AccessibilityOf(Accessibility accessibility)
    {
        switch (accessibility)
        {
            case Accessibility.Public:
                return "public";
            case Accessibility.Internal:
                return "internal";
            case Accessibility.Protected:
                return "protected";
            case Accessibility.ProtectedOrInternal:
                return "protected internal";
            case Accessibility.ProtectedAndInternal:
                return "private protected";
            case Accessibility.Private:
                return "private";
            default:
                return "public";
        }
    }

    public string NamespaceOf(ISymbol symbol)
    {
        var container = symbol.ContainingNamespace;
        if (container == null || container.IsGlobalNamespace)
        {
            return string.Empty;
        }

        return container.ToDisplayString();
    }
}
