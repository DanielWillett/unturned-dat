using System.Text;
using UnturnedDat.Data;
using UnturnedDat.Data.Parsing;
using UnturnedDat.Data.Properties;
using UnturnedDat.Data.Spec;
using UnturnedDat.Data.Values;
using UnturnedDat.Data.Values.Expressions;
using UnturnedDat.Tests.Assets;

namespace UnturnedDat.Tests.Expressions;

[TestFixture]
public class ParserAndFormatterTests
{
    private IParsingServices _parsingServices;
    private DatProperty _ownerProperty;

    [OneTimeSetUp]
    public void Setup()
    {
        _parsingServices = AssetSpecDatabase.FromOffline().ReadContext.ParsingServices;

        DatFileType fileType = DatFileType.CreateFileType(
            new QualifiedType("SDG.Unturned.ItemAsset, Assembly-CSharp", true),
            true,
            default,
            null,
            _parsingServices.Database.ReadContext
        );

        _ownerProperty = DatProperty.Create("Property", fileType, default, SpecPropertyContext.Property);

        TestHelpers.AddRootPropertyForTest(fileType, SpecPropertyContext.Property, _ownerProperty);

        ((AssetSpecDatabase)_parsingServices.Database).AddTypeForTest(fileType);
    }
    

    [OneTimeTearDown]
    public void TearDown()
    {
        (_parsingServices as IDisposable)?.Dispose();
    }
    

    [Test]
    [TestCase(@"CAT(())")]
    [TestCase(@"ABS(1)")]
    [TestCase(@"ABS(-1)")]
    [TestCase(@"ABS(@Property)")]
    [TestCase(@"ABS(@(Property))")]
    [TestCase(@"ABS(@(SDG.Unturned.ItemAsset, Assembly-CSharp::Property))")]
    [TestCase(@"ABS(@($prop$::SDG.Unturned.ItemAsset, Assembly-CSharp::Property))")]
    [TestCase(@"CAT(str (ing with space))")]
    [TestCase(@"CAT((str) (ing with space))")]
    [TestCase(@"REP((base stri\\g) \\ n)")]
    [TestCase(@"REP((base stri\\g) (\\) (n))")]
    [TestCase(@"REP(=CAT(=CAT(a b c) b) \\ n)")]
    [TestCase(@"REP(=CAT(=CAT((a) (b) (c)) (b)) (\\) (n))")]
    [TestCase(@"ABS(3f)")]
    [TestCase(@"ABS(3d)")]
    [TestCase(@"ABS(3ul)")]
    [TestCase(@"ABS(3u)")]
    [TestCase(@"ABS(3l)")]
    [TestCase(@"ABS(3)")]
    [TestCase(@"ABS((3f))")]
    [TestCase(@"ABS((3d))")]
    [TestCase(@"ABS((3ul))")]
    [TestCase(@"ABS((3u))")]
    [TestCase(@"ABS((3l))")]
    [TestCase(@"ABS((3))")]
    public unsafe void ConsistancyTest(string input)
    {
        DataRefs.NilDataRefContext c;
#if NET7_0_OR_GREATER
        using ExpressionNodeParser<DataRefs.NilDataRefContext> parser = new ExpressionNodeParser<DataRefs.NilDataRefContext>(input, _ownerProperty, _parsingServices, ref c, false);
#else
        using ExpressionNodeParser<DataRefs.NilDataRefContext> parser = new ExpressionNodeParser<DataRefs.NilDataRefContext>(input, _ownerProperty, _parsingServices, &c, false);
#endif

        IExpressionNode node = parser.Parse<double>();
        Assert.That(node, Is.AssignableTo<IFunctionExpressionNode>());

        StringBuilder sb = new StringBuilder();
        ExpressionNodeFormatter formatter = new ExpressionNodeFormatter(sb);

        formatter.WriteExpression((IFunctionExpressionNode)node);

        string str = sb.ToString();
        Console.WriteLine(str);

#if NET7_0_OR_GREATER
        using ExpressionNodeParser<DataRefs.NilDataRefContext> parser2 = new ExpressionNodeParser<DataRefs.NilDataRefContext>(input, _ownerProperty, _parsingServices, ref c, false);
#else
        using ExpressionNodeParser<DataRefs.NilDataRefContext> parser2 = new ExpressionNodeParser<DataRefs.NilDataRefContext>(input, _ownerProperty, _parsingServices, &c, false);
#endif

        IExpressionNode node2 = parser2.Parse<double>();

        Assert.That(node2, Is.EqualTo(node));
    }
}