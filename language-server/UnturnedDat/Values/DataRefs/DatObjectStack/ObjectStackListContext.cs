using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Types;

namespace UnturnedDat.Data.Values;

/// <summary>
/// Object stack context for a <see cref="ListType{TCountType,TElementType}"/>.
/// </summary>
public sealed class ObjectStackListContext : ObjectStackContext
{
    /// <summary>
    /// The element index being parsed.
    /// </summary>
    public int Index { get; internal set; }

    /// <summary>
    /// The total number of elements to parse.
    /// </summary>
    public int Count { get; }
    
    /// <summary>
    /// The type of result being represented by ths context.
    /// </summary>
    public ListContextType ListContext { get; set; }
    
    /// <summary>
    /// The type of result being represented by ths context.
    /// </summary>
    public IListType Type { get; set; }

    internal ObjectStackListContext(PropertyResolutionContext context, int index, int count, IListType type, ListContextType listContext) : base(context)
    {
        ListContext = listContext;
        Index = index;
        Count = count;
        Type = type;
    }

    /// <summary>
    /// Defines the type of result represented by a list context.
    /// </summary>
    public enum ListContextType
    {
        /// <summary>
        /// The list was given in the correct format.
        /// </summary>
        List,

        /// <summary>
        /// A single value was given instead of a full list.
        /// </summary>
        SingleValue,
        
        /// <summary>
        /// Using the default value for an excluded list.
        /// </summary>
        DefaultValue
    }
}