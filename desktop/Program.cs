using System;
using System.Windows.Forms;

namespace CamLabDesktop;

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
#if PDF_PREVIEW_SMOKE
        if (args.Length > 0 && args[0] == "--pdf-preview-native-smoke")
            return PdfPreviewPackagedSmoke.RunAsync(args).GetAwaiter().GetResult();
#endif
        ApplicationConfiguration.Initialize();
        AiDocDetector.WarmUpAsync();
        Application.Run(new MainForm());
        return 0;
    }
}

