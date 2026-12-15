using UnturnedDat.Data.Properties;

namespace UnturnedDat.Data;

/// <summary>
/// Specifies a filter on which aliases can be used with each legacy expansion type.
/// </summary>
public enum LegacyExpansionFilter
{
    /// <summary>
    /// Can be used with either format.
    /// </summary>
    Either = 3,

    /// <summary>
    /// Can only be used with the legacy format.
    /// </summary>
    Legacy = 1,

    /// <summary>
    /// Can only be used with the modern format.
    /// </summary>
    Modern = 2
}

public static class LegacyExpansionFilterExtensions
{
    extension(LegacyExpansionFilter filter)
    {
        public PropertyResolutionContext ToResolutionContext()
        {
            return filter switch
            {
                LegacyExpansionFilter.Legacy => PropertyResolutionContext.Legacy,
                LegacyExpansionFilter.Modern => PropertyResolutionContext.Modern,
                _ => PropertyResolutionContext.Unknown
            };
        }
    }
}