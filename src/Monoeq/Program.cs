using Monoeq.UI;

namespace Monoeq;

static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        // A popup that is just closing gets time to finish. One that stays, behind a file dialog, keeps the settings to itself.
        using var mutex = new Mutex(false, @"Local\monoeq.popup");
        try { if (!mutex.WaitOne(2000)) return; } catch (AbandonedMutexException) { }
        Application.ThreadException += (_, e) => MessageBox.Show(e.Exception.Message, "monoeq", MessageBoxButtons.OK, MessageBoxIcon.Error);
        Application.Run(new Popup(Store.Default));
    }
}
