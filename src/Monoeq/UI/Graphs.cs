namespace Monoeq.UI;

// The level of the microphone from -60 to 0 dB. It falls slowly, so that short peaks can be seen.
internal sealed class LevelBar : Control
{
    float level;
    public LevelBar() => SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    public void Show(float peak)
    {
        float next = Math.Max(Math.Clamp(1 + MathF.Log10(Math.Max(peak, 1e-6f)) / 3, 0, 1), Math.Max(0, level - 0.04f));
        if (next != level) { level = next; Invalidate(); }
    }
    public override Size GetPreferredSize(Size proposed) => new(LogicalToDeviceUnits(100), LogicalToDeviceUnits(6));
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Look.Behind(this));
        Look.Fill(e.Graphics, new RectangleF(0, 0, Width, Height), Height / 2f, Look.Field);
        if (level > 0) Look.Fill(e.Graphics, new RectangleF(0, 0, Math.Max(Height, Width * level), Height), Height / 2f, Look.Text);
    }
}

// The curve of a profile from 20 Hz to 20 kHz. The right channel is grey and only shows where it differs from the left.
// With dots, the mouse moves them. The keyboard does too: space picks a dot, the arrow keys move it.
internal sealed class CurveView : Control
{
    const int Points = 240;
    double[] left = [], right = [];
    int range = 12, dot;
    Point last;
    public IReadOnlyList<Band>? Dots { get; private set; }
    public bool Dragging { get; private set; }
    /// <summary>A dot was moved by the user. Also raised once more when the mouse lets go.</summary>
    public event Action? Moved;

    public CurveView() => SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);

    public void Show(Eq? eq, IReadOnlyList<Band>? dots)
    {
        double[] Curve(string channel)
        {
            var gain = eq!.Response(48000, channel);
            return [.. Enumerable.Range(0, Points).Select(i => Math.Clamp(gain(20 * Math.Pow(1000, i / (Points - 1.0))), -200, 200))];
        }
        (left, right) = eq == null ? ([], []) : (Curve("L"), Curve("R"));
        // Low-pass filters fall without end, so the scale stops at 24 dB. With dots it is fixed, or it would move under the mouse.
        range = dots != null ? (int)Sound.MaxGain : Math.Clamp((int)Math.Ceiling(left.Concat(right).Select(Math.Abs).DefaultIfEmpty(0).Max() / 6) * 6, 12, 24);
        Dots = dots;
        TabStop = dots != null;
        AccessibleDescription = Readout();
        Invalidate();
    }

    string Readout() => Dots == null ? "" : $"{(Dots[dot].Freq >= 1000 ? $"{Dots[dot].Freq / 1000:0.0} kHz" : $"{Dots[dot].Freq:0} Hz")}   {Dots[dot].Gain:+0.0;-0.0;0.0} dB";

    void MoveDot(double freq, double gain)
    {
        var moved = Sound.Move(Dots!, dot, freq, gain);
        if (moved[dot] == Dots![dot]) return;
        Show(new Eq(moved, []), moved);
        Moved?.Invoke();
    }

    float X(double freq) => (float)(Math.Log(freq / 20) / Math.Log(1000) * Width);
    double Half => Height / 2.0 - LogicalToDeviceUnits(8);
    float Y(double gain) => (float)(Height / 2.0 - gain / range * Half);

    int DotAt(Point p)
    {
        if (Dots == null || !Enabled) return -1;
        double Distance(int i) => Math.Sqrt(Math.Pow(X(Dots[i].Freq) - p.X, 2) + Math.Pow(Y(Dots[i].Gain) - p.Y, 2));
        int nearest = Enumerable.Range(0, Dots.Count).MinBy(Distance);
        return Distance(nearest) <= LogicalToDeviceUnits(18) ? nearest : -1;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || DotAt(e.Location) is not (>= 0 and var hit)) return;
        dot = hit; last = e.Location; Focus();
        if (e.Clicks == 2) MoveDot(Dots![dot].Freq, 0); else Dragging = true;
        Invalidate();
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!Dragging || Dots == null) { Cursor = DotAt(e.Location) >= 0 ? Cursors.Hand : Cursors.Default; return; }
        if (e.Location == last) return; // Windows also reports moves that are none
        last = e.Location;
        MoveDot(20 * Math.Pow(1000, (double)e.X / Width), (Height / 2.0 - e.Y) / Half * range);
    }
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Dragging || Capture) return;
        Dragging = false; Invalidate(); Moved?.Invoke();
    }

    protected override bool IsInputKey(Keys key) => Dots != null && key is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(key);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Dots == null || Dragging) return;
        var (freq, gain) = (Dots[dot].Freq, Dots[dot].Gain);
        const double Step = 1.1;
        switch (e.KeyCode)
        {
            case Keys.Space: dot = (dot + 1) % Dots.Count; AccessibleDescription = Readout(); Invalidate(); break;
            case Keys.Left: MoveDot(freq / Step, gain); break;
            case Keys.Right: MoveDot(freq * Step, gain); break;
            case Keys.Up: MoveDot(freq, gain + 0.5); break;
            case Keys.Down: MoveDot(freq, gain - 0.5); break;
        }
    }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    public override Size GetPreferredSize(Size proposed) => new(proposed.Width, LogicalToDeviceUnits(120));

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Look.Behind(this));
        Look.Fill(g, new RectangleF(0, 0, Width, Height), LogicalToDeviceUnits(Look.Radius), Look.Card);
        using var small = new Font("Segoe UI", 7.5f);
        using (var line = new Pen(Look.Line))
        {
            foreach (var (freq, text) in new[] { (100, "100"), (1000, "1k"), (10000, "10k") })
            {
                g.DrawLine(line, X(freq), 0, X(freq), Height);
                TextRenderer.DrawText(g, text, small, new Point((int)X(freq) + 1, Height - small.Height - LogicalToDeviceUnits(2)), Look.Muted);
            }
            g.DrawLine(line, 0, Y(0), Width, Y(0));
        }
        int edge = LogicalToDeviceUnits(4), top = LogicalToDeviceUnits(3);
        TextRenderer.DrawText(g, $"±{range} dB", small, new Point(edge, top), Look.Muted);
        if (Dots != null) TextRenderer.DrawText(g, Focused ? Readout() : "Drag the dots", small, new Rectangle(0, top, Width - edge, small.Height), Look.Muted, TextFormatFlags.Right);
        foreach (var (curve, color) in new[] { (right, Look.Muted), (left, Look.Text) })
        {
            if (curve.Length == 0) continue;
            using var pen = new Pen(color, LogicalToDeviceUnits(2)) { LineJoin = System.Drawing.Drawing2D.LineJoin.Round };
            g.DrawLines(pen, curve.Select((gain, i) => new PointF(i * Width / (Points - 1f), Y(gain))).ToArray());
        }
        for (int i = 0; i < Dots?.Count; i++)
        {
            float x = X(Dots[i].Freq), y = Y(Dots[i].Gain);
            void Disc(int logical, Color color) { float r = LogicalToDeviceUnits(logical); Look.Fill(g, new RectangleF(x - r, y - r, r * 2, r * 2), r, color); }
            if (Focused && i == dot) Disc(9, Look.Off);
            Disc(7, Look.Card);
            Disc(5, Enabled ? Look.Text : Look.Off);
        }
    }
}
