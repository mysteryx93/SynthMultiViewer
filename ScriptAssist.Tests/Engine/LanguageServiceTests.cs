using HanumanInstitute.ScriptAssist.AviSynth;
using System.Diagnostics.CodeAnalysis;
using HanumanInstitute.ScriptAssist.VapourSynth;
using Xunit;

// ReSharper disable AccessToModifiedClosure

namespace HanumanInstitute.ScriptAssist.Tests.Engine;

using static AssistHarness;

[SuppressMessage("Usage", "xUnit1051:Calls to methods which accept CancellationToken should use TestContext.Current.CancellationToken")]
public class LanguageServiceTests
{
    [Fact]
    public void Invalidate_IncludeSnapshots_RefreshesMembers()
    {
        const string text = "import helper as h\nh.";
        var current = "def Old():\n    return 1\n";
        var catalog = Catalog();
        var service = new LanguageService(new VapourSynthLanguage(Includes(Read)), catalog);
        var native = Array.Empty<Symbol>();
        Assert.Contains(service.Analyze(text, text.Length, native).Items, x => x.InsertionText == "Old");
        current = "def New():\n    return 1\n";
        Assert.Contains(service.Analyze(text, text.Length, native).Items, x => x.InsertionText == "Old");
        IncludeFile? Read(string specifier, string? _) => specifier == "helper"
            ? new IncludeFile("/plugins/helper.py", current) : null;

        service.Invalidate();

        var refreshed = service.Analyze(text, text.Length, native);
        Assert.Contains(refreshed.Items, x => x.InsertionText == "New");
        Assert.DoesNotContain(refreshed.Items, x => x.InsertionText == "Old");
    }

    [Fact]
    public async Task Invalidate_ReadStillInFlight_DoesNotCacheStaleFile()
    {
        const string text = "import helper as h\nh.";
        using var started = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        var current = "def Old(): pass\n";
        var service = VsService(Includes(Read));
        var stale = service.GetAsync(text, text.Length, CancellationToken.None);
        try
        {
            Assert.True(started.Wait(TimeSpan.FromSeconds(5)));
            current = "def New(): pass\n";
            service.Invalidate();
        }
        finally
        {
            release.Set();
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stale.WaitAsync(TimeSpan.FromSeconds(5)));
        IncludeFile? Read(string specifier, string? _)
        {
            var file = new IncludeFile("/plugins/helper.py", current);
            started.Set();
            release.Wait(TimeSpan.FromSeconds(10));
            return file;
        }

        var reply = await service.GetAsync(text, text.Length, CancellationToken.None);

        Assert.Equal("New", Assert.Single(reply.Items).InsertionText);
    }

    [Fact]
    public void Refresh_RepeatedFromImport_ReadsHelperOnce()
    {
        var reads = 0;
        var helper = string.Concat(Enumerable.Range(0, 30)
            .Select(i => $"def Filter{i}(clip) -> vs.VideoNode:\n    return clip\n"));
        var service = VsService(Includes(Read));
        var text = string.Concat(Enumerable.Range(0, 30).Select(i => $"from helper import Filter{i}\n")) +
            "core.std.Crop(";
        IncludeFile? Read(string specifier, string? _)
        {
            reads++;
            return specifier == "helper" ? new IncludeFile("/plugins/helper.py", helper) : null;
        }

        service.Analyze(text, text.Length, Vs);

        Assert.Equal(1, reads);
    }

    [Fact]
    public void Refresh_RepeatedFromImport_DoesNotRereadUntilInvalidate()
    {
        var reads = 0;
        var helper = string.Concat(Enumerable.Range(0, 30)
            .Select(i => $"def Filter{i}(clip) -> vs.VideoNode:\n    return clip\n"));
        var service = VsService(Includes(Read));
        var text = string.Concat(Enumerable.Range(0, 30).Select(i => $"from helper import Filter{i}\n")) +
            "core.std.Crop(";
        service.Analyze(text, text.Length, Vs);
        reads = 0;
        IncludeFile? Read(string specifier, string? _)
        {
            reads++;
            return specifier == "helper" ? new IncludeFile("/plugins/helper.py", helper) : null;
        }

        service.Analyze(text + "\n", text.Length, Vs);

        Assert.Equal(0, reads);
    }

    [Fact]
    public void Refresh_RepeatedFromImport_RereadsAfterInvalidate()
    {
        var reads = 0;
        var helper = string.Concat(Enumerable.Range(0, 30)
            .Select(i => $"def Filter{i}(clip) -> vs.VideoNode:\n    return clip\n"));
        var service = VsService(Includes(Read));
        var text = string.Concat(Enumerable.Range(0, 30).Select(i => $"from helper import Filter{i}\n")) +
            "core.std.Crop(";
        service.Analyze(text, text.Length, Vs);
        reads = 0;
        service.Analyze(text + "\n", text.Length, Vs);
        service.Invalidate();
        IncludeFile? Read(string specifier, string? _)
        {
            reads++;
            return specifier == "helper" ? new IncludeFile("/plugins/helper.py", helper) : null;
        }

        service.Analyze(text, text.Length, Vs);

        Assert.Equal(1, reads);
    }

    [Fact]
    public void GetAsync_TwoDocuments_KeepsSnapshotCache()
    {
        const string a = "def one():\n    pass\ncore.ns.F0(";
        const string b = "def two():\n    pass\ncore.ns.F0(";
        var catalog = Enumerable.Range(0, 40)
            .Select(i => new Symbol("core.ns.F" + i, ["clip:vnode"], ReturnType: "clip:vnode;"))
            .ToArray();
        var language = new FakeLanguage(new VapourSynthLanguage());
        var service = new LanguageService(language, Catalog(catalog));
        Assert.NotNull(service.Analyze(a, a.Length, catalog).Insight);
        Assert.NotNull(service.Analyze(b, b.Length, catalog).Insight);
        var binds = language.Binds;
        Assert.Equal(2, binds);

        var secondA = service.Analyze(a, a.Length, catalog);
        var secondB = service.Analyze(b, b.Length, catalog);

        Assert.NotNull(secondA.Insight);
        Assert.NotNull(secondB.Insight);
        Assert.Equal(binds, language.Binds);
    }

    [Fact]
    public async Task GetAsync_ParallelDocuments_ShareIncludeCache()
    {
        const int count = 8;
        const string text = "from helper import Filter\nFilter(";
        using var together = new Barrier(count);
        var service = VsService(Includes(Read));
        IncludeFile? Read(string specifier, string? _)
        {
            // Every document has to reach the cold cache before any of them can fill it.
            Assert.True(together.SignalAndWait(TimeSpan.FromSeconds(10)));
            return specifier == "helper" ? new("/plugins/helper.py", "def Filter(clip):\n    return clip\n") : null;
        }

        var requests = Enumerable.Range(0, count).Select(i => Task.Factory.StartNew(
            () => service.Analyze(text, text.Length, Vs, documentPath: $"/scripts/{i}.vpy"),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default));
        var results = await Task.WhenAll(requests).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.All(results, reply => Assert.Equal("Filter", reply.Insight?.Overloads[0].Name));
    }

    [Fact]
    public async Task GetAsync_ParallelSameSnapshot_BindsOnce()
    {
        const string text = "core.std.BlankClip(";
        using var started = new ManualResetEventSlim(false);
        using var proceed = new ManualResetEventSlim(false);
        var catalog = new[] { new Symbol("core.std.BlankClip", ["clip:vnode"], ReturnType: "clip:vnode;") };
        var language = new FakeLanguage(new VapourSynthLanguage(), started, proceed);
        var service = new LanguageService(language, Catalog(catalog));
        var first = service.GetAsync(text, text.Length, CancellationToken.None);
        Assert.True(started.Wait(TimeSpan.FromSeconds(5)));
        var second = service.GetAsync(text, text.Length, CancellationToken.None);

        proceed.Set();
        var results = await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, language.Binds);
        Assert.All(results, reply => Assert.NotNull(reply.Insight));
    }

    [Fact]
    public async Task GetAsync_CancelledEditorWaiter_BrowseStillCompletes()
    {
        const string text = "import helper as h\nh.";
        using var started = new ManualResetEventSlim(false);
        using var proceed = new ManualResetEventSlim(false);
        var reads = 0;
        var service = new LanguageService(new VapourSynthLanguage(Includes(Read)), Catalog());
        using var cts = new CancellationTokenSource();
        var first = service.GetAsync(text, text.Length, cts.Token);
        Assert.True(started.Wait(TimeSpan.FromSeconds(5)));
        var browse = service.BrowseAsync(text, CancellationToken.None);
        IncludeFile? Read(string specifier, string? _)
        {
            if (specifier != "helper")
            {
                return null;
            }

            Interlocked.Increment(ref reads);
            started.Set();
            Assert.True(proceed.Wait(TimeSpan.FromSeconds(10)));
            return new IncludeFile("/plugins/helper.py", "def Old():\n    return 1\n");
        }

        cts.Cancel();
        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            proceed.Set();
        }

        var groups = await browse.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, reads);
        Assert.Contains(groups.SelectMany(group => group.Functions), row => row.Name == "Old");
    }

    [Fact]
    public async Task Invalidate_OverlappingRequest_LateReadDoesNotReplaceResult()
    {
        const string text = "import helper as h\nh.";
        using var started = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        var reads = 0;
        var service = VsService(Includes(Read));
        var stale = service.GetAsync(text, text.Length, CancellationToken.None);
        try
        {
            Assert.True(started.Wait(TimeSpan.FromSeconds(5)));
            service.Invalidate();
            var current = await service.GetAsync(text, text.Length, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
            release.Set();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stale.WaitAsync(TimeSpan.FromSeconds(5)));

            // A different text binds again and so reads whatever the late include left in the cache.
            var later = await service.GetAsync(text + " ", text.Length, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal("New", Assert.Single(current.Items).InsertionText);
            Assert.Equal("New", Assert.Single(later.Items).InsertionText);
        }
        finally
        {
            release.Set();
        }

        IncludeFile? Read(string specifier, string? _)
        {
            if (Interlocked.Increment(ref reads) > 1)
            {
                return new("/plugins/helper.py", "def New(): pass\n");
            }

            started.Set();
            release.Wait(TimeSpan.FromSeconds(10));
            return new("/plugins/helper.py", "def Old(): pass\n");
        }
    }

    [Fact]
    public async Task GetAsync_FailedBrowseBuild_Retries()
    {
        const string text = "import helper as h\nh.";
        var reads = 0;
        var service = VsService(Includes(Read));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.BrowseAsync(text, CancellationToken.None));
        IncludeFile? Read(string specifier, string? _) => ++reads == 1
            ? throw new InvalidOperationException("Transient include failure")
            : new IncludeFile("/plugins/helper.py", "def Ready():\n    pass\n");

        var reply = await service.GetAsync(text, text.Length, CancellationToken.None);

        Assert.Equal(2, reads);
        Assert.Contains(reply.Items, item => item.InsertionText == "Ready");
    }

    [Fact]
    public async Task GetAsync_AbandonedBuild_RetriesBeforeOldReadReturns()
    {
        const string text = "import helper as h\nh.";
        using var started = new ManualResetEventSlim(false);
        using var proceed = new ManualResetEventSlim(false);
        using var cts = new CancellationTokenSource();
        var reads = 0;
        var service = VsService(Includes(Read));
        var first = service.GetAsync(text, text.Length, cts.Token);
        try
        {
            Assert.True(started.Wait(TimeSpan.FromSeconds(5)));
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(TimeSpan.FromSeconds(5)));

            var reply = await service.GetAsync(text, text.Length, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Contains(reply.Items, item => item.InsertionText == "New");
        }
        finally
        {
            proceed.Set();
        }

        IncludeFile? Read(string specifier, string? fromPath)
        {
            if (specifier != "helper")
            {
                return null;
            }

            if (Interlocked.Increment(ref reads) == 1)
            {
                started.Set();
                proceed.Wait(TimeSpan.FromSeconds(10));
                return new("/plugins/helper.py", "def Old(): pass\n");
            }

            return new("/plugins/helper.py", "def New(): pass\n");
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetAsync_DeferredIncludeReads_RetriesUnchangedText(bool python)
    {
        var includes = Includes(Read);
        ILanguage language = python ? new VapourSynthLanguage(includes) : new AviSynthLanguage(includes);
        var budget = python ? IncludeCache<VapourSynthModuleParse>.ImportWorkLimit :
            IncludeCache<AviSynthInclude>.ImportWorkLimit;
        var imports = Enumerable.Range(0, budget).Select(i => python ? $"import prefix{i}" : $"Import(\"prefix{i}\")");
        var text = string.Join('\n', imports) + (python ? "\nimport target\ntarget.Tail(" : "\nImport(\"target\")\nTail(");
        var service = new LanguageService(language, Catalog());
        var cold = await service.GetAsync(text, text.Length, CancellationToken.None);
        IncludeFile? Read(string specifier, string? path)
        {
            var suffix = python ? ".py" : ".avsi";
            var source = specifier != "target" ? "" :
                python ? "def Tail(strength: int): pass" : "function Tail(int strength) { strength }";
            return new("/plugins/" + specifier + suffix, source);
        }

        var warm = await service.GetAsync(text, text.Length, CancellationToken.None);

        Assert.Null(cold.Insight);
        Assert.Equal("Tail", warm.Insight?.Overloads[0].DisplayName);
    }

    [Fact]
    public void GetAsync_FullCache_EvictsLeastRecentlyUsedSnapshot()
    {
        const string text = "core.std.";
        var language = new FakeLanguage(new VapourSynthLanguage());
        var service = new LanguageService(language, Catalog());
        for (var i = 0; i < LanguageService.SnapshotLimit; i++)
        {
            Open(i);
        }
        Open(0);
        Open(LanguageService.SnapshotLimit);
        var full = language.Binds;
        void Open(int document) => service.Analyze(text, text.Length, Vs, documentPath: $"/doc{document}.vpy");

        Open(0);
        var recent = language.Binds;
        Open(1);

        Assert.Equal(full, recent);
        Assert.Equal(full + 1, language.Binds);
    }

    [Fact]
    public void Bind_ImportedFunctions_RetainedBytesIsStable()
    {
        const string helper = "def Filter(clip):\n    return clip\n";
        const string text = "from helper import Filter\nFilter(";
        var language = new VapourSynthLanguage(Includes("helper", helper));
        var bindings = language.Bind(text, Vs, CancellationToken.None, "/script.vpy");

        var first = bindings.RetainedBytes();
        var second = bindings.RetainedBytes();

        Assert.True(first > 0);
        Assert.Equal(first, second);
    }

    [Fact]
    public void RetainedBytes_MaterializedView_CountsItsNamesAndSymbols()
    {
        var text = string.Concat(Enumerable.Range(0, 200).Select(i => $"name{i} = 1\ndef function{i}(): pass\n")) +
            "def f():\n    x = 1\n";
        var bindings = new VapourSynthLanguage().Bind(text, [], CancellationToken.None);
        var view = bindings.At(text.IndexOf("x =", StringComparison.Ordinal));
        var empty = bindings.RetainedBytes();

        var names = view.Names.Count;
        var withNames = bindings.RetainedBytes();
        var symbols = view.BufferSymbols.Count;
        var withSymbols = bindings.RetainedBytes();

        Assert.True(withNames - empty > names * sizeof(char));
        Assert.True(withSymbols - withNames > symbols * sizeof(char));
    }

    [Fact]
    public void RetainedBytes_LargerImportedModule_CountsItsContents()
    {
        const string text = "import helper as h\n";
        const string small = "def f(): pass\n";
        var functions = string.Concat(Enumerable.Range(0, 200).Select(i => $"def function{i}(argument): pass\n"));

        var one = new VapourSynthLanguage(Includes("helper", small)).Bind(text, [], CancellationToken.None).RetainedBytes();
        var many = new VapourSynthLanguage(Includes("helper", functions)).Bind(text, [], CancellationToken.None).RetainedBytes();

        Assert.True(many - one > functions.Length);
    }

    [Fact]
    public void RetainedBytes_RepeatedAssignment_CountsEachWrite()
    {
        const string assignment = "x = 1\n";
        const int count = 200;

        var once = new VapourSynthLanguage().Bind(assignment, [], CancellationToken.None).RetainedBytes();
        var repeated = new VapourSynthLanguage().Bind(string.Concat(Enumerable.Repeat(assignment, count)), [],
            CancellationToken.None).RetainedBytes();

        Assert.True(repeated - once > count * sizeof(int));
    }

    [Fact]
    public void Bind_WithoutSnapshot_LeavesDocumentIncludesPinned()
    {
        const string path = "/a.avs";
        const string text = "Import(\"kept.avsi\")\n";
        var reads = 0;
        var language = new AviSynthLanguage(Includes(Read));
        var service = new LanguageService(language, Catalog());
        service.Analyze(text, 0, [], documentPath: path);
        language.Bind("Version()", [], CancellationToken.None, path);
        for (var document = 0; document < 3; document++)
        {
            // Unrelated lookups push out everything that no document pins.
            var other = string.Concat(Enumerable.Range(0, 200).Select(i => $"Import(\"missing{document}_{i}.avsi\")\n"));
            service.Analyze(other, 0, [], documentPath: $"/other{document}.avs");
        }
        IncludeFile? Read(string specifier, string? _)
        {
            if (specifier != "kept.avsi")
            {
                return null;
            }

            reads++;
            return new("/kept.avsi", "function Kept(clip c) { c }");
        }

        service.Analyze(text + "Kept()", 0, [], documentPath: path);

        Assert.Equal(1, reads);
    }

    [Fact]
    public void GetAsync_CachedSnapshot_AnalyzesOffCaller()
    {
        var language = new FakeLanguage(new VapourSynthLanguage());
        var service = new LanguageService(language, Catalog(Vs.ToArray()));
        const string text = "core.std.Blank";
        Thread? caller = null;
        Exception? error = null;
        var worker = new Thread(() =>
        {
            try
            {
                service.GetAsync(text, text.Length, CancellationToken.None).GetAwaiter().GetResult();
                language.LastMembersThread = null;
                caller = Thread.CurrentThread;
                service.GetAsync(text, text.Length, CancellationToken.None).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });

        worker.Start();
        var finished = worker.Join(TimeSpan.FromSeconds(10));

        Assert.True(finished);
        Assert.Null(error);
        Assert.NotNull(language.LastMembersThread);
        Assert.NotSame(caller, language.LastMembersThread);
    }
}
