using ILCompiler;
using Internal.TypeSystem;

// .NET 10 Console.Title formats its result through Span<char>.ToString().
// Keep only the metadata needed for that virtual call when reflection is disabled.
internal sealed class SpanMetadataBlockingPolicy : FullyBlockedMetadataBlockingPolicy
{
    public override bool IsBlocked(MetadataType type) => !IsSpanType(type) && base.IsBlocked(type);

    public override bool IsBlocked(MethodDesc method) => !(IsSpanType(method.OwningType) && method.Name == "ToString") && base.IsBlocked(method);

    public override bool IsBlocked(FieldDesc field) => base.IsBlocked(field);

    private static bool IsSpanType(TypeDesc type) => type is MetadataType metadataType
        && metadataType.Namespace == "System"
        && metadataType.Name == "Span`1";
}
