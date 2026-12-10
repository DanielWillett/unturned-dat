using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;
using UnturnedDat.Data.Utility;
using UnturnedDat.LanguageServer.Files;
using UnturnedDat.LanguageServer.Protocol;

namespace UnturnedDat.LanguageServer.Utility;

internal class DiskCleanupRegistrationUtility : IObserver<IConfigurationSection>, IDisposable
{
    public const string EnvVarDisableDiskCleanupHandler = "UNTURNED_ASSET_SPEC_NO_DISK_CLEANUP";

    private const string DataVersionValueName = "LspServer_CacheDataVersion";
    private const int CurrentVersion = 4;
    private const string RegistrationName = "Unturned Data File Language Server";
    private const string KeyPath = $@"Software\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches\{RegistrationName}";

    private readonly ILogger<DiskCleanupRegistrationUtility> _logger;
    private readonly EnvironmentCache _cache;
    private readonly LanguageServerConfigurationManager _configManager;
    private readonly DataLocationUtility _pathUtil;
    private readonly ILanguageServer _server;
    private readonly IDisposable? _observerHandle;
    private CancellationTokenSource? _processCancel;

    public DiskCleanupRegistrationUtility(
        ILogger<DiskCleanupRegistrationUtility> logger,
        EnvironmentCache cache,
        LanguageServerConfigurationManager configManager,
        DataLocationUtility pathUtil,
        ILanguageServer server)
    {
        _logger = logger;
        _cache = cache;
        _configManager = configManager;
        _pathUtil = pathUtil;
        _server = server;
        _pathUtil.CacheLocationUpdated += OnCacheLocationUpdated;
        _observerHandle = OperatingSystem.IsWindows()
            ? configManager.Subscribe(this, KnownOptions.RegisterDiskCleanupHandler)
            : null;
    }

    private void OnCacheLocationUpdated(string _)
    {
        ((IObserver<IConfigurationSection>)this).OnNext(_configManager.Section);
    }

    void IObserver<IConfigurationSection>.OnCompleted() { }
    void IObserver<IConfigurationSection>.OnError(Exception error) { }
    void IObserver<IConfigurationSection>.OnNext(IConfigurationSection value)
    {
        bool dereg = !value.GetValue(KnownOptions.RegisterDiskCleanupHandler, true)
                     || EnvironmentHelper.ParseBooleanEnvironmentVariable(EnvVarDisableDiskCleanupHandler);

        RegisterDiskCleanupHandlerResult result;
        string? command = null;
        try
        {
            lock (_pathUtil.CacheUpdateLock)
            {
                result = RegisterDiskCleanupHandler(dereg, hasPermission: false, out command);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, $"Error {(dereg ? "deregistering" : "registering")} Windows disk cleanup handler.");
            result = RegisterDiskCleanupHandlerResult.Failure;
        }

        if (result == RegisterDiskCleanupHandlerResult.RequiresPermission && !string.IsNullOrEmpty(command))
        {
            _logger.LogInformation("Waiting for permission to request admin privileges.");
            CancellationTokenSource processCancel = new CancellationTokenSource();
            CancellationTokenSource? cts = Interlocked.Exchange(ref _processCancel, processCancel);
            if (cts != null)
            {
                cts.Cancel();
                cts.Dispose();
            }
            Task.Run(async () =>
            {
                try
                {
                    TaskCompletionSource<SendAdminPrivilegesResponseParams> tcs = new TaskCompletionSource<SendAdminPrivilegesResponseParams>();

                    Interlocked.Exchange(ref UnturnedDatLanguageServer.AdminPrompts[0], tcs);
                    string message = string.Format(
                        dereg ? Properties.Resources.WindowsDiskCleanup_PermissionRequest_Dereg
                              : Properties.Resources.WindowsDiskCleanup_PermissionRequest,
                        command
                    );

                    _logger.LogTrace("Sending admin permission request...");

                    _server.SendNotification("unturnedDataFile/requestAdminPrivileges", new RequestAdminPrivilegesParams
                    {
                        Message = message,
                        Type = 1
                    });

                    await using CancellationTokenRegistration r = processCancel.Token.Register(() =>
                    {
                        try
                        {
                            // ReSharper disable once AccessToDisposedClosure
                            CancellationToken token = processCancel.Token;
                            tcs.TrySetCanceled(token);
                        }
                        catch (ObjectDisposedException) { }
                    });

                    await Task.WhenAny(Task.Delay(60000, processCancel.Token), tcs.Task);
                    processCancel.Token.ThrowIfCancellationRequested();

                    Interlocked.CompareExchange(ref UnturnedDatLanguageServer.AdminPrompts[0], null, tcs);

                    if (!tcs.Task.IsCompleted)
                    {
                        _logger.LogWarning("Admin permission request timed out.");
                        return;
                    }

                    SendAdminPrivilegesResponseParams response = await tcs.Task;
                    processCancel.Token.ThrowIfCancellationRequested();
                    if (!response.Allowed)
                    {
                        _logger.LogWarning($"Denied request to {(dereg ? "deregister" : "register")} Windows disk cleanup handler.");
                        return;
                    }

                    _logger.LogInformation($"Accepted request to {(dereg ? "deregister" : "register")} Windows disk cleanup handler.");
                    try
                    {
                        lock (_pathUtil.CacheUpdateLock)
                        {
                            result = RegisterDiskCleanupHandler(dereg, hasPermission: true, out command);
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, $"Error {(dereg ? "deregistering" : "registering")} Windows disk cleanup handler.");
                        result = RegisterDiskCleanupHandlerResult.Failure;
                    }
                }
                catch (OperationCanceledException) when (processCancel.IsCancellationRequested) { }
                catch (Exception ex)
                {
                    _logger.LogError(ex, $"Error checking for permission to {(dereg ? "deregister" : "register")} Windows disk cleanup handler.");
                }
                finally
                {
                    processCancel.Dispose();
                    Interlocked.CompareExchange(ref _processCancel, null, processCancel);
                }

            }, processCancel.Token);
        }
        else if (result != RegisterDiskCleanupHandlerResult.Success)
        {
            if (result == RegisterDiskCleanupHandlerResult.AlreadyRegistered)
                _logger.LogInformation($"Windows disk cleanup handler is already {(dereg ? "deregistered" : "registered")}.");
            else
                _logger.LogError($"Error {(dereg ? "deregistering" : "registering")} Windows disk cleanup handler: {{0}}.", result);
        }
    }

    [SupportedOSPlatform("windows")]
    internal bool IsNeeded(bool dereg)
    {
        using RegistryKey? key = Registry.LocalMachine.OpenSubKey(KeyPath);
        if (dereg)
        {
            return key != null;
        }

        int version = 0;

        object? obj = key?.GetValue(DataVersionValueName);
        if (obj is IConvertible conv)
        {
            try
            {
                version = conv.ToInt32(CultureInfo.InvariantCulture);
            }
            catch
            {
                version = 0;
            }
        }

        if (version != CurrentVersion)
            return true;

        string? folderValue = key?.GetValue("Folder")?.ToString();
        string? csidlValue = key?.GetValue("CSIDL")?.ToString();

        GetFolderValues(out bool useCsidl, out string folder);
        return useCsidl != (csidlValue != null) || !string.Equals(folder, folderValue, OSPathHelper.PathComparison);
    }

    private void GetFolderValues(out bool useCsidl, out string folder)
    {
        string rootFolder = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        useCsidl = OSPathHelper.Contains(rootFolder, _cache.RootDirectory);
        folder = !useCsidl ? _cache.RootDirectory : Path.GetRelativePath(rootFolder, _cache.RootDirectory);
    } 
    

    internal enum RegisterDiskCleanupHandlerResult { Success, Failure = 1, AlreadyRegistered = -1, RequiresPermission = 2 }

    [SupportedOSPlatform("windows")]
    internal RegisterDiskCleanupHandlerResult RegisterDiskCleanupHandler(bool dereg, bool hasPermission, out string? command)
    {
        if (!IsNeeded(dereg))
        {
            command = null;
            return RegisterDiskCleanupHandlerResult.AlreadyRegistered;
        }

        bool isElevated;
        using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
        {
            WindowsPrincipal principal = new WindowsPrincipal(identity);
            isElevated = principal.IsInRole(WindowsBuiltInRole.Administrator);
        }

        string? location;
        try
        {
            location = Assembly.GetExecutingAssembly().Location;
        }
        catch
        {
            location = null;
        }

        // CSIDL_COMMON_APPDATA
        const string csidl = "dword:00000023";
        bool useCsidl = false;
        string folder = string.Empty;
        if (!dereg)
        {
            GetFolderValues(out useCsidl, out folder);
        }

        // DDEVCF_DOSUBDIRS | DDEVCF_REMOVEHIDDEN | DDEVCF_DONTSHOWIFZERO
        const string flags = "dword:00000031";

        string tempPath = Path.Combine(Path.GetDirectoryName(location)!, "disk-cleanup-handler.reg");
        using (StreamWriter writer = new StreamWriter(tempPath, Encoding.ASCII, new FileStreamOptions
        {
            Access = FileAccess.Write,
            Share = FileShare.ReadWrite,
            Mode = FileMode.Create,
            Options = FileOptions.SequentialScan
        }))
        {
            // DataDrivenCleaner
            // https://learn.microsoft.com/en-us/windows/win32/lwef/disk-cleanup#using-the-datadrivencleaner-object
            writer.WriteLine("Windows Registry Editor Version 5.00");
            writer.WriteLine();
            if (dereg)
            {
                writer.WriteLine($@"[-HKEY_LOCAL_MACHINE\{KeyPath}]");
            }
            else
            {
                writer.WriteLine($@"[HKEY_LOCAL_MACHINE\{KeyPath}]");
                writer.WriteLine("@=\"{C0E13E61-0CC6-11d1-BBB6-0060978B2AE6}\"");
                if (useCsidl)
                {
                    writer.WriteLine($"\"CSIDL\"={csidl}");
                }

                writer.WriteLine($"\"Folder\"={GetRegExpandSzFormat(folder)}");
                writer.WriteLine($"\"FileList\"={GetRegExpandSzFormat(@"*.toc|*.unity3d|*.bin|*.udatproj")}");
                writer.WriteLine($"\"Description\"={GetRegExpandSzFormat(Properties.Resources.WindowsDiskCleanup_Description)}");
                writer.WriteLine($"\"Display\"={GetRegExpandSzFormat(Properties.Resources.WindowsDiskCleanup_Display)}");
                writer.WriteLine($"\"Flags\"={flags}");
                if (File.Exists(location))
                {
                    writer.WriteLine($"\"IconPath\"={GetRegExpandSzFormat(location + ",0")}");
                }

                writer.WriteLine("\"Priority\"=dword:00000000");
                writer.WriteLine($"\"{DataVersionValueName}\"=dword:{CurrentVersion:x8}");
            }
        }

        string args = $"import \"{tempPath}\"";

        string windowsPath = Environment.GetFolderPath(Environment.SpecialFolder.System);
        string regExePath = Path.Combine(windowsPath, "reg.exe");
        if (!File.Exists(regExePath))
        {
            _logger.LogWarning($"Unable to find reg.exe tool at {{0}} while trying to {(dereg ? "deregister" : "register")} windows disk cleanup handler.", regExePath);
            command = null;
            return RegisterDiskCleanupHandlerResult.Failure;
        }

        regExePath = $"\"{regExePath}\"";

        command = regExePath + " " + args;

        if (!hasPermission && !isElevated)
        {
            return RegisterDiskCleanupHandlerResult.RequiresPermission;
        }

        _logger.LogInformation(
            "The following command is about to run: '{0}', which requires elevated permissions. A prompt will appear soon.",
            command
        );

        /*
         * Note this will prompt with a 'Registry Editor wants to modify your PC' message.
         */
        using Process? p = Process.Start(new ProcessStartInfo(regExePath, args)
        {
            // run with elevated privileges
            Verb = "runas",
            UseShellExecute = true
        });

        if (p == null)
        {
            _logger.LogWarning($"Unable to start reg.exe tool while trying to {(dereg ? "deregister" : "register")} windows disk cleanup handler.");
            return RegisterDiskCleanupHandlerResult.Failure;
        }

        if (!p.WaitForExit(TimeSpan.FromSeconds(5)))
        {
            _logger.LogWarning($"Timeout (5s) waiting for reg.exe tool while trying to {(dereg ? "deregister" : "register")} windows disk cleanup handler.");
            try
            {
                p.Kill();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to stop reg.exe tool after timeout.");
            }
            return RegisterDiskCleanupHandlerResult.Failure;
        }

        File.Delete(tempPath);

        if (p.ExitCode != 0)
        {
            _logger.LogWarning(
                $"reg.exe tool failed (code {0}) while trying to {(dereg ? "deregister" : "register")} windows disk cleanup handler. It's possible permission was denied.",
                "0x" + p.ExitCode.ToString("x8")
            );
            return RegisterDiskCleanupHandlerResult.Failure;
        }

        _logger.LogInformation($"Successfully {(dereg ? "deregistered" : "registered")} cache folder for disk cleanup.");
        return RegisterDiskCleanupHandlerResult.Success;
    }

    private static string GetRegExpandSzFormat(string str)
    {
        ReadOnlySpan<byte> bytes = MemoryMarshal.Cast<char, byte>(str.AsSpan());
        return string.Create(12 + (bytes.Length * 3), bytes, (span, bytes) =>
        {
            "hex(2):".AsSpan().CopyTo(span);
            int index = 7;
            for (int i = 0; i < bytes.Length; ++i)
            {
                WriteByte(bytes[i], span, ref index);
                span[index] = ',';
                ++index;
            }
            "00,00".AsSpan().CopyTo(span.Slice(index));
        });

        static void WriteByte(byte b, Span<char> span, ref int index)
        {
            int nibl = (b & 0xF0) >> 4;
            span[index] = nibl > 9 ? (char)(nibl + 87) : (char)(nibl + 48);
            nibl = b & 0xF;
            span[index + 1] = nibl > 9 ? (char)(nibl + 87) : (char)(nibl + 48);
            index += 2;
        }
    }

    public void Dispose()
    {
        _observerHandle?.Dispose();
        CancellationTokenSource? cts = Interlocked.Exchange(ref _processCancel, null);
        if (cts != null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }
}