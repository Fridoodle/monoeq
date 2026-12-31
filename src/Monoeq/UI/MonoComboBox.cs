// Ported from MonoClip, UI/MonoComboBox.cs (GPL-2.0-or-later).
namespace Monoeq.UI;

// Dark drop-down; the wheel scrolls the page instead of changing it.
internal sealed class MonoComboBox : ComboBox
{
    // Owner-drawn rows have a fixed height that WinForms does not rescale when the window moves to a
    // monitor with different scaling; recompute it whenever the DPI or the (rescaled) font changes.
    // Not before the window exists: setting it would create that window early, which makes every later change slow.
    void FitItemHeight() { if (IsHandleCreated && DrawMode != DrawMode.Normal) ItemHeight = Math.Max(LogicalToDeviceUnits(24), Font.Height + LogicalToDeviceUnits(6)); }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); FitItemHeight(); }
    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); FitItemHeight(); }
    protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); FitItemHeight(); }
    // Check the message first: DroppedDown itself sends a window message.
    protected override void WndProc(ref Message m)
    {
        const int KeyDown = 0x0100, SysKeyDown = 0x0104, LeftDown = 0x0201, LeftDoubleClick = 0x0203;
        if (m.Msg == WheelToPage.WmMouseWheel && !DroppedDown && WheelToPage.Forward(this, ref m)) return;
        if (m.Msg is LeftDown or LeftDoubleClick || m.Msg == KeyDown && (Keys)m.WParam == Keys.F4 || m.Msg == SysKeyDown && (Keys)m.WParam is Keys.Down or Keys.Up)
        {
            Focus(); OpenList(); return;
        }
        base.WndProc(ref m);
    }

    // Windows' own list cannot be rounded and runs out of the popup, so a menu takes its place. It ends at the right edge
    // of the box and grows to the left. Only accessibility tools can still open the original.
    long closedAt;
    internal ContextMenuStrip? List { get; private set; }
    internal void OpenList()
    {
        // The click that closes the list also arrives here.
        if (List != null || Items.Count == 0 || Environment.TickCount64 - closedAt < 150) return;
        int pad = LogicalToDeviceUnits(4), form = FindForm() is { } f ? PointToScreen(new Point(Width, 0)).X - f.Left - LogicalToDeviceUnits(Look.Pad) : Width;
        int text = Items.Cast<object>().Max(i => TextRenderer.MeasureText(i.ToString(), Font, Size.Empty, TextFormatFlags.NoPrefix).Width);
        int width = Math.Clamp(text + LogicalToDeviceUnits(20) + pad * 2, Width, Math.Max(Width, form));
        var list = MakeList(this, width, Items.Cast<object>().Select((item, i) => (item.ToString() ?? "", (Action)(() => SelectedIndex = i))));
        list.Closed += (_, _) => { closedAt = Environment.TickCount64; List = null; if (IsHandleCreated) BeginInvoke(list.Dispose); };
        List = list;
        // Above the box when there is no room below, because Windows would push the list over the box.
        int height = list.GetPreferredSize(Size.Empty).Height, below = Height + pad;
        bool fits = PointToScreen(new Point(0, below + height)).Y <= Screen.FromControl(this).WorkingArea.Bottom;
        list.Show(this, new Point(Width - width, fits ? below : -height - pad));
        if (SelectedIndex >= 0) list.Items[SelectedIndex].Select();
    }

    /// <summary>A menu in the look of these lists. The caller shows it, and disposes it once it is closed.</summary>
    internal static ContextMenuStrip MakeList(Control owner, int width, IEnumerable<(string Text, Action Click)> entries)
    {
        int pad = owner.LogicalToDeviceUnits(4);
        var list = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = false, BackColor = Look.Field, ForeColor = Look.Text, Font = owner.Font, Renderer = new ListRenderer(), ShowItemToolTips = false, AccessibleName = owner.AccessibleName };
        list.HandleCreated += (_, _) => WindowChrome.RoundedFrame(list.Handle);
        foreach (var (text, click) in entries)
        {
            var item = new ToolStripMenuItem(text) { AutoSize = false, Margin = Padding.Empty, Size = new Size(width, owner.LogicalToDeviceUnits(28)) };
            item.Click += (_, _) => click();
            list.Items.Add(item);
        }
        list.Padding = new Padding(0, pad, 0, pad);
        list.MaximumSize = new Size(width, owner.LogicalToDeviceUnits(320));
        list.MinimumSize = new Size(width, 0);
        return list;
    }

    sealed class ListRenderer : ToolStripRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) => e.Graphics.Clear(Look.Field);
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            // The menu ignores side padding, so the highlight keeps the distance itself.
            int pad = e.ToolStrip!.LogicalToDeviceUnits(4);
            if (e.Item.Selected) Look.Fill(e.Graphics, new RectangleF(pad - e.Item.Bounds.X, 0, e.ToolStrip.Width - pad * 2, e.Item.Height), e.ToolStrip!.LogicalToDeviceUnits(Look.Radius - 2), Look.Text);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) => TextRenderer.DrawText(e.Graphics, e.Item.Text, e.TextFont,
            Rectangle.Inflate(new Rectangle(Point.Empty, e.Item.Size), -e.ToolStrip!.LogicalToDeviceUnits(10), 0), e.Item.Selected ? Look.Page : Look.Text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }

    // The closed box paints itself as a rounded field with a chevron: Windows draws a light border and arrow box even
    // when flat.
    public MonoComboBox() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(Look.Behind(this));
        var r = new RectangleF(0, 0, Width - 1, Height - 1); Look.Fill(g, r, LogicalToDeviceUnits(Look.Radius - 2), BackColor);
        if (Focused) using (var pen = new Pen(Look.Muted)) using (var path = Look.Rounded(new RectangleF(0.5f, 0.5f, Width - 2, Height - 2), LogicalToDeviceUnits(Look.Radius - 2))) g.DrawPath(pen, path);
        int arrow = LogicalToDeviceUnits(22), pad = LogicalToDeviceUnits(8);
        TextRenderer.DrawText(g, SelectedItem?.ToString() ?? "", Font, new Rectangle(pad, 0, Width - pad - arrow, Height), Enabled ? ForeColor : Look.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        using var icons = Look.Icons(7.5f);
        TextRenderer.DrawText(g, "\uE70D", icons, new Rectangle(Width - arrow - LogicalToDeviceUnits(2), 0, arrow, Height), Look.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine); // chevron down
    }
    protected override void OnSelectedIndexChanged(EventArgs e) { base.OnSelectedIndexChanged(e); Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}
