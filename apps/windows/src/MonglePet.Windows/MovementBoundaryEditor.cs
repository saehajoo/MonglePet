using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using MonglePet.Settings;
using MonglePet.Shell;
using MonglePet.Windows.Overlay;

namespace MonglePet.Windows;

public sealed class MovementBoundaryEditor : UserControl
{
    private readonly ComboBox _mode = new() { Header = "이동 범위", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _screen = new() { Header = "대상 모니터", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly StackPanel _area = new() { Spacing = 4 };
    private readonly Dictionary<MovementMargin, Slider> _sliders = [];
    private readonly Dictionary<MovementMargin, TextBlock> _labels = [];
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _disconnected = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Border _region = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.DodgerBlue), Opacity = .55 };
    private readonly Grid _diagram = new() { Height = 96, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _diagramCaption = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };
    private readonly Button _apply = new() { Content = "적용" };
    private readonly Button _revert = new() { Content = "되돌리기" };
    private readonly Button _reset = new() { Content = "전체 영역으로 초기화" };
    private MovementBoundaryDraft _draft = new(MovementBoundarySettings.Default);
    internal bool HasDraft => _draft.IsDirty;
    private object? _target;
    private bool _refreshing;
    private IReadOnlyList<MonitorWorkArea> _screens = [];
    public event Action<MovementBoundarySettings>? Applied;

    public MovementBoundaryEditor()
    {
        var root = new StackPanel { Spacing = 10 };
        Content = root;
        var help = SettingsHelp.Create("이동 범위 도움말", "작업 표시줄을 제외한 작업 영역입니다. 네 여백이 0%이면 전체 영역이며 새 편집은 너비·높이 5% 이상을 남깁니다. 펫 전체가 들어가기에는 좁을 수 있습니다. 모드·모니터·여백은 적용할 때만 저장합니다. 고정 위치와 직접 드래그에는 제한을 적용하지 않습니다.");
        help.FontSize = 12;
        help.Padding = new Thickness(8, 4, 8, 4);
        _mode.Items.Add("모든 화면"); _mode.Items.Add("선택 모니터"); _mode.Items.Add("사용자 지정");
        var selectors = new Grid { ColumnSpacing = 12 };
        selectors.ColumnDefinitions.Add(new ColumnDefinition());
        selectors.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(_screen, 1);
        selectors.Children.Add(_mode); selectors.Children.Add(_screen);
        root.Children.Add(selectors); root.Children.Add(_disconnected);
        _diagram.Background = (Brush)Application.Current.Resources["ControlFillColorSecondaryBrush"];
        _region.Background = (Brush)Application.Current.Resources["MongleControlAccentBrush"];
        _region.BorderBrush = (Brush)Application.Current.Resources["MongleControlAccentBrush"];
        _region.BorderThickness = new Thickness(2);
        _region.Opacity = .65;
        _diagram.Children.Add(_region); _area.Children.Add(_diagram);
        _area.Children.Add(_diagramCaption);
        _diagram.SizeChanged += (_, _) => UpdateDiagram();
        AutomationProperties.SetName(_diagram, "작업 영역 안의 이동 범위 도식");
        foreach (MovementMargin side in Enum.GetValues<MovementMargin>())
        {
            string name = side switch { MovementMargin.Left => "왼쪽", MovementMargin.Right => "오른쪽", MovementMargin.Top => "위쪽", _ => "아래쪽" };
            var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            var slider = new Slider { Minimum = 0, Maximum = 100, StepFrequency = 1, MinHeight = 0, Height = 30 };
            AutomationProperties.SetName(slider, name + " 여백 (%)");
            _labels.Add(side, label); _sliders.Add(side, slider);
            var row = new Grid { ColumnSpacing = 12 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
            row.Children.Add(new TextBlock { Text = name + " 여백", VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(slider, 1); Grid.SetColumn(label, 2);
            row.Children.Add(slider); row.Children.Add(label); _area.Children.Add(row);
            slider.ValueChanged += (_, _) => { if (!_refreshing) { _draft.SetMargin(side, slider.Value); Changed(); } };
        }
        _reset.Click += (_, _) => { _draft.ResetArea(); Changed(); };
        var secondaryActions = new Grid();
        secondaryActions.Children.Add(_reset);
        help.HorizontalAlignment = HorizontalAlignment.Right;
        secondaryActions.Children.Add(help);
        root.Children.Add(_area);
        root.Children.Add(secondaryActions);
        root.Children.Add(_status);
        var actions = new Grid { ColumnSpacing = 8 };
        actions.ColumnDefinitions.Add(new ColumnDefinition());
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var preview = new Button { Content = "화면에서 범위 보기" };
        preview.Click += (_, _) =>
        {
            try { MovementBoundaryPreview.Show(_draft.Value); }
            catch (Exception e) { _status.Text = "범위를 표시하지 못했습니다: " + e.Message; }
        };
        preview.HorizontalAlignment = HorizontalAlignment.Left;
        Grid.SetColumn(_revert, 1); Grid.SetColumn(_apply, 2);
        _apply.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        actions.Children.Add(preview); actions.Children.Add(_revert); actions.Children.Add(_apply);
        root.Children.Add(new Border { Child = actions, Padding = new Thickness(0, 10, 0, 0), BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = (Brush)Application.Current.Resources["DividerStrokeColorDefaultBrush"] });
        _apply.Click += (_, _) =>
        {
            try { Applied?.Invoke(_draft.Value); _draft.Reset(_draft.Value); Render(); }
            catch (Exception e) { _status.Text = "적용하지 못했습니다: " + e.Message; }
        };
        _revert.Click += (_, _) => { _draft.Revert(); Changed(); };
        _mode.SelectionChanged += (_, _) =>
        {
            if (_refreshing) return;
            _draft.SetMode((MovementBoundaryMode)Math.Max(0, _mode.SelectedIndex),
                (_screen.SelectedItem as ScreenChoice)?.Id ?? _screens.FirstOrDefault()?.Identifier);
            Changed();
        };
        _screen.SelectionChanged += (_, _) =>
        {
            if (!_refreshing && _screen.SelectedItem is ScreenChoice choice) { _draft.SetScreen(choice.Id); Changed(); }
        };
        Unloaded += (_, _) => DiscardDraft();
    }

    public void SetState(object target, MovementBoundarySettings saved, IReadOnlyList<MonitorWorkArea> screens, bool canEdit)
    {
        if (!Equals(_target, target) || _draft.Saved != saved) { _draft.Reset(saved); MovementBoundaryPreview.Cancel(); }
        _target = target; _screens = screens; IsEnabled = canEdit; Render();
    }
    public void DiscardDraft() { _draft.Revert(); MovementBoundaryPreview.Cancel(); Render(); }
    private void Changed() { MovementBoundaryPreview.Cancel(); Render(); }
    private void Render()
    {
        _refreshing = true;
        try
        {
            _mode.SelectedIndex = (int)_draft.Value.Mode;
            var choices = _screens.Select((s, i) => new ScreenChoice(s.Identifier, $"모니터 {i+1} · {s.Width}×{s.Height}")).ToList();
            string? selected = _draft.Value.ScreenIdentifier;
            bool missing = selected is not null && choices.All(s => !string.Equals(s.Id, selected, StringComparison.OrdinalIgnoreCase));
            if (missing) choices.Add(new ScreenChoice(selected!, "연결되지 않은 저장 모니터"));
            _screen.ItemsSource = choices;
            _screen.SelectedItem = choices.FirstOrDefault(s => string.Equals(s.Id, selected, StringComparison.OrdinalIgnoreCase)) ?? choices.FirstOrDefault();
            _screen.Visibility = _draft.Value.Mode == MovementBoundaryMode.AllDisplays ? Visibility.Collapsed : Visibility.Visible;
            Grid.SetColumnSpan(_mode, _draft.Value.Mode == MovementBoundaryMode.AllDisplays ? 2 : 1);
            _disconnected.Text = missing && _draft.Value.Mode != MovementBoundaryMode.AllDisplays
                ? "선택 모니터가 연결되지 않아 현재 모든 화면을 사용합니다. 저장된 선택은 재연결하면 복원됩니다." : "";
            _disconnected.Visibility = string.IsNullOrEmpty(_disconnected.Text) ? Visibility.Collapsed : Visibility.Visible;
            _area.Visibility = _draft.Value.Mode == MovementBoundaryMode.CustomArea ? Visibility.Visible : Visibility.Collapsed;
            _reset.Visibility = _area.Visibility;
            foreach (var (side, slider) in _sliders)
            {
                double value = _draft.Margin(side); slider.Value = value; slider.IsEnabled = _draft.Maximum(side) > .000001;
                _labels[side].Text = $"{value:0.#}%";
                ToolTipService.SetToolTip(slider, $"조절 가능: 0~{_draft.Maximum(side):0.#}% · 최소 영역 5% 유지");
            }
            UpdateDiagram();
            _status.Text = _draft.IsDirty ? "● 적용 전 변경 있음 · 아래 적용을 눌러야 이동에 반영됩니다." : "저장된 범위";
            _status.Foreground = (Brush)Application.Current.Resources[_draft.IsDirty ? "SystemFillColorCautionBrush" : "TextFillColorSecondaryBrush"];
            _status.FontSize = 12;
            _apply.IsEnabled = _draft.IsDirty && (_draft.Value.Mode == MovementBoundaryMode.AllDisplays || _draft.Value.ScreenIdentifier is not null);
            _revert.IsEnabled = _draft.IsDirty;
        }
        finally { _refreshing = false; }
    }
    private void UpdateDiagram()
    {
        _region.Margin = new Thickness(_draft.Margin(MovementMargin.Left) * _diagram.ActualWidth / 100,
            _draft.Margin(MovementMargin.Top) * _diagram.Height / 100,
            _draft.Margin(MovementMargin.Right) * _diagram.ActualWidth / 100,
            _draft.Margin(MovementMargin.Bottom) * _diagram.Height / 100);
        var rect = _draft.Value.NormalizedRect ?? new NormalizedMovementRect(0, 0, 1, 1);
        _diagramCaption.Text = $"색칠된 부분이 이동 허용 영역 · 너비 {rect.Width:P0} · 높이 {rect.Height:P0}";
    }
    private sealed record ScreenChoice(string Id, string Label) { public override string ToString() => Label; }
}

internal static class SettingsHelp
{
    public static Button Create(string title, string text)
    {
        var button = new Button { Content = "ⓘ " + title, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(button, title);
        ToolTipService.SetToolTip(button, text);
        button.Flyout = new Flyout { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 360 } };
        return button;
    }
}
