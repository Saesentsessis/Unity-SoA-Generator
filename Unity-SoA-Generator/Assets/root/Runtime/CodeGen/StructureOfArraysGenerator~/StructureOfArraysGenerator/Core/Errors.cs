using Microsoft.CodeAnalysis;

namespace StructureOfArraysGenerator.Core;

/// <summary>
/// Compile errors for structs that can't have a container. All other structs still get theirs.
/// </summary>
internal static class Errors
{
    public static readonly DiagnosticDescriptor UnsupportedField = Create("SOA001", "Field can't be stored in a SoA container",
        "'{0}' can't be stored in a SoA container: {1}");

    public static readonly DiagnosticDescriptor GenericStruct = Create("SOA002", "Generic structs aren't supported",
        "'{0}' is generic or sits in a generic type, so it can't have a SoA container");

    public static readonly DiagnosticDescriptor SameContainerName = Create("SOA003", "Two structs ask for the same SoA container",
        "'{0}' and '{1}' both generate the container '{2}'. Give one of them another name with [GenerateSoA(StructName = \"...\")].");

    public static readonly DiagnosticDescriptor NameTaken = Create("SOA004", "The SoA container's name is taken",
        "'{0}' generates the container '{1}', but a type with that name exists. Choose another name with [GenerateSoA(StructName = \"...\")], or make the type a partial struct to extend the container.");

    public static readonly DiagnosticDescriptor MemberNameTaken = Create("SOA005", "A field's name collides with a member of the SoA container",
        "The container of '{0}' would have two members called '{1}'. Rename the field '{2}'.");

    public static readonly DiagnosticDescriptor InvalidName = Create("SOA006", "The SoA container's name isn't valid",
        "'{0}' is no valid name for the container of '{1}'");

    private static DiagnosticDescriptor Create(string id, string title, string message)
    {
        return new DiagnosticDescriptor(id, title, message, "SoAGenerator", DiagnosticSeverity.Error, isEnabledByDefault: true);
    }
}
