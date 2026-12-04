using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace MonglePet.Windows;

public sealed partial class MainPage
{
    private async Task VerifySettingsCardsAsync(MainWindow window, string root, Action<bool, string> check)
    {
        var app = (App)Application.Current;
        window.AppWindow.Resize(new global::Windows.Graphics.SizeInt32(1040, 760));
        SelectSettingsSection("display");
        SettingsScrollViewer.ChangeView(null, 0, null, true);
        await Task.Delay(250);
        string name = app.ActivePetSnapshots.Single(p => p.InstanceId == app.CurrentSettings.SelectedPetInstanceId).DisplayName;
        check(DisplayTargetPetText.Text.Contains(name), "display identifies the selected pet by name");
        await CaptureQaLayoutAsync(window, Path.Combine(root, "display-cards-top.png"));
        var otherOverlays = app.CurrentSettings.ActivePetInstances.Where(p => p.InstanceId != app.CurrentSettings.SelectedPetInstanceId).Select(p => p.Overlay).ToArray();
        OverlayOpacitySlider.Value = .7;
        await Task.Delay(500);
        check(Math.Abs(app.CurrentSettings.Overlay.Opacity - .7) < .001 && otherOverlays.SequenceEqual(
            app.CurrentSettings.ActivePetInstances.Where(p => p.InstanceId != app.CurrentSettings.SelectedPetInstanceId).Select(p => p.Overlay)),
            "display edits apply immediately to only the selected pet");
        DisplayPointerCard.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0, AnimationDesired = false });
        await Task.Delay(250);
        check(OverlapUnavailableText.Visibility == Visibility.Visible && OverlapUnavailableText.Text.Contains("클릭 통과가 꺼져"),
            "pointer card keeps the inactive fade reason visible");
        await CaptureQaLayoutAsync(window, Path.Combine(root, "display-cards-pointer.png"));
        var help = Descendants<SettingsHelpButton>(DisplayPointerCard).Single();
        bool helpOpened = false;
        help.Flyout.Opened += (_, _) => helpOpened = true;
        InvokeQaButton(help);
        await Task.Delay(150);
        check(helpOpened, "section help opens through its native invoke action");
        var helpContent = (StackPanel)((Flyout)help.Flyout).Content;
        await CaptureQaElementAsync(helpContent, Path.Combine(root, "display-help.png"));
        bool helpClosed = false;
        help.Flyout.Closed += (_, _) => helpClosed = true;
        Invoke(helpContent, "닫기");
        await Task.Delay(150);
        check(helpClosed, "section help has a working explicit close action");

        SelectSettingsSection("activePets");
        SettingsScrollViewer.ChangeView(null, 0, null, true);
        await Task.Delay(250);
        check(!Descendants<TextBox>(ActivePetsList).Any(), "pet list keeps nickname editing out of the browsing rows");
        await CaptureQaLayoutAsync(window, Path.Combine(root, "pets-cards-top.png"));
        var item = _activePets.First();
        var container = (FrameworkElement)ActivePetsList.ContainerFromItem(item);
        container.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0, AnimationDesired = false });
        await Task.Delay(200);
        Button more = Descendants<Button>(container).Single(b => AutomationProperties.GetName(b) == "펫 부가 작업");
        InvokeQaButton(more);
        await Task.Delay(120);
        MenuFlyout menu = _activePetActions ?? throw new InvalidOperationException("Pet action menu did not open");
        for (DependencyObject? parent = menu.Items[0]; parent is not null; parent = VisualTreeHelper.GetParent(parent))
            if (parent is MenuFlyoutPresenter presenter)
            {
                await CaptureQaElementAsync(presenter, Path.Combine(root, "pet-actions-menu.png"));
                break;
            }
        check(menu.Items.OfType<MenuFlyoutItem>().Any(i => i.Text == "구분 이름 변경") &&
            menu.Items.OfType<MenuFlyoutItem>().Any(i => i.Text == "펫 사본 만들기") &&
            menu.Items.OfType<MenuFlyoutSubItem>().Single().Text == "표시 순서",
            "pet more menu exposes rename, copy and display order");
        check(menu.Items.OfType<MenuFlyoutItem>().Single(i => i.Text == "이 펫 완전히 삭제").IsEnabled == item.CanRemove,
            "pet more menu preserves deletion eligibility");
        var order = menu.Items.OfType<MenuFlyoutSubItem>().Single();
        check(order.Items.OfType<MenuFlyoutItem>().First().IsEnabled == item.CanMoveUp &&
            order.Items.OfType<MenuFlyoutItem>().Last().IsEnabled == item.CanMoveDown,
            "pet order menu preserves first and last position constraints");
        string? savedNickname = app.CurrentSettings.ActivePetInstances.Single(p => p.InstanceId == item.InstanceId).Nickname;
        InvokeQaMenuItem(menu.Items.OfType<MenuFlyoutItem>().Single(i => i.Text == "구분 이름 변경"));
        await Task.Delay(200);
        ContentDialog rename = _activePetRenameDialog ?? throw new InvalidOperationException("Rename dialog did not open");
        Descendants<TextBox>(rename).Single().Text = "QA 취소 확인";
        await CaptureQaElementAsync(rename, Path.Combine(root, "pet-rename.png"));
        Invoke(rename, "취소");
        await Task.Delay(200);
        check(app.CurrentSettings.ActivePetInstances.Single(p => p.InstanceId == item.InstanceId).Nickname == savedNickname,
            "canceling rename preserves the saved nickname");
        InvokeQaButton(more);
        await Task.Delay(120);
        InvokeQaMenuItem(_activePetActions!.Items.OfType<MenuFlyoutItem>().Single(i => i.Text == "구분 이름 변경"));
        await Task.Delay(200);
        rename = _activePetRenameDialog!;
        Descendants<TextBox>(rename).Single().Text = "QA 이름 확인";
        Invoke(rename, "저장");
        await Task.Delay(200);
        check(app.CurrentSettings.ActivePetInstances.Single(p => p.InstanceId == item.InstanceId).Nickname == "QA 이름 확인",
            "rename saves the menu target pet");
        app.RenamePetInstance(item.InstanceId, savedNickname);
        window.AppWindow.Resize(new global::Windows.Graphics.SizeInt32(800, 600));
        await Task.Delay(250);
        container.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0, AnimationDesired = false });
        await Task.Delay(200);
        await CaptureQaLayoutAsync(window, Path.Combine(root, "pets-cards-compact.png"));
        SelectSettingsSection("display");
        SettingsScrollViewer.ChangeView(null, 0, null, true);
        await Task.Delay(250);
        check(OverlayWidthSlider.ActualWidth >= 100, "compact display retains a usable size slider");
        await CaptureQaLayoutAsync(window, Path.Combine(root, "display-cards-compact.png"));
    }

    private static void InvokeQaButton(Button button) =>
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();

    private static void InvokeQaMenuItem(MenuFlyoutItem item) =>
        ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(item).GetPattern(PatternInterface.Invoke)).Invoke();
}
