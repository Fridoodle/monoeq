using Monoeq.UI;

namespace Monoeq;

static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        // Only one window: a second start brings the open one to the front. One that is just closing gets time to finish.
        using var mutex = new Mutex(false, @"Local\monoeq.popup");
        try
        {
            if (!mutex.WaitOne(0))
            {
                var window = System.Diagnostics.Process.GetProcessesByName("monoeq").Select(p => p.MainWindowHandle).FirstOrDefault(h => h != IntPtr.Zero);
                if (window != IntPtr.Zero) { WindowChrome.Restore(window); return; }
                if (!mutex.WaitOne(2000)) return;
            }
        }
        catch (AbandonedMutexException) { }
        Application.ThreadException += (_, e) => MessageBox.Show(e.Exception.Message, "monoeq", MessageBoxButtons.OK, MessageBoxIcon.Error);
        Application.Run(new Popup(Store.Default));
    }
}
