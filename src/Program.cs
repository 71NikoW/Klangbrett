using KlangBrett.UI;

namespace KlangBrett;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        bool afterUpdate = args.Contains("--nach-update");
        using var mutex = new Mutex(true, "KlangBrett_SingleInstance_7F3A21", out bool created);
        if (!created && afterUpdate)
        {
            // Alte Version beendet sich gerade → bis zu 20 s warten
            try { created = mutex.WaitOne(TimeSpan.FromSeconds(20)); }
            catch (AbandonedMutexException) { created = true; }
        }
        if (!created)
        {
            MessageBox.Show("KlangBrett läuft bereits (siehe Infobereich unten rechts in der Taskleiste).",
                "KlangBrett", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Log.Info($"KlangBrett {Log.Version} gestartet" + (afterUpdate ? " (nach Update)" : ""));
        Updater.CleanupOldVersion();
        Application.ThreadException += (_, e) => ReportCrash(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) Log.Error("KB-900", "Absturz: " + ex.Message, ex);
        };
        Application.Run(new MainForm(afterUpdate));
        Log.Info("KlangBrett beendet");
    }

    private static void ReportCrash(Exception ex)
    {
        string text = Log.Error("KB-900", ex.GetType().Name + ": " + ex.Message, ex);
        bool copied = false;
        try { Clipboard.SetText(Log.BuildReport()); copied = true; } catch { /* Zwischenablage belegt */ }
        MessageBox.Show(
            "Unerwarteter Fehler " + text + "\n\n" +
            (copied ? "Der Fehlerbericht wurde in die Zwischenablage kopiert – einfach in den Chat einfügen (Strg+V)."
                    : "Fehlerbericht: Hilfe → Fehlerbericht kopieren.") +
            "\n\nKlangBrett läuft weiter.",
            "KlangBrett – Fehler", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}
