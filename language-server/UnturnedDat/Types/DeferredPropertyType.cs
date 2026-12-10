using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Properties;

namespace UnturnedDat.Data.Types;

/// <summary>
/// Used to defer reading types that rely on other properties, such as <see cref="TypeSwitch"/>, until the second pass.
/// </summary>
internal sealed class DeferredPropertyType : IPropertyType
{
    internal JsonElement Root;

    public DeferredPropertyType(JsonElement root)
    {
        Root = root;
    }

    public PropertySearchTrimmingBehavior TrimmingBehavior => PropertySearchTrimmingBehavior.CreatesOtherPropertiesInLinkedFiles;
    public bool Equals(IPropertyType? other) => other is DeferredPropertyType;
    public override bool Equals(object? obj) => obj is DeferredPropertyType;
    public override int GetHashCode() => 1009533546;
    public bool TryGetConcreteType([NotNullWhen(true)] out IType? type)
    {
        type = null;
        return false;
    }
    public bool TryEvaluateType([NotNullWhen(true)] out IType? type, ref FileEvaluationContext ctx)
    {
        type = null;
        return false;
    }
}
