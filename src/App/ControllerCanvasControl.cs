using System.Drawing.Drawing2D;
using System.Drawing.Text;
using KindleController.Core;
using Binding = KindleController.Core.Binding;

namespace KindleController;

internal enum CanvasViewMode { Mapping, Vibration }

internal enum CanvasMotorZone { None, LeftTrigger, RightTrigger, LeftGrip, RightGrip }

internal enum CanvasTargetKind { Global, Button }

internal readonly record struct CanvasSelection(CanvasTargetKind Kind, Buttons Button = 0)
{
    public static CanvasSelection Global => new(CanvasTargetKind.Global);
    public static CanvasSelection ForButton(Buttons button) => new(CanvasTargetKind.Button, button);
}

internal sealed class ControllerCanvasControl : Control
{
    private const float VirtualWidth = 860f;
    private const float VirtualHeight = 510f;

    private static readonly Color BgColor = Color.FromArgb(17, 22, 34);
    private static readonly Color DotColor = Color.FromArgb(30, 39, 56);
    private static readonly Color ShellTop = Color.FromArgb(42, 52, 72);
    private static readonly Color ShellBottom = Color.FromArgb(20, 26, 39);
    private static readonly Color ShellBorder = Color.FromArgb(62, 76, 102);
    private static readonly Color PillBg = Color.FromArgb(24, 32, 48);
    private static readonly Color PillBgDim = Color.FromArgb(19, 25, 38);
    private static readonly Color PillBgActive = Color.FromArgb(30, 43, 64);
    private static readonly Color PillBorder = Color.FromArgb(46, 59, 82);
    private static readonly Color TextPrimary = Color.FromArgb(232, 240, 252);
    private static readonly Color TextMuted = Color.FromArgb(124, 142, 170);

    internal static readonly Color CyanMotor = Color.FromArgb(34, 211, 238);
    internal static readonly Color AmberMotor = Color.FromArgb(245, 158, 11);
    internal static readonly Color SkyMotor = Color.FromArgb(56, 189, 248);
    internal static readonly Color LeftGripMotor = Color.FromArgb(168, 85, 247);
    internal static readonly Color RightGripMotor = Color.FromArgb(244, 63, 135);
    private static readonly Color BothGripsMotor = Color.FromArgb(224, 160, 245);
    internal static readonly Color GrayMotor = Color.FromArgb(75, 88, 112);
    private static readonly Color LivePressedAccent = Color.FromArgb(52, 211, 153);

    private sealed record SlotLayout(
        CanvasSelection Selection,
        string ShortName,
        PointF Anchor,
        RectangleF Pill,
        RectangleF Hotspot,
        int Side, // -1 left, 1 right, 0 bottom
        Color? FaceAccent = null);

    private static readonly SlotLayout[] Slots = BuildSlots();

    private static readonly (CanvasMotorZone Zone, RectangleF Bounds, string Label, Color Accent)[] MotorZones =
    [
        (CanvasMotorZone.LeftTrigger, new(281, 46, 56, 36), "LT马达", CyanMotor),
        (CanvasMotorZone.RightTrigger, new(523, 46, 56, 36), "RT马达", AmberMotor),
        (CanvasMotorZone.LeftGrip, new(226, 296, 50, 74), "左握把", LeftGripMotor),
        (CanvasMotorZone.RightGrip, new(584, 296, 50, 74), "右握把", RightGripMotor)
    ];

    private readonly System.Windows.Forms.Timer pulseTimer = new() { Interval = 16 };
    private readonly Random jitterRandom = new();

    private MappingPreset? preset;
    private VibrationMotors globalMotors = VibrationMotors.BothGrips;
    private int globalPercent = 15;
    private int globalMilliseconds = 60;
    private bool triggersAvailable = true;
    private CanvasViewMode viewMode = CanvasViewMode.Mapping;
    private CanvasSelection selected = CanvasSelection.ForButton(Buttons.LT);
    private CanvasSelection? hovered;
    private CanvasMotorZone hoveredMotor = CanvasMotorZone.None;
    private Buttons pressedButtons;

    private RumbleState pulsingRumble;
    private long pulseStartTick;
    private int pulseDurationMs;
    private float scale = 1f, offsetX, offsetY;

    public event Action<CanvasSelection>? SelectionChanged;
    public event Action<Buttons>? ButtonDoubleClicked;
    public event Action<CanvasMotorZone>? MotorClicked;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public CanvasViewMode ViewMode
    {
        get => viewMode;
        set
        {
            if (viewMode == value)
                return;
            viewMode = value;
            Invalidate();
        }
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public CanvasSelection Selected
    {
        get => selected;
        set
        {
            if (selected == value)
                return;
            selected = value;
            Invalidate();
        }
    }

    public ControllerCanvasControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = BgColor;
        Cursor = Cursors.Default;
        AccessibleName = "手柄可视化画布";
        pulseTimer.Tick += (_, _) =>
        {
            if (Environment.TickCount64 - pulseStartTick >= pulseDurationMs)
            {
                pulsingRumble = RumbleState.Zero;
                pulseTimer.Stop();
            }
            Invalidate();
        };
    }

    public void SetState(MappingPreset? currentPreset, VibrationMotors motors, int percent, int milliseconds,
        bool hasTriggerHardware)
    {
        preset = currentPreset;
        globalMotors = motors;
        globalPercent = percent;
        globalMilliseconds = milliseconds;
        triggersAvailable = hasTriggerHardware;
        Invalidate();
    }

    public void SetPressedButtons(Buttons pressed)
    {
        if (pressedButtons == pressed)
            return;
        pressedButtons = pressed;
        Invalidate();
    }

    private bool IsLivePressed(Buttons button) => (pressedButtons & button) != 0;

    public void PulseMotors(RumbleState rumble, int durationMs)
    {
        if (rumble.IsZero)
            return;
        pulsingRumble = rumble;
        pulseStartTick = Environment.TickCount64;
        pulseDurationMs = Math.Clamp(durationMs + 220, 260, 520);
        pulseTimer.Start();
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            pulseTimer.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var pt = ToVirtual(e.Location);
        var nextMotor = HitTestMotor(pt);
        CanvasSelection? nextSlot = nextMotor == CanvasMotorZone.None ? HitTestSlot(pt) : null;

        if (nextMotor != hoveredMotor || nextSlot != hovered)
        {
            hoveredMotor = nextMotor;
            hovered = nextSlot;
            Cursor = nextMotor != CanvasMotorZone.None || nextSlot.HasValue ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (hovered.HasValue || hoveredMotor != CanvasMotorZone.None)
        {
            hovered = null;
            hoveredMotor = CanvasMotorZone.None;
            Cursor = Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left)
            return;
        Focus();
        var pt = ToVirtual(e.Location);

        var motor = HitTestMotor(pt);
        if (motor != CanvasMotorZone.None)
        {
            MotorClicked?.Invoke(motor);
            return;
        }

        var slot = HitTestSlot(pt);
        var next = slot ?? CanvasSelection.Global;
        if (next != selected)
        {
            selected = next;
            Invalidate();
        }
        SelectionChanged?.Invoke(next);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button != MouseButtons.Left)
            return;
        var pt = ToVirtual(e.Location);
        if (HitTestMotor(pt) != CanvasMotorZone.None)
            return;
        if (HitTestSlot(pt) is { Kind: CanvasTargetKind.Button } slot)
            ButtonDoubleClicked?.Invoke(slot.Button);
    }

    private PointF ToVirtual(Point client) =>
        new((client.X - offsetX) / scale, (client.Y - offsetY) / scale);

    private static CanvasMotorZone HitTestMotor(PointF pt)
    {
        foreach (var (zone, bounds, _, _) in MotorZones)
        {
            if (bounds.Contains(pt))
                return zone;
        }
        return CanvasMotorZone.None;
    }

    private static CanvasSelection? HitTestSlot(PointF pt)
    {
        foreach (var slot in Slots)
        {
            if (slot.Pill.Contains(pt) || slot.Hotspot.Contains(pt))
                return slot.Selection;
        }
        return null;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        g.Clear(BgColor);

        // Compute aspect-fit transform
        float pad = 10f;
        float availW = Math.Max(1f, Width - pad * 2);
        float availH = Math.Max(1f, Height - pad * 2);
        scale = Math.Min(availW / VirtualWidth, availH / VirtualHeight);
        offsetX = (Width - VirtualWidth * scale) / 2f;
        offsetY = (Height - VirtualHeight * scale) / 2f;

        DrawDotGrid(g);

        var state = g.Save();
        g.TranslateTransform(offsetX, offsetY);
        g.ScaleTransform(scale, scale);

        var activeMotors = ResolveHighlightedMotors();
        DrawCalloutLines(g, activeMotors);
        DrawController(g, activeMotors);
        DrawCalloutPills(g, activeMotors);
        DrawLegend(g);

        g.Restore(state);
    }

    private void DrawDotGrid(Graphics g)
    {
        using var dotBrush = new SolidBrush(DotColor);
        int step = Math.Max(16, (int)(22 * Math.Max(0.75f, scale)));
        for (int y = step / 2; y < Height; y += step)
        {
            for (int x = step / 2; x < Width; x += step)
                g.FillRectangle(dotBrush, x, y, 2, 2);
        }
    }

    private (bool LT, bool RT, bool LG, bool RG) ResolveHighlightedMotors()
    {
        bool lt = pulsingRumble.LeftTrigger > 0 || hoveredMotor == CanvasMotorZone.LeftTrigger;
        bool rt = pulsingRumble.RightTrigger > 0 || hoveredMotor == CanvasMotorZone.RightTrigger;
        bool lg = pulsingRumble.LeftGrip > 0 || hoveredMotor == CanvasMotorZone.LeftGrip;
        bool rg = pulsingRumble.RightGrip > 0 || hoveredMotor == CanvasMotorZone.RightGrip;

        var focus = hovered ?? selected;
        if (focus.Kind == CanvasTargetKind.Global)
        {
            if (globalPercent > 0)
            {
                lt |= (globalMotors & VibrationMotors.LeftTrigger) != 0;
                rt |= (globalMotors & VibrationMotors.RightTrigger) != 0;
                lg |= (globalMotors & VibrationMotors.LeftGrip) != 0;
                rg |= (globalMotors & VibrationMotors.RightGrip) != 0;
            }
        }
        else if (focus.Kind == CanvasTargetKind.Button && preset is not null &&
            preset.Bindings.TryGetValue(focus.Button, out var binding))
        {
            var vib = binding.EffectiveVibration(focus.Button);
            int percent = vib.Percent ?? globalPercent;
            if (percent > 0)
            {
                var resolved = VibrationResolver.ResolveMotors(vib, globalMotors);
                lt |= (resolved & VibrationMotors.LeftTrigger) != 0;
                rt |= (resolved & VibrationMotors.RightTrigger) != 0;
                lg |= (resolved & VibrationMotors.LeftGrip) != 0;
                rg |= (resolved & VibrationMotors.RightGrip) != 0;
            }
        }
        return (lt, rt, lg, rg);
    }

    private bool SlotUsesMotor(CanvasSelection sel, CanvasMotorZone zone)
    {
        if (zone == CanvasMotorZone.None || sel.Kind != CanvasTargetKind.Button || preset is null)
            return false;
        if (!preset.Bindings.TryGetValue(sel.Button, out var binding))
            return false;
        var vib = binding.EffectiveVibration(sel.Button);
        if ((vib.Percent ?? globalPercent) <= 0)
            return false;
        var resolved = VibrationResolver.ResolveMotors(vib, globalMotors);
        return zone switch
        {
            CanvasMotorZone.LeftTrigger => (resolved & VibrationMotors.LeftTrigger) != 0,
            CanvasMotorZone.RightTrigger => (resolved & VibrationMotors.RightTrigger) != 0,
            CanvasMotorZone.LeftGrip => (resolved & VibrationMotors.LeftGrip) != 0,
            CanvasMotorZone.RightGrip => (resolved & VibrationMotors.RightGrip) != 0,
            _ => false
        };
    }

    private (VibrationMotors Resolved, int Percent, bool IsFollowGlobal, bool HasVibration, bool HardwareUnsupported) GetButtonVibrationInfo(Buttons button)
    {
        if (preset is null || !preset.Bindings.TryGetValue(button, out var binding))
            return (VibrationMotors.None, 0, false, false, false);
        var vib = binding.EffectiveVibration(button);
        var resolved = VibrationResolver.ResolveMotors(vib, globalMotors);
        int pct = vib.Percent ?? globalPercent;
        bool active = resolved != VibrationMotors.None && pct > 0;
        bool unsupported = active && VibrationResolver.UsesTriggerMotors(resolved) && !triggersAvailable;
        return (resolved, pct, vib.FollowGlobal, active, unsupported);
    }

    internal static Color ColorForMotors(VibrationMotors resolved) => resolved switch
    {
        VibrationMotors.LeftTrigger => CyanMotor,
        VibrationMotors.RightTrigger => AmberMotor,
        VibrationMotors.BothTriggers => SkyMotor,
        VibrationMotors.LeftGrip => LeftGripMotor,
        VibrationMotors.RightGrip => RightGripMotor,
        VibrationMotors.BothGrips => BothGripsMotor,
        VibrationMotors.None => GrayMotor,
        _ when (resolved & VibrationMotors.LeftTrigger) != 0 => CyanMotor,
        _ when (resolved & VibrationMotors.RightTrigger) != 0 => AmberMotor,
        _ when (resolved & VibrationMotors.LeftGrip) != 0 => LeftGripMotor,
        _ => RightGripMotor
    };

    private static Color[] ActiveMotorColors(VibrationMotors resolved)
    {
        var colors = new List<Color>(4);
        if ((resolved & VibrationMotors.LeftTrigger) != 0) colors.Add(CyanMotor);
        if ((resolved & VibrationMotors.RightTrigger) != 0) colors.Add(AmberMotor);
        if ((resolved & VibrationMotors.LeftGrip) != 0) colors.Add(LeftGripMotor);
        if ((resolved & VibrationMotors.RightGrip) != 0) colors.Add(RightGripMotor);
        return [.. colors];
    }

    private void DrawCalloutLines(Graphics g, (bool LT, bool RT, bool LG, bool RG) _)
    {
        foreach (var slot in Slots)
        {
            bool livePressed = slot.Selection.Kind == CanvasTargetKind.Button && IsLivePressed(slot.Selection.Button);
            bool isFocused = slot.Selection == selected || slot.Selection == hovered ||
                SlotUsesMotor(slot.Selection, hoveredMotor);
            var (accent, isMapped, hasVib, _) = GetSlotVisualMeta(slot);

            float edgeX = slot.Side < 0 ? slot.Pill.Right : slot.Side > 0 ? slot.Pill.Left : slot.Pill.Left + slot.Pill.Width / 2f;
            float edgeY = slot.Side == 0 ? slot.Pill.Top : slot.Pill.Top + slot.Pill.Height / 2f;

            Color lineCol;
            if (livePressed)
                lineCol = LivePressedAccent;
            else if (isFocused)
                lineCol = viewMode == CanvasViewMode.Vibration && hasVib ? accent : SkyMotor;
            else if (viewMode == CanvasViewMode.Vibration && hasVib)
                lineCol = Color.FromArgb(165, accent);
            else if (isMapped)
                lineCol = Color.FromArgb(115, 134, 166);
            else
                lineCol = Color.FromArgb(55, 72, 98);

            using var pen = new Pen(lineCol, isFocused || livePressed ? 2.1f : 1.25f);
            if (!isMapped && !isFocused && !livePressed && viewMode == CanvasViewMode.Mapping)
                pen.DashStyle = DashStyle.Dot;

            if (slot.Side == 0)
            {
                float elbowY = edgeY - 16f;
                g.DrawLines(pen, [slot.Anchor, new PointF(slot.Anchor.X, elbowY), new PointF(edgeX, elbowY), new PointF(edgeX, edgeY)]);
            }
            else
            {
                float bendX = slot.Side < 0 ? edgeX + 18f : edgeX - 18f;
                g.DrawLines(pen, [slot.Anchor, new PointF(bendX, edgeY), new PointF(edgeX, edgeY)]);
            }

            using var dotBrush = new SolidBrush(lineCol);
            float r = isFocused ? 3.8f : 2.5f;
            g.FillEllipse(dotBrush, slot.Anchor.X - r, slot.Anchor.Y - r, r * 2, r * 2);
        }
    }

    private void DrawController(Graphics g, (bool LT, bool RT, bool LG, bool RG) activeMotors)
    {
        // Micro-shake controller slightly while motors are actively pulsing
        float jx = 0, jy = 0;
        if (!pulsingRumble.IsZero)
        {
            jx = (float)(jitterRandom.NextDouble() * 3.0 - 1.5);
            jy = (float)(jitterRandom.NextDouble() * 2.4 - 1.2);
        }

        var state = g.Save();
        g.TranslateTransform(jx, jy);

        // Ambient radial aura behind controller
        using (var auraPath = new GraphicsPath())
        {
            auraPath.AddEllipse(190, 50, 480, 350);
            using var auraBrush = new PathGradientBrush(auraPath)
            {
                CenterColor = Color.FromArgb(26, 56, 189, 248),
                SurroundColors = [Color.FromArgb(0, 17, 22, 34)]
            };
            g.FillPath(auraBrush, auraPath);
        }

        // Trigger housings
        DrawTriggerShell(g, 272, 32, 74, 62, activeMotors.LT || IsLivePressed(Buttons.LT), IsLivePressed(Buttons.LT) ? LivePressedAccent : CyanMotor);
        DrawTriggerShell(g, 514, 32, 74, 62, activeMotors.RT || IsLivePressed(Buttons.RT), IsLivePressed(Buttons.RT) ? LivePressedAccent : AmberMotor);

        // Main ergonomic Xbox body
        using (var shell = CreateControllerShellPath())
        {
            using var shadowBrush = new SolidBrush(Color.FromArgb(90, 0, 0, 0));
            var saved = g.Save();
            g.TranslateTransform(0, 10);
            g.FillPath(shadowBrush, shell);
            g.Restore(saved);

            using var fill = new LinearGradientBrush(new RectangleF(190, 82, 480, 330), ShellTop, ShellBottom, 90f);
            g.FillPath(fill, shell);
            using var border = new Pen(ShellBorder, 2f);
            g.DrawPath(border, shell);
        }

        // Bumpers LB / RB
        DrawBumper(g, Buttons.LB, new RectangleF(264, 92, 86, 24));
        DrawBumper(g, Buttons.RB, new RectangleF(510, 92, 86, 24));

        // 4 X-Ray motor zones
        DrawMotorZone(g, MotorZones[0], activeMotors.LT, pulsingRumble.LeftTrigger > 0, !triggersAvailable);
        DrawMotorZone(g, MotorZones[1], activeMotors.RT, pulsingRumble.RightTrigger > 0, !triggersAvailable);
        DrawMotorZone(g, MotorZones[2], activeMotors.LG, pulsingRumble.LeftGrip > 0, false);
        DrawMotorZone(g, MotorZones[3], activeMotors.RG, pulsingRumble.RightGrip > 0, false);

        // Xbox Nexus guide button
        using (var nexusBg = new SolidBrush(Color.FromArgb(19, 25, 37)))
        using (var nexusPen = new Pen(Color.FromArgb(72, 86, 110), 1.6f))
        {
            g.FillEllipse(nexusBg, 410, 118, 40, 40);
            g.DrawEllipse(nexusPen, 410, 118, 40, 40);
            using var xPen = new Pen(Color.FromArgb(148, 163, 184), 2.3f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(xPen, 421, 129, 439, 147);
            g.DrawLine(xPen, 439, 129, 421, 147);
        }

        // View & Menu center buttons
        DrawRoundButton(g, Buttons.View, 386, 186, 13, "⧉", null);
        DrawRoundButton(g, Buttons.Menu, 474, 186, 13, "☰", null);

        DrawStick(g, Buttons.L3, 304, 186, 32, "L3");

        // D-Pad (4 directional hotspots)
        DrawDpad(g, 362, 256);

        DrawStick(g, Buttons.R3, 498, 256, 30, "R3");
        foreach (var slot in Slots)
            if ((slot.Selection.Button & StickDirections.All) != 0)
                DrawRoundButton(g, slot.Selection.Button, slot.Anchor.X, slot.Anchor.Y, 8, slot.ShortName[^1].ToString(), null);

        // ABXY face buttons
        DrawRoundButton(g, Buttons.Y, 558, 154, 16, "Y", Color.FromArgb(250, 204, 21));
        DrawRoundButton(g, Buttons.X, 526, 186, 16, "X", Color.FromArgb(96, 165, 250));
        DrawRoundButton(g, Buttons.B, 590, 186, 16, "B", Color.FromArgb(248, 113, 113));
        DrawRoundButton(g, Buttons.A, 558, 218, 16, "A", Color.FromArgb(74, 222, 128));

        g.Restore(state);
    }

    private static GraphicsPath CreateControllerShellPath()
    {
        var p = new GraphicsPath();
        // Smooth symmetric Xbox Series X silhouette centered at X=430
        p.AddBezier(262, 98, 294, 80, 356, 78, 388, 88);
        p.AddLine(388, 88, 472, 88);
        p.AddBezier(472, 88, 504, 78, 566, 80, 598, 98);
        p.AddBezier(598, 98, 634, 120, 658, 180, 666, 256);
        p.AddBezier(666, 256, 672, 316, 662, 376, 628, 396);
        p.AddBezier(628, 396, 600, 412, 568, 388, 546, 350);
        p.AddBezier(546, 350, 528, 320, 514, 296, 492, 292);
        p.AddLine(492, 292, 368, 292);
        p.AddBezier(368, 292, 346, 296, 332, 320, 314, 350);
        p.AddBezier(314, 350, 292, 388, 260, 412, 232, 396);
        p.AddBezier(232, 396, 198, 376, 188, 316, 194, 256);
        p.AddBezier(194, 256, 202, 180, 226, 120, 262, 98);
        p.CloseFigure();
        return p;
    }

    private static void DrawTriggerShell(Graphics g, float x, float y, float w, float h, bool lit, Color accent)
    {
        using var path = RoundedRect(new RectangleF(x, y, w, h), 14);
        using var fill = new LinearGradientBrush(new RectangleF(x, y, w, h),
            Color.FromArgb(49, 60, 82), Color.FromArgb(26, 33, 48), 90f);
        g.FillPath(fill, path);
        using var pen = new Pen(lit ? accent : Color.FromArgb(58, 71, 96), lit ? 2f : 1.4f);
        g.DrawPath(pen, path);
    }

    private void DrawBumper(Graphics g, Buttons button, RectangleF rect)
    {
        var sel = CanvasSelection.ForButton(button);
        bool live = IsLivePressed(button);
        bool focused = selected == sel || hovered == sel || SlotUsesMotor(sel, hoveredMotor);
        var (resolved, _, _, hasVib, _) = GetButtonVibrationInfo(button);
        Color stroke = live ? LivePressedAccent : focused ? SkyMotor : (viewMode == CanvasViewMode.Vibration && hasVib ? ColorForMotors(resolved) : Color.FromArgb(72, 86, 114));

        using var path = RoundedRect(rect, 9);
        using var fill = new SolidBrush(live ? Color.FromArgb(24, 72, 62) : focused ? PillBgActive : Color.FromArgb(36, 46, 64));
        g.FillPath(fill, path);
        using var pen = new Pen(stroke, live || focused || (viewMode == CanvasViewMode.Vibration && hasVib) ? 2.1f : 1.4f);
        g.DrawPath(pen, path);

        using var font = new Font("Segoe UI", 12.5f, FontStyle.Bold, GraphicsUnit.Pixel);
        DrawCenteredText(g, button.ToString(), font, TextPrimary, rect);
    }

    private void DrawMotorZone(Graphics g, (CanvasMotorZone Zone, RectangleF Bounds, string Label, Color Accent) motor,
        bool lit, bool pulsing, bool unavailable)
    {
        bool isHovered = hoveredMotor == motor.Zone;
        bool active = lit || pulsing || isHovered;
        Color col = motor.Accent;

        int alphaBg = pulsing ? 92 : active ? 58 : (viewMode == CanvasViewMode.Vibration ? 36 : 22);
        int alphaBorder = pulsing ? 255 : active ? 240 : (viewMode == CanvasViewMode.Vibration ? 175 : 115);

        if (active)
        {
            var glowRect = RectangleF.Inflate(motor.Bounds, 16, 16);
            using var glowPath = new GraphicsPath();
            glowPath.AddEllipse(glowRect);
            using var glow = new PathGradientBrush(glowPath)
            {
                CenterColor = Color.FromArgb(pulsing ? 120 : 75, col),
                SurroundColors = [Color.FromArgb(0, col)]
            };
            g.FillPath(glow, glowPath);
        }

        if (pulsing)
        {
            float progress = Math.Clamp((Environment.TickCount64 - pulseStartTick) / (float)Math.Max(1, pulseDurationMs), 0f, 1f);
            float expand = 4f + progress * 16f;
            int ringAlpha = (int)((1f - progress) * 210);
            using var ripplePath = RoundedRect(RectangleF.Inflate(motor.Bounds, expand, expand), 16);
            using var ripplePen = new Pen(Color.FromArgb(ringAlpha, col), 2f);
            g.DrawPath(ripplePen, ripplePath);
        }

        using var path = RoundedRect(motor.Bounds, motor.Bounds.Height > 50 ? 18 : 9);
        using var fill = new SolidBrush(Color.FromArgb(alphaBg, col));
        g.FillPath(fill, path);
        using var pen = new Pen(Color.FromArgb(alphaBorder, col), active ? 2.1f : 1.35f);
        if (!active)
            pen.DashStyle = DashStyle.Dash;
        g.DrawPath(pen, path);

        using var font = new Font("Microsoft YaHei UI", 10.5f, active ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        using var textBrush = new SolidBrush(Color.FromArgb(active ? 255 : 210, col));
        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        string caption = unavailable && isHovered
            ? (motor.Zone == CanvasMotorZone.LeftTrigger ? "LT\n待检测" : "RT\n待检测")
            : motor.Label;
        g.DrawString(caption, font, textBrush, motor.Bounds, sf);
    }

    private void DrawStick(Graphics g, Buttons clickButton, float cx, float cy, float radius, string label)
    {
        var btnSel = CanvasSelection.ForButton(clickButton);
        bool live = IsLivePressed(clickButton);
        bool btnFocused = selected == btnSel || hovered == btnSel || SlotUsesMotor(btnSel, hoveredMotor);
        var (resolved, _, _, hasVib, _) = GetButtonVibrationInfo(clickButton);

        Color ringColor = live ? LivePressedAccent : btnFocused ? SkyMotor :
            (viewMode == CanvasViewMode.Vibration && hasVib ? ColorForMotors(resolved) : Color.FromArgb(62, 76, 102));

        using var wellBrush = new SolidBrush(Color.FromArgb(17, 22, 34));
        using var wellPen = new Pen(ringColor, live || btnFocused || (viewMode == CanvasViewMode.Vibration && hasVib) ? 2.2f : 1.5f);
        g.FillEllipse(wellBrush, cx - radius, cy - radius, radius * 2, radius * 2);
        g.DrawEllipse(wellPen, cx - radius, cy - radius, radius * 2, radius * 2);

        float capR = radius * 0.62f;
        using var capGrad = new LinearGradientBrush(new RectangleF(cx - capR, cy - capR, capR * 2, capR * 2),
            live ? Color.FromArgb(24, 92, 74) : Color.FromArgb(52, 65, 88), Color.FromArgb(22, 29, 43), 135f);
        g.FillEllipse(capGrad, cx - capR, cy - capR, capR * 2, capR * 2);
        using var capPen = new Pen(live ? LivePressedAccent : btnFocused ? SkyMotor : Color.FromArgb(78, 95, 124), 1.4f);
        g.DrawEllipse(capPen, cx - capR, cy - capR, capR * 2, capR * 2);

        using var font = new Font("Segoe UI", 12f, FontStyle.Bold, GraphicsUnit.Pixel);
        DrawCenteredText(g, label, font, TextPrimary, new RectangleF(cx - capR, cy - capR, capR * 2, capR * 2));
    }

    private void DrawDpad(Graphics g, float cx, float cy)
    {
        using var dishBrush = new SolidBrush(Color.FromArgb(19, 25, 38));
        using var dishPen = new Pen(Color.FromArgb(60, 75, 100), 1.5f);
        g.FillEllipse(dishBrush, cx - 31, cy - 31, 62, 62);
        g.DrawEllipse(dishPen, cx - 31, cy - 31, 62, 62);

        (Buttons Btn, RectangleF Rect, string Glyph)[] arms =
        [
            (Buttons.Up, new(cx - 9, cy - 26, 18, 18), "↑"),
            (Buttons.Down, new(cx - 9, cy + 8, 18, 18), "↓"),
            (Buttons.Left, new(cx - 26, cy - 9, 18, 18), "←"),
            (Buttons.Right, new(cx + 8, cy - 9, 18, 18), "→")
        ];
        using var centerBrush = new SolidBrush(Color.FromArgb(36, 46, 65));
        g.FillRectangle(centerBrush, cx - 9, cy - 9, 18, 18);

        using var font = new Font("Segoe UI", 12f, FontStyle.Bold, GraphicsUnit.Pixel);
        foreach (var (btn, rect, glyph) in arms)
        {
            var sel = CanvasSelection.ForButton(btn);
            bool live = IsLivePressed(btn);
            bool focused = selected == sel || hovered == sel || SlotUsesMotor(sel, hoveredMotor);
            var (resolved, _, _, hasVib, _) = GetButtonVibrationInfo(btn);
            Color stroke = live ? LivePressedAccent : focused ? SkyMotor : (viewMode == CanvasViewMode.Vibration && hasVib ? ColorForMotors(resolved) : Color.FromArgb(72, 88, 114));

            using var path = RoundedRect(rect, 4);
            using var fill = new SolidBrush(live ? Color.FromArgb(24, 72, 62) : focused ? PillBgActive : Color.FromArgb(37, 48, 68));
            g.FillPath(fill, path);
            using var pen = new Pen(stroke, live || focused || (viewMode == CanvasViewMode.Vibration && hasVib) ? 1.8f : 1.1f);
            g.DrawPath(pen, path);
            DrawCenteredText(g, glyph, font, live || focused ? Color.White : TextPrimary, rect);
        }
    }

    private void DrawRoundButton(Graphics g, Buttons button, float cx, float cy, float r, string label, Color? faceAccent)
    {
        var sel = CanvasSelection.ForButton(button);
        bool live = IsLivePressed(button);
        bool focused = selected == sel || hovered == sel || SlotUsesMotor(sel, hoveredMotor);
        var (resolved, _, _, hasVib, _) = GetButtonVibrationInfo(button);

        Color stroke = live ? LivePressedAccent : focused ? SkyMotor :
            viewMode == CanvasViewMode.Vibration
                ? (hasVib ? ColorForMotors(resolved) : Color.FromArgb(63, 76, 99))
                : (faceAccent ?? Color.FromArgb(74, 88, 114));
        Color textCol = live ? Color.White : viewMode == CanvasViewMode.Vibration
            ? (hasVib || focused ? TextPrimary : TextMuted)
            : (faceAccent ?? TextPrimary);

        var rect = new RectangleF(cx - r, cy - r, r * 2, r * 2);
        using var fill = new SolidBrush(live ? Color.FromArgb(24, 72, 62) : focused ? PillBgActive : Color.FromArgb(24, 32, 48));
        g.FillEllipse(fill, rect);
        using var pen = new Pen(stroke, live || focused || (viewMode == CanvasViewMode.Vibration && hasVib) ? 2.1f : 1.5f);
        g.DrawEllipse(pen, rect);

        using var font = new Font("Segoe UI", r >= 15 ? 13.5f : 11f, FontStyle.Bold, GraphicsUnit.Pixel);
        DrawCenteredText(g, label, font, textCol, rect);
    }

    private void DrawCalloutPills(Graphics g, (bool LT, bool RT, bool LG, bool RG) _)
    {
        using var mainFont = new Font("Microsoft YaHei UI", 11.5f, FontStyle.Regular, GraphicsUnit.Pixel);
        using var boldFont = new Font("Microsoft YaHei UI", 11.5f, FontStyle.Bold, GraphicsUnit.Pixel);

        foreach (var slot in Slots)
        {
            bool livePressed = slot.Selection.Kind == CanvasTargetKind.Button && IsLivePressed(slot.Selection.Button);
            bool isFocused = slot.Selection == selected || slot.Selection == hovered ||
                SlotUsesMotor(slot.Selection, hoveredMotor);
            var (accent, isMapped, hasVib, _) = GetSlotVisualMeta(slot);
            var resolvedMotors = slot.Selection.Kind == CanvasTargetKind.Button && hasVib
                ? GetButtonVibrationInfo(slot.Selection.Button).Resolved
                : VibrationMotors.None;
            var dotColors = ActiveMotorColors(resolvedMotors);
            string labelText = FormatSlotText(slot);

            Color borderCol = livePressed
                ? LivePressedAccent
                : isFocused
                    ? (viewMode == CanvasViewMode.Vibration && hasVib ? accent : SkyMotor)
                    : (viewMode == CanvasViewMode.Vibration && hasVib ? accent : PillBorder);
            Color fillCol = livePressed ? Color.FromArgb(20, 62, 54) : isFocused ? PillBgActive : (isMapped || (viewMode == CanvasViewMode.Vibration && hasVib) ? PillBg : PillBgDim);
            Color textCol = livePressed || isFocused ? Color.White : (isMapped || (viewMode == CanvasViewMode.Vibration && hasVib) ? TextPrimary : TextMuted);

            using var pillPath = RoundedRect(slot.Pill, 8);
            using var fillBrush = new SolidBrush(fillCol);
            g.FillPath(fillBrush, pillPath);
            using var borderPen = new Pen(borderCol, livePressed || isFocused ? 2f : (viewMode == CanvasViewMode.Vibration && hasVib ? 1.5f : 1.1f));
            g.DrawPath(borderPen, pillPath);

            float dotSize = 6.2f;
            float dotPitch = 8.6f;
            float dotsBlockW = dotColors.Length > 0 ? (dotColors.Length - 1) * dotPitch + dotSize + 10f : 0f;
            float rightReserve = dotColors.Length > 0 ? dotsBlockW + 8f : 8f;
            var textRect = new RectangleF(slot.Pill.X + 9f, slot.Pill.Y, slot.Pill.Width - 9f - rightReserve, slot.Pill.Height);
            using var textBrush = new SolidBrush(textCol);
            var sf = new StringFormat
            {
                Alignment = StringAlignment.Near,
                LineAlignment = StringAlignment.Center,
                Trimming = StringTrimming.EllipsisCharacter,
                FormatFlags = StringFormatFlags.NoWrap
            };
            g.DrawString(labelText, isFocused ? boldFont : mainFont, textBrush, textRect, sf);

            if (dotColors.Length > 0)
            {
                float badgeW = (dotColors.Length - 1) * dotPitch + dotSize + 8f;
                float badgeH = 16f;
                var badge = new RectangleF(slot.Pill.Right - badgeW - 6f, slot.Pill.Y + (slot.Pill.Height - badgeH) / 2f, badgeW, badgeH);
                using var badgePath = RoundedRect(badge, 6);
                using var badgeFill = new SolidBrush(Color.FromArgb(26, accent));
                using var badgePen = new Pen(Color.FromArgb(110, accent), 1f);
                g.FillPath(badgeFill, badgePath);
                g.DrawPath(badgePen, badgePath);

                float startX = badge.X + 4f;
                float cy = badge.Y + badge.Height / 2f - dotSize / 2f;
                for (int i = 0; i < dotColors.Length; i++)
                {
                    using var dotBrush = new SolidBrush(dotColors[i]);
                    g.FillEllipse(dotBrush, startX + i * dotPitch, cy, dotSize, dotSize);
                }
            }
        }
    }

    private void DrawLegend(Graphics g)
    {
        using var font = new Font("Microsoft YaHei UI", 11f, FontStyle.Regular, GraphicsUnit.Pixel);
        float y = 493f;
        float x = 14f;
        (VibrationMotors Motor, string Label)[] items =
        [
            (VibrationMotors.LeftTrigger, "左扳机"),
            (VibrationMotors.RightTrigger, "右扳机"),
            (VibrationMotors.LeftGrip, "左握把"),
            (VibrationMotors.RightGrip, "右握把"),
            (VibrationMotors.None, "无震动")
        ];
        foreach (var (motor, text) in items)
        {
            using var dot = new SolidBrush(ColorForMotors(motor));
            g.FillEllipse(dot, x, y - 4, 8, 8);
            x += 12;
            using var tb = new SolidBrush(TextMuted);
            var size = g.MeasureString(text, font);
            g.DrawString(text, font, tb, x, y - size.Height / 2f);
            x += size.Width + 12;
        }
        string tip = "双击配键鼠 · 点空白处进全局参数 · 点马达试震";
        using var tipBrush = new SolidBrush(TextMuted);
        var tipSize = g.MeasureString(tip, font);
        g.DrawString(tip, font, tipBrush, VirtualWidth - tipSize.Width - 14f, y - tipSize.Height / 2f);
    }

    private (Color Accent, bool IsMapped, bool HasVibration, bool Unsupported) GetSlotVisualMeta(SlotLayout slot)
    {
        if (slot.Selection.Kind == CanvasTargetKind.Button)
        {
            bool mapped = preset is not null && preset.Bindings.ContainsKey(slot.Selection.Button);
            var (resolved, _, _, hasVib, unsupported) = GetButtonVibrationInfo(slot.Selection.Button);
            return (ColorForMotors(resolved), mapped, hasVib, unsupported);
        }
        return (GrayMotor, false, false, false);
    }

    private string FormatSlotText(SlotLayout slot)
    {
        var btn = slot.Selection.Button;
        if (viewMode == CanvasViewMode.Vibration)
        {
            var (resolved, pct, follow, active, _) = GetButtonVibrationInfo(btn);
            if (!active)
                return $"{slot.ShortName} · 无震动";
            string targetName = ShortMotorsName(resolved);
            return follow ? $"{slot.ShortName} · 全局({targetName})" : $"{slot.ShortName} · {targetName} {pct}%";
        }

        if (preset is not null && preset.Bindings.TryGetValue(btn, out var binding))
        {
            string suffix = binding.SupportsTrigger && binding.Trigger switch
            {
                KeyTrigger.Hold => true,
                KeyTrigger.Repeat => true,
                _ => false
            } ? binding.Trigger == KeyTrigger.Hold ? " ·按住" : " ·连发" : "";
            return $"{slot.ShortName} → {ShortActionName(binding)}{suffix}";
        }
        return $"{slot.ShortName} → 未绑定";
    }

    internal static string ShortMotorsName(VibrationMotors motors) => motors switch
    {
        VibrationMotors.None => "无震动",
        VibrationMotors.LeftTrigger => "左扳机",
        VibrationMotors.RightTrigger => "右扳机",
        VibrationMotors.BothTriggers => "双扳机",
        VibrationMotors.LeftGrip => "左握把",
        VibrationMotors.RightGrip => "右握把",
        VibrationMotors.BothGrips => "双握把",
        VibrationMotors.All => "全四马达",
        _ => JoinMotorShortNames(motors)
    };

    internal static string FullMotorsName(VibrationMotors motors)
    {
        if (motors == VibrationMotors.None)
            return "无震动";
        var parts = new List<string>(4);
        if ((motors & VibrationMotors.LeftTrigger) != 0) parts.Add("左扳机");
        if ((motors & VibrationMotors.RightTrigger) != 0) parts.Add("右扳机");
        if ((motors & VibrationMotors.LeftGrip) != 0) parts.Add("左握把");
        if ((motors & VibrationMotors.RightGrip) != 0) parts.Add("右握把");
        return string.Join(" + ", parts);
    }

    private static string JoinMotorShortNames(VibrationMotors motors)
    {
        var parts = new List<string>(4);
        if ((motors & VibrationMotors.LeftTrigger) != 0) parts.Add("左扳");
        if ((motors & VibrationMotors.RightTrigger) != 0) parts.Add("右扳");
        if ((motors & VibrationMotors.LeftGrip) != 0) parts.Add("左握");
        if ((motors & VibrationMotors.RightGrip) != 0) parts.Add("右握");
        return string.Join("+", parts);
    }

    internal static string ShortActionName(Binding binding) => binding.Action switch
    {
        BindingAction.PreviousPage => "上一页",
        BindingAction.NextPage => "下一页",
        BindingAction.LeftClick => "鼠标左键",
        BindingAction.RightClick => "鼠标右键",
        BindingAction.MiddleClick => "鼠标中键",
        BindingAction.WheelUp => "滚轮上",
        BindingAction.WheelDown => "滚轮下",
        BindingAction.Keyboard => ShortcutCapture.Display(binding.Shortcut),
        BindingAction.Vibration => "仅震动",
        BindingAction.MovePointer => "移动鼠标",
        BindingAction.ScrollPage => "滚动页面",
        _ => throw new ArgumentOutOfRangeException(nameof(binding))
    };

    private static void DrawCenteredText(Graphics g, string text, Font font, Color color, RectangleF bounds)
    {
        using var brush = new SolidBrush(color);
        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(text, font, brush, bounds, sf);
    }

    private static GraphicsPath RoundedRect(RectangleF rect, float radius)
    {
        float d = Math.Min(radius * 2f, Math.Min(rect.Width, rect.Height));
        var path = new GraphicsPath();
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static SlotLayout[] BuildSlots()
    {
        const float lw = 176f, lh = 30f;
        const float leftX = 10f, rightX = VirtualWidth - lw - 10f;

        RectangleF Column(int index, int side) => new(side < 0 ? leftX : rightX, 34 + index * 36, lw, lh);
        SlotLayout Direction(Buttons button, string name, float x, float y, int index, int side) =>
            new(CanvasSelection.ForButton(button), name, new(x, y), Column(index, side), new(x - 8, y - 8, 16, 16), side);

        return
        [
            new(CanvasSelection.ForButton(Buttons.LT), "LT", new(309, 34), Column(0, -1), new(272, 24, 74, 22), -1),
            new(CanvasSelection.ForButton(Buttons.LB), "LB", new(272, 104), Column(1, -1), new(264, 92, 86, 24), -1),
            new(CanvasSelection.ForButton(Buttons.L3), "L3", new(284, 186), Column(2, -1), new(289, 171, 30, 30), -1),
            Direction(Buttons.LeftStickUp, "左摇杆↑", 304, 160, 3, -1),
            Direction(Buttons.LeftStickLeft, "左摇杆←", 278, 186, 4, -1),
            Direction(Buttons.LeftStickRight, "左摇杆→", 330, 186, 5, -1),
            Direction(Buttons.LeftStickDown, "左摇杆↓", 304, 212, 6, -1),
            new(CanvasSelection.ForButton(Buttons.Up), "十字↑", new(362, 234), Column(7, -1), new(353, 230, 18, 18), -1),
            new(CanvasSelection.ForButton(Buttons.Left), "十字←", new(340, 256), Column(8, -1), new(336, 247, 18, 18), -1),
            new(CanvasSelection.ForButton(Buttons.Right), "十字→", new(384, 256), Column(9, -1), new(370, 247, 18, 18), -1),
            new(CanvasSelection.ForButton(Buttons.Down), "十字↓", new(362, 278), Column(10, -1), new(353, 264, 18, 18), -1),

            new(CanvasSelection.ForButton(Buttons.RT), "RT", new(551, 34), Column(0, 1), new(514, 24, 74, 22), 1),
            new(CanvasSelection.ForButton(Buttons.RB), "RB", new(588, 104), Column(1, 1), new(510, 92, 86, 24), 1),
            new(CanvasSelection.ForButton(Buttons.Y), "Y", new(570, 154), Column(2, 1), new(542, 138, 32, 32), 1),
            new(CanvasSelection.ForButton(Buttons.B), "B", new(604, 186), Column(3, 1), new(574, 170, 32, 32), 1),
            new(CanvasSelection.ForButton(Buttons.A), "A", new(570, 218), Column(4, 1), new(542, 202, 32, 32), 1),
            new(CanvasSelection.ForButton(Buttons.X), "X", new(526, 200), Column(5, 1), new(510, 170, 32, 32), 1),
            new(CanvasSelection.ForButton(Buttons.R3), "R3", new(518, 256), Column(6, 1), new(483, 241, 30, 30), 1),
            Direction(Buttons.RightStickUp, "右摇杆↑", 498, 231, 7, 1),
            Direction(Buttons.RightStickLeft, "右摇杆←", 473, 256, 8, 1),
            Direction(Buttons.RightStickRight, "右摇杆→", 523, 256, 9, 1),
            Direction(Buttons.RightStickDown, "右摇杆↓", 498, 281, 10, 1),

            // Bottom center (2)
            new(CanvasSelection.ForButton(Buttons.View), "View", new(386, 199), new(258, 428, 162, lh), new(372, 172, 28, 28), 0),
            new(CanvasSelection.ForButton(Buttons.Menu), "Menu", new(474, 199), new(440, 428, 162, lh), new(460, 172, 28, 28), 0)
        ];
    }
}
