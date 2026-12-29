using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Project.Semantics;

namespace UnturnedDat.Data.CodeFixes;

/// <summary>
/// Provides thread-safe storage of all code fixes.
/// </summary>
public sealed class GlobalCodeFixes
{
    private IReadOnlyList<ICodeFix> _allList;

    /// <summary>
    /// All registered code fixes.
    /// </summary>
    public IReadOnlyList<ICodeFix> All => _allList;

    public GlobalCodeFixes(
        ISemanticModelProvider modelProvider,
        IParsingServices parsingServices)
    {
        ICodeFix[] array =
        [
            new BlueprintUseThisKeyword(modelProvider, parsingServices),
            new GenerateNewGuid(modelProvider, parsingServices),
            new UnknownProperty(modelProvider, parsingServices)
        ];

        _allList = new ReadOnlyCollection<ICodeFix>(array);
    }

    /// <summary>
    /// Add a single <see cref="ICodeFix"/> implementation to the global code fix list.
    /// </summary>
    public void AddCodeFix(ICodeFix codeFix)
    {
        if (codeFix == null)
            throw new ArgumentNullException(nameof(codeFix));

        IReadOnlyList<ICodeFix> oldList, newList;
        do
        {
            oldList = _allList;
            ICodeFix[] a = new ICodeFix[oldList.Count + 1];
            for (int i = 0; i < oldList.Count; ++i)
                a[i] = oldList[i];
            a[^1] = codeFix;
            newList = new ReadOnlyCollection<ICodeFix>(a);
        }
        while (Interlocked.CompareExchange(ref _allList, newList, oldList) != oldList);
    }

    /// <summary>
    /// Add one or more <see cref="ICodeFix"/> implementations to the global code fix list.
    /// </summary>
    public void AddCodeFixes(params ICodeFix[] codeFixes)
    {
        if (codeFixes is not { Length: > 0 })
            return;
        
        IReadOnlyList<ICodeFix> oldList, newList;
        do
        {
            oldList = _allList;
            ICodeFix[] a = new ICodeFix[oldList.Count + codeFixes.Length];
            for (int i = 0; i < oldList.Count; ++i)
                a[i] = oldList[i];
            Array.Copy(codeFixes, 0, a, oldList.Count, codeFixes.Length);
            newList = new ReadOnlyCollection<ICodeFix>(a);
        }
        while (Interlocked.CompareExchange(ref _allList, newList, oldList) != oldList);
    }

    /// <summary>
    /// Remove a single <see cref="ICodeFix"/> implementation from the global code fix list.
    /// </summary>
    public bool RemoveCodeFix(ICodeFix codeFix)
    {
        if (codeFix == null)
            throw new ArgumentNullException(nameof(codeFix));

        IReadOnlyList<ICodeFix> oldList, newList;
        do
        {
            oldList = _allList;
            ICodeFix[] a = new ICodeFix[oldList.Count - 1];
            int index = 0;
            for (int i = 0; i < oldList.Count; ++i)
            {
                if (oldList[i] == codeFix)
                    continue;

                if (index >= a.Length)
                    return false;

                a[index] = oldList[i];
                ++index;
            }

            Array.Resize(ref a, index);

            newList = new ReadOnlyCollection<ICodeFix>(a);
        }
        while (Interlocked.CompareExchange(ref _allList, newList, oldList) != oldList);
        return true;
    }

    /// <summary>
    /// Remove one or more <see cref="ICodeFix"/> implementations from the global code fix list.
    /// </summary>
    /// <returns>Whether or not all could be removed. If any code fix isn't found none will be removed.</returns>
    public bool RemoveCodeFixes(params ICodeFix[] codeFixes)
    {
        if (codeFixes is not { Length: > 0 })
            return true;

        IReadOnlyList<ICodeFix> oldList, newList;
        do
        {
            oldList = _allList;
            ICodeFix[] a = new ICodeFix[oldList.Count - codeFixes.Length];
            int index = 0;
            for (int i = 0; i < oldList.Count; ++i)
            {
                if (Array.IndexOf(codeFixes, oldList[i]) >= 0)
                    continue;

                if (index >= a.Length)
                    return false;

                a[index] = oldList[i];
                ++index;
            }

            Array.Resize(ref a, index);

            newList = new ReadOnlyCollection<ICodeFix>(a);
        }
        while (Interlocked.CompareExchange(ref _allList, newList, oldList) != oldList);
        return true;
    }
}