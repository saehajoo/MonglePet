using MonglePet.Core.Movement;

namespace MonglePet.Settings;

public sealed record GlobalMovementBoundarySettings(bool IsEnabled, MovementBoundarySettings Boundary)
{
    public static readonly GlobalMovementBoundarySettings Default = new(false, MovementBoundarySettings.Default);
    public MovementBoundarySettings Resolve(OverlaySettings overlay) => IsEnabled ? Boundary : overlay.MovementBoundary;
}

public static class MovementBoundaryResolver
{
    // Settings use a bottom-origin normalized Y; Windows work areas use top-origin pixels.
    public static IReadOnlyList<MovementScreen> Resolve(MovementBoundarySettings boundary, IReadOnlyList<MovementScreen> screens)
    {
        if (boundary.Mode == MovementBoundaryMode.AllDisplays) return screens;
        MovementScreen? selected = screens.FirstOrDefault(s => string.Equals(s.Identifier, boundary.ScreenIdentifier, StringComparison.OrdinalIgnoreCase));
        if (selected is null) return screens;
        if (boundary.Mode != MovementBoundaryMode.CustomArea || boundary.NormalizedRect is not { IsValid: true } rect) return [selected];
        MovementRect area = selected.WorkArea;
        return [new MovementScreen(selected.Identifier, new MovementRect(
            area.X + area.Width * rect.X, area.Y + area.Height * (1 - rect.Y - rect.Height),
            area.Width * rect.Width, area.Height * rect.Height))];
    }
}

public enum MovementMargin { Left, Right, Top, Bottom }

public sealed class MovementBoundaryDraft
{
    public MovementBoundarySettings Saved { get; private set; }
    public MovementBoundarySettings Value { get; private set; }
    public bool IsDirty => Value != Saved;
    public MovementBoundaryDraft(MovementBoundarySettings saved) => Saved = Value = saved;
    public void Reset(MovementBoundarySettings saved) => Saved = Value = saved;
    public void Revert() => Value = Saved;
    public void SetMode(MovementBoundaryMode mode, string? screen) => Value = new(mode,
        mode == MovementBoundaryMode.AllDisplays ? null : screen,
        mode == MovementBoundaryMode.CustomArea ? Value.NormalizedRect ?? new(0, 0, 1, 1) : null);
    public void SetScreen(string screen) => Value = Value with { ScreenIdentifier = screen };
    public void ResetArea() => Value = Value with { NormalizedRect = new(0, 0, 1, 1) };
    public double Margin(MovementMargin side)
    {
        var r = Value.NormalizedRect ?? new(0, 0, 1, 1);
        return Math.Clamp(side switch { MovementMargin.Left => r.X, MovementMargin.Right => 1-r.X-r.Width,
            MovementMargin.Top => 1-r.Y-r.Height, _ => r.Y }, 0, 1) * 100;
    }
    public double Maximum(MovementMargin side) => Math.Max(0, 95 - Margin(Opposite(side)));
    public void SetMargin(MovementMargin side, double percent)
    {
        if (!double.IsFinite(percent)) return;
        double left = Margin(MovementMargin.Left), right = Margin(MovementMargin.Right);
        double top = Margin(MovementMargin.Top), bottom = Margin(MovementMargin.Bottom);
        // Normalize a legacy narrow area only after an explicit margin edit.
        left = Math.Min(left, 95); right = Math.Min(right, 95-left);
        bottom = Math.Min(bottom, 95); top = Math.Min(top, 95-bottom);
        switch (side)
        {
            case MovementMargin.Left: left = Math.Clamp(percent, 0, 95-right); break;
            case MovementMargin.Right: right = Math.Clamp(percent, 0, 95-left); break;
            case MovementMargin.Top: top = Math.Clamp(percent, 0, 95-bottom); break;
            case MovementMargin.Bottom: bottom = Math.Clamp(percent, 0, 95-top); break;
        }
        double x = left/100, y = bottom/100;
        Value = Value with { NormalizedRect = new(x, y, Math.Min(1-x, (100-left-right)/100), Math.Min(1-y, (100-top-bottom)/100)) };
    }
    private static MovementMargin Opposite(MovementMargin side) => side switch
    { MovementMargin.Left => MovementMargin.Right, MovementMargin.Right => MovementMargin.Left, MovementMargin.Top => MovementMargin.Bottom, _ => MovementMargin.Top };
}
