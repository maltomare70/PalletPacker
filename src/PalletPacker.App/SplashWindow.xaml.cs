using System.Reflection;
using System.Windows;
using System.Windows.Media.Animation;

namespace PalletPacker.App;

/// <summary>Finestra di avvio: animazione del pallet che si riempie mentre si prepara la finestra principale.</summary>
public partial class SplashWindow : Window
{
    /// <summary>Fine dell'animazione dei pacchi, contata da quando la splash è disegnata sullo schermo.</summary>
    public static readonly TimeSpan AnimationDuration = TimeSpan.FromSeconds(1.2);

    /// <summary>Durata minima della splash (dalla comparsa), così l'animazione si vede tutta anche su PC veloci.</summary>
    public static readonly TimeSpan MinimumDuration = TimeSpan.FromSeconds(1.6);

    private readonly TaskCompletionSource _rendered = new();

    /// <summary>Completato quando la splash è stata disegnata la prima volta (e l'animazione è partita).</summary>
    public Task Rendered => _rendered.Task;

    public SplashWindow()
    {
        InitializeComponent();
        ContentRendered += (_, _) => _rendered.TrySetResult();
        var v = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = v is null ? "" : $"Versione {v.Major}.{v.Minor}.{v.Build}";
        DemoBadge.Visibility = Demo.IsActive ? Visibility.Visible : Visibility.Collapsed;
    }

    public string Status
    {
        get => StatusText.Text;
        set => StatusText.Text = value;
    }

    /// <summary>Dissolvenza in uscita, poi chiude la finestra.</summary>
    public Task FadeOutAndCloseAsync()
    {
        var done = new TaskCompletionSource();
        var fade = new DoubleAnimation(0, TimeSpan.FromSeconds(0.3)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
        fade.Completed += (_, _) => { Close(); done.TrySetResult(); };
        BeginAnimation(OpacityProperty, fade);
        return done.Task;
    }
}
