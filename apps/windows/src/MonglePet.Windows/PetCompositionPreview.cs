using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using MonglePet.Packages;
using MonglePet.Windows.Overlay;

namespace MonglePet.Windows;

// Uses the same async GPU atlas leases as desktop pets; no per-frame bitmap allocation.
public sealed class PetCompositionPreview : Grid
{
    public static readonly DependencyProperty PackageProperty = DependencyProperty.Register(nameof(Package), typeof(object), typeof(PetCompositionPreview), new PropertyMetadata(null, Changed));
    public static readonly DependencyProperty IsAnimatingProperty = DependencyProperty.Register(nameof(IsAnimating), typeof(bool), typeof(PetCompositionPreview), new PropertyMetadata(false, Changed));
    private static readonly HashSet<PetCompositionPreview> LoadedPreviews = [];
    private static bool _hostVisible = true;
    private PetFrameCompositionPlayer? _player;
    private LoadedPetPackage? _loadedPackage;
    private long _generation = -1;
    private bool _inViewport;
    private string? _motion;
    internal static int PlayingCount => LoadedPreviews.Count(p => p._player?.IsPlaying == true);
    public LoadedPetPackage? Package { get => (LoadedPetPackage?)GetValue(PackageProperty); set => SetValue(PackageProperty,value); }
    public bool IsAnimating { get => (bool)GetValue(IsAnimatingProperty); set => SetValue(IsAnimatingProperty,value); }
    public PetCompositionPreview()
    {
        Loaded += (_, _) => { LoadedPreviews.Add(this); Refresh(); };
        Unloaded += (_, _) => { LoadedPreviews.Remove(this); Release(); };
        SizeChanged += (_, _) => Refresh();
        EffectiveViewportChanged += (_, e) =>
        {
            _inViewport = e.EffectiveViewport.Width > 0 && e.EffectiveViewport.Height > 0 &&
                e.EffectiveViewport.X < ActualWidth && e.EffectiveViewport.Y < ActualHeight &&
                e.EffectiveViewport.Right > 0 && e.EffectiveViewport.Bottom > 0;
            Refresh();
        };
    }
    public void Play(string motion) { _motion = motion; _player?.PlayMotion(motion, true); UpdatePlayback(); }
    internal static void SetHostVisible(bool visible)
    {
        _hostVisible = visible;
        foreach (var preview in LoadedPreviews.ToArray()) preview.UpdatePlayback();
    }
    internal static void RefreshResources()
    {
        foreach (var preview in LoadedPreviews.ToArray()) preview.Refresh();
    }
    private static void Changed(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((PetCompositionPreview)d).Refresh();
    private void Refresh()
    {
        if (!IsLoaded || ActualWidth <= 0 || ActualHeight <= 0) return;
        if (!ReferenceEquals(Package, _loadedPackage) || _generation != PetImageSurfaceCache.Generation)
        {
            Release();
            _loadedPackage = Package;
            _generation = PetImageSurfaceCache.Generation;
            if (Package is { } package)
            {
                _player = new PetFrameCompositionPlayer(CompositionTarget.GetCompositorForCurrentThread(), package,
                    new Vector2((float)ActualWidth,(float)ActualHeight), Vector3.Zero);
                ElementCompositionPreview.SetElementChildVisual(this,_player.Visual);
                if (_motion is not null) _player.PlayMotion(_motion,true);
            }
        }
        _player?.Resize(new Vector2((float)ActualWidth,(float)ActualHeight),Vector3.Zero);
        UpdatePlayback();
    }
    private void UpdatePlayback()
    {
        bool visible = _hostVisible && _inViewport && IsAnimating;
        for (DependencyObject? node = this; visible && node is not null; node = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(node))
            if (node is UIElement element && element.Visibility != Visibility.Visible) visible = false;
        if (visible) _player?.Resume(); else _player?.Pause();
    }
    private void Release()
    {
        ElementCompositionPreview.SetElementChildVisual(this,null);
        _player?.Dispose(); _player = null; _loadedPackage = null;
    }
}
