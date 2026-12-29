using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;

namespace UnturnedDat.Data.Files;

/// <summary>
/// Enumerates root level properties in a source file, including <c>Metadata</c> and <c>Asset</c> properties.
/// </summary>
public struct RootLevelPropertyEnumerator : IEnumerable<IPropertySourceNode>, IEnumerator<IPropertySourceNode>
{
    private readonly ISourceFile _sourceFile;
    private IDictionarySourceNode? _parentDict;
    private int _index;

    private int _state;

#nullable disable

    /// <inheritdoc />
    public IPropertySourceNode Current { get; private set; }

#nullable restore

    /// <summary>
    /// The current property's root position.
    /// </summary>
    public readonly RootDictionaryPosition RootPosition => _state switch
    {
        1 => RootDictionaryPosition.Metadata,
        2 => RootDictionaryPosition.Asset,
        _ => RootDictionaryPosition.Root
    };

    public RootLevelPropertyEnumerator(ISourceFile sourceFile)
    {
        _sourceFile = sourceFile;
    }

    /// <inheritdoc cref="IEnumerable{T}.GetEnumerator" />
    public readonly RootLevelPropertyEnumerator GetEnumerator() => this with { _state = 0 };

    /// <inheritdoc />
    [MemberNotNullWhen(true, nameof(Current))]
    public bool MoveNext()
    {
        if (_state == 0)
        {
            _index = -1;
            if (_sourceFile is IAssetSourceFile a)
            {
                _parentDict = a.GetMetadataDictionary();
                if (_parentDict != null)
                {
                    _state = 1;
                    goto main;
                }

                _parentDict = a.GetAssetDataDictionary();
                if (_parentDict != null)
                {
                    _state = 2;
                    goto main;
                }
            }

            _parentDict = _sourceFile;
            _state = 3;
        }
        else if (_state > 3)
        {
            return false;
        }

        main:
        ++_index;

        while (true)
        {
            ImmutableArray<ISourceNode> children = (_state == 3 ? _sourceFile : _parentDict)!.Children;
            if (_index >= children.Length)
            {
                switch (_state)
                {
                    case 1:
                        // was on Metadata, move on to Asset or root
                        IDictionarySourceNode? parentDict = ((IAssetSourceFile)_sourceFile).GetAssetDataDictionary();
                        if (parentDict != null)
                        {
                            _parentDict = parentDict;
                            _state = 2;
                        }
                        else
                        {
                            _state = 3;
                        }

                        _index = 0;
                        continue;

                    default:
                        _state = 4;
                        return false;
                }
            }

            if (children[_index] is IPropertySourceNode prop)
            {
                // skip Metadata if reading root instead of asset. ex.
                // == Asset.dat ==
                // Metadata
                // {
                //     Type XYZ
                //     GUID XYZ
                // }
                //
                // ID 3
                // Rarity Common

                if (_state != 3
                    || _parentDict == null
                    || prop.ValueKind != SourceValueType.Dictionary
                    || !prop.Key.Equals("Metadata")
                    || prop.Value != _parentDict)
                {
                    Current = prop;
                    return true;
                }
            }

            ++_index;
        }
    }

    /// <inheritdoc />
    public void Reset()
    {
        _state = 0;
    }
    
    /// <summary>
    /// Does nothing in this enumerator.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public readonly void Dispose() { }

    readonly object? IEnumerator.Current => Current;
    readonly IEnumerator<IPropertySourceNode> IEnumerable<IPropertySourceNode>.GetEnumerator() => GetEnumerator();
    readonly IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
