using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace MonglePet.Windows;

internal sealed class UpdateWindow : Window
{
    internal UpdateWindow(PreviewUpdater updater)
    {
        Title = "MonglePet 업데이트";
        var heading = new TextBlock { FontSize = 22, TextWrapping = TextWrapping.Wrap };
        var notes = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var progress = new ProgressBar { Maximum = 100 };
        var primary = new Button { Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        var skip = new Button { Content = "이 빌드 건너뛰기" };
        var later = new Button();
        var stack = new StackPanel
        {
            Padding = new Thickness(24), Spacing = 14,
            Background = (Brush)Application.Current.Resources["ApplicationPageBackgroundThemeBrush"],
            Children =
            {
                heading, new TextBlock { Text = $"현재 버전  {updater.Current}  ·  Windows Preview" },
                new ScrollViewer { MaxHeight = 180, Content = notes }, status, progress,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { primary, later } },
                skip
            }
        };
        Content = new ScrollViewer { Content = stack };
        AppWindow.Resize(new((int)(510 * Scale()), (int)(530 * Scale())));
        double Scale() => GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;

        void Refresh()
        {
            heading.Text = updater.Heading;
            notes.Text = updater.Release?.Notes ?? "";
            status.Text = updater.Status;
            progress.Visibility = updater.Downloading || updater.Checking ? Visibility.Visible : Visibility.Collapsed;
            progress.IsIndeterminate = updater.Checking;
            progress.Value = updater.Percent;
            primary.Content = updater.Downloading ? "다운로드 취소" : updater.Ready ? "설치 및 재시작"
                : updater.Release != null ? "다운로드" : "다시 확인";
            primary.IsEnabled = !updater.Checking && !updater.Installing;
            skip.Visibility = !updater.Required && !updater.Checking && !updater.Installing &&
                !updater.Downloading && updater.Release != null ? Visibility.Visible : Visibility.Collapsed;
            later.Content = updater.Release == null || updater.Installing ? "닫기" : "나중에";
            later.Visibility = updater.Downloading ? Visibility.Collapsed : Visibility.Visible;
        }

        primary.Click += async (_, _) =>
        {
            if (updater.Downloading) updater.Cancel();
            else if (updater.Ready) await updater.InstallAsync();
            else if (updater.Release != null) await updater.DownloadAsync();
            else updater.Check(retry: true);
        };
        skip.Click += (_, _) => updater.Skip();
        later.Click += (_, _) => Close();
        updater.Changed += Refresh;
        Closed += (_, _) => updater.Changed -= Refresh;
        Refresh();
    }

    [System.Runtime.InteropServices.DllImport("user32")]
    private static extern uint GetDpiForWindow(nint window);
}
