using Microsoft.Extensions.Logging;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using UnturnedDat.Data.Analyzers;
using UnturnedDat.Data.Diagnostics;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Project;
using UnturnedDat.Data.Project.Semantics;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Utility;
using UnturnedDat.LanguageServer.Files;

namespace UnturnedDat.LanguageServer.Diagnostics;

internal class FileDiagnostics : IWorkspaceFile, IDiagnosticSink
{
    private readonly DiagnosticsManager _manager;
    private readonly IParsingServices _services;

    public string FilePath { get; private set; }
    public DocumentUri Uri { get; private set; }

    public OpenedFile? OpenedFile => _openedFile;

    public int? LatestReclaculateVersion { get; internal set; }

    private readonly List<Diagnostic> _diagnostics;
    private OneOrMore<KeyValuePair<FileDiagnostics, List<Diagnostic>>> _externalDiagnostics;
    private OneOrMore<FileDiagnostics> _externalDiagnosticReferences;
    private readonly Lock _diagnosticReadLock;
    //private string? _localizationAssetFile;
    internal FileTypeInfo TypeInfo;
    private OpenedFile? _openedFile;
    private DiscoveredDatFile? _discoveredFile;
    private readonly List<DatDiagnosticMessage> _diagnosticBuffer;
    private DateTime _sourceFileEffectiveDate;
    private ISourceFile? _cachedSourceFile;

    private string? _fullText;

    private const SemanticModelOptions SemanticModelOptions =
        Data.Project.Semantics.SemanticModelOptions.WithDiagnostics;

    public FileDiagnostics(string filePath, DocumentUri uri, DiagnosticsManager manager, IParsingServices services)
    {
        _manager = manager;
        _services = services;
        _services = services;
        UpdateFileName(filePath, uri);
        _diagnostics = new List<Diagnostic>();
        _diagnosticReadLock = new Lock();
        _diagnosticBuffer = new List<DatDiagnosticMessage>(32);
        _externalDiagnostics = OneOrMore<KeyValuePair<FileDiagnostics, List<Diagnostic>>>.Null;
        _externalDiagnosticReferences = OneOrMore<FileDiagnostics>.Null;
    }

    [MemberNotNull(nameof(FilePath), nameof(Uri))]
    internal void UpdateFileName(string newFileName, DocumentUri newUri)
    {
        FilePath = newFileName;
        TypeInfo = new FileTypeInfo(newFileName, _services.Database.Information);
        Uri = newUri;
    }

    internal void SetOpenedFile(OpenedFile? file)
    {
        using Lock.Scope l = _diagnosticReadLock.EnterScope();

        _openedFile = file;
    }

    internal void SetDiscoveredFile(DiscoveredDatFile? file)
    {
        using Lock.Scope l = _diagnosticReadLock.EnterScope();

        _discoveredFile = file;
        _cachedSourceFile = null;
    }

    internal OpenedFile? SetOpenedFile(OpenedFile? file, OpenedFile? comparand)
    {
        using Lock.Scope l = _diagnosticReadLock.EnterScope();

        OpenedFile? oldValue = Interlocked.CompareExchange(ref _openedFile, file, comparand);
        if (ReferenceEquals(oldValue, comparand))
        {
            _cachedSourceFile = null;
        }

        return oldValue;
    }

    internal void AddExternalDiagnostics(FileDiagnostics fromFile, List<Diagnostic> diags)
    {
        if (diags.Count == 0)
            return;

        using Lock.Scope l = _diagnosticReadLock.EnterScope();

        KeyValuePair<FileDiagnostics, List<Diagnostic>> kvp = new KeyValuePair<FileDiagnostics, List<Diagnostic>>(fromFile, diags);

        switch (_externalDiagnostics.Length)
        {
            case 0:
                _externalDiagnostics = new OneOrMore<KeyValuePair<FileDiagnostics, List<Diagnostic>>>(kvp);
                return;

            case 1:
                if (_externalDiagnostics.Value.Key == fromFile)
                {
                    _externalDiagnostics = new OneOrMore<KeyValuePair<FileDiagnostics, List<Diagnostic>>>(kvp);
                    return;
                }

                break;

            default:
                KeyValuePair<FileDiagnostics, List<Diagnostic>>[] vals = _externalDiagnostics.Values!;
                for (int i = 0; i < vals.Length; ++i)
                {
                    if (vals[i].Key == fromFile)
                    {
                        vals[i] = kvp;
                        return;
                    }
                }

                break;
        }

        _externalDiagnostics = _externalDiagnostics.Add(kvp);
        _diagnostics.AddRange(diags);
        _manager.PushDiagnostics(this, new Container<Diagnostic>(_diagnostics));
    }

    internal void ClearExternalDiagnostics(FileDiagnostics fromFile)
    {
        using Lock.Scope l = _diagnosticReadLock.EnterScope();

        bool anyRemoved = false;

        switch (_externalDiagnostics.Length)
        {
            case 0: break;
            case 1:
                if (_externalDiagnostics.Value.Key == fromFile)
                {
                    _externalDiagnostics = OneOrMore<KeyValuePair<FileDiagnostics, List<Diagnostic>>>.Null;
                    anyRemoved = true;
                }
                
                break;

            default:
                KeyValuePair<FileDiagnostics, List<Diagnostic>>[] vals = _externalDiagnostics.Values!;
                for (int i = 0; i < vals.Length; ++i)
                {
                    if (vals[i].Key != fromFile)
                        continue;

                    if (vals.Length == 2)
                    {
                        _externalDiagnostics = new OneOrMore<KeyValuePair<FileDiagnostics, List<Diagnostic>>>(vals[1 - i]);
                        anyRemoved = true;
                        break;
                    }

                    KeyValuePair<FileDiagnostics, List<Diagnostic>>[] newVals = new KeyValuePair<FileDiagnostics, List<Diagnostic>>[vals.Length - 1];
                    Array.Copy(vals, 0, newVals, 0, i);
                    Array.Copy(vals, i + 1, newVals, i, vals.Length - i - 1);
                    _externalDiagnostics = OneOrMore<KeyValuePair<FileDiagnostics, List<Diagnostic>>>.CreateUnsafe(newVals);
                    anyRemoved = true;
                    break;
                }

                break;
        }

        if (anyRemoved)
        {
            RecalculateNoLock(CancellationToken.None);
        }
    }

    public void Clear()
    {
        using Lock.Scope l = _diagnosticReadLock.EnterScope();
        
        foreach (FileDiagnostics diag in _externalDiagnosticReferences)
        {
            diag.ClearExternalDiagnostics(this);
        }
        _externalDiagnosticReferences = OneOrMore<FileDiagnostics>.Null;
        foreach (KeyValuePair<FileDiagnostics, List<Diagnostic>> d in _externalDiagnostics)
        {
            FileDiagnostics diag = d.Key;
            diag._externalDiagnosticReferences = diag._externalDiagnosticReferences.Remove(this);
        }

        _externalDiagnostics = OneOrMore<KeyValuePair<FileDiagnostics, List<Diagnostic>>>.Null;
        _diagnostics.Clear();
        LatestReclaculateVersion = OpenedFile?.Version;
        _manager.PushDiagnostics(this, new Container<Diagnostic>());
    }

    public void Recalculate(CancellationToken token = default)
    {
        lock (_diagnosticReadLock)
        {
            RecalculateNoLock(token);
        }
    }

    private void RecalculateNoLock(CancellationToken token)
    {
        _diagnosticBuffer.Clear();

        ISourceFile? sourceFile = GetSourceFile();

        if (sourceFile == null)
        {
            _manager.PushDiagnostics(this, new Container<Diagnostic>());
            return;
        }

        FileModel model = _services.ModelProvider.GetSemanticModel(
            sourceFile,
            sourceFile is ILocalizationSourceFile ? SpecPropertyContext.Localization : SpecPropertyContext.Property,
            SemanticModelOptions
        );

        lock (model.Lock)
        lock (sourceFile.TreeSync)
        {
            model.RebuildLocked(sourceFile, false);

            foreach (ISemanticAnalyzer analyzer in _manager.Analyzers.All)
            {
                analyzer.Analyze(model, this, token);
            }
        }

        ImmutableArray<DatDiagnosticMessage> diagnostics = model.Diagnostics;

        _diagnostics.Clear();

        OneOrMore<KeyValuePair<string, List<Diagnostic>>> otherDiagnostics = OneOrMore<KeyValuePair<string, List<Diagnostic>>>.Null;

        int capacity = diagnostics.Length + _diagnosticBuffer.Count + (_externalDiagnostics.IsNull ? 0 : 16);

        if (_diagnostics.Capacity < capacity)
            _diagnostics.Capacity = capacity;

        foreach (DatDiagnosticMessage msg in diagnostics.Concat(_diagnosticBuffer))
        {
            if (msg.File == null || msg.File == sourceFile || string.Equals(msg.File.WorkspaceFile.File, sourceFile.WorkspaceFile.File, OSPathHelper.PathComparison))
            {
                _diagnostics.Add(_manager.CreateDiagnostic(in msg));
            }
            else
            {
                string fileName = msg.File.WorkspaceFile.File;
                if (!otherDiagnostics.TryGetValue(fileName, out List<Diagnostic>? list))
                {
                    list = new List<Diagnostic>(16);
                    otherDiagnostics = otherDiagnostics.Add(new KeyValuePair<string, List<Diagnostic>>(fileName, list));
                }
                
                list.Add(_manager.CreateDiagnostic(in msg));
            }
        }

        _diagnosticBuffer.Clear();

        OneOrMore<FileDiagnostics> externalDiagnosticReferences = OneOrMore<FileDiagnostics>.Null;

        foreach (KeyValuePair<FileDiagnostics, List<Diagnostic>> externalDiagnostic in _externalDiagnostics)
        {
            _diagnostics.AddRange(externalDiagnostic.Value);
            externalDiagnosticReferences = externalDiagnosticReferences.Add(externalDiagnostic.Key);
        }

        _externalDiagnosticReferences = externalDiagnosticReferences;
        LatestReclaculateVersion = OpenedFile?.Version;
        _manager.PushDiagnostics(this, GetCurrentDiagnostics());
    }

    internal Container<Diagnostic> GetCurrentDiagnostics()
    {
        return new Container<Diagnostic>(_diagnostics);
    }

    private ISourceFile? GetSourceFile()
    {
        if (_openedFile != null)
        {
            _fullText = _openedFile.GetFullText();
            return _openedFile.SourceFile;
        }

        DateTime fileTime = FileHelper.GetLastWriteTimeUTCSafe(FilePath, DateTime.MinValue);
        ISourceFile? cachedSourceFile = _cachedSourceFile;
        if (cachedSourceFile == null || _sourceFileEffectiveDate != fileTime)
        {
            // cache source file
            bool isFirst = true;
            do
            {
                Interlocked.CompareExchange(ref _cachedSourceFile, null, cachedSourceFile);
                (cachedSourceFile as IDisposable)?.Dispose();

                if (isFirst) isFirst = false;
                else fileTime = FileHelper.GetLastWriteTimeUTCSafe(FilePath, DateTime.MinValue);

                _cachedSourceFile = cachedSourceFile = CreateSourceFile();

                _sourceFileEffectiveDate = fileTime;
            }
            while (fileTime != FileHelper.GetLastWriteTimeUTCSafe(FilePath, DateTime.MinValue));
        }

        return cachedSourceFile;
    }

    private ISourceFile? CreateSourceFile()
    {
        string text;
        try
        {
            text = File.ReadAllText(FilePath);
            _fullText = text;
        }
        catch (SystemException ex)
        {
            _fullText = null;
            _manager.Logger.LogWarning(ex, "Error reading text from file \"{0}\" for diagnostics.", FilePath);
            return null;
        }

        SourceNodeTokenizer tokenizer = new SourceNodeTokenizer(text, SourceNodeTokenizerOptions.Default, this);
        ISourceFile sourceFile;
        if (TypeInfo.IsAsset)
        {
            sourceFile = tokenizer.ReadRootDictionary(SourceNodeTokenizer.RootInfo.Asset(this, _services.Database));
        }
        else if (TypeInfo is { IsLocalization: true, AssetPath: not null })
        {
            FileDiagnostics assetDiagnostics = _manager.GetOrAddFile(TypeInfo.AssetPath, uri: null);

            ISourceFile? srcFile = assetDiagnostics.GetSourceFile();
            bool hasAssetLock = false;
            try
            {
                if (srcFile is not IAssetSourceFile assetSrcFile)
                {
                    DateTime lastWriteTime;

                    do
                    {
                        lastWriteTime = FileHelper.GetLastWriteTimeUTCSafe(TypeInfo.AssetPath, DateTime.MinValue);

                        string? assetText;
                        try
                        {
                            assetText = File.ReadAllText(TypeInfo.AssetPath);
                        }
                        catch (SystemException)
                        {
                            goto otherFile;
                        }

                        using (SourceNodeTokenizer assetTokenizer = new SourceNodeTokenizer(
                            assetText,
                            SourceNodeTokenizerOptions.Default | SourceNodeTokenizerOptions.SkipLocalizationInAssets
                        ))
                        {
                            SourceNodeTokenizer.RootInfo assetRootInfo = SourceNodeTokenizer.RootInfo.Asset(assetDiagnostics, _services.Database);
                            srcFile = assetTokenizer.ReadRootDictionary(assetRootInfo);
                        }

                        TryAddLocalizationFiles(ref srcFile, TypeInfo.AssetPath);
                        assetSrcFile = (IAssetSourceFile)srcFile;
                        assetDiagnostics._cachedSourceFile = assetSrcFile;
                        assetDiagnostics._sourceFileEffectiveDate = lastWriteTime;
                    }
                    while (lastWriteTime != FileHelper.GetLastWriteTimeUTCSafe(TypeInfo.AssetPath, DateTime.MinValue));
                }
                else
                {
                    assetSrcFile.TreeSync.Enter();
                    hasAssetLock = true;
                }

                sourceFile = tokenizer.ReadRootDictionary(SourceNodeTokenizer.RootInfo.Localization(this, _services.Database, assetSrcFile));
            }
            finally
            {
                if (hasAssetLock)
                    srcFile!.TreeSync.Exit();
            }
        }
        else
        {
            goto otherFile;
        }

        return sourceFile;

        otherFile:
        return tokenizer.ReadRootDictionary(SourceNodeTokenizer.RootInfo.Other(this, _services.Database));
    }

    private IAssetSourceFile? _pendingLocalizationAssetFile;

    private void TryAddLocalizationFiles(ref ISourceFile file, string fileName)
    {
        if (file is not IAssetSourceFile assetFile)
            return;

        using LocalizationFileEnumerator enumerator = new LocalizationFileEnumerator(_services.Database, fileName, assetFile.ActualType);

        ImmutableArray<ILocalizationSourceFile>.Builder builder = ImmutableArray.CreateBuilder<ILocalizationSourceFile>(enumerator.FileCount);

        int englishIndex = -1;
        while (enumerator.MoveNext())
        {
            string localFile = enumerator.Current!;
            if (localFile.Equals(fileName, OSPathHelper.PathComparison))
                continue;

            ReadOnlySpan<char> langName = Path.GetFileNameWithoutExtension(localFile.AsSpan());
            if (langName.IsWhiteSpace() || !char.IsUpper(langName[0]))
                continue;

            FileDiagnostics localFileDiags = _manager.GetOrAddFile(localFile, null);
            ISourceFile? sourceFile;
            OpenedFile? openedFile = localFileDiags.OpenedFile;
            if (openedFile != null)
            {
                sourceFile = openedFile.SourceFile;
            }
            else
            {
                sourceFile = localFileDiags._cachedSourceFile;
                if (sourceFile == null)
                {
                    _pendingLocalizationAssetFile = assetFile;
                    IWorkspaceFile wsFile = new ReferencedWorkspaceFile(
                        localFile,
                        _services.Database,
                        this,
                        File.ReadAllText(localFile),
                        static (file, state, text) =>
                        {
                            using SourceNodeTokenizer assetTokenizer = new SourceNodeTokenizer(text, SourceNodeTokenizerOptions.Default);

                            FileDiagnostics diags = (FileDiagnostics)state!;
                            return assetTokenizer.ReadRootDictionary(SourceNodeTokenizer.RootInfo.Localization(file, diags._services.Database, diags._pendingLocalizationAssetFile!));
                        },
                        file.WorkspaceFile.Bundle
                    );
                    _pendingLocalizationAssetFile = null;
                    sourceFile = wsFile.SourceFile;
                }
            }

            if (sourceFile is not ILocalizationSourceFile local)
                continue;

            if (local.LanguageName.Equals("English", StringComparison.Ordinal))
            {
                englishIndex = builder.Count;
            }

            builder.Add(local);
        }

        if (englishIndex > 0)
            (builder[0], builder[englishIndex]) = (builder[englishIndex], builder[0]);

        ImmutableArray<ILocalizationSourceFile> localizationFiles = builder.MoveToImmutableOrCopy();

        if (assetFile.TryAddLocalization(localizationFiles, out IAssetSourceFile? assetSourceFile))
        {
            file = assetSourceFile;
        }
    }

    void IDiagnosticSink.AcceptDiagnostic(in DatDiagnosticMessage diagnostic)
    {
        _diagnosticBuffer.Add(diagnostic);
    }

    event Action<IWorkspaceFile, FileRange>? IWorkspaceFile.OnUpdated
    {
        add { }
        remove { }
    }

    public IBundleProxy Bundle => _openedFile?.Bundle ?? _discoveredFile?.GetBundleProxy(_services) ?? CreateBundleProxy();

    public string GetFullText()
    {
        return _fullText ?? throw new InvalidOperationException("Full text not read yet");
    }

    private IBundleProxy CreateBundleProxy()
    {
        if (_fullText == null)
            throw new InvalidOperationException("Full text not read yet");

        DiscoveredDatFile file = new DiscoveredDatFile(FilePath, _fullText, _services.Database, this, null, _sourceFileEffectiveDate);

        if (_discoveredFile == null)
        {
            file = Interlocked.CompareExchange(ref _discoveredFile, file, null) ?? file;
        }

        return file.GetBundleProxy(_services);
    }

    void IDisposable.Dispose() { }
    string IWorkspaceFile.File => FilePath;
    ISourceFile IWorkspaceFile.SourceFile => GetSourceFile() ?? throw new InvalidOperationException("Unable to load source file.");
}
