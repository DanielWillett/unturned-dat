using System.Diagnostics.CodeAnalysis;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Project;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Spec;

namespace UnturnedDat.Data.Values;

/// <summary>
/// A data-ref root referencing another property.
/// </summary>
public sealed class PropertyDataRef : RootDataRef<PropertyDataRef>
{
    private readonly PropertyReference _propReference;
    private IPropertyReferenceValue? _value;

    /// <summary>
    /// The <see cref="Properties.PropertyReference"/> value describing the referencing property.
    /// </summary>
    public ref readonly PropertyReference PropertyReference => ref _propReference;

    /// <inheritdoc />
    [field: MaybeNull]
    public override string PropertyName => field ??= _propReference.ToString();

    public DatProperty Owner { get; }

    internal PropertyDataRef(PropertyReference propRef, DatProperty owner)
    {
        Owner = owner;
        _propReference = propRef;
    }

    [MemberNotNull(nameof(_value))]
    private void EnsureValueExists(IParsingServices services)
    {
        _value ??= _propReference.CreateValue(Owner, services);
    }

    /// <inheritdoc />
    public override bool VisitValueUnsafe<TVisitor>(ref TVisitor visitor, ref FileEvaluationContext ctx)
    {
        EnsureValueExists(ctx.Services);
        return _value.VisitValueUnsafe(ref visitor, ref ctx);
    }

    protected override bool Equals(PropertyDataRef other)
    {
        return _propReference.Equals(other._propReference);
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        return ~_propReference.GetHashCode();
    }

    protected override bool AcceptProperty(in IncludedProperty property, ref FileEvaluationContext ctx, out bool value, out bool isInconclusive)
    {
        EnsureValueExists(ctx.Services);
        if (_value is ICrossedPropertyReference cr)
        {
            if (!cr.TryResolveReference(ref ctx, out FileEvaluationContext crContext, out DatProperty? crProperty))
            {
                value = false;
                isInconclusive = false;
                return false;
            }

            try
            {
                value = crProperty.IsIncluded(property.RequireValue, ref crContext, out isInconclusive);
            }
            finally
            {
                cr.DisposeContext(ref crContext);
            }
        }
        else if (!PropertyReference.TryFindPropertyOwnerFromContext(Owner, out ObjectStackObjectContext? objectContext))
        {
            value = false;
            isInconclusive = false;
            return false;
        }
        else if (objectContext != null)
        {
            value = objectContext.EvaluateIsIncluded(_value.Property, in property, out isInconclusive);
        }
        else
        {
            // root property
            value = _value.Property.IsIncluded(property.RequireValue, ref ctx, out isInconclusive);
        }

        return true;
    }

    protected override bool AcceptProperty(in ExcludedProperty property, ref FileEvaluationContext ctx, out bool value, out bool isInconclusive)
    {
        EnsureValueExists(ctx.Services);
        if (_value is ICrossedPropertyReference cr)
        {
            if (!cr.TryResolveReference(ref ctx, out FileEvaluationContext crContext, out DatProperty? prop))
            {
                value = false;
                isInconclusive = false;
                return false;
            }

            try
            {
                value = prop.IsExcluded(ref crContext, out isInconclusive);
            }
            finally
            {
                cr.DisposeContext(ref crContext);
            }
        }
        else if (!PropertyReference.TryFindPropertyOwnerFromContext(Owner, out ObjectStackObjectContext? objectContext))
        {
            value = false;
            isInconclusive = false;
            return false;
        }
        else if (objectContext != null)
        {
            value = objectContext.EvaluateIsExcluded(_value.Property, in property, out isInconclusive);
        }
        else
        {
            // root property
            value = _value.Property.IsExcluded(ref ctx, out isInconclusive);
        }

        return true;
    }

    /// <inheritdoc />
    protected override bool AcceptProperty(in KeyProperty property, ref FileEvaluationContext ctx, [NotNullWhen(true)] out string? value, out bool isInconclusive)
    {
        EnsureValueExists(ctx.Services);
        string? k;
        if (_value is ICrossedPropertyReference cr)
        {
            if (!cr.TryResolveReference(ref ctx, out FileEvaluationContext crContext, out DatProperty? prop))
            {
                value = null;
                isInconclusive = false;
                return false;
            }

            try
            {
                k = GetPropertyKey(prop, ref crContext, out isInconclusive);
            }
            finally
            {
                cr.DisposeContext(ref crContext);
            }
        }
        else if (!PropertyReference.TryFindPropertyOwnerFromContext(Owner, out ObjectStackObjectContext? objectContext))
        {
            value = null;
            isInconclusive = false;
            return false;
        }
        else if (objectContext != null)
        {
            k = objectContext.EvaluateKey(_value.Property, in property, out isInconclusive);
        }
        else
        {
            // root property
            k = GetPropertyKey(_value.Property, ref ctx, out isInconclusive);
        }

        value = k;
        return k != null;
    }

    internal static string GetPropertyKey(DatProperty property, ref FileEvaluationContext ctx, out bool isInconclusive)
    {
        if (property is DatBundleAsset bundleAsset)
        {
            IBundleProxy bundleProxy = ctx.File.WorkspaceFile.Bundle;
            UnityObject? obj = bundleProxy.GetCorrespondingAsset(bundleAsset, ref ctx, out isInconclusive);
            if (obj == null)
                return bundleAsset.Key;

            return obj.Name;
        }

        isInconclusive = false;
        return !ctx.File.TryGetProperty(property, ref ctx, out IPropertySourceNode? propertyNode)
            ? property.Key
            : propertyNode.Key;
    }

    protected override bool AcceptProperty<TVisitor>(in IndicesProperty property, ref FileEvaluationContext ctx, ref TVisitor visitor)
    {
        if (_propReference.IsCrossReference)
        {
            // not supported except for ValueTemplateGroupReference.
            return false;
        }

        EnsureValueExists(ctx.Services);
        if (!PropertyReference.TryFindPropertyOwnerFromContext(Owner, out ObjectStackObjectContext? objectContext))
        {
            return false;
        }

        return objectContext != null && IndicesProperty.TryGetCurrentIndices(Owner, in property, ref visitor);
    }

    protected override bool AcceptProperty(in ValueTypeProperty property, ref FileEvaluationContext ctx, [NotNullWhen(true)] out string? value)
    {
        EnsureValueExists(ctx.Services);
        SourceValueType k;
        if (_value is ICrossedPropertyReference cr)
        {
            if (!cr.TryResolveReference(ref ctx, out FileEvaluationContext crContext, out DatProperty? prop))
            {
                value = null;
                return false;
            }

            try
            {
                k = prop.GetValueType(ref crContext);
            }
            finally
            {
                cr.DisposeContext(ref crContext);
            }
        }
        else if (!PropertyReference.TryFindPropertyOwnerFromContext(Owner, out ObjectStackObjectContext? objectContext))
        {
            value = null;
            return false;
        }
        else if (objectContext != null)
        {
            if (!objectContext.TryEvaluateValueType(_value.Property, in property, out k))
            {
                value = null;
                return false;
            }
        }
        else
        {
            // root property
            k = _value.Property.GetValueType(ref ctx);
        }

        value = ValueTypeProperty.GetTypeName(k);
        return true;
    }

    protected override bool AcceptProperty(in CountProperty property, ref FileEvaluationContext ctx, out int value)
    {
        if (CountProperty.TryGetCurrentCount(Owner, in property, out value, ref ctx))
        {
            return true;
        }

        value = 0;
        return false;
    }

    protected override bool AcceptProperty<TVisitor>(in ComponentProperty property, ref FileEvaluationContext ctx, ref TVisitor visitor)
    {
        if (_propReference.IsCrossReference)
        {
            // not supported.
            return false;
        }

        EnsureValueExists(ctx.Services);
        if (_value.Property is not DatBundleAsset bundleAsset)
        {
            return false;
        }

        return property.GetValue(bundleAsset, ref ctx, ref visitor);
    }
}