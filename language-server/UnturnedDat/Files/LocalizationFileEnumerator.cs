using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Utility;

namespace UnturnedDat.Data.Files;

/// <summary>
/// Loops through all localization files for an asset file.
/// </summary>
public struct LocalizationFileEnumerator : IEnumerator<string>
{
    private readonly string _assetFilePath;
    private readonly string[] _files;

    private int _fileIndex;
    private string? _currentFile;

#nullable disable
    public string Current => _currentFile;
#nullable restore

    public int FileCount { get; }

    public LocalizationFileEnumerator(IAssetSpecDatabase database, string assetFilePath, QualifiedType actualType)
    {
        _assetFilePath = assetFilePath;

        if (database.FileTypes.TryGetValue(actualType, out DatFileType? specType) && !specType.HasLocalizationProperties)
        {
            _files = Array.Empty<string>();
            return;
        }

        string? dirName = Path.GetDirectoryName(assetFilePath);
        if (!string.IsNullOrEmpty(dirName))
        {
            try
            {
                string[] files = Directory.GetFiles(dirName, "*.dat", SearchOption.TopDirectoryOnly);

                if (OSPathHelper.IsExtension(assetFilePath, ".dat"))
                {
                    int sub = 0;
                    for (int i = 0; i < files.Length; ++i)
                    {
                        if (!OSPathHelper.PathsEqual(files[i], assetFilePath))
                            continue;

                        sub = 1;
                        break;
                    }

                    FileCount = files.Length - sub;
                }
                else
                {
                    FileCount = files.Length;
                }

                _files = files;
                return;
            }
            catch (SystemException) { }
        }

        _files = Array.Empty<string>();
    }

    public bool MoveNext()
    {
        while (true)
        {
            if (_files.Length <= _fileIndex)
            {
                _currentFile = null;
                return false;
            }

            string localFile = _files[_fileIndex];
            ++_fileIndex;

            if (OSPathHelper.PathsEqual(localFile, _assetFilePath))
                continue;

            ReadOnlySpan<char> langName = OSPathHelper.GetFileNameWithoutExtension(localFile.AsSpan());
            if (langName.IsWhiteSpace() || !char.IsUpper(langName[0]))
                continue;

            _currentFile = localFile;
            return true;
        }
    }

    public void Dispose() { }
    
    object? IEnumerator.Current => Current;
    void IEnumerator.Reset() => throw new NotSupportedException();
}