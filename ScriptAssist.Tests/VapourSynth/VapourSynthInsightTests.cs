using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace HanumanInstitute.ScriptAssist.Tests.VapourSynth;

using static AssistHarness;

[SuppressMessage("Usage", "xUnit1051:Calls to methods which accept CancellationToken should use TestContext.Current.CancellationToken")]
public class VapourSynthInsightTests
{
    [Theory]
    [InlineData("""
        def Filter(clip) -> vs.VideoNode:
            return clip
        Filter = 2
        Filter(
        """, TestDisplayName = "Insight_Assignment_ShadowsFunctionSymbol")]
    [InlineData("""
        def Filter(clip) -> vs.VideoNode:
            return clip
        class Filter:
            pass
        Filter(
        """, TestDisplayName = "Insight_ClassBinding_InvalidatesFunction")]
    public void Insight_LaterBinding_ShadowsFunction(string text)
    {
        var insight = VsService().Analyze(text, text.Length, Vs).Insight;

        Assert.True(insight == null || insight.Overloads.All(x => x.Name != "Filter"));
    }

    [Fact]
    public void Insight_ImportedAssignment_ShadowsFunctionSymbol()
    {
        const string helper = "def Filter(clip) -> vs.VideoNode:\n    return clip\n";
        var service = VsService(Includes("helper", helper));
        const string text = "from helper import Filter\nFilter = 2\nFilter(";

        var insight = service.Analyze(text, text.Length, Vs).Insight;

        Assert.True(insight == null || insight.Overloads.All(x => x.Name != "Filter"));
    }

    [Fact]
    public void Insight_LaterImport_ReplacesEarlierValue()
    {
        const string helper = "def Filter(clip) -> vs.VideoNode:\n    return clip\n";
        var service = VsService(Includes("helper", helper));
        const string text = "Filter = 1\nfrom helper import Filter\nFilter(";

        var insight = service.Analyze(text, text.Length, Vs).Insight;

        Assert.NotNull(insight);
        Assert.Equal("Filter", insight.Overloads[0].Name);
    }

    [Fact]
    public void Insight_LaterDef_ReplacesEarlierValue()
    {
        const string text = """
            Filter = 1
            def Filter(clip) -> vs.VideoNode:
                return clip
            Filter(
            """;

        var insight = VsService().Analyze(text, text.Length, Vs).Insight;

        Assert.NotNull(insight);
        Assert.Equal("Filter", insight.Overloads[0].Name);
    }

    [Fact]
    public void Insight_UnclosedHeader_DoesNotHideLaterFunction()
    {
        const string text = """
            def broken(clip
            def good(clip, radius=2):
                return clip
            good(
            """;

        var insight = VsService().Analyze(text, text.Length, Vs).Insight;

        Assert.NotNull(insight);
        Assert.Equal("good", insight.Overloads[0].Name);
        Assert.Contains("radius=2", insight.Overloads[0].Signature);
    }

    [Fact]
    public void Insight_ImportedUnclosedHeader_DoesNotHideLaterFunction()
    {
        const string helper = """
            def broken(clip
            def Filter(clip, radius=2):
                return clip
            """;
        var service = VsService(Includes("helper", helper));
        const string text = "from helper import Filter\nFilter(";

        var insight = service.Analyze(text, text.Length, Vs).Insight;

        Assert.NotNull(insight);
        Assert.Equal("Filter", insight.Overloads[0].Name);
    }

    [Theory]
    [InlineData("core.std.Crop([0),\n", TestDisplayName = "Insight_MismatchedDelimiter_ClosesCall")]
    [InlineData("""
        core.std.Crop([0)
        x = 1
        """, TestDisplayName = "Insight_MismatchedDelimiter_AllowsLaterStatement")]
    public void Insight_MismatchedDelimiter_LeavesCall(string text)
    {
        var reply = VsService().Analyze(text, text.Length, Vs);

        Assert.Null(reply.Insight);
    }

    [Fact]
    public void Insight_QueryVideoFormat_ShowsParameters()
    {
        const string text = "core.query_video_format(";

        var insight = VsService().Analyze(text, text.Length, Vs).Insight;

        Assert.NotNull(insight);
        Assert.Contains(insight.Overloads[0].Parameters!, x => x.Contains("subsampling_w", StringComparison.Ordinal));
    }

    [Fact]
    public void Insight_DirectFunctionAlias_KeepsOverload()
    {
        const string text = """
            crop = core.std.Crop
            crop(
            """;

        var insight = VsService().Analyze(text, text.Length, Vs).Insight;

        Assert.NotNull(insight);
        Assert.Equal("core.std.Crop", insight.Overloads[0].Name);
    }

    [Fact]
    public void Insight_ImportedFunctionAlias_PreservesIdentity()
    {
        const string helper = "def Filter(clip, radius=2):\n    return clip\n";
        var service = VsService(Includes("helper", helper));
        const string text = """
            import helper
            alias = helper.Filter
            alias(
            """;

        var insight = service.Analyze(text, text.Length, Vs).Insight;

        Assert.NotNull(insight);
        Assert.Equal("Filter", insight.Overloads[0].Name);
        Assert.Contains("radius=2", insight.Overloads[0].Signature);
    }

    [Fact]
    public void Insight_ImportedAlias_OverridesLocalFunction()
    {
        const string helper = "def Filter(clip, radius=2):\n    return clip\n";
        var service = VsService(Includes("helper", helper));
        const string text = """
            def Filter(x):
                return x
            import helper
            alias = helper.Filter
            alias(
            """;

        var insight = service.Analyze(text, text.Length, Vs).Insight;

        Assert.NotNull(insight);
        Assert.Contains("radius=2", insight.Overloads[0].Signature);
    }

    [Fact]
    public void Insight_HostFunctionAlias_PreservesIdentity()
    {
        const string text = """
            def query_video_format():
                return 1
            fmt = core.query_video_format
            fmt(
            """;

        var insight = VsService().Analyze(text, text.Length, Vs).Insight;

        Assert.NotNull(insight);
        Assert.Contains("subsampling_w", insight.Overloads[0].Signature);
    }

    [Fact]
    public void Insight_ReboundAlias_KeepsOriginalFunction()
    {
        const string text = """
            def Filter(clip, radius=2):
                return clip
            alias = Filter
            def Filter(x):
                return x
            alias(
            """;

        var insight = VsService().Analyze(text, text.Length, Vs).Insight;

        Assert.NotNull(insight);
        Assert.Contains("radius=2", insight.Overloads[0].Signature);
    }

    [Fact]
    public void Insight_UnknownReturnCall_DoesNotRemainCallable()
    {
        const string text = """
            def get_number():
                return 1
            result = get_number()
            result(
            """;

        var insight = VsService().Analyze(text, text.Length, Vs).Insight;

        Assert.True(insight == null || insight.Overloads.All(x => x.Name != "get_number"));
    }

    [Theory]
    [InlineData("""
        clip = core.std.BlankClip()
        clip.std.AudioTrim(
        """, TestDisplayName = "Insight_BoundAudioFilterOnVideo_IsRejected")]
    [InlineData("""
        clip = core.std.BlankClip()
        fn = clip.std.AudioTrim
        fn(
        """, TestDisplayName = "Insight_BoundAudioFilterAlias_IsRejected")]
    public void Insight_AudioFilterOnVideo_IsRejected(string text)
    {
        var insight = VsService().Analyze(text, text.Length, Vs).Insight;

        Assert.True(insight == null || insight.Overloads.All(x => x.Name != "core.std.AudioTrim"));
    }

    [Fact]
    public void Insight_AliasedUserCore_KeepsFunction()
    {
        const string text = """
            def core() -> vs.VideoNode:
                return None
            make = core
            make(
            """;

        var insight = VsService().Analyze(text, text.Length, Vs).Insight;

        Assert.NotNull(insight);
        Assert.Equal("core", insight.Overloads[0].Name);
    }

    [Fact]
    public void Insight_FormatReplace_ShowsParameters()
    {
        const string text = "fmt = core.query_video_format(vs.YUV, vs.INTEGER, 8)\nfmt.replace(";

        var insight = VsService().Analyze(text, text.Length, Vs).Insight;

        Assert.NotNull(insight);
        Assert.Contains(insight.Overloads[0].Parameters!, x => x.Contains("color_family", StringComparison.Ordinal));
        Assert.Contains(insight.Overloads[0].Parameters!, x => x.Contains("bits_per_sample", StringComparison.Ordinal));
    }
}
