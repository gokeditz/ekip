using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Ekip.Kurulum;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        bool kaldir = args.Any(a => a.Equals("/kaldir", StringComparison.OrdinalIgnoreCase));
        if (kaldir)
        {
            if (Kurulum.KaldirmayiGeciciyeTasi(args)) return;
            var cevap = MessageBox.Show("Uygulama bu bilgisayardan kaldırılsın mı?\n\nAyarlarını ve oturumunu da silmek için \"Evet\", sadece programı kaldırmak için \"Hayır\".",
                "Uygulama'yı kaldır", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (cevap == DialogResult.Cancel) return;
            Kurulum.Kaldir(ayarlariSil: cevap == DialogResult.Yes);
            MessageBox.Show("Uygulama kaldırıldı.", "Uygulama", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        Application.Run(new KurulumFormu());
    }
}

// Koyu temalı, tek ekranlık kurulum penceresi.
sealed class KurulumFormu : Form
{
    static readonly Color Arka = Color.FromArgb(0x15, 0x16, 0x1A), Yuzey = Color.FromArgb(0x24, 0x25, 0x2C), Metin = Color.FromArgb(0xEC, 0xED, 0xF1),
        Ikincil = Color.FromArgb(0xA3, 0xA6, 0xB4), Vurgu = Color.FromArgb(0x7C, 0x5C, 0xFF), Hata = Color.FromArgb(0xF2, 0x63, 0x7A);

    readonly float _o;
    readonly Image _logo = Image.FromStream(typeof(KurulumFormu).Assembly.GetManifestResourceStream("logo.png")!);
    readonly Button _kur, _vazgec;
    readonly CheckBox _masaustu;
    string _durum;
    int _yuzde = -1;
    bool _hata, _bitti;

    int S(int px) => (int)Math.Round(px * _o);

    public KurulumFormu()
    {
        _o = DeviceDpi / 96f;
        Text = "Uygulama Kurulumu";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Arka;
        ClientSize = new Size(S(520), S(330));
        DoubleBuffered = true;
        Font = new Font("Segoe UI", 10f);

        _durum = Kurulum.KuruluMu ? "Uygulama zaten kurulu. Son sürüme güncellemek için tekrar kurabilirsin." : $"Kurulacağı yer: {Kurulum.Klasor}";
        _masaustu = new CheckBox { Text = "Masaüstüne kısayol koy", Checked = true, ForeColor = Metin, BackColor = Arka, AutoSize = true, Location = new Point(S(32), S(196)), FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
        _kur = Dugme(Kurulum.KuruluMu ? "Güncelle" : "Kur", Vurgu);
        _vazgec = Dugme("Vazgeç", Yuzey);
        _kur.Bounds = new Rectangle(ClientSize.Width - S(32) - S(140), ClientSize.Height - S(32) - S(44), S(140), S(44));
        _vazgec.Bounds = new Rectangle(_kur.Left - S(12) - S(110), _kur.Top, S(110), S(44));
        _kur.Click += async (_, _) => await Kur();
        _vazgec.Click += (_, _) => Close();
        Controls.AddRange([_masaustu, _kur, _vazgec]);
    }

    Button Dugme(string metin, Color renk)
    {
        var b = new Button { Text = metin, BackColor = renk, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI Semibold", 10.5f), Cursor = Cursors.Hand };
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = ControlPaint.Light(renk, 0.15f);
        return b;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int koyu = 1; // Koyu başlık çubuğu (Windows 10 20H1+ / 11)
        DwmSetWindowAttribute(Handle, 20, ref koyu, 4);
    }

    async Task Kur()
    {
        if (_bitti) { Kurulum.Baslat(); Close(); return; }
        if (Kurulum.AcikKopyalar() is { Count: > 0 } acik)
        {
            foreach (var p in acik) p.Dispose();
            if (MessageBox.Show(this, "Uygulama şu an açık. Kurulum için kapatılsın mı?", "Uygulama açık", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            Kurulum.KopyalariKapat();
        }
        _kur.Enabled = _vazgec.Enabled = _masaustu.Enabled = false;
        _hata = false;
        try
        {
            await Kurulum.Kur(_masaustu.Checked, new Progress<(int yuzde, string yazi)>(x => { _yuzde = x.yuzde; _durum = x.yazi; Invalidate(); }));
            _bitti = true;
            _durum = "Kurulum tamamlandı. Başlat menüsünde ve masaüstünde \"Uygulama\" olarak bulabilirsin.";
            _kur.Text = "Aç";
            _kur.Enabled = true;
            _vazgec.Text = "Kapat";
            _vazgec.Enabled = true;
        }
        catch (Exception ex)
        {
            _hata = true;
            _yuzde = -1;
            _durum = "Kurulum yapılamadı: " + (ex is System.Net.WebException ? "İndirme başarısız oldu, internetini kontrol edip tekrar dene." : ex.Message);
            _kur.Text = "Tekrar dene";
            _kur.Enabled = _vazgec.Enabled = _masaustu.Enabled = true;
        }
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(_logo, new Rectangle(S(32), S(32), S(64), S(64)));
        TextRenderer.DrawText(g, "Uygulama", new Font("Segoe UI Semibold", 18f), new Point(S(112), S(34)), Metin);
        TextRenderer.DrawText(g, "Arkadaşlarınla, oyunun tam içinde.", Font, new Point(S(114), S(72)), Ikincil);

        var r = new Rectangle(S(32), S(124), ClientSize.Width - S(64), S(48));
        TextRenderer.DrawText(g, _durum, new Font("Segoe UI", 9.5f), r, _hata ? Hata : Ikincil, TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);

        if (_yuzde >= 0)
        {
            var cubuk = new Rectangle(S(32), S(232), ClientSize.Width - S(64), S(8));
            Yuvarlak(g, cubuk, Yuzey);
            if (_yuzde > 0) Yuvarlak(g, new Rectangle(cubuk.X, cubuk.Y, Math.Max(cubuk.Height, cubuk.Width * _yuzde / 100), cubuk.Height), Vurgu);
        }
    }

    static void Yuvarlak(Graphics g, Rectangle r, Color c)
    {
        using var yol = new GraphicsPath();
        int d = r.Height;
        yol.AddArc(r.X, r.Y, d, d, 90, 180);
        yol.AddArc(r.Right - d, r.Y, d, d, 270, 180);
        yol.CloseFigure();
        using var b = new SolidBrush(c);
        g.FillPath(b, yol);
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int s);
}
