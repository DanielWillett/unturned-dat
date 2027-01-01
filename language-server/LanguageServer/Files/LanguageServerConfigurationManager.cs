
// uses a timer to wait to apply configuration changes until
// after a few seconds have passed with no changes
#define CONFIG_DEBOUNCE

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;
using UnturnedDat.Data.Utility;

#if CONFIG_DEBOUNCE
using System.Runtime.CompilerServices;
#endif

namespace UnturnedDat.LanguageServer.Files;

internal static class KnownOptions
{
    public const string RegisterFileAssociations = "registerFileAssociations";
    public const string RegisterDiskCleanupHandler = "registerDiskCleanupHandler";
    public const string OfflineOnly = "offlineOnly";
    public const string U3DSInstallDir = "u3dsInstallDir";
    public const string UnturnedInstallDir = "unturnedInstallDir";
    public const string UnturnedWorkshopDirectory = "unturnedWorkshopDirectory";
    public const string GlobalProjectFile = "globalProjectFile";
    public const string CacheLocation = "cacheLocation";
    public const string GuidStyle = "guidStyle";
    public const string KeywordStyle = "keywordStyle";
    public const string CheckForUpdates = "checkForUpdates";
    public const string EnableBundleFeatures = "enableBundleFeatures";
    public const string AnalyzeUnopenFiles = "analyzeUnopenFiles";

#if CONFIG_DEBOUNCE
    /// <summary>
    /// These properties will use a shorter 'debounce' delay when edited.
    /// </summary>
    internal static HashSet<string> ShortDebounce =
    [
        RegisterFileAssociations,
        RegisterDiskCleanupHandler,
        OfflineOnly,
        GuidStyle,
        KeywordStyle,
        CheckForUpdates,
        EnableBundleFeatures,
        AnalyzeUnopenFiles
    ];
#endif
}

internal sealed class LanguageServerConfigurationManager : IDisposable, IObservable<IConfigurationSection>
{
    private readonly ILogger<LanguageServerConfigurationManager> _logger;
    private readonly IConfigurationSection _configuration;
    private readonly Lock _configTimerLock;
    private readonly LinkedList<ObserverReference> _observers;

    private IDisposable? _configurationChangeToken;
    private bool _isEmpty;


#if CONFIG_DEBOUNCE
    private Timer? _configChangeDebounce;
    private const uint DebounceTimeMs = 6250;
    private const uint ShortDebounceTimeMs = 1000;
#endif

    private List<KeyValuePair<string, string?>> _values;
    private readonly HashSet<string> _changedValues;

    public IConfigurationSection Section => _configuration;

    /// <summary>
    /// Creates an empty <see cref="LanguageServerConfigurationManager"/> for use with tests or non-configuration systems.
    /// </summary>
    public static LanguageServerConfigurationManager CreateEmpty()
    {
        return new LanguageServerConfigurationManager(string.Empty, new ConfigurationBuilder().Build(), null!)
        {
            _isEmpty = true
        };
    }

    public LanguageServerConfigurationManager(
        string sectionId,
        IConfiguration configuration,
        ILogger<LanguageServerConfigurationManager> logger)
    {
        _logger = logger;
        _configuration = configuration.GetSection(sectionId);
        _configTimerLock = new Lock();
        _observers = new LinkedList<ObserverReference>();
        _values = [ ];
        _changedValues = new HashSet<string>();
    }

    private bool _init;

    /// <summary>
    /// Called only if the client supports config.
    /// </summary>
    internal void Init()
    {
        if (_isEmpty)
            return;

        lock (_configTimerLock)
        {
            if (_init)
                return;

            _init = true;
            _configurationChangeToken = ChangeToken.OnChange(_configuration.GetReloadToken, OnConfigUpdated);
            _values = FetchConfigValues(_configuration);
            foreach (ObserverReference oref in _observers)
            {
                try
                {
                    oref.Observer.OnNext(_configuration);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Observer {0} threw an error from OnNext().", oref.Observer.GetType());
                }
            }
        }
    }

    /// <summary>
    /// Receive updates for the entire configuration object.
    /// </summary>
    public IDisposable Subscribe(IObserver<IConfigurationSection> observer)
    {
        if (_isEmpty)
            return ObserverReference.Empty;

        ObserverReference obsRef = new ObserverReference(this, observer, OneOrMore<string>.Null);
        lock (_configTimerLock)
        {
            obsRef.Node = _observers.AddLast(obsRef);
            OnSubscribed(obsRef);
        }

        return obsRef;
    }

    /// <summary>
    /// Receive updates for a specific option.
    /// </summary>
    public IDisposable Subscribe(IObserver<IConfigurationSection> observer, string option)
    {
        if (_isEmpty)
            return ObserverReference.Empty;

        ObserverReference obsRef = new ObserverReference(this, observer, new OneOrMore<string>(option));
        lock (_configTimerLock)
        {
            obsRef.Node = _observers.AddLast(obsRef);
            OnSubscribed(obsRef);
        }

        return obsRef;
    }

    /// <summary>
    /// Receive updates for multiple options.
    /// </summary>
    public IDisposable Subscribe(IObserver<IConfigurationSection> observer, params string[] options)
    {
        if (_isEmpty)
            return ObserverReference.Empty;

        ObserverReference obsRef = new ObserverReference(this, observer, new OneOrMore<string>(options));
        lock (_configTimerLock)
        {
            obsRef.Node = _observers.AddLast(obsRef);
            OnSubscribed(obsRef);
        }

        return obsRef;
    }

    private void OnSubscribed(ObserverReference obsRef)
    {
        if (!_init)
            return;

        try
        {
            obsRef.Observer.OnNext(_configuration);
        }
        catch
        {
            _observers.Remove(obsRef.Node);
            throw;
        }
    }

    private void ApplyConfigurationChange()
    {
        // assume lock (_configTimerLock)
        foreach (ObserverReference oref in _observers)
        {
            bool anyChanged = false;
            if (oref.Options.IsNull)
            {
                anyChanged = true;
            }
            else foreach (string option in oref.Options)
            {
                if (!_changedValues.Contains(option))
                    continue;

                anyChanged = true;
                break;
            }

            if (!anyChanged)
            {
                continue;
            }

            try
            {
                oref.Observer.OnNext(_configuration);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Observer {0} threw an error from OnNext().", oref.Observer.GetType());
            }
        }

        _logger.LogDebug("Applied configuration change after {0} option(s) were updated.", _changedValues.Count);
        _changedValues.Clear();
    }

    private static int IndexOfOption(string key, List<KeyValuePair<string, string?>> list)
    {
        for (int i = 0; i < list.Count; ++i)
        {
            if (string.Equals(list[i].Key, key, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return -1;
    }

    private void OnConfigUpdated()
    {
        lock (_configTimerLock)
        {
            List<KeyValuePair<string, string?>> newValues = FetchConfigValues(_configuration);
#if CONFIG_DEBOUNCE
            bool shortDebounce = true;
#endif
            foreach (string option in _values.Concat(newValues).Select(x => x.Key).Distinct())
            {
                int oldIndex = IndexOfOption(option, _values);
                int newIndex = IndexOfOption(option, newValues);
                if (oldIndex < 0 && newIndex < 0)
                    continue;

                if (oldIndex >= 0
                    && newIndex >= 0
                    && string.Equals(_values[oldIndex].Value, newValues[newIndex].Value, StringComparison.Ordinal)
                    && newValues[newIndex].Value != null) // objects will be null
                {
                    continue;
                }

#if CONFIG_DEBOUNCE
                if (!KnownOptions.ShortDebounce.Contains(option))
                {
                    shortDebounce = false;
                }
#endif

                _changedValues.Add(option);
                _logger.LogDebug("Option updated: {0}. {1} -> {2}.", option, _values[oldIndex].Value, newValues[newIndex].Value);
            }

            _values = newValues;

#if CONFIG_DEBOUNCE
            Timer? timer = _configChangeDebounce;
            if (timer != null)
            {
                try
                {
                    // note this will override longer debounce times
                    // but i think thats fine since they've obviously stopped editing the text box
                    // if they're changing another setting
                    timer.Change(shortDebounce ? ShortDebounceTimeMs : DebounceTimeMs, Timeout.Infinite);
                    return;
                }
                catch (ObjectDisposedException) { }
            }

            StrongBox<Timer> box = new StrongBox<Timer>();
            box.Value = new Timer(
                DebounceTimerExpired,
                box,
                shortDebounce ? ShortDebounceTimeMs : DebounceTimeMs,
                Timeout.Infinite
            );

            _configChangeDebounce = box.Value;
#else
            ApplyConfigurationChange();
#endif
        }
    }

#if CONFIG_DEBOUNCE
    private void DebounceTimerExpired(object? state)
    {
        Timer timer = ((StrongBox<Timer>)state!).Value!;

        Interlocked.CompareExchange(ref _configChangeDebounce, null, timer);

        timer.Dispose();

        lock (_configTimerLock)
        {
            if (_configChangeDebounce != null)
            {
                return;
            }

            ApplyConfigurationChange();
        }
    }
#endif

    public void Dispose()
    {
        List<IObserver<IConfigurationSection>> observersToComplete;
        lock (_configTimerLock)
        {
            Interlocked.Exchange(ref _configurationChangeToken, null)?.Dispose();
#if CONFIG_DEBOUNCE
            _configChangeDebounce?.Dispose();
#endif
            observersToComplete = new List<IObserver<IConfigurationSection>>();
            foreach (ObserverReference obs in _observers)
            {
                observersToComplete.Add(obs.Observer);
            }
            _observers.Clear();
        }

        foreach (IObserver<IConfigurationSection> obs in observersToComplete)
        {
            try
            {
                obs.OnCompleted();
            }
            catch (ObjectDisposedException) { }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Observer {0} threw an error from OnCompleted() while disposing.", obs.GetType());
            }
        }

        if (_isEmpty && _configuration is IDisposable root)
        {
            root.Dispose();
        }
    }

    private static List<KeyValuePair<string, string?>> FetchConfigValues(IConfigurationSection root)
    {
        List<KeyValuePair<string, string?>> list = new List<KeyValuePair<string, string?>>(16);
        foreach (IConfigurationSection value in root.GetChildren())
        {
            list.Add(new KeyValuePair<string, string?>(value.Key, value.Value ?? (value.GetChildren().Any() ? null : string.Empty)));
        }

        return list;
    }

    private sealed class ObserverReference(
        LanguageServerConfigurationManager manager,
        IObserver<IConfigurationSection> observer,
        OneOrMore<string> options
    ) : IDisposable
    {
        private int _disposed;

        internal static ObserverReference Empty => field ??= new ObserverReference(null!, null!, OneOrMore<string>.Null) { _disposed = 1 };

#nullable disable
        internal LinkedListNode<ObserverReference> Node;
#nullable restore

        public readonly OneOrMore<string> Options = options;

        public IObserver<IConfigurationSection> Observer { get; } = observer;

        public void Dispose()
        {
            if (Interlocked.CompareExchange(ref _disposed, 1, 0) != 0)
                return;

            lock (manager._configTimerLock)
            {
                manager._observers.Remove(Node);
            }
        }
    }
}