using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using MonglePet.Packages;
using MonglePet.Settings;
using MonglePet.Windows.Overlay;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace MonglePet.Windows;

// Opt-in integration checks against real WinUI controls/Composition/Win32 with isolated data.
// This does not replace physical pointer, accessibility, mixed-DPI or reconnect QA.
public sealed partial class MainPage
{
    internal async Task RunMovementSmokeAsync(MainWindow window, string root)
    {
        var app = (App)Application.Current;
        AppSettings original = app.CurrentSettings;
        string report = Path.Combine(root, "movement-smoke.log");
        File.WriteAllText(report, "Windows native movement smoke\n");
        void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
            File.AppendAllText(report, "PASS " + message + "\n");
        }
        try
        {
            await Task.Delay(800);
            window.ShowAndActivate();
            ShowSettingsSection("movement");
            SelectSettingsSection("movement");
            app.SaveGlobalMovementBoundary(GlobalMovementBoundarySettings.Default);
            app.SaveBehaviorProfile(app.ActiveBehaviorProfile! with { Movement = app.ActiveBehaviorProfile!.Movement with { Mode = PetMovementMode.FreeRoaming } });
            await Task.Delay(250);
            Check(IndividualBoundaryEditor.Visibility == Visibility.Visible && GlobalMovementBoundaryPanel.Visibility == Visibility.Visible, "separate individual/global sections");
            Check(GlobalBoundaryEditor.Visibility == Visibility.Collapsed, "global OFF hides editor while retaining the common section");
            Check(window.Title.Contains("격리 QA"), "isolated QA window has a distinct title");
            Check(!LoginLaunchToggle.IsEnabled, "isolated QA cannot replace installed app startup registration");
            Check(app.NotificationAreaInitializationError is null, "isolated QA owns a separate working notification icon");
            Check(FreeRoamingMovementModeSelected.Visibility == Visibility.Visible && FixedMovementModeSelected.Visibility == Visibility.Collapsed,
                "selected movement card has explicit selection emphasis");
            SettingsScrollViewer.ChangeView(null, 0, null, true);
            await Task.Delay(200);
            await CaptureQaLayoutAsync(window, Path.Combine(root, "movement-cards-layout.png"));
            var mode = Descendants<ComboBox>(IndividualBoundaryEditor).First();
            mode.SelectedIndex = (int)MovementBoundaryMode.CustomArea;
            var sliders = Descendants<Slider>(IndividualBoundaryEditor).ToArray();
            OverlaySettings before = app.CurrentSettings.Overlay;
            sliders[0].Value = 100;
            Check(app.CurrentSettings.Overlay == before, "draft edits do not change runtime or persisted settings");
            Check(!app.CanInstallUpdate(), "unapplied movement edits block installer launch and shutdown");
            Check(sliders.All(s => s.Minimum == 0 && s.Maximum == 100), "all margin sliders retain a nonempty 0..100 range");
            Invoke(IndividualBoundaryEditor, "전체 영역으로 초기화");
            sliders[0].Value = 20;
            sliders[2].Value = 30;
            Invoke(IndividualBoundaryEditor, "적용");
            await Task.Delay(200);
            var individual = app.CurrentSettings.Overlay.MovementBoundary;
            Check(individual.NormalizedRect is { X: .2, Y: 0, Width: .8, Height: .7 }, "apply commits left/top margins using bottom-origin storage");
            sliders[0].Value = 60;
            Invoke(IndividualBoundaryEditor, "되돌리기");
            Check(Math.Abs(sliders[0].Value - 20) < .001, "revert restores the saved margin");
            Check(app.CanInstallUpdate(), "reverting edits permits installation");
            using (var pending = new PendingEdit(this))
                Check(!app.CanInstallUpdate(), "pending editor operation blocks installation");
            using (File.Open(app.SettingsStore.SettingsPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Check(!app.RetryCurrentSettingsSave() && app.SettingsSaveFailureMessage != null,
                    "locked QA settings file produces a save failure");
                Check(!app.CanInstallUpdate(), "failed settings save blocks installation");
            }
            Check(app.RetryCurrentSettingsSave() && app.CanInstallUpdate(), "successful save retry permits installation");
            IndividualBoundaryEditor.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0, AnimationDesired = false });
            await Task.Delay(250);
            await CaptureQaLayoutAsync(window,Path.Combine(root,"margin-layout.png"));
            var help=Descendants<Button>(IndividualBoundaryEditor).First(b=>b.Flyout is not null);
            bool opened=false;
            help.Flyout.Opened += (_,_)=>opened=true;
            ((IInvokeProvider)new ButtonAutomationPeer(help).GetPattern(PatternInterface.Invoke)).Invoke();
            await Task.Delay(100);
            Check(opened,"native help button opens its flyout");
            help.Flyout.Hide();
            GlobalBoundaryToggle.IsOn = true;
            await Task.Delay(200);
            Check(app.CurrentSettings.GlobalMovementBoundary.IsEnabled && app.CurrentSettings.Overlay.MovementBoundary == individual, "global toggle preserves individual settings");
            Check(GlobalBoundaryEditor.Visibility == Visibility.Visible, "global ON reveals its saved editor");
            Check(IndividualBoundaryEditor.Visibility == Visibility.Collapsed, "global ON replaces individual editor with visible status");
            var context = app.QaContexts.Single(c=>c.Instance.InstanceId == app.CurrentSettings.SelectedPetInstanceId);
            Check(app.QaContexts.All(c=>c.GlobalMovementBoundary == app.CurrentSettings.GlobalMovementBoundary), "global policy reaches all independent runtime contexts");
            app.SaveBehaviorProfile(app.ActiveBehaviorProfile! with { Movement = app.ActiveBehaviorProfile!.Movement with { Mode = PetMovementMode.Fixed } });
            await Task.Delay(200);
            int x = context.Overlay.OriginX, y = context.Overlay.OriginY;
            Check(MovementBoundaryPanel.Visibility == Visibility.Collapsed && GlobalMovementBoundaryPanel.Visibility == Visibility.Visible, "fixed mode hides only the individual section");
            app.SaveGlobalMovementBoundary(new(true,individual));
            await Task.Delay(200);
            Check(context.Overlay.OriginX == x && context.Overlay.OriginY == y, "global changes leave fixed pet position unchanged");
            GlobalBoundaryToggle.IsOn = false;
            await Task.Delay(100);
            Check(app.CurrentSettings.Overlay.MovementBoundary == individual, "global OFF restores saved individual boundary");
            Check(app.CurrentSettings.GlobalMovementBoundary.Boundary == individual && GlobalBoundaryEditor.Visibility == Visibility.Collapsed,
                "global OFF preserves its saved boundary while hiding the editor");
            Check(GlobalBoundaryStatus.Text.Contains("공통 제한이 꺼져") && !GlobalBoundaryStatus.Text.Contains("다른 자동 이동 펫에는 적용됩니다"),
                "fixed pet with common policy OFF has an accurate explanation");
            GlobalMovementBoundaryPanel.StartBringIntoView();
            await Task.Delay(200);
            await CaptureQaLayoutAsync(window, Path.Combine(root, "global-off-layout.png"));
            nint foreground = GetForegroundWindow();
            MovementBoundaryPreview.Show(individual);
            Check(MovementBoundaryPreview.Handles.Count > 0, "range preview creates native border windows");
            Check(MovementBoundaryPreview.Handles.All(h => ((long)GetWindowLongPtrW(h,-20) & 0x08080020) == 0x08080020), "preview windows have noactivate/layered/input-through styles");
            Check(GetForegroundWindow() == foreground, "range preview preserves keyboard foreground");
            MovementBoundaryPreview.Show(individual);
            await Task.Delay(4300);
            Check(MovementBoundaryPreview.Handles.Count == 0, "repeated range preview is removed after four seconds");
            ShowSettingsSection("display");
            app.SaveOverlaySettings(app.CurrentSettings.Overlay with { ClickThrough = false, PointerOverlapFadeEnabled = true });
            await Task.Delay(200);
            Check(OverlapUnavailableText.Text.Contains("클릭 통과가 꺼져"), "click-through OFF reason stays in body text");
            OverlapUnavailableText.StartBringIntoView();
            await Task.Delay(250);
            await CaptureQaLayoutAsync(window, Path.Combine(root,"display-layout.png"));
            ShowSettingsSection("activePets");
            SettingsScrollViewer.ChangeView(null,0,null,true);
            app.SelectPetInstance(app.CurrentSettings.ActivePetInstances.OrderBy(i=>i.DisplayOrder).First().InstanceId);
            await Task.Delay(500);
            Check(PetCompositionPreview.PlayingCount == 1, "only selected library preview animates");
            await CaptureQaLayoutAsync(window, Path.Combine(root,"pets-layout.png"));
            // Compact rows can all fit in the normal viewport; constrain it to exercise actual clipping.
            SettingsScrollViewer.Height = 250;
            await Task.Delay(150);
            SettingsScrollViewer.ChangeView(null,SettingsScrollViewer.ScrollableHeight,null,true);
            await Task.Delay(250);
            Check(PetCompositionPreview.PlayingCount == 0,"off-screen selected preview stops playback");
            ((FrameworkElement)ActivePetsList.ContainerFromItem(ActivePetsList.SelectedItem)).StartBringIntoView(
                new BringIntoViewOptions { VerticalAlignmentRatio = 0, AnimationDesired = false });
            await Task.Delay(250);
            Check(PetCompositionPreview.PlayingCount == 1,"visible selected preview resumes playback");
            int runtimeCount = app.QaContexts.Count;
            window.AppWindow.Hide();
            await Task.Delay(250);
            Check(PetCompositionPreview.PlayingCount == 0, "hidden settings window stops preview playback");
            Check(app.QaContexts.Count == runtimeCount, "hiding settings preserves independent desktop pet contexts");
            window.ShowAndActivate();
            await Task.Delay(350);
            Check(PetCompositionPreview.PlayingCount == 1, "reopened settings resumes only selected preview");
            SettingsScrollViewer.Height = double.NaN;
            await VerifyNativeAlphaAndCacheAsync(root,Check);
            ShowSettingsSection("movement");
            await Task.Delay(250);
            await CaptureQaLayoutAsync(window,Path.Combine(root,"movement-layout.png"));
            window.AppWindow.Resize(new global::Windows.Graphics.SizeInt32(800, 600));
            app.SaveBehaviorProfile(app.ActiveBehaviorProfile! with { Movement = app.ActiveBehaviorProfile!.Movement with { Mode = PetMovementMode.FreeRoaming } });
            app.SaveOverlaySettings(app.CurrentSettings.Overlay with { MovementBoundary = individual });
            await Task.Delay(250);
            IndividualBoundaryEditor.StartBringIntoView();
            await Task.Delay(250);
            Check(Descendants<Slider>(IndividualBoundaryEditor).All(s => s.ActualWidth >= 100), "compact window retains usable margin sliders");
            await CaptureQaLayoutAsync(window, Path.Combine(root, "compact-margin-layout.png"));
            await VerifySettingsCardsAsync(window, root, Check);
            File.AppendAllText(report,"PASS ALL\n");
        }
        catch (Exception exception) { File.AppendAllText(report,"FAIL " + exception + "\n"); }
        finally { MovementBoundaryPreview.Cancel(); app.RestoreQaSettings(original); app.QuitApplication(); }
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
        {
            var child=VisualTreeHelper.GetChild(parent,i);
            if(child is T match) yield return match;
            foreach(var nested in Descendants<T>(child)) yield return nested;
        }
    }
    private static void Invoke(DependencyObject root,string content)
    {
        Button button=Descendants<Button>(root).Single(b=>Equals(b.Content,content));
        if (!button.IsEnabled) throw new InvalidOperationException("Disabled QA action: " + content);
        var peer=new ButtonAutomationPeer(button);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
    }
    private static async Task CaptureQaLayoutAsync(MainWindow window,string path)
        => await CaptureQaElementAsync(window.Content, path);

    private static async Task CaptureQaElementAsync(UIElement element, string path)
    {
        // RenderTargetBitmap checks XAML layout; Composition child visuals are verified separately.
        var bitmap=new RenderTargetBitmap();
        await bitmap.RenderAsync(element);
        var pixels=await bitmap.GetPixelsAsync();
        using DataReader reader=DataReader.FromBuffer(pixels);
        byte[] bytes=new byte[pixels.Length]; reader.ReadBytes(bytes);
        await WritePngAsync(path,bitmap.PixelWidth,bitmap.PixelHeight,bytes);
    }
    private static async Task WritePngAsync(string path,int width,int height,byte[] pixels)
    {
        StorageFolder folder=await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(path)!);
        StorageFile file=await folder.CreateFileAsync(Path.GetFileName(path),CreationCollisionOption.ReplaceExisting);
        using var stream=await file.OpenAsync(FileAccessMode.ReadWrite);
        var encoder=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Premultiplied,(uint)width,(uint)height,96,96,pixels);
        await encoder.FlushAsync();
    }
    private static async Task VerifyNativeAlphaAndCacheAsync(string root,Action<bool,string> check)
    {
        string directory=Path.Combine(root,"alpha-fixture"); Directory.CreateDirectory(directory);
        string path=Path.Combine(directory,"atlas.png");
        byte[] pixels=new byte[4*8*4];
        pixels[(0*4+3)*4+3]=255; pixels[(7*4+0)*4+3]=255;
        await WritePngAsync(path,4,8,pixels);
        var cache = new WindowsDecodedImageCache();
        var decoded = await Task.WhenAll(cache.GetAsync(path), cache.GetAsync(path));
        check(ReferenceEquals(decoded[0], decoded[1]), "concurrent CPU decode requests share one result");
        pixels[3] = 255;
        await WritePngAsync(path,4,8,pixels);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(2));
        var modified = await cache.GetAsync(path);
        check(!ReferenceEquals(decoded[0], modified) && modified.BgraPixels[3] == 255, "changed source invalidates CPU decode cache");
        pixels[3] = 0;
        await WritePngAsync(path,4,8,pixels);
        var atlas=new PetPackageAtlas("atlas","atlas.png",4,8);
        var top=new PetPackageMotion("top","atlas",true,[new(0,0,4,4,100)]);
        var bottom=new PetPackageMotion("bottom","atlas",true,[new(0,4,4,4,100)]);
        var package=new LoadedPetPackage(directory,new(2,"qa","QA","1","QA",null,"atlas.png","top",[atlas],[top,bottom]),path,
            new Dictionary<string,LoadedPetAtlas>{{"atlas",new(atlas,path,PetPackageImageFormat.Png)}});
        using var player=new PetFrameCompositionPlayer(CompositionTarget.GetCompositorForCurrentThread(),package,new Vector2(200,200),Vector3.Zero);
        player.SetAlphaMaskObservationEnabled(true);
        for(int i=0;i<100 && !player.ContainsVisibleContent(175,25);i++) await Task.Delay(30);
        check(player.ContainsVisibleContent(175,25) && !player.ContainsVisibleContent(175,175),"native decoder/Composition hit-test keep top-origin asymmetric alpha");
        player.PlayMotion("bottom",true);
        for(int i=0;i<100 && !player.ContainsVisibleContent(25,175);i++) await Task.Delay(30);
        check(player.ContainsVisibleContent(25,175) && !player.ContainsVisibleContent(25,25),"frame change updates asymmetric visible-pixel hit-test");
        player.Resize(new Vector2(300,200),Vector3.Zero);
        check(!player.ContainsVisibleContent(10,175),"aspect-fit transparent side padding is excluded");
        using var overlay=new PetOverlayWindow(package,OverlaySettings.Default with { ClickThrough = false, PointerOverlapFadeEnabled = true, PointerOverlapOpacity = .2 });
        overlay.SetPointerOverVisibleContent(true);
        check(overlay.AppliedOpacity == 1,"opaque overlap has no fade while click-through is OFF");
        overlay.ApplyDisplaySettings(OverlaySettings.Default with { ClickThrough = true, PointerOverlapFadeEnabled = true, PointerOverlapOpacity = .2 });
        overlay.SetPointerOverVisibleContent(true);
        check(overlay.AppliedOpacity == .2,"click-through overlap applies requested opacity without depending on animation settings");
        overlay.SetPointerOverVisibleContent(false);
        check(overlay.AppliedOpacity == 1,"leaving visible pixels restores base opacity");
        using var first=PetImageSurfaceCache.Acquire(path);
        using var second=PetImageSurfaceCache.Acquire(path);
        check(ReferenceEquals(first.Surface,second.Surface),"runtime and preview concurrent atlas requests share one native surface");
        PetImageSurfaceCache.InvalidateDirectory(directory);
        using var replaced=PetImageSurfaceCache.Acquire(path);
        check(!ReferenceEquals(first.Surface,replaced.Surface),"invalidating an image isolates old leases from new loads");
    }
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint GetWindowLongPtrW(nint hwnd,int index);
}
