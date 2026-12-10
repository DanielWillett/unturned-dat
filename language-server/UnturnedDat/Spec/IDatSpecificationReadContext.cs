using Microsoft.Extensions.Logging;
using System;
using System.Text.Json;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Values;

namespace UnturnedDat.Data.Spec;

/// <summary>
/// Used to allow lookup of other types while reading type info from JSON.
/// </summary>
public interface IDatSpecificationReadContext
{
    /// <summary>
    /// Pre-read asset information from the Assets.json file.
    /// </summary>
    AssetInformation Information { get; }

    /// <summary>
    /// The database being read into. Note that only some information will be available at this time.
    /// </summary>
    IAssetSpecDatabase Database { get; }

    /// <summary>
    /// Service provider for all parsing services.
    /// </summary>
    IParsingServices ParsingServices { get; }

    /// <summary>
    /// Allows readers to create loggers to log non-critical errors.
    /// </summary>
    ILoggerFactory LoggerFactory { get; }

    /// <summary>
    /// Invoked when types are being finalized, allowing callers to add other types.
    /// </summary>
    event FinalizingTypesHandler? OnFinalizingTypes;

    /// <summary>
    /// Finds an already read file type or reads it from the current context.
    /// </summary>
    DatFileType? GetOrReadFileType(QualifiedType typeName);

    /// <summary>
    /// Finds an already read type or reads it from the <paramref name="owner"/>'s context.
    /// </summary>
    IType? GetOrReadType(IDatSpecificationObject owner, QualifiedType typeName);

    /// <summary>
    /// Reads a type from a JSON object or string.
    /// </summary>
    IType ReadType(in JsonElement root, DatProperty readObject, string context = "");

    /// <summary>
    /// Reads a property value from a JSON object or string.
    /// </summary>
    IValue ReadValue<TDataRefReadContext>(
        in JsonElement root,
        IPropertyType valueType,
        IDatSpecificationObject readObject,
        ref TDataRefReadContext dataRefContext,
        string context = "",
        ValueReadOptions options = ValueReadOptions.Default
    ) where TDataRefReadContext : IDataRefReadContext?;

    /// <summary>
    /// Reads a value from a JSON object or string.
    /// </summary>
    IValue<TValue> ReadValue<TValue, TDataRefReadContext>(
        in JsonElement root,
        IType<TValue> valueType,
        IDatSpecificationObject readObject,
        ref TDataRefReadContext dataRefContext,
        string context = "",
        ValueReadOptions options = ValueReadOptions.Default
    ) where TValue : IEquatable<TValue>
      where TDataRefReadContext : IDataRefReadContext?;

    /// <summary>
    /// Should be called on any properties that were read during the database initialization.
    /// </summary>
    void PrepareUnfinalizedProperty(DatProperty property);
}

public static class DatSpecificationReadContextExtensions
{
    extension(IDatSpecificationReadContext ctx)
    {
        public IValue ReadValue(
            in JsonElement root,
            IPropertyType valueType,
            IDatSpecificationObject readObject,
            string context = "",
            ValueReadOptions options = ValueReadOptions.Default
        )
        {
            DataRefs.NilDataRefContext c;
            return ctx.ReadValue(in root, valueType, readObject, ref c, context, options);
        }

        public IValue<TValue> ReadValue<TValue>(
            in JsonElement root,
            IType<TValue> valueType,
            IDatSpecificationObject readObject,
            string context = "",
            ValueReadOptions options = ValueReadOptions.Default
        ) where TValue : IEquatable<TValue>
        {
            DataRefs.NilDataRefContext c;
            return ctx.ReadValue(in root, valueType, readObject, ref c, context, options);
        }
    }
}