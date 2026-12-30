using System.Windows;

namespace HeliumTranscribe.App;

public partial class App : Application
{
    public static string DataDir => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HeliumTranscribe");
}
