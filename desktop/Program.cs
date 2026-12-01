using System;
using System.Windows.Forms;

namespace CamLabDesktop;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        AiDocDetector.WarmUpAsync();
        Application.Run(new MainForm());
    }
}

