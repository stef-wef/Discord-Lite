using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Windows.Forms;

namespace DiscordLite
{
    internal static class Theme
    {
        public static readonly Color Bar = Color.FromArgb(11, 13, 19);
        public static readonly Color Capsule = Color.FromArgb(22, 26, 37);
        public static readonly Color Hover = Color.FromArgb(37, 43, 60);
        public static readonly Color Line = Color.FromArgb(30, 35, 48);
        public static readonly Color Accent = Color.FromArgb(94, 108, 245);
        public static readonly Color Text = Color.FromArgb(236, 239, 247);
        public static readonly Color TextDim = Color.FromArgb(150, 159, 182);
        public static readonly Color TextOff = Color.FromArgb(84, 92, 112);
        public static readonly Color Red = Color.FromArgb(242, 84, 91);
        public static readonly Color Green = Color.FromArgb(74, 222, 128);
        public static readonly Color Amber = Color.FromArgb(250, 204, 21);

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Fill(Graphics g, RectangleF r, float radius, Color c)
        {
            using (GraphicsPath p = Round(r, radius))
            using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
        }
    }

    /// <summary>Titelleiste und Werkzeugleiste in einem: ein einziges, selbst gezeichnetes Steuerelement.</summary>
    internal class TitleBar : Control
    {
        private class Item
        {
            public string Id, Glyph, Label, Tip;
            public Rectangle Bounds;
        }

        public event Action<string> ItemClicked;

        public string Mode = "server";
        public string Caption = "";
        public string RamText = "– MB", RamDetail = "";
        public Color RamColor = Theme.Green;
        public string UpdateLabel;
        public bool InCall;
        public bool Maximized;

        private readonly float scale;
        private readonly Font textFont, boldFont, iconFont, tabFont, chromeFont;
        private readonly Image logo;
        private readonly ToolTip tip = new ToolTip();
        private readonly List<Item> items = new List<Item>();
        private Rectangle segment, captionArea;
        private string hover, pressed;

        public TitleBar(float scale, string iconFile)
        {
            this.scale = scale;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            Dock = DockStyle.Top;
            Height = S(42);
            BackColor = Theme.Bar;
            textFont = new Font("Segoe UI", 9f);
            boldFont = new Font("Segoe UI Semibold", 9f);
            string family = "Segoe MDL2 Assets";
            using (InstalledFontCollection fonts = new InstalledFontCollection())
                foreach (FontFamily f in fonts.Families)
                    if (f.Name == "Segoe Fluent Icons") family = f.Name;
            iconFont = new Font(family, 11f);
            tabFont = new Font(family, 9.5f);
            chromeFont = new Font(family, 7.5f);
            try { logo = LoadLogo(iconFile, S(20)); } catch { }

            tip.OwnerDraw = true;
            tip.BackColor = Theme.Capsule;
            tip.ForeColor = Theme.Text;
            tip.Draw += delegate(object o, DrawToolTipEventArgs e)
            {
                e.DrawBackground();
                using (Pen p = new Pen(Theme.Hover)) e.Graphics.DrawRectangle(p, 0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1);
                e.DrawText(TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
            };
        }

        /// <summary>Liest das größte PNG-Bild aus der .ico; Icon.ToBitmap() zeigt bei PNG-Einträgen nur Rauschen.</summary>
        private static Image LoadLogo(string file, int size)
        {
            byte[] d = File.ReadAllBytes(file);
            int length = 0, offset = 0;
            for (int i = 0, n = BitConverter.ToUInt16(d, 4); i < n; i++)
            {
                int len = BitConverter.ToInt32(d, 6 + i * 16 + 8), off = BitConverter.ToInt32(d, 6 + i * 16 + 12);
                if (d[off] == 0x89 && len > length) { length = len; offset = off; }
            }
            if (length == 0) return null;
            using (MemoryStream ms = new MemoryStream(d, offset, length))
            using (Image full = Image.FromStream(ms))
            {
                Bitmap b = new Bitmap(size, size);
                using (Graphics g = Graphics.FromImage(b))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(full, new Rectangle(0, 0, size, size));
                }
                return b;
            }
        }

        private int S(float v) { return (int)Math.Round(v * scale); }

        private void Add(string id, string glyph, string label, string tooltip, int x, int y, int w, int h)
        {
            Item i = new Item();
            i.Id = id; i.Glyph = glyph; i.Label = label; i.Tip = tooltip; i.Bounds = new Rectangle(x, y, w, h);
            items.Add(i);
        }

        /// <summary>Ordnet alles neu an; bei wenig Platz fallen zuerst Titel, dann RAM-Anzeige weg.</summary>
        public void Relayout()
        {
            items.Clear();
            int h = Height, cw = S(44), pill = S(28), py = (h - pill) / 2;
            int x = Width - cw;
            Add("close", "\uE8BB", null, "Schließen", x, 0, cw, h);
            Add("max", Maximized ? "\uE923" : "\uE922", null, null, x -= cw, 0, cw, h);
            Add("min", "\uE921", null, "Minimieren", x -= cw, 0, cw, h);
            Add("menu", "\uE712", null, "Einstellungen", x -= S(40), py, S(34), pill);

            int left = S(12) + S(20) + S(12);
            int sw = S(88);
            segment = new Rectangle(left, py - S(1), sw * 3 + S(6), pill + S(2));
            Add("call", "\uE717", "Call", InCall
                ? "Zum laufenden Call springen, nur Kameras und Streams (Alt+1)"
                : "Verfügbar, sobald du in einem Sprachkanal bist (Alt+1)", left + S(3), py + S(2), sw, pill - S(4));
            Add("server", "\uE8BD", "Server", "Server, Kanäle und Chat, ohne Beiwerk (Alt+2)", left + S(3) + sw, py + S(2), sw, pill - S(4));
            Add("all", "\uE8A9", "Alles", "Zusätzlich Mitgliederliste, Suche, Posteingang und Events (Alt+3)", left + S(3) + sw * 2, py + S(2), sw, pill - S(4));

            if (UpdateLabel != null)
            {
                // Bei wenig Platz bleibt nur das Symbol
                bool full = x - S(112) - S(16) > segment.Right;
                int uw = full ? S(112) : S(30);
                x -= uw + S(8);
                Add("update", "\uE896", full ? UpdateLabel : null, "Neue Version: Änderungen ansehen und installieren", x, py, uw, pill);
            }

            int rw = S(86);
            if (x - rw - S(16) > segment.Right)
            {
                x -= rw + S(8);
                Add("ram", null, RamText, InCall
                    ? "RAM gerade in Benutzung. Klick: Speicher freigeben, ohne den Call zu trennen"
                    : "RAM gerade in Benutzung. Klick: Discord neu laden und Speicher freigeben", x, py, rw, pill);
            }
            captionArea = Rectangle.FromLTRB(segment.Right + S(14), 0, x - S(10), h);
            Invalidate();
        }

        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Relayout(); }

        public string HitItem(Point p)
        {
            foreach (Item i in items) if (i.Bounds.Contains(p)) return i.Id;
            return null;
        }

        public void SetHover(string id)
        {
            if (hover == id) return;
            hover = id;
            string text = null;
            foreach (Item i in items) if (i.Id == id) text = i.Id == "ram" && RamDetail.Length > 0 ? i.Tip + "\n" + RamDetail : i.Tip;
            tip.SetToolTip(this, text);
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e) { SetHover(HitItem(e.Location)); base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { pressed = null; SetHover(null); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { pressed = HitItem(e.Location); Invalidate(); }
            base.OnMouseDown(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            string was = pressed;
            pressed = null;
            Invalidate();
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left && was != null && was == HitItem(e.Location) && ItemClicked != null) ItemClicked(was);
        }

        public Rectangle BoundsOf(string id)
        {
            foreach (Item i in items) if (i.Id == id) return i.Bounds;
            return Rectangle.Empty;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_NCHITTEST)
            {
                // Freie Fläche, oberer Rand und Maximieren-Knopf gehören dem Fenster (Ziehen, Größe, Snap-Layouts)
                int l = unchecked((int)m.LParam.ToInt64());
                Point p = PointToClient(new Point((short)(l & 0xFFFF), (short)((l >> 16) & 0xFFFF)));
                string id = HitItem(p);
                if (id == null || id == "max" || (!Maximized && p.Y < S(5)))
                {
                    m.Result = new IntPtr(Native.HTTRANSPARENT);
                    return;
                }
            }
            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            const TextFormatFlags center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

            using (Pen p = new Pen(Theme.Line)) g.DrawLine(p, 0, Height - 1, Width, Height - 1);
            if (logo != null) g.DrawImage(logo, S(12), (Height - S(20)) / 2, S(20), S(20));
            Theme.Fill(g, segment, S(9), Theme.Capsule);

            if (captionArea.Width > S(60) && Caption.Length > 0)
                TextRenderer.DrawText(g, Caption, textFont, captionArea, Theme.TextDim,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            foreach (Item i in items)
            {
                bool hot = hover == i.Id, down = pressed == i.Id;
                Color fore = hot ? Theme.Text : Theme.TextDim;

                if (i.Id == "close" || i.Id == "max" || i.Id == "min")
                {
                    if (hot)
                        using (SolidBrush b = new SolidBrush(i.Id == "close" ? Color.FromArgb(196, 43, 28) : Theme.Hover)) g.FillRectangle(b, i.Bounds);
                    TextRenderer.DrawText(g, i.Glyph, chromeFont, i.Bounds, hot ? Color.White : fore, center);
                }
                else if (i.Id == "call" || i.Id == "server" || i.Id == "all")
                {
                    bool active = i.Id == Mode, usable = i.Id != "call" || InCall;
                    if (active) Theme.Fill(g, i.Bounds, S(7), Theme.Accent);
                    else if (hot && usable) Theme.Fill(g, i.Bounds, S(7), Theme.Hover);
                    fore = active ? Color.White : !usable ? Theme.TextOff : fore;
                    int text = TextRenderer.MeasureText(g, i.Label, boldFont, Size.Empty, center).Width;
                    int start = i.Bounds.X + (i.Bounds.Width - S(20) - text) / 2;
                    TextRenderer.DrawText(g, i.Glyph, tabFont, new Rectangle(start, i.Bounds.Y, S(16), i.Bounds.Height), fore, center);
                    TextRenderer.DrawText(g, i.Label, boldFont, new Rectangle(start + S(20), i.Bounds.Y, text + 2, i.Bounds.Height), fore, center);
                    if (i.Id == "call" && InCall)
                        using (SolidBrush b = new SolidBrush(Theme.Green)) g.FillEllipse(b, i.Bounds.Right - S(12), i.Bounds.Y + S(4), S(6), S(6));
                }
                else if (i.Id == "update")
                {
                    Theme.Fill(g, i.Bounds, S(9), hot ? Color.FromArgb(112, 125, 255) : Theme.Accent);
                    if (i.Label == null) TextRenderer.DrawText(g, i.Glyph, tabFont, i.Bounds, Color.White, center);
                    else
                    {
                        TextRenderer.DrawText(g, i.Glyph, tabFont, new Rectangle(i.Bounds.X + S(8), i.Bounds.Y, S(18), i.Bounds.Height), Color.White, center);
                        TextRenderer.DrawText(g, i.Label, boldFont, Rectangle.FromLTRB(i.Bounds.X + S(26), i.Bounds.Y, i.Bounds.Right - S(6), i.Bounds.Bottom), Color.White, center);
                    }
                }
                else if (i.Id == "ram")
                {
                    Theme.Fill(g, i.Bounds, S(9), hot ? Theme.Hover : Theme.Capsule);
                    using (SolidBrush b = new SolidBrush(RamColor)) g.FillEllipse(b, i.Bounds.X + S(10), i.Bounds.Y + (i.Bounds.Height - S(7)) / 2f, S(7), S(7));
                    TextRenderer.DrawText(g, RamText, textFont, Rectangle.FromLTRB(i.Bounds.X + S(20), i.Bounds.Y, i.Bounds.Right - S(4), i.Bounds.Bottom), Theme.Text, center);
                }
                else
                {
                    if (hot || down) Theme.Fill(g, i.Bounds, S(8), down ? Theme.Line : Theme.Hover);
                    TextRenderer.DrawText(g, i.Glyph, iconFont, i.Bounds, fore, center);
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                textFont.Dispose(); boldFont.Dispose(); iconFont.Dispose(); tabFont.Dispose(); chromeFont.Dispose(); tip.Dispose();
                if (logo != null) logo.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    internal class DarkMenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Theme.Capsule; } }
        public override Color ImageMarginGradientBegin { get { return Theme.Capsule; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.Capsule; } }
        public override Color ImageMarginGradientEnd { get { return Theme.Capsule; } }
        public override Color MenuBorder { get { return Theme.Hover; } }
        public override Color MenuItemBorder { get { return Theme.Hover; } }
        public override Color MenuItemSelected { get { return Theme.Hover; } }
        public override Color SeparatorDark { get { return Theme.Hover; } }
        public override Color SeparatorLight { get { return Theme.Capsule; } }
    }

    internal class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkMenuColors()) { RoundedEdges = false; }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Rectangle r = e.ImageRectangle;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (Pen p = new Pen(Color.FromArgb(140, 152, 255), 2f))
                e.Graphics.DrawLines(p, new PointF[] {
                    new PointF(r.X + r.Width * .2f, r.Y + r.Height * .55f),
                    new PointF(r.X + r.Width * .42f, r.Y + r.Height * .75f),
                    new PointF(r.X + r.Width * .8f, r.Y + r.Height * .28f) });
        }
    }
}
