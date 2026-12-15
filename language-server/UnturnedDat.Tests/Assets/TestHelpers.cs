using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Text;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Spec;

namespace UnturnedDat.Tests.Assets;

internal static class TestHelpers
{
    internal static IDisposable AddRootPropertyForTest(DatTypeWithProperties type, DatProperty testProperty)
    {
        return AddRootPropertyForTest(type, testProperty.Context, testProperty);
    }
    internal static IDisposable AddRootPropertyForTest(DatTypeWithProperties type, SpecPropertyContext context, DatProperty testProperty)
    {
        ImmutableArray<DatProperty> oldArray = type.GetPropertyArray(context);
        ImmutableArray<DatProperty>.Builder bldr = ImmutableArray.CreateBuilder<DatProperty>(oldArray.Length + 1);
        bldr.AddRange(oldArray);
        bldr.Add(testProperty);
        switch (context)
        {
            case SpecPropertyContext.Property:
            case SpecPropertyContext.CrossReferenceProperty:
                type.Properties = bldr.ToImmutable();
                break;
            case SpecPropertyContext.Localization:
            case SpecPropertyContext.CrossReferenceLocalization:
                switch (type)
                {
                    case DatAssetFileType af:
                        af.LocalizationProperties = bldr.ToImmutable();
                        break;
                    case DatCustomAssetType at:
                        at.LocalizationProperties = bldr.ToImmutable();
                        break;
                }
                break;
        }

        return new UndoAddProperty(oldArray, type, context);
    }

    private class UndoAddProperty : IDisposable
    {
        private readonly ImmutableArray<DatProperty> _oldArray;
        private readonly DatTypeWithProperties _type;
        private readonly SpecPropertyContext _context;

        public UndoAddProperty(ImmutableArray<DatProperty> oldArray, DatTypeWithProperties type, SpecPropertyContext context)
        {
            _oldArray = oldArray;
            _type = type;
            _context = context;
        }

        public void Dispose()
        {
            switch (_context)
            {
                case SpecPropertyContext.Property:
                case SpecPropertyContext.CrossReferenceProperty:
                    _type.Properties = _oldArray;
                    break;
                case SpecPropertyContext.Localization:
                case SpecPropertyContext.CrossReferenceLocalization:
                    switch (_type)
                    {
                        case DatAssetFileType af:
                            af.LocalizationProperties = _oldArray;
                            break;
                        case DatCustomAssetType at:
                            at.LocalizationProperties = _oldArray;
                            break;
                    }
                    break;
            }
        }
    }
}
