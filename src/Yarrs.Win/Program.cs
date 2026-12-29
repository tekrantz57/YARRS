using Yarrs.Storage;

namespace Yarrs.Win;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        try
        {
            string path = args switch
            {
                [] => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YARRS", "yarrs.sqlite"),
                ["--db", var file] => file,
                _ => throw new ArgumentException("Usage: Yarrs.Win [--db path]")
            };
            Application.Run(new MainForm(new RegistrationStore(path)));
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "YARRS could not start", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
