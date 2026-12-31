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
internal sealed class CurveView : Control
{
    const int Points = 240;
    double[] left = [], right = [];
    int range = 12;
    public CurveView() => SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

    public void Show(Eq? eq, double cut)
    {
        double[] Curve(string channel)
        {
            var gain = eq!.Response(48000, channel);
            return [.. Enumerable.Range(0, Points).Select(i => Math.Clamp(gain(20 * Math.Pow(1000, i / (Points - 1.0))) - cut, -200, 200))];
        }
        (left, right) = eq == null ? ([], []) : (Curve("L"), Curve("R"));
        // Low-pass filters fall without end, so the scale stops at 24 dB.
        range = Math.Clamp((int)Math.Ceiling(left.Concat(right).Select(Math.Abs).DefaultIfEmpty(0).Max() / 6) * 6, 12, 24);
        Invalidate();
    }

    public override Size GetPreferredSize(Size proposed) => new(proposed.Width, LogicalToDeviceUnits(130));

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Look.Behind(this));
        Look.Fill(g, new RectangleF(0, 0, Width, Height), LogicalToDeviceUnits(Look.Radius), Look.Card);
        float X(double freq) => (float)(Math.Log(freq / 20) / Math.Log(1000) * Width);
        float Y(double gain) => (float)(Height / 2.0 - gain / range * (Height / 2.0 - LogicalToDeviceUnits(8)));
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
        TextRenderer.DrawText(g, $"±{range} dB", small, new Point(LogicalToDeviceUnits(4), LogicalToDeviceUnits(3)), Look.Muted);
        foreach (var (curve, color) in new[] { (right, Look.Muted), (left, Look.Text) })
        {
            if (curve.Length == 0) continue;
            using var pen = new Pen(color, LogicalToDeviceUnits(2)) { LineJoin = System.Drawing.Drawing2D.LineJoin.Round };
            g.DrawLines(pen, curve.Select((gain, i) => new PointF(i * Width / (Points - 1f), Y(gain))).ToArray());
        }
    }
}
