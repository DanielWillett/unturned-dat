using UnturnedDat.Data.Utility;

namespace UnturnedDat.Tests.Util;

[TestFixture]
public class StringHelperTests
{
    [Test]
    [TestCase("Unable to initialize Steam network authentication.", -1)]
    [TestCase("String {{n}}.", -1)]
    [TestCase("String {{0}}.", -1)]
    [TestCase("String {{{{n}}}}.", -1)]
    [TestCase("String {{{{0}}}}.", -1)]
    [TestCase("String {{{0}}}.", 0)]
    [TestCase("String {{{n}}}.", -1)]
    [TestCase("String {0}.", 0)]
    [TestCase("String {n}.", -1)]
    [TestCase("String {0}", 0)]
    [TestCase("Snap [{0}] Move [{1}] Build [{2}]", 2)]
    [TestCase("Snap [{0}] Move [{2}] Build [{1}]", 2)]
    [TestCase("Snap [{2}] Move [{1}] Build [{0}]", 2)]
    [TestCase("{0}", 0)]
    [TestCase("{0}{1}", 1)]
    [TestCase("{1}{0}", 1)]
    [TestCase("String {0:N2}", 0)]
    [TestCase("{0:N2} String", 0)]
    [TestCase("{0:N2}", 0)]
    [TestCase("{0:N2}{1:P}", 1)]
    [TestCase("{1:N2}{0:P}", 1)]
    public void TestGetMaxFormatArg(string str, int expected)
    {
        int max = StringHelper.GetHighestFormattingArgument(str);

        Assert.That(max, Is.EqualTo(expected));
    }

    [Test]
    public void CreateQuotedDatValue_EmptyString()
    {
        string result = StringHelper.CreateQuotedDatValue(ReadOnlySpan<char>.Empty);

        Assert.That(result, Is.EqualTo("\"\""));
    }

    [Test]
    public void CreateQuotedDatValue_OneLetterString()
    {
        string result = StringHelper.CreateQuotedDatValue("A");

        Assert.That(result, Is.EqualTo("\"A\""));
    }

    [Test]
    public void CreateQuotedDatValue_NormalString()
    {
        string result = StringHelper.CreateQuotedDatValue("Value");

        Assert.That(result, Is.EqualTo("\"Value\""));
    }

    [Test]
    public void CreateQuotedDatValue_Newline()
    {
        string result = StringHelper.CreateQuotedDatValue("\n");

        Assert.That(result, Is.EqualTo("\"\\n\""));
    }

    [Test]
    public void CreateQuotedDatValue_Tab()
    {
        string result = StringHelper.CreateQuotedDatValue("\t");

        Assert.That(result, Is.EqualTo("\"\\t\""));
    }

    [Test]
    public void CreateQuotedDatValue_ForwardSlash()
    {
        string result = StringHelper.CreateQuotedDatValue("\\");

        Assert.That(result, Is.EqualTo("\"\\\\\""));
    }

    [Test]
    public void CreateQuotedDatValue_Quote()
    {
        string result = StringHelper.CreateQuotedDatValue("\"");

        Assert.That(result, Is.EqualTo("\"\\\"\""));
    }

    [Test]
    public void CreateQuotedDatValue_Reset()
    {
        string result = StringHelper.CreateQuotedDatValue("\r");

        Assert.That(result, Is.EqualTo("\"\""));
    }

    [Test]
    public void CreateQuotedDatValue_EscapeAtEnd()
    {
        string result = StringHelper.CreateQuotedDatValue("Value\n");

        Assert.That(result, Is.EqualTo("\"Value\\n\""));
    }

    [Test]
    public void CreateQuotedDatValue_EscapeAtStart()
    {
        string result = StringHelper.CreateQuotedDatValue("\nValue");

        Assert.That(result, Is.EqualTo("\"\\nValue\""));
    }

    [Test]
    public void CreateQuotedDatValue_EscapeAtStartAndEnd()
    {
        string result = StringHelper.CreateQuotedDatValue("\nValue\n");

        Assert.That(result, Is.EqualTo("\"\\nValue\\n\""));
    }

    [Test]
    public void CreateQuotedDatValue_EscapeSideBySide()
    {
        string result = StringHelper.CreateQuotedDatValue("\n\n");

        Assert.That(result, Is.EqualTo("\"\\n\\n\""));
    }

    [Test]
    public void CreateQuotedDatValue_MultipleEscapes()
    {
        string result = StringHelper.CreateQuotedDatValue("\nHello\tWorld\"!\\\\\\\\");

        Assert.That(result, Is.EqualTo("\"\\nHello\\tWorld\\\"!\\\\\\\\\\\\\\\\\""));
    }

    [Test]
    public void CreateQuotedDatValue_RemovesReset()
    {
        string result = StringHelper.CreateQuotedDatValue("\nHello\rWorld\"!");

        Assert.That(result, Is.EqualTo("\"\\nHelloWorld\\\"!\""));
    }
}
