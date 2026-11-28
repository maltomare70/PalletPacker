using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Threading;

namespace PalletPacker.App;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        // I binding WPF usano en-US di default: forziamo la cultura di sistema (es. virgola decimale in italiano).
        FrameworkElement.LanguageProperty.OverrideMetadata(
            typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag)));
        base.OnStartup(e);

        // Finché la finestra principale non è aperta, chiudere la splash non deve chiudere l'app.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var splash = new SplashWindow();
        splash.Show();
        await splash.Rendered; // i tempi si contano da quando la splash è davvero sullo schermo
        var clock = Stopwatch.StartNew();

        // La costruzione della finestra principale (vista 3D) blocca il thread dell'interfaccia:
        // si aspetta che l'animazione dei pacchi sia finita, così resta fluida.
        await WaitUntil(clock, SplashWindow.AnimationDuration);
        splash.Status = "Preparazione della vista 3D…";
        await Dispatcher.Yield(DispatcherPriority.Background); // lascia disegnare il nuovo testo

        MainWindow main;
        try
        {
            main = new MainWindow();
        }
        catch (Exception ex)
        {
            splash.Close();
            MessageBox.Show(ex.Message, "Pallet Packer - errore all'avvio", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        splash.Status = "Pronto.";
        await WaitUntil(clock, SplashWindow.MinimumDuration);

        MainWindow = main;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        main.Show();
        main.Activate();
        await splash.FadeOutAndCloseAsync();
    }

    private static Task WaitUntil(Stopwatch clock, TimeSpan moment)
    {
        var rest = moment - clock.Elapsed;
        return rest > TimeSpan.Zero ? Task.Delay(rest) : Task.CompletedTask;
    }
}
