using Microsoft.CodeAnalysis;

namespace Net.Code.ADONet.Tool.Commands;

/// <summary>The types a generated mapper reads and a parameter can have, by their name in C#.</summary>
internal static class ClrTypes
{
    private static readonly Dictionary<string, Type> Types = new[]
    {
        typeof(bool), typeof(byte), typeof(char), typeof(short), typeof(int), typeof(long), typeof(float), typeof(double), typeof(decimal),
        typeof(string), typeof(byte[]), typeof(Guid), typeof(DateTime), typeof(DateTimeOffset), typeof(DateOnly), typeof(TimeOnly), typeof(TimeSpan),
    }.ToDictionary(MappingValidation.DisplayName);

    /// <summary>The type with this C# name, such as <c>int</c> or <c>DateOnly</c>; null for another name.</summary>
    public static Type? Find(string? name) => name is null ? null : Types.GetValueOrDefault(name);

    /// <summary>The C# name of the type, without <c>?</c>.</summary>
    public static string Name(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments: [var underlying] }) type = underlying;
        return type.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
    }

    /// <summary>The type of a mapped property. Every enum reads the same columns, so one stands for all of them.</summary>
    public static Type? OfProperty(ITypeSymbol type) => EnumOf(type) is null ? Find(Name(type)) : typeof(DayOfWeek);

    /// <summary>The C# name of the type of a parameter's value; for an enum, of the number that is sent. Null when it says nothing.</summary>
    public static string? OfParameter(ITypeSymbol? type)
    {
        if (type is null) return null;
        var name = Name(EnumOf(type)?.EnumUnderlyingType ?? type);
        return Types.ContainsKey(name) ? name : null;
    }

    private static INamedTypeSymbol? EnumOf(ITypeSymbol type) => type switch
    {
        INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments: [var underlying] } => EnumOf(underlying),
        INamedTypeSymbol { TypeKind: TypeKind.Enum } e => e,
        _ => null,
    };
}
