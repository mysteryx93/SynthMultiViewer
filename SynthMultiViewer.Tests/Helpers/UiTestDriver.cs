using Avalonia.Headless;
using Avalonia.Input;

namespace HanumanInstitute.SynthMultiViewer.Tests;

/// <summary>
/// Drives headless windows and viewer setup for interaction tests.
/// </summary>
internal class UiTestDriver
{
    /// <summary>
    /// Shows a headless window until the returned scope is disposed.
    /// </summary>
    public IDisposable Show(Window window)
    {
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return System.Reactive.Disposables.Disposable.Create(window.Close);
    }

    /// <summary>
    /// Sends a key gesture to a headless window.
    /// </summary>
    public void Press(Window window, Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPress(key, modifiers, PhysicalKey.None, null);
        window.KeyRelease(key, modifiers, PhysicalKey.None, null);
    }

    /// <summary>
    /// Runs the dispatcher until a state is reached, and fails when it never is.
    /// </summary>
    public async Task WaitForAsync(Func<bool> reached)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        Dispatcher.UIThread.RunJobs();
        while (!reached())
        {
            await Task.Delay(5, timeout.Token);
            Dispatcher.UIThread.RunJobs();
        }
    }

    /// <summary>
    /// Opens a viewer from a new script tab.
    /// </summary>
    public async Task OpenViewerAsync(MainViewModel model)
    {
        await model.New.Execute();
        await model.Run.Execute();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>
    /// Selects a viewer so its toolbar is available.
    /// </summary>
    public void ShowViewerToolbar(MainViewModel model)
    {
        model.SelectedItem = new ViewerViewModel { Kind = ScriptKind.VapourSynth };
        Dispatcher.UIThread.RunJobs();
    }
}
