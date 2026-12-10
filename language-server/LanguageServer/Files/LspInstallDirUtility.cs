using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using UnturnedDat.Data.Utility;

namespace UnturnedDat.LanguageServer.Files;

internal sealed class LspInstallDirUtility : InstallDirUtility, IDisposable, IObserver<IConfigurationSection>
{
    public const string UnturnedName = "Unturned";
    public const string UnturnedId = "304930";
    
    private readonly ILogger<LspInstallDirUtility> _logger;
    private IDisposable? _configObserverHandle;
    private bool _hasDefaultGameInstallDir;
    private GameInstallDir _defaultGameInstallDir;

    public string? DedicatedServerInstallDirectory { get; set; }

    public LspInstallDirUtility(LanguageServerConfigurationManager configManager, ILogger<LspInstallDirUtility> logger)
        : base(UnturnedName, UnturnedId)
    {
        _logger = logger;
        _configObserverHandle = configManager.Subscribe(this);
    }

    protected override void Log(string error)
    {
        _logger.LogError(error);
    }

    void IObserver<IConfigurationSection>.OnCompleted() { }
    void IObserver<IConfigurationSection>.OnError(Exception error) { }
    void IObserver<IConfigurationSection>.OnNext(IConfigurationSection value)
    {
        if (!_hasDefaultGameInstallDir)
        {
            try
            {
                _defaultGameInstallDir = InstallDirectory;
            }
            catch (DirectoryNotFoundException) { }

            _hasDefaultGameInstallDir = true;
        }

        string? game = value[KnownOptions.UnturnedInstallDir];
        string? wshp = value[KnownOptions.UnturnedWorkshopDirectory];
        OSPathHelper.NormalizeDirectoryPath(ref game);
        OSPathHelper.NormalizeDirectoryPath(ref wshp);

        // MacOS doesn't have a U3DS build
        if (!OperatingSystem.IsMacOS())
        {
            string? u3ds = value[KnownOptions.U3DSInstallDir];
            OSPathHelper.NormalizeDirectoryPath(ref u3ds);
            if (Directory.Exists(u3ds))
            {
                DedicatedServerInstallDirectory = u3ds;
            }
            else if (!string.IsNullOrEmpty(u3ds))
            {
                _logger.LogWarning("U3DS install dir \"{0}\" doesn't exist.", u3ds);
            }
            else
            {
                DedicatedServerInstallDirectory = null;
            }
        }

        bool gameIsValid;

        if (Directory.Exists(game))
        {
            bool validPath;
            if (OperatingSystem.IsMacOS())
            {
                // MacOS has a weird folder structure
                string? newGame = game;
                if (Path.GetFileName(newGame.AsSpan()).Equals("Contents"))
                {
                    newGame = Path.GetDirectoryName(newGame);
                }
                if (Path.GetFileName(newGame.AsSpan()).Equals("Unturned.app"))
                {
                    newGame = Path.GetDirectoryName(newGame);
                }

                validPath = Directory.Exists(newGame + "/Unturned.app") && Directory.Exists(newGame + "/Bundles");
                game = validPath && newGame != null ? newGame : game;
            }
            else
            {
                validPath = Directory.Exists(Path.Combine(game, "Unturned_Data"));
            }

            if (!validPath)
            {
                _logger.LogWarning("\"{0}\" doesn't appear to be a path to an Unturned game.", game);
                if (_defaultGameInstallDir.BaseFolder != null)
                {
                    game = _defaultGameInstallDir.BaseFolder;
                }
            }

            gameIsValid = true;
        }
        else if (!string.IsNullOrEmpty(_defaultGameInstallDir.BaseFolder))
        {
            game = _defaultGameInstallDir.BaseFolder;
            gameIsValid = true;
        }
        else
        {
            gameIsValid = false;
        }

        if (!Directory.Exists(wshp))
        {
            if (wshp != null)
            {
                _logger.LogWarning("Workshop folder \"{0}\" doesn't exist.", wshp);
            }

            if (gameIsValid)
            {
                wshp = Path.Combine(game!, "..", "..", "workshop", "content", UnturnedId);
                OSPathHelper.NormalizeDirectoryPath(ref wshp);
                if (!Directory.Exists(wshp))
                    wshp = null;
            }
        }

        if (gameIsValid)
        {
            OverrideInstallDirectory = new GameInstallDir(game!, wshp ?? _defaultGameInstallDir.WorkshopFolder);
        }
        else
        {
            OverrideInstallDirectory = _defaultGameInstallDir;
        }
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _configObserverHandle, null)?.Dispose();
    }
}
