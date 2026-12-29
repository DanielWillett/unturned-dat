using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Types;

namespace UnturnedDat.Data.Values;

/// <summary>
/// Object stack type for <see cref="DictionaryType{TKeyType,TValueType}"/> values.
/// </summary>
public sealed class ObjectStackDictionaryContext : ObjectStackContext
{
    /// <summary>
    /// The index of the key being parsed.
    /// </summary>
    public int Index { get; internal set; }

    /// <summary>
    /// The total number of keys being parsed.
    /// </summary>
    public int Count { get; }

    /// <summary>
    /// The type of value being parsed.
    /// </summary>
    public IDictionaryType Type { get; }

    /// <summary>
    /// The text in the current key being parsed.
    /// </summary>
    public string Key { get; internal set; }

    /// <summary>
    /// The type of result being represented by ths context.
    /// </summary>
    public DictionaryContextType DictionaryContext { get; }

    internal ObjectStackDictionaryContext(int index, string key, int count, IDictionaryType type, DictionaryContextType contextType) : base(PropertyResolutionContext.Modern)
    {
        Index = index;
        Key = key;
        Count = count;
        Type = type;
        DictionaryContext = contextType;
    }

    /// <summary>
    /// Defines the type of result represented by a dictionary context.
    /// </summary>
    public enum DictionaryContextType
    {
        /// <summary>
        /// The dictionary was given in the correct format.
        /// </summary>
        Dictionary,

        /// <summary>
        /// Using the default value for an excluded dictionary.
        /// </summary>
        DefaultValue
    }
}