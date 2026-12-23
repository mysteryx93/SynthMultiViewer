using System.Diagnostics.CodeAnalysis;
using HanumanInstitute.ScriptAssist.AvaloniaEdit;
using Xunit;

namespace HanumanInstitute.ScriptAssist.Tests.User;

using static AssistHarness;

[SuppressMessage("Usage", "xUnit1051:Calls to methods which accept CancellationToken should use TestContext.Current.CancellationToken")]
public class VapourSynthAssistTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Complete_MultilineReturnAnnotation_OffersNodeMembers(bool imported)
    {
        const string declaration = """
            def make() -> Optional[
                vs.VideoNode
            ]:
                return core.std.BlankClip()
            """;
        var text = (imported ? "from helper import make" : declaration) + "\nmake().";
        var service = VsService(Includes("helper", declaration));

        var reply = service.Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, item => item.InsertionText == "width");
    }

    [Theory]
    [InlineData("\n    source.")]
    [InlineData(" value = source; value.")]
    public void Complete_MultilineFunctionHeader_KeepsBodyScope(string body)
    {
        const string header = "def make(source: vs.VideoNode) -> Optional[\n    vs.VideoNode\n]:";
        var text = header + body;

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, item => item.InsertionText == "width");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Insight_TripleQuotedDefault_KeepsTwoParameters(bool imported)
    {
        const string declaration = "def Filter(label = \"\"\"a \"b,c\" z\"\"\", strength: int = 1): pass";
        var text = (imported ? "from helper import Filter" : declaration) + "\nFilter('test', ";
        var service = VsService(Includes("helper", declaration));

        var reply = service.Analyze(text, text.Length, []);

        Assert.Equal(["label = \"\"\"a \"b,c\" z\"\"\"", "strength: int = 1"], reply.Insight!.Overloads[0].Parameters!);
        Assert.Equal(1, reply.Insight.ActiveParameter);
        Assert.Contains(reply.Items, x => x.InsertionText == "strength=");
    }

    [Fact]
    public void Complete_NestedClassField_StaysOutOfMethodLocals()
    {
        const string text = """
            class Outer:
                def method(self):
                    class Inner:
                        hidden_flag = 1
                    hidden_fl
            """;

        var reply = VsService().Analyze(text, text.Length, []);

        Assert.DoesNotContain(reply.Items, item => item.InsertionText == "hidden_flag");
    }

    [Theory]
    [InlineData("f(|)\ndef f(second, third): pass", "f(first)")]
    [InlineData("def f(second, third): pass\nf(|)", "f(second, third)")]
    [InlineData("f = 3\nf(|)\ndef f(second, third): pass", null)]
    [InlineData("alias = f\ndef f(second, third): pass\nalias(|)", "f(first)")]
    public void Analyze_ReboundFunction_UsesDeclarationAtCaret(string suffix, string? signature)
    {
        var text = "def f(first): pass\n" + suffix;
        var caret = text.IndexOf('|');

        var reply = VsService().Analyze(text.Remove(caret, 1), caret, []);

        Assert.Equal(signature, reply.Insight?.Overloads[0].Signature);
    }

    [Theory]
    [InlineData("alias(|)\nalias = external(source)", "f(first)")]
    [InlineData("alias = external(source)\nalias(|)", null)]
    [InlineData("alias = external(\ndef next(): pass\nalias(|)", "f(first)")]
    [InlineData("alias =\nalias(|)", "f(first)")]
    [InlineData("alias = \"unclosed\nalias(|)", "f(first)")]
    public void Analyze_UnsupportedCallableAssignment_UsesCurrentBinding(string suffix, string? signature)
    {
        var text = "def f(first): pass\nalias = f\n" + suffix;
        var caret = text.IndexOf('|');

        var reply = VsService().Analyze(text.Remove(caret, 1), caret, []);

        Assert.Equal(signature, reply.Insight?.Overloads[0].Signature);
    }

    [Fact]
    public void Analyze_UnsupportedModuleReassignment_ClearsMemberCompletion()
    {
        const string text = "import helper as alias\nalias = external(source)\nalias.";
        var service = VsService(Includes("helper", "def Filter(strength: int): pass"));

        var reply = service.Analyze(text, text.Length, []);

        Assert.DoesNotContain(reply.Items, item => item.InsertionText == "Filter");
    }

    [Fact]
    public void Analyze_ConditionalAliasWithMatchingSignatures_ProvidesCallInsight()
    {
        const string text = "import a\nimport b\nchosen = a.Filter if enabled else b.Filter\nchosen(";
        var service = VsService(Includes(Read));
        IncludeFile? Read(string name, string? path) => name is "a" or "b"
            ? new("/plugins/" + name + ".py", "def Filter(strength: int): pass\n") : null;

        var reply = service.Analyze(text, text.Length, []);

        Assert.Equal("Filter(strength: int)", reply.Insight?.Overloads[0].Signature);
    }

    [Fact]
    public void Complete_NativeFunction_UsesDisplayTypes()
    {
        const string text = "core.std.Blank";

        var reply = VsService().Analyze(text, text.Length, Vs);

        var item = Assert.Single(reply.Items, x => x.InsertionText == "BlankClip");
        AssertDisplayTypes(item.Signature);
    }

    [Fact]
    public void Hover_NativeFunction_UsesDisplayTypes()
    {
        const string text = "core.std.BlankClip()";

        var hover = VsService().Analyze(text, text.IndexOf("BlankClip", StringComparison.Ordinal) + 1, Vs).Hover;

        Assert.NotNull(hover);
        AssertDisplayTypes(hover.Text);
    }

    [Fact]
    public void Insight_NativeFunction_UsesDisplayTypes()
    {
        const string text = "core.std.BlankClip(format=";

        var insight = VsService().Analyze(text, text.Length, Vs).Insight;

        Assert.NotNull(insight);
        AssertDisplayTypes(insight.Overloads[0].Signature);
        Assert.Contains("VideoFormat", insight.SelectedParameter(), StringComparison.Ordinal);
        Assert.DoesNotContain("vnode", insight.SelectedParameter(), StringComparison.Ordinal);
    }

    [Fact]
    public void Complete_BoundPlugin_MatchesHover()
    {
        const string members = "clip = core.std.BlankClip()\nclip.";
        const string hoverAt = members + "std";

        var item = Assert.Single(VsService().Analyze(members, members.Length, Vs).Items,
            x => x.InsertionText == "std");
        var hover = VsService().Analyze(hoverAt, hoverAt.Length, Vs).Hover;

        Assert.Equal(SymbolKind.Namespace, item.Kind);
        Assert.Equal("plugin", CompletionData.HintText(item));
        Assert.Equal(CompletionData.HintText(item), hover?.Text);
    }

    [Fact]
    public void Complete_VsCore_MatchesHover()
    {
        const string members = "vs.";
        const string hoverAt = "vs.core";

        var item = Assert.Single(VsService().Analyze(members, members.Length, Vs).Items,
            x => x.InsertionText == "core");
        var hover = VsService().Analyze(hoverAt, hoverAt.Length, Vs).Hover;

        Assert.Equal("Core", hover?.Text);
        Assert.Equal(CompletionData.HintText(item), hover?.Text);
    }

    [Fact]
    public void Complete_VsError_MatchesHover()
    {
        const string members = "vs.";
        const string hoverAt = "vs.Error";

        var item = Assert.Single(VsService().Analyze(members, members.Length, Vs).Items,
            x => x.InsertionText == "Error");
        var hover = VsService().Analyze(hoverAt, hoverAt.Length, Vs).Hover;

        Assert.Equal("Error()", CompletionData.HintText(item));
        Assert.Equal(CompletionData.HintText(item), hover?.Text);
    }

    [Fact]
    public void Complete_VsAudioNode_OmitsHint()
    {
        const string members = "vs.";
        const string hoverAt = "vs.AudioNode";

        var item = Assert.Single(VsService().Analyze(members, members.Length, Vs).Items,
            x => x.InsertionText == "AudioNode");
        var hover = VsService().Analyze(hoverAt, hoverAt.Length, Vs).Hover;

        Assert.Null(CompletionData.HintText(item));
        Assert.Null(hover);
    }

    [Fact]
    public void Hover_ConditionalPluginFallback_ShowsVideoNode()
    {
        const string text = """
            import os
            import vapoursynth as vs
            core = vs.core
            base = "/home/hanuman/GitHub/FrameRateConverter/Tests/base"
            src = os.path.join(base, "Motion Estimation Torture Clip.avi")
            clip = core.ffms2.Source(src) if hasattr(core, "ffms2") else core.bs.VideoSource(src)
            """;
        Symbol[] catalog =
        [
            ..Vs,
            new("core.bs.VideoSource", ["source:data"], ReturnType: "clip:vnode;")
        ];

        var hover = VsService().Analyze(text, text.IndexOf("clip =", StringComparison.Ordinal) + 2, catalog).Hover;

        Assert.Equal("VideoNode", hover?.Text);
    }

    [Fact]
    public void Hover_OsPathJoin_ShowsStr()
    {
        const string text = """
            import os
            src = os.path.join(base, "Motion Estimation Torture Clip.avi")
            """;

        var hover = VsService().Analyze(text, text.IndexOf("src =", StringComparison.Ordinal) + 2, Vs).Hover;

        Assert.Equal("str", hover?.Text);
    }

    [Fact]
    public void Complete_CorePlugin_MatchesHover()
    {
        const string members = "core.";
        const string hoverAt = "core.std";

        var item = Assert.Single(VsService().Analyze(members, members.Length, Vs).Items,
            x => x.InsertionText == "std");
        var hover = VsService().Analyze(hoverAt, hoverAt.Length, Vs).Hover;

        Assert.Equal(SymbolKind.Namespace, item.Kind);
        Assert.Equal("plugin", CompletionData.HintText(item));
        Assert.Equal(CompletionData.HintText(item), hover?.Text);
    }

    [Fact]
    public void Complete_NamedPlugin_HintIsTitle()
    {
        const string members = "core.";
        const string hoverAt = "core.bm3d";
        Symbol[] catalog =
        [
            new("core.bm3d.BM3D", ["clip:vnode"], ReturnType: "clip:vnode;", Title: "VapourSynth BM3D")
        ];

        var item = Assert.Single(VsService().Analyze(members, members.Length, catalog).Items,
            x => x.InsertionText == "bm3d");
        var hover = VsService().Analyze(hoverAt, hoverAt.Length, catalog).Hover;

        Assert.Equal("VapourSynth BM3D", CompletionData.HintText(item));
        Assert.Equal(CompletionData.HintText(item), hover?.Text);
    }

    [Fact]
    public void Hover_FormatNamedArgument_UsesDisplayType()
    {
        const string text = "core.std.BlankClip(format=1)";
        var caret = text.IndexOf("format", StringComparison.Ordinal) + 1;

        var hover = VsService().Analyze(text, caret, Vs).Hover;

        Assert.Equal("VideoFormat", hover?.Text);
    }

    [Theory]
    [InlineData("from pkg import sub\nsub(", TestDisplayName = "Insight_PackageImportThenDef_ReplacesNamespace")]
    [InlineData("import pkg\npkg.sub(", TestDisplayName = "Insight_PackageMemberCall_UsesFunctionAfterDef")]
    public void Insight_PackageFunction_ReplacesNamespace(string text)
    {
        var service = VsService(Includes(Read));
        IncludeFile? Read(string specifier, string? _) => Package(specifier);

        var insight = service.Analyze(text, text.Length, Vs).Insight;

        Assert.NotNull(insight);
        Assert.Equal("sub", insight.Overloads[0].Name);
        Assert.Contains("clip", insight.Overloads[0].Parameters![0], StringComparison.Ordinal);
    }

    [Fact]
    public void Complete_PackageMember_OffersFunctionAfterDef()
    {
        var service = VsService(Includes(Read));
        const string text = "import pkg\npkg.";
        IncludeFile? Read(string specifier, string? _) => Package(specifier);

        var reply = service.Analyze(text, text.Length, Vs);

        var sub = Assert.Single(reply.Items, x => x.InsertionText == "sub");
        Assert.Equal(SymbolKind.Function, sub.Kind);
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "helper");
    }

    [Fact]
    public void Hover_ImportedPackageFunction_ShowsCall()
    {
        var service = VsService(Includes(Read));
        const string text = "from pkg import sub\nsub";
        IncludeFile? Read(string specifier, string? _) => Package(specifier);

        var hover = service.Analyze(text, text.Length, Vs).Hover;

        Assert.NotNull(hover);
        Assert.StartsWith("sub(", hover.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Complete_FromPackageImport_OffersFunction()
    {
        var service = VsService(Includes(Read));
        const string text = "from pkg import sub\nsu";
        IncludeFile? Read(string specifier, string? _) => Package(specifier);

        var reply = service.Analyze(text, text.Length, Vs);

        var sub = Assert.Single(reply.Items, x => x.InsertionText == "sub");
        Assert.Equal(SymbolKind.Function, sub.Kind);
    }

    [Fact]
    public void Complete_PackageAfterAssign_OmitsName()
    {
        var service = VsService(Includes(Read));
        const string text = "import pkg\npkg.";
        IncludeFile? Read(string specifier, string? _) => specifier switch
        {
            "pkg" => new IncludeFile("/plugins/pkg/__init__.py", "import pkg.sub\nsub = 1\n"),
            "pkg.sub" => new IncludeFile("/plugins/pkg/sub.py", "def helper():\n    pass\n"),
            _ => null
        };

        var reply = service.Analyze(text, text.Length, Vs);

        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "sub");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "helper");
    }

    [Fact]
    public void Complete_PackageAfterDel_OmitsName()
    {
        var service = VsService(Includes(Read));
        const string text = "import pkg\npkg.";
        IncludeFile? Read(string specifier, string? _) => specifier switch
        {
            "pkg" => new IncludeFile("/plugins/pkg/__init__.py", "import pkg.sub\ndel sub\n"),
            "pkg.sub" => new IncludeFile("/plugins/pkg/sub.py", "def helper():\n    pass\n"),
            _ => null
        };

        var reply = service.Analyze(text, text.Length, Vs);

        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "sub");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "helper");
    }

    [Fact]
    public void Insight_NestedInner_UsesDisplayTypes()
    {
        const string text = "core.std.Crop(core.std.BlankClip(format=";

        var insight = VsService().Analyze(text, text.Length, Vs).Insight;

        Assert.NotNull(insight);
        Assert.Equal("core.std.BlankClip", insight.Overloads[0].Name);
        AssertDisplayTypes(insight.Overloads[0].Signature);
        Assert.Contains("VideoFormat", insight.SelectedParameter(), StringComparison.Ordinal);
    }

    [Fact]
    public void Complete_NestedInner_OffersInnerNames()
    {
        const string text = "core.std.Crop(core.std.BlankClip(fo";

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "format=");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "left=");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "right=");
    }

    [Fact]
    public void Hover_NestedInner_UsesDisplayTypes()
    {
        const string text = "core.std.Crop(core.std.BlankClip())";
        var caret = text.IndexOf("BlankClip", StringComparison.Ordinal) + 1;

        var hover = VsService().Analyze(text, caret, Vs).Hover;

        Assert.NotNull(hover);
        AssertDisplayTypes(hover.Text);
    }

    [Fact]
    public void Hover_NestedOuter_ShowsOuterCall()
    {
        const string text = "core.std.Crop(core.std.BlankClip())";
        var caret = text.IndexOf("Crop", StringComparison.Ordinal) + 1;

        var hover = VsService().Analyze(text, caret, Vs).Hover;

        Assert.NotNull(hover);
        Assert.StartsWith("Crop(", hover.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("format", hover.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Insight_NestedAfterClose_ReturnsToOuter()
    {
        const string text = "core.std.Crop(core.std.BlankClip(), ";

        var insight = VsService().Analyze(text, text.Length, Vs).Insight;

        Assert.NotNull(insight);
        Assert.Equal("core.std.Crop", insight.Overloads[0].Name);
        Assert.Contains("left", insight.SelectedParameter(), StringComparison.Ordinal);
    }

    [Fact]
    public void Complete_NestedAfterClose_OffersOuterNames()
    {
        const string text = "core.std.Crop(core.std.BlankClip(), ";

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "left=");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "format=");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "width=");
    }

    [Fact]
    public void Complete_PrefixInsideOuter_OffersInnerFunction()
    {
        const string text = "core.std.Crop(core.std.Bl";

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "BlankClip");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "left=");
    }

    [Fact]
    public void Insight_NestedNamedValue_KeepsInner()
    {
        const string text = "core.std.Crop(left=core.std.BlankClip(format=";

        var insight = VsService().Analyze(text, text.Length, Vs).Insight;

        Assert.NotNull(insight);
        Assert.Equal("core.std.BlankClip", insight.Overloads[0].Name);
        Assert.Contains("VideoFormat", insight.SelectedParameter(), StringComparison.Ordinal);
        Assert.DoesNotContain("left:int", insight.SelectedParameter(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("core.std.Crop(core.std.Crop(core.std.BlankClip(format=", TestDisplayName = "Insight_TripleNested_KeepsInnermost")]
    [InlineData("clip = core.std.BlankClip()\nclip.std.Crop(core.std.BlankClip(format=", TestDisplayName = "Insight_BoundOuterNestedInner_KeepsInner")]
    [InlineData("""
        core.std.Crop(
        # margins
        core.std.BlankClip(format=
        """, TestDisplayName = "Insight_CommentBeforeNestedInner_KeepsInner")]
    public void Insight_NestedCalls_KeepsInnermost(string text)
    {
        var insight = VsService().Analyze(text, text.Length, Vs).Insight;

        Assert.NotNull(insight);
        Assert.Equal("core.std.BlankClip", insight.Overloads[0].Name);
        Assert.Contains("VideoFormat", insight.SelectedParameter(), StringComparison.Ordinal);
    }

    [Fact]
    public void Insight_BoundOuterAfterNestedClose_MapsInnerAsLeft()
    {
        const string text = "clip = core.std.BlankClip()\nclip.std.Crop(core.std.BlankClip(), ";

        var insight = VsService().Analyze(text, text.Length, Vs).Insight;

        Assert.NotNull(insight);
        Assert.Equal("core.std.Crop", insight.Overloads[0].Name);
        Assert.True(insight.ImplicitClip);
        Assert.Contains("right", insight.SelectedParameter(), StringComparison.Ordinal);
        Assert.DoesNotContain("left:int", insight.SelectedParameter(), StringComparison.Ordinal);
    }

    [Fact]
    public void Insight_EqualsInsideString_StaysPositional()
    {
        const string text = "core.std.BlankClip(\"a=b\"";

        var insight = VsService().Analyze(text, text.Length, Vs).Insight!;

        Assert.Null(insight.Keyword);
        Assert.Contains("clip:VideoNode", insight.SelectedParameter(), StringComparison.Ordinal);
    }

    [Fact]
    public void Complete_EscapedStringCrlf_StaysInsideLiteral()
    {
        const string text = "core.std.BlankClip(\"a\\\r\nb";

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Empty(reply.Items);
        Assert.Null(reply.Insight);
    }

    [Fact]
    public void Insight_ImportedWithAlias_RemovesFunction()
    {
        const string helper = """
            def make(clip):
                return clip
            with open("x") as make:
                pass
            """;
        var service = VsService(Includes("helper", helper));
        const string text = "from helper import make\nmake(";

        var insight = service.Analyze(text, text.Length, Vs).Insight;

        Assert.Null(insight);
    }

    [Fact]
    public void Insight_ImportedExceptAlias_RemovesFunction()
    {
        const string helper = """
            def make(clip):
                return clip
            try:
                pass
            except Exception as make:
                pass
            """;
        var service = VsService(Includes("helper", helper));
        const string text = "from helper import make\nmake(";

        var insight = service.Analyze(text, text.Length, Vs).Insight;

        Assert.Null(insight);
    }

    [Fact]
    public void Complete_CallableAlias_ShowsSignature()
    {
        const string text = "crop = core.std.Crop\ncro";

        var reply = VsService().Analyze(text, text.Length, Vs);

        var item = Assert.Single(reply.Items, x => x.InsertionText == "crop");
        Assert.Equal(SymbolKind.Function, item.Kind);
        Assert.Contains("left:int", item.Signature, StringComparison.Ordinal);
        Assert.Contains("VideoNode", item.Signature, StringComparison.Ordinal);
    }

    [Fact]
    public void Hover_CallableAlias_ShowsSignature()
    {
        const string text = "crop = core.std.Crop\ncrop";

        var hover = VsService().Analyze(text, text.Length, Vs).Hover;

        Assert.NotNull(hover);
        Assert.StartsWith("crop(", hover.Text, StringComparison.Ordinal);
        Assert.Contains("left:int", hover.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Complete_ReboundCore_UsesBinding()
    {
        const string text = "core = 1\nco";

        var reply = VsService().Analyze(text, text.Length, Vs);

        var item = Assert.Single(reply.Items, x => x.InsertionText == "core");
        Assert.Equal(SymbolKind.Local, item.Kind);
        Assert.Contains("int", item.Signature, StringComparison.Ordinal);
    }

    [Fact]
    public void Hover_ReboundCore_ShowsInt()
    {
        const string text = "core = 1\ncore";

        var hover = VsService().Analyze(text, text.Length, Vs).Hover;

        Assert.Equal("int", hover?.Text);
    }

    [Fact]
    public void Hover_EarlierAssignment_ShowsVideoNode()
    {
        const string text = """
            clip = core.std.BlankClip()
            clip = 1
            """;

        var hover = VsService().Analyze(text, text.IndexOf("clip =", StringComparison.Ordinal) + 2, Vs).Hover;

        Assert.Equal("VideoNode", hover?.Text);
    }

    [Fact]
    public void Insight_ImportedClassWithoutInit_HasNoCall()
    {
        const string helper = "class Filter:\n    pass\n";
        const string text = "import helper\nhelper.Filter(";
        var service = VsService(Includes("helper", helper));

        var insight = service.Analyze(text, text.Length, []).Insight;

        Assert.True(insight == null || insight.Overloads.All(x => x.Name != "Filter"));
    }

    [Fact]
    public void Hover_FromImportedClassWithoutInit_ShowsClass()
    {
        const string helper = "class Filter:\n    pass\n";
        const string text = "import helper\nhelper.Filter";
        var service = VsService(Includes("helper", helper));

        var hover = service.Analyze(text, text.Length, []).Hover;

        Assert.Equal("Class", hover?.Text);
    }

    [Fact]
    public void Insight_ImportedClassInit_OmitsSelf()
    {
        const string helper = "class Filter:\n    def __init__(self, clip):\n        pass\n";
        const string text = "import helper\nhelper.Filter(";
        var service = VsService(Includes("helper", helper));

        var insight = service.Analyze(text, text.Length, []).Insight;

        Assert.NotNull(insight);
        Assert.Equal("Filter(clip)", insight.Overloads[0].Signature);
    }

    [Fact]
    public void Insight_ImportedClassInit_EmptyAfterSelf()
    {
        const string helper = "class MotionVectors:\n    def __init__(self) -> None:\n        pass\n";
        const string text = "import helper\nhelper.MotionVectors(";
        var service = VsService(Includes("helper", helper));

        var insight = service.Analyze(text, text.Length, []).Insight;

        Assert.NotNull(insight);
        Assert.Equal("MotionVectors()", insight.Overloads[0].Signature);
    }

    [Fact]
    public void Insight_ImportedClass_NestedInitDoesNotBindOuter()
    {
        const string helper = "class Outer:\n    class Inner:\n        def __init__(self, x):\n            pass\n";
        const string text = "import helper\nhelper.Outer(";
        var service = VsService(Includes("helper", helper));

        var insight = service.Analyze(text, text.Length, []).Insight;

        Assert.True(insight == null || insight.Overloads.All(item => item.Name != "Outer"));
    }

    [Fact]
    public void Complete_ImportedEnum_OffersMembers()
    {
        const string helper = "class MeanMode(CustomEnum):\n    ARITHMETIC = 1\n    MEDIAN = auto()\n";
        const string text = "import helper\nhelper.MeanMode.";
        var service = VsService(Includes("helper", helper));

        var reply = service.Analyze(text, text.Length, []);

        Assert.Contains(reply.Items, x => x.InsertionText == "ARITHMETIC" && x.Kind == SymbolKind.Property);
        Assert.Contains(reply.Items, x => x.InsertionText == "MEDIAN" && x.Kind == SymbolKind.Property);
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "MeanMode");
    }

    [Fact]
    public void Complete_ImportedStrEnum_OffersMembers()
    {
        const string helper = "class ConvMode(CustomStrEnum):\n    SQUARE = \"s\"\n    VERTICAL = \"v\"\n";
        const string text = "import helper\nhelper.ConvMode.";
        var service = VsService(Includes("helper", helper));

        var reply = service.Analyze(text, text.Length, []);

        Assert.Contains(reply.Items, x => x.InsertionText == "SQUARE");
        Assert.Contains(reply.Items, x => x.InsertionText == "VERTICAL");
    }

    [Fact]
    public void Complete_ImportedEnum_HintsMembers()
    {
        const string helper = "class MeanMode(CustomEnum):\n    ARITHMETIC = 1\n    MEDIAN = auto()\n";
        const string text = "import helper\nhelper.";
        var service = VsService(Includes("helper", helper));

        var item = Assert.Single(service.Analyze(text, text.Length, []).Items, x => x.InsertionText == "MeanMode");

        Assert.Equal(SymbolKind.Enum, item.Kind);
        Assert.Equal("Enum: ARITHMETIC | MEDIAN", CompletionData.HintText(item));
    }

    [Fact]
    public void Complete_FromImportedEnum_OffersMembers()
    {
        const string helper = "class MeanMode(CustomEnum):\n    ARITHMETIC = 1\n    MEDIAN = auto()\n";
        const string text = "from helper import MeanMode\nMeanMode.";
        var service = VsService(Includes("helper", helper));

        var reply = service.Analyze(text, text.Length, []);

        Assert.Contains(reply.Items, x => x.InsertionText == "ARITHMETIC");
        Assert.Contains(reply.Items, x => x.InsertionText == "MEDIAN");
    }

    [Fact]
    public void Insight_ImportedDataclass_OmitsSyntheticConstructor()
    {
        const string helper = "@dataclass(kw_only=True)\nclass NNEDI3:\n    nsize: int = 0\n    opencl: bool = False\n";
        const string text = "import helper\nhelper.NNEDI3(";
        var service = VsService(Includes("helper", helper));

        var insight = service.Analyze(text, text.Length, []).Insight;

        Assert.Null(insight);
    }

    [Theory]
    [InlineData("x = \"abc\".")]
    [InlineData("x = [1, 2].")]
    [InlineData("x = (1, 2).")]
    public void Complete_UntypedReceiver_StaysSilent(string text)
    {
        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Empty(reply.Items);
    }

    [Fact]
    public void Complete_NameInsideList_OffersLocal()
    {
        const string text = "clip = core.std.BlankClip()\ny = core.std.Splice([cl";

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "clip");
    }

    [Fact]
    public void Complete_ExistingNamedArgument_PrefersKeywordOverLocal()
    {
        const string text = "width = 3\ncore.std.BlankClip(width=4)";
        var caret = text.LastIndexOf("width", StringComparison.Ordinal) + 3;

        var reply = VsService().Analyze(text, caret, Vs);

        var item = Assert.Single(reply.Items, x => x.InsertionText == "width");
        Assert.Equal(SymbolKind.Keyword, item.Kind);
        Assert.Same(item, reply.Items[0]);
    }

    [Fact]
    public void Insight_GenericFunction_ReadsParametersAndScope()
    {
        const string text = "def pick[T: (int, str)](clip: vs.VideoNode, n: T):\n    helper = 1\n    return clip\npick(";

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Equal(["clip", "n"], reply.Insight!.Overloads[0].Parameters!.Select(x => x.Split(':')[0]));
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "helper");
    }

    [Fact]
    public void Hover_ParameterReboundLater_KeepsEarlierType()
    {
        const string text = "def process(clip: vs.VideoNode):\n    clip.width\n    clip = 1\n    clip\n";
        var use = text.IndexOf("clip.width", StringComparison.Ordinal);

        var before = VsService().Analyze(text, use + 1, Vs);
        var members = VsService().Analyze(text, use + "clip.".Length, Vs);
        var after = VsService().Analyze(text, text.LastIndexOf("clip", StringComparison.Ordinal) + 1, Vs);

        Assert.Equal("VideoNode", before.Hover!.Text);
        Assert.Contains(members.Items, x => x.InsertionText == "width");
        Assert.Contains(members.Items, x => x.InsertionText == "std");
        Assert.Equal("int", after.Hover!.Text);
    }

    [Fact]
    public void Complete_LocalFunctionReplacedLater_KeepsEarlierDeclaration()
    {
        const string text = "def outer():\n    def make(n): pass\n    make()\n    make = 1\n";

        var insight = VsService().Analyze(text, text.IndexOf("make()", StringComparison.Ordinal) + 5, Vs).Insight;

        Assert.Equal("make", insight!.Overloads[0].Name);
    }

    [Theory]
    [InlineData("Foo(", ")\nfrom helper import Foo\n")]
    [InlineData("def process():\n    Foo(", ")\nfrom helper import Foo\n")]
    [InlineData("def process():\n    Foo(", ")\ndef Foo(n): pass\nfrom helper import Foo\n")]
    public void Insight_CallBeforeImport_StaysSilent(string before, string after)
    {
        var service = VsService(FilesReader(new Dictionary<string, string> { ["helper"] = "def Foo(n):\n    pass\n" }));

        var reply = service.Analyze(before + after, before.Length, Vs);

        Assert.Null(reply.Insight);
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "Foo");
    }

    [Fact]
    public void Insight_FunctionBodyCallsLaterFunction_ResolvesDeclaration()
    {
        const string text = "def first():\n    second()\ndef second(n):\n    pass\n";

        var insight = VsService().Analyze(text, text.IndexOf("second(", StringComparison.Ordinal) + 7, Vs).Insight;

        Assert.Equal("second", insight!.Overloads[0].Name);
    }

    [Theory]
    [InlineData("x = x if enabled else 1")]
    [InlineData("x = lambda n: x + x")]
    [InlineData("x = x, x")]
    [InlineData("x = [x, x]")]
    [InlineData("x = ()")]
    [InlineData("x = ( )")]
    [InlineData("x = x == x + x")]
    [InlineData("self.y, x = 1, 2")]
    public void Complete_IncompatibleReassignment_DropsNodeMembers(string assignment)
    {
        var text = "x = core.std.BlankClip()\n" + assignment + "\nx.";

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Empty(reply.Items);
    }

    [Theory]
    [InlineData("\"a\", \"b\"", null)]
    [InlineData("\"a\" == \"b\"", null)]
    [InlineData("\"a\" + name + \"b\"", "str")]
    [InlineData("\"a\" 'b'", "str")]
    public void Hover_StringExpression_ShowsOnlyStringValues(string value, string? expected)
    {
        var text = "label = " + value + "\nlabel";

        var hover = VsService().Analyze(text, text.Length, Vs).Hover;

        Assert.Equal(expected, hover?.Text);
    }

    private static void AssertDisplayTypes(string text)
    {
        Assert.Contains("clip:VideoNode", text, StringComparison.Ordinal);
        Assert.Contains("format:VideoFormat", text, StringComparison.Ordinal);
        Assert.DoesNotContain("vnode", text, StringComparison.Ordinal);
    }

    private static IncludeFile? Package(string specifier) => specifier switch
    {
        "pkg" => new IncludeFile("/plugins/pkg/__init__.py",
            "import pkg.sub\ndef sub(clip):\n    pass\n"),
        "pkg.sub" => new IncludeFile("/plugins/pkg/sub.py", "def helper():\n    pass\n"),
        _ => null
    };

    [Theory]
    [InlineData("x = core.std.BlankClip()\nx = x.", "width")]
    [InlineData("x = core.std.BlankClip()\nx: int = x.", "width")]
    [InlineData("x = core.std.BlankClip()\ny = x = x.", "width")]
    [InlineData("x = core.std.BlankClip()\nx, y = x.", "width, 1")]
    [InlineData("def f():\n    x = core.std.BlankClip()\n    x = x.", "width\n    return x")]
    [InlineData("def f(clip):\n    clip = clip.", "width")]
    public void Complete_OwnRightHandSide_ReadsPreviousValue(string before, string after)
    {
        var reply = VsService().Analyze(before + after, before.Length, Vs);

        Assert.Contains(reply.Items, x => x.InsertionText == "width");
    }

    [Theory]
    [InlineData("x = |x.width\nx", "VideoNode")]
    [InlineData("|x = x.width\nx", "int")]
    [InlineData("x = x.width\n|x", "int")]
    public void Hover_ReassignedName_ShowsValueAtPosition(string marked, string expected)
    {
        const string first = "x = core.std.BlankClip()\n";
        var caret = first.Length + marked.IndexOf('|', StringComparison.Ordinal);

        var hover = VsService().Analyze(first + marked.Replace("|", "", StringComparison.Ordinal), caret, Vs).Hover;

        Assert.Equal(expected, hover?.Text);
    }

    [Fact]
    public void Insight_AliasReassignedFromOwnCall_ResolvesModule()
    {
        const string text = "import helper as h\nh = h.Foo(";
        var service = VsService(FilesReader(new Dictionary<string, string> { ["helper"] = "def Foo(n): pass\n" }));

        var insight = service.Analyze(text + ")", text.Length, Vs).Insight;

        Assert.Equal("Foo", insight?.Overloads[0].Name);
    }

    [Theory]
    [InlineData("import helper as h; import missing as h\nh.", false)]
    [InlineData("import helper as h\nx = 1; import missing as h\nh.", false)]
    [InlineData("def f():\n    import helper as h\n    import missing as h\n    h.", false)]
    [InlineData("import helper as h\ndef f():\n    import missing as h\n    h.", false)]
    [InlineData("import helper as h\nif x: y = 1; import missing as h\nh.", true)]
    [InlineData("import helper as h\ntry:\n    import missing as h\nexcept ImportError:\n    pass\nh.", true)]
    [InlineData("def f():\n    import helper as h\n    if x:\n        import missing as h\n    h.", true)]
    public void Complete_UnresolvedImportOfSameName_ClearsOnlyWhenItAlwaysRuns(string text, bool kept)
    {
        var service = VsService(FilesReader(new Dictionary<string, string> { ["helper"] = "def Foo(n): pass\n" }));

        var reply = service.Analyze(text, text.Length, Vs);

        Assert.Equal(kept, reply.Items.Any(x => x.InsertionText == "Foo"));
    }
}
