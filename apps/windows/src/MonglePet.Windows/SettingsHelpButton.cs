using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace MonglePet.Windows;

// A compact, keyboard-focusable help affordance shared by settings section headings.
public sealed class SettingsHelpButton : Button
{
    public static readonly DependencyProperty HelpTitleProperty = DependencyProperty.Register(
        nameof(HelpTitle), typeof(string), typeof(SettingsHelpButton), new PropertyMetadata("도움말", HelpChanged));
    public static readonly DependencyProperty HelpTextProperty = DependencyProperty.Register(
        nameof(HelpText), typeof(string), typeof(SettingsHelpButton), new PropertyMetadata("", HelpChanged));

    public string HelpTitle { get => (string)GetValue(HelpTitleProperty); set => SetValue(HelpTitleProperty, value); }
    public string HelpText { get => (string)GetValue(HelpTextProperty); set => SetValue(HelpTextProperty, value); }

    public SettingsHelpButton()
    {
        Content = new FontIcon { Glyph = "\uE946", FontSize = 16 };
        Width = 32;
        Height = 32;
        Padding = new Thickness(6);
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Center;
        RefreshHelp();
    }

    private static void HelpChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((SettingsHelpButton)sender).RefreshHelp();

    private void RefreshHelp()
    {
        AutomationProperties.SetName(this, HelpTitle + " 도움말");
        ToolTipService.SetToolTip(this, HelpText);
        var body = new StackPanel { Spacing = 12, MaxWidth = 320 };
        body.Children.Add(new TextBlock { Text = HelpTitle, FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        body.Children.Add(new TextBlock { Text = HelpText, TextWrapping = TextWrapping.Wrap });
        var popup = new Flyout { Content = body };
        var close = new Button { Content = "닫기", HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => popup.Hide();
        body.Children.Add(close);
        Flyout = popup;
    }
}
