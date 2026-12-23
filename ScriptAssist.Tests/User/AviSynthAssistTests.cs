using System.Diagnostics.CodeAnalysis;
using HanumanInstitute.ScriptAssist.AvaloniaEdit;
using Xunit;

namespace HanumanInstitute.ScriptAssist.Tests.User;

using static AssistHarness;

[SuppressMessage("Usage", "xUnit1051:Calls to methods which accept CancellationToken should use TestContext.Current.CancellationToken")]
public class AviSynthAssistTests
{
    private static readonly IReadOnlyList<Symbol> Mixed =
    [
        new("F", ["int [width]", "string [name]"]),
        new("F", ["clip [source]", "int [height]"])
    ];

    private static readonly IReadOnlyList<Symbol> Crop =
    [
        new("Crop", ["clip", "int [left]", "int [top]"])
    ];

    private static readonly IReadOnlyList<Symbol> Nested =
    [
        new("Crop", ["clip", "int [left]", "int [top]"]),
        new("BlankClip", ["clip", "int [length]", "int [width]"])
    ];

    [Fact]
    public void Insight_MixedOverloads_SkipClipPerSignature()
    {
        const string empty = "F(";
        const string afterInt = "F(10,";

        var atOpen = AvsService().Analyze(empty, empty.Length, Mixed).Insight!;
        var afterValue = AvsService().Analyze(afterInt, afterInt.Length, Mixed).Insight!;

        Assert.Contains("width", atOpen.SelectedParameter(0), StringComparison.Ordinal);
        Assert.DoesNotContain("name", atOpen.SelectedParameter(0), StringComparison.Ordinal);
        Assert.Contains("height", atOpen.SelectedParameter(1), StringComparison.Ordinal);
        Assert.Contains("name", afterValue.SelectedParameter(0), StringComparison.Ordinal);
    }

    [Fact]
    public void Complete_MixedOverloads_OffersNonClipName()
    {
        const string text = "F(";

        var reply = AvsService().Analyze(text, text.Length, Mixed);

        Assert.Contains(reply.Items, x => x.InsertionText == "width=");
        Assert.Contains(reply.Items, x => x.InsertionText == "height=");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "source=");
    }

    [Fact]
    public void Complete_MixedOverloadsAfterInt_OffersRemainingName()
    {
        const string text = "F(10,";

        var reply = AvsService().Analyze(text, text.Length, Mixed);

        Assert.Contains(reply.Items, x => x.InsertionText == "name=");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "width=");
    }

    [Fact]
    public void Complete_GlobalAssignmentWithLocalParameter_KeepsLocalClip()
    {
        const string text = """
            function Probe(clip source) {
                global SOURCE = 1
                alias = source
                alias.
            }
            """;
        var caret = text.IndexOf("alias.", StringComparison.Ordinal) + "alias.".Length;

        var reply = AvsService().Analyze(text, caret, Crop);

        Assert.Contains(reply.Items, x => x.InsertionText == "Crop");
    }

    [Theory]
    [InlineData("Crop((10),", TestDisplayName = "Insight_ParenthesizedNumber_IsNotClip")]
    [InlineData("Crop((\"text\"),", TestDisplayName = "Insight_ParenthesizedString_MapsFirstArgument")]
    [InlineData("Crop(\"a\" + \"b\",", TestDisplayName = "Insight_ConcatenatedString_MapsFirstArgument")]
    public void Insight_NonClipArgument_MapsFirstArgument(string text)
    {
        var insight = AvsService().Analyze(text, text.Length, Crop).Insight!;

        Assert.Contains("top", insight.SelectedParameter(), StringComparison.Ordinal);
        Assert.DoesNotContain("[left]", insight.SelectedParameter(), StringComparison.Ordinal);
    }

    [Fact]
    public void Complete_ParenthesizedNumber_OffersRemainingName()
    {
        const string text = "Crop((10),";

        var reply = AvsService().Analyze(text, text.Length, Crop);

        Assert.Contains(reply.Items, x => x.InsertionText == "top=");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "left=");
    }

    [Fact]
    public void Insight_ParenthesizedClip_MapsFirstArgument()
    {
        const string text = "Crop((last + last),";

        var insight = AvsService().Analyze(text, text.Length, Crop).Insight!;

        Assert.Contains("left", insight.SelectedParameter(), StringComparison.Ordinal);
        Assert.DoesNotContain("[top]", insight.SelectedParameter(), StringComparison.Ordinal);
    }

    [Fact]
    public void Complete_ParenthesizedClip_OffersFirstCropName()
    {
        const string text = "Crop((last + last),";

        var reply = AvsService().Analyze(text, text.Length, Crop);

        Assert.Contains(reply.Items, x => x.InsertionText == "left=");
    }

    [Fact]
    public void Insight_NestedInner_TracksBlankClip()
    {
        const string text = "Crop(BlankClip(100,";

        var insight = AvsService().Analyze(text, text.Length, Nested).Insight!;

        Assert.Equal("BlankClip", insight.Overloads[0].Name);
        Assert.Contains("width", insight.SelectedParameter(), StringComparison.Ordinal);
        Assert.DoesNotContain("[left]", insight.SelectedParameter(), StringComparison.Ordinal);
    }

    [Fact]
    public void Complete_NestedInner_OffersBlankClipNames()
    {
        const string text = "Crop(BlankClip(100,";

        var reply = AvsService().Analyze(text, text.Length, Nested);

        Assert.Contains(reply.Items, x => x.InsertionText == "width=");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "left=");
    }

    [Theory]
    [InlineData("Crop(BlankClip(),", TestDisplayName = "Insight_NestedAfterClose_MapsInnerAsClip")]
    [InlineData("Crop((BlankClip()),", TestDisplayName = "Insight_NestedParenthesizedCall_MapsAsClip")]
    public void Insight_NestedClipArgument_MapsAsClip(string text)
    {
        var insight = AvsService().Analyze(text, text.Length, Nested).Insight!;

        Assert.Equal("Crop", insight.Overloads[0].Name);
        Assert.Contains("left", insight.SelectedParameter(), StringComparison.Ordinal);
        Assert.DoesNotContain("[top]", insight.SelectedParameter(), StringComparison.Ordinal);
    }

    [Fact]
    public void Complete_NestedAfterClose_OffersCropNames()
    {
        const string text = "Crop(BlankClip(),";

        var reply = AvsService().Analyze(text, text.Length, Nested);

        Assert.Contains(reply.Items, x => x.InsertionText == "left=");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "width=");
    }

    [Fact]
    public void Insight_BoundOuterNestedCall_MapsInnerAsLeft()
    {
        const string text = "last.Crop(BlankClip(),";

        var insight = AvsService().Analyze(text, text.Length, Nested).Insight!;

        Assert.Equal("Crop", insight.Overloads[0].Name);
        Assert.True(insight.ImplicitClip);
        Assert.Contains("top", insight.SelectedParameter(), StringComparison.Ordinal);
        Assert.DoesNotContain("[left]", insight.SelectedParameter(), StringComparison.Ordinal);
    }

    [Fact]
    public void Insight_EqualsInsideString_StaysPositional()
    {
        const string text = "Crop(\"a=b\"";

        var insight = AvsService().Analyze(text, text.Length, Crop).Insight!;

        Assert.Contains("left", insight.SelectedParameter(), StringComparison.Ordinal);
    }

    [Fact]
    public void Insight_GroupedScalar_SkipsImplicitClip()
    {
        const string grouped = "Crop((1 + 2),";
        const string mixed = "Crop(1.5 + (2),";

        var afterGrouped = AvsService().Analyze(grouped, grouped.Length, Crop).Insight!;
        var afterMixed = AvsService().Analyze(mixed, mixed.Length, Crop).Insight!;

        Assert.Contains("top", afterGrouped.SelectedParameter(), StringComparison.Ordinal);
        Assert.DoesNotContain("[left]", afterGrouped.SelectedParameter(), StringComparison.Ordinal);
        Assert.Contains("top", afterMixed.SelectedParameter(), StringComparison.Ordinal);
        Assert.DoesNotContain("[left]", afterMixed.SelectedParameter(), StringComparison.Ordinal);
    }

    [Fact]
    public void Hover_GroupedInt_ShowsInt()
    {
        const string text = "n = (1 + 2)\nn";

        var hover = AvsService().Analyze(text, text.Length, Crop).Hover;

        Assert.Equal("int", hover?.Text);
    }

    [Theory]
    [InlineData("x=\"c:\\\"\nx", TestDisplayName = "Hover_StringEndingInBackslash_ShowsStringType")]
    [InlineData("x=\"text\"\nx", TestDisplayName = "Hover_StringAssignment_ShowsStringType")]
    [InlineData("x=\"why?last:1\"\nx", TestDisplayName = "Hover_StringWithQuestion_ShowsStringType")]
    [InlineData("x=(\"(\")\nx", TestDisplayName = "Hover_ParenthesizedQuote_ShowsStringType")]
    public void Hover_StringExpression_ShowsString(string text)
    {
        var hover = AvsService().Analyze(text, text.Length, Crop).Hover;

        Assert.Equal("string", hover?.Text);
    }

    [Fact]
    public void Insight_ScalarArithmetic_SkipsImplicitClip()
    {
        const string added = "Crop(10 + 20,";
        const string width = "Crop(Width() + 2,";

        var afterAdd = AvsService().Analyze(added, added.Length, Crop).Insight!;
        var afterWidth = AvsService().Analyze(width, width.Length, Crop).Insight!;

        Assert.Contains("top", afterAdd.SelectedParameter(), StringComparison.Ordinal);
        Assert.DoesNotContain("[left]", afterAdd.SelectedParameter(), StringComparison.Ordinal);
        Assert.Contains("top", afterWidth.SelectedParameter(), StringComparison.Ordinal);
        Assert.DoesNotContain("[left]", afterWidth.SelectedParameter(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("x=1.5 + 2\nx", TestDisplayName = "Hover_FloatPlusInt_ShowsFloat")]
    [InlineData("x=2 + 1.5\nx", TestDisplayName = "Hover_IntPlusFloat_ShowsFloat")]
    public void Hover_MixedNumbers_ShowsFloat(string text)
    {
        var hover = AvsService().Analyze(text, text.Length, Crop).Hover;

        Assert.Equal("float", hover?.Text);
    }

    [Fact]
    public void Complete_IntReceiver_OmitsClipMembers()
    {
        const string text = "x=1\nx.";

        var reply = AvsService().Analyze(text, text.Length, Crop);

        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "Crop");
    }

    [Fact]
    public void Hover_IntReceiverMember_IsSilent()
    {
        const string text = "x=1\nx.Crop";

        var hover = AvsService().Analyze(text, text.Length, Crop).Hover;

        Assert.Null(hover);
    }

    [Fact]
    public void Insight_IntReceiverCall_IsSilent()
    {
        const string text = "x=1\nx.Crop(";

        var insight = AvsService().Analyze(text, text.Length, Crop).Insight;

        Assert.Null(insight);
    }

    [Fact]
    public void Complete_PathEndingInBackslash_KeepsClip()
    {
        const string text = "c = ImageSource(\"C:\\pics\\\", 0, 10)\nc.";

        var reply = AvsService().Analyze(text, text.Length, Crop);

        Assert.Contains(reply.Items, x => x.InsertionText == "Crop");
    }

    [Fact]
    public void Hover_MemberNamedLikeLocal_StaysSilent()
    {
        const string text = "x = 3\nlast.x";

        var reply = AvsService().Analyze(text, text.Length, Crop);

        Assert.Null(reply.Hover);
    }

    [Fact]
    public void Insight_LambdaNamedArgument_AdvancesParameter()
    {
        IReadOnlyList<Symbol> native = [new("Foo", ["clip c", "int \"radius\"", "float \"lambda\"", "int \"mode\""])];
        const string text = "Foo(last, lambda=0.5, 3, ";

        var reply = AvsService().Analyze(text, text.Length, native);

        Assert.Equal(3, reply.Insight!.ActiveParameter);
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "lambda=");
    }

    [Fact]
    public void Insight_LambdaHeaderParameter_SplitsParameters()
    {
        const string text = "function Foo(clip c, float lambda, int mode) { return c }\nFoo(";

        var insight = AvsService().Analyze(text, text.Length, []).Insight;

        Assert.Equal(["clip c", "float lambda", "int mode"], insight!.Overloads[0].Parameters!);
    }

    [Fact]
    public void Insight_CallOnGroupedExpression_DoesNotUseRootOverload()
    {
        const string text = "(last + last).Crop(";

        var insight = AvsService().Analyze(text, text.Length, Crop).Insight;

        Assert.False(insight is { ImplicitClip: false });
    }

    [Fact]
    public void Complete_ExistingNamedArgument_PrefersKeywordOverLocal()
    {
        const string text = "left = 3\nCrop(last, left=4)";
        var caret = text.LastIndexOf("left", StringComparison.Ordinal) + 3;

        var reply = AvsService().Analyze(text, caret, Crop);

        Assert.Equal(SymbolKind.Keyword, Assert.Single(reply.Items, x => x.InsertionText == "left").Kind);
    }

    [Theory]
    [InlineData("last = 1\nlast")]
    [InlineData("last = 1\nx = last\nx")]
    [InlineData("function f(int last)\n{\n    last")]
    public void Hover_LastAssignedOtherValue_StaysClip(string text)
    {
        var hover = AvsService().Analyze(text, text.Length, []).Hover;

        Assert.Equal("clip", hover?.Text);
    }
}
