#define ALLOW_TRACE

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileSystemGlobbing;
using Microsoft.Extensions.Logging;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using OmniSharp.Extensions.LanguageServer.Protocol.Server.WorkDone;
using OmniSharp.Extensions.LanguageServer.Protocol.Window;
using OmniSharp.Extensions.LanguageServer.Server;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using UnturnedDat.Data.Analyzers;
using UnturnedDat.Data.CodeFixes;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Project;
using UnturnedDat.Data.Project.Semantics;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Utility;
using UnturnedDat.LanguageServer.Diagnostics;
using UnturnedDat.LanguageServer.Files;
using UnturnedDat.LanguageServer.Handlers;
using UnturnedDat.LanguageServer.Handlers.AssetProperties;
using UnturnedDat.LanguageServer.Project;
using UnturnedDat.LanguageServer.Protocol;
using UnturnedDat.LanguageServer.Utility;

namespace UnturnedDat.LanguageServer;

internal sealed class UnturnedDatLanguageServer
{
    public const string LanguageId = "unturned-dat";
    public const string ConfigurationSectionId = "unturnedDataFileLangserver";
    public const string DiagnosticSource = "unturned-dat";

    private static ILogger<UnturnedDatLanguageServer> _logger = null!;

    internal static readonly TaskCompletionSource<SendAdminPrivilegesResponseParams>?[] AdminPrompts
        = new TaskCompletionSource<SendAdminPrivilegesResponseParams>?[1];

    public static long? ClientProcessId { get; private set; }

    private static Timer? _closeTimer;

    public const string FileWatcherGlobPattern = "{**/*.dat,**/*.asset,**/*.udatproj,**/Config_*Difficulty.txt,**/Config.txt}";

    public static readonly Matcher FileWatcherMatcher = new Matcher().AddInclude("**/*.asset").AddInclude("**/*.dat");

    public static readonly TextDocumentSelector AssetFileSelector = new TextDocumentSelector(new TextDocumentFilter
    {
        Language = LanguageId,
        Pattern = FileWatcherGlobPattern
    });

#nullable disable

    private static ILanguageServer _server;

#nullable restore

    private static async Task Main()
    {
        _server = await OmniSharp.Extensions.LanguageServer.Server.LanguageServer.From(bldr =>
        {
#if ALLOW_TRACE
            bldr.OnSetTrace(trace =>
            {
                if (trace.Value == InitializeTrace.Verbose)
                {
                    _logger.LogTrace("Trace changed to verbose.");
                }
                else
                {
                    _logger.LogWarning("Requested trace change to {0} ignored.", trace.Value);
                    object loggingManager = _server.GetType().GetField("_languageServerLoggingManager", BindingFlags.NonPublic | BindingFlags.Instance)!
                        .GetValue(_server)!;
                    loggingManager.GetType().GetMethod("SetTrace", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!
                        .Invoke(loggingManager, [ InitializeTrace.Verbose ]);
                }
            });
#endif
            Console.InputEncoding = Encoding.UTF8;
            Console.OutputEncoding = Encoding.UTF8;
            bldr.ConfigureLogging(logr =>
                {
                    logr.AddLanguageProtocolLogging()
                        .SetMinimumLevel(LogLevel.Trace)
                        .AddFilter((s, lvl) => lvl > LogLevel.Debug || s == null || !s.StartsWith("OmniSharp"));
                })
                .WithOutput(Console.OpenStandardOutput())
                .WithInput(Console.OpenStandardInput())
                .WithHandler<UnturnedAssetFileSyncHandler>()
                .WithHandler<HoverHandler>()
                .WithHandler<InlayHintsHandler>()
                .WithHandler<DocumentSymbolHandler>()
                .WithHandler<KeyCompletionHandler>()
                .WithHandler<DiscoverAssetPropertiesHandler>()
                .WithHandler<DiscoverBundleAssetsHandler>()
                .OnNotification<SendAdminPrivilegesResponseParams>("unturnedDataFile/sendAdminPrivilegesResponse", p =>
                {
                    int index = p.Type - 1;
                    if (index < 0 || index >= AdminPrompts.Length)
                        return;

                    Interlocked.Exchange(ref AdminPrompts[index], null)?.TrySetResult(p);
                })
                // .WithHandler<LspWorkspaceEnvironment>()
                // todo: .WithHandler<GetAssetPropertyAddLocationHandler>()
                // .WithHandler<CodeActionRequestHandler>()
                // .WithHandler<DocumentDiagnosticHandler>()
                .WithServerInfo(new ServerInfo
                {
                    Name = "Unturned Data File Language Server",
                    Version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(4)
                })
                .WithConfigurationSection(ConfigurationSectionId)
                // used to add custom json converters
                .WithSerializer(new UnturnedLspSerializer())
                .WithServices(serv =>
                {
                    serv.AddSingleton<UnturnedAssetFileSyncHandler>()
                        .AddSingleton<OpenedFileTracker>()
                        .AddSingleton<FileEvaluationContextFactory>()
                        .AddSingleton<IAssetSpecDatabase, LspAssetSpecDatabase>()
                        .AddSingleton<IProjectFileProvider, LspProjectFileProvider>()
                        .AddSingleton<LspWorkspaceEnvironment>()
                        .AddSingleton<DiagnosticsManager>()
                        .AddSingleton<GlobalCodeFixes>()
                        .AddSingleton<GlobalAnalyzers>()
                        .AddSingleton<DataLocationUtility>()
                        .AddSingleton<LspInstallationEnvironment>()
                        .AddSingleton<StartupWaitUtility>()
                        .AddSingleton<SemanticModelProvider>()
                        .AddSingleton(new InstallDirUtility("Unturned", "304930"))
                        .AddSingleton<EnvironmentCache>()
                        .AddSingleton<LanguageServerConfigurationManager>(sp => ActivatorUtilities.CreateInstance<LanguageServerConfigurationManager>(sp, ConfigurationSectionId))
                        .AddTransient<ISpecDatabaseCache, EnvironmentCache>(sp => sp.GetRequiredService<EnvironmentCache>())
                        .AddTransient<InstallationEnvironment>(sp => sp.GetRequiredService<LspInstallationEnvironment>())
                        .AddTransient<IWorkspaceEnvironment>(sp => sp.GetRequiredService<LspWorkspaceEnvironment>())
                        .AddTransient<ISemanticModelProvider>(sp => sp.GetRequiredService<SemanticModelProvider>())
                        .AddSingleton<IParsingServices, ParsingServiceProvider>(sp => new ParsingServiceProvider(sp))
                        .AddSingleton(new JsonSerializerOptions
                        {
                            WriteIndented = true
                        })
                        .AddSingleton(typeof(JsonReaderOptions), new JsonReaderOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip })
                        .AddSingleton(typeof(JsonWriterOptions), new JsonWriterOptions { Indented = true });

                    if (OperatingSystem.IsWindows())
                    {
                        serv.AddSingleton<FileAssociationUtility>();
                        serv.AddSingleton<DiskCleanupRegistrationUtility>();
                    }
                })
                .OnInitialize((server, request, _) =>
                {
                    _server = server;
#if ALLOW_TRACE
                    typeof(InitializeParams).GetField("<Trace>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance)!
                        .SetValue(request, InitializeTrace.Verbose);
                    object loggingManager = server.GetType().GetField("_languageServerLoggingManager", BindingFlags.NonPublic | BindingFlags.Instance)!
                        .GetValue(server)!;
                    loggingManager.GetType().GetMethod("SetTrace", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!
                        .Invoke(loggingManager, [ InitializeTrace.Verbose ]);
#endif
                    ClientProcessId = request.ProcessId;

                    _logger = server.Services.GetRequiredService<ILogger<UnturnedDatLanguageServer>>();
                    return Task.CompletedTask;
                })
                .OnInitialized((server, _, _, _) =>
                {
#if DEBUG
                    _logger.LogInformation("LSP initialized, client PID: {0}, server PID: {1} ({2}).", ClientProcessId, Environment.ProcessId, Environment.CommandLine);
#else
                    _logger.LogInformation("LSP initialized.");
#endif

                    if (ClientProcessId.HasValue)
                    {
                        _closeTimer = new Timer(static state =>
                        {
                            if (CheckClientProcessAlive())
                                return;

                            ILanguageServer server = (ILanguageServer)state!;

                            // ReSharper disable once AccessToDisposedClosure
                            _closeTimer?.Dispose();
                            server.Dispose();
                            Environment.Exit(0);
                        }, server, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
                    }

                    return Task.CompletedTask;
                });
        });

        await OnStartedAsync(CancellationToken.None);

        // run startup tasks
        _server.Services.GetRequiredService<StartupWaitUtility>().NotifyStartupCompleted();

        await _server.WaitForExit.ConfigureAwait(false);

        if (_closeTimer != null)
        {
            await _closeTimer.DisposeAsync();
        }
    }

    private static async Task OnStartedAsync(CancellationToken token)
    {
        IConfigurationSection config = _server.Configuration.GetSection(ConfigurationSectionId);

        if (_server.ClientSettings.Capabilities?.Workspace?.Configuration is { IsSupported: true })
        {
            LanguageServerConfigurationManager configManager = _server.Services.GetRequiredService<LanguageServerConfigurationManager>();
            configManager.Init();

            if (!config.AsEnumerable().Any())
            {
                _logger.LogWarning("Configuration not received.");
            }
            else
            {
                await HandleConfigurationReadyAsync(configManager, token);
            }
        }
        else
        {
            _logger.LogWarning("Configuration not supported by client.");
        }

        if (_initObserver != null)
        {
            _initObserver.OnCompleted();
            _initObserver.Dispose();
            _initObserver = null;
        }

        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true);
        _logger.LogInformation($"Language server fully started. Memory usage: {GC.GetTotalMemory(false) / 1048576m:F2} MiB.");

        // warm up services
        _ = _server.Services.GetRequiredService<DiagnosticsManager>();

        _server.SendNotification("unturnedDataFile/ready");
    }

    private static async Task HandleConfigurationReadyAsync(LanguageServerConfigurationManager configManager, CancellationToken token)
    {
#if DEBUG
        const bool useInternet = false;
#else
        bool useInternet = !EnvironmentHelper.ParseBooleanEnvironmentVariable("UDAT_OFFLINE_SPEC")
                         && !_server.Configuration.GetValue<bool>($"{ConfigurationSectionId}:offlineOnly");
#endif

        if (_server.Services.GetRequiredService<InstallDirUtility>().TryGetInstallDirectory(out GameInstallDir loc))
        {
            _logger.LogInformation("Game install directory: \"{0}\"", loc.BaseFolder);
            _logger.LogInformation("Game workshop directory: \"{0}\"", loc.WorkshopFolder);
        }
        else
        {
            _logger.LogWarning("Failed to find Unturned's installation folder. It's possible it just isn't installed. If this isn't the case, configure the install directory in your extension options.");
        }

        IWorkDoneObserver workDoneManager = await _server.WorkDoneManager.Create(
            new ProgressToken(Guid.NewGuid().ToString()),
            new WorkDoneProgressBegin
            {
                Title = "Loading Unturned Assets...",
                Percentage = 0
            },
            onComplete: () => new WorkDoneProgressEnd { Message = "Language server started." },
            cancellationToken: token
        );

        IAssetSpecDatabase db = _server.Services.GetRequiredService<IAssetSpecDatabase>();

        db.UseInternet = useInternet;

        _initObserver = workDoneManager;

        int previous = 0;
        await db.InitializeAsync(
            token,
            (progress, str) =>
            {
                int p = (int)Math.Round(progress * 100);
                if (p == previous)
                    return;

                previous = p;
                _initObserver.OnNext(new WorkDoneProgressReport
                {
                    Message = str,
                    Percentage = p
                });
            },
            0.25f
        );

        workDoneManager.OnNext(new WorkDoneProgressReport
        {
            Message = "Discovering existing assets",
            Percentage = 35
        });

        InitializeInstallEnvironment(token);

        workDoneManager.OnNext(new WorkDoneProgressReport
        {
            Message = "Loading workspaces",
            Percentage = 90
        });

        InitializeWorkspaceEnvironment();

        workDoneManager.OnNext(new WorkDoneProgressReport
        {
            Message = "Initialized.",
            Percentage = 95
        });

        if (OperatingSystem.IsWindows())
        {
            // warmup services
            _ = _server.Services.GetRequiredService<FileAssociationUtility>();
            _ = _server.Services.GetRequiredService<DiskCleanupRegistrationUtility>();
        }

        // check for updates
        if (configManager.Section.GetValue(KnownOptions.CheckForUpdates, true) && !configManager.Section.GetValue<bool>(KnownOptions.OfflineOnly))
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    Version? newVersion = await UpdateCheckerUtility.CheckForUpdatesAsync(_logger, token);
                    if (newVersion == null)
                        return;

                    _server.ShowMessage(new ShowMessageParams
                    {
                        Type = MessageType.Info,
                        Message = string.Format(Properties.Resources.Message_UpdateAvailable, newVersion.ToString(3))
                    });
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Exception thrown while checking for updates.");
                }
            }, token);
        }
    }

    private static bool CheckClientProcessAlive()
    {
        if (!ClientProcessId.HasValue)
            return false;

        Process? process = null;

        try
        {
            process = Process.GetProcessById(checked ( (int)ClientProcessId.Value ));
        }
        catch (ArgumentException) { }

        return process is { HasExited: false };
    }

    private static IWorkDoneObserver? _initObserver;

    private static void InitializeInstallEnvironment(CancellationToken token = default)
    {
        LspInstallationEnvironment env = _server.Services.GetRequiredService<LspInstallationEnvironment>();

        env.Init();

        env.Discover(token);
        
        _logger.LogInformation("Game/workshop assets discovered; {0} file(s) found.", env.FileCount);
    }

    private static void InitializeWorkspaceEnvironment()
    {
        LspWorkspaceEnvironment env = _server.Services.GetRequiredService<LspWorkspaceEnvironment>();

        env.CreateAllProjectFiles();

        _logger.LogInformation("Workspaces initialized; {0} workspace(s) opened.", env.WorkspaceFolders.Count);
    }
}