using System;
using UnturnedDat.Data.Properties;

namespace UnturnedDat.Data.Values;

/// <summary>
/// Context frame within the current parsing context.
/// This could be an <see cref="ObjectStackObjectContext"/>, <see cref="ObjectStackListContext"/>, or <see cref="ObjectStackDictionaryContext"/>.
/// </summary>
/// <remarks>
/// Note: <see cref="IDisposable.Dispose"/> will be called on pop if implemented.
/// </remarks>
public closed class ObjectStackContext
{
    public PropertyResolutionContext Context { get; }
    public ObjectStackContext? Parent { get; internal set; }

    protected ObjectStackContext(PropertyResolutionContext context)
    {
        Context = context;
    }
}