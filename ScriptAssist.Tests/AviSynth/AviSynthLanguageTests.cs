using System.Diagnostics.CodeAnalysis;
using HanumanInstitute.ScriptAssist.AviSynth;
using Xunit;

namespace HanumanInstitute.ScriptAssist.Tests.AviSynth;

using static AssistHarness;

[SuppressMessage("Usage", "xUnit1051:Calls to methods which accept CancellationToken should use TestContext.Current.CancellationToken")]
public class AviSynthLanguageTests
{
    private static readonly IReadOnlyList<Symbol> ClipFilters =
    [
        new("Crop", ["clip", "int [left]", "int [top]"]),
        new("Width", ["clip"]),
        new("BlankClip", ["int [width]"])
    ];

    [Fact]
    public void Analyze_GlobalAssignment_Completes()
    {
        const string text = "global foo = last\nfo";

        var reply = AvsService().Analyze(text, text.Length, []);

        Assert.Contains(reply.Items, x => x.InsertionText == "foo");
    }

    [Fact]
    public void Hover_AviSynthHeaderTypeWords_AreSilent()
    {
        var conversion = new Symbol("String", ["val"]);
        var clip = new Symbol("Clip", ["clip"]);
        const string text = """
            function Foo(clip C, string "Preset") {
                return C
            }
            """;

        var stringHover = AvsService().Analyze(text, text.IndexOf("string", StringComparison.Ordinal) + 1,
            [conversion, clip]).Hover;
        var clipType = AvsService().Analyze(text, text.IndexOf("clip", StringComparison.Ordinal) + 1, [conversion, clip])
            .Hover;
        var parameter = AvsService().Analyze(text, text.IndexOf("C,", StringComparison.Ordinal), [conversion, clip]).Hover;

        Assert.Null(stringHover);
        Assert.Null(clipType);
        Assert.Null(parameter);
    }

    [Fact]
    public void Hover_AviSynthConversionCall_ShowsSignature()
    {
        var conversion = new Symbol("String", ["val"]);
        const string text = "n = String(5)";

        var hover = AvsService().Analyze(text, text.IndexOf("String", StringComparison.Ordinal) + 1, [conversion]).Hover;

        Assert.NotNull(hover);
        Assert.Contains("String(", hover.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Hover_Property_ShowsInternal()
    {
        var height = new Symbol("Height", ["clip"]);
        const string text = "last.Height";

        var hover = AvsService().Analyze(text, text.Length, [height]).Hover;

        Assert.NotNull(hover);
        Assert.Contains("Height", hover.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Analyze_Last_OffersClipTakingFilters()
    {
        var crop = new Symbol("Crop", ["clip", "int [left]", "int [top]"]);
        var blank = new Symbol("BlankClip", ["int [width]"]);
        const string text = "last.";

        var reply = AvsService().Analyze(text, text.Length, [crop, blank]);

        Assert.Contains(reply.Items, x => x.InsertionText == "Crop");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "BlankClip");
    }

    [Fact]
    public void Analyze_UnknownIdentifierDot_IsSilent()
    {
        var crop = new Symbol("Crop", ["clip", "int [left]"]);

        var reply = AvsService().Analyze("foo.", 4, [crop]);

        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "Crop");
    }

    [Theory]
    [InlineData("""
        function Foo(clip C, int "amount") {
            C.
        """, TestDisplayName = "Analyze_FunctionParameter_OffersClipFilters")]
    [InlineData("""
        src = last
        function Foo(clip C) {
            src.
        """, TestDisplayName = "Analyze_ScriptName_VisibleInsideFunction")]
    [InlineData("""
        function Foo(clip C) {
            global g = C
        }
        g.
        """, TestDisplayName = "Analyze_GlobalInsideFunction_LiftsClip")]
    [InlineData("""
        function Foo(clip clp, \
            int "n")
        {
            clp = Default(clp, last)
            clp.
        """, TestDisplayName = "Analyze_TrailingHeaderContinuation_KeepsClip")]
    [InlineData("""
        function Foo(clip C,
        \ int "n")
        {
            C.
        """, TestDisplayName = "Analyze_LeadingHeaderContinuation_KeepsClip")]
    [InlineData("""
        function Foo(clip C)
        function Bar(clip D) {
            D.
        """, TestDisplayName = "Analyze_HeaderWithoutBrace_DoesNotCaptureNextFunction")]
    [InlineData("""
        src = last.Crop(0, 0, \
        2, 2)
        src.
        """, TestDisplayName = "Analyze_ContinuedAssignment_KeepsClipType")]
    [InlineData("src = true ? last : last.Crop(0, 0, 2, 2)\nsrc.", TestDisplayName = "Analyze_TernaryAssignment_KeepsClipType")]
    [InlineData("src = (FrameDouble ? Interleave(last, last) : last)\nsrc.", TestDisplayName = "Analyze_ParenthesizedTernary_KeepsClipType")]
    [InlineData("""
        path = "movie.mkv"
        clip = BlankClip()
        clip.
        """, TestDisplayName = "Analyze_AssignmentAfterString_StillBindsClip")]
    [InlineData("""
        path =
        clip = BlankClip()
        clip.
        """, TestDisplayName = "Analyze_AssignmentAfterUnfinishedString_StillBindsClip")]
    [InlineData("""
        function F(clip c) { source = c
        source.
        """, TestDisplayName = "Analyze_AssignmentAfterOpeningBrace_Binds")]
    [InlineData("""
        function F(clip c) { global source = c }
        source.
        """, TestDisplayName = "Analyze_SameLineClosingBrace_DoesNotCaptureAssignment")]
    public void Analyze_ClipValue_OffersClipFilters(string text)
    {
        var reply = AvsService().Analyze(text, text.Length, ClipFilters);

        Assert.Contains(reply.Items, x => x.InsertionText == "Crop");
    }

    [Fact]
    public void Hover_FunctionParameter_ShowsClip()
    {
        var crop = new Symbol("Crop", ["clip", "int [left]"]);
        var width = new Symbol("Width", ["clip"]);
        const string text = """
            function Foo(clip C, int "amount") {
                C.
            """;
        var hoverAt = text.LastIndexOf('C');

        var hover = AvsService().Analyze(text, hoverAt, [crop, width]).Hover;

        Assert.NotNull(hover);
        Assert.Equal("clip", hover.Text);
    }

    [Theory]
    [InlineData("""
        function Foo(clip C) {
            nw = C.Width()
            nw.
        """, TestDisplayName = "Analyze_AssignedWidthCall_DoesNotOfferClipFilters")]
    [InlineData("""
        function Foo(clip C) {
            inner = C
            return inner
        }
        C.
        """, TestDisplayName = "Analyze_ClosedFunctionParameter_DoesNotLeak")]
    [InlineData("""
        function Foo(clip C) {
            inner = C
            return inner
        }
        inner.
        """, TestDisplayName = "Analyze_ClosedFunctionLocal_DoesNotLeak")]
    [InlineData("""
        function Foo(clip C) {
            n = C.Width
            n.
        """, TestDisplayName = "Analyze_AssignedWidthProperty_DoesNotOfferClipFilters")]
    [InlineData("""
        function Foo(clip C)
        function Bar(clip D) {
            return D
        }
        C.
        """, TestDisplayName = "Analyze_HeaderWithoutBrace_DoesNotLeakParameter")]
    [InlineData("""
        source = BlankClip()
        result = source.Width[0]
        result.
        """, TestDisplayName = "Analyze_IndexedWidth_DoesNotKeepClipType")]
    public void Analyze_OtherValue_OmitsClipFilters(string text)
    {
        var reply = AvsService().Analyze(text, text.Length, ClipFilters);

        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "Crop");
    }

    [Fact]
    public void Bind_DeeplyNestedDefault_ReturnsWithoutUnboundedWork()
    {
        var inner = "last";
        for (var i = 0; i < 1200; i++)
        {
            inner = "Default(" + inner + ", last)";
        }
        var text = "x = " + inner + "\n";

        var bindings = new AviSynthLanguage().Bind(text, [], CancellationToken.None);

        Assert.True(bindings.Names.ContainsKey("x"));
    }

    [Fact]
    public void Insight_FunctionHeader_IsSilent()
    {
        var crop = new Symbol("Crop", ["clip", "int [left]"]);
        var foo = new Symbol("Foo", ["clip C", "int n"]);
        const string text = "function Foo(clip C,";

        var insight = AvsService().Analyze(text, text.Length, [foo, crop]).Insight;

        Assert.Null(insight);
    }

    [Fact]
    public void Analyze_StarBracketCommentAndTripleQuote_StayClip()
    {
        var crop = new Symbol("Crop", ["clip", "int [left]", "int [top]"]);
        const string text = """"
            M = last
            Flow = last
            R= (Oput==O_AUTO)                               [** auto: artifact masking     *]
            \     ? (FrameDouble ? Interleave(C, SelectOdd(M)) : M)
            \ : (Oput==O_FLOW)                              [** flow: interpolation only   *]
            \     ? Flow
            \ : last
            R = Debug ? R.GScriptClip("""Skip = EMskip.AverageLuma()
            \           Subtitle("BlkSize: " + string(BlkSize)
            \           , lsp=0)""", args = "EM", Local=true) : R
            R.
            """";
        var hoverAt = text.LastIndexOf("R.", StringComparison.Ordinal);

        var reply = AvsService().Analyze(text, text.Length, [crop]);
        var hover = AvsService().Analyze(text, hoverAt, [crop]).Hover;

        Assert.Contains(reply.Items, x => x.InsertionText == "Crop");
        Assert.NotNull(hover);
        Assert.Equal("clip", hover.Text);
    }

    [Fact]
    public void Analyze_Internals_DoNotTypeAsClip()
    {
        var width = new Symbol("Width", ["clip"]);
        var crop = new Symbol("Crop", ["clip", "int [left]"]);
        const string text = "n = Width()\nn.";

        var reply = AvsService().Analyze(text, text.Length, [width, crop]);

        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "Crop");
    }

    [Fact]
    public void Analyze_BufferFunctions_AreLexedWithoutLoadingPlugins()
    {
        const string text = """
            # function Fake() {}
            /* function Fake2() {} */
            LoadPlugin("only-in-buffer.dll")
            function LocalFilter(
                clip c,
                int "amount" # argument comment
                ) { return c }
            last.LocalF
            """;

        var result = AvsService().Analyze(text, text.Length, []);

        var item = Assert.Single(result.Items);
        Assert.Equal("LocalFilter", item.InsertionText);
        Assert.Contains("amount", item.Signature);
        Assert.DoesNotContain("argument comment", item.Signature);
    }

    [Fact]
    public void Insight_BufferFunction_ShowsImplicitClip()
    {
        const string text = """
            # function Fake() {}
            /* function Fake2() {} */
            LoadPlugin("only-in-buffer.dll")
            function LocalFilter(
                clip c,
                int "amount" # argument comment
                ) { return c }
            last.LocalFilter(
            """;

        var insight = AvsService().Analyze(text, text.Length, []).Insight!;

        Assert.True(insight.ImplicitClip);
        Assert.Contains("amount", insight.Overloads[0].Signature);
    }

    [Theory]
    [InlineData("""
        function Broken(clip c,
        function Good(clip c) {
            return c
        }
        Good(
        """, TestDisplayName = "Insight_UnclosedAviSynthHeader_DoesNotHideLaterCall")]
    [InlineData("""
        function Broken(clip c,
        FUNCTION Good(clip c) {
            return c
        }
        Good(
        """, TestDisplayName = "Insight_UnclosedUppercaseHeader_DoesNotHideLaterCall")]
    public void Insight_UnclosedHeader_DoesNotHideLaterCall(string text)
    {
        var insight = AvsService().Analyze(text, text.Length, []).Insight;

        Assert.NotNull(insight);
        Assert.Equal("Good", insight.Overloads[0].Name);
    }

    [Fact]
    public void Hover_AviSynthBareParameter_PrefersLocalType()
    {
        var width = new Symbol("Width", ["clip"]);
        const string text = """
            function F(int width) {
                return width
            }
            """;

        var hover = AvsService().Analyze(text, text.LastIndexOf("width", StringComparison.OrdinalIgnoreCase) + 1,
            [width]).Hover;

        Assert.NotNull(hover);
        Assert.Equal("int", hover.Text);
    }

    [Fact]
    public void Hover_AviSynthWidthCall_ShowsInternalSignature()
    {
        var width = new Symbol("Width", ["clip"]);
        const string text = """
            function F(int width) {
                n = Width()
            }
            """;

        var hover = AvsService().Analyze(text, text.IndexOf("Width()", StringComparison.Ordinal) + 1, [width]).Hover;

        Assert.NotNull(hover);
        Assert.Equal(width.Signature, hover.Text);
    }

    [Fact]
    public void Hover_LocalFunctionCall_ShowsBufferSignature()
    {
        var native = new Symbol("Crop", ["clip", "int [left]", "int [top]"]);
        const string text = """
            function Crop(clip c, float radius) { return c }
            Crop(last, 1.0)
            """;
        var hoverAt = text.LastIndexOf("Crop", StringComparison.OrdinalIgnoreCase);

        var hover = AvsService().Analyze(text, hoverAt + 1, [native]).Hover;

        Assert.NotNull(hover);
        Assert.Contains("radius", hover.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("left", hover.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Analyze_LocalNonClipFunction_DoesNotOfferNativeOnLast()
    {
        var native = new Symbol("Crop", ["clip", "int [left]"]);
        const string text = """
            function Crop(int n) { return n }
            last.
            """;

        var reply = AvsService().Analyze(text, text.Length, [native]);

        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "Crop");
    }

    [Fact]
    public void Analyze_ClipMembers_KeepLaterClipOverload()
    {
        var noClip = new Symbol("Filter", ["int value"]);
        var takesClip = new Symbol("Filter", ["clip c", "int value"]);
        const string text = "last.";

        var reply = AvsService().Analyze(text, text.Length, [noClip, takesClip]);

        Assert.Contains(reply.Items, x => x.InsertionText == "Filter");
    }

    [Theory]
    [InlineData("clip c", true)]
    [InlineData("val v", true)]
    [InlineData("clipCount", true)]
    [InlineData("clip_array items", true)]
    [InlineData("int n", false)]
    [InlineData("int_array items", false)]
    public void Insight_BoundOverloads_RequiresCompatibleReceiver(string firstParameter, bool available)
    {
        const string text = "last.Filter(";
        var catalog = new Symbol[] { new("Filter", [firstParameter, "int amount"]) };

        var reply = AvsService().Analyze(text, text.Length, catalog);

        Assert.Equal(available, reply.Insight != null);
    }

    [Fact]
    public void Insight_UntypedClipPrefixedName_BindsExplicitFirstArgument()
    {
        const string text = "Filter(42,";
        var catalog = new Symbol[] { new("Filter", ["clipCount", "int amount"]) };

        var reply = AvsService().Analyze(text, text.Length, catalog);

        Assert.Equal(1, reply.Insight!.ActiveParameter);
    }

    [Fact]
    public void Analyze_FunctionScope_KeepsScriptOverloads()
    {
        const string text = """
            function Filter(clip c) { return c }
            function Filter(clip c, int value) { return c }
            function Other(clip c) {
                last.
            }
            """;
        var caret = text.IndexOf("last.", StringComparison.Ordinal) + "last.".Length;

        var reply = AvsService().Analyze(text, caret, []);

        Assert.Contains(reply.Items, x => x.InsertionText == "Filter");
    }

    [Theory]
    [InlineData("/* Crop(\n")]
    [InlineData("/[ Crop(\n")]
    [InlineData("[* Crop(\n")]
    public void Analyze_Comment_SuppressesCompletion(string text)
    {
        var result = AvsService().Analyze(text, text.Length, []);

        Assert.Empty(result.Items);
        Assert.Null(result.Insight);
    }

    [Theory]
    [InlineData("Crop([0),\n", TestDisplayName = "Insight_MismatchedDelimiter_ClosesCall")]
    [InlineData("""
        Crop([0)
        x = 1
        """, TestDisplayName = "Insight_MismatchedDelimiter_AllowsLaterStatement")]
    public void Insight_MismatchedDelimiter_LeavesCall(string text)
    {
        var crop = new Symbol("Crop", ["clip", "int [left]", "int [top]"]);

        var reply = AvsService().Analyze(text, text.Length, [crop]);

        Assert.Null(reply.Insight);
    }

    [Fact]
    public void Analyze_BlockCommentHole_StaysSilent()
    {
        const string text = "last = BlankClip()\n/*x";

        var reply = AvsService().Analyze(text, text.IndexOf('*'), []);

        Assert.Empty(reply.Items);
    }

    [Fact]
    public void Analyze_DoubledQuote_StaysSilent()
    {
        const string text = "last = BlankClip()\ns = \"hello\"\"world\"";
        var second = text.IndexOf("\"\"", StringComparison.Ordinal) + 1;

        var reply = AvsService().Analyze(text, second, []);

        Assert.Empty(reply.Items);
    }
}
