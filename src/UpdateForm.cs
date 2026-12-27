using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DiscordLite
{
    /// <summary>Zeigt, was in den neuen Versionen geändert wurde, und installiert die neueste.</summary>
    internal class UpdateForm : Form
    {
        private readonly List<Release> releases;
        private readonly Func<bool> inCall;
        private readonly Label title = new Label(), info = new Label();
        private readonly RichTextBox notes = new RichTextBox();
        private readonly Button install = new Button(), later = new Button();
        private readonly LinkLabel link = new LinkLabel();
        private bool working, installed;

        /// <summary>Dateien sind getauscht; die neue Version gilt ab dem nächsten Start.</summary>
        public bool Installed { get { return installed; } }
        public bool RestartNow { get; private set; }

        public UpdateForm(List<Release> releases, float scale, Func<bool> inCall)
        {
            this.releases = releases;
            this.inCall = inCall;
            Func<float, int> S = delegate(float v) { return (int)Math.Round(v * scale); };

            Text = "Discord Lite – Update";
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            BackColor = Theme.Bar;
            ForeColor = Theme.Text;
            Font = new Font("Segoe UI", 9.5f);
            ClientSize = new Size(S(480), S(420));

            title.Text = "Version " + releases[0].Version + " ist verfügbar";
            title.Font = new Font("Segoe UI Semibold", 14f);
            title.SetBounds(S(20), S(16), S(440), S(32));
            info.ForeColor = Theme.TextDim;
            info.Text = "Installiert ist " + Updater.Current.ToString(2) + ". Das ist neu:";
            info.SetBounds(S(21), S(50), S(440), S(22));

            Panel frame = new Panel();
            frame.BackColor = Theme.Capsule;
            frame.Padding = new Padding(S(14), S(12), S(6), S(12));
            frame.SetBounds(S(20), S(80), S(440), S(272));
            notes.Dock = DockStyle.Fill;
            notes.ReadOnly = true;
            notes.TabStop = false;
            notes.DetectUrls = false;
            notes.BorderStyle = BorderStyle.None;
            notes.BackColor = Theme.Capsule;
            notes.ForeColor = Theme.Text;
            notes.ScrollBars = RichTextBoxScrollBars.Vertical;
            notes.HandleCreated += delegate { try { Native.SetWindowTheme(notes.Handle, "DarkMode_Explorer", null); } catch { } };
            frame.Controls.Add(notes);

            link.Text = "Auf GitHub ansehen";
            link.LinkColor = link.ActiveLinkColor = link.VisitedLinkColor = Color.FromArgb(140, 152, 255);
            link.LinkBehavior = LinkBehavior.HoverUnderline;
            link.SetBounds(S(20), S(378), S(140), S(22));
            link.LinkClicked += delegate { try { Process.Start(new ProcessStartInfo(Updater.PageUrl) { UseShellExecute = true }); } catch { } };

            Style(later, Theme.Capsule, Theme.Hover);
            later.Text = "Später";
            later.SetBounds(S(184), S(370), S(96), S(34));
            later.Click += delegate { Close(); };
            Style(install, Theme.Accent, Color.FromArgb(112, 125, 255));
            install.Text = "Jetzt aktualisieren";
            install.SetBounds(S(288), S(370), S(172), S(34));
            install.Click += delegate { if (installed) { RestartNow = true; Close(); } else Install(); };

            Controls.AddRange(new Control[] { title, info, frame, link, later, install });
            AcceptButton = install;
            CancelButton = later;
            FormClosing += delegate(object o, FormClosingEventArgs e) { if (working && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
            Load += delegate { FillNotes(); ActiveControl = install; };
        }

        private static void Style(Button b, Color back, Color hover)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = b.FlatAppearance.MouseDownBackColor = hover;
            b.BackColor = back;
            b.ForeColor = Color.White;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int dark = 1;
            try { Native.DwmSetWindowAttribute(Handle, 20, ref dark, 4); } catch { }
        }

        private void FillNotes()
        {
            using (Font bold = new Font("Segoe UI Semibold", 10.5f))
                foreach (Release r in releases)
                {
                    if (notes.TextLength > 0) notes.AppendText("\n\n");
                    notes.SelectionFont = bold;
                    notes.SelectionColor = Theme.Text;
                    notes.AppendText("Version " + r.Version);
                    notes.SelectionFont = Font;
                    notes.SelectionColor = Theme.TextDim;
                    notes.AppendText((r.Date == null ? "" : "   " + r.Date) + "\n");
                    notes.SelectionColor = Theme.Text;
                    notes.SelectionHangingIndent = 14;
                    notes.AppendText(r.Notes);
                    notes.SelectionHangingIndent = 0;
                }
            notes.Select(0, 0);
            notes.ScrollToCaret();
        }

        private async void Install()
        {
            working = true;
            install.Enabled = later.Enabled = false;
            install.Text = "Wird geladen …";
            info.ForeColor = Theme.TextDim;
            string error = null;
            try
            {
                Action<int> progress = delegate(int p) { BeginInvoke(new Action(delegate { if (working) install.Text = "Wird geladen … " + p + " %"; })); };
                await Task.Run(delegate { Updater.Install(releases[0].Version, progress); });
                installed = true;
            }
            catch (Exception ex) { error = ex.Message; }
            working = false;
            if (IsDisposed) return;
            install.Enabled = later.Enabled = true;

            if (!installed)
            {
                info.ForeColor = Theme.Red;
                info.Text = "Nicht geklappt: " + error;
                install.Text = "Nochmals versuchen";
                return;
            }
            if (!inCall()) { RestartNow = true; Close(); return; }
            // Ein Call läuft: nie von selbst trennen
            title.Text = "Version " + releases[0].Version + " ist installiert";
            info.Text = "Sie gilt nach dem Neustart. Ein Neustart trennt deinen Call.";
            install.Text = "Trotzdem neu starten";
            ActiveControl = later;
        }
    }
}
