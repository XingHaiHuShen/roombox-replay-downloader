using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace RoomboxDownloader
{
    internal static class StudioTheme
    {
        internal static readonly Color Canvas = Color.FromArgb(243, 247, 246);
        internal static readonly Color Ink = Color.FromArgb(29, 52, 56);
        internal static readonly Color Muted = Color.FromArgb(116, 133, 135);
        internal static readonly Color Accent = Color.FromArgb(19, 131, 119);
        internal static readonly Color Pale = Color.FromArgb(232, 245, 240);
        internal static readonly Color Line = Color.FromArgb(224, 233, 230);
        internal static GraphicsPath Round(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Max(1, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            path.AddArc(r.Left, r.Top, d, d, 180, 90); path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90); path.CloseFigure();
            return path;
        }
        internal static void Glyph(Graphics g, string kind, RectangleF box, Color color)
        {
            var state = g.Save(); g.TranslateTransform(box.X, box.Y); g.ScaleTransform(box.Width / 24, box.Height / 24);
            using var pen = new Pen(color, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            using var brush = new SolidBrush(color);
            switch (kind)
            {
                case "refresh": g.DrawArc(pen, 4, 4, 16, 16, 40, 290); g.DrawLines(pen, new[] { new PointF(20, 4), new PointF(20, 9), new PointF(15, 9) }); break;
                case "import": g.DrawLines(pen, new[] { new PointF(9, 5), new PointF(4, 5), new PointF(4, 20), new PointF(20, 20), new PointF(20, 12) }); g.DrawLine(pen, 12, 4, 20, 4); g.DrawLine(pen, 20, 4, 20, 12); g.DrawLine(pen, 11, 13, 20, 4); break;
                case "play": g.FillPolygon(brush, new[] { new PointF(8, 5), new PointF(19, 12), new PointF(8, 19) }); break;
                case "pause": g.FillRectangle(brush, 7, 5, 3, 14); g.FillRectangle(brush, 14, 5, 3, 14); break;
                case "cancel": g.DrawLine(pen, 6, 6, 18, 18); g.DrawLine(pen, 18, 6, 6, 18); break;
                case "folder": g.DrawLines(pen, new[] { new PointF(3, 19), new PointF(3, 5), new PointF(10, 5), new PointF(12, 8), new PointF(21, 8), new PointF(21, 19), new PointF(3, 19) }); break;
                case "subtitle": using (var p = Round(new RectangleF(3, 5, 18, 14), 3)) g.DrawPath(pen, p); g.DrawLine(pen, 7, 10, 11, 10); g.DrawLine(pen, 14, 10, 17, 10); g.DrawLine(pen, 7, 14, 17, 14); break;
                case "tray": g.DrawLine(pen, 12, 3, 12, 14); g.DrawLines(pen, new[] { new PointF(8, 10), new PointF(12, 14), new PointF(16, 10) }); g.DrawLines(pen, new[] { new PointF(4, 14), new PointF(4, 20), new PointF(20, 20), new PointF(20, 14) }); break;
                case "edit": g.DrawLines(pen, new[] { new PointF(5, 16), new PointF(5, 20), new PointF(9, 20), new PointF(20, 9), new PointF(16, 5), new PointF(5, 16) }); g.DrawLine(pen, 13, 8, 17, 12); break;
            }
            g.Restore(state);
        }
    }

    internal sealed class StudioButton : Button
    {
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] internal bool Primary { get; set; }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] internal bool Quiet { get; set; }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] internal bool Danger { get; set; }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] internal string Glyph { get; set; }
        private bool hovered, pressed;
        public StudioButton() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Parent?.BackColor ?? StudioTheme.Canvas);
            Color fill = !Enabled ? (Primary ? Color.FromArgb(217, 228, 224) : Color.FromArgb(246, 248, 247)) : Primary ? (pressed ? Color.FromArgb(13, 100, 91) : hovered ? Color.FromArgb(15, 116, 105) : StudioTheme.Accent) : hovered ? StudioTheme.Pale : (Quiet ? Parent?.BackColor ?? Color.White : Color.White);
            Color text = !Enabled ? Color.FromArgb(166, 179, 176) : Primary ? Color.White : Danger ? Color.FromArgb(178, 83, 79) : StudioTheme.Ink;
            using var shape = StudioTheme.Round(new RectangleF(.5f, .5f, Width - 1, Height - 1), Height * .22f);
            using var brush = new SolidBrush(fill); g.FillPath(brush, shape);
            if (!Quiet && !Primary) { using var pen = new Pen(StudioTheme.Line, Math.Max(1, Height / 36f)); g.DrawPath(pen, shape); }
            int icon = string.IsNullOrEmpty(Glyph) ? 0 : (int)(Height * .46f);
            int gap = icon == 0 ? 0 : (int)(Height * .16f);
            Size measured = TextRenderer.MeasureText(g, Text, Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            int left = Math.Max(4, (Width - measured.Width - icon - gap) / 2);
            if (icon > 0) StudioTheme.Glyph(g, Glyph, new RectangleF(left, (Height - icon) / 2f, icon, icon), text);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(left + icon + gap, 0, Width - left - icon - gap, Height), text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.HidePrefix);
            if (Focused && ShowFocusCues) { using var pen = new Pen(Primary ? Color.FromArgb(179, 226, 208) : StudioTheme.Accent, 1) { DashStyle = DashStyle.Dot }; using var focus = StudioTheme.Round(new RectangleF(4, 4, Width - 9, Height - 9), Height * .16f); g.DrawPath(pen, focus); }
        }
    }

    internal sealed class CardPanel : Panel
    {
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] internal bool Soft { get; set; }
        public CardPanel() { BackColor = Color.White; SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent?.BackColor ?? StudioTheme.Canvas); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float scale = e.Graphics.DpiX / 96 * Font.Size / 9.5f;
            using var shape = StudioTheme.Round(new RectangleF(.5f, .5f, Width - 1, Height - 1), (Soft ? 8 : 14) * scale);
            using var brush = new SolidBrush(BackColor); e.Graphics.FillPath(brush, shape);
            using var pen = new Pen(StudioTheme.Line, Math.Max(1, scale * .65f)); e.Graphics.DrawPath(pen, shape);
        }
    }

    internal sealed class StudioGrid : DataGridView { public StudioGrid() { DoubleBuffered = true; } }

    internal sealed class StudioCheckBox : CheckBox
    {
        public StudioCheckBox() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); Cursor = Cursors.Hand; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Parent?.BackColor ?? Color.White); g.SmoothingMode = SmoothingMode.AntiAlias;
            float scale = g.DpiX / 96 * Font.Size / 9.5f, size = 16 * scale;
            var box = new RectangleF(0, (Height - size) / 2, size, size);
            using var shape = StudioTheme.Round(box, 4 * scale);
            using var brush = new SolidBrush(Checked ? (Enabled ? StudioTheme.Accent : Color.FromArgb(164, 189, 179)) : Color.White); g.FillPath(brush, shape);
            if (Checked) { using var pen = new Pen(Color.White, 1.8f * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }; g.DrawLines(pen, new[] { new PointF(box.X + size * .25f, box.Y + size * .51f), new PointF(box.X + size * .43f, box.Y + size * .69f), new PointF(box.X + size * .76f, box.Y + size * .32f) }); }
            else { using var pen = new Pen(StudioTheme.Line, scale); g.DrawPath(pen, shape); }
            int left = (int)(size + 7 * scale);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(left, 0, Math.Max(1, Width - left), Height), ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, new Rectangle(left - 1, 2, Width - left, Height - 4));
        }
    }

    internal sealed class StudioProgress : Control
    {
        private int maximum = 1000, value, tick;
        private ProgressBarStyle style;
        private readonly Timer animation = new() { Interval = 35 };
        public StudioProgress()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            AccessibleRole = AccessibleRole.ProgressBar; AccessibleName = "当前任务进度";
            animation.Tick += (s, e) => { tick = (tick + 1) % 100; Invalidate(); };
        }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public int Maximum { get => maximum; set { maximum = Math.Max(1, value); Invalidate(); } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public int Value { get => value; set { this.value = Math.Clamp(value, 0, Maximum); AccessibleDescription = (this.value * 100 / Maximum) + "%"; Invalidate(); } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public ProgressBarStyle Style { get => style; set { style = value; animation.Enabled = value == ProgressBarStyle.Marquee; Invalidate(); } }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias;
            if (Width < 2 || Height < 2) return;
            using var track = StudioTheme.Round(new RectangleF(0, 0, Width, Height), Height / 2f);
            using var trackBrush = new SolidBrush(StudioTheme.Line); g.FillPath(trackBrush, track);
            float width = Style == ProgressBarStyle.Marquee ? Width * .23f : (float)Value / Maximum * Width;
            if (width < 1) return;
            float left = Style == ProgressBarStyle.Marquee ? (Width + width) * tick / 100f - width : 0;
            var state = g.Save(); g.SetClip(track);
            using var fill = StudioTheme.Round(new RectangleF(left, 0, Math.Max(width, Height), Height), Height / 2f);
            using var gradient = new LinearGradientBrush(new RectangleF(left, 0, Math.Max(width, 1), Height), StudioTheme.Accent, Color.FromArgb(80, 181, 142), 0f);
            g.FillPath(gradient, fill); g.Restore(state);
        }
        protected override void Dispose(bool disposing) { if (disposing) animation.Dispose(); base.Dispose(disposing); }
    }

    internal sealed class PreviewArtwork : Control
    {
        public PreviewArtwork() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); TabStop = false; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Parent?.BackColor ?? Color.White); g.SmoothingMode = SmoothingMode.AntiAlias;
            using var shape = StudioTheme.Round(new RectangleF(0, 0, Width - 1, Height - 1), Height * .16f);
            using var gradient = new LinearGradientBrush(ClientRectangle, Color.FromArgb(231, 244, 237), Color.FromArgb(242, 247, 230), 20);
            g.FillPath(gradient, shape);
            float h = Height, x = Width * .57f;
            using var sheet = StudioTheme.Round(new RectangleF(x, h * .16f, h * .94f, h * .7f), h * .08f);
            using var white = new SolidBrush(Color.FromArgb(250, 255, 253)); g.FillPath(white, sheet);
            using var pen = new Pen(Color.FromArgb(157, 198, 176), h * .025f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(pen, x + h * .16f, h * .63f, x + h * .7f, h * .63f);
            g.DrawLine(pen, x + h * .16f, h * .73f, x + h * .5f, h * .73f);
            StudioTheme.Glyph(g, "play", new RectangleF(x + h * .3f, h * .21f, h * .32f, h * .32f), StudioTheme.Accent);
            using var title = new Font(Font.FontFamily, Font.Size + 2, FontStyle.Bold);
            TextRenderer.DrawText(g, "先看一小段", title, new Rectangle((int)(h * .18f), (int)(h * .22f), (int)(Width * .53f), (int)(h * .3f)), StudioTheme.Ink, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            TextRenderer.DrawText(g, "10 秒，认出这节课", Font, new Rectangle((int)(h * .18f), (int)(h * .58f), (int)(Width * .54f), (int)(h * .24f)), StudioTheme.Muted, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }
    }

    internal sealed class BrandMark : Control
    {
        public BrandMark() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); TabStop = false; }
        protected override void OnPaint(PaintEventArgs e) { e.Graphics.Clear(Parent?.BackColor ?? StudioTheme.Canvas); IconArtwork.Draw(e.Graphics, new RectangleF(0, 0, Width, Height)); }
    }

    // One vector master keeps the EXE, taskbar, tray and in-app mark consistent.
    internal static class IconArtwork
    {
        internal static void Draw(Graphics g, RectangleF bounds)
        {
            var state = g.Save(); g.TranslateTransform(bounds.X, bounds.Y); g.ScaleTransform(bounds.Width / 256, bounds.Height / 256);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var shape = StudioTheme.Round(new RectangleF(8, 8, 240, 240), 59);
            using var background = new LinearGradientBrush(new Rectangle(8, 8, 240, 240), Color.FromArgb(31, 156, 134), Color.FromArgb(11, 100, 99), 65);
            g.FillPath(background, shape);
            using var paper = new SolidBrush(Color.FromArgb(248, 255, 249));
            using var screen = StudioTheme.Round(new RectangleF(49, 53, 158, 122), 23); g.FillPath(paper, screen);
            using var teal = new SolidBrush(StudioTheme.Accent);
            g.FillPolygon(teal, new[] { new PointF(111, 80), new PointF(111, 139), new PointF(158, 109.5f) });
            using var caption = new Pen(Color.FromArgb(250, 219, 132), 12) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(caption, 65, 204, 115, 204); g.DrawLine(caption, 139, 204, 190, 204);
            g.Restore(state);
        }
        private static byte[] IcoBytes()
        {
            int[] sizes = { 16, 24, 32, 48, 64, 128, 256 };
            var images = new byte[sizes.Length][];
            for (int i = 0; i < sizes.Length; i++)
            {
                using var bitmap = new Bitmap(sizes[i], sizes[i], PixelFormat.Format32bppArgb);
                using var g = Graphics.FromImage(bitmap); Draw(g, new RectangleF(0, 0, sizes[i], sizes[i]));
                using var bytes = new MemoryStream(); bitmap.Save(bytes, ImageFormat.Png); images[i] = bytes.ToArray();
            }
            using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
            writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)sizes.Length);
            int offset = 6 + sizes.Length * 16;
            for (int i = 0; i < sizes.Length; i++)
            {
                writer.Write((byte)(sizes[i] == 256 ? 0 : sizes[i])); writer.Write((byte)(sizes[i] == 256 ? 0 : sizes[i]));
                writer.Write((byte)0); writer.Write((byte)0); writer.Write((ushort)1); writer.Write((ushort)32);
                writer.Write(images[i].Length); writer.Write(offset); offset += images[i].Length;
            }
            foreach (var bytes in images) writer.Write(bytes);
            return stream.ToArray();
        }
        internal static Icon CreateIcon() { using var stream = new MemoryStream(IcoBytes()); using var icon = new Icon(stream, 64, 64); return (Icon)icon.Clone(); }
        internal static void Export(string directory)
        {
            Directory.CreateDirectory(directory); File.WriteAllBytes(Path.Combine(directory, "app.ico"), IcoBytes());
            using var bitmap = new Bitmap(512, 512, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bitmap); Draw(g, new RectangleF(0, 0, 512, 512));
            bitmap.Save(Path.Combine(directory, "app-icon.png"), ImageFormat.Png);
        }
    }
}
