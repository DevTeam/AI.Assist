using Microsoft.CodeAnalysis;

namespace AI.Assist.Core;

/// <summary>The single display shape of a signature: qualified, with modifiers, types and parameters.</summary>
public static class SymbolFormat
{
    public static readonly SymbolDisplayFormat Signature = new(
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
            | SymbolDisplayParameterOptions.IncludeName
            | SymbolDisplayParameterOptions.IncludeDefaultValue,
        delegateStyle: SymbolDisplayDelegateStyle.NameAndSignature,
        propertyStyle: SymbolDisplayPropertyStyle.ShowReadWriteDescriptor,
        kindOptions: SymbolDisplayKindOptions.IncludeMemberKeyword | SymbolDisplayKindOptions.IncludeTypeKeyword,
        miscellaneousOptions:
            SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers
            | SymbolDisplayMiscellaneousOptions.UseSpecialTypes);

    public static string KindOf(ISymbol symbol)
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
}
