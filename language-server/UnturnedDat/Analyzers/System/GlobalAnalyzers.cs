using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using UnturnedDat.Data.Parsing;

namespace UnturnedDat.Data.Analyzers;

/// <summary>
/// Provides thread-safe storage of all analyzers.
/// </summary>
public sealed class GlobalAnalyzers
{
    private IReadOnlyList<ISemanticAnalyzer> _allList;

    /// <summary>
    /// All registered analyzers.
    /// </summary>
    public IReadOnlyList<ISemanticAnalyzer> All => _allList;

    // ReSharper disable once UnusedParameter.Local
    public GlobalAnalyzers(IParsingServices parsingServices)
    {
        ISemanticAnalyzer[] array =
        [
            new UnknownProperty()
        ];

        _allList = new ReadOnlyCollection<ISemanticAnalyzer>(array);
    }

    /// <summary>
    /// Add a single <see cref="ISemanticAnalyzer"/> implementation to the global analyzer list.
    /// </summary>
    public void AddAnalyzer(ISemanticAnalyzer analyzer)
    {
        if (analyzer == null)
            throw new ArgumentNullException(nameof(analyzer));

        IReadOnlyList<ISemanticAnalyzer> oldList, newList;
        do
        {
            oldList = _allList;
            ISemanticAnalyzer[] a = new ISemanticAnalyzer[oldList.Count + 1];
            for (int i = 0; i < oldList.Count; ++i)
                a[i] = oldList[i];
            a[^1] = analyzer;
            newList = new ReadOnlyCollection<ISemanticAnalyzer>(a);
        }
        while (Interlocked.CompareExchange(ref _allList, newList, oldList) != oldList);
    }

    /// <summary>
    /// Add one or more <see cref="ISemanticAnalyzer"/> implementations to the global analyzer list.
    /// </summary>
    public void AddAnalyzers(params ISemanticAnalyzer[] analyzers)
    {
        if (analyzers is not { Length: > 0 })
            return;
        
        IReadOnlyList<ISemanticAnalyzer> oldList, newList;
        do
        {
            oldList = _allList;
            ISemanticAnalyzer[] a = new ISemanticAnalyzer[oldList.Count + analyzers.Length];
            for (int i = 0; i < oldList.Count; ++i)
                a[i] = oldList[i];
            Array.Copy(analyzers, 0, a, oldList.Count, analyzers.Length);
            newList = new ReadOnlyCollection<ISemanticAnalyzer>(a);
        }
        while (Interlocked.CompareExchange(ref _allList, newList, oldList) != oldList);
    }

    /// <summary>
    /// Remove a single <see cref="ISemanticAnalyzer"/> implementation from the global analyzer list.
    /// </summary>
    public bool RemoveAnalyzer(ISemanticAnalyzer analyzer)
    {
        if (analyzer == null)
            throw new ArgumentNullException(nameof(analyzer));

        IReadOnlyList<ISemanticAnalyzer> oldList, newList;
        do
        {
            oldList = _allList;
            ISemanticAnalyzer[] a = new ISemanticAnalyzer[oldList.Count - 1];
            int index = 0;
            for (int i = 0; i < oldList.Count; ++i)
            {
                if (oldList[i] == analyzer)
                    continue;

                if (index >= a.Length)
                    return false;

                a[index] = oldList[i];
                ++index;
            }

            Array.Resize(ref a, index);

            newList = new ReadOnlyCollection<ISemanticAnalyzer>(a);
        }
        while (Interlocked.CompareExchange(ref _allList, newList, oldList) != oldList);
        return true;
    }

    /// <summary>
    /// Remove one or more <see cref="ISemanticAnalyzer"/> implementations from the global analyzer list.
    /// </summary>
    /// <returns>Whether or not all could be removed. If any analyzer isn't found none will be removed.</returns>
    public bool RemoveAnalyzers(params ISemanticAnalyzer[] analyzers)
    {
        if (analyzers is not { Length: > 0 })
            return true;

        IReadOnlyList<ISemanticAnalyzer> oldList, newList;
        do
        {
            oldList = _allList;
            ISemanticAnalyzer[] a = new ISemanticAnalyzer[oldList.Count - analyzers.Length];
            int index = 0;
            for (int i = 0; i < oldList.Count; ++i)
            {
                if (Array.IndexOf(analyzers, oldList[i]) >= 0)
                    continue;

                if (index >= a.Length)
                    return false;

                a[index] = oldList[i];
                ++index;
            }

            Array.Resize(ref a, index);

            newList = new ReadOnlyCollection<ISemanticAnalyzer>(a);
        }
        while (Interlocked.CompareExchange(ref _allList, newList, oldList) != oldList);
        return true;
    }
}