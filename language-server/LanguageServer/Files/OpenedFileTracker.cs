using Microsoft.Extensions.Logging;
using OmniSharp.Extensions.LanguageServer.Protocol;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Project;

namespace UnturnedDat.LanguageServer.Files;

internal class OpenedFileTracker : IDisposable
{
    private readonly ILogger<OpenedFileTracker> _logger;
    private readonly Lazy<IParsingServices> _parsingServices;
    private readonly Lock _lock = new Lock();
    private readonly Dictionary<DocumentUri, OpenedFile> _files = new Dictionary<DocumentUri, OpenedFile>(16);

    public OpenedFileTracker(ILogger<OpenedFileTracker> logger, Lazy<IParsingServices> parsingServices)
    {
        _logger = logger;
        _parsingServices = parsingServices;
    }

    public OpenedFile CreateFile(DocumentUri uri, ReadOnlySpan<char> text)
    {
        return new OpenedFile(uri, text, _logger, _parsingServices.Value, useVirtualFiles: true);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            foreach (OpenedFile file in _files.Values)
            {
                file.Dispose();
            }
        }
    }

    public bool TryGetFile(string fileName, [NotNullWhen(true)] out OpenedFile? file)
    {
        return TryGetFile(DocumentUri.File(fileName), out file);
    }

    public bool TryGetFile(DocumentUri fileName, [NotNullWhen(true)] out OpenedFile? file)
    {
        lock (_lock)
        {
            return _files.TryGetValue(fileName, out file);
        }
    }

    public bool TryRemoveFile(string fileName, [NotNullWhen(true)] out OpenedFile? file)
    {
        return TryRemoveFile(DocumentUri.File(fileName), out file);
    }

    public bool TryRemoveFile(DocumentUri fileName, [NotNullWhen(true)] out OpenedFile? file)
    {
        lock (_lock)
        {
            if (!_files.Remove(fileName, out file))
                return false;

            file.Dispose();
            return true;
        }
    }

    public int ForEachOpenFile<TState>(ref TState state, ForEachFileWhileHandle<TState> action)
    {
        int ct = 0;
        lock (_lock)
        {
            foreach (OpenedFile file in _files.Values)
            {
                ++ct;
                if (!action(file, ref state))
                    break;
            }
        }

        return ct;
    }

    public OpenedFile GetOrAddFile(DocumentUri uri, int? version, string text, out bool wasAdded)
    {
        lock (_lock)
        {
            if (_files.TryGetValue(uri, out OpenedFile? file))
            {
                file.SetFullText(text);
                file.Version = version;
                wasAdded = false;
            }
            else
            {
                file = CreateFile(uri, text);
                file.Version = version;
                wasAdded = true;
                _files.Add(uri, file);
            }

            return file;
        }
    }
}