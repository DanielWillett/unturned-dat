using Microsoft.Extensions.Logging;
using System.Collections.Immutable;
using UnturnedDat.Data;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Types;
using UnturnedDat.Tests.Assets;

namespace UnturnedDat.Tests.Nodes;

public class PropertyBreadcrumbLegacyTests
{
    private IParsingServices _parsingServices;
    private DatFileType _testType;
    private DatProperty _nestedA;
    private DatProperty _nestedB;

    [SetUp]
    public async Task SetUp()
    {
        ILoggerFactory loggerFactory = LoggerFactory.Create(l => l.AddSimpleConsole());
        IAssetSpecDatabase database = AssetSpecDatabase.FromOffline(loggerFactory: loggerFactory);

        _parsingServices = database.ReadContext.ParsingServices;

        _testType = DatFileType.CreateFileType(
            new QualifiedType("MyFileType, MyAssembly", true),
            false,
            default,
            null,
            database.ReadContext
        );

        #region MyCustomType, MyAssembly

        DatCustomType customTypeLegacy = new DatCustomType(
            new QualifiedType("MyCustomType, MyAssembly", true),
            null,
            default,
            _testType,
            _parsingServices
        );

        _nestedA = DatProperty.Create(
            "NestedA",
            customTypeLegacy,
            default,
            SpecPropertyContext.Property
        );
        _nestedA.Type = Int32Type.Instance;

        _nestedB = DatProperty.Create(
            "NestedB",
            customTypeLegacy,
            default,
            SpecPropertyContext.Property
        );
        _nestedB.Type = StringType.Instance;

        TestHelpers.AddRootPropertyForTest(customTypeLegacy, _nestedA);
        TestHelpers.AddRootPropertyForTest(customTypeLegacy, _nestedB);

        ((AssetSpecDatabase)database).AddTypeForTest(customTypeLegacy);

        #endregion

        DatProperty objectProperty = DatProperty.Create(
            "Object",
            _testType,
            default,
            SpecPropertyContext.Property
        );
        objectProperty.Keys = ImmutableArray.Create(new DatPropertyKey("Object", LegacyExpansionFilter.Legacy, null));
        objectProperty.Type = customTypeLegacy;

        TestHelpers.AddRootPropertyForTest(_testType, objectProperty);

        ((AssetSpecDatabase)database).AddTypeForTest(_testType);
    }

    [TearDown]
    public void TearDown()
    {
        (_parsingServices as IDisposable)?.Dispose();
    }

    public void AccessLegacyObjectPropertyFromBuilt()
    {
        const string fileContents = """
                                    Property 16
                                    Object_NestedA 4
                                    Object_NestedB Hello
                                    """;

        using StaticSourceFile openedFile = StaticSourceFile.FromAssetFile(
            "./test.dat",
            fileContents.AsMemory(),
            _parsingServices.Database,
            SourceNodeTokenizerOptions.None
        );

        IAssetSourceFile sourceFile = (IAssetSourceFile)openedFile.SourceFile;

        PropertyBreadcrumbs breadcrumbs = PropertyBreadcrumbs.Builder(out _)
            .Property("Object", LegacyExpansionFilter.Legacy)
            .Property("NestedA", LegacyExpansionFilter.Legacy)
            .Build();

        FileEvaluationContext ctx = new FileEvaluationContext(_parsingServices, sourceFile)
        {
            RootBreadcrumbs = breadcrumbs
        };

        Assert.That(ctx.TryGetTargetPropertyNodeForProperty(_nestedA, out IPropertySourceNode? sourceNode));

        Assert.That(sourceNode, Is.Not.Null);
        Assert.That(sourceNode.Key, Is.EqualTo("Object_NestedA"));
    }

    public void AccessLegacyObjectPropertyFromPropertyRef()
    {
        const string fileContents = """
                                    Property 16
                                    Object_NestedA 4
                                    Object_NestedB Hello
                                    """;

        using StaticSourceFile openedFile = StaticSourceFile.FromAssetFile(
            "./test.dat",
            fileContents.AsMemory(),
            _parsingServices.Database,
            SourceNodeTokenizerOptions.None
        );

        IAssetSourceFile sourceFile = (IAssetSourceFile)openedFile.SourceFile;

        PropertyBreadcrumbs breadcrumbs = PropertyBreadcrumbs.FromPropertyRef("Object.NestedA", out string propertyName);
        Assert.That(breadcrumbs.Length, Is.EqualTo(1));
        Assert.That(breadcrumbs[0].Property, Is.EqualTo("Object"));
        Assert.That(propertyName, Is.EqualTo("NestedA"));

        FileEvaluationContext ctx = new FileEvaluationContext(_parsingServices, sourceFile)
        {
            RootBreadcrumbs = breadcrumbs
        };

        Assert.That(ctx.TryGetTargetPropertyNodeForProperty(_nestedA, out IPropertySourceNode? sourceNode));

        Assert.That(sourceNode, Is.Not.Null);
        Assert.That(sourceNode.Key, Is.EqualTo("Object_NestedA"));
    }
}
