using System;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Values;

namespace UnturnedDat.Data.Types;

internal static class ValueTemplateGroupReferenceUtil
{
    public static bool TryGetVTGR<TValue>(DatProperty property, IType<TValue> type, [NotNullWhen(true)] out IDataRef<TValue>? dataRef)
        where TValue : IEquatable<TValue>
    {
        dataRef = null;

        JsonElement dataRoot = property.DataRoot;
        if (dataRoot.ValueKind != JsonValueKind.Object || !dataRoot.TryGetProperty("ValueTemplateGroupReference"u8, out JsonElement vtgr) || vtgr.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        return DataRefs.TryReadDataRef(vtgr.GetString()!, type, property, out dataRef);
    }

    public static bool TryApplyVTGR<TValue>(DatProperty property, IDataRef<TValue>? dataRef)
        where TValue : IEquatable<TValue>
    {
        if (dataRef is not DataRefProperty<IndicesProperty> indexReference)
        {
            return false;
        }

        ref readonly IndicesProperty options = ref indexReference.Property;

        return false;
    }
}