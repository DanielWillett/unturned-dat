using AssetsTools.NET.Extra;
using Microsoft.Extensions.Logging;
using UnturnedDat.Data;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Project;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Utility;
using UnturnedDat.Data.Values;

namespace UnturnedDat.Tests.Bundles;

[TestFixture]
//[Ignore("Slow")]
public class UnityObjectTests
{
    private IParsingServices _parsingServices;

    [SetUp]
    public async Task SetUp()
    {
        ILoggerFactory loggerFactory = LoggerFactory.Create(l => l.AddSimpleConsole());

        IAssetSpecDatabase database = AssetSpecDatabase.FromOffline(
            useInstallDir: true,
            loggerFactory: loggerFactory,
            cache: new TestCache()
        );

        StaticSourceFileWorkspaceEnvironment env = new StaticSourceFileWorkspaceEnvironment(false, new Lazy<IParsingServices>(() => _parsingServices));
        _parsingServices = new ParsingServiceProvider(
            database,
            loggerFactory,
            env,
            database.UnturnedInstallDirectory,
            new InstallationEnvironment(database, loggerFactory, env),
            new NilProjectFileProvider(database)
        );

        await database.InitializeAsync();
    }

    [TearDown]
    public void TearDown()
    {
        (_parsingServices as IDisposable)?.Dispose();
    }

    [Test]
    [Ignore("Takes forever")]
    public void TestReadUnityObjectFromBundle()
    {
        string directory = Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, "../../../Assets"));

        _parsingServices.Installation.AddSearchableDirectory(directory);
        _parsingServices.Installation.Discover();

        DatBundleAsset bundleAsset = DatBundleAsset.Create(
            "TPV_Char_Server",
            UnityObjectAssetType.Create("UnityEngine.GameObject, UnityEngine.CoreModule"),
            new DatFileType(QualifiedType.AssetBaseType, null, default),
            default
        );

        string testFile = Path.Combine(directory, "Resources", "Asset.dat");
        DiscoveredDatFile file = _parsingServices.Installation.FindFile(new Guid("260d3c7718664fd09a600e18ca3a4255")).First();

        IBundleProxy bundleProxy = file.GetBundleProxy(_parsingServices);
        Assert.That(bundleProxy, Is.Not.Null);
        Assert.That(bundleProxy, Is.Not.InstanceOf<NullBundleProxy>());

        using StaticSourceFile srcFile = StaticSourceFile.FromAssetFile(testFile, _parsingServices.Database, bundle: bundleProxy);

        FileEvaluationContext context = new FileEvaluationContext(_parsingServices, srcFile.SourceFile);

        UnityObject? unityObject = bundleProxy.GetCorrespondingAsset(bundleAsset, ref context, out bool isInconclusive);

        if (isInconclusive)
            Assert.Inconclusive();

        Assert.That(unityObject, Is.Not.Null);

        UnityTransform? transform = unityObject.Transform;

        Assert.That(transform, Is.Not.Null);

        foreach (UnityTransform child in transform)
        {
            Console.WriteLine(child);
        }
    }

    [Test]
    [Ignore("Takes forever")]
    public void TestReadUnityObjectFromCoreBundle()
    {
        if (!_parsingServices.GameDirectory.TryGetInstallDirectory(out GameInstallDir gameDir))
        {
            Assert.Inconclusive();
        }

        _parsingServices.Installation.AddSearchableDirectory(gameDir.GetFile("Bundles"));
        _parsingServices.Installation.Discover();

        DiscoveredDatFile file = _parsingServices.Installation.FindFile(
            new Guid("011d1369cd56497488827b44509b0b4b")
        ).First();

        IBundleProxy bundleProxy = file.GetBundleProxy(_parsingServices);
        Assert.That(bundleProxy, Is.Not.Null);
        Assert.That(bundleProxy, Is.Not.InstanceOf<NullBundleProxy>());

        using StaticSourceFile srcFile = StaticSourceFile.FromAssetFile(file.FilePath, _parsingServices.Database, bundle: bundleProxy);

        FileEvaluationContext context = new FileEvaluationContext(_parsingServices, srcFile.SourceFile);

        IBundleAssetType gameObjectType = UnityObjectAssetType.Create("UnityEngine.GameObject, UnityEngine.CoreModule");

        UnityObject? unityObject = bundleProxy.GetCorrespondingAsset("Resource", gameObjectType, ref context, out bool isInconclusive);

        if (isInconclusive)
            Assert.Inconclusive();

        Assert.That(unityObject, Is.Not.Null);

        UnityTransform? transform = unityObject.Transform;
        Assert.That(transform, Is.Not.Null);

        UnityTransform? model0 = transform.Find("Model_0");
        Assert.That(model0, Is.Not.Null);

        UnityTransform? foliage0 = transform.Find("Model_0/Foliage_0");
        Assert.That(foliage0, Is.Not.Null);
    }

    [Test]
    [Ignore("Requires files on tester PC.")]
    public void TestComponentTest()
    {
        const string dir = @"C:\Program Files (x86)\Steam\steamapps\workshop\content\304930\2839462324\UncreatedUI";

        if (!Directory.Exists(dir) || !_parsingServices.GameDirectory.TryGetInstallDirectory(out GameInstallDir gameDir))
        {
            Assert.Inconclusive();
        }

        _parsingServices.Installation.AddSearchableDirectory(dir);
        _parsingServices.Installation.Discover();

        DiscoveredDatFile file = _parsingServices.Installation.FindFile(
            new Guid("b7a198c054004526a331b90ec97c6d1a") // Duty UI
        ).First();

        IBundleProxy bundleProxy = file.GetBundleProxy(_parsingServices);
        Assert.That(bundleProxy, Is.Not.Null);
        Assert.That(bundleProxy, Is.Not.InstanceOf<NullBundleProxy>());

        using StaticSourceFile srcFile = StaticSourceFile.FromAssetFile(file.FilePath, _parsingServices.Database, bundle: bundleProxy);

        FileEvaluationContext context = new FileEvaluationContext(_parsingServices, srcFile.SourceFile);

        IBundleAssetType gameObjectType = UnityObjectAssetType.Create("UnityEngine.GameObject, UnityEngine.CoreModule");

        UnityObject? unityObject = bundleProxy.GetCorrespondingAsset("Effect", gameObjectType, ref context, out bool isInconclusive);

        if (isInconclusive)
            Assert.Inconclusive();


        Assert.That(unityObject, Is.Not.Null);

        UnityTransform? transform = unityObject.Transform;
        Assert.That(transform, Is.Not.Null);
        Assert.That(transform.TryGetComponent(AssetClassID.Canvas, out UnityComponent? canvasComp), Is.True);

        Assert.That(canvasComp!.TryReadProperty("m_SortingOrder", out Optional<short> value1), Is.True);
        Assert.That(value1.HasValue, Is.True);
        Assert.That(value1.Value, Is.EqualTo((short)13));

        Assert.That(canvasComp.TryReadProperty("m_GameObject.m_Name", out Optional<string> value2), Is.True);
        Assert.That(value2.HasValue, Is.True);
        Assert.That(value2.Value, Is.EqualTo("Effect"));

        UnityTransform? imageChild = transform.Find("Image");
        Assert.That(imageChild, Is.Not.Null);
        Assert.That(imageChild.TryGetComponent(AssetClassID.CanvasRenderer, out UnityComponent? imgComp), Is.True);

        Assert.That(imgComp!.TryReadProperty("m_GameObject.m_Name", out Optional<string> value4), Is.True);
        Assert.That(value4.HasValue, Is.True);
        Assert.That(value4.Value, Is.EqualTo("Image"));

        UnityTransform? labelChild = transform.Find("Image/Label");
        Assert.That(labelChild, Is.Not.Null);
        Assert.That(labelChild.TryGetComponent(AssetClassID.CanvasRenderer, out UnityComponent? lblComp), Is.True);

        Assert.That(lblComp!.TryReadProperty("m_GameObject.m_Name", out Optional<string> value6), Is.True);
        Assert.That(value6.HasValue, Is.True);
        Assert.That(value6.Value, Is.EqualTo("Label"));

    }
}

internal class TestCache : ISpecDatabaseCache
{
    public string RootDirectory => Path.Combine(Environment.CurrentDirectory, "Cache");
#if NET9_0_OR_GREATER
    public Lock RootDirectoryLock { get; } = new Lock();
#else
    public object RootDirectoryLock { get; } = new object();
#endif
    event Action<string>? ISpecDatabaseCache.RootDirectoryAboutToChange { add { } remove { } }
    event Action<string>? ISpecDatabaseCache.RootDirectoryChanged { add { } remove { } }
    public Task CacheNewFilesAsync(IAssetSpecDatabase database, CancellationToken token = default)
    {
        return Task.CompletedTask;
    }
}