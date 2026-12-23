using System.Diagnostics.CodeAnalysis;
using HanumanInstitute.ScriptAssist.VapourSynth;
using Moq;
using Xunit;

namespace HanumanInstitute.ScriptAssist.Tests.Host;

using static AssistHarness;

[SuppressMessage("Usage", "xUnit1051:Calls to methods which accept CancellationToken should use TestContext.Current.CancellationToken")]
public class ScriptLanguageFactoryTests : TestsBase
{
    public ScriptLanguageFactoryTests(ITestOutputHelper output) : base(output)
    {
    }

    [Fact]
    public void HostConstructor_RegistersVapourSynthAndAviSynth()
    {
        var factory = Languages();

        var vs = factory.Create(ScriptLanguage.VapourSynth);
        var avs = factory.Create(ScriptLanguage.AviSynth);

        Assert.True(factory.IsEnabled);
        Assert.NotNull(vs);
        Assert.NotNull(avs);
    }

    [Fact]
    public async Task Configure_Disabled_EnumeratesOnlyAfterEnabling()
    {
        // The background enumeration inherits the value set when it was started, however late it runs.
        var startedWhile = new AsyncLocal<string>();
        var enumerated = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var native = InitMock<IVapourSynthNativeCatalog>(n => n.Setup(x => x.Read())
            .Callback(() => enumerated.TrySetResult(startedWhile.Value)).Returns([]));
        var factory = Languages(native.Object);
        factory.IsEnabled = false;
        startedWhile.Value = "disabled";
        factory.Configure(ScriptLanguage.VapourSynth, "a");
        factory.IsEnabled = true;
        startedWhile.Value = "enabled";

        factory.Configure(ScriptLanguage.VapourSynth, "a");

        Assert.Equal("enabled", await enumerated.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void Create_Disabled_ReturnsNull()
    {
        var factory = Languages();
        factory.IsEnabled = false;

        var service = factory.Create(ScriptLanguage.VapourSynth);

        Assert.Null(service);
    }

    [Fact]
    public async Task GetAsync_EnumerationFailure_IsCached()
    {
        const string text = "im";
        var source = new FakeSymbolSource(_ => throw new InvalidOperationException());
        var cache = new CatalogCache(source);
        cache.Configure("path1", enumerate: true);
        var service = new LanguageService(new VapourSynthLanguage(), cache);

        for (var i = 0; i < 5; i++)
        {
            Assert.Contains((await service.GetAsync(text, 2, CancellationToken.None)).Items,
                x => x.InsertionText == "import");
            cache.Configure("path1", enumerate: true);
        }

        Assert.Equal(1, source.Enumerations);
    }

    [Fact]
    public async Task Refresh_SameKey_EnumeratesOnceUntilForced()
    {
        var source = new FakeSymbolSource();
        var cache = new CatalogCache(source);
        cache.Configure("path1", enumerate: true);
        await cache.GetAsync(CancellationToken.None);
        cache.Configure("path1", enumerate: true);
        await cache.GetAsync(CancellationToken.None);

        cache.Configure("path2", enumerate: true);
        await cache.GetAsync(CancellationToken.None);

        cache.Refresh();
        await cache.GetAsync(CancellationToken.None);

        Assert.Equal(3, source.Enumerations);
    }

    [Fact]
    public async Task Refresh_ForcedFailure_KeepsLastCatalog()
    {
        var source = new FakeSymbolSource(count => count == 1
            ? [new Symbol("core.std.Crop", ["clip:vnode"])]
            : throw new InvalidOperationException());
        var cache = new CatalogCache(source);
        cache.Configure("path1", enumerate: true);

        var first = await cache.GetAsync(CancellationToken.None);
        cache.Refresh();
        var second = await cache.GetAsync(CancellationToken.None);

        Assert.Equal("core.std.Crop", Assert.Single(first).Name);
        Assert.Equal("core.std.Crop", Assert.Single(second).Name);
        Assert.Equal(2, source.Enumerations);
    }

    [Fact]
    public async Task Refresh_SupersededSuccess_KeepsCurrentFallback()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var timeout = TimeSpan.FromSeconds(10);
        var source = new FakeSymbolSource(Enumerate);
        var cache = new CatalogCache(source);
        cache.Configure("key", enumerate: true);
        var slow = cache.GetAsync(CancellationToken.None);
        try
        {
            await started.Task.WaitAsync(timeout);
            cache.Refresh();
            await cache.GetAsync(CancellationToken.None).WaitAsync(timeout);
        }
        finally
        {
            release.TrySetResult();
        }
        await slow.WaitAsync(timeout);
        IReadOnlyList<Symbol> Enumerate(int count)
        {
            switch (count)
            {
                case 1:
                    started.SetResult();
                    release.Task.WaitAsync(timeout).GetAwaiter().GetResult();
                    return [new("Original", null)];
                case 2:
                    return [new("Current", null)];
                default:
                    throw new InvalidOperationException();
            }
        }

        cache.Refresh();
        var fallback = await cache.GetAsync(CancellationToken.None).WaitAsync(timeout);

        Assert.Equal("Current", Assert.Single(fallback).Name);
    }

    [Fact]
    public async Task Refresh_ReusedCatalogList_SnapshotsNewSymbols()
    {
        const string text = "core.std.";
        var functions = new List<VapourSynthFunction>
        {
            new("std", "Before", "clip:vnode", "clip:vnode;")
        };
        var native = InitMock<IVapourSynthNativeCatalog>(n => n.Setup(x => x.Read()).Returns(functions));
        var factory = Languages(native.Object);
        var service = factory.Create(ScriptLanguage.VapourSynth)!;
        var first = await service.GetAsync(text, text.Length, CancellationToken.None);
        Assert.Contains(first.Items, x => x.InsertionText == "Before");
        functions.Clear();
        functions.Add(new("std", "After", "clip:vnode", "clip:vnode;"));

        factory.Refresh();

        var second = await service.GetAsync(text, text.Length, CancellationToken.None);
        Assert.Contains(second.Items, x => x.InsertionText == "After");
        Assert.DoesNotContain(second.Items, x => x.InsertionText == "Before");
    }

    [Fact]
    public void Configure_NewKey_InvalidatesIncludeCache()
    {
        const string text = "import helper as h\nh.";
        var current = "def Old():\n    return 1\n";
        var includes = Includes((_, _) => new IncludeFile("/plugins/helper.py", current));
        var factory = Languages(vapoursynthIncludes: includes);
        var service = (LanguageService)factory.Create(ScriptLanguage.VapourSynth)!;
        var native = Array.Empty<Symbol>();
        Assert.Contains(service.Analyze(text, text.Length, native).Items, x => x.InsertionText == "Old");
        current = "def New():\n    return 1\n";

        factory.Configure(ScriptLanguage.VapourSynth, "other");

        var reply = service.Analyze(text, text.Length, native);
        Assert.Contains(reply.Items, x => x.InsertionText == "New");
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "Old");
    }

    [Fact]
    public async Task Refresh_WhenDisabled_EnumeratesCatalog()
    {
        var enumerated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var native = InitMock<IVapourSynthNativeCatalog>(n => n.Setup(x => x.Read())
            .Callback(() => enumerated.TrySetResult()).Returns([]));
        var factory = Languages(native.Object);
        factory.IsEnabled = false;

        factory.Refresh();

        await enumerated.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Refresh_ThenConfigureSameKey_DoesNotEnumerateAgain()
    {
        const string text = "im";
        var native = InitMock<IVapourSynthNativeCatalog>(n => n.Setup(x => x.Read()).Returns([]));
        var factory = Languages(native.Object);
        factory.Configure(ScriptLanguage.VapourSynth, "A");
        var service = factory.Create(ScriptLanguage.VapourSynth)!;
        await service.GetAsync(text, text.Length, CancellationToken.None);
        native.Verify(n => n.Read(), Times.Once);

        factory.Refresh();
        await service.GetAsync(text, text.Length, CancellationToken.None);
        factory.Configure(ScriptLanguage.VapourSynth, "A");
        await service.GetAsync(text, text.Length, CancellationToken.None);

        native.Verify(n => n.Read(), Times.Exactly(2));
    }

    [Fact]
    public async Task Refresh_DuringEnumeration_OlderRequestReturnsCurrentCatalog()
    {
        const string text = "core.demo.";
        using var release = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = 0;
        var native = new Mock<IVapourSynthNativeCatalog>();
        native.Setup(x => x.Read()).Returns(Read);
        var factory = Languages(native.Object);
        var service = factory.Create(ScriptLanguage.VapourSynth)!;
        IReadOnlyList<VapourSynthFunction> Read()
        {
            if (Interlocked.Increment(ref reads) > 1)
            {
                return [new("demo", "New", "", "")];
            }

            started.SetResult();
            release.Wait(TimeSpan.FromSeconds(10));
            return [new("demo", "Old", "", "")];
        }

        var completion = service.GetAsync(text, text.Length, CancellationToken.None);
        var browse = factory.BrowseAsync(ScriptLanguage.VapourSynth, "", CancellationToken.None);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        factory.Refresh();
        release.Set();
        var reply = await completion.WaitAsync(TimeSpan.FromSeconds(5));
        var groups = await browse.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("New", Assert.Single(reply.Items).InsertionText);
        Assert.Equal("New", Assert.Single(Assert.Single(groups).Functions).Name);
    }
}
