namespace SolidCraftTrayApp;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        bool startInTray = args.Any(a => a.Equals("--background", StringComparison.OrdinalIgnoreCase));
        Application.Run(new MainForm(startInTray));
    }
}
