using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace HanumanInstitute.ScriptAssist.Tests.VapourSynth;

using static AssistHarness;

[SuppressMessage("Usage", "xUnit1051:Calls to methods which accept CancellationToken should use TestContext.Current.CancellationToken")]
public class VapourSynthLanguageTests
{
    [Theory]
    [InlineData("core.", "std")]
    [InlineData("core.std.", "Crop")]
    [InlineData("core.rife.", "RIFE")]
    [InlineData("vs.core.std.Cr", "Crop")]
    [InlineData("vs.", "core")]
    [InlineData("co", "core")]
    [InlineData("c = vs.core\nc.", "std")]
    [InlineData("c = vs.core\nc.std.", "Crop")]
    [InlineData("c = vs.get_core()\nc.rife.", "RIFE")]
    [InlineData("c = vs.core  # alias\nc.std.Cr", "Crop")]
    [InlineData("import vapoursynth as vpy\nvpy.", "core")]
    [InlineData("import vapoursynth as vpy\nvpy.core.std.", "Crop")]
    [InlineData("from vapoursynth import core as c\nc.std.", "Crop")]
    [InlineData("from vapoursynth import core\nc = core\nc.std.", "Crop")]
    public void Analyze_KnownPath_OffersExpectedMember(string text, string expected)
    {
        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == expected);
    }

    [Theory]
    [InlineData("clip = vs.core.std.BlankClip()\nclip.", TestDisplayName = "Analyze_ClipAssignment_OffersBoundPlugins")]
    [InlineData("clip = core.std.BlankClip()\nclip[0:10].", TestDisplayName = "Analyze_Slice_KeepsNodeType")]
    [InlineData("a = core.std.BlankClip()\nb = a + a\nb.", TestDisplayName = "Analyze_Add_KeepsNodeType")]
    [InlineData("def f(clip: vs.VideoNode):\n    clip.", TestDisplayName = "Analyze_Annotation_TypesParameter")]
    [InlineData("def f(clip):\n    clip.", TestDisplayName = "Analyze_ClipParameter_OffersBoundPlugins")]
    [InlineData("""
        def f(clip):
            if True:
                clip.
        """, TestDisplayName = "Analyze_IndentedBody_KeepsClipScope")]
    [InlineData("""
        class C:
            def g(self, clip):
                clip.
        """, TestDisplayName = "Analyze_ClassMethod_KeepsClipScope")]
    [InlineData("""
        clip = core.std.BlankClip(
        width=640
        )
        clip.
        """, TestDisplayName = "Analyze_MultilineCall_DoesNotTreatKeywordAsLocal")]
    [InlineData("clip: vs.VideoNode\nclip.", TestDisplayName = "Analyze_AnnotationOnlyVariable_IsTyped")]
    [InlineData("name = \"hello\nclip = core.std.BlankClip()\nclip.", TestDisplayName = "Analyze_UnterminatedString_RecoversOnNewline")]
    [InlineData("""
        def f(clip):
            result = core.std.BlankClip(
        width=640
            )
            clip.
        """, TestDisplayName = "Analyze_MultilineCallInsideFunction_KeepsScope")]
    [InlineData("""
        def outer(clip):
            def inner():
                result = clip
                result.
        """, TestDisplayName = "Analyze_NestedInnerAssignment_InfersClipType")]
    [InlineData("def f(clip): value = core.std.BlankClip(); value.", TestDisplayName = "Analyze_OneLineFunctionBody_StaysInScope")]
    [InlineData("clip = core.std.BlankClip()\n(clip).", TestDisplayName = "Analyze_ParenthesizedKnownClip_KeepsMembers")]
    [InlineData("""
        base = core.std.BlankClip()
        def f(source=base):
            source.
        """, TestDisplayName = "Analyze_ParameterDefault_InfersFromAssignedName")]
    [InlineData("""
        def f(text="a\"b") -> vs.VideoNode:
            return clip
        clip = f()
        clip.
        """, TestDisplayName = "Analyze_EscapedQuoteInDefault_KeepsReturnType")]
    [InlineData("""
        class C:
            def Apply(self, clip):
                clip.
        """, TestDisplayName = "Analyze_ClassMethodBody_KeepsClipParameter")]
    [InlineData("""
        def f():
            make = 1
            def make() -> vs.VideoNode:
                return clip
            result = make()
            result.
        """, TestDisplayName = "Analyze_LaterNestedFunction_ReplacesEarlierValue")]
    [InlineData("""
        def f():
            base = core.std.BlankClip()
            def inner(source=base):
                source.
        """, TestDisplayName = "Analyze_NestedDefault_InfersFromEnclosingAssignment")]
    [InlineData("""
        clip = core.std.BlankClip()
        class C:
            clip = 1
        clip.
        """, TestDisplayName = "Analyze_ClassBodyAssignment_DoesNotShadowModule")]
    [InlineData("""
        class C:
            def g(self):
                def make(clip) -> vs.VideoNode:
                    return clip
                result = make(clip)
                result.
        """, TestDisplayName = "Analyze_ClassMethodNestedDef_TypesResult")]
    [InlineData("""
        crop = core.std.Crop
        clip = crop(core.std.BlankClip(), 0, 0, 0, 0)
        clip.
        """, TestDisplayName = "Analyze_DirectFunctionAlias_KeepsReturnType")]
    [InlineData("""
        source = (core.std.BlankClip()
        .std.Crop(left=2))
        source.
        """, TestDisplayName = "Analyze_GroupedMultilineExpression_KeepsNodeType")]
    [InlineData("""
        source = (core.std
        .BlankClip() * 2)
        source.
        """, TestDisplayName = "Analyze_GroupedMultilineArithmetic_KeepsNodeType")]
    [InlineData("""
        clip = core.std.BlankClip()
        clip = FrameRateConverter(clip, preset="faster")
        clip.
        """, TestDisplayName = "Analyze_UnknownCallAssignment_KeepsClip")]
    [InlineData("source = core.std.BlankClip()\r# comment\rother = source\rother.", TestDisplayName = "Analyze_CarriageReturnLineComment_DoesNotSuppressRest")]
    [InlineData("""
        source = core.std.BlankClip()
        del entries[source]
        source.
        """, TestDisplayName = "Analyze_DeletedClipInSubscript_KeepsNodeType")]
    [InlineData("""
        source = core.std.BlankClip()
        for mapping[source] in things:
            pass
        source.
        """, TestDisplayName = "Analyze_LoopSubscriptTarget_KeepsNodeType")]
    [InlineData("""
        Filter = 2
        def f(clip):
            def Filter(clip) -> vs.VideoNode:
                return clip
            result = Filter(clip)
            result.
        """, TestDisplayName = "Analyze_LocalFunction_ShadowsGlobalScalar")]
    [InlineData("""
        def process(source: vs.VideoNode):
            target = source
            target.
        """, TestDisplayName = "Analyze_AssignedAnnotatedParameter_KeepsType")]
    [InlineData("""
        source = core.std.BlankClip()
        def process(source: int, other=source):
            other.
        """, TestDisplayName = "Analyze_HeaderDefault_UsesEnclosingScope")]
    [InlineData("""
        from vapoursynth import VideoNode as Node
        def process(Node: int) -> Node:
            return None
        clip = process()
        clip.
        """, TestDisplayName = "Analyze_HeaderReturnAlias_UsesEnclosingScope")]
    [InlineData("""
        def clip(clip: vs.VideoNode):
            target = clip
            target.
        """, TestDisplayName = "Analyze_ParameterSharingFunctionName_KeepsInference")]
    [InlineData("""
        clip = core.std.BlankClip()
        clip *= 2
        clip.
        """, TestDisplayName = "Analyze_MultiplyAssign_KeepsClipMembers")]
    [InlineData("(clip) = core.std.BlankClip()\nclip.", TestDisplayName = "Analyze_GroupedSingleTarget_InfersRhs")]
    [InlineData("""
        async def f():
            source = core.std.BlankClip()
            source.
        """, TestDisplayName = "Analyze_AsyncDefBody_KeepsLocals")]
    [InlineData("((clip)) = core.std.BlankClip()\nclip.", TestDisplayName = "Analyze_NestedGroupedAssignment_InfersRhs")]
    [InlineData("( (clip) ) = core.std.BlankClip()\nclip.", TestDisplayName = "Analyze_SpacedGroupedAssignment_InfersRhs")]
    [InlineData("""
        left = core.std.BlankClip()
        right = core.std.BlankClip()
        result = left if enabled else right
        result.
        """, TestDisplayName = "Analyze_ConditionalSameBranchTypes_KeepsNode")]
    [InlineData("""
        broken = (
        async def good():
            clip = core.std.BlankClip()
            clip.
        """, TestDisplayName = "Analyze_BrokenInputBeforeAsyncDef_RecoversFunction")]
    public void Analyze_NodeValue_OffersNodeMembers(string text)
    {
        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "std");
        Assert.Contains(reply.Items, x => x.InsertionText == "width");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "Crop");
    }

    [Fact]
    public void Complete_ClipMembers_SortAlphabetically()
    {
        const string text = "clip = core.std.BlankClip()\nclip.";

        var names = VsService().Analyze(text, text.Length, Vs).Items.Select(x => x.InsertionText).ToArray();

        Assert.Equal(names.Order(StringComparer.Ordinal), names);
        Assert.True(Array.IndexOf(names, "std") < Array.IndexOf(names, "width"));
    }

    [Fact]
    public void Analyze_StatementStart_DoesNotLeakCatalogFunctions()
    {
        var reply = VsService().Analyze("Cr", 2, Vs);

        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "Crop");
    }

    [Fact]
    public void Analyze_ChainAfterCall_OffersBoundPlugin()
    {
        const string text = "clip = core.std.BlankClip()\nclip.std.Crop(0, 0, 2, 2).std.";

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "Crop");
    }

    [Theory]
    [InlineData("def f(clip):\n    return clip\nclip.", TestDisplayName = "Analyze_FunctionParameter_DoesNotLeak")]
    [InlineData("""
        class C:
            def g(self, clip):
                return clip
        clip.
        """, TestDisplayName = "Analyze_AfterClassMethod_DoesNotLeakClip")]
    [InlineData("super = core.svp1.Super()\nsuper.", TestDisplayName = "Analyze_MultiKeyReturn_StaysUnknown")]
    [InlineData("""
        def f():
            from vapoursynth import core as local
            local.std.BlankClip()
        local.
        """, TestDisplayName = "Analyze_ScopedCoreAlias_DoesNotLeak")]
    [InlineData("""
        def f(clip): value = 1; leak = core.std.BlankClip()
        leak.
        """, TestDisplayName = "Analyze_OneLineFunctionLocal_DoesNotLeak")]
    [InlineData("""
        clip = core.std.BlankClip()
        clip, value = other
        clip.
        """, TestDisplayName = "Analyze_Unpacking_OverwritesExistingTypes")]
    [InlineData("""
        source = core.std.BlankClip()
        result = not source
        result.
        """, TestDisplayName = "Analyze_NotExpression_IsNotVideoNode")]
    [InlineData("""
        source = core.std.BlankClip()
        result = source is source
        result.
        """, TestDisplayName = "Analyze_IdentityExpression_IsNotVideoNode")]
    [InlineData("""
        source = core.std.BlankClip()
        result = source.width[0]
        result.
        """, TestDisplayName = "Analyze_IndexedWidth_DoesNotKeepClipType")]
    [InlineData("""
        source = core.std.BlankClip()
        result = source.unknown[0]
        result.
        """, TestDisplayName = "Analyze_IndexedUnknownMember_DoesNotKeepClipType")]
    [InlineData("""
        source = core.std.BlankClip()
        other = source
        source = other = 3
        other.
        """, TestDisplayName = "Analyze_ChainedRebinding_InvalidatesNodeType")]
    [InlineData("""
        source = core.std.BlankClip()
        del source
        source.
        """, TestDisplayName = "Analyze_DeletedName_InvalidatesNodeType")]
    [InlineData("""
        source = core.std.BlankClip()
        for source in items:
            pass
        source.
        """, TestDisplayName = "Analyze_LoopTarget_InvalidatesNodeType")]
    [InlineData("""
        source = core.std.BlankClip()
        def f():
            source: int
            del source
            source.
        """, TestDisplayName = "Analyze_DeletedLocal_ShadowsOuterBinding")]
    [InlineData("""
        source = core.std.BlankClip()
        (source, other) = get_pair()
        source.
        """, TestDisplayName = "Analyze_ParenthesizedUnpacking_InvalidatesType")]
    [InlineData("""
        source = core.std.BlankClip()
        source, *other = get_pair()
        source.
        """, TestDisplayName = "Analyze_StarredUnpacking_InvalidatesType")]
    [InlineData("""
        source = core.std.BlankClip()
        try:
            pass
        except Exception as source:
            source.
        """, TestDisplayName = "Analyze_ExceptAlias_InvalidatesPreviousType")]
    [InlineData("""
        async def f():
            source = core.std.BlankClip()
        source.
        """, TestDisplayName = "Analyze_AsyncDef_DoesNotLeakLocals")]
    [InlineData("""
        left = core.std.BlankClip()
        result = left if enabled else 1
        result.
        """, TestDisplayName = "Analyze_ConditionalMixedBranchTypes_StaysUnknown")]
    [InlineData("""
        import os
        src = os.path.join(base, "Motion Estimation Torture Clip.avi")
        src.
        """, TestDisplayName = "Analyze_OsPathJoin_IsString")]
    [InlineData("""
        async def load() -> vs.VideoNode:
            return core.std.BlankClip()
        result = load()
        result.
        """, TestDisplayName = "Analyze_AsyncDefCall_StaysUnknown")]
    public void Analyze_OtherValue_OmitsNodeMembers(string text)
    {
        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "std");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "width");
    }

    [Fact]
    public void Complete_ClipParameter_ShowsLocalSignature()
    {
        const string text = "def f(clip):\n    cl";

        var reply = VsService().Analyze(text, text.Length, Vs);

        var item = Assert.Single(reply.Items, x => x.InsertionText == "clip");
        Assert.Equal(SymbolKind.Local, item.Kind);
        Assert.Equal("clip: VideoNode", item.Signature);
    }

    [Fact]
    public void Complete_FloatConstant_ShowsIntProperty()
    {
        const string text = "vs.FL";
        const string hoverText = "vs.FLOAT";

        var reply = VsService().Analyze(text, text.Length, Vs);
        var hover = VsService().Analyze(hoverText, hoverText.Length, Vs).Hover;

        var flt = Assert.Single(reply.Items, x => x.InsertionText == "FLOAT");
        Assert.Equal(SymbolKind.Property, flt.Kind);
        Assert.Equal("FLOAT: int", flt.Signature);
        Assert.Equal("int", hover?.Text);
    }

    [Fact]
    public void Complete_NodeProperty_ShowsTypedSignature()
    {
        const string text = "clip = core.std.BlankClip()\nclip.";

        var reply = VsService().Analyze(text, text.Length, Vs);

        var width = Assert.Single(reply.Items, x => x.InsertionText == "width");
        Assert.Equal("width: int", width.Signature);
        Assert.DoesNotContain("parameters unknown", width.Signature, StringComparison.Ordinal);
    }

    [Fact]
    public void Complete_FpsProperty_ShowsFractionSignature()
    {
        const string text = "clip = core.std.BlankClip()\nclip.";

        var reply = VsService().Analyze(text, text.Length, Vs);

        var fps = Assert.Single(reply.Items, x => x.InsertionText == "fps");
        Assert.Equal("fps: Fraction", fps.Signature);
    }

    [Theory]
    [InlineData("clip:vnode;")]
    [InlineData("clip:vnode")]
    public void Analyze_NativeReturnTerminator_TypesClip(string returnType)
    {
        var catalog = new[] { new Symbol("core.std.BlankClip", ["width:int:opt"], ReturnType: returnType) };
        const string text = "clip = core.std.BlankClip()\nclip";

        var reply = VsService().Analyze(text + ".", text.Length + 1, catalog);
        var hover = VsService().Analyze(text, text.Length, catalog).Hover;

        Assert.Contains(reply.Items, x => x.InsertionText == "width");
        Assert.NotNull(hover);
        Assert.Contains("VideoNode", hover.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("clip = core.std.BlankClip()\ncl", "clip")]
    [InlineData("src, dst = clip, clip\nds", "dst")]
    [InlineData("import vapoursynth as vpy\nvp", "vpy")]
    [InlineData("from vapoursynth import core as c\ncore.std.Crop(c", "c")]
    [InlineData("clip = core.std.BlankClip(width=320)\nw", "while")]
    public void Analyze_BufferName_CompletesAsLocal(string text, string expected)
    {
        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == expected);
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "width");
    }

    [Theory]
    [InlineData("# core.std.")]
    [InlineData("\"core.std.")]
    [InlineData("'''core.std.\n")]
    public void Analyze_CommentOrString_SuppressesCompletion(string text)
    {
        var result = VsService().Analyze(text, text.Length, Vs);

        Assert.Empty(result.Items);
        Assert.Null(result.Insight);
    }

    [Fact]
    public void Analyze_OpenIndex_DoesNotDumpRootMembers()
    {
        const string text = "clip = core.std.BlankClip()\nclip[";

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "std");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "width");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "Crop");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "import");
        Assert.Null(reply.Insight);
    }

    [Fact]
    public void Analyze_MultilineCallKeyword_IsNotALocal()
    {
        const string text = "clip = core.std.BlankClip(\nwidth=640\n)\nw";

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "width");
    }

    [Fact]
    public void Analyze_ChainedCallAndSlice_OffersNodeMembers()
    {
        const string text = "core.std.BlankClip()[0:10].";

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "std");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "import");
    }

    [Fact]
    public void Analyze_VideoNodeBound_OmitsAudioOnlyFilters()
    {
        const string text = "clip = core.std.BlankClip()\nclip.std.";

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "Crop");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "AudioTrim");
    }

    [Theory]
    [InlineData("""
        def f(clip):
            from helper import Filter
            result = Filter(clip)
            result.
        """, TestDisplayName = "Analyze_ScopedImportAssignment_InfersReturnType")]
    [InlineData("""
        Filter = 2
        def f(clip):
            from helper import Filter
            result = Filter(clip)
            result.
        """, TestDisplayName = "Analyze_LocalImport_ShadowsGlobalScalar")]
    public void Analyze_LocalImport_InfersReturnType(string text)
    {
        const string helper = "def Filter(clip) -> vs.VideoNode:\n    return clip\n";
        var service = VsService(Includes("helper", helper));

        var reply = service.Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "std");
    }

    [Fact]
    public void Analyze_ScopedModuleAlias_DoesNotLeak()
    {
        const string text = """
            def f():
                import vapoursynth as local
            local.
            """;

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "core");
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Analyze_PythonContinuation_KeepsTypes(string newline)
    {
        var text = "clip = \\" + newline + "core.std.BlankClip()" + newline + "clip.";

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "std");
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Analyze_DottedContinuation_KeepsTypes(string newline)
    {
        var text = "clip = core.std.\\" + newline + "BlankClip()" + newline + "clip.";

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "std");
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Analyze_ImportedContinuation_CompletesName(string newline)
    {
        const string helper = "def Filter(clip):\n    return clip\n";
        var service = VsService(Includes("helper", helper));
        var text = "from helper import \\" + newline + "Filter" + newline + "Fil";

        var reply = service.Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "Filter");
    }

    [Fact]
    public void Analyze_ImportedEscapedQuoteDefault_KeepsReturnType()
    {
        const string helper = "def f(text=\"a\\\"b\") -> vs.VideoNode:\n    return clip\n";
        var service = VsService(Includes("helper", helper));
        const string text = "from helper import f\nclip = f()\nclip.";

        var reply = service.Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "std");
    }

    [Fact]
    public void Analyze_ClassMethod_IsNotModuleFunction()
    {
        const string text = """
            class C:
                def Apply(self, clip):
                    return clip
            App
            """;

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "Apply");
    }

    [Fact]
    public void Analyze_LaterNestedFunction_ShadowsImportedMake()
    {
        const string helper = "def make() -> vs.VideoNode:\n    return clip\n";
        var service = VsService(Includes("helper", helper));
        const string text = """
            def f():
                from helper import make
                def make() -> int:
                    return 1
                result = make()
                result.
            """;

        var reply = service.Analyze(text, text.Length, Vs);

        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "std");
    }

    [Fact]
    public void Analyze_ClassBodyImport_DoesNotLeak()
    {
        const string helper = "def Filter():\n    return 1\n";
        var service = VsService(Includes("helper", helper));
        const string text = """
            class C:
                import helper as h
            h.
            """;

        var reply = service.Analyze(text, text.Length, Vs);

        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "Filter");
    }

    [Fact]
    public void Analyze_ClassMethodNestedDef_DoesNotLeak()
    {
        const string nested = """
            class C:
                def g(self):
                    def make(clip) -> vs.VideoNode:
                        return clip
                    result = make(clip)
                    result.
            """;
        var text = nested + "\nm";

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "make");
    }

    [Fact]
    public void Analyze_LaterDeclaredHelper_TypesFunctionBody()
    {
        const string text = """
            def f():
                result = make()
                result.
            def make() -> vs.VideoNode:
                return clip
            """;
        var caret = text.IndexOf("result.", StringComparison.Ordinal) + "result.".Length;

        var reply = VsService().Analyze(text, caret, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "std");
        Assert.Contains(reply.Items, x => x.InsertionText == "width");
    }

    [Fact]
    public void Analyze_LaterDeclaredHelper_DoesNotTypeEarlierModuleUse()
    {
        const string text = """
            clip = make()
            clip.
            def make() -> vs.VideoNode:
                return clip
            """;
        var caret = text.IndexOf("clip.", StringComparison.Ordinal) + 5;

        var reply = VsService().Analyze(text, caret, Vs);

        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "std");
    }

    [Fact]
    public void Analyze_MismatchedDelimiter_StillBindsClip()
    {
        const string text = """
            core.std.Crop([0)
            clip = core.std.BlankClip()
            clip.
            """;

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Null(reply.Insight);
        Assert.Contains(reply.Items, x => x.InsertionText == "std");
        Assert.Contains(reply.Items, x => x.InsertionText == "width");
    }

    [Theory]
    [InlineData("def f(source: 'vs.VideoNode'):")]
    [InlineData("def f(source: typing.Optional[vs.VideoNode]):")]
    [InlineData("def f(source: None | vs.VideoNode):")]
    [InlineData("def f(source: vs.VideoNode | None):")]
    public void Analyze_AnnotationWhitelist_MapsQuotedOptionalAndNullable(string header)
    {
        var text = header + "\n    source.";

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "std");
        Assert.Contains(reply.Items, x => x.InsertionText == "width");
    }

    [Theory]
    [InlineData("def f(source: int | vs.VideoNode):")]
    [InlineData("def f(source: vs.VideoNode | int):")]
    [InlineData("def f(source: vs.VideoNode | vs.AudioNode):")]
    public void Analyze_MixedUnionAnnotation_StaysUnknown(string header)
    {
        var text = header + "\n    source.";

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "std");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "width");
    }

    [Theory]
    [InlineData("def f(c: Core):\n    c.", TestDisplayName = "Analyze_CoreAnnotation_OffersCoreMembers")]
    [InlineData("c = vs.get_core()\nc.", TestDisplayName = "Analyze_GetCoreCall_KeepsCore")]
    [InlineData("""
        def make() -> vs.Core:
            return core
        c = make()
        c.
        """, TestDisplayName = "Analyze_CoreReturn_OffersCoreMembers")]
    [InlineData("""
        core
        state = {}
        del state["core"]
        core.
        """, TestDisplayName = "Analyze_DeletedSubscript_DoesNotUnbindCore")]
    public void Analyze_CoreValue_OffersCoreMembers(string text)
    {
        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "num_threads");
    }

    [Fact]
    public void Analyze_VideoFrameAnnotation_OffersFrameMembers()
    {
        const string text = "def f(f: vs.VideoFrame):\n    f.";

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "copy");
    }

    [Fact]
    public void Analyze_QueriedFormat_OffersMembers()
    {
        const string text = "fmt = core.query_video_format(vs.YUV, vs.INTEGER, 8)\nfmt.";

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "subsampling_w");
        Assert.Contains(reply.Items, x => x.InsertionText == "name");
    }

    [Theory]
    [InlineData("frame = core.std.BlankClip().get_frame(0).copy()\nframe.", TestDisplayName = "Analyze_CopiedFrame_OffersMembers")]
    [InlineData("""
        source = core.std.BlankClip()
        with source.get_frame(0) as frame:
            frame.
        """, TestDisplayName = "Analyze_FrameWithAlias_OffersFrameMembers")]
    [InlineData("""
        source = core.std.BlankClip()
        def f():
            with source.get_frame(0) as first, first.copy() as second:
                second.
        """, TestDisplayName = "Analyze_ChainedWithAlias_OffersFrameMembers")]
    public void Analyze_FrameValue_OffersFrameMembers(string text)
    {
        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "copy");
        Assert.Contains(reply.Items, x => x.InsertionText == "width");
    }

    [Theory]
    [InlineData("\"movie).mkv\"")]
    [InlineData("\"movie.mkv\"")]
    public void Analyze_StringParentheses_DoNotBreakAssignment(string file)
    {
        var catalog = Vs.Concat([new("core.demo.Source", ["file:str"], ReturnType: "clip:vnode;")])
            .ToArray();
        var text = $"""
            source = core.demo.Source({file})
            source.
            """;

        var reply = VsService().Analyze(text, text.Length, catalog);

        Assert.Contains(reply.Items, x => x.InsertionText == "std");
        Assert.Contains(reply.Items, x => x.InsertionText == "width");
    }

    [Theory]
    [InlineData("""
        source.
        core.std.
        """, TestDisplayName = "Analyze_UnfinishedMember_DoesNotCaptureNextStatement")]
    [InlineData("""
        broken = ([0)
        source.
        core.std.
        """, TestDisplayName = "Analyze_RecoveredBracketMismatch_DoesNotCaptureNextStatement")]
    public void Analyze_BrokenStatement_RecoversOnNextLine(string text)
    {
        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "Crop");
        Assert.Contains(reply.Items, x => x.InsertionText == "BlankClip");
    }

    [Fact]
    public void Analyze_BoundAudioFilterOnVideo_DoesNotTypeResult()
    {
        const string text = """
            clip = core.std.BlankClip()
            out = clip.std.AudioTrim()
            out.
            """;

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "sample_rate");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "width");
    }

    [Fact]
    public void Analyze_MemberAccessBeforeRebind_OffersClip()
    {
        const string text = """
            clip = core.std.BlankClip()
            clip.
            clip = 1
            """;
        var caret = text.IndexOf("clip.", StringComparison.Ordinal) + "clip.".Length;

        var reply = VsService().Analyze(text, caret, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "std");
        Assert.Contains(reply.Items, x => x.InsertionText == "width");
    }

    [Theory]
    [InlineData("""
        def core() -> vs.VideoNode:
            return None
        source = core()
        source.
        """, TestDisplayName = "Analyze_UserFunctionNamedCore_ShadowsPredefinedAlias")]
    [InlineData("""
        def process(core: vs.VideoNode):
            core.
        """, TestDisplayName = "Analyze_CoreParameter_ShadowsPredefinedAlias")]
    public void Analyze_UserNamedCore_ShadowsPredefinedAlias(string text)
    {
        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "std");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "num_threads");
    }

    [Fact]
    public void Analyze_FormatReplace_OffersFormatMembers()
    {
        const string text = """
            fmt = core.query_video_format(vs.YUV, vs.INTEGER, 8)
            out = fmt.replace(bits_per_sample=10)
            out.
            """;

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "name");
        Assert.Contains(reply.Items, x => x.InsertionText == "replace");
    }

    [Theory]
    [InlineData("""
        from vapoursynth import VideoNode as Node
        def f(clip: Node):
            clip.
        """, TestDisplayName = "Analyze_VideoNodeAlias_TypesParameter")]
    [InlineData("""
        from vapoursynth import VideoNode as Node
        def f():
            source: Node
            source.
        """, TestDisplayName = "Analyze_AnnotationAlias_TypesLocal")]
    public void Analyze_TypeAlias_TypesName(string text)
    {
        var reply = VsService().Analyze(text, text.LastIndexOf('.') + 1, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "std");
    }

    [Fact]
    public void Analyze_ImportedAnnotationAlias_TypesReturn()
    {
        const string helper = """
            from vapoursynth import VideoNode as Node
            def Filter() -> Node:
                return None
            """;
        var service = VsService(Includes("helper", helper));
        const string text = "from helper import Filter\nclip = Filter()\nclip.";

        var reply = service.Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "std");
    }

    [Fact]
    public void Analyze_GroupedWithAlias_OffersFrameMembers()
    {
        const string text = """
            source = core.std.BlankClip()
            with (source.get_frame(0) as frame):
                frame.
            """;

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "copy");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText.Contains(')', StringComparison.Ordinal));
    }

    [Fact]
    public void Analyze_InlineWithAlias_OffersFrameMembers()
    {
        const string text = """
            source = core.std.BlankClip()
            with source.get_frame(0) as frame: pass
            frame.
            """;

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "copy");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText.Contains("pass", StringComparison.Ordinal));
    }

    [Fact]
    public void Analyze_StarParameter_IsLocalName()
    {
        const string text = """
            def f(*sources, **options):
                sou
            """;

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "sources");
    }

    [Fact]
    public void Analyze_KwargsParameter_IsLocalName()
    {
        const string text = """
            def f(*sources, **options):
                opt
            """;

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "options");
    }

    [Fact]
    public void Analyze_EscapedNewlineInString_StaysSilent()
    {
        const string text = "clip = core.std.BlankClip()\ns = \"\\n\"";
        var escapeAt = text.LastIndexOf('n');

        var reply = VsService().Analyze(text, escapeAt, Vs);

        Assert.Empty(reply.Items);
    }

    [Fact]
    public void Analyze_TripleQuoteCloser_StaysSilent()
    {
        const string text = "clip = core.std.BlankClip()\ns = \"\"\"x\"\"\"";
        var closer = text.LastIndexOf('x') + 2;

        var reply = VsService().Analyze(text, closer, Vs);

        Assert.Empty(reply.Items);
    }

    [Fact]
    public void Analyze_AssignedFrameParameter_KeepsType()
    {
        const string text = """
            def process(frame: vs.VideoFrame):
                copy = frame
                copy.
            """;

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "copy");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "std");
    }

    [Fact]
    public void Analyze_CalledModule_IsUnknown()
    {
        const string helper = "def Filter():\n    return 1\n";
        var service = VsService(Includes(Read));
        const string text = """
            import helper
            result = helper()
            result.
            """;
        IncludeFile? Read(string specifier, string? _) =>
            specifier == "helper" ? new IncludeFile("/helper.py", helper) : null;

        var reply = service.Analyze(text, text.Length, Vs);

        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "Filter");
    }

    [Fact]
    public void Analyze_CalledFormatProperty_IsUnknown()
    {
        const string text = """
            clip = core.std.BlankClip()
            value = clip.format()
            value.
            """;

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "replace");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "std");
    }

    [Fact]
    public void Analyze_ConditionalKeywordInsideTripleQuotedString_KeepsNode()
    {
        const string text = """"
            result = unknown_name if """a "else missing" z""" else core.std.BlankClip()
            result.
            """";

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "width");
    }

    [Fact]
    public void Analyze_ConditionalPluginFallback_KeepsClip()
    {
        const string text = """
            import os
            import vapoursynth as vs
            core = vs.core
            base = "/home/hanuman/GitHub/FrameRateConverter/Tests/base"
            src = os.path.join(base, "Motion Estimation Torture Clip.avi")
            clip = core.ffms2.Source(src) if hasattr(core, "ffms2") else core.bs.VideoSource(src)
            clip.
            """;
        Symbol[] catalog =
        [
            ..Vs,
            new("core.ffms2.Source", ["source:data"], ReturnType: "clip:vnode;"),
            new("core.bs.VideoSource", ["source:data"], ReturnType: "clip:vnode;")
        ];

        var reply = VsService().Analyze(text, text.Length, catalog);

        Assert.Contains(reply.Items, x => x.InsertionText == "std");
        Assert.Contains(reply.Items, x => x.InsertionText == "width");
    }

    [Fact]
    public void Analyze_ConditionalPluginFallbackMissingPlugin_KeepsClip()
    {
        const string text = """
            clip = core.ffms2.Source(src) if hasattr(core, "ffms2") else core.bs.VideoSource(src)
            clip.
            """;
        Symbol[] catalog =
        [
            ..Vs,
            new("core.bs.VideoSource", ["source:data"], ReturnType: "clip:vnode;")
        ];

        var reply = VsService().Analyze(text, text.Length, catalog);

        Assert.Contains(reply.Items, x => x.InsertionText == "std");
        Assert.Contains(reply.Items, x => x.InsertionText == "width");
    }

    [Theory]
    [InlineData("value = vs()\nvalue.")]
    [InlineData("value = vs.core()\nvalue.")]
    [InlineData("value = core.std()\nvalue.")]
    [InlineData("clip = core.std.BlankClip()\nvalue = clip.std()\nvalue.")]
    public void Analyze_InvalidNamespaceCall_StaysUnknown(string text)
    {
        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "core");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "std");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "Crop");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "width");
    }

    [Fact]
    public void Analyze_ImportedAsyncDefCall_StaysUnknown()
    {
        const string helper = """
            async def load() -> vs.VideoNode:
                return None
            """;
        const string text = """
            from helper import load
            result = load()
            result.
            """;
        var service = VsService(Includes("helper", helper));

        var reply = service.Analyze(text, text.Length, Vs);

        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "std");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "width");
    }

    [Fact]
    public void Analyze_DeeplyGroupedExpression_ReturnsUnknownPromptly()
    {
        const int depth = 2000;
        var text = "x = " + new string('(', depth) + "core.std.BlankClip()" + new string(')', depth) + "\nx.";
        var timer = Stopwatch.StartNew();

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.True(timer.Elapsed.TotalSeconds < 1);
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "std");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "width");
    }

    [Fact]
    public void Analyze_FunctionBodyBeforeModuleRebind_UsesEarlierType()
    {
        const string text = """
            x = core.std.BlankClip()
            def process():
                y = x
                y.
            x = 1
            """;
        var caret = text.IndexOf("y.", StringComparison.Ordinal) + 2;

        var reply = VsService().Analyze(text, caret, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "set_output");
    }

    [Fact]
    public void Analyze_FunctionBody_CallsLaterDeclaration()
    {
        const string text = """
            def process():
                y = make()
                y.
            def make() -> vs.VideoNode:
                return clip
            """;
        var caret = text.IndexOf("y.", StringComparison.Ordinal) + 2;

        var reply = VsService().Analyze(text, caret, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "set_output");
    }

    [Fact]
    public void Analyze_LocalBeforeSameNamedDeclaration_ListsAndDescribesValue()
    {
        const string text = """
            def process():
                value = core.std.BlankClip()
                value
                def value(): pass
            """;
        var caret = text.IndexOf("value\n", StringComparison.Ordinal) + 3;

        var reply = VsService().Analyze(text, caret, Vs);

        Assert.Equal("VideoNode", reply.Hover?.Text);
        Assert.Contains(reply.Items, x => x is { InsertionText: "value", Kind: SymbolKind.Local });
    }

    [Theory]
    [InlineData("clip is None")]
    [InlineData("clip is not None")]
    [InlineData("clip in items")]
    [InlineData("clip not in items")]
    [InlineData("clip == None")]
    public void Analyze_ComparisonAssignment_ClearsClip(string comparison)
    {
        var text = "clip = core.std.BlankClip()\nclip = " + comparison + "\nclip.";

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "set_output");
    }

    [Theory]
    [InlineData("core.std.BlankClip(clip if clip is not None else None)")]
    [InlineData("clip if clip is not None else core.std.BlankClip()")]
    [InlineData("core.std.Crop(clip, left=(1 in items))")]
    public void Analyze_ComparisonInsideExpression_KeepsClip(string expression)
    {
        var text = "clip = core.std.BlankClip()\nclip = " + expression + "\nclip.";

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "set_output");
    }
}
