using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace HanumanInstitute.ScriptAssist.Tests.VapourSynth;

using static AssistHarness;

[SuppressMessage("Usage", "xUnit1051:Calls to methods which accept CancellationToken should use TestContext.Current.CancellationToken")]
public class VapourSynthHoverTests
{
    [Theory]
    [InlineData("def f(radius=1):\n    radius", "int", TestDisplayName = "Hover_RadiusDefault_ShowsInt")]
    [InlineData("def f(flag=True):\n    flag", "bool", TestDisplayName = "Hover_BooleanDefault_ShowsBool")]
    [InlineData("def f(name=\"x\"):\n    name", "str", TestDisplayName = "Hover_StringDefault_ShowsStr")]
    [InlineData("n = 4\nn", "int", TestDisplayName = "Hover_IntegerLiteral_ShowsInt")]
    [InlineData("n = 1.5\nn", "float", TestDisplayName = "Hover_FloatLiteral_ShowsFloat")]
    [InlineData("def f(clip: vs.VideoNode):\n    clip", "VideoNode", TestDisplayName = "Hover_AnnotatedClipInBody_ShowsVideoNode")]
    [InlineData("clip = core.std.BlankClip()\nclip.width", "int", TestDisplayName = "Hover_NodeProperty_ShowsInt")]
    [InlineData("clip = core.std.BlankClip()\nclip.format", "VideoFormat", TestDisplayName = "Hover_FormatProperty_ShowsVideoFormat")]
    [InlineData("clip = core.std.BlankClip()\nclip.fps", "Fraction", TestDisplayName = "Hover_FpsProperty_ShowsFraction")]
    public void Hover_TypedName_ShowsType(string text, string expected)
    {
        var hover = VsService().Analyze(text, text.Length, Vs).Hover;

        Assert.NotNull(hover);
        Assert.Equal(expected, hover.Text);
    }

    [Fact]
    public void Hover_HeaderClipAndType_AreSilent()
    {
        const string text = "def f(clip: vs.VideoNode):";

        var clipHover = VsService().Analyze(text, text.IndexOf("clip", StringComparison.Ordinal) + 1, Vs).Hover;
        var typeHover = VsService().Analyze(text, text.IndexOf("VideoNode", StringComparison.Ordinal) + 1, Vs).Hover;
        var module = VsService().Analyze(text, text.IndexOf("vs.", StringComparison.Ordinal) + 1, Vs).Hover;

        Assert.Null(clipHover);
        Assert.Null(typeHover);
        Assert.NotNull(module);
        Assert.Equal("vapoursynth", module.Text);
    }

    [Fact]
    public void Hover_TupleAssignment_IsNotRoot()
    {
        const string text = "_MV_BLK = (4, 8, 16, 32, 64, 128)\n_MV_BLK";

        var hover = VsService().Analyze(text, text.Length, Vs).Hover;

        Assert.Null(hover);
    }

    [Fact]
    public void Hover_ParenthesizedClip_ShowsVideoNode()
    {
        const string text = "clip = (core.std.BlankClip())\nclip";

        var hover = VsService().Analyze(text, text.Length, Vs).Hover;

        Assert.NotNull(hover);
        Assert.Contains("VideoNode", hover.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Hover_NativeFunction_ShowsUnqualifiedSignature()
    {
        const string text = "core.std.BlankClip()";

        var hover = VsService().Analyze(text, text.IndexOf("BlankClip", StringComparison.Ordinal) + 1, Vs).Hover;

        Assert.NotNull(hover);
        Assert.StartsWith("BlankClip(", hover.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Hover_AssignedClip_ShowsVideoNode()
    {
        const string text = "clip = core.std.BlankClip()\nclip";

        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.NotNull(reply.Hover);
        Assert.Contains("VideoNode", reply.Hover.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Hover_Core_ShowsCoreType()
    {
        const string text = "core.std";

        var hover = VsService().Analyze(text, 2, Vs).Hover;

        Assert.NotNull(hover);
        Assert.Contains("Core", hover.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("plugin", hover.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Hover_PluginNamespace_ShowsPlugin()
    {
        const string text = "core.std";

        var hover = VsService().Analyze(text, text.Length, Vs).Hover;

        Assert.NotNull(hover);
        Assert.Contains("plugin", hover.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(": Core", hover.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("name = \"hello\"", TestDisplayName = "Hover_StringAssignment_ShowsStr")]
    [InlineData("name = \"a+b\"", TestDisplayName = "Hover_StringWithOperator_ShowsStr")]
    public void Hover_AssignedString_ShowsStr(string text)
    {
        var hover = VsService().Analyze(text, text.IndexOf("name", StringComparison.Ordinal) + 1, Vs).Hover;

        Assert.NotNull(hover);
        Assert.Equal("str", hover.Text);
    }

    [Fact]
    public void Hover_NativeReturnIdentifiers_StayCompatible()
    {
        const string text = """
            def as_str() -> str:
                return "x"
            def as_bool() -> bool:
                return True
            a = as_str()
            b = as_bool()
            """;

        var strHover = VsService().Analyze(text, text.IndexOf("a =", StringComparison.Ordinal) + 1, Vs).Hover;
        var boolHover = VsService().Analyze(text, text.IndexOf("b =", StringComparison.Ordinal) + 1, Vs).Hover;

        Assert.Equal("str", strHover?.Text);
        Assert.Equal("bool", boolHover?.Text);
    }
}
