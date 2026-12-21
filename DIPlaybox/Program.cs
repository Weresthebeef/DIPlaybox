using System.Windows.Forms;
namespace DIPlaybox;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (args.Length > 0 && CommaBeefForm.Supports(args[0]))
        {
            Application.Run(new CommaBeefForm(args[0]));
            return;
        }
        Application.Run(new MainForm(args.Length > 0 ? args[0] : null));
    }
}
