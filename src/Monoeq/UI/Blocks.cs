// Ported from MonoClip, UI/SettingsBlocks.cs (GPL-2.0-or-later).
using System.Drawing.Drawing2D;
namespace Monoeq.UI;

// Building blocks of the popup: a near-black page of slightly rounded blocks that all share one height.
internal static class Look
{
    public static readonly Color Page = Color.FromArgb(14, 14, 14), Card = Color.FromArgb(27, 27, 27), Field = Color.FromArgb(40, 40, 40),
        Line = Color.FromArgb(52, 52, 52), Text = Color.FromArgb(238, 238, 238), Muted = Color.FromArgb(150, 150, 150), Off = Color.FromArgb(72, 72, 72);
    // Logical (96 DPI) sizes: every card and button row is RowHeight tall.
    public const int RowHeight = 38, Radius = 6, Gap = 6, SectionGap = 16, Pad = 14, Inset = 12;
    public static Font Body() => new("Segoe UI", 9);
    public static Font Strong(float points) => new("Segoe UI Semibold", points);
    public static Font Icons(float points) => new("Segoe Fluent Icons", points);
    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var path = new GraphicsPath(); float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0) { path.AddRectangle(r); return path; }
        path.AddArc(r.X, r.Y, d, d, 180, 90); path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); path.AddArc(r.X, r.Bottom - d, d, d, 90, 90); path.CloseFigure();
        return path;
    }
    // Half-pixel offset: GDI+ otherwise samples shapes at pixel corners, which leaves a lighter step right after the
    // top corners.
    public static void Fill(Graphics g, RectangleF r, float radius, Color color) { g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality; using var path = Rounded(r, radius); using var brush = new SolidBrush(color); g.FillPath(brush, path); }
    // The colour behind a control's rounded corners: the nearest opaque parent.
    public static Color Behind(Control control) { for (var p = control.Parent; p != null; p = p.Parent) if (p.BackColor.A == 255) return p.BackColor; return Page; }
    public static Color Shade(Color c, int delta) => Color.FromArgb(c.A, Math.Clamp(c.R + delta, 0, 255), Math.Clamp(c.G + delta, 0, 255), Math.Clamp(c.B + delta, 0, 255));
}

// A panel that lays out its blocks itself and knows which of them are meant to be shown: Visible reads false while
// the window is still hidden, but the popup measures its home page before it appears.
internal abstract class BlockPanel : Panel
{
    readonly HashSet<Control> hidden = [];
    public void SetShown(Control block, bool shown) { if (shown) hidden.Remove(block); else hidden.Add(block); block.Visible = shown; PerformLayout(); }
    protected bool IsShown(Control block) => !hidden.Contains(block);
}

// One rounded block: a caption on the left, an optional control on the right (or stretched across the rest).
// Clicking the block toggles a switch in it, or focuses its control.
internal sealed class Card : Panel
{
    readonly int controlWidth; readonly bool stretch;
    public Label Caption { get; } = new() { AutoSize = false, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
    public Control? Control { get; }
    public Card(string caption, Control? control = null, int logicalControlWidth = 0, bool stretch = false)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Look.Card; ForeColor = Look.Text; controlWidth = logicalControlWidth; this.stretch = stretch; Control = control;
        Caption.Text = caption; Caption.BackColor = Look.Card; Controls.Add(Caption);
        if (control != null) { Controls.Add(control); control.AccessibleName ??= caption; }
        Caption.Click += (_, _) => Activate(); Click += (_, _) => Activate(); if (control is CheckBox) Cursor = Cursors.Hand;
    }
    // Clicking a switch's block flips the switch, like clicking the switch itself.
    void Activate() { if (Control is CheckBox box && box.Enabled) box.Checked = !box.Checked; else Control?.Focus(); }
    public override Size GetPreferredSize(Size proposed) => new(proposed.Width, LogicalToDeviceUnits(Look.RowHeight));
    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        int inset = LogicalToDeviceUnits(Look.Inset), right = Width - LogicalToDeviceUnits(8);
        if (Control is { } c)
        {
            int w = stretch ? Math.Max(LogicalToDeviceUnits(40), right - TextRenderer.MeasureText(Caption.Text, Caption.Font).Width - inset * 2)
                : controlWidth > 0 ? LogicalToDeviceUnits(controlWidth) : c.GetPreferredSize(Size.Empty).Width;
            // Drop-downs keep their own height whatever is asked; centre on the height the control actually took.
            c.SetBounds(right - w, 0, w, Math.Min(c.GetPreferredSize(Size.Empty).Height, Height - LogicalToDeviceUnits(8))); c.Top = (Height - c.Height) / 2;
            Caption.SetBounds(inset, 0, Math.Max(0, c.Left - inset - LogicalToDeviceUnits(6)), Height);
        }
        else Caption.SetBounds(inset, 0, Width - inset * 2, Height);
    }
    protected override void OnPaint(PaintEventArgs e) { e.Graphics.Clear(Look.Behind(this)); Look.Fill(e.Graphics, new RectangleF(0, 0, Width, Height), LogicalToDeviceUnits(Look.Radius), BackColor); }
}

// Buttons or cards side by side, sharing the width evenly; icon switches stay square. Only the visible ones take part.
internal sealed class Row : BlockPanel
{
    public Row(params Control[] blocks) { BackColor = Look.Page; foreach (var b in blocks) Controls.Add(b); }
    public override Size GetPreferredSize(Size proposed) => new(proposed.Width, LogicalToDeviceUnits(Look.RowHeight));
    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        var shown = Controls.Cast<Control>().Where(IsShown).ToList();
        int icons = shown.Count(c => c is IconToggle), gap = LogicalToDeviceUnits(Look.Gap), x = 0;
        int width = (Width - gap * (shown.Count - 1) - Height * icons) / Math.Max(1, shown.Count - icons);
        foreach (var c in shown) { int w = c is IconToggle ? Height : width; c.SetBounds(x, 0, w, Height); x += w + gap; }
    }
}

// The page: a scrolling column of blocks with even gaps; section titles get a little more room above.
internal sealed class Page : BlockPanel
{
    readonly List<(Control Control, int Gap)> items = [];
    public int ContentHeight { get; private set; }
    public Page() { AutoScroll = true; BackColor = Look.Page; Dock = DockStyle.Fill; }
    public T Add<T>(T control, int logicalGap = Look.Gap) where T : Control
    {
        items.Add((control, logicalGap)); Controls.Add(control);
        if (control is Label) control.TextChanged += (_, _) => PerformLayout(); // notes wrap to more or fewer lines
        return control;
    }
    public Label Section(string text) => Add(new Label { Text = text, AutoSize = false, ForeColor = Look.Muted, Font = Look.Strong(8), UseMnemonic = false }, Look.SectionGap);
    public Label Note(string text, int logicalGap = 4) => Add(new Label { Text = text, AutoSize = false, ForeColor = Look.Muted, UseMnemonic = false }, logicalGap);
    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        int pad = LogicalToDeviceUnits(Look.Pad), width = Math.Max(LogicalToDeviceUnits(100), ClientSize.Width - pad * 2), y = pad; bool first = true;
        foreach (var (c, gap) in items)
        {
            if (!IsShown(c)) continue;
            if (c is Label { Text.Length: 0 }) { c.SetBounds(pad, y + AutoScrollPosition.Y, width, 0); continue; }
            if (!first) y += LogicalToDeviceUnits(gap); first = false;
            int h = c is Label l ? TextRenderer.MeasureText(l.Text, l.Font, new Size(width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height : c.GetPreferredSize(new Size(width, 0)).Height;
            c.SetBounds(pad, y + AutoScrollPosition.Y, width, h); y += h;
        }
        ContentHeight = y + pad;
        if (AutoScrollMinSize.Height != ContentHeight) AutoScrollMinSize = new Size(0, ContentHeight);
    }
}

// A page title with an optional round icon button on either side (back on the left, close on the right).
internal sealed class Header : Panel
{
    readonly Label title; readonly Button? left, right;
    public Header(string text, float points, Button? left = null, Button? right = null)
    {
        BackColor = Look.Page; this.left = left; this.right = right;
        title = new Label { Text = text, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft, Font = Look.Strong(points), UseMnemonic = false };
        Controls.Add(title); if (left != null) Controls.Add(left); if (right != null) Controls.Add(right);
    }
    public override Size GetPreferredSize(Size proposed) => new(proposed.Width, LogicalToDeviceUnits(34));
    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e); int size = LogicalToDeviceUnits(32), gap = LogicalToDeviceUnits(6), top = (Height - size) / 2;
        left?.SetBounds(0, top, size, size); right?.SetBounds(Width - size, top, size, size);
        int x = left == null ? 0 : size + gap; title.SetBounds(x, 0, Width - x - (right == null ? 0 : size + gap), Height);
    }
}

// On/off switch drawn as a small pill (monochrome; no system accent colour). Still a CheckBox for its value.
internal sealed class MonoToggle : CheckBox
{
    public MonoToggle()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat; AutoSize = false; Cursor = Cursors.Hand; Size = new Size(36, 20);
    }
    public override Size GetPreferredSize(Size proposed) => new(LogicalToDeviceUnits(36), LogicalToDeviceUnits(20));
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(Look.Behind(this)); float h = Height - 1, w = Math.Min(Width - 1, h * 1.8f), x = Width - 1 - w;
        Look.Fill(g, new RectangleF(x, 0, w, h), h / 2, !Enabled ? Look.Field : Checked ? Look.Text : Look.Off);
        float knob = h - LogicalToDeviceUnits(6), kx = Checked ? x + w - knob - LogicalToDeviceUnits(3) : x + LogicalToDeviceUnits(3);
        using (var brush = new SolidBrush(Checked ? Look.Page : Color.FromArgb(190, 190, 190))) g.FillEllipse(brush, kx, LogicalToDeviceUnits(3), knob, knob);
        if (Focused && ShowFocusCues) using (var pen = new Pen(Look.Muted) { DashStyle = DashStyle.Dot }) using (var path = Look.Rounded(new RectangleF(x - 2, -0.5f, w + 3, h + 1), h / 2 + 1)) g.DrawPath(pen, path);
    }
}

// On/off switch drawn as a square block with an icon: white while it is on.
internal sealed class IconToggle : CheckBox
{
    bool hover;
    public IconToggle(string glyph)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat; AutoSize = false; Cursor = Cursors.Hand; Text = glyph; Font = Look.Icons(11);
    }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(Look.Behind(this));
        var fill = Checked ? Look.Text : Look.Card; if (hover && Enabled) fill = Look.Shade(fill, Checked ? -22 : 16);
        Look.Fill(g, new RectangleF(0, 0, Width, Height), LogicalToDeviceUnits(Look.Radius), fill);
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, !Enabled ? Look.Off : Checked ? Look.Page : Look.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -4, -4), Look.Muted, fill);
    }
}

// A slider with a few named steps. Windows' own slider handles the keyboard and screen readers; the mouse picks the
// nearest step anywhere on it, and the wheel scrolls the page.
internal sealed class StepSlider : TrackBar
{
    readonly string[] steps;
    public StepSlider(params string[] steps)
    {
        this.steps = steps;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AutoSize = false; TickStyle = TickStyle.None; Maximum = steps.Length - 1; LargeChange = 1; Cursor = Cursors.Hand; BackColor = Look.Card;
        AccessibleDescription = steps[0];
    }
    float Knob => LogicalToDeviceUnits(14);
    float Track => Width - LogicalToDeviceUnits(48);
    protected override void WndProc(ref Message m)
    {
        const int MouseMove = 0x0200, LeftDown = 0x0201, LeftUp = 0x0202, LeftDoubleClick = 0x0203;
        if (m.Msg == WheelToPage.WmMouseWheel && WheelToPage.Forward(this, ref m)) return;
        if (m.Msg is LeftDown or LeftDoubleClick) { Focus(); Capture = true; Pick(m.LParam); return; }
        if (m.Msg == MouseMove && Capture) { Pick(m.LParam); return; }
        if (m.Msg == LeftUp) { Capture = false; return; }
        base.WndProc(ref m);
    }
    void Pick(IntPtr position)
    {
        int x = (short)(position.ToInt64() & 0xFFFF);
        Value = Math.Clamp((int)Math.Round((x - Knob / 2) / (Track - Knob) * Maximum), 0, Maximum);
    }
    protected override void OnValueChanged(EventArgs e) { AccessibleDescription = steps[Value]; Invalidate(); base.OnValueChanged(e); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    public override Size GetPreferredSize(Size proposed) => new(LogicalToDeviceUnits(200), LogicalToDeviceUnits(24));
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(BackColor);
        float knob = Knob, line = LogicalToDeviceUnits(4), middle = Height / 2f, span = Track - knob, x = span * Value / Maximum;
        var color = Enabled ? Look.Text : Look.Off;
        Look.Fill(g, new RectangleF(0, middle - line / 2, Track, line), line / 2, Look.Off);
        if (Value > 0) Look.Fill(g, new RectangleF(0, middle - line / 2, x + knob / 2, line), line / 2, color);
        for (int i = 0; i <= Maximum; i++)
            if (i != Value) { float dot = LogicalToDeviceUnits(8); Look.Fill(g, new RectangleF(span * i / Maximum + (knob - dot) / 2, middle - dot / 2, dot, dot), dot / 2, i < Value ? color : Look.Off); }
        if (Focused) { float ring = LogicalToDeviceUnits(20); Look.Fill(g, new RectangleF(Math.Max(0, x + (knob - ring) / 2), middle - ring / 2, ring, ring), ring / 2, Look.Off); }
        Look.Fill(g, new RectangleF(x, middle - knob / 2, knob, knob), knob / 2, color);
        TextRenderer.DrawText(g, steps[Value], Font, ClientRectangle, color, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }
}
